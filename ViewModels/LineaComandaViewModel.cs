namespace lacasadepapa.ViewModels;

/// <summary>Renglón de la comanda en curso (todavía en memoria): producto, cantidad, precio y subtotal.</summary>
public sealed class LineaComandaViewModel : BaseViewModel
{
    private int _cantidad = 1;
    private decimal _precioUnitario;

    public LineaComandaViewModel(int productoId, string nombre, decimal precioUnitario,
        Action<LineaComandaViewModel> sumar, Action<LineaComandaViewModel> restar)
    {
        ProductoId = productoId;
        Nombre = nombre;
        _precioUnitario = precioUnitario;
        MasCommand = new ComandoRelay(() => sumar(this));
        MenosCommand = new ComandoRelay(() => restar(this));
    }

    public int ProductoId { get; }
    public string Nombre { get; }

    /// <summary>Siempre entera y mayor que cero: al llegar a cero el renglón se quita.</summary>
    public int Cantidad
    {
        get => _cantidad;
        set { if (SetProperty(ref _cantidad, value)) AvisarSubtotal(); }
    }

    public decimal PrecioUnitario
    {
        get => _precioUnitario;
        set
        {
            if (!SetProperty(ref _precioUnitario, value)) return;
            OnPropertyChanged(nameof(PrecioTexto));
            AvisarSubtotal();
        }
    }

    public decimal Subtotal => Cantidad * PrecioUnitario;
    public string PrecioTexto => Formato.Dinero(PrecioUnitario) + " c/u";
    public string SubtotalTexto => Formato.Dinero(Subtotal);

    public ComandoRelay MasCommand { get; }
    public ComandoRelay MenosCommand { get; }

    private void AvisarSubtotal()
    {
        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(SubtotalTexto));
    }
}
