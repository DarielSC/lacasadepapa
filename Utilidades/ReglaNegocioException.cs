namespace lacasadepapa.Utilidades;

/// <summary>
/// Error esperado por una regla del negocio (por ejemplo, "ya existe ese nombre").
/// Su mensaje está escrito para mostrarse tal cual en pantalla.
/// </summary>
public class ReglaNegocioException : Exception
{
    public ReglaNegocioException(string mensaje) : base(mensaje) { }
}
