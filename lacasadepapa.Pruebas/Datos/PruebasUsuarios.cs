using lacasadepapa.Utilidades;

namespace lacasadepapa.Pruebas;

[Trait("Categoria", "Datos")]
public class PruebasDatoUsuario : PruebaConBase
{
    [Fact]
    public async Task Entrar_con_el_PIN_correcto_no_devuelve_el_hash_y_limpia_los_intentos()
    {
        Assert.False((await Datos.Usuarios.ValidarPinAsync(Cajero.Id, "0000")).Exito);
        var r = await Datos.Usuarios.ValidarPinAsync(Cajero.Id, PinCajero);
        Assert.True(r.Exito);
        Assert.Equal((Cajero.Id, Cajero.Nombre, "cajero", ""), (r.Usuario!.Id, r.Usuario.Nombre, r.Usuario.Rol, r.Usuario.PinHash));
        Assert.Equal(0, await ValorAsync<int>("SELECT intentos_fallidos FROM usuarios WHERE id = @Id", new { Cajero.Id }));
    }

    [Fact]
    public async Task Al_quinto_intento_se_bloquea_un_minuto_y_ni_el_PIN_bueno_entra()
    {
        for (var quedan = 4; quedan >= 1; quedan--)
            Assert.Contains($"Intentos restantes: {quedan}", (await Datos.Usuarios.ValidarPinAsync(Cajero.Id, "0000")).Mensaje);
        Assert.Contains("bloqueado 1 minuto", (await Datos.Usuarios.ValidarPinAsync(Cajero.Id, "0000")).Mensaje);

        var bueno = await Datos.Usuarios.ValidarPinAsync(Cajero.Id, PinCajero);
        Assert.False(bueno.Exito);
        Assert.Contains("Usuario bloqueado", bueno.Mensaje);
        Assert.InRange(await ValorAsync<int>("SELECT TIMESTAMPDIFF(SECOND, NOW(), bloqueado_hasta) FROM usuarios WHERE id = @Id", new { Cajero.Id }), 50, 60);
        Assert.NotEmpty(await BitacoraAsync("bloqueo_pin", Cajero.Id));

        await RootAsync("UPDATE usuarios SET bloqueado_hasta = DATE_SUB(NOW(), INTERVAL 1 SECOND) WHERE id = @Id", new { Cajero.Id });
        Assert.True((await Datos.Usuarios.ValidarPinAsync(Cajero.Id, PinCajero)).Exito);
    }

    [Fact]
    public async Task El_bloqueo_sigue_la_configuracion()
    {
        await RootAsync("UPDATE configuracion SET valor = '2' WHERE clave = 'pin_max_intentos'; UPDATE configuracion SET valor = '7' WHERE clave = 'pin_bloqueo_minutos'");
        try
        {
            await Datos.Usuarios.ValidarPinAsync(Cajero.Id, "0000");
            Assert.Contains("7 minuto", (await Datos.Usuarios.ValidarPinAsync(Cajero.Id, "0000")).Mensaje);
        }
        finally
        {
            await RootAsync("UPDATE configuracion SET valor = '5' WHERE clave = 'pin_max_intentos'; UPDATE configuracion SET valor = '1' WHERE clave = 'pin_bloqueo_minutos'");
        }
    }

    [Fact]
    public async Task Un_usuario_inactivo_o_que_no_existe_no_entra()
    {
        await Datos.Usuarios.CambiarActivoAsync(Cajero.Id, false, Dueno.Id);
        Assert.Contains("ya no está disponible", (await Datos.Usuarios.ValidarPinAsync(Cajero.Id, PinCajero)).Mensaje);
        Assert.False((await Datos.Usuarios.ValidarPinAsync(int.MaxValue, PinCajero)).Exito);
        Assert.DoesNotContain(await Datos.Usuarios.ListarActivosAsync(), u => u.Id == Cajero.Id);
        Assert.Contains(await Datos.Usuarios.ListarTodosAsync(), u => u.Id == Cajero.Id && !u.Activo);
    }

    [Fact]
    public async Task Autorizar_exige_un_dueno_y_no_cuenta_intentos_a_un_cajero()
    {
        Assert.True((await Datos.Usuarios.ValidarPinDuenoAsync(Dueno.Id, PinDueno)).Exito);
        Assert.Contains("Solo un dueño activo", (await Datos.Usuarios.ValidarPinDuenoAsync(Cajero.Id, PinCajero)).Mensaje);
        Assert.Equal(0, await ValorAsync<int>("SELECT intentos_fallidos FROM usuarios WHERE id = @Id", new { Cajero.Id }));
    }

    [Fact]
    public async Task Bloquearse_al_autorizar_tambien_bloquea_el_login()
    {
        for (var i = 0; i < 5; i++) await Datos.Usuarios.ValidarPinDuenoAsync(Dueno.Id, "0000");
        Assert.Contains("bloqueado", (await Datos.Usuarios.ValidarPinAsync(Dueno.Id, PinDueno)).Mensaje);
    }

    [Fact]
    public async Task El_dueno_inicial_solo_se_crea_sin_usuarios()
    {
        Assert.True(await Datos.Usuarios.HayUsuariosAsync());
        await ReglaAsync("Ya existen usuarios", () => Datos.Usuarios.CrearDuenoAsync("Otro", "1234"));
    }

    [Fact]
    public async Task Crear_cajero_guarda_hash_y_bitacora_sin_el_PIN()
    {
        var nombre = Nombre("ZZ nuevo");
        await Datos.Usuarios.CrearCajeroAsync($"  {nombre} ", "987654", Dueno.Id);
        var id = await ValorAsync<int>("SELECT id FROM usuarios WHERE nombre = @nombre AND rol = 'cajero'", new { nombre });
        Assert.True((await Datos.Usuarios.ValidarPinAsync(id, "987654")).Exito);
        Assert.StartsWith("pbkdf2$120000$", await ValorAsync<string>("SELECT pin_hash FROM usuarios WHERE id = @id", new { id }));
        Assert.DoesNotContain("987654", Assert.Single(await BitacoraAsync("crear_usuario", id)));
        await ReglaAsync("Ya existe un usuario", () => Datos.Usuarios.CrearCajeroAsync(nombre.ToLower(), "1234", Dueno.Id));
    }

    [Theory]
    [InlineData("A", "1234", "nombre")] [InlineData("Valido", "123", "PIN")] [InlineData("Valido", "1234567", "PIN")] [InlineData("Valido", "12a4", "PIN")] [InlineData("Valido", "", "PIN")]
    public Task No_acepta_datos_invalidos(string nombre, string pin, string dice) =>
        ReglaAsync(dice, () => Datos.Usuarios.CrearCajeroAsync(nombre, pin, Dueno.Id));

    [Fact]
    public async Task Un_cajero_no_administra_usuarios()
    {
        await ReglaAsync("Solo el dueño", () => Datos.Usuarios.CrearCajeroAsync("ZZ intruso", "1234", Cajero.Id));
        await ReglaAsync("Solo el dueño", () => Datos.Usuarios.CambiarPinAsync(Dueno.Id, "1234", Cajero.Id));
        await ReglaAsync("Solo el dueño", () => Datos.Usuarios.CambiarActivoAsync(Dueno.Id, false, Cajero.Id));
    }

    [Fact]
    public async Task Cambiar_el_PIN_quita_el_bloqueo()
    {
        for (var i = 0; i < 5; i++) await Datos.Usuarios.ValidarPinAsync(Cajero.Id, "0000");
        await Datos.Usuarios.CambiarPinAsync(Cajero.Id, "4321", Dueno.Id);
        Assert.True((await Datos.Usuarios.ValidarPinAsync(Cajero.Id, "4321")).Exito);
        Assert.Equal("PIN actualizado", (await BitacoraAsync("cambiar_pin", Cajero.Id))[^1]);
        await ReglaAsync("ya no existe", () => Datos.Usuarios.CambiarPinAsync(int.MaxValue, "4321", Dueno.Id));
    }

    [Fact]
    public async Task Activar_y_desactivar_quedan_en_bitacora_y_nadie_se_desactiva_solo()
    {
        await Datos.Usuarios.CambiarActivoAsync(Cajero.Id, false, Dueno.Id);
        await Datos.Usuarios.CambiarActivoAsync(Cajero.Id, true, Dueno.Id);
        Assert.NotEmpty(await BitacoraAsync("desactivar_usuario", Cajero.Id));
        Assert.NotEmpty(await BitacoraAsync("activar_usuario", Cajero.Id));
        await ReglaAsync("a ti mismo", () => Datos.Usuarios.CambiarActivoAsync(Dueno.Id, false, Dueno.Id));
        await ReglaAsync("ya no existe", () => Datos.Usuarios.CambiarActivoAsync(int.MaxValue, false, Dueno.Id));
    }
}
