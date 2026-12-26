using System.Data;
using System.Globalization;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Mesas: abrir (con su primera cuenta), listar las abiertas y cerrar.
/// Una mesa solo es abierta o cerrada. No se cierra sola: la cierra el cajero a mano.
/// Las reglas del negocio lanzan ReglaNegocioException con un mensaje listo para mostrar.
/// </summary>
public class DatoMesa
{
    private readonly DatabaseHelper _db;

    public DatoMesa(DatabaseHelper db) => _db = db;

    // =====================================================================
    // Consultas
    // =====================================================================

    /// <summary>Mesas abiertas, la más antigua primero, con número de cuentas y total acumulado.</summary>
    public async Task<List<Mesa>> ListarAbiertasAsync()
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Mesa>(@"
            SELECT m.id, m.nombre, m.abierta_en,
                   (SELECT COUNT(*) FROM cuentas c
                     WHERE c.mesa_id = m.id AND c.estado <> 'cancelada') AS numero_cuentas,
                   (SELECT COALESCE(SUM(co.cantidad * co.precio_unitario), 0)
                      FROM consumos co JOIN cuentas c ON c.id = co.cuenta_id
                     WHERE c.mesa_id = m.id AND c.estado <> 'cancelada' AND co.estado = 'activo') AS total
            FROM mesas m
            WHERE m.estado = 'abierta'
            ORDER BY m.abierta_en, m.id");
        return filas.ToList();
    }

    // =====================================================================
    // Abrir mesa + primera cuenta (una sola transacción)
    // =====================================================================

    /// <summary>Abre la mesa con su primera cuenta. Devuelve el id de la mesa.</summary>
    public async Task<int> AbrirAsync(string nombreMesa, string nombreCuenta, int actorId)
    {
        var mesa = ApoyoDatos.LimpiarNombre(nombreMesa, "nombre de la mesa");
        var cuenta = ApoyoDatos.LimpiarNombre(nombreCuenta, "nombre de la primera cuenta");

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        // La intercalación de la BD ignora mayúsculas y acentos: "Mesa 1" choca con "mesa 1".
        // Solo cuentan las abiertas: el nombre se puede reutilizar tras cerrar la mesa.
        var existente = await conn.ExecuteScalarAsync<string?>(
            "SELECT nombre FROM mesas WHERE estado = 'abierta' AND nombre = @mesa LIMIT 1", new { mesa }, tx);
        if (existente is not null)
            throw new ReglaNegocioException($"Ya hay una mesa abierta llamada «{existente}». Usa otro nombre.");

        int mesaId;
        try
        {
            await conn.ExecuteAsync("INSERT INTO mesas (nombre, usuario_id) VALUES (@mesa, @actorId)",
                new { mesa, actorId }, tx);
            mesaId = (int)await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            // Respaldo: el índice único del esquema es la última barrera
            throw new ReglaNegocioException($"Ya hay una mesa abierta llamada «{mesa}». Usa otro nombre.");
        }

        await conn.ExecuteAsync(
            "INSERT INTO cuentas (mesa_id, nombre, usuario_id) VALUES (@mesaId, @cuenta, @actorId)",
            new { mesaId, cuenta, actorId }, tx);
        var cuentaId = (int)await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);

        await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "abrir_mesa", "mesas", mesaId,
            $"Mesa «{mesa}» abierta con la cuenta «{cuenta}» (cuenta {cuentaId})");

        await tx.CommitAsync();
        return mesaId;
    }

    // =====================================================================
    // Cerrar mesa
    // =====================================================================

    /// <summary>
    /// Revisa, sin cambiar nada, si la mesa se puede cerrar. Lanza ReglaNegocioException si no.
    /// Devuelve los nombres de las cuentas abiertas vacías que se cerrarán en $0.
    /// Sirve para validar antes de pedir confirmación; CerrarAsync vuelve a validar dentro de su transacción.
    /// </summary>
    public async Task<List<string>> RevisarCierreAsync(int mesaId)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var (_, vacias) = await ValidarCierreAsync(conn, tx, mesaId, bloquear: false);
        await tx.CommitAsync();
        return vacias.Select(c => c.Nombre).ToList();
    }

    /// <summary>
    /// Cierra la mesa. No se puede si alguna cuenta abierta tiene consumos activos (sin cobrar).
    /// Las cuentas abiertas sin consumos activos (vacías o con todo cancelado) pasan a 'cerrada' con total $0.
    /// </summary>
    public async Task CerrarAsync(int mesaId, int actorId)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        var (nombreMesa, vacias) = await ValidarCierreAsync(conn, tx, mesaId, bloquear: true);

        foreach (var cuenta in vacias)
        {
            await conn.ExecuteAsync(
                "UPDATE cuentas SET estado = 'cerrada', cerrada_en = NOW() WHERE id = @Id AND estado = 'abierta'",
                new { cuenta.Id }, tx);
            await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "cerrar_cuenta_vacia", "cuentas", cuenta.Id,
                $"Cuenta «{cuenta.Nombre}» de la mesa «{nombreMesa}» cerrada en $0.00 al cerrar la mesa (sin consumos)");
        }

        await conn.ExecuteAsync(
            "UPDATE mesas SET estado = 'cerrada', cerrada_en = NOW() WHERE id = @mesaId", new { mesaId }, tx);

        // FOR SHARE: incluye lo que se capturó y cobró mientras se esperaba la mesa
        var total = await conn.ExecuteScalarAsync<decimal>(@"
            SELECT COALESCE(SUM(co.cantidad * co.precio_unitario), 0)
              FROM consumos co JOIN cuentas c ON c.id = co.cuenta_id
             WHERE c.mesa_id = @mesaId AND c.estado <> 'cancelada' AND co.estado = 'activo'
               FOR SHARE",
            new { mesaId }, tx);
        await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "cerrar_mesa", "mesas", mesaId,
            $"Mesa «{nombreMesa}» cerrada · total {total.ToString("0.00", CultureInfo.InvariantCulture)}" +
            (vacias.Count == 0 ? "" : $" · cuentas vacías cerradas: {string.Join(", ", vacias.Select(c => c.Nombre))}"));

        await tx.CommitAsync();
    }

    private sealed class MesaEstado
    {
        public string Nombre { get; set; } = "";
        public string Estado { get; set; } = "";
    }

    /// <summary>Fila de apoyo para revisar las cuentas abiertas al cerrar.</summary>
    private sealed class CuentaAbierta
    {
        public int Id { get; set; }
        public string Nombre { get; set; } = "";
    }

    private static async Task<(string NombreMesa, List<CuentaAbierta> Vacias)> ValidarCierreAsync(
        MySqlConnection conn, IDbTransaction tx, int mesaId, bool bloquear)
    {
        var bloqueo = bloquear ? " FOR UPDATE" : "";

        var mesa = await conn.QueryFirstOrDefaultAsync<MesaEstado>(
            "SELECT nombre, estado FROM mesas WHERE id = @mesaId" + bloqueo, new { mesaId }, tx);
        if (mesa is null)
            throw new ReglaNegocioException("Esa mesa ya no existe.");
        if (mesa.Estado != "abierta")
            throw new ReglaNegocioException($"La mesa «{mesa.Nombre}» ya está cerrada.");

        // Bloquear las cuentas abiertas impide que entre un consumo mientras se cierra
        var abiertas = (await conn.QueryAsync<CuentaAbierta>(@"
            SELECT id, nombre
              FROM cuentas
             WHERE mesa_id = @mesaId AND estado = 'abierta'
             ORDER BY abierta_en, id" + bloqueo, new { mesaId }, tx)).ToList();

        // Aparte y con FOR SHARE: una lectura normal (o una subconsulta de la anterior) vería los consumos
        // como estaban al empezar la transacción, sin la comanda que se guardó mientras se esperaba la mesa
        var sinCobrar = abiertas.Count == 0 ? [] : (await conn.QueryAsync<int>(
            "SELECT cuenta_id FROM consumos WHERE cuenta_id IN @ids AND estado = 'activo'" + (bloquear ? " FOR SHARE" : ""),
            new { ids = abiertas.Select(c => c.Id) }, tx)).ToHashSet();

        var conConsumos = abiertas.Where(c => sinCobrar.Contains(c.Id)).Select(c => $"«{c.Nombre}»").ToList();
        if (conConsumos.Count == 1)
            throw new ReglaNegocioException(
                $"No se puede cerrar la mesa «{mesa.Nombre}»: la cuenta {conConsumos[0]} tiene consumos sin cobrar.");
        if (conConsumos.Count > 1)
            throw new ReglaNegocioException(
                $"No se puede cerrar la mesa «{mesa.Nombre}»: las cuentas {string.Join(", ", conConsumos)} tienen consumos sin cobrar.");

        return (mesa.Nombre, abiertas);
    }
}
