using System.Security.Cryptography;

namespace lacasadepapa.Utilidades;

/// <summary>
/// Hash del PIN con sal aleatoria (PBKDF2-SHA256).
/// Formato guardado: pbkdf2$iteraciones$sal$hash (sal y hash en Base64).
/// Un PIN corto frena el uso casual, no a alguien con acceso a la base de datos.
/// </summary>
public static class HashPin
{
    private const int Iteraciones = 120_000;
    private const int TamanoSal = 16;
    private const int TamanoHash = 32;

    public static string Crear(string pin)
    {
        var sal = RandomNumberGenerator.GetBytes(TamanoSal);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, sal, Iteraciones, HashAlgorithmName.SHA256, TamanoHash);
        return $"pbkdf2${Iteraciones}${Convert.ToBase64String(sal)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verificar(string pin, string almacenado)
    {
        try
        {
            var partes = almacenado.Split('$');
            if (partes.Length != 4 || partes[0] != "pbkdf2" || !int.TryParse(partes[1], out var iteraciones))
                return false;

            var sal = Convert.FromBase64String(partes[2]);
            var esperado = Convert.FromBase64String(partes[3]);
            var calculado = Rfc2898DeriveBytes.Pbkdf2(pin, sal, iteraciones, HashAlgorithmName.SHA256, esperado.Length);
            return CryptographicOperations.FixedTimeEquals(calculado, esperado);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
