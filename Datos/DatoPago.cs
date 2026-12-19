using System.Globalization;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Cobro de cuentas. Un cobro guardado no se puede deshacer (corregirlo requerirá cambio al esquema).
/// La propina se guarda en una sola fila de pagos y su método está en metodo_propina, que puede ser distinto
/// al método de esa fila: los reportes deben sumar la propina por metodo_propina.
/// </summary>
public class DatoPago
{
    private readonly DatabaseHelper _db;

    public DatoPago(DatabaseHelper db) => _db = db;

    private sealed class NombreEstado
    {
        public string Nombre { get; set; } = "";
        public string Estado { get; set; } = "";
    }

    /// <summary>
    /// Cobra la cuenta en una sola transacción: guarda los pagos, la pasa a 'cerrada' (pagada) y escribe
    /// "cobrar_cuenta" en la bitácora. Los pagos deben sumar exactamente el total actual de la cuenta.
    /// </summary>
    public async Task CobrarAsync(SolicitudCobro cobro, int actorId)
    {
        ValidarMontos(cobro);

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        if (cobro.MetodoPropina == MetodoPago.Transferencia || cobro.Pagos.Any(p => p.Metodo == MetodoPago.Transferencia))
            await ExigirVersionConTransferenciaAsync(conn, tx);

        // Mismo orden de bloqueo que la captura y cerrar mesa (primero la mesa, luego la cuenta)
        var mesaId = await conn.ExecuteScalarAsync<int?>(
            "SELECT mesa_id FROM cuentas WHERE id = @CuentaId", new { cobro.CuentaId }, tx);
        if (mesaId is null)
            throw new CuentaNoCobrableException("Esa cuenta ya no existe.");

        var mesa = await conn.QueryFirstAsync<NombreEstado>(
            "SELECT nombre, estado FROM mesas WHERE id = @mesaId FOR UPDATE", new { mesaId }, tx);
        if (mesa.Estado != "abierta")
            throw new CuentaNoCobrableException($"La mesa «{mesa.Nombre}» ya está cerrada. No se cobró nada.");

        var cuenta = await conn.QueryFirstAsync<NombreEstado>(
            "SELECT nombre, estado FROM cuentas WHERE id = @CuentaId FOR UPDATE", new { cobro.CuentaId }, tx);
        if (cuenta.Estado != "abierta")
            throw new CuentaNoCobrableException(cuenta.Estado == "cerrada"
                ? $"La cuenta «{cuenta.Nombre}» ya estaba pagada. No se volvió a cobrar."
                : $"La cuenta «{cuenta.Nombre}» está cancelada. No se cobró nada.");

        // FOR SHARE lee lo último guardado; una lectura normal vería los consumos como estaban al empezar la transacción
        var subtotales = await conn.QueryAsync<decimal>(
            "SELECT cantidad * precio_unitario FROM consumos WHERE cuenta_id = @CuentaId AND estado = 'activo' FOR SHARE",
            new { cobro.CuentaId }, tx);
        var total = subtotales.Sum();
        if (total != cobro.TotalEsperado)
            throw new TotalCambiadoException(
                $"El total de la cuenta «{cuenta.Nombre}» cambió de {Dinero(cobro.TotalEsperado)} a {Dinero(total)}. " +
                "No se cobró nada: revisa los consumos y los pagos.");

        // Una sola fila lleva la propina: la de su mismo método o, si no hay, la primera
        var filaPropina = cobro.Pagos.FirstOrDefault(p => p.Metodo == cobro.MetodoPropina) ?? cobro.Pagos[0];
        foreach (var pago in cobro.Pagos)
        {
            var conPropina = cobro.Propina > 0 && ReferenceEquals(pago, filaPropina);
            await conn.ExecuteAsync(@"
                INSERT INTO pagos (cuenta_id, metodo, monto, propina, metodo_propina, usuario_id)
                VALUES (@CuentaId, @Metodo, @Monto, @propina, @metodoPropina, @actorId)",
                new
                {
                    cobro.CuentaId, pago.Metodo, pago.Monto,
                    propina = conPropina ? cobro.Propina : 0m,
                    metodoPropina = conPropina ? cobro.MetodoPropina : null,
                    actorId
                }, tx);
        }

        await conn.ExecuteAsync(
            "UPDATE cuentas SET estado = 'cerrada', cerrada_en = NOW() WHERE id = @CuentaId", new { cobro.CuentaId }, tx);

        await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "cobrar_cuenta", "cuentas", cobro.CuentaId,
            $"Mesa «{mesa.Nombre}» · cuenta «{cuenta.Nombre}» pagada: total {Dinero(total)} · " +
            string.Join(" + ", cobro.Pagos.Select(p => $"{MetodoPago.Nombre(p.Metodo)} {Dinero(p.Monto)}")) +
            (cobro.Propina > 0 ? $" · propina {Dinero(cobro.Propina)} en {MetodoPago.Nombre(cobro.MetodoPropina!)}" : " · sin propina"));

        await tx.CommitAsync();
    }

    private static void ValidarMontos(SolicitudCobro cobro)
    {
        if (cobro.TotalEsperado <= 0)
            throw new ReglaNegocioException("Esta cuenta está en $0.00: no hay nada que cobrar.");
        if (cobro.Pagos.Count == 0)
            throw new ReglaNegocioException("Escribe con qué se paga la cuenta.");
        if (cobro.Pagos.Any(p => !MetodoPago.Todos.Contains(p.Metodo)))
            throw new ReglaNegocioException("Ese método de pago no existe.");
        if (cobro.Pagos.Select(p => p.Metodo).Distinct().Count() != cobro.Pagos.Count)
            throw new ReglaNegocioException("Solo puede haber un pago de cada método.");
        if (cobro.Pagos.Any(p => p.Monto <= 0) || cobro.Propina < 0)
            throw new ReglaNegocioException("Los montos deben ser mayores a cero.");
        if (cobro.Pagos.Any(p => decimal.Round(p.Monto, 2) != p.Monto) || decimal.Round(cobro.Propina, 2) != cobro.Propina)
            throw new ReglaNegocioException("Los montos solo pueden tener dos decimales (centavos).");
        if (cobro.Propina > 0 && (cobro.MetodoPropina is null || !MetodoPago.Todos.Contains(cobro.MetodoPropina)))
            throw new ReglaNegocioException("Elige con qué método se paga la propina.");
        if (cobro.Pagos.Sum(p => p.Monto) != cobro.TotalEsperado)
            throw new ReglaNegocioException("Los pagos deben sumar exactamente el total de la cuenta.");
    }

    private static async Task ExigirVersionConTransferenciaAsync(MySqlConnection conn, MySqlTransaction tx)
    {
        var version = await conn.ExecuteScalarAsync<int?>("SELECT MAX(version) FROM version_esquema", transaction: tx);
        if (version is null or < 2)
            throw new ReglaNegocioException(
                "La base de datos aún no acepta transferencias: falta ejecutar el script 04. No se cobró nada. Avisa a soporte.");
    }

    private static string Dinero(decimal monto) => "$" + monto.ToString("0.00", CultureInfo.InvariantCulture);
}
