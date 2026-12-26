using System.Globalization;
using System.Text.RegularExpressions;

namespace lacasadepapa.Utilidades;

/// <summary>Lee montos en pesos escritos por el usuario: "45", "45.5" o "$45.50". Sin negativos y máximo 2 decimales.</summary>
public static class LectorMonto
{
    private static readonly Regex Formato = new(@"^[0-9]{1,8}(\.[0-9]{1,2})?\z");   // no \d: acepta dígitos de otros alfabetos

    /// <summary>False si el texto no es un monto válido. El texto vacío vale 0 solo si se permite.</summary>
    public static bool Leer(string? texto, bool permitirVacio, out decimal monto)
    {
        monto = 0;
        var limpio = (texto ?? "").Trim();
        if (limpio.StartsWith('$')) limpio = limpio[1..].TrimStart();   // solo al principio: "4$5" no es 45
        if (limpio.Length == 0) return permitirVacio;
        if (!Formato.IsMatch(limpio)) return false;
        monto = decimal.Parse(limpio, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return true;
    }
}
