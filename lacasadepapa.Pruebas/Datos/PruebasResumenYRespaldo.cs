using System.IO;
using lacasadepapa.Logica;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;


namespace lacasadepapa.Pruebas;

[Trait("Categoria", "Datos")]
public class PruebasDatoResumen : PruebaConBase
{
    private static int _dia;

    /// <summary>Días de 2019: ahí no hay nada más, ni en la base de desarrollo.</summary>
    private static DateOnly DiaLibre() => new DateOnly(2019, 1, 1).AddDays(3 * Interlocked.Increment(ref _dia));

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        // En la base de desarrollo pudo quedar algo de otra corrida
        if (_dia == 0) await RootAsync("UPDATE pagos SET pagado_en = '2018-01-01' WHERE pagado_en < '2020-01-01'; UPDATE consumos SET cancelado_en = '2018-01-01' WHERE cancelado_en < '2020-01-01'");
    }

    private static async Task<int> CobradaAsync(DateTime cuando, decimal precio, decimal costo, int piezas, decimal propina, string? metodoPropina, params PagoCobro[] pagos)
    {
        var (_, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, await CrearProductoAsync(precio, costo), piezas);
        await Datos.Pagos.CobrarAsync(new SolicitudCobro(cuenta, precio * piezas, pagos, propina, metodoPropina), Cajero.Id);
        await RootAsync("UPDATE pagos SET pagado_en = @cuando WHERE cuenta_id = @cuenta", new { cuando, cuenta });
        return cuenta;
    }

    [Fact]
    public async Task Suma_por_metodo_y_la_propina_por_su_propio_metodo()
    {
        var dia = DiaLibre();
        var hora = dia.ToDateTime(new TimeOnly(14, 0));
        await CobradaAsync(hora, 100, 40, 3, 30, "efectivo", new("tarjeta", 200), new("transferencia", 100));
        await CobradaAsync(hora, 50, 0, 1, 5, "tarjeta", new PagoCobro("efectivo", 50));
        var r = await Datos.Resumen.ObtenerAsync(dia, Dueno.Id);

        Assert.Equal(2, r.CuentasCobradas);
        Assert.Equal([new("efectivo", 50, 30), new("tarjeta", 200, 5), new("transferencia", 100, 0)], r.Metodos);
        Assert.Equal((350m, 35m, 80m, 175m), (r.Vendido, r.Propinas, r.EfectivoEnCaja, r.TicketPromedio));
        Assert.Equal((350m, 230m), (r.VentaProductos, r.Ganancia));
        Assert.Equal(1, Assert.Single(r.SinCosto).PiezasSinCosto);
        Assert.Null(r.Pendientes);
        Assert.False(r.EsHoy);
    }

    [Fact]
    public async Task El_corte_separa_las_22_59_59_de_las_23_00_00()
    {
        var dia = DiaLibre();
        PagoCobro[] pago = [new("efectivo", 10)];
        await CobradaAsync(dia.ToDateTime(new TimeOnly(22, 59, 59)), 10, 1, 1, 0, null, pago);
        await CobradaAsync(dia.ToDateTime(new TimeOnly(23, 0, 0)), 10, 1, 1, 0, null, pago);
        await CobradaAsync(dia.AddDays(-1).ToDateTime(new TimeOnly(23, 0, 0)), 10, 1, 1, 0, null, pago);
        Assert.Equal(2, (await Datos.Resumen.ObtenerAsync(dia, Dueno.Id)).CuentasCobradas);
        Assert.Equal(1, (await Datos.Resumen.ObtenerAsync(dia.AddDays(1), Dueno.Id)).CuentasCobradas);
        Assert.Equal(0, (await Datos.Resumen.ObtenerAsync(dia.AddDays(-1), Dueno.Id)).CuentasCobradas);
    }

    [Fact]
    public async Task Un_cobro_partido_por_el_corte_va_completo_al_dia_del_primer_pago()
    {
        var dia = DiaLibre();
        var cuenta = await CobradaAsync(dia.ToDateTime(new TimeOnly(22, 59, 59)), 100, 1, 1, 0, null, new("efectivo", 40), new("tarjeta", 60));
        await RootAsync("UPDATE pagos SET pagado_en = DATE_ADD(pagado_en, INTERVAL 1 SECOND) WHERE cuenta_id = @cuenta AND metodo = 'tarjeta'", new { cuenta });
        Assert.Equal(100, (await Datos.Resumen.ObtenerAsync(dia, Dueno.Id)).Vendido);
        Assert.Equal(0, (await Datos.Resumen.ObtenerAsync(dia.AddDays(1), Dueno.Id)).Vendido);
    }

    [Fact]
    public async Task Las_cancelaciones_dicen_quien_pidio_y_quien_autorizo_y_no_suman()
    {
        var dia = DiaLibre();
        var p = await CrearProductoAsync(70, 10);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p, 3);
        var c = Assert.Single(await ConsumosAsync(cuenta));
        await Datos.Consumos.CancelarAsync(cuenta, [new(c.Id, 3, 2)], "Error de captura", Dueno.Id, Cajero.Id);
        await CobrarAsync(cuenta, 70);
        await RootAsync("UPDATE pagos SET pagado_en = @h WHERE cuenta_id = @cuenta; UPDATE consumos SET cancelado_en = @h WHERE cuenta_id = @cuenta AND estado = 'cancelado'",
            new { h = dia.ToDateTime(new TimeOnly(12, 0)), cuenta });
        var r = await Datos.Resumen.ObtenerAsync(dia, Dueno.Id);
        var x = Assert.Single(r.Cancelaciones);
        Assert.Equal((2, 140m, Cajero.Nombre, Dueno.Nombre, "Error de captura"), (x.Cantidad, x.Monto, x.Pidio, x.Autorizo, x.Motivo));
        Assert.Equal((70m, 70m), (r.Vendido, r.VentaProductos));
    }

    [Fact]
    public async Task Hoy_muestra_los_pendientes()
    {
        var antes = await Datos.Resumen.ObtenerAsync(null, Dueno.Id);
        var (_, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, await CrearProductoAsync(33), 2);
        var ahora = await Datos.Resumen.ObtenerAsync(null, Dueno.Id);
        Assert.True(ahora.EsHoy);
        Assert.Equal((1, 1, 66m), (ahora.Pendientes!.MesasAbiertas - antes.Pendientes!.MesasAbiertas,
            ahora.Pendientes.CuentasPorCobrar - antes.Pendientes.CuentasPorCobrar, ahora.Pendientes.MontoPorCobrar - antes.Pendientes.MontoPorCobrar));
    }

    [Fact]
    public async Task Solo_el_dueno_y_nunca_un_dia_futuro()
    {
        await ReglaAsync("Solo el dueño", () => Datos.Resumen.ObtenerAsync(null, Cajero.Id));
        await ReglaAsync("todavía no llega", () => Datos.Resumen.ObtenerAsync(DateOnly.FromDateTime(DateTime.Now).AddDays(3), Dueno.Id));
    }

    [Fact]
    public async Task Un_corte_mal_escrito_usa_las_23_y_lo_avisa()
    {
        await RootAsync("UPDATE configuracion SET valor = '25:99' WHERE clave = 'hora_corte_dia'");
        try
        {
            var r = await Datos.Resumen.ObtenerAsync(new DateOnly(2019, 1, 1), Dueno.Id);
            Assert.False(r.CorteValido);
            Assert.Equal(new DateTime(2018, 12, 31, 23, 0, 0), r.Desde);
        }
        finally { await RootAsync("UPDATE configuracion SET valor = '23:00' WHERE clave = 'hora_corte_dia'"); }
    }
}

[Trait("Categoria", "Datos")]
public class PruebasRespaldo : PruebaConBase
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), "lacasa-pruebas-" + Guid.NewGuid().ToString("N"));
    private string Local => Path.Combine(_carpeta, "local");
    private string Usb => Path.Combine(_carpeta, "usb");   // una carpeta hace de memoria USB

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        Directory.CreateDirectory(Usb);
        // Docker informa una ruta de Linux: se usa el mysqldump 8.4 de Windows. En 8.0 se usa el que informa el servidor.
        ServicioRespaldo.CarpetaMySqlElegida = Ajustes.Es80 ? null : Servidor.CarpetaMySql;
    }

    public override ValueTask DisposeAsync()
    {
        ServicioRespaldo.CarpetaMySqlElegida = null;
        if (Directory.Exists(_carpeta)) Directory.Delete(_carpeta, true);
        return base.DisposeAsync();
    }

    [Fact]
    public async Task Con_el_usuario_limitado_deja_dos_copias_completas_e_iguales()
    {
        var origen = await Datos.Respaldos.PrepararAsync(Cajero.Id);
        Assert.Equal((Servidor.App, 12), (origen.Usuario, origen.Tablas.Count));
        var r = await ServicioRespaldo.RespaldarAsync(origen, Usb, Local);
        Assert.Null(r.FallaLocal);
        Assert.Null(r.FallaUsb);
        Assert.Matches(@"^lacasadepapa_\d{4}-\d\d-\d\d_\d{6}\.sql$", r.Archivo);
        Assert.Equal(Path.Combine(Usb, ServicioRespaldo.NombreCarpeta, r.Archivo), r.RutaUsb);
        Assert.Equal(File.ReadAllBytes(r.RutaLocal!), File.ReadAllBytes(r.RutaUsb!));
        ServicioRespaldo.RevisarVolcado(r.RutaLocal!, origen.Tablas);
        Assert.Empty(Directory.GetFiles(_carpeta, "*.parcial", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"*_{r.Archivo}"));
        Assert.DoesNotContain(origen.Contrasena, File.ReadAllText(r.RutaLocal!));
    }

    [Fact]
    public async Task Las_dos_copias_son_independientes()
    {
        var origen = await Datos.Respaldos.PrepararAsync(null);
        var sinUsb = await ServicioRespaldo.RespaldarAsync(origen, null, Local);
        Assert.NotNull(sinUsb.RutaLocal);
        Assert.Null(sinUsb.RutaUsb);

        var estorbo = Path.Combine(_carpeta, "archivo");   // un archivo donde debería ir la carpeta
        File.WriteAllText(estorbo, "");
        var soloUsb = await ServicioRespaldo.RespaldarAsync(origen, Usb, estorbo);
        Assert.NotNull(soloUsb.RutaUsb);
        Assert.Contains("la carpeta de la computadora", soloUsb.FallaLocal);
        await ReglaAsync("No se pudo guardar", () => ServicioRespaldo.RespaldarAsync(origen, null, estorbo));
    }

    [Fact]
    public async Task Una_contrasena_mala_o_sin_mysqldump_no_deja_archivos()
    {
        var origen = await Datos.Respaldos.PrepararAsync(Cajero.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ServicioRespaldo.RespaldarAsync(origen with { Contrasena = "mala" }, Usb, Local));
        ServicioRespaldo.CarpetaMySqlElegida = _carpeta;
        await ReglaAsync("mysqldump", () => ServicioRespaldo.RespaldarAsync(origen, Usb, Local));
        Assert.Empty(Directory.GetFiles(_carpeta, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Un_volcado_incompleto_se_rechaza()
    {
        var archivo = Path.Combine(_carpeta, "v.sql");
        File.WriteAllText(archivo, "CREATE TABLE `mesas` (\n);\n");
        Assert.Contains("marca final", Assert.Throws<InvalidDataException>(() => ServicioRespaldo.RevisarVolcado(archivo, ["mesas"])).Message);
        File.AppendAllText(archivo, "-- Dump completed on hoy\n");
        ServicioRespaldo.RevisarVolcado(archivo, ["mesas"]);
        Assert.Contains("pagos", Assert.Throws<InvalidDataException>(() => ServicioRespaldo.RevisarVolcado(archivo, ["mesas", "pagos"])).Message);
        Assert.Throws<InvalidDataException>(() => ServicioRespaldo.RevisarVolcado(archivo, []));
    }

    [Fact]
    public void Localmente_conserva_30_y_no_toca_otros_archivos()
    {
        Directory.CreateDirectory(Local);
        string Archivo(int i) => $"lacasadepapa_2026-01-{i:00}_120000.sql";
        for (var i = 1; i <= 31; i++) File.WriteAllText(Path.Combine(Local, Archivo(i)), "");
        File.WriteAllText(Path.Combine(Local, "lacasadepapa_2020-01-01_120000_antes_menu.sql"), "");
        File.WriteAllText(Path.Combine(Local, "fotos.sql"), "");
        ServicioRespaldo.QuitarLocalesViejos(Local, "lacasadepapa", Archivo(1));   // el recién hecho nunca se quita
        var quedan = Directory.GetFiles(Local).Select(Path.GetFileName).ToList();
        Assert.Equal(32, quedan.Count);
        Assert.Contains(Archivo(1), quedan);
        Assert.DoesNotContain(Archivo(2), quedan);
    }

    [Fact]
    public async Task Solo_el_respaldo_a_USB_cuenta_para_el_aviso()
    {
        var antes = (await Datos.Respaldos.ObtenerEstadoAsync()).Ultimo;
        await Datos.Respaldos.RegistrarLocalAsync(Cajero.Id, "local");
        await Datos.Respaldos.RegistrarFallidoAsync(null, "falló");
        Assert.Equal(antes, (await Datos.Respaldos.ObtenerEstadoAsync()).Ultimo);
        await Datos.Respaldos.RegistrarUsbAsync(Cajero.Id, "usb");
        var estado = await Datos.Respaldos.ObtenerEstadoAsync();
        Assert.False(estado.EstaVencido(DateTime.Now));
        Assert.True(estado.EstaVencido(DateTime.Now.AddHours(25)));

        var historial = await Datos.Respaldos.ListarHistorialAsync(Dueno.Id);
        Assert.Equal([true, false, false], historial.Take(3).Select(h => h.EnUsb));
        Assert.Null(historial[1].Usuario);
        await ReglaAsync("Solo el dueño", () => Datos.Respaldos.ListarHistorialAsync(Cajero.Id));
    }

    [Fact]
    public void El_aviso_de_vencido_respeta_las_horas()
    {
        var ahora = new DateTime(2026, 12, 26, 12, 0, 0);
        Assert.True(new EstadoRespaldo(null, 24).EstaVencido(ahora));
        Assert.False(new EstadoRespaldo(ahora.AddHours(-24), 24).EstaVencido(ahora));
        Assert.True(new EstadoRespaldo(ahora.AddHours(-24).AddSeconds(-1), 24).EstaVencido(ahora));
    }
}
