using System.Windows.Input;

namespace lacasadepapa.ViewModels;

/// <summary>Comando síncrono para acciones de pantalla (mostrar u ocultar un formulario...).</summary>
public sealed class ComandoRelay : ICommand
{
    private readonly Action _accion;
    private readonly Func<bool>? _puede;

    public ComandoRelay(Action accion, Func<bool>? puede = null)
    {
        _accion = accion;
        _puede = puede;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parametro) => _puede?.Invoke() ?? true;

    public void Execute(object? parametro)
    {
        if (CanExecute(parametro)) _accion();
    }

    public void Notificar() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
