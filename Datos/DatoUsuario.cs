using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Acceso a usuarios, validación del PIN y administración de usuarios.
/// Los errores de base de datos NO se silencian: llegan a la pantalla.
/// Las reglas del negocio lanzan ReglaNegocioException con un mensaje listo para mostrar.
/// </summary>
public class DatoUsuario
{
    private readonly DatabaseHelper _db;

    public DatoUsuario(DatabaseHelper db) => _db = db;

    // Fila interna con el dato extra del bloqueo
    private sealed class FilaLogin : Usuario
    {
        public long SegundosBloqueo { get; set; }
    }

    // =====================================================================
    // Login
    // =====================================================================

    public async Task<bool> HayUsuariosAsync()
    {
        await using var conn = _db.ObtenerConexion();
        return await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM usuarios") > 0;
    }

    public async Task<List<Usuario>> ListarActivosAsync()
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Usuario>(
            "SELECT id, nombre, rol, activo FROM usuarios WHERE activo = 1 " +
            "ORDER BY (rol = 'dueno') DESC, nombre");
        return filas.ToList();
    }

    public async Task<ResultadoLogin> ValidarPinAsync(int usuarioId, string pin)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        const string sqlUsuario = @"
            SELECT id, nombre, pin_hash, rol, activo, intentos_fallidos,
                   CASE WHEN bloqueado_hasta IS NOT NULL AND bloqueado_hasta > NOW()
                        THEN TIMESTAMPDIFF(SECOND, NOW(), bloqueado_hasta) ELSE 0 END AS segundos_bloqueo
            FROM usuarios
            WHERE id = @usuarioId AND activo = 1
            FOR UPDATE";

        var fila = await conn.QueryFirstOrDefaultAsync<FilaLogin>(sqlUsuario, new { usuarioId }, tx);

        if (fila is null)
        {
            await tx.RollbackAsync();
            return ResultadoLogin.Fallo("Ese usuario ya no está disponible.");
        }

        if (fila.SegundosBloqueo > 0)
        {
            await tx.CommitAsync();
            return ResultadoLogin.Fallo($"Usuario bloqueado. Intenta de nuevo en {fila.SegundosBloqueo} segundos.");
        }

        if (HashPin.Verificar(pin, fila.PinHash))
        {
            await conn.ExecuteAsync(
                "UPDATE usuarios SET intentos_fallidos = 0, bloqueado_hasta = NULL WHERE id = @usuarioId",
                new { usuarioId }, tx);
            await tx.CommitAsync();

            // Se devuelve una copia sin el hash
            return ResultadoLogin.Ok(new Usuario
            {
                Id = fila.Id,
                Nombre = fila.Nombre,
                Rol = fila.Rol,
                Activo = fila.Activo
            });
        }

        var maxIntentos = await LeerEnteroAsync(conn, tx, "pin_max_intentos", 5);
        var minutosBloqueo = await LeerEnteroAsync(conn, tx, "pin_bloqueo_minutos", 1);
        var intentos = fila.IntentosFallidos + 1;

        if (intentos >= maxIntentos)
        {
            await conn.ExecuteAsync(
                "UPDATE usuarios SET intentos_fallidos = 0, " +
                "bloqueado_hasta = DATE_ADD(NOW(), INTERVAL @minutosBloqueo MINUTE) WHERE id = @usuarioId",
                new { usuarioId, minutosBloqueo }, tx);
            await RegistrarBitacoraAsync(conn, tx, usuarioId, "bloqueo_pin", usuarioId,
                "Bloqueo temporal por intentos fallidos");
            await tx.CommitAsync();
            return ResultadoLogin.Fallo($"Demasiados intentos. Usuario bloqueado {minutosBloqueo} minuto(s).");
        }

        await conn.ExecuteAsync(
            "UPDATE usuarios SET intentos_fallidos = @intentos WHERE id = @usuarioId",
            new { usuarioId, intentos }, tx);
        await tx.CommitAsync();
        return ResultadoLogin.Fallo($"PIN incorrecto. Intentos restantes: {maxIntentos - intentos}.");
    }

    /// <summary>Dueños que pueden autorizar una cancelación.</summary>
    public async Task<List<Usuario>> ListarDuenosActivosAsync()
        => (await ListarActivosAsync()).Where(u => u.EsDueno).ToList();

    /// <summary>
    /// Valida el PIN de un dueño activo para autorizar una operación. Cuenta intentos y bloquea igual que el login.
    /// Un usuario que no es dueño se rechaza sin revisar el PIN ni contar el intento.
    /// </summary>
    public async Task<ResultadoLogin> ValidarPinDuenoAsync(int usuarioId, string pin)
    {
        if ((await ListarDuenosActivosAsync()).All(d => d.Id != usuarioId))
            return ResultadoLogin.Fallo("Solo un dueño activo puede autorizar la cancelación.");
        return await ValidarPinAsync(usuarioId, pin);
    }

    /// <summary>Crea al dueño. Solo funciona mientras no exista ningún usuario.</summary>
    public async Task CrearDuenoAsync(string nombre, string pin)
    {
        nombre = nombre.Trim();
        ValidarNombre(nombre);
        ValidarPin(pin);
        var hash = HashPin.Crear(pin);

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var filas = await conn.ExecuteAsync(
            "INSERT INTO usuarios (nombre, pin_hash, rol) " +
            "SELECT @nombre, @hash, 'dueno' FROM DUAL WHERE NOT EXISTS (SELECT 1 FROM usuarios)",
            new { nombre, hash }, tx);

        if (filas == 0)
            throw new ReglaNegocioException("Ya existen usuarios. El dueño solo se crea en el primer uso.");

        // El propio dueño queda como autor: todavía no hay nadie más
        var nuevoId = await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);
        await RegistrarBitacoraAsync(conn, tx, (int)nuevoId, "crear_usuario", nuevoId,
            $"Dueño creado en el primer uso: {nombre}");
        await tx.CommitAsync();
    }

    // =====================================================================
    // Administración de usuarios (solo dueño)
    // =====================================================================

    public async Task<List<Usuario>> ListarTodosAsync()
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Usuario>(
            "SELECT id, nombre, rol, activo FROM usuarios " +
            "ORDER BY (rol = 'dueno') DESC, activo DESC, nombre");
        return filas.ToList();
    }

    public async Task CrearCajeroAsync(string nombre, string pin, int actorId)
    {
        nombre = nombre.Trim();
        ValidarNombre(nombre);
        ValidarPin(pin);
        var hash = HashPin.Crear(pin);

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ExigirDuenoAsync(conn, tx, actorId);

        try
        {
            await conn.ExecuteAsync(
                "INSERT INTO usuarios (nombre, pin_hash, rol) VALUES (@nombre, @hash, 'cajero')",
                new { nombre, hash }, tx);
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            throw new ReglaNegocioException("Ya existe un usuario con ese nombre.");
        }

        var nuevoId = await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);
        await RegistrarBitacoraAsync(conn, tx, actorId, "crear_usuario", nuevoId, $"Cajero creado: {nombre}");
        await tx.CommitAsync();
    }

    public async Task CambiarPinAsync(int usuarioId, string pin, int actorId)
    {
        ValidarPin(pin);
        var hash = HashPin.Crear(pin);

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ExigirDuenoAsync(conn, tx, actorId);

        // Cambiar el PIN también quita cualquier bloqueo
        var filas = await conn.ExecuteAsync(
            "UPDATE usuarios SET pin_hash = @hash, intentos_fallidos = 0, bloqueado_hasta = NULL WHERE id = @usuarioId",
            new { hash, usuarioId }, tx);
        if (filas == 0) throw new ReglaNegocioException("Ese usuario ya no existe.");

        // Nunca se registra el PIN, solo que se cambió
        await RegistrarBitacoraAsync(conn, tx, actorId, "cambiar_pin", usuarioId, "PIN actualizado");
        await tx.CommitAsync();
    }

    public async Task CambiarActivoAsync(int usuarioId, bool activo, int actorId)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Primero se bloquean los dueños, siempre en el mismo orden: si dos se desactivan entre sí a la vez,
        // el segundo espera y ya ve el cambio del primero. Debe ir antes de cualquier otra lectura.
        await conn.ExecuteAsync("SELECT id FROM usuarios WHERE rol = 'dueno' ORDER BY id FOR UPDATE", transaction: tx);
        await ExigirDuenoAsync(conn, tx, actorId);

        var objetivo = await conn.QueryFirstOrDefaultAsync<Usuario>(
            "SELECT id, nombre, rol, activo FROM usuarios WHERE id = @usuarioId FOR UPDATE",
            new { usuarioId }, tx);
        if (objetivo is null) throw new ReglaNegocioException("Ese usuario ya no existe.");

        if (!activo)
        {
            if (usuarioId == actorId)
                throw new ReglaNegocioException("No puedes desactivarte a ti mismo.");

            if (objetivo.EsDueno)
            {
                var otrosDuenos = await conn.ExecuteScalarAsync<long>(
                    "SELECT COUNT(*) FROM usuarios WHERE rol = 'dueno' AND activo = 1 AND id <> @usuarioId",
                    new { usuarioId }, tx);
                if (otrosDuenos == 0)
                    throw new ReglaNegocioException("Debe quedar al menos un dueño activo.");
            }
        }

        await conn.ExecuteAsync("UPDATE usuarios SET activo = @activo WHERE id = @usuarioId",
            new { usuarioId, activo }, tx);
        await RegistrarBitacoraAsync(conn, tx, actorId,
            activo ? "activar_usuario" : "desactivar_usuario", usuarioId,
            (activo ? "Activado: " : "Desactivado: ") + objetivo.Nombre);
        await tx.CommitAsync();
    }

    // =====================================================================
    // Apoyo
    // =====================================================================

    private static void ValidarNombre(string nombre)
    {
        if (nombre.Length < 2 || nombre.Length > 60)
            throw new ReglaNegocioException("El nombre debe tener entre 2 y 60 caracteres.");
    }

    private static void ValidarPin(string pin)
    {
        if (!Regex.IsMatch(pin, "^[0-9]{4,6}$"))
            throw new ReglaNegocioException("El PIN debe tener de 4 a 6 números.");
    }

    /// <summary>Comprueba en la base de datos que quien pide el cambio es un dueño activo.</summary>
    private static async Task ExigirDuenoAsync(MySqlConnection conn, IDbTransaction tx, int actorId)
    {
        var rol = await conn.ExecuteScalarAsync<string?>(
            "SELECT rol FROM usuarios WHERE id = @actorId AND activo = 1", new { actorId }, tx);
        if (rol != "dueno")
            throw new ReglaNegocioException("Solo el dueño puede administrar usuarios.");
    }

    private static Task RegistrarBitacoraAsync(MySqlConnection conn, IDbTransaction tx,
        int usuarioId, string accion, long entidadId, string detalle)
        => conn.ExecuteAsync(
            "INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle) " +
            "VALUES (@usuarioId, @accion, 'usuarios', @entidadId, @detalle)",
            new { usuarioId, accion, entidadId, detalle }, tx);

    private static async Task<int> LeerEnteroAsync(MySqlConnection conn, IDbTransaction tx, string clave, int porDefecto)
    {
        var valor = await conn.ExecuteScalarAsync<string?>(
            "SELECT valor FROM configuracion WHERE clave = @clave", new { clave }, tx);
        return int.TryParse(valor, out var n) ? n : porDefecto;
    }
}
