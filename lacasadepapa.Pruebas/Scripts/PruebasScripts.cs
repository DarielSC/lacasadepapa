using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using lacasadepapa.Datos;
using lacasadepapa.Logica;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Pruebas;

public abstract class PruebaDeScripts
{
    protected const string Copia = "backup-para-claudecode.sql";
    protected static readonly string[] Tablas =
    [
        "bitacora", "categorias", "configuracion", "consumos", "cortes", "cuentas", "mesas", "movimientos_inventario",
        "pagos", "productos", "usuarios", "version_esquema"
    ];

    protected static async Task<T> ValorAsync<T>(Servidor s, string sql, object? p = null, string baseDatos = "lacasadepapa")
    {
        await using var conn = new MySqlConnection(s.CadenaRoot(baseDatos));
        return (await conn.ExecuteScalarAsync<T>(sql, p))!;
    }

    protected static async Task EjecutarAsync(Servidor s, string sql, object? p = null)
    {
        await using var conn = new MySqlConnection(s.CadenaRoot());
        await conn.ExecuteAsync(sql, p);
    }

    /// <summary>Todas las filas y columnas de las 12 tablas, en orden y como texto.</summary>
    protected static async Task<Dictionary<string, List<string>>> FotoAsync(Servidor s, string baseDatos = "lacasadepapa")
    {
        await using var conn = new MySqlConnection(s.CadenaRoot(baseDatos));
        var tablas = (await conn.QueryAsync<string>("SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE() ORDER BY 1")).ToList();
        Assert.Equal(Tablas, tablas.Order(StringComparer.Ordinal));
        var foto = new Dictionary<string, List<string>>();
        foreach (var t in Tablas)
            foto[t] = (await conn.QueryAsync($"SELECT * FROM `{t}` ORDER BY 1"))
                .Select(f => string.Join("|", ((IDictionary<string, object?>)f).Select(c => $"{c.Key}={c.Value ?? "NULL"}"))).ToList();
        return foto;
    }

    protected static void Iguales(Dictionary<string, List<string>> a, Dictionary<string, List<string>> b, params string[] menos)
    {
        foreach (var t in Tablas.Except(menos)) Assert.True(a[t].SequenceEqual(b[t]), $"La tabla {t} no quedó igual ({a[t].Count} y {b[t].Count} filas).");
    }

    /// <summary>Un poco de todo: cobro mixto con propina, dividir, mover, cancelar, quitar cuenta y algo pendiente.</summary>
    protected static async Task<(int Dueno, int Cajero)> OperarAsync(Servidor s)
    {
        var d = new ContenedorDatos(s.CadenaApp());
        var hash = HashPin.Crear("1357");
        async Task<int> Usuario(string rol) => (int)await ValorAsync<long>(s,
            "INSERT INTO usuarios (nombre, pin_hash, rol) VALUES (@n, @hash, @rol); SELECT LAST_INSERT_ID()", new { n = $"ZZ {rol} ñ «{Guid.NewGuid():N}»", hash, rol });
        var dueno = await Usuario("dueno");
        var cajero = await Usuario("cajero");
        var p = (await d.Productos.ListarActivosAsync()).Where(x => x.PrecioVenta > 0).Take(2).ToList();
        var mesa = await d.Mesas.AbrirAsync("Peña's \"Ñ\" \\ 🍕 " + Guid.NewGuid().ToString("N")[..6], "José", cajero);
        var jose = await ValorAsync<int>(s, "SELECT id FROM cuentas WHERE mesa_id = @mesa", new { mesa });
        var ana = await d.Cuentas.AgregarAsync(mesa, "Ana", cajero);
        var error = await d.Cuentas.AgregarAsync(mesa, "Error", cajero);
        await d.Cuentas.QuitarAsync(error, cajero);
        await d.Consumos.ConfirmarComandaAsync(jose, [new(p[0].Id, 4, p[0].PrecioVenta), new(p[1].Id, 1, p[1].PrecioVenta)], cajero);
        var c = (await d.Consumos.ListarActivosPorMesaAsync(mesa)).Single(x => x.ProductoId == p[0].Id);
        await d.Consumos.MoverAsync(jose, ana, [new(c.Id, 4, 1)], cajero);
        await d.Consumos.CancelarAsync(jose, [new(c.Id, 3, 1)], "Se cayó; 'así'", dueno, cajero);
        var total = 2 * p[0].PrecioVenta + p[1].PrecioVenta;
        await d.Pagos.CobrarAsync(new SolicitudCobro(jose, total, [new("efectivo", 1), new("tarjeta", total - 1)], 12.34m, "transferencia"), cajero);
        return (dueno, cajero);
    }

    protected static async Task<string> RespaldarAsync(Servidor s, string carpeta)
    {
        ServicioRespaldo.CarpetaMySqlElegida = s.CarpetaMySql;
        try
        {
            var origen = await new ContenedorDatos(s.CadenaApp()).Respaldos.PrepararAsync(null);
            return (await ServicioRespaldo.RespaldarAsync(origen, null, carpeta)).RutaLocal!;
        }
        finally { ServicioRespaldo.CarpetaMySqlElegida = null; }
    }

    protected static async Task EnCarpetaAsync(Func<string, Task> accion)
    {
        var carpeta = Directory.CreateTempSubdirectory("lacasa-pruebas-").FullName;
        try { await accion(carpeta); }
        finally { Directory.Delete(carpeta, true); }
    }

    protected static async Task RestaurarEnNuevaAsync(Servidor s, string archivo, string baseNueva)
    {
        await Preparacion.RecrearVaciaAsync(s, baseNueva);   // como RESTAURAR_RESPALDO.txt: siempre en una base nueva
        (await ClienteMySql.ScriptAsync(s, archivo, baseNueva)).Correcto();
    }
}

[Trait("Categoria", "Scripts")]
public class PruebasScripts : PruebaDeScripts
{
    private static Servidor S => Ajustes.ParaScripts;

    [Fact]
    public async Task La_copia_real_queda_identica_al_archivo()
    {
        await Preparacion.CopiaRealAsync(S);
        var archivo = VolcadoSql.Leer(File.ReadAllText(Ajustes.RutaSql(Copia)));
        Assert.Equal((45, 18, 3), (archivo["productos"].Filas.Count, archivo["categorias"].Filas.Count, archivo["usuarios"].Filas.Count));
        await using var conn = new MySqlConnection(S.CadenaRoot());
        foreach (var t in Tablas)
        {
            Assert.Equal(archivo.TryGetValue(t, out var esperada) ? esperada.Filas.Count : 0, await conn.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM `{t}`"));
            if (esperada is null) continue;
            var columnas = (await conn.QueryAsync<string>("SELECT column_name FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = @t ORDER BY ordinal_position", new { t })).ToList();
            var lista = string.Join(", ", columnas.Select(c => $"CAST(`{c}` AS CHAR)"));
            await using var cmd = new MySqlCommand($"SELECT {lista} FROM `{t}` ORDER BY `{columnas[0]}`", conn);
            if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync();
            await using var lector = await cmd.ExecuteReaderAsync();
            var filas = new List<string>();
            while (await lector.ReadAsync())
                filas.Add(string.Join("|", Enumerable.Range(0, columnas.Count).Select(i => lector.IsDBNull(i) ? "NULL" : lector.GetString(i))));
            // No se imprime el contenido: son datos reales
            Assert.True(esperada.Filas.Select(f => string.Join("|", f)).Order(StringComparer.Ordinal).SequenceEqual(filas.Order(StringComparer.Ordinal)), $"La tabla {t} no coincide con el archivo.");
        }
        var precios = archivo["productos"].Filas.Sum(f => decimal.Parse(f[4], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(precios, await conn.ExecuteScalarAsync<decimal>("SELECT SUM(precio_venta) FROM productos"));
    }

    [Fact]
    public async Task Se_pueden_vender_todos_los_productos_reales()
    {
        await Preparacion.CopiaRealAsync(S);
        var (dueno, cajero) = await OperarAsync(S);
        var d = new ContenedorDatos(S.CadenaApp());
        var antes = await d.Resumen.ObtenerAsync(null, dueno);
        var productos = (await d.Productos.ListarActivosAsync()).ToList();
        Assert.True(productos.Count >= 30);
        var mesa = await d.Mesas.AbrirAsync("Todo el menú", "Única", cajero);
        var cuenta = await ValorAsync<int>(S, "SELECT id FROM cuentas WHERE mesa_id = @mesa", new { mesa });
        var r = await d.Consumos.ConfirmarComandaAsync(cuenta, productos.Select(p => new RenglonComanda(p.Id, 2, p.PrecioVenta)).ToList(), cajero);
        Assert.Equal(productos.Sum(p => 2 * p.PrecioVenta), r.Total);
        await d.Pagos.CobrarAsync(new SolicitudCobro(cuenta, r.Total, [new("efectivo", r.Total)], 0, null), cajero);
        await d.Mesas.CerrarAsync(mesa, cajero);
        var ahora = await d.Resumen.ObtenerAsync(null, dueno);
        Assert.Equal(r.Total, ahora.Vendido - antes.Vendido);
        Assert.Equal(ahora.Vendido, ahora.VentaProductos);
        Assert.Equal(productos.Sum(p => 2 * (p.PrecioVenta - p.Costo)), ahora.Ganancia - antes.Ganancia);
    }

    [Fact]
    public async Task Desde_cero_quedan_30_productos_en_costo_cero_y_el_usuario_limitado()
    {
        await Preparacion.DesdeCeroAsync(S);
        Assert.Equal(30, await ValorAsync<int>(S, "SELECT COUNT(*) FROM productos WHERE activo = 1 AND costo = 0"));
        Assert.Equal(2, await ValorAsync<int>(S, "SELECT MAX(version) FROM version_esquema"));
        Assert.Equal(1, await ValorAsync<int>(S, "SELECT COUNT(*) FROM usuarios WHERE rol = 'dueno'"));
        await using var conn = new MySqlConnection(S.CadenaRoot());
        Assert.Equal(["GRANT SELECT, INSERT, UPDATE ON `lacasadepapa`.* TO `lacasadepapa_app`@`localhost`", "GRANT USAGE ON *.* TO `lacasadepapa_app`@`localhost`"],
            (await conn.QueryAsync<string>("SHOW GRANTS FOR 'lacasadepapa_app'@'localhost'")).Order(StringComparer.Ordinal));
        await OperarAsync(S);
    }

    [Fact]
    public async Task El_01_no_pisa_una_base_que_ya_existe()
    {
        await Preparacion.DesdeCeroAsync(S);
        var antes = await FotoAsync(S);
        Assert.NotEqual(0, (await ClienteMySql.ScriptAsync(S, "01_esquema_lacasadepapa.sql")).Codigo);
        Iguales(antes, await FotoAsync(S));
    }

    [Fact]
    public async Task El_03_exige_dueno_y_corre_una_sola_vez()
    {
        await Preparacion.RecrearVaciaAsync(S);
        (await ClienteMySql.ScriptAsync(S, "01_esquema_lacasadepapa.sql")).Correcto();
        Assert.Contains("No hay un dueño activo", (await ClienteMySql.ScriptAsync(S, "03_menu_real.sql")).Errores);
        Assert.Equal(0, await ValorAsync<int>(S, "SELECT COUNT(*) FROM productos"));
        (await ClienteMySql.ScriptAsync(S, "02_datos_ejemplo_lacasadepapa.sql")).Correcto();
        await EjecutarAsync(S, "INSERT INTO usuarios (nombre, pin_hash, rol) VALUES ('Dueño', 'x', 'dueno')");
        (await ClienteMySql.ScriptAsync(S, "03_menu_real.sql")).Correcto();
        Assert.Equal(0, await ValorAsync<int>(S, "SELECT COUNT(*) FROM productos WHERE activo = 1 AND nombre LIKE '%(ejemplo)'"));
        Assert.Equal(0, await ValorAsync<int>(S, "SELECT COUNT(*) FROM categorias c WHERE activa = 1 AND NOT EXISTS (SELECT 1 FROM productos p WHERE p.categoria_id = c.id AND p.activo = 1)"));
        var antes = await FotoAsync(S);
        Assert.Contains("ya se cargó antes", (await ClienteMySql.ScriptAsync(S, "03_menu_real.sql")).Errores);
        Iguales(antes, await FotoAsync(S));
    }

    [Fact]
    public async Task El_05_rechaza_contrasenas_malas_y_se_puede_repetir()
    {
        await Preparacion.DesdeCeroAsync(S);
        Assert.Contains("Falta escribir la contraseña", (await ClienteMySql.ScriptAsync(S, "05_usuario_app.sql")).Errores);
        foreach (var mala in new[] { "corta", "con espacio 123", "conacentó12345", "punto;coma12345" })
            Assert.Contains("Contraseña no válida", (await ClienteMySql.ScriptAsync(S, "05_usuario_app.sql", null, ("SET @contrasena = 'CAMBIAR_AQUI'", $"SET @contrasena = '{mala}'"))).Errores);
        Assert.True(await new ContenedorDatos(S.CadenaApp()).Usuarios.HayUsuariosAsync());   // la buena sigue sirviendo
        await EjecutarAsync(S, "GRANT DELETE ON lacasadepapa.* TO 'lacasadepapa_app'@'localhost'");
        await Preparacion.CrearUsuarioAppAsync(S);   // repone los permisos exactos
        await using var conn = new MySqlConnection(S.CadenaRoot());
        Assert.DoesNotContain(await conn.QueryAsync<string>("SHOW GRANTS FOR 'lacasadepapa_app'@'localhost'"), g => g.Contains("DELETE"));
    }

    [Theory]
    [InlineData("03_menu_real.sql")] [InlineData("05_usuario_app.sql")]
    public async Task Un_script_que_se_niega_no_deja_procedimientos_en_la_base(string script)
    {
        await Preparacion.DesdeCeroAsync(S);
        Assert.NotEqual(0, (await ClienteMySql.ScriptAsync(S, script)).Codigo);
        Assert.Equal(0, await ValorAsync<int>(S, "SELECT COUNT(*) FROM information_schema.routines WHERE routine_schema = 'lacasadepapa'"));
    }

    [Fact]
    public async Task Limpiar_con_NO_con_SI_y_por_segunda_vez()
    {
        await Preparacion.CopiaRealAsync(S);
        var (_, cajero) = await OperarAsync(S);
        var antes = await FotoAsync(S);
        Assert.Contains("No se cambió nada", (await ClienteMySql.ScriptAsync(S, "limpiar_operacion.sql")).Correcto().Salida);
        Iguales(antes, await FotoAsync(S));

        (string, string) si = ("SET @confirmo = 'NO';\r\n\r\n-- Workbench", "SET @confirmo = 'SI';\r\n\r\n-- Workbench");
        if (!File.ReadAllText(Ajustes.RutaSql("limpiar_operacion.sql")).Contains(si.Item1)) si = (si.Item1.Replace("\r", ""), si.Item2.Replace("\r", ""));
        Assert.Contains("Listo", (await ClienteMySql.ScriptAsync(S, "limpiar_operacion.sql", null, si)).Correcto().Salida);
        var limpia = await FotoAsync(S);
        foreach (var t in new[] { "mesas", "cuentas", "consumos", "pagos", "cortes", "movimientos_inventario" }) Assert.Empty(limpia[t]);
        Assert.Equal(["carga_menu", "limpiar_operacion"], limpia["bitacora"].Select(b => Regex.Match(b, @"accion=(\w+)").Groups[1].Value));
        Iguales(antes, limpia, "mesas", "cuentas", "consumos", "pagos", "cortes", "movimientos_inventario", "bitacora", "productos", "categorias");
        string SinEstado(string f) => Regex.Replace(f, @"\|(activo|activa|actualizado_en)=[^|]*", "");
        Assert.Equal(antes["productos"].Select(SinEstado), limpia["productos"].Select(SinEstado));

        // Ya en producción: una venta real no se puede borrar
        await new ContenedorDatos(S.CadenaApp()).Mesas.AbrirAsync("Venta real", "Ana", cajero);
        antes = await FotoAsync(S);
        Assert.Contains("ya se limpió antes", (await ClienteMySql.ScriptAsync(S, "limpiar_operacion.sql", null, si)).Correcto().Salida);
        Iguales(antes, await FotoAsync(S));
        Assert.Equal(0, await ValorAsync<int>(S, "SELECT COUNT(*) FROM information_schema.routines WHERE routine_schema = 'lacasadepapa'"));
    }

    [Fact]
    public Task Respaldar_y_restaurar_en_la_misma_version_queda_identico() => EnCarpetaAsync(async carpeta =>
    {
        await Preparacion.CopiaRealAsync(S);
        await OperarAsync(S);
        var archivo = await RespaldarAsync(S, carpeta);
        await RestaurarEnNuevaAsync(S, archivo, "lacasadepapa_recuperada");
        Iguales(await FotoAsync(S), await FotoAsync(S, "lacasadepapa_recuperada"));
        await using var conn = new MySqlConnection(S.CadenaRoot(null));
        await conn.ExecuteAsync("DROP DATABASE lacasadepapa_recuperada");
    });
}

/// <summary>Necesita los dos servidores: 8.4 en Docker (3308) y el 8.0 temporal (3310).</summary>
[Trait("Categoria", "Migracion")]
public class PruebasMigracion : PruebaDeScripts
{
    public static TheoryData<bool> Sentidos => new() { true, false };

    [Theory, MemberData(nameof(Sentidos))]
    public Task Un_respaldo_con_ventas_pasa_identico_a_la_otra_version_y_se_puede_seguir_vendiendo(bool de80a84) => EnCarpetaAsync(async carpeta =>
    {
        var (origen, destino) = de80a84 ? (Ajustes.Temporal80, Ajustes.Copia84) : (Ajustes.Copia84, Ajustes.Temporal80);
        await Preparacion.CopiaRealAsync(origen);
        await OperarAsync(origen);
        var archivo = await RespaldarAsync(origen, carpeta);
        Assert.Contains(de80a84 ? "Distrib 8.0" : "Distrib 8.4", File.ReadLines(archivo).First());

        await Preparacion.RecrearVaciaAsync(destino);
        (await ClienteMySql.ScriptAsync(destino, archivo, "lacasadepapa")).Correcto();
        Iguales(await FotoAsync(origen), await FotoAsync(destino));
        await Preparacion.CrearUsuarioAppAsync(destino);
        await OperarAsync(destino);
    });
}
