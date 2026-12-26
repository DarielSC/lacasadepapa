using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Pruebas;

/// <summary>
/// Dos ventanas trabajando a la vez. El orden se fuerza con bloqueos reales, no con pausas:
/// "Retencion" detiene a la primera operación a la mitad, se comprueba que la segunda ya está esperando y se suelta.
/// </summary>
[Trait("Categoria", "Datos")]
[Trait("Tema", "Concurrencia")]
public class PruebasConcurrencia : PruebaConBase
{
    /// <summary>
    /// Deja una comanda a medio guardar (ya bloqueó mesa y cuenta, espera al producto), arranca la otra operación,
    /// que queda esperando la mesa, y suelta la comanda. Es lo que pasa si se pulsan casi al mismo tiempo.
    /// </summary>
    private static async Task<(Exception? Comanda, Exception? Otra)> ComandaAMediasYLuegoAsync(int cuenta, Producto p, Func<Task> otra)
    {
        await using var freno = await Retencion.TomarAsync("SELECT id FROM productos WHERE id = @Id FOR UPDATE", new { p.Id });
        var comanda = Task.Run(async () => await Record.ExceptionAsync(() => CapturarAsync(cuenta, p)));
        await EsperarBloqueadasAsync(1);
        var segunda = Task.Run(async () => await Record.ExceptionAsync(otra));
        await EsperarBloqueadasAsync(2);
        await freno.SoltarAsync();
        return (await comanda, await segunda);
    }

    [Fact]
    public async Task Cerrar_mesa_mientras_se_guarda_una_comanda_no_deja_consumos_sin_cobrar()
    {
        var p = await CrearProductoAsync(100);
        var (mesa, cuenta, _) = await AbrirMesaAsync();

        var (comanda, cierre) = await ComandaAMediasYLuegoAsync(cuenta, p, () => Datos.Mesas.CerrarAsync(mesa, Cajero.Id));

        Assert.Null(comanda);
        Assert.Single(await ConsumosAsync(cuenta));
        var estado = await EstadoMesaAsync(mesa);
        Assert.True(estado == "abierta" && cierre is ReglaNegocioException,
            $"La mesa quedó «{estado}» y la cuenta «{await EstadoCuentaAsync(cuenta)}» con un consumo activo de $100.00 sin cobrar. Error al cerrar: {cierre?.Message ?? "ninguno"}");
    }

    [Fact]
    public async Task Quitar_cuenta_mientras_se_guarda_una_comanda_no_pierde_los_consumos()
    {
        var p = await CrearProductoAsync(100);
        var (mesa, _, _) = await AbrirMesaAsync();
        var cuenta = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);

        var (comanda, quitar) = await ComandaAMediasYLuegoAsync(cuenta, p, () => Datos.Cuentas.QuitarAsync(cuenta, Cajero.Id));

        Assert.Null(comanda);
        Assert.Single(await ConsumosAsync(cuenta));
        var estado = await EstadoCuentaAsync(cuenta);
        Assert.True(estado == "abierta" && quitar is ReglaNegocioException,
            $"La cuenta quedó «{estado}» con un consumo activo de $100.00 sin cobrar. Error al quitar: {quitar?.Message ?? "ninguno"}");
    }

    [Fact]
    public async Task Quitar_a_la_vez_las_dos_unicas_cuentas_deja_una()
    {
        var (mesa, a, _) = await AbrirMesaAsync();
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);

        Exception?[] errores;
        await using (var freno = await Retencion.TomarAsync("SELECT id FROM mesas WHERE id = @mesa FOR UPDATE", new { mesa }))
        {
            var tareas = ALaVezAsync(() => Datos.Cuentas.QuitarAsync(a, Cajero.Id), () => Datos.Cuentas.QuitarAsync(b, Cajero.Id));
            await EsperarBloqueadasAsync(2);
            await freno.SoltarAsync();
            errores = await tareas;
        }

        var quedan = await ValorAsync<long>("SELECT COUNT(*) FROM cuentas WHERE mesa_id = @mesa AND estado = 'abierta'", new { mesa });
        Assert.True(quedan == 1 && errores.Count(e => e is ReglaNegocioException) == 1, $"Quedaron {quedan} cuentas en la mesa; debía quedar 1.");
    }

    [Fact]
    public async Task Doble_cobro_solo_guarda_uno()
    {
        var p = await CrearProductoAsync(80);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p);

        Exception?[] errores;
        await using (var freno = await Retencion.TomarAsync("SELECT id FROM mesas WHERE id = @mesa FOR UPDATE", new { mesa }))
        {
            // Con métodos distintos: el índice único por método no sería barrera
            var tareas = ALaVezAsync(() => CobrarAsync(cuenta, 80), () => CobrarAsync(cuenta, 80, MetodoPago.Tarjeta));
            await EsperarBloqueadasAsync(2);
            await freno.SoltarAsync();
            errores = await tareas;
        }

        Assert.Single(errores, e => e is null);
        Assert.Single(errores, e => e is CuentaNoCobrableException);
        Assert.Equal(80, await ValorAsync<decimal>("SELECT SUM(monto) FROM pagos WHERE cuenta_id = @cuenta", new { cuenta }));
        Assert.Single(await BitacoraAsync("cobrar_cuenta", cuenta));
    }

    [Fact]
    public async Task Un_consumo_agregado_durante_el_cobro_detiene_el_cobro()
    {
        var p = await CrearProductoAsync(50);
        var (_, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p);

        var (comanda, cobro) = await ComandaAMediasYLuegoAsync(cuenta, p, () => CobrarAsync(cuenta, 50));

        Assert.Null(comanda);
        Assert.IsType<TotalCambiadoException>(cobro);
        Assert.Equal("abierta", await EstadoCuentaAsync(cuenta));
        Assert.Equal(0, await ValorAsync<long>("SELECT COUNT(*) FROM pagos WHERE cuenta_id = @cuenta", new { cuenta }));
    }

    [Fact]
    public async Task Capturar_en_una_cuenta_que_se_esta_cobrando_no_guarda_la_comanda()
    {
        var p = await CrearProductoAsync(50);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p);

        Exception?[] errores;
        await using (var freno = await Retencion.TomarAsync("SELECT id FROM consumos WHERE cuenta_id = @cuenta FOR UPDATE", new { cuenta }))
        {
            var cobro = Task.Run(async () => await Record.ExceptionAsync(() => CobrarAsync(cuenta, 50)));
            await EsperarBloqueadasAsync(1);
            var comanda = Task.Run(async () => await Record.ExceptionAsync(() => CapturarAsync(cuenta, p)));
            await EsperarBloqueadasAsync(2);
            await freno.SoltarAsync();
            errores = [await cobro, await comanda];
        }

        Assert.Null(errores[0]);
        Assert.IsAssignableFrom<ReglaNegocioException>(errores[1]);
        Assert.Single(await ConsumosAsync(cuenta));
    }

    [Fact]
    public async Task Mover_y_cancelar_el_mismo_grupo_a_la_vez_solo_hace_uno()
    {
        var p = await CrearProductoAsync(70);
        var (mesa, a, _) = await AbrirMesaAsync();
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(a, p, 2);
        await CapturarAsync(a, p);
        var grupo = (await ConsumosAsync(a)).Select(c => new RenglonConsumo(c.Id, c.Cantidad, c.Cantidad)).ToList();

        Exception?[] errores;
        await using (var freno = await Retencion.TomarAsync("SELECT id FROM mesas WHERE id = @mesa FOR UPDATE", new { mesa }))
        {
            var tareas = ALaVezAsync(() => Datos.Consumos.MoverAsync(a, b, grupo, Cajero.Id),
                () => Datos.Consumos.CancelarAsync(a, grupo, "Error de captura", Dueno.Id, Cajero.Id));
            await EsperarBloqueadasAsync(2);
            await freno.SoltarAsync();
            errores = await tareas;
        }

        Assert.Single(errores, e => e is null);
        Assert.Single(errores, e => e is ConsumosCambiadosException);
        Assert.Equal(3, await ValorAsync<int>("SELECT SUM(cantidad) FROM consumos WHERE cuenta_id IN (@a, @b)", new { a, b }));
        var activos = await ValorAsync<int>("SELECT COALESCE(SUM(cantidad), 0) FROM consumos WHERE cuenta_id IN (@a, @b) AND estado = 'activo'", new { a, b });
        Assert.Equal(errores[0] is null ? 3 : 0, activos);
    }

    [Fact]
    public async Task Mover_en_sentidos_opuestos_no_se_traba()
    {
        var p = await CrearProductoAsync(10);
        var (mesa, a, _) = await AbrirMesaAsync();
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(a, p);
        await CapturarAsync(b, p);
        var deA = (await ConsumosAsync(a)).Select(c => new RenglonConsumo(c.Id, 1, 1)).ToList();
        var deB = (await ConsumosAsync(b)).Select(c => new RenglonConsumo(c.Id, 1, 1)).ToList();

        var errores = await ALaVezAsync(() => Datos.Consumos.MoverAsync(a, b, deA, Cajero.Id), () => Datos.Consumos.MoverAsync(b, a, deB, Cajero.Id));

        Assert.All(errores, Assert.Null);
        Assert.Single(await ConsumosAsync(a));
        Assert.Single(await ConsumosAsync(b));
    }

    [Fact]
    public async Task Abrir_a_la_vez_dos_mesas_con_el_mismo_nombre_solo_abre_una()
    {
        var nombre = Nombre("ZZ doble");
        var errores = await ALaVezAsync(() => Datos.Mesas.AbrirAsync(nombre, "Ana", Cajero.Id), () => Datos.Mesas.AbrirAsync(nombre, "Ana", Cajero.Id));
        Assert.Equal(1, await ValorAsync<long>("SELECT COUNT(*) FROM mesas WHERE nombre = @nombre", new { nombre }));
        Assert.Single(errores, e => e is null);
        Assert.Single(errores, e => e is ReglaNegocioException);
    }

    [Fact]
    public async Task Cambiar_el_precio_mientras_se_confirma_no_guarda_el_precio_viejo()
    {
        var p = await CrearProductoAsync(40);
        var (_, cuenta, _) = await AbrirMesaAsync();

        Exception? comanda;
        await using (var freno = await Retencion.TomarAsync("UPDATE productos SET precio_venta = 45 WHERE id = @Id", new { p.Id }))
        {
            var tarea = Task.Run(async () => await Record.ExceptionAsync(() => CapturarAsync(cuenta, p)));
            await EsperarBloqueadasAsync(1);
            await freno.SoltarAsync();
            comanda = await tarea;
        }

        Assert.Equal(45, Assert.IsType<PreciosCambiadosException>(comanda).PreciosNuevos[p.Id]);
        Assert.Empty(await ConsumosAsync(cuenta));
    }

    [Fact]
    public async Task Crear_a_la_vez_dos_productos_con_el_mismo_nombre_solo_crea_uno()
    {
        await CrearProductoAsync(1);   // que la categoría ya exista
        var nombre = Nombre("ZZ gemelo");
        Exception?[] errores;
        await using (var freno = await Retencion.TomarAsync("SELECT id FROM categorias WHERE nombre = 'ZZ pruebas' FOR UPDATE", new { }))
        {
            var tareas = ALaVezAsync(() => CrearProductoAsync(10, nombre: nombre), () => CrearProductoAsync(20, nombre: nombre));
            await EsperarBloqueadasAsync(2);
            await freno.SoltarAsync();
            errores = await tareas;
        }
        var hay = await ValorAsync<long>("SELECT COUNT(*) FROM productos WHERE nombre = @nombre", new { nombre });
        Assert.True(hay == 1, $"Quedaron {hay} productos llamados «{nombre}».");
        Assert.Single(errores, e => e is ReglaNegocioException);
    }

    [Fact]
    public async Task Dos_duenos_que_se_desactivan_a_la_vez_no_dejan_el_sistema_sin_dueno()
    {
        var a = await CrearUsuarioAsync("dueno");
        var b = await CrearUsuarioAsync("dueno");
        // Solo cuentan estos dos: los demás dueños se apartan mientras dura la prueba
        var otros = await FilasAsync<int>("SELECT id FROM usuarios WHERE rol = 'dueno' AND activo = 1 AND id NOT IN @ids", new { ids = new[] { a.Id, b.Id } });
        await RootAsync("UPDATE usuarios SET activo = 0 WHERE id IN @otros", new { otros });
        try
        {
            Exception?[] errores;
            await using (var freno = await Retencion.TomarAsync("SELECT id FROM usuarios WHERE id IN @ids FOR UPDATE", new { ids = new[] { a.Id, b.Id } }))
            {
                var tareas = ALaVezAsync(() => Datos.Usuarios.CambiarActivoAsync(b.Id, false, a.Id), () => Datos.Usuarios.CambiarActivoAsync(a.Id, false, b.Id));
                await EsperarBloqueadasAsync(2);
                await freno.SoltarAsync();
                errores = await tareas;
            }
            var quedan = await ValorAsync<long>("SELECT COUNT(*) FROM usuarios WHERE rol = 'dueno' AND activo = 1");
            Assert.True(quedan == 1, $"Quedaron {quedan} dueños activos.");
            Assert.Single(errores, e => e is ReglaNegocioException);
        }
        finally
        {
            await RootAsync("UPDATE usuarios SET activo = 1 WHERE id IN @otros; UPDATE usuarios SET activo = 0 WHERE id IN @ids", new { otros, ids = new[] { a.Id, b.Id } });
        }
    }

    [Theory]
    [InlineData("ZZ Piña", "zz pina")] [InlineData("ZZ Igual", "ZZ Igual")]
    public async Task El_mismo_nombre_a_la_vez_en_categorias_distintas_tampoco_se_repite(string uno, string otro)
    {
        await CrearProductoAsync(1);
        var sufijo = Nombre("");
        var otra = Nombre("ZZ cat");
        Exception?[] errores;
        await using (var freno = await Retencion.TomarAsync("SELECT id FROM categorias WHERE nombre = 'ZZ pruebas' FOR UPDATE", new { }))
        {
            var primera = Task.Run(async () => await Record.ExceptionAsync(() => CrearProductoAsync(10, nombre: uno + sufijo)));
            await EsperarBloqueadasAsync(1);
            var segunda = Task.Run(async () => await Record.ExceptionAsync(() => Datos.Productos.GuardarAsync(
                new Producto { Nombre = otro + sufijo, CategoriaNombre = otra, PrecioVenta = 10 }, Dueno.Id)));
            await Task.WhenAny(segunda, EsperarBloqueadasAsync(2));   // sin protección, la segunda ni siquiera espera
            await freno.SoltarAsync();
            errores = [await primera, await segunda];
        }
        Assert.Equal(1, await ValorAsync<long>("SELECT COUNT(*) FROM productos WHERE nombre = @n", new { n = uno + sufijo }));
        Assert.Single(errores, e => e is ReglaNegocioException);
    }

    [Fact]
    public async Task Cinco_PIN_equivocados_a_la_vez_se_cuentan_y_bloquean()
    {
        var errores = await ALaVezAsync(Enumerable.Range(0, 5).Select(_ => (Func<Task>)(() => Datos.Usuarios.ValidarPinAsync(Cajero.Id, "0000"))).ToArray());
        Assert.All(errores, Assert.Null);
        Assert.True(await ValorAsync<bool>("SELECT bloqueado_hasta > NOW() FROM usuarios WHERE id = @Id", new { Cajero.Id }));
    }
}
