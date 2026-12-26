using System.Data;
using System.Globalization;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Catálogo de productos y categorías. Alta, edición y activación solo las hace el dueño.
/// Nada se borra: los productos se activan o desactivan.
/// Las reglas del negocio lanzan ReglaNegocioException con un mensaje listo para mostrar.
/// </summary>
public class DatoProducto
{
    private const decimal MontoMaximo = 99_999_999.99m;   // límite de DECIMAL(10,2)

    private readonly DatabaseHelper _db;

    public DatoProducto(DatabaseHelper db) => _db = db;

    // =====================================================================
    // Consultas
    // =====================================================================

    public async Task<List<Producto>> ListarAsync()
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Producto>(@"
            SELECT p.id, p.codigo_barras, p.nombre, p.categoria_id, c.nombre AS categoria_nombre,
                   p.precio_venta, p.costo, p.activo
            FROM productos p
            JOIN categorias c ON c.id = p.categoria_id
            ORDER BY p.activo DESC, c.nombre, p.nombre");
        return filas.ToList();
    }

    /// <summary>Productos activos para la captura de comandas, por categoría y nombre.</summary>
    public async Task<List<Producto>> ListarActivosAsync()
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Producto>(@"
            SELECT p.id, p.codigo_barras, p.nombre, p.categoria_id, c.nombre AS categoria_nombre,
                   p.precio_venta, p.costo, p.activo
            FROM productos p
            JOIN categorias c ON c.id = p.categoria_id
            WHERE p.activo = 1
            ORDER BY c.nombre, p.nombre");
        return filas.ToList();
    }

    /// <summary>
    /// Producto con ese código de barras, activo o no (para poder decir "existe pero está inactivo").
    /// Null si ningún producto lo tiene.
    /// </summary>
    public async Task<Producto?> BuscarPorCodigoAsync(string codigo)
    {
        await using var conn = _db.ObtenerConexion();
        return await conn.QueryFirstOrDefaultAsync<Producto>(@"
            SELECT p.id, p.codigo_barras, p.nombre, p.categoria_id, c.nombre AS categoria_nombre,
                   p.precio_venta, p.costo, p.activo
            FROM productos p
            JOIN categorias c ON c.id = p.categoria_id
            WHERE p.codigo_barras = @codigo", new { codigo = codigo.Trim() });
    }

    public async Task<List<string>> ListarCategoriasAsync()
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<string>(
            "SELECT nombre FROM categorias WHERE activa = 1 ORDER BY nombre");
        return filas.ToList();
    }

    // =====================================================================
    // Alta y edición (solo dueño)
    // =====================================================================

    /// <summary>
    /// Crea el producto (Id = 0) o lo edita. La categoría se busca por nombre: se crea si no existe
    /// y se reactiva si estaba inactiva.
    /// Devuelve el id del producto.
    /// </summary>
    public async Task<int> GuardarAsync(Producto producto, int actorId)
    {
        var nombre = producto.Nombre.Trim();
        var categoria = producto.CategoriaNombre.Trim();
        var codigo = string.IsNullOrWhiteSpace(producto.CodigoBarras) ? null : producto.CodigoBarras.Trim();
        var precio = producto.PrecioVenta;
        var costo = producto.Costo;

        ValidarTexto(nombre, "nombre del producto", 2, 100);
        ValidarTexto(categoria, "nombre de la categoría", 2, 60);
        if (codigo is not null && codigo.Length > 50)
            throw new ReglaNegocioException("El código de barras no puede pasar de 50 caracteres.");
        ValidarMonto(precio, "precio");
        ValidarMonto(costo, "costo");

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Un guardado de producto a la vez: el nombre no tiene índice único y dos altas simultáneas lo repetirían.
        // Se bloquean todas las categorías (no solo la elegida: el nombre es único en todo el catálogo) y se sueltan
        // al terminar la transacción. Debe ir antes de cualquier otra lectura para ver lo que guardó el anterior.
        await conn.ExecuteAsync("SELECT id FROM categorias ORDER BY id FOR UPDATE", transaction: tx);
        await ExigirDuenoAsync(conn, tx, actorId);

        // Únicos. La intercalación de la BD ignora mayúsculas y acentos: "Café" choca con "cafe".
        // Se compara contra todos, también los inactivos: nada se borra.
        var mismoNombre = await conn.QueryFirstOrDefaultAsync<Producto>(
            "SELECT id, nombre, activo FROM productos WHERE nombre = @nombre AND id <> @id LIMIT 1",
            new { nombre, id = producto.Id }, tx);
        if (mismoNombre is not null)
            throw new ReglaNegocioException(mismoNombre.Activo
                ? $"Ya existe un producto llamado «{mismoNombre.Nombre}»."
                : $"Ya existe un producto inactivo llamado «{mismoNombre.Nombre}». Actívalo en lugar de crear otro.");

        if (codigo is not null)
        {
            var mismoCodigo = await conn.QueryFirstOrDefaultAsync<string?>(
                "SELECT nombre FROM productos WHERE codigo_barras = @codigo AND id <> @id LIMIT 1",
                new { codigo, id = producto.Id }, tx);
            if (mismoCodigo is not null)
                throw new ReglaNegocioException($"Ese código de barras ya lo tiene «{mismoCodigo}».");
        }

        var categoriaId = await ObtenerOCrearCategoriaAsync(conn, tx, categoria, actorId);

        int id;
        try
        {
            id = producto.Id == 0
                ? await CrearAsync(conn, tx, nombre, categoriaId, categoria, precio, costo, codigo, actorId)
                : await EditarAsync(conn, tx, producto.Id, nombre, categoriaId, categoria, precio, costo, codigo, actorId);
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            // Respaldo por si otro guardado se adelantó entre la validación y el INSERT/UPDATE
            throw new ReglaNegocioException("Ese código de barras ya lo tiene otro producto. Revisa la lista e intenta de nuevo.");
        }

        await tx.CommitAsync();
        return id;
    }

    private static async Task<int> CrearAsync(MySqlConnection conn, IDbTransaction tx, string nombre,
        int categoriaId, string categoria, decimal precio, decimal costo, string? codigo, int actorId)
    {
        await conn.ExecuteAsync(
            "INSERT INTO productos (codigo_barras, nombre, categoria_id, precio_venta, costo) " +
            "VALUES (@codigo, @nombre, @categoriaId, @precio, @costo)",
            new { codigo, nombre, categoriaId, precio, costo }, tx);
        var id = (int)await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);

        await RegistrarBitacoraAsync(conn, tx, actorId, "crear_producto", "productos", id,
            $"Producto creado: {nombre} · {categoria} · precio {Dinero(precio)} · costo {Dinero(costo)}" +
            (codigo is null ? "" : $" · código {codigo}"));
        return id;
    }

    private static async Task<int> EditarAsync(MySqlConnection conn, IDbTransaction tx, int id, string nombre,
        int categoriaId, string categoria, decimal precio, decimal costo, string? codigo, int actorId)
    {
        var antes = await conn.QueryFirstOrDefaultAsync<Producto>(@"
            SELECT p.id, p.codigo_barras, p.nombre, p.categoria_id, c.nombre AS categoria_nombre,
                   p.precio_venta, p.costo, p.activo
            FROM productos p JOIN categorias c ON c.id = p.categoria_id
            WHERE p.id = @id FOR UPDATE", new { id }, tx);
        if (antes is null) throw new ReglaNegocioException("Ese producto ya no existe.");

        // Cambios que no son de precio ni costo (string.Equals ordinal: un cambio de acentos también cuenta)
        var otros = new List<string>();
        if (!string.Equals(antes.Nombre, nombre, StringComparison.Ordinal))
            otros.Add($"nombre «{antes.Nombre}» → «{nombre}»");
        if (antes.CategoriaId != categoriaId)
            otros.Add($"categoría «{antes.CategoriaNombre}» → «{categoria}»");
        if (!string.Equals(antes.CodigoBarras, codigo, StringComparison.Ordinal))
            otros.Add($"código {antes.CodigoBarras ?? "(sin código)"} → {codigo ?? "(sin código)"}");

        var cambioPrecio = antes.PrecioVenta != precio;
        var cambioCosto = antes.Costo != costo;
        if (otros.Count == 0 && !cambioPrecio && !cambioCosto) return id;   // nada que guardar

        await conn.ExecuteAsync(
            "UPDATE productos SET codigo_barras = @codigo, nombre = @nombre, categoria_id = @categoriaId, " +
            "precio_venta = @precio, costo = @costo WHERE id = @id",
            new { codigo, nombre, categoriaId, precio, costo, id }, tx);

        if (cambioPrecio)
            await RegistrarBitacoraAsync(conn, tx, actorId, "cambiar_precio", "productos", id,
                $"{nombre}: precio {Dinero(antes.PrecioVenta)} → {Dinero(precio)}");
        if (cambioCosto)
            await RegistrarBitacoraAsync(conn, tx, actorId, "cambiar_costo", "productos", id,
                $"{nombre}: costo {Dinero(antes.Costo)} → {Dinero(costo)}");
        if (otros.Count > 0)
            await RegistrarBitacoraAsync(conn, tx, actorId, "editar_producto", "productos", id,
                string.Join(" · ", otros));
        return id;
    }

    private static async Task<int> ObtenerOCrearCategoriaAsync(MySqlConnection conn, IDbTransaction tx,
        string nombre, int actorId)
    {
        // Igual que los productos: "bebidas" encuentra "Bebidas"
        var id = await conn.ExecuteScalarAsync<int?>(
            "SELECT id FROM categorias WHERE nombre = @nombre FOR UPDATE", new { nombre }, tx);
        if (id is not null)
        {
            // El formulario solo lista las activas; si escribieron una inactiva, se reactiva
            var reactivadas = await conn.ExecuteAsync(
                "UPDATE categorias SET activa = 1 WHERE id = @id AND activa = 0", new { id }, tx);
            if (reactivadas > 0)
                await RegistrarBitacoraAsync(conn, tx, actorId, "activar_categoria", "categorias", id.Value,
                    $"Categoría reactivada: {nombre}");
            return id.Value;
        }

        await conn.ExecuteAsync("INSERT INTO categorias (nombre) VALUES (@nombre)", new { nombre }, tx);
        var nuevoId = (int)await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);
        await RegistrarBitacoraAsync(conn, tx, actorId, "crear_categoria", "categorias", nuevoId,
            $"Categoría creada: {nombre}");
        return nuevoId;
    }

    // =====================================================================
    // Activar / desactivar (solo dueño)
    // =====================================================================

    public async Task CambiarActivoAsync(int productoId, bool activo, int actorId)
    {
        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ExigirDuenoAsync(conn, tx, actorId);

        var nombre = await conn.ExecuteScalarAsync<string?>(
            "SELECT nombre FROM productos WHERE id = @productoId FOR UPDATE", new { productoId }, tx);
        if (nombre is null) throw new ReglaNegocioException("Ese producto ya no existe.");

        await conn.ExecuteAsync("UPDATE productos SET activo = @activo WHERE id = @productoId",
            new { productoId, activo }, tx);
        await RegistrarBitacoraAsync(conn, tx, actorId,
            activo ? "activar_producto" : "desactivar_producto", "productos", productoId,
            (activo ? "Activado: " : "Desactivado: ") + nombre);
        await tx.CommitAsync();
    }

    // =====================================================================
    // Apoyo
    // =====================================================================

    private static void ValidarTexto(string texto, string campo, int minimo, int maximo)
    {
        if (texto.Length < minimo || texto.Length > maximo)
            throw new ReglaNegocioException($"El {campo} debe tener entre {minimo} y {maximo} caracteres.");
    }

    private static void ValidarMonto(decimal monto, string campo)
    {
        if (monto < 0)
            throw new ReglaNegocioException($"El {campo} no puede ser negativo.");
        if (monto > MontoMaximo)
            throw new ReglaNegocioException($"El {campo} es demasiado grande.");
        if (decimal.Round(monto, 2) != monto)
            throw new ReglaNegocioException($"El {campo} solo puede tener dos decimales (centavos).");
    }

    private static string Dinero(decimal monto) => "$" + monto.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Comprueba en la base de datos que quien pide el cambio es un dueño activo.</summary>
    private static async Task ExigirDuenoAsync(MySqlConnection conn, IDbTransaction tx, int actorId)
    {
        var rol = await conn.ExecuteScalarAsync<string?>(
            "SELECT rol FROM usuarios WHERE id = @actorId AND activo = 1", new { actorId }, tx);
        if (rol != "dueno")
            throw new ReglaNegocioException("Solo el dueño puede modificar productos.");
    }

    private static Task RegistrarBitacoraAsync(MySqlConnection conn, IDbTransaction tx,
        int usuarioId, string accion, string entidad, long entidadId, string detalle)
        => conn.ExecuteAsync(
            "INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle) " +
            "VALUES (@usuarioId, @accion, @entidad, @entidadId, @detalle)",
            new { usuarioId, accion, entidad, entidadId, detalle = detalle.Length > 500 ? detalle[..500] : detalle },
            tx);
}
