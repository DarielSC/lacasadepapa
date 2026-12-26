using lacasadepapa.Utilidades;

namespace lacasadepapa.Pruebas;

[Trait("Categoria", "Logica")]
public class PruebasDiaOperacion
{
    private static readonly TimeSpan Corte = new(23, 0, 0);

    [Theory]
    [InlineData("2026-12-20 22:59:59", "2026-12-20")]
    [InlineData("2026-12-20 23:00:00", "2026-12-21")]
    [InlineData("2026-12-20 00:00:00", "2026-12-20")]
    [InlineData("2026-12-31 23:00:00", "2027-01-01")]
    [InlineData("2028-02-28 23:30:00", "2028-02-29")]
    public void A_que_dia_pertenece_con_corte_a_las_23(string momento, string dia) =>
        Assert.Equal(DateOnly.Parse(dia), DiaOperacion.De(DateTime.Parse(momento), Corte));

    [Theory]
    [InlineData("2026-12-21 02:59:59", "2026-12-20")]
    [InlineData("2026-12-21 03:00:00", "2026-12-21")]
    public void Con_corte_de_madrugada_el_dia_sigue_despues_de_medianoche(string momento, string dia) =>
        Assert.Equal(DateOnly.Parse(dia), DiaOperacion.De(DateTime.Parse(momento), new TimeSpan(3, 0, 0)));

    [Fact]
    public void El_rango_va_del_corte_anterior_al_corte_del_dia()
    {
        var (desde, hasta) = DiaOperacion.Rango(new DateOnly(2026, 12, 20), Corte);
        Assert.Equal(new DateTime(2026, 12, 19, 23, 0, 0), desde);
        Assert.Equal(new DateTime(2026, 12, 20, 23, 0, 0), hasta);
    }

    [Theory]
    [InlineData("00:00")] [InlineData("03:00")] [InlineData("11:59")] [InlineData("12:00")] [InlineData("23:00")] [InlineData("23:59")]
    public void Cada_momento_cae_en_el_rango_de_su_dia_y_los_dias_no_se_enciman(string texto)
    {
        Assert.True(DiaOperacion.LeerCorte(texto, out var corte));
        for (var m = new DateTime(2026, 12, 30); m < new DateTime(2027, 1, 2); m = m.AddMinutes(1))
        {
            var dia = DiaOperacion.De(m, corte);
            var (desde, hasta) = DiaOperacion.Rango(dia, corte);
            Assert.InRange(m, desde, hasta.AddTicks(-1));
            Assert.Equal(hasta, DiaOperacion.Rango(dia.AddDays(1), corte).Desde);
        }
    }

    [Theory]
    [InlineData("23:00", 23, 0)] [InlineData(" 3:30 ", 3, 30)] [InlineData("00:00", 0, 0)]
    public void Lee_un_corte_valido(string texto, int h, int m)
    {
        Assert.True(DiaOperacion.LeerCorte(texto, out var corte));
        Assert.Equal(new TimeSpan(h, m, 0), corte);
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("24:00")] [InlineData("23:60")] [InlineData("-1:00")] [InlineData("once")] [InlineData("23")] [InlineData("23:00:00")]
    public void Un_corte_invalido_se_rechaza_y_usa_las_23(string? texto)
    {
        Assert.False(DiaOperacion.LeerCorte(texto, out var corte));
        Assert.Equal(Corte, corte);
    }
}

[Trait("Categoria", "Logica")]
public class PruebasLectorMonto
{
    [Theory]
    [InlineData("45", 45)] [InlineData("45.5", 45.5)] [InlineData("$45.50", 45.5)] [InlineData(" 0.01 ", 0.01)] [InlineData("99999999.99", 99999999.99)] [InlineData("$ 12", 12)]
    public void Lee_montos_validos(string texto, double esperado)
    {
        Assert.True(LectorMonto.Leer(texto, false, out var monto));
        Assert.Equal((decimal)esperado, monto);
    }

    [Theory]
    [InlineData("-5")] [InlineData("1.234")] [InlineData("1,200")] [InlineData("12.")] [InlineData(".5")] [InlineData("abc")] [InlineData("1 2")] [InlineData("999999999")] [InlineData("1e3")]
    [InlineData("4$5")] [InlineData("45$")] [InlineData("$$45")] [InlineData("٤٥")] [InlineData("４５")] [InlineData("1.٥")]
    public void Rechaza_montos_invalidos(string texto)
    {
        Assert.False(LectorMonto.Leer(texto, true, out var monto));
        Assert.Equal(0, monto);
    }

    [Theory]
    [InlineData("")] [InlineData(null)] [InlineData("  ")] [InlineData("$")]
    public void El_vacio_solo_vale_si_se_permite(string? texto)
    {
        Assert.True(LectorMonto.Leer(texto, true, out var monto));
        Assert.Equal(0, monto);
        Assert.False(LectorMonto.Leer(texto, false, out _));
    }

    [Fact]
    public void El_signo_de_pesos_en_medio_no_es_un_monto() => Assert.False(LectorMonto.Leer("4$5", false, out _));

    [Fact]
    public void Digitos_de_otro_alfabeto_se_rechazan_sin_tronar() => Assert.False(LectorMonto.Leer("٤٥", false, out _));
}

[Trait("Categoria", "Logica")]
public class PruebasHashPin
{
    [Fact]
    public void Tiene_el_formato_acordado_y_verifica_solo_su_PIN()
    {
        var hash = HashPin.Crear("1234");
        var partes = hash.Split('$');
        Assert.Equal(["pbkdf2", "120000"], partes[..2]);
        Assert.Equal(16, Convert.FromBase64String(partes[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(partes[3]).Length);
        Assert.True(hash.Length <= 255);
        Assert.True(HashPin.Verificar("1234", hash));
        Assert.False(HashPin.Verificar("1235", hash));
        Assert.False(HashPin.Verificar("", hash));
    }

    [Fact]
    public void El_mismo_PIN_da_hashes_distintos_por_la_sal() => Assert.NotEqual(HashPin.Crear("1234"), HashPin.Crear("1234"));

    [Fact]
    public void Respeta_las_iteraciones_guardadas()
    {
        var sal = new byte[16];
        var hash = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2("9876", sal, 1000, System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
        Assert.True(HashPin.Verificar("9876", $"pbkdf2$1000${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}"));
    }

    [Theory]
    [InlineData("")] [InlineData("1234")] [InlineData("bcrypt$1$AA==$AA==")] [InlineData("pbkdf2$x$AA==$AA==")] [InlineData("pbkdf2$1000$no-base64$AA==")]
    public void Un_hash_danado_no_deja_entrar_ni_truena(string guardado) => Assert.False(HashPin.Verificar("1234", guardado));
}

[Trait("Categoria", "Logica")]
public class PruebasDetectorEscaner : IDisposable
{
    private readonly DetectorEscaner _d = new();
    private int _reloj = 1000;

    public PruebasDetectorEscaner() => DetectorEscaner.UmbralMs = DetectorEscaner.UmbralPredeterminado;
    public void Dispose() => DetectorEscaner.UmbralMs = DetectorEscaner.UmbralPredeterminado;

    private void Teclear(string texto, int pausa)
    {
        foreach (var c in texto) _d.RecibirCaracter(c.ToString(), _reloj += pausa);
    }

    private string? Enter(int pausa) => _d.RecibirEnter(_reloj += pausa, out _);

    [Theory]
    [InlineData(2)] [InlineData(15)] [InlineData(30)]
    public void Una_rafaga_con_Enter_rapido_es_escaneo(int pausa)
    {
        Teclear("7501055300075", pausa);
        Assert.Equal("7501055300075", Enter(pausa));
    }

    [Theory]
    [InlineData(31)] [InlineData(80)] [InlineData(150)] [InlineData(400)]
    public void El_tecleo_humano_no_es_escaneo(int pausa)
    {
        Teclear("7501055300075", pausa);
        Assert.Null(Enter(pausa));
    }

    [Fact]
    public void Un_Enter_lento_despues_de_la_rafaga_no_es_escaneo()
    {
        Teclear("7501055300075", 5);
        Assert.Null(Enter(31));
    }

    [Fact]
    public void Se_necesitan_al_menos_cuatro_caracteres()
    {
        Teclear("123", 5);
        Assert.Null(Enter(5));
        Teclear("1234", 5);
        Assert.Equal("1234", Enter(5));
    }

    [Fact]
    public void Lo_tecleado_antes_a_mano_no_se_mezcla_con_el_codigo()
    {
        Teclear("cer", 120);
        _reloj += 100;
        Teclear("75010553", 5);
        Assert.Equal("75010553", Enter(5));
    }

    [Fact]
    public void Dos_escaneos_seguidos_son_dos_codigos()
    {
        Teclear("11112222", 5);
        Assert.Equal("11112222", Enter(5));
        Teclear("33334444", 5);
        Assert.Equal("33334444", Enter(5));
    }

    [Fact]
    public void Avisa_donde_puede_empezar_la_rafaga_para_restaurar_el_campo()
    {
        Assert.True(_d.RecibirCaracter("7", 1000));
        Assert.False(_d.RecibirCaracter("5", 1005));
        Assert.True(_d.RecibirCaracter("9", 1100));
    }

    [Fact]
    public void El_umbral_se_puede_ajustar()
    {
        DetectorEscaner.UmbralMs = 60;
        Teclear("12345678", 50);
        Assert.Equal("12345678", Enter(50));
    }

    [Fact]
    public void Un_intento_no_detectado_deja_diagnostico_y_el_tecleo_normal_no()
    {
        Teclear("12345678", 50);
        Assert.Null(_d.RecibirEnter(_reloj + 50, out var nota));
        Assert.StartsWith("NO detectado", nota);
        Teclear("12345678", 120);
        Assert.Null(_d.RecibirEnter(_reloj + 120, out nota));
        Assert.Null(nota);
    }

    [Fact]
    public void Un_Enter_solo_no_es_nada() => Assert.Null(Enter(5));

    [Fact]
    public void Funciona_cuando_el_reloj_de_Windows_da_la_vuelta()
    {
        _reloj = int.MaxValue - 20;
        foreach (var c in "75010553") _d.RecibirCaracter(c.ToString(), _reloj = unchecked(_reloj + 5));
        Assert.Equal("75010553", _d.RecibirEnter(unchecked(_reloj + 5), out _));
    }
}

[Trait("Categoria", "Logica")]
public class PruebasTextoBusqueda
{
    [Theory]
    [InlineData("Café", "cafe")] [InlineData("PIÑA", "pina")] [InlineData(null, "")]
    public void Normaliza(string? texto, string esperado) => Assert.Equal(esperado, TextoBusqueda.Normalizar(texto));

    [Theory]
    [InlineData("litro cerv", true)] [InlineData("CERVEZA", true)] [InlineData("cerveza 2", false)] [InlineData("", true)]
    public void Encuentra_las_palabras_en_cualquier_orden(string busqueda, bool esperado) =>
        Assert.Equal(esperado, TextoBusqueda.Coincide(TextoBusqueda.Normalizar("Cerveza 1 Litro"), busqueda));
}
