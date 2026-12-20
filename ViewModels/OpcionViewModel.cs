namespace lacasadepapa.ViewModels;

/// <summary>Botón de una lista donde se elige uno (cuenta destino, motivo, dueño). Usa el estilo PestanaCategoria.</summary>
public sealed class OpcionViewModel : BaseViewModel
{
    private bool _esSeleccionada;

    public OpcionViewModel(int id, string nombre, Action<OpcionViewModel> elegir)
    {
        Id = id;
        Nombre = nombre;
        SeleccionarCommand = new ComandoRelay(() => elegir(this));
    }

    public int Id { get; }
    public string Nombre { get; }
    public ComandoRelay SeleccionarCommand { get; }

    public bool EsSeleccionada
    {
        get => _esSeleccionada;
        set => SetProperty(ref _esSeleccionada, value);
    }
}
