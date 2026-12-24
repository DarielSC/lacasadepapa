using System.Data;
using Dapper;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>Piezas comunes de las clases Dato* de mesas y cuentas.</summary>
internal static class ApoyoDatos
{
    /// <summary>Largo máximo de los nombres de mesa y cuenta (VARCHAR(60) en el esquema).</summary>
    public const int LargoNombre = 60;

    /// <summary>Quita espacios de los extremos y valida el largo. Devuelve el nombre limpio.</summary>
    public static string LimpiarNombre(string? texto, string campo)
    {
        var nombre = (texto ?? "").Trim();
        if (nombre.Length == 0)
            throw new ReglaNegocioException($"Escribe el {campo}.");
        if (nombre.Length > LargoNombre)
            throw new ReglaNegocioException($"El {campo} no puede pasar de {LargoNombre} caracteres.");
        return nombre;
    }

    /// <summary>Comprueba en la base de datos que quien hace la operación es un usuario activo (cajero o dueño).</summary>
    public static async Task ExigirUsuarioActivoAsync(MySqlConnection conn, IDbTransaction tx, int actorId)
    {
        var activo = await conn.ExecuteScalarAsync<int?>(
            "SELECT 1 FROM usuarios WHERE id = @actorId AND activo = 1", new { actorId }, tx);
        if (activo is null)
            throw new ReglaNegocioException("Tu usuario ya no está activo. Cierra sesión y vuelve a entrar.");
    }

    /// <summary>Comprueba en la base de datos que quien hace la operación es un dueño activo.</summary>
    public static async Task ExigirDuenoAsync(MySqlConnection conn, IDbTransaction tx, int actorId, string mensaje)
    {
        var rol = await conn.ExecuteScalarAsync<string?>(
            "SELECT rol FROM usuarios WHERE id = @actorId AND activo = 1", new { actorId }, tx);
        if (rol != "dueno")
            throw new ReglaNegocioException(mensaje);
    }

    public static Task RegistrarBitacoraAsync(MySqlConnection conn, IDbTransaction tx,
        int? usuarioId, string accion, string entidad, long? entidadId, string detalle)
        => conn.ExecuteAsync(
            "INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle) " +
            "VALUES (@usuarioId, @accion, @entidad, @entidadId, @detalle)",
            new { usuarioId, accion, entidad, entidadId, detalle = detalle.Length > 500 ? detalle[..500] : detalle },
            tx);
}
