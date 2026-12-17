using System.Text;

namespace lacasadepapa.Utilidades;

/// <summary>
/// Distingue un escaneo del lector (modo teclado) del tecleo de una persona, por la velocidad entre teclas.
/// El lector escribe el código con 2–15 ms entre caracteres y manda Enter; una persona rápida deja 80–150 ms.
/// Es escaneo si los últimos <see cref="LargoMinimo"/> caracteres o más llegaron con
/// <see cref="UmbralMs"/> o menos entre cada uno, y el Enter llega igual de rápido tras el último.
/// No depende de WPF: recibe el texto y la marca de tiempo (ms) de cada evento.
/// </summary>
public sealed class DetectorEscaner
{
    /// <summary>Pausa máxima entre teclas de un escaneo. Se puede cambiar en appsettings.json (Escaner:UmbralMs).</summary>
    public static int UmbralMs { get; set; } = UmbralPredeterminado;

    public const int UmbralPredeterminado = 30;
    public const int LargoMinimo = 4;

    /// <summary>Para el diagnóstico: secuencias con pausas de hasta esto se miden aunque no sean escaneo.</summary>
    private const int PausaDiagnosticoMs = 150;
    private const int LargoMaximo = 100;

    private readonly StringBuilder _texto = new();
    private readonly List<int> _pausas = [];   // _pausas[i] = ms entre el carácter i-1 y el i (la 0 no se usa)
    private int _ultimo;

    /// <summary>
    /// Registra un carácter. Devuelve true si con él puede empezar una ráfaga del lector
    /// (llegó lento tras el anterior): es el momento de guardar el texto del campo para restaurarlo.
    /// </summary>
    public bool RecibirCaracter(string texto, int marcaMs)
    {
        if (string.IsNullOrEmpty(texto)) return false;
        var pausa = unchecked(marcaMs - _ultimo);
        _ultimo = marcaMs;

        if (_texto.Length == 0 || pausa > PausaDiagnosticoMs || pausa < 0 || _texto.Length >= LargoMaximo)
            Reiniciar();

        foreach (var c in texto)
        {
            _pausas.Add(_texto.Length == 0 ? int.MaxValue : pausa);
            _texto.Append(c);
            pausa = 0;   // si un evento trae varios caracteres, llegaron juntos
        }

        return _pausas[_pausas.Count - texto.Length] > UmbralMs;
    }

    /// <summary>
    /// Registra un Enter. Si cierra un escaneo devuelve el código; si no, null. En los dos casos empieza de cero.
    /// <paramref name="diagnostico"/> describe las pausas medidas cuando parece un intento del lector
    /// (útil para ajustar el umbral); null si fue tecleo normal.
    /// </summary>
    public string? RecibirEnter(int marcaMs, out string? diagnostico)
    {
        diagnostico = null;
        var pausaEnter = unchecked(marcaMs - _ultimo);

        if (_pausas.Count == 0) return null;

        // Ráfaga rápida al final: hacia atrás mientras las pausas no pasen del umbral.
        // _pausas[0] siempre es int.MaxValue, así que el recorrido se detiene a más tardar ahí.
        var inicio = _pausas.Count - 1;
        while (inicio > 0 && _pausas[inicio] <= UmbralMs) inicio--;
        var largo = _pausas.Count - inicio;

        string? codigo = null;
        if (largo >= LargoMinimo && pausaEnter >= 0 && pausaEnter <= UmbralMs)
            codigo = _texto.ToString(inicio, largo).Trim();

        // Diagnóstico de probables intentos del lector: 6+ caracteres y ninguna pausa de más de 100 ms
        var maxima = _pausas.Skip(1).DefaultIfEmpty(0).Max();
        if (codigo is not null || (_texto.Length >= 6 && maxima <= 100))
            diagnostico = $"{(codigo is null ? "NO detectado" : "detectado")}: {_texto.Length} caracteres, " +
                          $"pausa máxima entre teclas {maxima} ms, Enter a {pausaEnter} ms, umbral {UmbralMs} ms";

        Reiniciar();
        return string.IsNullOrEmpty(codigo) ? null : codigo;
    }

    public void Reiniciar()
    {
        _texto.Clear();
        _pausas.Clear();
    }
}
