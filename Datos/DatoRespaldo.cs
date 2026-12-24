using System.Globalization;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Lo que el respaldo necesita de la base: permisos, datos de conexión y su registro en la bitácora.
/// El archivo lo hace y lo comprueba Logica/ServicioRespaldo.
/// </summary>
public class DatoRespaldo
{
    private const int HorasAlertaPredeterminadas = 24;
    private readonly DatabaseHelper _db;

    public DatoRespaldo(DatabaseHelper db) => _db = db;

    /// <summary>Fecha del último respaldo que llegó a la USB y horas para avisar (configuracion: respaldo_alerta_horas).</summary>
    public async Task<EstadoRespaldo> ObtenerEstadoAsync()
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        var ultimo = await conn.ExecuteScalarAsync<DateTime?>(
            "SELECT MAX(creado_en) FROM bitacora WHERE accion = 'respaldo_usb'");
        var valor = await conn.ExecuteScalarAsync<string?>(
            "SELECT valor FROM configuracion WHERE clave = 'respaldo_alerta_horas'");
        var valido = int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out var horas) && horas > 0;
        return new EstadoRespaldo(ultimo, valido ? horas : HorasAlertaPredeterminadas);
    }

    /// <summary>
    /// Comprueba que quien lo pide siga activo (cajero o dueño) y reúne lo necesario para respaldar.
    /// actorId null = al salir desde el login, sin nadie en sesión: se permite y queda en la bitácora sin usuario.
    /// </summary>
    public async Task<OrigenRespaldo> PrepararAsync(int? actorId)
    {
        await using var conn = _db.ObtenerConexion();
        // Se lee antes de abrir: al abrir, MySqlConnector quita la contraseña de ConnectionString
        var cadena = new MySqlConnectionStringBuilder(conn.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (actorId is { } id) await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, id);
        var carpeta = await conn.ExecuteScalarAsync<string>("SELECT @@basedir", transaction: tx) ?? "";
        var tablas = (await conn.QueryAsync<string>(
            "SELECT table_name FROM information_schema.tables " +
            "WHERE table_schema = DATABASE() AND table_type = 'BASE TABLE'", transaction: tx)).ToList();
        await tx.CommitAsync();
        return new OrigenRespaldo(cadena.Server, cadena.Port, cadena.Database, cadena.UserID, cadena.Password,
            carpeta, tablas);
    }

    public Task RegistrarUsbAsync(int? actorId, string detalle) => RegistrarAsync(actorId, "respaldo_usb", detalle);

    /// <summary>Solo quedó la copia en la computadora: no cuenta para el aviso de respaldo vencido.</summary>
    public Task RegistrarLocalAsync(int? actorId, string detalle) => RegistrarAsync(actorId, "respaldo_local", detalle);

    public Task RegistrarFallidoAsync(int? actorId, string detalle) => RegistrarAsync(actorId, "respaldo_fallido", detalle);

    private async Task RegistrarAsync(int? actorId, string accion, string detalle)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, accion, "respaldos", null, detalle);
        await tx.CommitAsync();
    }

    /// <summary>Últimos intentos, correctos y fallidos (solo dueño).</summary>
    public async Task<List<RegistroRespaldo>> ListarHistorialAsync(int actorId)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirDuenoAsync(conn, tx, actorId, "Solo el dueño puede ver el historial de respaldos.");
        var lista = (await conn.QueryAsync<RegistroRespaldo>(@"
            SELECT b.creado_en, b.accion, u.nombre AS usuario, b.detalle
              FROM bitacora b LEFT JOIN usuarios u ON u.id = b.usuario_id
             WHERE b.accion IN ('respaldo_usb', 'respaldo_local', 'respaldo_fallido')
             ORDER BY b.id DESC LIMIT 60", transaction: tx)).ToList();
        await tx.CommitAsync();
        return lista;
    }
}
