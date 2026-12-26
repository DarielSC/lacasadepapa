using lacasadepapa.Modelos;

namespace lacasadepapa.Pruebas;

[Trait("Categoria", "Datos")]
public class PruebasDatoProducto : PruebaConBase
{
    [Fact]
    public async Task Crear_guarda_todo_y_lo_deja_en_bitacora()
    {
        var codigo = Nombre("Z");
        var p = await CrearProductoAsync(123.45m, 60.10m, codigo);
        var leido = (await Datos.Productos.ListarAsync()).Single(x => x.Id == p.Id);
        Assert.Equal((p.Nombre, 123.45m, 60.10m, codigo, "ZZ pruebas", true), (leido.Nombre, leido.PrecioVenta, leido.Costo, leido.CodigoBarras, leido.CategoriaNombre, leido.Activo));
        var detalle = Assert.Single(await BitacoraAsync("crear_producto", p.Id));
        Assert.Contains("$123.45", detalle);
        Assert.Contains("$60.10", detalle);
        Assert.Equal(p.Id, (await Datos.Productos.BuscarPorCodigoAsync($" {codigo} "))!.Id);
        Assert.Null(await Datos.Productos.BuscarPorCodigoAsync("no-existe"));
    }

    [Fact]
    public async Task Precio_costo_y_otros_cambios_van_en_registros_separados()
    {
        var p = await CrearProductoAsync(50, 20);
        p.PrecioVenta = 55; p.Costo = 22; p.Nombre += " bis";
        await Datos.Productos.GuardarAsync(p, Dueno.Id);
        Assert.Contains("$50.00 → $55.00", Assert.Single(await BitacoraAsync("cambiar_precio", p.Id)));
        Assert.Contains("$20.00 → $22.00", Assert.Single(await BitacoraAsync("cambiar_costo", p.Id)));
        Assert.Contains("nombre", Assert.Single(await BitacoraAsync("editar_producto", p.Id)));

        await Datos.Productos.GuardarAsync(p, Dueno.Id);   // sin cambios no se registra nada
        Assert.Single(await BitacoraAsync("cambiar_precio", p.Id));
        Assert.Single(await BitacoraAsync("editar_producto", p.Id));
    }

    [Fact]
    public async Task No_repite_nombre_ni_codigo_aunque_cambien_acentos_o_este_inactivo()
    {
        var sufijo = Nombre("");
        var codigo = Nombre("C");
        var p = await CrearProductoAsync(10, nombre: "ZZ Café" + sufijo, codigo: codigo);
        await ReglaAsync("Ya existe un producto llamado", () => CrearProductoAsync(10, nombre: "zz cafe" + sufijo));
        await ReglaAsync("código de barras ya lo tiene", () => CrearProductoAsync(10, codigo: codigo));
        await Datos.Productos.CambiarActivoAsync(p.Id, false, Dueno.Id);
        await ReglaAsync("inactivo", () => CrearProductoAsync(10, nombre: "zz cafe" + sufijo));
    }

    public static TheoryData<string, string, decimal, decimal, string> Invalidos => new()
    {
        { "A", "Cat", 1, 1, "nombre del producto" }, { new string('x', 101), "Cat", 1, 1, "nombre del producto" },
        { "Valido", "C", 1, 1, "categoría" }, { "Valido", "Cat", -1, 1, "precio" }, { "Valido", "Cat", 1, -1, "costo" },
        { "Valido", "Cat", 1.234m, 1, "decimales" }, { "Valido", "Cat", 100_000_000m, 1, "demasiado grande" }
    };

    [Theory, MemberData(nameof(Invalidos))]
    public Task No_acepta_datos_invalidos(string nombre, string categoria, decimal precio, decimal costo, string dice) => ReglaAsync(dice,
        () => Datos.Productos.GuardarAsync(new Producto { Nombre = nombre, CategoriaNombre = categoria, PrecioVenta = precio, Costo = costo }, Dueno.Id));

    [Fact]
    public async Task Activar_y_desactivar_cambia_la_captura_pero_no_borra()
    {
        var p = await CrearProductoAsync(10, codigo: Nombre("D"));
        await Datos.Productos.CambiarActivoAsync(p.Id, false, Dueno.Id);
        Assert.DoesNotContain(await Datos.Productos.ListarActivosAsync(), x => x.Id == p.Id);
        Assert.False((await Datos.Productos.BuscarPorCodigoAsync(p.CodigoBarras!))!.Activo);
        await Datos.Productos.CambiarActivoAsync(p.Id, true, Dueno.Id);
        Assert.Contains(await Datos.Productos.ListarActivosAsync(), x => x.Id == p.Id);
        Assert.Single(await BitacoraAsync("desactivar_producto", p.Id));
        Assert.Single(await BitacoraAsync("activar_producto", p.Id));
        await ReglaAsync("ya no existe", () => Datos.Productos.CambiarActivoAsync(int.MaxValue, true, Dueno.Id));
    }

    [Fact]
    public async Task Una_categoria_inactiva_se_reactiva_en_vez_de_duplicarse()
    {
        var categoria = Nombre("ZZ cat");
        await Datos.Productos.GuardarAsync(new Producto { Nombre = Nombre("ZZ p"), CategoriaNombre = categoria, PrecioVenta = 1 }, Dueno.Id);
        var id = await ValorAsync<int>("SELECT id FROM categorias WHERE nombre = @categoria", new { categoria });
        Assert.Single(await BitacoraAsync("crear_categoria", id));
        await RootAsync("UPDATE categorias SET activa = 0 WHERE id = @id", new { id });
        Assert.DoesNotContain(categoria, await Datos.Productos.ListarCategoriasAsync());

        await Datos.Productos.GuardarAsync(new Producto { Nombre = Nombre("ZZ p"), CategoriaNombre = categoria.ToUpper(), PrecioVenta = 1 }, Dueno.Id);
        Assert.Contains(categoria, await Datos.Productos.ListarCategoriasAsync());
        Assert.Equal(1, await ValorAsync<long>("SELECT COUNT(*) FROM categorias WHERE nombre = @categoria", new { categoria }));
        Assert.Single(await BitacoraAsync("activar_categoria", id));
    }

    [Fact]
    public async Task Un_cajero_no_modifica_productos_y_una_regla_rota_no_deja_nada_a_medias()
    {
        var categoria = Nombre("ZZ fantasma");
        await ReglaAsync("Solo el dueño", () => Datos.Productos.GuardarAsync(new Producto { Nombre = "ZZ x", CategoriaNombre = categoria }, Cajero.Id));
        await ReglaAsync("Solo el dueño", () => Datos.Productos.CambiarActivoAsync(1, true, Cajero.Id));
        await ReglaAsync("ya no existe", () => Datos.Productos.GuardarAsync(new Producto { Id = int.MaxValue, Nombre = Nombre("ZZ x"), CategoriaNombre = categoria }, Dueno.Id));
        Assert.Equal(0, await ValorAsync<long>("SELECT COUNT(*) FROM categorias WHERE nombre = @categoria", new { categoria }));
    }
}
