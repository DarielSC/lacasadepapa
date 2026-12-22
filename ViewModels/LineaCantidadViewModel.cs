using lacasadepapa.Modelos;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Renglón de pantalla (un grupo de consumos del mismo producto y precio) del que se elige cuántas piezas mover o
/// cancelar (de 1 a todas). Empieza con todas. Al guardar, las piezas se toman de los consumos más recientes primero
/// y, si al último le sobran, se divide.
/// </summary>
public sealed class LineaCantidadViewModel : BaseViewModel
{
    private readonly ConsumoViewModel _grupo;
    private readonly Action _alCambiar;
    private int _cantidad;

    public LineaCantidadViewModel(ConsumoViewModel grupo, Action alCambiar)
    {
        _grupo = grupo;
        _alCambiar = alCambiar;
        _cantidad = grupo.Cantidad;
        MenosCommand = new ComandoRelay(() => Cambiar(-1), () => Cantidad > 1);
        MasCommand = new ComandoRelay(() => Cambiar(1), () => Cantidad < _grupo.Cantidad);
    }

    public string Nombre => _grupo.ProductoNombre;
    public int Cantidad => _cantidad;
    public decimal Subtotal => Cantidad * _grupo.PrecioUnitario;
    public string SubtotalTexto => Formato.Dinero(Subtotal);

    /// <summary>Con una sola pieza no hay nada que elegir: no se muestran − y +.</summary>
    public bool EsDivisible => _grupo.Cantidad > 1;

    public string DetalleTexto => EsDivisible
        ? $"{Cantidad} de {_grupo.Cantidad} · {Formato.Dinero(_grupo.PrecioUnitario)} c/u"
        : "1 pieza";

    public ComandoRelay MenosCommand { get; }
    public ComandoRelay MasCommand { get; }

    /// <summary>
    /// Lo que se manda a guardar: todos los consumos del grupo con la cantidad que se vio en pantalla, para que la
    /// base compruebe que ninguno cambió. Las piezas salen de los más recientes; los que no se tocan van con 0.
    /// </summary>
    public IReadOnlyList<RenglonConsumo> ARenglones()
    {
        var faltan = Cantidad;
        var renglones = new List<RenglonConsumo>();
        foreach (var c in _grupo.Renglones.OrderByDescending(c => c.CreadoEn).ThenByDescending(c => c.Id))
        {
            var tomar = Math.Min(faltan, c.Cantidad);
            renglones.Add(new RenglonConsumo(c.Id, c.Cantidad, tomar));
            faltan -= tomar;
        }
        return renglones;
    }

    private void Cambiar(int paso)
    {
        _cantidad += paso;
        OnPropertyChanged("");
        MenosCommand.Notificar();
        MasCommand.Notificar();
        _alCambiar();
    }
}
