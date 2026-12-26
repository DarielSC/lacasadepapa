using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Pruebas;

[Trait("Categoria", "Datos")]
public class PruebasDatoConsumo : PruebaConBase
{
    [Fact]
    public async Task Confirmar_copia_precio_y_costo_y_no_cambian_despues()
    {
        var a = await CrearProductoAsync(35.50m, 12.25m);
        var b = await CrearProductoAsync(70, 30);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        var r = await Datos.Consumos.ConfirmarComandaAsync(cuenta, [new(a.Id, 2, 35.50m), new(b.Id, 1, 70)], Cajero.Id);
        Assert.Equal((3, 141m), (r.Piezas, r.Total));
        var detalle = Assert.Single(await BitacoraAsync("capturar_consumos", cuenta));
        Assert.Contains($"2× {a.Nombre}", detalle);
        Assert.Contains("total $141.00", detalle);

        a.PrecioVenta = 99; a.Costo = 50;
        await Datos.Productos.GuardarAsync(a, Dueno.Id);
        Assert.Equal("35.50/12.25", await ValorAsync<string>("SELECT CONCAT(precio_unitario, '/', costo_unitario) FROM consumos WHERE cuenta_id = @cuenta AND producto_id = @Id", new { cuenta, a.Id }));
        Assert.Equal(141, (await Datos.Consumos.ListarActivosPorMesaAsync(mesa)).Sum(c => c.Subtotal));
    }

    [Fact]
    public async Task Otra_comanda_del_mismo_producto_va_en_otro_renglon()
    {
        var p = await CrearProductoAsync(10);
        var (_, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p, 2);
        await CapturarAsync(cuenta, p, 3);
        Assert.Equal([2, 3], (await ConsumosAsync(cuenta)).Select(c => c.Cantidad));
    }

    [Fact]
    public async Task Si_algo_no_vale_no_se_guarda_nada_de_la_comanda()
    {
        var bueno = await CrearProductoAsync(10);
        var inactivo = await CrearProductoAsync(10);
        var (_, cuenta, _) = await AbrirMesaAsync();
        await Datos.Productos.CambiarActivoAsync(inactivo.Id, false, Dueno.Id);
        Task Confirmar(params RenglonComanda[] r) => Datos.Consumos.ConfirmarComandaAsync(cuenta, r, Cajero.Id);

        await ReglaAsync("ya no está activo", () => Confirmar(new(bueno.Id, 1, 10), new(inactivo.Id, 1, 10)));
        await ReglaAsync("(producto 2147483647)", () => Confirmar(new(bueno.Id, 1, 10), new(int.MaxValue, 1, 10)));
        await ReglaAsync("vacía", () => Confirmar());
        await ReglaAsync("de 1 a 999", () => Confirmar(new RenglonComanda(bueno.Id, 0, 10)));
        await ReglaAsync("de 1 a 999", () => Confirmar(new RenglonComanda(bueno.Id, 1000, 10)));
        await ReglaAsync("repetido", () => Confirmar(new(bueno.Id, 1, 10), new(bueno.Id, 1, 10)));
        var ex = await Assert.ThrowsAsync<PreciosCambiadosException>(() => Confirmar(new RenglonComanda(bueno.Id, 1, 9)));
        Assert.Equal(10, ex.PreciosNuevos[bueno.Id]);
        Assert.Empty(await ConsumosAsync(cuenta));
        Assert.Empty(await BitacoraAsync("capturar_consumos", cuenta));
    }

    [Fact]
    public async Task No_se_captura_en_cuentas_pagadas_quitadas_ni_mesas_cerradas()
    {
        var p = await CrearProductoAsync(10);
        var (mesa, ana, _) = await AbrirMesaAsync();
        var beto = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await Datos.Cuentas.QuitarAsync(beto, Cajero.Id);
        await ReglaAsync("está cancelada", () => CapturarAsync(beto, p));
        await CapturarAsync(ana, p);
        await CobrarAsync(ana, 10);
        await ReglaAsync("ya está pagada", () => CapturarAsync(ana, p));
        await Datos.Mesas.CerrarAsync(mesa, Cajero.Id);
        await ReglaAsync("ya está cerrada", () => CapturarAsync(ana, p));
        await ReglaAsync("ya no existe", () => CapturarAsync(int.MaxValue, p));
    }

    [Fact]
    public async Task Mover_parte_divide_el_renglon_y_conserva_sus_datos()
    {
        var p = await CrearProductoAsync(70, 31);
        var (mesa, a, _) = await AbrirMesaAsync();
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(a, p, 3);
        await RootAsync("UPDATE consumos SET creado_en = '2020-01-02 03:04:05', folio_comanda = 'F7', nota = 'sin hielo' WHERE cuenta_id = @a", new { a });
        var c = Assert.Single(await ConsumosAsync(a));

        await Datos.Consumos.MoverAsync(a, b, [new(c.Id, 3, 2)], Dueno.Id);
        Assert.Equal(1, Assert.Single(await ConsumosAsync(a)).Cantidad);
        Assert.Equal($"2|70.00|31.00|2020-01-02 03:04:05|F7|sin hielo|{Cajero.Id}", await ValorAsync<string>(
            "SELECT CONCAT_WS('|', cantidad, precio_unitario, costo_unitario, creado_en, folio_comanda, nota, usuario_id) FROM consumos WHERE cuenta_id = @b", new { b }));
        var detalle = Assert.Single(await BitacoraAsync("mover_consumos", a));
        Assert.Contains($"2 de 3× {p.Nombre}", detalle);
        Assert.Contains("total $140.00", detalle);

        var resto = Assert.Single(await ConsumosAsync(a));
        await Datos.Consumos.MoverAsync(a, b, [new(resto.Id, 1, 1)], Cajero.Id);   // completo: cambia de cuenta, no se copia
        Assert.Contains(await ConsumosAsync(b), x => x.Id == resto.Id);
    }

    [Fact]
    public async Task Mover_muchos_productos_reparte_la_bitacora_sin_cortar()
    {
        var (mesa, a, _) = await AbrirMesaAsync();
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        var productos = new List<Producto>();
        for (var i = 0; i < 12; i++) productos.Add(await CrearProductoAsync(10, nombre: Nombre("ZZ " + new string('n', 60))));
        await Datos.Consumos.ConfirmarComandaAsync(a, productos.Select(p => new RenglonComanda(p.Id, 1, 10)).ToList(), Cajero.Id);
        await Datos.Consumos.MoverAsync(a, b, (await ConsumosAsync(a)).Select(c => new RenglonConsumo(c.Id, 1, 1)).ToList(), Cajero.Id);
        var detalles = await BitacoraAsync("mover_consumos", a);
        Assert.True(detalles.Count > 1);
        Assert.All(productos, p => Assert.Single(detalles, d => d.Contains(p.Nombre)));
        Assert.All(detalles, d => Assert.True(d.Length <= 500 && d.Contains("total $")));
    }

    [Fact]
    public async Task Mover_respeta_las_reglas()
    {
        var p = await CrearProductoAsync(10);
        var (mesa, a, _) = await AbrirMesaAsync();
        var (_, ajena, _) = await AbrirMesaAsync();
        var b = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(a, p, 2);
        var id = Assert.Single(await ConsumosAsync(a)).Id;
        Task Mover(int destino, params RenglonConsumo[] r) => Datos.Consumos.MoverAsync(a, destino, r, Cajero.Id);

        await ReglaAsync("distinta a la de origen", () => Mover(a, new RenglonConsumo(id, 2, 1)));
        await ReglaAsync("misma mesa", () => Mover(ajena, new RenglonConsumo(id, 2, 1)));
        await ReglaAsync("al menos un consumo", () => Mover(b, new RenglonConsumo(id, 2, 0)));
        await ReglaAsync("La cantidad debe ser", () => Mover(b, new RenglonConsumo(id, 2, 3)));
        await ReglaAsync("repetido", () => Mover(b, new(id, 2, 1), new(id, 2, 1)));
        await Assert.ThrowsAsync<ConsumosCambiadosException>(() => Mover(b, new RenglonConsumo(id, 5, 1)));
        await Assert.ThrowsAsync<ConsumosCambiadosException>(() => Mover(b, new RenglonConsumo(int.MaxValue, 1, 1)));
        await Assert.ThrowsAsync<ConsumosCambiadosException>(() => Datos.Consumos.MoverAsync(b, a, [new(id, 2, 1)], Cajero.Id));
        Assert.Equal(2, Assert.Single(await ConsumosAsync(a)).Cantidad);

        await CapturarAsync(b, p);
        await CobrarAsync(b, 10);
        await Assert.ThrowsAsync<ConsumosCambiadosException>(() => Mover(b, new RenglonConsumo(id, 2, 1)));
    }

    [Fact]
    public async Task Cancelar_parte_deja_el_resto_activo_y_anota_quien_pidio_y_autorizo()
    {
        var p = await CrearProductoAsync(70);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p, 3);
        var c = Assert.Single(await ConsumosAsync(cuenta));
        await Datos.Consumos.CancelarAsync(cuenta, [new(c.Id, 3, 1)], " Se cayó ", Dueno.Id, Cajero.Id);

        Assert.Equal(2, Assert.Single(await ConsumosAsync(cuenta)).Cantidad);
        var cancelado = Assert.Single(await Datos.Consumos.ListarCanceladosPorMesaAsync(mesa));
        Assert.Equal((1, "Se cayó"), (cancelado.Cantidad, cancelado.MotivoCancelacion));
        Assert.Equal(Dueno.Id, await ValorAsync<int>("SELECT cancelado_por FROM consumos WHERE id = @Id", new { cancelado.Id }));
        var detalle = Assert.Single(await BitacoraAsync("cancelar_consumo", cancelado.Id));
        foreach (var dato in new[] { "1 de 3×", "$70.00", $"pidió {Cajero.Nombre}", $"autorizó {Dueno.Nombre}", "motivo: Se cayó" }) Assert.Contains(dato, detalle);
    }

    [Fact]
    public async Task Cancelar_un_grupo_deja_un_registro_por_consumo()
    {
        var p = await CrearProductoAsync(10);
        var (_, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p, 2);
        await CapturarAsync(cuenta, p, 1);
        var grupo = await ConsumosAsync(cuenta);
        await Datos.Consumos.CancelarAsync(cuenta, grupo.Select(c => new RenglonConsumo(c.Id, c.Cantidad, c.Cantidad)).ToList(), "Error", Dueno.Id, Cajero.Id);
        Assert.Empty(await ConsumosAsync(cuenta));
        foreach (var c in grupo) Assert.Single(await BitacoraAsync("cancelar_consumo", c.Id));
    }

    [Fact]
    public async Task Cancelar_respeta_las_reglas()
    {
        var p = await CrearProductoAsync(10);
        var otro = await CrearProductoAsync(20);
        var (_, cuenta, _) = await AbrirMesaAsync();
        await Datos.Consumos.ConfirmarComandaAsync(cuenta, [new(p.Id, 1, 10), new(otro.Id, 1, 20)], Cajero.Id);
        var c = await ConsumosAsync(cuenta);
        Task Cancelar(string motivo, int dueno, params RenglonConsumo[] r) => Datos.Consumos.CancelarAsync(cuenta, r, motivo, dueno, Cajero.Id);
        RenglonConsumo uno = new(c[0].Id, 1, 1), dos = new(c[1].Id, 1, 1);

        await ReglaAsync("Escribe el motivo", () => Cancelar("  ", Dueno.Id, uno));
        await ReglaAsync("200 caracteres", () => Cancelar(new string('x', 201), Dueno.Id, uno));
        await ReglaAsync("Solo un dueño", () => Cancelar("Error", Cajero.Id, uno));
        await ReglaAsync("un producto a la vez", () => Cancelar("Error", Dueno.Id, uno, dos));
        Assert.Equal(2, (await ConsumosAsync(cuenta)).Count);
        await Cancelar("Error", Dueno.Id, uno);
        await Assert.ThrowsAsync<ConsumosCambiadosException>(() => Cancelar("Error", Dueno.Id, uno));
        await CobrarAsync(cuenta, 20);
        await Assert.ThrowsAsync<ConsumosCambiadosException>(() => Cancelar("Error", Dueno.Id, dos));
    }
}

[Trait("Categoria", "Datos")]
public class PruebasDatoPago : PruebaConBase
{
    private static async Task<int> CuentaDeAsync(decimal total)
    {
        var (_, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, await CrearProductoAsync(total));
        return cuenta;
    }

    private static Task CobrarAsync(int cuenta, decimal total, decimal propina, string? metodoPropina, params PagoCobro[] pagos) =>
        Datos.Pagos.CobrarAsync(new SolicitudCobro(cuenta, total, pagos, propina, metodoPropina), Cajero.Id);

    private static Task<List<string>> PagosAsync(int cuenta) => FilasAsync<string>(
        "SELECT CONCAT_WS('|', metodo, monto, propina, metodo_propina) FROM pagos WHERE cuenta_id = @cuenta ORDER BY id", new { cuenta });

    [Theory]
    [InlineData("efectivo")] [InlineData("tarjeta")] [InlineData("transferencia")]
    public async Task Un_metodo_con_propina_en_el_mismo(string metodo)
    {
        var cuenta = await CuentaDeAsync(180);
        await CobrarAsync(cuenta, 180, 20, metodo, new PagoCobro(metodo, 180));
        Assert.Equal([$"{metodo}|180.00|20.00|{metodo}"], await PagosAsync(cuenta));
        Assert.Equal("cerrada", await EstadoCuentaAsync(cuenta));
        var detalle = Assert.Single(await BitacoraAsync("cobrar_cuenta", cuenta));
        Assert.Contains("total $180.00", detalle);
        Assert.Contains($"propina $20.00 en {MetodoPago.Nombre(metodo)}", detalle);
    }

    [Fact]
    public async Task Mixto_de_tres_lleva_la_propina_en_una_sola_fila()
    {
        var cuenta = await CuentaDeAsync(300);
        await CobrarAsync(cuenta, 300, 45.5m, "tarjeta", new("efectivo", 100), new("tarjeta", 150), new("transferencia", 50));
        Assert.Equal(["efectivo|100.00|0.00", "tarjeta|150.00|45.50|tarjeta", "transferencia|50.00|0.00"], await PagosAsync(cuenta));
    }

    [Fact]
    public async Task La_propina_puede_ir_en_un_metodo_que_no_paga_la_cuenta()
    {
        var cuenta = await CuentaDeAsync(100);
        await CobrarAsync(cuenta, 100, 15, "efectivo", new PagoCobro("tarjeta", 100));
        Assert.Equal(["tarjeta|100.00|15.00|efectivo"], await PagosAsync(cuenta));
    }

    [Fact]
    public async Task Montos_que_no_valen_no_cobran()
    {
        var cuenta = await CuentaDeAsync(100);
        PagoCobro ef(decimal m) => new("efectivo", m);
        await ReglaAsync("sumar exactamente", () => CobrarAsync(cuenta, 100, 0, null, ef(99.99m)));
        await ReglaAsync("sumar exactamente", () => CobrarAsync(cuenta, 100, 0, null, ef(100.01m)));
        await ReglaAsync("con qué se paga", () => CobrarAsync(cuenta, 100, 0, null));
        await ReglaAsync("no existe", () => CobrarAsync(cuenta, 100, 0, null, new PagoCobro("cheque", 100)));
        await ReglaAsync("un pago de cada método", () => CobrarAsync(cuenta, 100, 0, null, ef(50), ef(50)));
        await ReglaAsync("mayores a cero", () => CobrarAsync(cuenta, 100, 0, null, ef(100), new("tarjeta", 0)));
        await ReglaAsync("mayores a cero", () => CobrarAsync(cuenta, 100, -1, "efectivo", ef(100)));
        await ReglaAsync("dos decimales", () => CobrarAsync(cuenta, 100, 0.001m, "efectivo", ef(100)));
        await ReglaAsync("método se paga la propina", () => CobrarAsync(cuenta, 100, 10, null, ef(100)));
        await ReglaAsync("$0.00", () => CobrarAsync(cuenta, 0, 0, null, ef(0)));
        await Assert.ThrowsAsync<TotalCambiadoException>(() => CobrarAsync(cuenta, 90, 0, null, ef(90)));
        Assert.Empty(await PagosAsync(cuenta));
        Assert.Equal("abierta", await EstadoCuentaAsync(cuenta));
    }

    [Fact]
    public async Task No_se_cobra_dos_veces_ni_lo_que_ya_no_esta_abierto()
    {
        var cuenta = await CuentaDeAsync(100);
        await CobrarAsync(cuenta, 100, 0, null, new PagoCobro("efectivo", 100));
        await Assert.ThrowsAsync<CuentaNoCobrableException>(() => CobrarAsync(cuenta, 100, 0, null, new PagoCobro("tarjeta", 100)));
        await Assert.ThrowsAsync<CuentaNoCobrableException>(() => CobrarAsync(int.MaxValue, 100, 0, null, new PagoCobro("tarjeta", 100)));
        Assert.Single(await PagosAsync(cuenta));
    }
}
