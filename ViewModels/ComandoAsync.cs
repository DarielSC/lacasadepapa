using System.Windows.Input;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Comando asíncrono. Mientras trabaja queda deshabilitado: un doble clic no abre dos mesas.
/// La acción debe atrapar sus propias excepciones (el ViewModel las muestra y las registra).
/// </summary>
public sealed class ComandoAsync : ICommand
{
    private readonly Func<Task> _accion;
    private readonly Func<bool>? _puede;
    private bool _ejecutando;

    public ComandoAsync(Func<Task> accion, Func<bool>? puede = null)
    {
        _accion = accion;
        _puede = puede;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parametro) => !_ejecutando && (_puede?.Invoke() ?? true);

    public async void Execute(object? parametro)
    {
        if (!CanExecute(parametro)) return;
        _ejecutando = true;
        Notificar();
        try
        {
            await _accion();
        }
        finally
        {
            _ejecutando = false;
            Notificar();
        }
    }

    public void Notificar() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
