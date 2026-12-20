using lacasadepapa.Modelos;

namespace lacasadepapa.ViewModels;

/// <summary>Cuenta de la mesa seleccionada en el panel derecho, con sus consumos activos y los cancelados (solo para verlos).</summary>
public sealed class CuentaViewModel : BaseViewModel
{
    public CuentaViewModel(Cuenta cuenta, IEnumerable<Consumo> consumos,
        Action<CuentaViewModel> capturar, Action<CuentaViewModel> cobrar,
        Action<CuentaViewModel>? alCambiarSeleccion = null, IEnumerable<Consumo>? cancelados = null)
    {
        Cuenta = cuenta;
        Consumos = consumos.Select(c => new ConsumoViewModel(c,
            cuenta.EstaAbierta && alCambiarSeleccion is not null ? () => alCambiarSeleccion(this) : null)).ToList();
        Cancelados = (cancelados ?? []).Select(c => new ConsumoViewModel(c)).ToList();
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

    /// <summary>Se ven tachados al final de la cuenta. No suman.</summary>
    public IReadOnlyList<ConsumoViewModel> Cancelados { get; }

    public bool SinConsumos => Consumos.Count == 0;
    public string SinConsumosTexto => Cancelados.Count == 0 ? "Sin consumos todavía" : "Sin consumos activos";

    /// <summary>Consumos marcados para mover o cancelar.</summary>
    public IReadOnlyList<ConsumoViewModel> Seleccionados => Consumos.Where(c => c.EsSeleccionado).ToList();

    public string SeleccionTexto
    {
        get
        {
            var marcados = Seleccionados;
            return $"«{Nombre}»: {Formato.Piezas(marcados.Sum(c => c.Consumo.Cantidad))} · " +
                   Formato.Dinero(marcados.Sum(c => c.Consumo.Subtotal));
        }
    }

    public void LimpiarSeleccion()
    {
        foreach (var c in Consumos) c.EsSeleccionado = false;
    }

    public ComandoRelay CapturarCommand { get; }
    public ComandoRelay CobrarCommand { get; }
}

/// <summary>Consumo ya confirmado, en el detalle de la mesa ("2× Cerveza ... $60.00").</summary>
public sealed class ConsumoViewModel : BaseViewModel
{
    private bool _esSeleccionado;

    /// <param name="alCambiar">Se llama al marcarlo o desmarcarlo. Null = no se puede marcar (cuenta pagada o cobro).</param>
    public ConsumoViewModel(Consumo consumo, Action? alCambiar = null)
    {
        Consumo = consumo;
        Seleccionable = alCambiar is not null;
        AlternarCommand = new ComandoRelay(() =>
        {
            EsSeleccionado = !EsSeleccionado;
            alCambiar?.Invoke();
        }, () => Seleccionable);
    }

    public Consumo Consumo { get; }
    public string Descripcion => $"{Consumo.Cantidad}× {Consumo.ProductoNombre}";
    public string SubtotalTexto => Formato.Dinero(Consumo.Subtotal);

    public string MotivoTexto => $"Cancelado: {Consumo.MotivoCancelacion}";

    public bool Seleccionable { get; }
    public ComandoRelay AlternarCommand { get; }

    public bool EsSeleccionado
    {
        get => _esSeleccionado;
        set => SetProperty(ref _esSeleccionado, value);
    }
}
