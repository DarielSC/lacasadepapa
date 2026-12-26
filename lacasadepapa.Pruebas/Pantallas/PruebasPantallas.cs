using System.IO;
using System.Text.Json;
using Dapper;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Pruebas;

/// <summary>
/// La aplicación publicada (bin\Produccion\LaCasaDePapa) copiada a una carpeta temporal y apuntando a la copia real
/// en Docker, con el usuario limitado. Usa mouse y teclado: no se puede trabajar en la computadora mientras corre.
/// </summary>
public sealed class AplicacionPublicada : IAsyncLifetime
{
    public const string PinDueno = "1357", PinCajero = "2468", Dueno = "ZZ Dueño prueba", Cajero = "ZZ Cajero prueba";
    public const string Codigo = "7509876543210";
    public string Carpeta { get; } = Path.Combine(Path.GetTempPath(), "lacasa-pantallas-" + Guid.NewGuid().ToString("N"));
    public string Respaldos => Path.Combine(Carpeta, "Respaldos");
    public List<Producto> Productos { get; private set; } = [];
    public static Servidor Servidor => Ajustes.Copia84;

    public async ValueTask InitializeAsync()
    {
        if (!Ajustes.ConPantallas) return;
        var publicada = Path.Combine(Ajustes.Raiz, "bin", "Produccion", "LaCasaDePapa");
        Assert.True(File.Exists(Path.Combine(publicada, "lacasadepapa.exe")), "Primero: dotnet publish -p:PublishProfile=Produccion");
        foreach (var origen in Directory.GetFiles(publicada, "*", SearchOption.AllDirectories))
        {
            var destino = Path.Combine(Carpeta, Path.GetRelativePath(publicada, origen));
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            File.Copy(origen, destino);
        }
        File.WriteAllText(Path.Combine(Carpeta, "appsettings.json"), JsonSerializer.Serialize(new
        {
            ConnectionStrings = new { Default = $"Server=127.0.0.1;Port={Servidor.Puerto};Database=lacasadepapa;User ID={Servidor.App};Password={Servidor.ClaveApp};" },
            Respaldo = new { CarpetaMySql = Servidor.CarpetaMySql, CarpetaLocal = Respaldos }
        }));

        await Preparacion.CopiaRealAsync(Servidor);
        await using var conn = new MySqlConnection(Servidor.CadenaRoot());
        await conn.ExecuteAsync("INSERT INTO usuarios (nombre, pin_hash, rol) VALUES (@d, @hd, 'dueno'), (@c, @hc, 'cajero')",
            new { d = Dueno, hd = HashPin.Crear(PinDueno), c = Cajero, hc = HashPin.Crear(PinCajero) });
        Productos = (await conn.QueryAsync<Producto>("SELECT id, nombre, precio_venta FROM productos WHERE activo = 1 AND precio_venta > 0 ORDER BY id LIMIT 2")).ToList();
        await conn.ExecuteAsync("UPDATE productos SET codigo_barras = @Codigo WHERE id = @Id", new { Codigo, Productos[1].Id });
    }

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(Carpeta)) Directory.Delete(Carpeta, true);
        return ValueTask.CompletedTask;
    }
}

[Trait("Categoria", "Pantallas")]
public sealed class PruebasPantallas(AplicacionPublicada app) : IClassFixture<AplicacionPublicada>, IDisposable
{
    private readonly UIA3Automation _uia = new();
    private Application? _proceso;

    public void Dispose()
    {
        if (_proceso is { HasExited: false }) _proceso.Kill();   // solo la que abrió esta prueba
        _proceso?.Dispose();
        _uia.Dispose();
    }

    // ---------- Apoyo ----------

    private static T Esperar<T>(Func<T?> buscar, string que, int segundos = 10) where T : class
    {
        var limite = DateTime.UtcNow.AddSeconds(segundos);
        while (DateTime.UtcNow < limite)
        {
            try { if (buscar() is { } x) return x; }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or FlaUI.Core.Exceptions.PropertyNotSupportedException or TimeoutException) { }
            Thread.Sleep(80);
        }
        var foto = Path.Combine(Path.GetTempPath(), $"lacasa-falla-{DateTime.Now:HHmmss}.png");
        Capture.Screen().ToFile(foto);
        throw new TimeoutException($"No apareció: {que}. Captura: {foto}");
    }

    /// <summary>Ventana de la aplicación que contiene ese control.</summary>
    private Window VentanaCon(string id) => Esperar(() => _proceso!.GetAllTopLevelWindows(_uia)
        .SelectMany(v => new[] { v }.Concat(v.ModalWindows)).FirstOrDefault(v => v.FindFirstDescendant(c => c.ByAutomationId(id)) is { IsOffscreen: false }), $"ventana con {id}", 20);

    private static AutomationElement Id(Window v, string id) => Esperar(() => v.FindFirstDescendant(c => c.ByAutomationId(id)), id);

    private static AutomationElement? Visible(AutomationElement v, ControlType tipo, Func<string, bool> nombre) =>
        v.FindAllDescendants(c => c.ByControlType(tipo)).FirstOrDefault(e => nombre(e.Properties.Name.ValueOrDefault ?? "") && !e.IsOffscreen);

    private static void Boton(Window v, string texto)
    {
        var b = Esperar(() => Visible(v, ControlType.Button, n => n == texto) is { IsEnabled: true } x ? x : null, $"botón «{texto}»");
        b.AsButton().Invoke();
    }

    private static string Texto(Window v, string parte) => Esperar(() => Visible(v, ControlType.Text, n => n.Contains(parte)), $"texto «{parte}»").Name;

    /// <summary>Control del mismo renglón visual que un texto o botón.</summary>
    private static AutomationElement EnRenglon(Window v, AutomationElement referencia, ControlType tipo)
    {
        var y = referencia.BoundingRectangle.Top + referencia.BoundingRectangle.Height / 2;
        return Esperar(() => v.FindAllDescendants(c => c.ByControlType(tipo)).Where(e => !e.IsOffscreen && e.IsEnabled
                && e.BoundingRectangle.Top <= y && e.BoundingRectangle.Bottom >= y && !e.Equals(referencia))
            .OrderBy(e => Math.Abs(e.BoundingRectangle.Left - referencia.BoundingRectangle.Right)).FirstOrDefault(), $"control junto a «{referencia.Name}»");
    }

    /// <summary>MessageBox: 6 = Sí, 7 = No (no depende del idioma). Devuelve su texto.</summary>
    private string Contestar(Window duena, bool si)
    {
        var caja = Esperar(() => duena.ModalWindows.FirstOrDefault(m => m.FindFirstDescendant(c => c.ByAutomationId("6")) is not null), "pregunta");
        var texto = string.Join("\n", caja.FindAllDescendants(c => c.ByControlType(ControlType.Text)).Select(t => t.Name));
        caja.FindFirstDescendant(c => c.ByAutomationId(si ? "6" : "7"))!.AsButton().Invoke();
        return texto;
    }

    private Window Entrar(string usuario, string pin)
    {
        _proceso = Application.Launch(Path.Combine(app.Carpeta, "lacasadepapa.exe"));
        var login = VentanaCon("btnEntrar");
        login.SetForeground();
        var combo = Id(login, "cmbUsuario").AsComboBox();
        combo.Expand();
        Esperar(() => combo.Items.FirstOrDefault(i => i.Name == usuario || i.FindFirstDescendant(c => c.ByName(usuario)) is not null), usuario).Select();
        combo.Collapse();
        EscribirPin(login, pin);
        return login;
    }

    private static void EscribirPin(Window login, string pin)
    {
        var campo = Id(login, "pwdPin");
        campo.Focus();
        Keyboard.Type(pin);
        Boton(login, "Entrar");
    }

    private static async Task<T> ValorAsync<T>(string sql, object? p = null)
    {
        await using var conn = new MySqlConnection(AplicacionPublicada.Servidor.CadenaRoot());
        return (await conn.ExecuteScalarAsync<T>(sql, p))!;
    }

    private void SinErroresEnLogs()
    {
        var logs = Path.Combine(app.Carpeta, "Logs");
        if (Directory.Exists(logs)) Assert.Empty(Directory.GetFiles(logs, "errores_*.log"));
    }

    private Window AbrirMesa(Window v, string mesa, string cuenta)
    {
        Boton(v, "+  Abrir mesa");
        Id(v, "txtNombreMesa").AsTextBox().Text = mesa;
        Id(v, "txtNombreCuenta").AsTextBox().Text = cuenta;
        Boton(v, "Abrir");
        Texto(v, $"Mesa «{mesa}» abierta.");
        return v;
    }

    // ---------- Pruebas ----------

    [Fact]
    public async Task El_cajero_atiende_una_mesa_completa_con_productos_reales()
    {
        Assert.SkipUnless(Ajustes.ConPantallas, "Toman control de la pantalla: LACASA_PANTALLAS=1");
        var login = Entrar(AplicacionPublicada.Cajero, "0000");
        Texto(login, "PIN incorrecto. Intentos restantes: 4.");
        EscribirPin(login, AplicacionPublicada.PinCajero);
        var v = VentanaCon("rbMesas");
        v.SetForeground();

        // El cajero solo ve Mesas
        Assert.Equal("Cajero", Id(v, "txtRol").Name);
        foreach (var pestana in new[] { "rbProductos", "rbResumen", "rbUsuarios" })
            Assert.True(v.FindFirstDescendant(c => c.ByAutomationId(pestana)) is null or { IsOffscreen: true }, pestana);

        var mesa = "Pantalla " + DateTime.Now.ToString("HHmmss");
        AbrirMesa(v, mesa, "Ana");

        // Capturar: buscador con Enter, botón + y escaneo simulado (ráfaga rápida con Enter)
        Boton(v, "Capturar");
        var buscar = Id(v, "txtBuscar").AsTextBox();
        buscar.Focus();
        Keyboard.Type(TextoBusqueda.Normalizar(app.Productos[0].Nombre));
        Thread.Sleep(400);
        Keyboard.Type(VirtualKeyShort.ENTER);
        Texto(v, "1 producto");
        Boton(v, "+");
        Texto(v, "2 productos");
        Thread.Sleep(300);
        LectorSimulado.Escanear(AplicacionPublicada.Codigo);
        Texto(v, $"Agregado: {app.Productos[1].Nombre}");
        Assert.Contains("detectado: 13 caracteres", string.Concat(Directory.GetFiles(Path.Combine(app.Carpeta, "Logs"), "avisos_*.log").Select(File.ReadAllText)));
        Assert.Equal("", buscar.Text);   // el código no se queda en el buscador
        var total = 2 * app.Productos[0].PrecioVenta + app.Productos[1].PrecioVenta;
        Boton(v, "Confirmar comanda");
        Texto(v, "Comanda guardada: 3 productos");
        var cuenta = await ValorAsync<int>("SELECT c.id FROM cuentas c JOIN mesas m ON m.id = c.mesa_id WHERE m.nombre = @mesa", new { mesa });
        Assert.Equal(total, await ValorAsync<decimal>("SELECT SUM(cantidad * precio_unitario) FROM consumos WHERE cuenta_id = @cuenta", new { cuenta }));

        // Agregar y quitar una cuenta vacía
        var agregar = Esperar(() => v.FindAllDescendants(c => c.ByControlType(ControlType.Button)).FirstOrDefault(b => b.Name == "+  Agregar cuenta"), "agregar cuenta");
        EnRenglon(v, agregar, ControlType.Edit).AsTextBox().Text = "Beto";
        Boton(v, "+  Agregar cuenta");
        Texto(v, "Cuenta «Beto» agregada");
        Boton(v, "Quitar cuenta");
        Assert.Contains("¿Quitar la cuenta «Beto»", Contestar(v, true));
        Texto(v, "Cuenta «Beto» quitada");

        // Con consumos sin cobrar no se cierra
        Boton(v, "Cerrar mesa");
        Texto(v, "consumos sin cobrar");

        // Cobrar todo en efectivo
        Boton(v, "Cobrar");
        Texto(v, "Cobrando");
        EnRenglon(v, Esperar(() => Visible(v, ControlType.Text, n => n == "Efectivo"), "renglón Efectivo"), ControlType.Edit).AsTextBox().Text = total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        Boton(v, "Cobrar");
        Assert.Contains("El cobro no se puede deshacer", Contestar(v, true));
        Texto(v, "Cuenta «Ana» pagada");
        Assert.Equal(total, await ValorAsync<decimal>("SELECT SUM(monto) FROM pagos WHERE cuenta_id = @cuenta", new { cuenta }));

        Boton(v, "Cerrar mesa");
        Contestar(v, true);
        Texto(v, $"Mesa «{mesa}» cerrada.");
        Assert.Equal("cerrada", await ValorAsync<string>("SELECT estado FROM mesas WHERE nombre = @mesa", new { mesa }));
        SinErroresEnLogs();
    }

    [Fact]
    public async Task Respaldo_a_una_carpeta_y_salir_con_el_respaldo_a_USB_pendiente()
    {
        Assert.SkipUnless(Ajustes.ConPantallas, "Toman control de la pantalla: LACASA_PANTALLAS=1");
        Assert.SkipWhen(DriveInfo.GetDrives().Any(d => d.DriveType == DriveType.Removable && d.IsReady), "Hay una memoria USB conectada: la prueba escribiría en ella.");
        Entrar(AplicacionPublicada.Cajero, AplicacionPublicada.PinCajero);
        var v = VentanaCon("rbMesas");
        Boton(v, "Respaldo");
        var r = VentanaCon("btnRespaldar");
        Boton(r, "Respaldar ahora");
        Texto(r, "La copia en esta computadora sí quedó guardada y comprobada");
        var archivo = Assert.Single(Directory.GetFiles(app.Respaldos));
        Assert.StartsWith("-- Dump completed", File.ReadLines(archivo).Last(l => l.Length > 0));
        Assert.Equal(1, await ValorAsync<int>("SELECT COUNT(*) FROM bitacora WHERE accion = 'respaldo_local'"));
        Boton(r, "Cerrar");
        Assert.Contains("Todavía no hay ningún respaldo en USB", Esperar(() => Id(v, "txtEstado").Name is { Length: > 0 } t ? t : null, "estado"));

        v.Close();
        Assert.Contains("¿Salir del sistema?", Contestar(v, true));
        Assert.Contains("¿Hacer el respaldo a USB antes de salir?", Contestar(v, false));
        Esperar(() => _proceso!.HasExited ? "" : null, "que se cierre la aplicación");
        SinErroresEnLogs();
    }

    [Fact]
    public void El_dueno_ve_sus_pestanas_y_todas_abren()
    {
        Assert.SkipUnless(Ajustes.ConPantallas, "Toman control de la pantalla: LACASA_PANTALLAS=1");
        Entrar(AplicacionPublicada.Dueno, AplicacionPublicada.PinDueno);
        var v = VentanaCon("rbMesas");
        Assert.Equal("Dueño", Id(v, "txtRol").Name);
        foreach (var (pestana, contenido) in new[] { ("rbProductos", " activos)"), ("rbResumen", "Vendido"), ("rbUsuarios", AplicacionPublicada.Cajero), ("rbMesas", "Mesas abiertas") })
        {
            Id(v, pestana).AsRadioButton().IsChecked = true;
            Esperar(() => v.FindAllDescendants().FirstOrDefault(e => e.Properties.Name.ValueOrDefault?.Contains(contenido) == true && !e.IsOffscreen), $"{contenido} en {pestana}");
        }
        Boton(v, "Cerrar sesión");
        VentanaCon("btnEntrar");
        SinErroresEnLogs();
    }

    [Fact]
    public void Sin_MySQL_avisa_y_deja_reintentar()
    {
        Assert.SkipUnless(Ajustes.ConPantallas, "Toman control de la pantalla: LACASA_PANTALLAS=1");
        var ruta = Path.Combine(app.Carpeta, "appsettings.json");
        var bueno = File.ReadAllText(ruta);
        File.WriteAllText(ruta, bueno.Replace($"Port={AplicacionPublicada.Servidor.Puerto}", "Port=1"));
        try
        {
            _proceso = Application.Launch(Path.Combine(app.Carpeta, "lacasadepapa.exe"));
            var login = VentanaCon("btnReintentar");
            Texto(login, "No se pudo conectar con la base de datos");
            Boton(login, "Reintentar");
            VentanaCon("btnReintentar");
        }
        finally
        {
            File.WriteAllText(ruta, bueno);
            // Este error sí era esperado: que no lo cuente otra prueba
            var logs = Path.Combine(app.Carpeta, "Logs");
            if (Directory.Exists(logs)) Directory.Delete(logs, true);
        }
    }
}
