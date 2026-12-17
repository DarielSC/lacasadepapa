using System.Globalization;

namespace lacasadepapa.ViewModels;

/// <summary>Formatos de pantalla compartidos por los ViewModels de captura.</summary>
internal static class Formato
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");

    public static string Dinero(decimal monto) => monto.ToString("C2", Cultura);

    public static string Piezas(int piezas) => piezas == 1 ? "1 producto" : $"{piezas} productos";
}
