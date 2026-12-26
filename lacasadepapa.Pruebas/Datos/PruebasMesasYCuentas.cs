using MySqlConnector;

namespace lacasadepapa.Pruebas;

[Trait("Categoria", "Datos")]
public class PruebasDatoMesa : PruebaConBase
{
    [Fact]
    public async Task Abrir_crea_la_mesa_con_su_primera_cuenta_y_bitacora()
    {
        var (mesa, cuenta, nombre) = await AbrirMesaAsync(" Ana ");
        Assert.Equal("Ana", await ValorAsync<string>("SELECT nombre FROM cuentas WHERE id = @cuenta", new { cuenta }));
        Assert.Contains($"«{nombre}»", Assert.Single(await BitacoraAsync("abrir_mesa", mesa)));
        var fila = (await Datos.Mesas.ListarAbiertasAsync()).Single(m => m.Id == mesa);
        Assert.Equal((1, 0m), (fila.NumeroCuentas, fila.Total));
    }

    [Fact]
    public async Task El_nombre_choca_sin_importar_acentos_y_se_libera_al_cerrar()
    {
        var sufijo = Nombre("");
        var mesa = await Datos.Mesas.AbrirAsync("ZZ Mésa" + sufijo, "Ana", Cajero.Id);
        await ReglaAsync("Ya hay una mesa abierta", () => Datos.Mesas.AbrirAsync("zz mesa" + sufijo, "Ana", Cajero.Id));
        await Datos.Mesas.CerrarAsync(mesa, Cajero.Id);
        Assert.True(await Datos.Mesas.AbrirAsync("zz mesa" + sufijo, "Ana", Cajero.Id) > mesa);
    }

    [Theory]
    [InlineData("", "Ana", "nombre de la mesa")] [InlineData("Mesa", "  ", "primera cuenta")]
    [InlineData("1234567890123456789012345678901234567890123456789012345678901", "Ana", "60 caracteres")]
    public Task No_acepta_nombres_invalidos(string mesa, string cuenta, string dice) =>
        ReglaAsync(dice, () => Datos.Mesas.AbrirAsync(mesa, cuenta, Cajero.Id));

    [Fact]
    public async Task Un_usuario_inactivo_no_opera()
    {
        var (mesa, _, _) = await AbrirMesaAsync();
        await Datos.Usuarios.CambiarActivoAsync(Cajero.Id, false, Dueno.Id);
        await ReglaAsync("ya no está activo", () => Datos.Mesas.AbrirAsync(Nombre("ZZ"), "Ana", Cajero.Id));
        await ReglaAsync("ya no está activo", () => Datos.Mesas.CerrarAsync(mesa, Cajero.Id));
        await ReglaAsync("ya no está activo", () => Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id));
    }

    [Fact]
    public async Task No_se_cierra_con_consumos_sin_cobrar()
    {
        var p = await CrearProductoAsync(30);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p);
        await ReglaAsync("la cuenta «Ana» tiene consumos sin cobrar", () => Datos.Mesas.RevisarCierreAsync(mesa));
        await ReglaAsync("sin cobrar", () => Datos.Mesas.CerrarAsync(mesa, Cajero.Id));
        var otra = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(otra, p);
        await ReglaAsync("las cuentas «Ana», «Beto»", () => Datos.Mesas.CerrarAsync(mesa, Cajero.Id));
        Assert.Equal("abierta", await EstadoMesaAsync(mesa));
    }

    [Fact]
    public async Task Al_cerrar_las_vacias_pasan_a_cero_y_la_pagada_no_se_toca()
    {
        var p = await CrearProductoAsync(30);
        var (mesa, pagada, _) = await AbrirMesaAsync();
        await CapturarAsync(pagada, p, 2);
        await CobrarAsync(pagada, 60);
        Assert.Equal("abierta", await EstadoMesaAsync(mesa));   // la mesa no se cierra sola
        var vacia = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        Assert.Equal(["Beto"], await Datos.Mesas.RevisarCierreAsync(mesa));

        await Datos.Mesas.CerrarAsync(mesa, Cajero.Id);
        Assert.Equal(("cerrada", "cerrada"), (await EstadoMesaAsync(mesa), await EstadoCuentaAsync(vacia)));
        Assert.Single(await BitacoraAsync("cerrar_cuenta_vacia", vacia));
        Assert.Empty(await BitacoraAsync("cerrar_cuenta_vacia", pagada));
        Assert.Contains("total 60.00", Assert.Single(await BitacoraAsync("cerrar_mesa", mesa)));
        await ReglaAsync("ya está cerrada", () => Datos.Mesas.CerrarAsync(mesa, Cajero.Id));
        await ReglaAsync("ya no existe", () => Datos.Mesas.CerrarAsync(int.MaxValue, Cajero.Id));
    }

    [Fact]
    public async Task El_total_de_la_mesa_no_baja_al_cobrar_y_no_suma_cancelados()
    {
        var p = await CrearProductoAsync(25);
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        await CapturarAsync(cuenta, p, 4);
        var c = Assert.Single(await ConsumosAsync(cuenta));
        await Datos.Consumos.CancelarAsync(cuenta, [new(c.Id, 4, 1)], "Error", Dueno.Id, Cajero.Id);
        await CobrarAsync(cuenta, 75);
        Assert.Equal(75, (await Datos.Mesas.ListarAbiertasAsync()).Single(m => m.Id == mesa).Total);
    }
}

[Trait("Categoria", "Datos")]
public class PruebasDatoCuenta : PruebaConBase
{
    [Fact]
    public async Task Agregar_y_listar_abiertas_primero()
    {
        var p = await CrearProductoAsync(10);
        var (mesa, ana, _) = await AbrirMesaAsync();
        var beto = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        Assert.Single(await BitacoraAsync("agregar_cuenta", beto));
        await CapturarAsync(ana, p);
        await CobrarAsync(ana, 10);
        var lista = await Datos.Cuentas.ListarPorMesaAsync(mesa);
        Assert.Equal([beto, ana], lista.Select(c => c.Id));
        Assert.Equal((false, 10m), (lista[1].EstaAbierta, lista[1].Total));
    }

    [Fact]
    public async Task El_nombre_choca_solo_con_cuentas_abiertas_de_la_misma_mesa()
    {
        var p = await CrearProductoAsync(10);
        var (mesa, ana, _) = await AbrirMesaAsync("José");
        await ReglaAsync("ya tiene una cuenta abierta", () => Datos.Cuentas.AgregarAsync(mesa, "JOSE", Cajero.Id));
        await CapturarAsync(ana, p);
        await CobrarAsync(ana, 10);
        Assert.True(await Datos.Cuentas.AgregarAsync(mesa, "JOSE", Cajero.Id) > 0);
        await ReglaAsync("nombre de la cuenta", () => Datos.Cuentas.AgregarAsync(mesa, " ", Cajero.Id));
    }

    [Fact]
    public async Task No_se_agrega_a_una_mesa_cerrada()
    {
        var (mesa, _, _) = await AbrirMesaAsync();
        await Datos.Mesas.CerrarAsync(mesa, Cajero.Id);
        await ReglaAsync("ya está cerrada", () => Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id));
    }

    [Fact]
    public async Task Quitar_cancela_con_motivo_libera_el_nombre_y_no_borra()
    {
        var (mesa, _, _) = await AbrirMesaAsync();
        var beto = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await Datos.Cuentas.QuitarAsync(beto, Cajero.Id);
        Assert.Equal("cancelada|Cuenta agregada por error|" + Cajero.Id,
            await ValorAsync<string>("SELECT CONCAT_WS('|', estado, motivo_cancelacion, cancelada_por) FROM cuentas WHERE id = @beto", new { beto }));
        Assert.DoesNotContain(await Datos.Cuentas.ListarPorMesaAsync(mesa), c => c.Id == beto);
        Assert.Contains("motivo", Assert.Single(await BitacoraAsync("quitar_cuenta", beto)));
        await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await ReglaAsync("ya se había quitado", () => Datos.Cuentas.QuitarAsync(beto, Cajero.Id));
    }

    [Fact]
    public async Task Quitar_respeta_las_reglas()
    {
        var p = await CrearProductoAsync(10);
        var (mesa, ana, _) = await AbrirMesaAsync();
        await ReglaAsync("única cuenta", () => Datos.Cuentas.QuitarAsync(ana, Cajero.Id));
        var beto = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(beto, p);
        await ReglaAsync("ya tiene consumos", () => Datos.Cuentas.QuitarAsync(beto, Cajero.Id));
        await CobrarAsync(beto, 10);
        await ReglaAsync("ya está pagada", () => Datos.Cuentas.QuitarAsync(beto, Cajero.Id));
        await Datos.Cuentas.QuitarAsync(ana, Cajero.Id);   // hay una pagada: ya no es la única
        await ReglaAsync("ya no existe", () => Datos.Cuentas.QuitarAsync(int.MaxValue, Cajero.Id));
    }

    [Fact]
    public async Task Una_cuenta_con_todo_cancelado_se_puede_quitar()
    {
        var p = await CrearProductoAsync(10);
        var (mesa, _, _) = await AbrirMesaAsync();
        var beto = await Datos.Cuentas.AgregarAsync(mesa, "Beto", Cajero.Id);
        await CapturarAsync(beto, p);
        var c = Assert.Single(await ConsumosAsync(beto));
        await Datos.Consumos.CancelarAsync(beto, [new(c.Id, 1, 1)], "Error", Dueno.Id, Cajero.Id);
        await Datos.Cuentas.QuitarAsync(beto, Cajero.Id);
        Assert.Equal("cancelada", await EstadoCuentaAsync(beto));
    }
}

/// <summary>El esquema y los permisos son la última barrera aunque falle la aplicación.</summary>
[Trait("Categoria", "Datos")]
public class PruebasBarrerasDeLaBase : PruebaConBase
{
    private static async Task<MySqlException> ComoAppAsync(string sql)
    {
        await using var conn = new MySqlConnection(Servidor.CadenaApp());
        await conn.OpenAsync();
        await using var cmd = new MySqlCommand(sql, conn);
        return await Assert.ThrowsAsync<MySqlException>(() => cmd.ExecuteNonQueryAsync());
    }

    [Theory]
    [InlineData("DELETE FROM bitacora WHERE id = 0")] [InlineData("DROP TABLE cortes")] [InlineData("ALTER TABLE mesas ADD x INT")]
    [InlineData("CREATE TABLE x (a INT)")] [InlineData("TRUNCATE TABLE cortes")] [InlineData("CREATE TEMPORARY TABLE x (a INT)")] [InlineData("SELECT * FROM mysql.user")]
    public async Task El_usuario_limitado_no_puede(string sql)
    {
        var codigo = (await ComoAppAsync(sql)).ErrorCode;
        Assert.True(codigo is MySqlErrorCode.TableAccessDenied or MySqlErrorCode.DatabaseAccessDenied, codigo.ToString());
    }

    [Theory]
    [InlineData("INSERT INTO mesas (nombre, estado, usuario_id) VALUES ('ZZ', 'cancelada', @u)", "ck_mesas_estado")]
    [InlineData("INSERT INTO pagos (cuenta_id, metodo, monto, usuario_id) VALUES (@c, 'cheque', 1, @u)", "ck_pagos_metodo")]
    [InlineData("INSERT INTO pagos (cuenta_id, metodo, monto, usuario_id) VALUES (@c, 'efectivo', 0, @u)", "ck_pagos_monto")]
    [InlineData("INSERT INTO pagos (cuenta_id, metodo, monto, propina, usuario_id) VALUES (@c, 'efectivo', 1, 5, @u)", "ck_pagos_metodo_propina")]
    [InlineData("INSERT INTO cuentas (mesa_id, nombre, estado, usuario_id) VALUES (@m, 'ZZ', 'cancelada', @u)", "ck_cuentas_cancelacion")]
    [InlineData("INSERT INTO cuentas (mesa_id, nombre, usuario_id) VALUES (@m, 'ANA', @u)", "uq_cuentas_nombre_abierta")]
    [InlineData("INSERT INTO usuarios (nombre, pin_hash, rol) VALUES ('ZZ mesero', 'x', 'mesero')", "ck_usuarios_rol")]
    [InlineData("INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id) VALUES (@c, @p, 0, 1, 1, @u)", "ck_consumos_cantidad")]
    [InlineData("INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id, estado) VALUES (@c, @p, 1, 1, 1, @u, 'cancelado')", "ck_consumos_cancelacion")]
    public async Task El_esquema_rechaza(string sql, string regla)
    {
        var (mesa, cuenta, _) = await AbrirMesaAsync();
        var p = await CrearProductoAsync(1);
        var ex = await Assert.ThrowsAsync<MySqlException>(() => RootAsync(sql, new { u = Cajero.Id, c = cuenta, m = mesa, p = p.Id }));
        Assert.Contains(regla, ex.Message);
    }
}
