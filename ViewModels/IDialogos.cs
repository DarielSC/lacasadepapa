namespace lacasadepapa.ViewModels;

/// <summary>
/// Preguntas al usuario que el ViewModel necesita sin depender de WPF.
/// La implementación vive en Vistas/DialogosWpf.cs.
/// </summary>
public interface IDialogos
{
    /// <summary>Pregunta Sí/No. Devuelve true si el usuario eligió Sí.</summary>
    bool Confirmar(string mensaje);
}
