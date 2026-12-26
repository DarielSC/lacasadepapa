using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using lacasadepapa.ViewModels;

namespace lacasadepapa.Pruebas;

/// <summary>Pantalla de Mesas sin ventana: ViewModels reales, base real e IDialogos simulado.</summary>
public abstract class PruebaDeMesas : PruebaConBase
{
    protected DialogosFalsos Dialogos { get; } = new();
    protected MesasViewModel Vm { get; private set; } = null!;

    protected async Task AbrirPantallaAsync(int? mesa = null)
    {
        Vm = new MesasViewModel(Datos.Mesas, Datos.Cuentas, Datos.Productos, Datos.Consumos, Datos.Pagos, Datos.Usuarios, Dialogos);
        Vm.RecargarCommand.Execute(null);
        await HiloUi.EsperarAsync(() => !Vm.Ocupado, "cargar las mesas");
        if (mesa is null) return;
        Vm.MesaSeleccionada = Vm.Mesas.Single(m => m.Id == mesa);
        await HiloUi.EsperarAsync(() => Vm.Cuentas.Count > 0, "cargar las cuentas");
    }

    /// <summary>Espera a que terminen la operación y la recarga de cuentas que deja en marcha.</summary>
    protected Task ListoAsync(Func<bool> condicion, string que) => HiloUi.EsperarAsync(() => !Vm.Ocupado && condicion(), que);

    protected CuentaViewModel Cuenta(string nombre) => Vm.Cuentas.Single(c => c.Nombre == nombre);

    protected async Task<CapturaViewModel> CapturarEnAsync(string cuenta)
    {
        Cuenta(cuenta).CapturarCommand.Execute(null);
        var captura = Vm.CapturaActual!;
        await HiloUi.EsperarAsync(() => !captura.Cargando, "cargar productos");
        return captura;
    }

    /// <summary>Mesa con la cuenta Ana ya con consumos, y la pantalla mostrándola.</summary>
    protected async Task<(int Mesa, int Cuenta, Producto P)> MesaConConsumoAsync(decimal precio, params int[] comandas)
    {
        var p = await CrearProductoAsync(precio);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        foreach (var piezas in comandas) await CapturarAsync(cuenta, p, piezas);
        await AbrirPantallaAsync(mesa);
        return (mesa, cuenta, p);
    }
}

[Trait("Categoria", "ViewModels")]
public class PruebasMesasViewModel : PruebaDeMesas
{
    [Fact]
    public Task Abrir_agregar_quitar_y_cerrar() => HiloUi.CorrerAsync(async () =>
    {
        await AbrirPantallaAsync();
        Vm.MostrarAbrirMesaCommand.Execute(null);
        Assert.True(Vm.FormularioAbrirVisible);
        Assert.False(Vm.AbrirMesaCommand.CanExecute(null));
        var nombre = Vm.NombreMesaNueva = Nombre("ZZ vm");
        Vm.NombreCuentaNueva = "Ana";
        Vm.AbrirMesaCommand.Execute(null);
        Vm.AbrirMesaCommand.Execute(null);   // doble clic
        await ListoAsync(() => Vm.Cuentas.Count == 1, "abrir la mesa");
        Assert.Equal((nombre, false, $"Mesa «{nombre}» abierta."), (Vm.MesaSeleccionada!.Nombre, Vm.MensajeEsError, Vm.Mensaje));
        Assert.Equal(1, await ValorAsync<long>("SELECT COUNT(*) FROM mesas WHERE nombre = @nombre", new { nombre }));

        Cuenta("Ana").QuitarCommand.Execute(null);   // la única: se avisa sin preguntar
        await ListoAsync(() => Vm.MensajeEsError, "avisar de la única cuenta");
        Assert.Contains("única cuenta", Vm.Mensaje);
        Assert.Empty(Dialogos.Preguntas);

        Vm.NombreCuentaAgregar = "Beto";
        Vm.AgregarCuentaCommand.Execute(null);
        await ListoAsync(() => Vm.Cuentas.Count == 2, "agregar la cuenta");
        Assert.Equal("", Vm.NombreCuentaAgregar);

        Dialogos.Respuesta = false;
        Cuenta("Beto").QuitarCommand.Execute(null);
        await ListoAsync(() => Dialogos.Preguntas.Count == 1, "preguntar");
        Assert.Equal($"¿Quitar la cuenta «Beto» de la mesa «{nombre}»?", Dialogos.Preguntas[0]);
        Assert.Equal(2, Vm.Cuentas.Count);
        Dialogos.Respuesta = true;
        Cuenta("Beto").QuitarCommand.Execute(null);
        await ListoAsync(() => Vm.Cuentas.Count == 1, "quitar la cuenta");

        var mesa = Vm.MesaSeleccionada!.Id;
        Vm.CerrarMesaCommand.Execute(null);
        await ListoAsync(() => !Vm.HaySeleccion, "cerrar la mesa");
        Assert.Contains("se cerrará en $0.00", Dialogos.Preguntas[^1]);
        Assert.Equal("cerrada", await EstadoMesaAsync(mesa));
        Assert.DoesNotContain(Vm.Mesas, m => m.Id == mesa);
    });

    [Fact]
    public Task Cerrar_con_consumos_avisa_antes_de_preguntar() => HiloUi.CorrerAsync(async () =>
    {
        await MesaConConsumoAsync(10, 1);
        Vm.CerrarMesaCommand.Execute(null);
        await ListoAsync(() => Vm.MensajeEsError, "avisar");
        Assert.Contains("consumos sin cobrar", Vm.Mensaje);
        Assert.Empty(Dialogos.Preguntas);
    });

    [Fact]
    public Task Agrupa_iguales_y_separa_los_cancelados() => HiloUi.CorrerAsync(async () =>
    {
        var p = await CrearProductoAsync(70);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p, 2);
        await CapturarAsync(cuenta, p, 1);
        p.PrecioVenta = 80;
        await Datos.Productos.GuardarAsync(p, Dueno.Id);
        await CapturarAsync(cuenta, p, 1);   // otro precio: otro renglón
        var ultimo = (await ConsumosAsync(cuenta))[1];
        await Datos.Consumos.CancelarAsync(cuenta, [new(ultimo.Id, 1, 1)], "Error", Dueno.Id, Cajero.Id);
        await AbrirPantallaAsync(mesa);
        var ana = Cuenta("Ana");
        Assert.Equal([$"2× {p.Nombre}", $"1× {p.Nombre}"], ana.Consumos.Select(c => c.Descripcion));
        Assert.Equal("$220.00", ana.TotalTexto);
        Assert.Equal("Cancelado: Error", Assert.Single(ana.Cancelados).MotivoTexto);
    });

    [Fact]
    public Task Solo_se_marca_en_una_cuenta_y_los_botones_explican_por_que_no() => HiloUi.CorrerAsync(async () =>
    {
        var (mesa, _, p) = await MesaConConsumoAsync(10, 1);
        Cuenta("Ana").Consumos[0].AlternarCommand.Execute(null);
        Assert.False(Vm.MoverConsumosCommand.CanExecute(null));
        Assert.True(Vm.CancelarConsumoCommand.CanExecute(null));
        Assert.Contains("hace falta otra cuenta", Vm.AyudaSeleccion);

        var beto = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(beto, p);
        await AbrirPantallaAsync(mesa);
        Cuenta("Ana").Consumos[0].AlternarCommand.Execute(null);
        Cuenta("Beto").Consumos[0].AlternarCommand.Execute(null);
        Assert.Equal("Beto", Vm.CuentaConSeleccion!.Nombre);
        Assert.Empty(Cuenta("Ana").Seleccionados);
        Assert.True(Vm.MoverConsumosCommand.CanExecute(null));
    });

    [Fact]
    public Task Sin_conexion_muestra_un_mensaje_generico() => HiloUi.CorrerAsync(async () =>
    {
        var rotos = new lacasadepapa.Datos.ContenedorDatos("Server=127.0.0.1;Port=1;Database=x;User ID=x;Password=secreta;ConnectionTimeout=2");
        var vm = new MesasViewModel(rotos.Mesas, rotos.Cuentas, rotos.Productos, rotos.Consumos, rotos.Pagos, rotos.Usuarios, Dialogos);
        vm.RecargarCommand.Execute(null);
        await HiloUi.EsperarAsync(() => !vm.Ocupado, "fallar");
        Assert.Equal("No se pudo cargar las mesas. Revisa la conexión con la base de datos e intenta de nuevo.", vm.Mensaje);
    });
}

[Trait("Categoria", "ViewModels")]
public class PruebasCapturaViewModel : PruebaDeMesas
{
    [Fact]
    public Task Botones_mas_menos_y_confirmar() => HiloUi.CorrerAsync(async () =>
    {
        var p = await CrearProductoAsync(35);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await AbrirPantallaAsync(mesa);
        var c = await CapturarEnAsync("Ana");
        Assert.False(c.ConfirmarCommand.CanExecute(null));
        Assert.False(c.DescartarCommand.CanExecute(null));

        c.Categorias.Single(x => x.Nombre == "ZZ pruebas").SeleccionarCommand.Execute(null);
        Assert.True(c.CategoriaSeleccionada!.EsSeleccionada);
        Assert.Single(c.Categorias, x => x.EsSeleccionada);
        var boton = c.CategoriaSeleccionada.Productos.Single(x => x.Id == p.Id);
        for (var i = 0; i < 3; i++) boton.AgregarCommand.Execute(null);
        var linea = Assert.Single(c.Lineas);
        linea.MenosCommand.Execute(null);
        Assert.Equal((2, "$70.00", "2 productos"), (linea.Cantidad, c.TotalTexto, c.PiezasTexto));
        Assert.Empty(await ConsumosAsync(cuenta));   // hasta confirmar, solo en memoria

        c.ConfirmarCommand.Execute(null);
        c.ConfirmarCommand.Execute(null);   // doble clic
        await ListoAsync(() => !Vm.EnCaptura && Vm.Cuentas.Count == 1 && Vm.HayMensaje, "guardar la comanda");
        Assert.Equal("Comanda guardada: 2 productos, $70.00.", Vm.Mensaje);
        Assert.Equal(2, Assert.Single(await ConsumosAsync(cuenta)).Cantidad);
    });

    [Fact]
    public Task Buscador_escaner_y_quitar_el_ultimo() => HiloUi.CorrerAsync(async () =>
    {
        var sufijo = Nombre("");
        var codigo = Nombre("E").Replace(" ", "");
        var a = await CrearProductoAsync(10, nombre: "ZZ Piña A" + sufijo, codigo: codigo);
        var b = await CrearProductoAsync(20, nombre: "ZZ Piña B" + sufijo);
        var (mesa, _, _) = await AbrirMesaAsync();
        await AbrirPantallaAsync(mesa);
        var c = await CapturarEnAsync("Ana");

        c.Busqueda = "pina" + sufijo.ToUpper();
        Assert.Equal([a.Id, b.Id], c.Resultados.Select(r => r.Id));
        c.MoverSeleccion(1);
        c.MoverSeleccion(1);   // no se pasa del último
        c.AgregarBusquedaCommand.Execute(null);
        Assert.Equal((b.Id, ""), (Assert.Single(c.Lineas).ProductoId, c.Busqueda));
        c.Lineas[0].MenosCommand.Execute(null);
        Assert.True(c.ComandaVacia);

        c.Busqueda = "no hay nada así";
        Assert.True(c.SinResultados);
        c.AgregarBusquedaCommand.Execute(null);
        Assert.Contains("Ningún producto coincide", Vm.Mensaje);

        Vm.EscaneoRecibido(codigo);
        await HiloUi.EsperarAsync(() => c.Lineas.Count == 1, "agregar por escaneo");
        Assert.Contains("(1 en la comanda)", Vm.Mensaje);
        await Datos.Productos.CambiarActivoAsync(a.Id, false, Dueno.Id);
        await c.AgregarPorCodigoAsync(codigo);
        Assert.Contains("está inactivo", Vm.Mensaje);
        await c.AgregarPorCodigoAsync("000");
        Assert.Contains("No hay ningún producto con el código 000", Vm.Mensaje);
        Assert.Equal(1, c.Piezas);
    });

    [Fact]
    public Task Si_cambia_el_precio_actualiza_la_comanda_y_no_guarda() => HiloUi.CorrerAsync(async () =>
    {
        var p = await CrearProductoAsync(40, codigo: Nombre("P"));
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await AbrirPantallaAsync(mesa);
        var c = await CapturarEnAsync("Ana");
        await c.AgregarPorCodigoAsync(p.CodigoBarras!);
        p.PrecioVenta = 45;
        await Datos.Productos.GuardarAsync(p, Dueno.Id);
        c.ConfirmarCommand.Execute(null);
        await HiloUi.EsperarAsync(() => !c.Ocupado && Vm.MensajeEsError, "avisar del precio");
        Assert.Contains("$40.00 → $45.00", Vm.Mensaje);
        Assert.Equal("$45.00", c.TotalTexto);
        Assert.Empty(await ConsumosAsync(cuenta));
        c.ConfirmarCommand.Execute(null);
        await ListoAsync(() => !Vm.EnCaptura, "guardar con el precio nuevo");
        Assert.Equal(45, Assert.Single(await ConsumosAsync(cuenta)).PrecioUnitario);
    });

    [Fact]
    public Task No_pasa_de_999_y_salir_pregunta() => HiloUi.CorrerAsync(async () =>
    {
        var p = await CrearProductoAsync(1, codigo: Nombre("Q"));
        var (mesa, _, _) = await AbrirMesaAsync();
        await AbrirPantallaAsync(mesa);
        var c = await CapturarEnAsync("Ana");
        await c.AgregarPorCodigoAsync(p.CodigoBarras!);
        for (var i = 0; i < 1000; i++) c.Lineas[0].MasCommand.Execute(null);
        Assert.Equal(999, c.Piezas);
        Assert.Contains("más de 999", Vm.Mensaje);

        Dialogos.Respuesta = false;
        Assert.False(Vm.PuedeSalirDelPanel());
        Vm.MostrarAbrirMesaCommand.Execute(null);
        Assert.True(Vm.EnCaptura && !Vm.FormularioAbrirVisible);
        Dialogos.Respuesta = true;
        c.DescartarCommand.Execute(null);
        Assert.True(c.ComandaVacia);
        var preguntas = Dialogos.Preguntas.Count;
        Assert.True(Vm.PuedeSalirDelPanel());   // vacía: no pregunta
        Assert.Equal(preguntas, Dialogos.Preguntas.Count);
        Assert.False(Vm.EnCaptura);
    });
}

[Trait("Categoria", "ViewModels")]
public class PruebasCobroViewModel : PruebaDeMesas
{
    private async Task<(CobroViewModel C, int Cuenta, Producto P)> AbrirCobroAsync(decimal total)
    {
        var (_, cuenta, p) = await MesaConConsumoAsync(total, 1);
        Cuenta("Ana").CobrarCommand.Execute(null);
        return (Vm.CobroActual!, cuenta, p);
    }

    private static RenglonPagoViewModel Pago(CobroViewModel c, string metodo) => c.Pagos.Single(p => p.Metodo == metodo);
    private static void Propina(CobroViewModel c, string monto, string? metodo = null)
    {
        c.PropinaTexto = monto;
        if (metodo is not null) c.MetodosPropina.Single(m => m.Metodo == metodo).SeleccionarCommand.Execute(null);
    }

    [Fact]
    public Task Efectivo_con_propina_y_cambio() => HiloUi.CorrerAsync(async () =>
    {
        var (c, cuenta, _) = await AbrirCobroAsync(180);
        Assert.Contains("Faltan $180.00", c.Ayuda);
        Pago(c, "efectivo").LlenarCommand.Execute(null);
        Propina(c, "20");   // toda la cuenta en un método: se propone ese
        Assert.Contains("(cuenta $180.00 + propina $20.00)", c.EfectivoTexto);
        c.PagoConTexto = "199.99";
        Assert.Contains("no alcanza: faltan $0.01", c.Ayuda);
        Assert.False(c.CobrarCommand.CanExecute(null));
        c.PagoConTexto = "200";
        Assert.Equal(("$0.00", ""), (c.CambioTexto, c.Ayuda));
        c.PagoConTexto = "500";
        Assert.Equal(("$300.00", "$200.00"), (c.CambioTexto, c.TotalACobrarTexto));

        c.CobrarCommand.Execute(null);
        await ListoAsync(() => !Vm.EnCobro && Vm.HayMensaje, "cobrar");
        var pregunta = Assert.Single(Dialogos.Preguntas);
        Assert.Contains("Efectivo: recibir $200.00 (incluye propina $20.00)", pregunta);
        Assert.Contains("Pagó con $500.00 · Cambio: $300.00", pregunta);
        Assert.Contains("no se puede deshacer", pregunta);
        Assert.EndsWith("Efectivo, cambio $300.00.", Vm.Mensaje);
        Assert.Equal("cerrada", await EstadoCuentaAsync(cuenta));
    });

    [Theory]
    [InlineData("tarjeta", "Cobrar en terminal Clip: $260.00 (incluye propina $80.00)")]
    [InlineData("transferencia", "Transferencia a recibir: $260.00 (incluye propina $80.00)")]
    [InlineData("efectivo", "Recibir en efectivo: $260.00 (incluye propina $80.00)")]
    public Task Cada_medio_muestra_lo_que_recibe_de_verdad(string metodo, string texto) => HiloUi.CorrerAsync(async () =>
    {
        var (c, _, _) = await AbrirCobroAsync(180);
        Pago(c, metodo).LlenarCommand.Execute(null);
        Propina(c, "80", metodo);
        Assert.Equal(texto, Pago(c, metodo).MedioTexto);
        Assert.Equal(metodo == "efectivo", c.HayEfectivo);
        Assert.True(c.PagosCuadran);
    });

    [Fact]
    public Task Mixto_de_dos_exige_elegir_el_metodo_de_la_propina() => HiloUi.CorrerAsync(async () =>
    {
        var (c, cuenta, _) = await AbrirCobroAsync(300);
        Pago(c, "efectivo").MontoTexto = "100";
        Assert.Equal("Resto", Pago(c, "tarjeta").TextoBoton);
        Pago(c, "tarjeta").LlenarCommand.Execute(null);
        Assert.Equal("200.00", Pago(c, "tarjeta").MontoTexto);
        Propina(c, "30");
        Assert.Contains("Elige con qué método", c.Ayuda);
        Propina(c, "30", "tarjeta");
        c.PagoConTexto = "150";
        Assert.Equal(("", "$50.00"), (c.Ayuda, c.CambioTexto));   // la propina va por Clip: no sale del efectivo
        c.CobrarCommand.Execute(null);
        await ListoAsync(() => !Vm.EnCobro, "cobrar");
        Assert.Contains("Clip: cobrar $230.00 en la terminal (incluye propina $30.00)", Dialogos.Preguntas[0]);
        Assert.Equal(300, await ValorAsync<decimal>("SELECT SUM(monto) FROM pagos WHERE cuenta_id = @cuenta", new { cuenta }));
    });

    [Fact]
    public Task Mixto_de_tres_con_la_propina_solo_en_efectivo() => HiloUi.CorrerAsync(async () =>
    {
        var (c, cuenta, _) = await AbrirCobroAsync(300);
        Pago(c, "efectivo").MontoTexto = "100.50";
        Pago(c, "tarjeta").MontoTexto = "99.50";
        Pago(c, "transferencia").LlenarCommand.Execute(null);
        Propina(c, "15", "efectivo");
        c.PagoConTexto = "200";
        Assert.Equal("$84.50", c.CambioTexto);
        c.CobrarCommand.Execute(null);
        await ListoAsync(() => !Vm.EnCobro, "cobrar");
        Assert.Contains("¿Ya verificaste que llegó la transferencia de $100.00?", Dialogos.Preguntas[0]);
        Assert.Equal(3, await ValorAsync<long>("SELECT COUNT(*) FROM pagos WHERE cuenta_id = @cuenta", new { cuenta }));
    });

    [Fact]
    public Task La_propina_en_un_medio_que_no_paga_tambien_se_muestra() => HiloUi.CorrerAsync(async () =>
    {
        var (c, _, _) = await AbrirCobroAsync(100);
        Pago(c, "tarjeta").LlenarCommand.Execute(null);
        Propina(c, "15", "efectivo");
        Assert.True(c.HayEfectivo);
        Assert.Equal("Recibir en efectivo: $15.00 (solo propina)", Pago(c, "efectivo").MedioTexto);
        c.PagoConTexto = "10";
        Assert.Contains("faltan $5.00", c.Ayuda);
        Propina(c, "15", "transferencia");
        c.CobrarCommand.Execute(null);
        await ListoAsync(() => !Vm.EnCobro, "cobrar");
        Assert.Contains("transferencia de $15.00", Dialogos.Preguntas[0]);
    });

    [Fact]
    public Task Pasarse_o_escribir_mal_no_deja_cobrar_y_Todo_vacia_los_demas() => HiloUi.CorrerAsync(async () =>
    {
        var (c, _, _) = await AbrirCobroAsync(100);
        Pago(c, "efectivo").MontoTexto = "100.01";
        Assert.Equal(("Sobra", "$0.01"), (c.PendienteEtiqueta, c.PendienteTexto));
        Pago(c, "efectivo").MontoTexto = "1,00";
        Assert.Contains("Revisa el monto de Efectivo", c.Ayuda);
        Pago(c, "efectivo").MontoTexto = "100";
        Pago(c, "tarjeta").LlenarCommand.Execute(null);
        Assert.Equal(("", "100.00"), (Pago(c, "efectivo").MontoTexto, Pago(c, "tarjeta").MontoTexto));
        c.PropinaTexto = "x";
        Assert.Contains("Revisa la propina", c.Ayuda);
    });

    [Fact]
    public Task Decir_No_no_cobra_y_salir_con_montos_pregunta() => HiloUi.CorrerAsync(async () =>
    {
        var (c, cuenta, _) = await AbrirCobroAsync(100);
        Pago(c, "efectivo").LlenarCommand.Execute(null);
        Dialogos.Respuesta = false;
        c.CobrarCommand.Execute(null);
        c.VolverCommand.Execute(null);
        Vm.EscaneoRecibido("12345678");   // un escaneo durante el cobro se ignora
        Assert.Equal(2, Dialogos.Preguntas.Count);
        Assert.Same(c, Vm.CobroActual);
        Assert.Equal("abierta", await EstadoCuentaAsync(cuenta));
        Dialogos.Respuesta = true;
        c.VolverCommand.Execute(null);
        Assert.False(Vm.EnCobro);
    });

    [Fact]
    public Task Si_el_total_cambio_actualiza_y_conserva_los_montos() => HiloUi.CorrerAsync(async () =>
    {
        var (c, cuenta, p) = await AbrirCobroAsync(100);
        Pago(c, "efectivo").LlenarCommand.Execute(null);
        await CapturarAsync(cuenta, p);
        c.CobrarCommand.Execute(null);
        await HiloUi.EsperarAsync(() => !c.Ocupado && c.TotalTexto == "$200.00", "actualizar el total");
        await HiloUi.EsperarAsync(() => Vm.MensajeEsError, "avisar");
        Assert.Contains("cambió de $100.00 a $200.00", Vm.Mensaje);
        Assert.Equal("100.00", Pago(c, "efectivo").MontoTexto);
        Assert.Contains("Faltan $100.00", c.Ayuda);
        Assert.Equal(0, await ValorAsync<long>("SELECT COUNT(*) FROM pagos WHERE cuenta_id = @cuenta", new { cuenta }));
    });

    [Fact]
    public Task Si_ya_la_cobraron_en_otra_ventana_sale_del_cobro() => HiloUi.CorrerAsync(async () =>
    {
        var (c, cuenta, _) = await AbrirCobroAsync(100);
        Pago(c, "efectivo").LlenarCommand.Execute(null);
        await CobrarAsync(cuenta, 100, MetodoPago.Tarjeta);
        c.CobrarCommand.Execute(null);
        await ListoAsync(() => !Vm.EnCobro && Vm.MensajeEsError, "salir del cobro");
        Assert.Contains("ya estaba pagada", Vm.Mensaje);
        Assert.Equal(1, await ValorAsync<long>("SELECT COUNT(*) FROM pagos WHERE cuenta_id = @cuenta", new { cuenta }));
    });
}

[Trait("Categoria", "ViewModels")]
public class PruebasMoverYCancelarViewModel : PruebaDeMesas
{
    [Fact]
    public Task Mover_toma_las_piezas_mas_recientes_y_divide() => HiloUi.CorrerAsync(async () =>
    {
        var p = await CrearProductoAsync(70);
        var (mesa, a, _) = await AbrirMesaAsync();
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(a, p, 2);
        await CapturarAsync(a, p, 3);
        var antes = await ConsumosAsync(a);
        await AbrirPantallaAsync(mesa);
        Cuenta("Ana").Consumos[0].AlternarCommand.Execute(null);
        Vm.MoverConsumosCommand.Execute(null);
        var m = Vm.MoverActual!;
        Assert.Equal("Mover a «Beto»", m.BotonTexto);   // único destino: ya elegido
        var linea = Assert.Single(m.Lineas);
        Assert.False(linea.MasCommand.CanExecute(null));
        linea.MenosCommand.Execute(null);
        Assert.Equal("4 productos · $280.00", m.ResumenTexto);
        m.MoverCommand.Execute(null);
        await ListoAsync(() => !Vm.EnMover && Vm.HayMensaje, "mover");
        Assert.Equal("Se movieron 4 productos ($280.00) de «Ana» a «Beto».", Vm.Mensaje);
        var queda = Assert.Single(await ConsumosAsync(a));
        Assert.Equal((antes[0].Id, 1), (queda.Id, queda.Cantidad));
        Assert.Equal(4, (await ConsumosAsync(b)).Sum(c => c.Cantidad));
    });

    [Fact]
    public Task Si_el_grupo_cambio_aunque_sea_en_lo_que_no_se_toca_no_mueve() => HiloUi.CorrerAsync(async () =>
    {
        var (mesa, a, p) = await MesaConConsumoAsync(70, 1, 1);
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await AbrirPantallaAsync(mesa);
        Cuenta("Ana").Consumos[0].AlternarCommand.Execute(null);
        Vm.MoverConsumosCommand.Execute(null);
        var m = Vm.MoverActual!;
        m.Lineas[0].MenosCommand.Execute(null);   // solo la más reciente
        var primero = (await ConsumosAsync(a))[0];
        await Datos.Consumos.CancelarAsync(a, [new(primero.Id, 1, 1)], "Error", Dueno.Id, Cajero.Id);
        m.MoverCommand.Execute(null);
        await ListoAsync(() => !Vm.EnMover && Vm.MensajeEsError, "avisar");
        Assert.Contains("ya estaba cancelado", Vm.Mensaje);
        Assert.Empty(await ConsumosAsync(b));
    });

    [Fact]
    public Task Cancelar_pide_motivo_y_PIN_del_dueno() => HiloUi.CorrerAsync(async () =>
    {
        var (_, cuenta, p) = await MesaConConsumoAsync(70, 3);
        Cuenta("Ana").Consumos[0].AlternarCommand.Execute(null);
        Vm.CancelarConsumoCommand.Execute(null);
        var c = Vm.CancelarActual!;
        await HiloUi.EsperarAsync(() => c.Duenos.Count > 0, "cargar dueños");
        var borrados = 0;
        c.PinBorrado += () => borrados++;
        Assert.Equal("Elige el motivo.", c.Ayuda);
        c.Motivos.Single(x => x.Nombre == "Otro").SeleccionarCommand.Execute(null);
        Assert.Equal((true, "Escribe el motivo."), (c.EsOtroMotivo, c.Ayuda));
        c.MotivoTexto = "Se cayó";
        c.Duenos.Single(d => d.Id == Dueno.Id).SeleccionarCommand.Execute(null);
        Assert.Equal("Falta el PIN del dueño.", c.Ayuda);
        c.Linea.MenosCommand.Execute(null);

        c.Pin = "0000";
        c.CancelarCommand.Execute(null);
        await HiloUi.EsperarAsync(() => !c.Ocupado && Vm.MensajeEsError, "rechazar el PIN");
        Assert.Contains("PIN incorrecto", Vm.Mensaje);
        Assert.Equal(("Falta el PIN del dueño.", true), (c.Ayuda, borrados > 0));
        Assert.Equal(1, await ValorAsync<int>("SELECT intentos_fallidos FROM usuarios WHERE id = @Id", new { Dueno.Id }));
        Assert.Equal(3, Assert.Single(await ConsumosAsync(cuenta)).Cantidad);

        c.Pin = PinDueno;
        c.CancelarCommand.Execute(null);
        await ListoAsync(() => !Vm.EnCancelar && Vm.HayMensaje, "cancelar");
        Assert.Equal($"Cancelados: 2× {p.Nombre} ($140.00) de «Ana». Motivo: Se cayó.", Vm.Mensaje);
        Assert.Equal(1, Assert.Single(await ConsumosAsync(cuenta)).Cantidad);
    });

    [Fact]
    public Task Cambiar_de_dueno_borra_el_PIN_escrito() => HiloUi.CorrerAsync(async () =>
    {
        var otro = await CrearUsuarioAsync("dueno");
        SesionUsuario.Iniciar(Dueno);
        await MesaConConsumoAsync(70, 1);
        Cuenta("Ana").Consumos[0].AlternarCommand.Execute(null);
        Vm.CancelarConsumoCommand.Execute(null);
        var c = Vm.CancelarActual!;
        await HiloUi.EsperarAsync(() => c.Duenos.Count > 1, "cargar dueños");
        Assert.Contains(Dueno.Nombre, c.PinEtiqueta);   // el dueño en sesión queda elegido
        c.Motivos[0].SeleccionarCommand.Execute(null);
        c.Pin = PinDueno;
        Assert.Equal("", c.Ayuda);
        c.Duenos.Single(d => d.Id == otro.Id).SeleccionarCommand.Execute(null);
        Assert.Equal("Falta el PIN del dueño.", c.Ayuda);
        Assert.True(Vm.PuedeSalirDelPanel());   // solo se pierde la selección: no pregunta
        Assert.Empty(Dialogos.Preguntas);
    });
}
