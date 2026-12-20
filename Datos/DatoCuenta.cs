using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Cuentas de una mesa: listar y agregar. (Se cobran en DatoPago; mover y cancelar consumos está en DatoConsumo.)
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
}
