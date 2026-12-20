using lacasadepapa.Modelos;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Consumo del que se elige cuántas piezas mover o cancelar (de 1 a todas). Empieza con todas.
/// Si se eligen menos, al guardar se divide el renglón.
/// </summary>
public sealed class LineaCantidadViewModel : BaseViewModel
{
    private readonly Consumo _consumo;
    private readonly Action _alCambiar;
    private int _cantidad;

    public LineaCantidadViewModel(Consumo consumo, Action alCambiar)
    {
        _consumo = consumo;
        _alCambiar = alCambiar;
        _cantidad = consumo.Cantidad;
        MenosCommand = new ComandoRelay(() => Cambiar(-1), () => Cantidad > 1);
        MasCommand = new ComandoRelay(() => Cambiar(1), () => Cantidad < _consumo.Cantidad);
    }

    public string Nombre => _consumo.ProductoNombre;
    public int Cantidad => _cantidad;
    public decimal Subtotal => Cantidad * _consumo.PrecioUnitario;
    public string SubtotalTexto => Formato.Dinero(Subtotal);

    /// <summary>Con una sola pieza no hay nada que elegir: no se muestran − y +.</summary>
    public bool EsDivisible => _consumo.Cantidad > 1;

    public string DetalleTexto => EsDivisible
        ? $"{Cantidad} de {_consumo.Cantidad} · {Formato.Dinero(_consumo.PrecioUnitario)} c/u"
        : "1 pieza";

    public ComandoRelay MenosCommand { get; }
    public ComandoRelay MasCommand { get; }

    /// <summary>Lo que se manda a guardar, con la cantidad que se vio en pantalla.</summary>
    public RenglonConsumo ARenglon() => new(_consumo.Id, _consumo.Cantidad, Cantidad);

    private void Cambiar(int paso)
    {
        _cantidad += paso;
        OnPropertyChanged("");
        MenosCommand.Notificar();
        MasCommand.Notificar();
        _alCambiar();
    }
}
