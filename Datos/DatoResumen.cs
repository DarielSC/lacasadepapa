using System.Data;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Datos;

/// <summary>
/// Resumen del día (solo dueño, solo lectura). Todas las consultas van en una transacción de solo lectura:
/// ven la misma foto de la base aunque mientras tanto se cobre algo.
/// Una cuenta cuenta para el día de su cobro (su primer pagos.pagado_en), no para el de la captura.
/// </summary>
public class DatoResumen
{
    private readonly DatabaseHelper _db;

    public DatoResumen(DatabaseHelper db) => _db = db;

    private sealed class Reloj
    {
        public DateTime Ahora { get; set; }
        public string? Corte { get; set; }
    }

    private sealed class FilaMetodo
    {
        public string Metodo { get; set; } = "";
        public decimal Monto { get; set; }
    }

    /// <summary>Resumen del día indicado; null = el día de operación actual (según la hora de MySQL).</summary>
    public async Task<ResumenDia> ObtenerAsync(DateOnly? dia, int actorId)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, isReadOnly: true);
        await ApoyoDatos.ExigirDuenoAsync(conn, tx, actorId, "Solo el dueño puede ver el resumen del día.");

        var reloj = await conn.QueryFirstAsync<Reloj>(
            "SELECT NOW() AS ahora, (SELECT valor FROM configuracion WHERE clave = 'hora_corte_dia') AS corte",
            transaction: tx);
        var corteValido = DiaOperacion.LeerCorte(reloj.Corte, out var corte);
        var actual = DiaOperacion.De(reloj.Ahora, corte);
        var elegido = dia ?? actual;
        if (elegido > actual)
            throw new ReglaNegocioException("No se puede ver el resumen de un día que todavía no llega.");
        var (desde, hasta) = DiaOperacion.Rango(elegido, corte);

        // Cuentas cobradas en el día. Los pagos de un cobro se guardan con segundos de diferencia:
        // se toma el primero para que una cuenta no quede partida entre dos días.
        var cuentas = (await conn.QueryAsync<int>(@"
            SELECT cuenta_id FROM pagos
             WHERE pagado_en >= @antes AND pagado_en < @despues
             GROUP BY cuenta_id
            HAVING MIN(pagado_en) >= @desde AND MIN(pagado_en) < @hasta",
            new { antes = desde.AddDays(-1), despues = hasta.AddDays(1), desde, hasta }, tx)).ToList();

        var cobrado = new Dictionary<string, decimal>();
        var propinas = new Dictionary<string, decimal>();
        List<ProductoVendido> productos = [];
        if (cuentas.Count > 0)
        {
            cobrado = (await conn.QueryAsync<FilaMetodo>(
                    "SELECT metodo, SUM(monto) AS monto FROM pagos WHERE cuenta_id IN @cuentas GROUP BY metodo",
                    new { cuentas }, tx))
                .ToDictionary(f => f.Metodo, f => f.Monto);
            // La propina va en una sola fila del cobro y se suma por su propio método
            propinas = (await conn.QueryAsync<FilaMetodo>(@"
                    SELECT metodo_propina AS metodo, SUM(propina) AS monto FROM pagos
                     WHERE cuenta_id IN @cuentas AND propina > 0 GROUP BY metodo_propina",
                    new { cuentas }, tx))
                .ToDictionary(f => f.Metodo, f => f.Monto);
            productos = (await conn.QueryAsync<ProductoVendido>(@"
                    SELECT p.nombre, cat.nombre AS categoria,
                           SUM(co.cantidad) AS cantidad,
                           SUM(co.cantidad * co.precio_unitario) AS monto,
                           SUM(co.cantidad * co.costo_unitario) AS costo,
                           SUM(IF(co.costo_unitario = 0, co.cantidad, 0)) AS piezas_sin_costo
                      FROM consumos co
                      JOIN productos p    ON p.id = co.producto_id
                      JOIN categorias cat ON cat.id = p.categoria_id
                     WHERE co.cuenta_id IN @cuentas AND co.estado = 'activo'
                     GROUP BY p.id, p.nombre, cat.nombre
                     ORDER BY monto DESC, p.nombre", new { cuentas }, tx)).ToList();
        }

        // Cancelaciones por la hora en que se cancelaron. Quién lo pidió está en la bitácora.
        var cancelaciones = (await conn.QueryAsync<CancelacionDia>(@"
            SELECT co.cancelado_en, m.nombre AS mesa, c.nombre AS cuenta, p.nombre AS producto, co.cantidad,
                   co.cantidad * co.precio_unitario AS monto,
                   (SELECT u.nombre FROM bitacora b JOIN usuarios u ON u.id = b.usuario_id
                     WHERE b.accion = 'cancelar_consumo' AND b.entidad = 'consumos' AND b.entidad_id = co.id
                     ORDER BY b.id LIMIT 1) AS pidio,
                   a.nombre AS autorizo, co.motivo_cancelacion AS motivo
              FROM consumos co
              JOIN cuentas c   ON c.id = co.cuenta_id
              JOIN mesas m     ON m.id = c.mesa_id
              JOIN productos p ON p.id = co.producto_id
              JOIN usuarios a  ON a.id = co.cancelado_por
             WHERE co.estado = 'cancelado' AND co.cancelado_en >= @desde AND co.cancelado_en < @hasta
             ORDER BY co.cancelado_en, co.id", new { desde, hasta }, tx)).ToList();

        PendientesAhora? pendientes = null;
        if (elegido == actual)
        {
            var mesas = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM mesas WHERE estado = 'abierta'", transaction: tx);
            var abiertas = await conn.QueryFirstAsync<(long Cuentas, decimal Monto)>(@"
                SELECT COUNT(DISTINCT c.id), COALESCE(SUM(co.cantidad * co.precio_unitario), 0)
                  FROM cuentas c
                  JOIN mesas m     ON m.id = c.mesa_id
                  JOIN consumos co ON co.cuenta_id = c.id
                 WHERE m.estado = 'abierta' AND c.estado = 'abierta' AND co.estado = 'activo'", transaction: tx);
            pendientes = new PendientesAhora(mesas, (int)abiertas.Cuentas, abiertas.Monto);
        }

        await tx.CommitAsync();
        return new ResumenDia
        {
            Dia = elegido,
            DiaActual = actual,
            Desde = desde,
            Hasta = hasta,
            CorteValido = corteValido,
            CuentasCobradas = cuentas.Count,
            Metodos = MetodoPago.Todos
                .Select(m => new TotalMetodo(m, cobrado.GetValueOrDefault(m), propinas.GetValueOrDefault(m)))
                .ToList(),
            Productos = productos,
            Cancelaciones = cancelaciones,
            Pendientes = pendientes
        };
    }
}
