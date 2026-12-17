using lacasadepapa.Modelos;

namespace lacasadepapa.Utilidades;

/// <summary>Quién tiene la sesión abierta en este momento.</summary>
public static class SesionUsuario
{
    public static Usuario? Actual { get; private set; }
    public static bool EsDueno => Actual?.EsDueno == true;

    public static void Iniciar(Usuario usuario) => Actual = usuario;
    public static void Cerrar() => Actual = null;
}
