using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Cuentas de una mesa: listar, agregar y quitar una vacía. (Se cobran en DatoPago; mover y cancelar consumos está en DatoConsumo.)
/// Las reglas del negocio lanzan ReglaNegocioException con un mensaje listo para mostrar.
/// </summary>
public class DatoCuenta
{
    private readonly DatabaseHelper _db;

    public DatoCuenta(DatabaseHelper db) => _db = db;

    /// <summary>
    /// Cuentas no canceladas de la mesa con su total: primero las abiertas, luego las ya pagadas (cerradas).
    /// </summary>
    public async Task<List<Cuenta>> ListarPorMesaAsync(int mesaId)
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Cuenta>(@"
            SELECT c.id, c.mesa_id, c.nombre, c.estado, c.abierta_en,
                   (SELECT COALESCE(SUM(co.cantidad * co.precio_unitario), 0)
                      FROM consumos co
                     WHERE co.cuenta_id = c.id AND co.estado = 'activo') AS total
              FROM cuentas c
             WHERE c.mesa_id = @mesaId AND c.estado <> 'cancelada'
             ORDER BY (c.estado = 'abierta') DESC, c.abierta_en, c.id", new { mesaId });
        return filas.ToList();
    }

    /// <summary>Agrega una cuenta a una mesa abierta. Devuelve el id de la cuenta.</summary>
    public async Task<int> AgregarAsync(int mesaId, string nombreCuenta, int actorId)
    {
        var nombre = ApoyoDatos.LimpiarNombre(nombreCuenta, "nombre de la cuenta");

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        // Bloquear la mesa evita agregar una cuenta mientras otro la cierra
        var mesa = await conn.QueryFirstOrDefaultAsync<Mesa>(
            "SELECT id, nombre FROM mesas WHERE id = @mesaId AND estado = 'abierta' FOR UPDATE", new { mesaId }, tx);
        if (mesa is null)
            throw new ReglaNegocioException("Esa mesa ya está cerrada. No se le pueden agregar cuentas.");

        // Igual que las mesas: "Juan" choca con "juan"; las cuentas ya pagadas no cuentan
        var existente = await conn.ExecuteScalarAsync<string?>(
            "SELECT nombre FROM cuentas WHERE mesa_id = @mesaId AND estado = 'abierta' AND nombre = @nombre LIMIT 1",
            new { mesaId, nombre }, tx);
        if (existente is not null)
            throw new ReglaNegocioException($"La mesa «{mesa.Nombre}» ya tiene una cuenta abierta llamada «{existente}».");

        int cuentaId;
        try
        {
            await conn.ExecuteAsync(
                "INSERT INTO cuentas (mesa_id, nombre, usuario_id) VALUES (@mesaId, @nombre, @actorId)",
                new { mesaId, nombre, actorId }, tx);
            cuentaId = (int)await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            // Respaldo: el índice único del esquema es la última barrera
            throw new ReglaNegocioException($"La mesa «{mesa.Nombre}» ya tiene una cuenta abierta llamada «{nombre}».");
        }

        await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "agregar_cuenta", "cuentas", cuentaId,
            $"Cuenta «{nombre}» agregada a la mesa «{mesa.Nombre}»");

        await tx.CommitAsync();
        return cuentaId;
    }

    /// <summary>Motivo que el esquema exige a una cuenta cancelada (ck_cuentas_cancelacion).</summary>
    public const string MotivoQuitar = "Cuenta agregada por error";

    private sealed class EstadoNombre
    {
        public string Nombre { get; set; } = "";
        public string Estado { get; set; } = "";
    }

    /// <summary>
    /// Quita de la mesa una cuenta abierta sin consumos activos: pasa a 'cancelada' (nada se borra) y libera su nombre.
    /// No se permite si es la única cuenta abierta de una mesa sin cuentas pagadas: para eso está "Cerrar mesa".
    /// Bloquea mesa y luego cuenta (el mismo orden que capturar, cobrar y cerrar mesa).
    /// </summary>
    public async Task QuitarAsync(int cuentaId, int actorId)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        var mesaId = await conn.ExecuteScalarAsync<int?>(
            "SELECT mesa_id FROM cuentas WHERE id = @cuentaId", new { cuentaId }, tx);
        if (mesaId is null)
            throw new ReglaNegocioException("Esa cuenta ya no existe.");

        var mesa = await conn.QueryFirstAsync<EstadoNombre>(
            "SELECT nombre, estado FROM mesas WHERE id = @mesaId FOR UPDATE", new { mesaId }, tx);
        if (mesa.Estado != "abierta")
            throw new ReglaNegocioException($"La mesa «{mesa.Nombre}» ya está cerrada.");

        var cuenta = await conn.QueryFirstAsync<EstadoNombre>(
            "SELECT nombre, estado FROM cuentas WHERE id = @cuentaId FOR UPDATE", new { cuentaId }, tx);
        if (cuenta.Estado != "abierta")
            throw new ReglaNegocioException(cuenta.Estado == "cerrada"
                ? $"La cuenta «{cuenta.Nombre}» ya está pagada. No se puede quitar."
                : $"La cuenta «{cuenta.Nombre}» ya se había quitado.");

        // FOR SHARE en los dos conteos: una lectura normal vería la base como estaba al empezar la transacción,
        // sin la comanda guardada ni la cuenta quitada mientras se esperaba la mesa
        var activos = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM consumos WHERE cuenta_id = @cuentaId AND estado = 'activo' FOR SHARE", new { cuentaId }, tx);
        if (activos > 0)
            throw new ReglaNegocioException(
                $"La cuenta «{cuenta.Nombre}» ya tiene consumos (los capturaron desde otra ventana). No se quitó.");

        var otras = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM cuentas WHERE mesa_id = @mesaId AND id <> @cuentaId AND estado IN ('abierta','cerrada') FOR SHARE",
            new { mesaId, cuentaId }, tx);
        if (otras == 0)
            throw new ReglaNegocioException(
                $"«{cuenta.Nombre}» es la única cuenta de la mesa «{mesa.Nombre}». Si la mesa se abrió por error, usa «Cerrar mesa».");

        await conn.ExecuteAsync(@"
            UPDATE cuentas
               SET estado = 'cancelada', cerrada_en = NOW(), cancelada_por = @actorId, motivo_cancelacion = @motivo
             WHERE id = @cuentaId", new { actorId, motivo = MotivoQuitar, cuentaId }, tx);

        await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "quitar_cuenta", "cuentas", cuentaId,
            $"Cuenta «{cuenta.Nombre}» quitada de la mesa «{mesa.Nombre}» · motivo: {MotivoQuitar}");

        await tx.CommitAsync();
    }
}
