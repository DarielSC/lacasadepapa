using lacasadepapa.Modelos;

namespace lacasadepapa.ViewModels;

/// <summary>Cuenta de la mesa seleccionada en el panel derecho, con sus consumos activos.</summary>
public sealed class CuentaViewModel : BaseViewModel
{
    public CuentaViewModel(Cuenta cuenta, IEnumerable<Consumo> consumos,
        Action<CuentaViewModel> capturar, Action<CuentaViewModel> cobrar)
    {
        Cuenta = cuenta;
        Consumos = consumos.Select(c => new ConsumoViewModel(c)).ToList();
        CapturarCommand = new ComandoRelay(() => capturar(this), () => PuedeCapturar);
        CobrarCommand = new ComandoRelay(() => cobrar(this), () => PuedeCobrar);
    }

    public Cuenta Cuenta { get; }
    public int Id => Cuenta.Id;
    public string Nombre => Cuenta.Nombre;
    public string TotalTexto => Formato.Dinero(Cuenta.Total);

    /// <summary>Cuenta cerrada = ya cobrada. Se muestra atenuada con la etiqueta "Pagada".</summary>
    public bool Pagada => !Cuenta.EstaAbierta;

    /// <summary>Solo las cuentas abiertas reciben consumos.</summary>
    public bool PuedeCapturar => Cuenta.EstaAbierta;

    /// <summary>Solo se cobra una cuenta abierta con consumos activos.</summary>
    public bool PuedeCobrar => Cuenta.EstaAbierta && !SinConsumos;

    /// <summary>Consumos activos de la cuenta, en orden de captura.</summary>
    public IReadOnlyList<ConsumoViewModel> Consumos { get; }

    public bool SinConsumos => Consumos.Count == 0;

    public ComandoRelay CapturarCommand { get; }
    public ComandoRelay CobrarCommand { get; }
}

/// <summary>Consumo ya confirmado, en el detalle de la mesa ("2× Cerveza ... $60.00").</summary>
public sealed class ConsumoViewModel(Consumo consumo)
{
    public string Descripcion { get; } = $"{consumo.Cantidad}× {consumo.ProductoNombre}";
    public string SubtotalTexto { get; } = Formato.Dinero(consumo.Subtotal);
}
