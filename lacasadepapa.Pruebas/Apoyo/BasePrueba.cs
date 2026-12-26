using Dapper;
using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Pruebas;

/// <summary>Prepara cada servidor. Borrar y recrear solo se permite en los desechables.</summary>
public static class Preparacion
{
    public static async Task RecrearVaciaAsync(Servidor s, string baseDatos = "lacasadepapa")
    {
        if (!s.Desechable || s.Puerto is not (3308 or 3309 or 3310))
            throw new InvalidOperationException($"No se permite recrear la base en {s.Nombre}.");
        await using var conn = new MySqlConnection(s.CadenaRoot(null));
        await conn.ExecuteAsync($"DROP DATABASE IF EXISTS `{baseDatos}`; " +
                                $"CREATE DATABASE `{baseDatos}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci");
    }

    /// <summary>Script 05 sin modificar el archivo y, solo en Docker, el mismo usuario y permisos para conexiones de fuera.</summary>
    public static async Task CrearUsuarioAppAsync(Servidor s)
    {
        (await ClienteMySql.ScriptAsync(s, "05_usuario_app.sql", null,
            ("SET @contrasena = 'CAMBIAR_AQUI'", $"SET @contrasena = '{s.ClaveApp}'"))).Correcto();
        if (s.HostApp == "%") await CrearLimitadoAsync(s, "%");
    }

    /// <summary>Los mismos permisos que da el script 05: SELECT, INSERT y UPDATE.</summary>
    public static async Task CrearLimitadoAsync(Servidor s, string host)
    {
        await using var conn = new MySqlConnection(s.CadenaRoot(null));
        await conn.ExecuteAsync(
            $"CREATE USER IF NOT EXISTS '{s.App}'@'{host}' IDENTIFIED BY '{s.ClaveApp}'; " +
            $"ALTER USER '{s.App}'@'{host}' IDENTIFIED BY '{s.ClaveApp}'; " +
            $"GRANT SELECT, INSERT, UPDATE ON lacasadepapa.* TO '{s.App}'@'{host}'");
    }

    /// <summary>01 → 05 → dueño creado por la aplicación → 03, como la forma B de INSTALACION.txt.</summary>
    public static async Task DesdeCeroAsync(Servidor s)
    {
        await RecrearVaciaAsync(s);
        (await ClienteMySql.ScriptAsync(s, "01_esquema_lacasadepapa.sql")).Correcto();
        await CrearUsuarioAppAsync(s);
        await new ContenedorDatos(s.CadenaApp()).Usuarios.CrearDuenoAsync("Dueño Inicial", "2468");
        (await ClienteMySql.ScriptAsync(s, "03_menu_real.sql")).Correcto();
    }

    /// <summary>Restaura el respaldo real de Dariel y crea el usuario limitado.</summary>
    public static async Task CopiaRealAsync(Servidor s)
    {
        await RecrearVaciaAsync(s);
        (await ClienteMySql.ScriptAsync(s, "backup-para-claudecode.sql", "lacasadepapa")).Correcto();
        await CrearUsuarioAppAsync(s);
    }
}

/// <summary>
/// Base lista para las pruebas de datos y de ViewModels: la aplicación entra con el usuario limitado
/// y root solo prepara o revisa. Se prepara una vez por corrida.
/// </summary>
public abstract class PruebaConBase : IAsyncLifetime
{
    public const string PinDueno = "1357", PinCajero = "2468";
    private static readonly Lazy<Task> Lista = new(PrepararAsync);
    private static string _hashDueno = "", _hashCajero = "";
    private static int _consecutivo;

    protected static Servidor Servidor => Ajustes.ParaDatos;
    protected static ContenedorDatos Datos { get; private set; } = null!;
    protected static Usuario Dueno { get; private set; } = null!;
    protected static Usuario Cajero { get; private set; } = null!;

    public virtual async ValueTask InitializeAsync()
    {
        await Lista.Value;
        SesionUsuario.Iniciar(Cajero);
        // Una prueba de PIN pudo dejar intentos o un bloqueo
        await RootAsync("UPDATE usuarios SET intentos_fallidos = 0, bloqueado_hasta = NULL, activo = 1, rol = IF(id = @d, 'dueno', 'cajero'), " +
                        "pin_hash = IF(id = @d, @hd, @hc) WHERE id IN (@d, @c)",
            new { d = Dueno.Id, c = Cajero.Id, hd = _hashDueno, hc = _hashCajero });
    }

    public virtual ValueTask DisposeAsync()
    {
        SesionUsuario.Cerrar();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private static async Task PrepararAsync()
    {
        _hashDueno = HashPin.Crear(PinDueno);
        _hashCajero = HashPin.Crear(PinCajero);
        if (Servidor.Desechable) await Preparacion.DesdeCeroAsync(Servidor);
        else await Preparacion.CrearLimitadoAsync(Servidor, Servidor.HostApp);
        Datos = new ContenedorDatos(Servidor.CadenaApp());
        Dueno = await CrearUsuarioAsync("dueno", _hashDueno);
        Cajero = await CrearUsuarioAsync("cajero", _hashCajero);
    }

    protected static async Task<Usuario> CrearUsuarioAsync(string rol, string? hash = null)
    {
        var u = new Usuario { Nombre = Nombre($"ZZ {rol}"), Rol = rol, Activo = true };
        u.Id = (int)await ValorAsync<long>("INSERT INTO usuarios (nombre, pin_hash, rol) VALUES (@Nombre, @hash, @Rol); SELECT LAST_INSERT_ID()",
            new { u.Nombre, hash = hash ?? _hashCajero, u.Rol });
        return u;
    }

    // ---------- Consultas de revisión (root) ----------

    protected static async Task RootAsync(string sql, object? p = null)
    {
        await using var conn = new MySqlConnection(Servidor.CadenaRoot());
        await conn.ExecuteAsync(sql, p);
    }

    protected static async Task<T> ValorAsync<T>(string sql, object? p = null)
    {
        await using var conn = new MySqlConnection(Servidor.CadenaRoot());
        return (await conn.ExecuteScalarAsync<T>(sql, p))!;
    }

    protected static async Task<List<T>> FilasAsync<T>(string sql, object? p = null)
    {
        await using var conn = new MySqlConnection(Servidor.CadenaRoot());
        return (await conn.QueryAsync<T>(sql, p)).ToList();
    }

    /// <summary>Detalles de la bitácora de una acción sobre un registro, del más viejo al más nuevo.</summary>
    protected static Task<List<string>> BitacoraAsync(string accion, long id) =>
        FilasAsync<string>("SELECT detalle FROM bitacora WHERE accion = @accion AND entidad_id = @id ORDER BY id", new { accion, id });

    protected static Task<string> EstadoCuentaAsync(int id) => ValorAsync<string>("SELECT estado FROM cuentas WHERE id = @id", new { id });
    protected static Task<string> EstadoMesaAsync(int id) => ValorAsync<string>("SELECT estado FROM mesas WHERE id = @id", new { id });

    // ---------- Escenarios, siempre por la aplicación ----------

    /// <summary>Nombre que no se repite, ni entre corridas en la misma base.</summary>
    protected static string Nombre(string prefijo) => $"{prefijo} {DateTime.Now:HHmmss}-{Environment.ProcessId}-{++_consecutivo}";

    protected static async Task<(int Mesa, int Cuenta, string Nombre)> AbrirMesaAsync(string cuenta = "Ana")
    {
        var nombre = Nombre("ZZ mesa");
        var mesa = await Datos.Mesas.AbrirAsync(nombre, cuenta, Cajero.Id);
        return (mesa, await ValorAsync<int>("SELECT id FROM cuentas WHERE mesa_id = @mesa", new { mesa }), nombre);
    }

    protected static async Task<Producto> CrearProductoAsync(decimal precio, decimal costo = 0, string? codigo = null, string? nombre = null)
    {
        var p = new Producto { Nombre = nombre ?? Nombre("ZZ producto"), CategoriaNombre = "ZZ pruebas", PrecioVenta = precio, Costo = costo, CodigoBarras = codigo };
        p.Id = await Datos.Productos.GuardarAsync(p, Dueno.Id);
        return p;
    }

    protected static Task<ResultadoComanda> CapturarAsync(int cuenta, Producto p, int cantidad = 1) =>
        Datos.Consumos.ConfirmarComandaAsync(cuenta, [new RenglonComanda(p.Id, cantidad, p.PrecioVenta)], Cajero.Id);

    protected static Task<List<Consumo>> ConsumosAsync(int cuenta) => FilasAsync<Consumo>(
        "SELECT id, cuenta_id, producto_id, cantidad, precio_unitario, creado_en FROM consumos WHERE cuenta_id = @cuenta AND estado = 'activo' ORDER BY id", new { cuenta });

    protected static Task CobrarAsync(int cuenta, decimal total, string metodo = MetodoPago.Efectivo, decimal propina = 0, string? metodoPropina = null) =>
        Datos.Pagos.CobrarAsync(new SolicitudCobro(cuenta, total, [new PagoCobro(metodo, total)], propina, propina > 0 ? metodoPropina ?? metodo : null), Cajero.Id);

    protected static async Task ReglaAsync(string parteDelMensaje, Func<Task> accion)
    {
        var ex = await Assert.ThrowsAnyAsync<ReglaNegocioException>(accion);
        Assert.Contains(parteDelMensaje, ex.Message);
    }

    // ---------- Concurrencia ----------

    /// <summary>
    /// Espera a que haya n transacciones detenidas por un bloqueo de otra. Se lee data_lock_waits, que es en vivo;
    /// innodb_trx guarda una copia vieja si se consulta seguido.
    /// </summary>
    protected static async Task EsperarBloqueadasAsync(int n)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await ValorAsync<long>("SELECT COUNT(DISTINCT REQUESTING_ENGINE_TRANSACTION_ID) FROM performance_schema.data_lock_waits") >= n) return;
            await Task.Delay(100);
        }
        Assert.Fail($"No se llegó a {n} transacciones en espera: el escenario no se armó.");
    }

    /// <summary>Otra conexión que retiene filas hasta que se suelta.</summary>
    protected sealed class Retencion : IAsyncDisposable
    {
        private readonly MySqlConnection _conn = new(Servidor.CadenaRoot());
        private MySqlTransaction? _tx;

        public static async Task<Retencion> TomarAsync(string sql, object p)
        {
            var r = new Retencion();
            await r._conn.OpenAsync();
            r._tx = await r._conn.BeginTransactionAsync();
            await r._conn.ExecuteAsync(sql, p, r._tx);
            return r;
        }

        public async Task SoltarAsync()
        {
            if (_tx is null) return;
            await _tx.CommitAsync();
            _tx = null;
        }

        public async ValueTask DisposeAsync()
        {
            await SoltarAsync();
            await _conn.DisposeAsync();
        }
    }

    /// <summary>Corre las dos a la vez y devuelve el error de cada una (null = terminó bien).</summary>
    protected static async Task<Exception?[]> ALaVezAsync(params Func<Task>[] acciones) =>
        await Task.WhenAll(acciones.Select(a => Task.Run(async () => await Record.ExceptionAsync(a))));
}
