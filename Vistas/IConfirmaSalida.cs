namespace lacasadepapa.Vistas;

/// <summary>
/// Pantalla que puede tener trabajo sin guardar (por ejemplo, una comanda sin confirmar).
/// MainWindow la consulta antes de cambiar de pestaña, cerrar sesión o salir.
/// </summary>
public interface IConfirmaSalida
{
    /// <summary>Pregunta al usuario si hace falta. Devuelve true si se puede salir.</summary>
    bool PuedeSalir();
}
