using System.Globalization;
using System.Text;

namespace lacasadepapa.Utilidades;

/// <summary>Comparación de texto para buscadores: sin acentos ni mayúsculas ("Café" = "cafe").</summary>
public static class TextoBusqueda
{
    public static string Normalizar(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return "";

        var descompuesto = texto.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(descompuesto.Length);
        foreach (var c in descompuesto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    /// <summary>
    /// True si cada palabra de la búsqueda aparece en el texto (en cualquier orden).
    /// <paramref name="textoNormalizado"/> ya debe venir de <see cref="Normalizar"/>.
    /// </summary>
    public static bool Coincide(string textoNormalizado, string busqueda)
    {
        var palabras = Normalizar(busqueda).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return palabras.All(textoNormalizado.Contains);
    }
}
