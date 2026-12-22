using lacasadepapa.Modelos;

namespace lacasadepapa.ViewModels;

/// <summary>Cuenta de la mesa seleccionada en el panel derecho, con sus consumos activos y los cancelados (solo para verlos).</summary>
public sealed class CuentaViewModel : BaseViewModel
{
    public CuentaViewModel(Cuenta cuenta, IEnumerable<Consumo> consumos,
        Action<CuentaViewModel> capturar, Action<CuentaViewModel> cobrar, Action<CuentaViewModel> quitar,
        Action<CuentaViewModel>? alCambiarSeleccion = null, IEnumerable<Consumo>? cancelados = null)
    {
        Cuenta = cuenta;
        Consumos = ConsumoViewModel.Agrupar(consumos,
            cuenta.EstaAbierta && alCambiarSeleccion is not null ? () => alCambiarSeleccion(this) : null);
        Cancelados = ConsumoViewModel.Agrupar(cancelados ?? []);
        CapturarCommand = new ComandoRelay(() => capturar(this), () => PuedeCapturar);
        CobrarCommand = new ComandoRelay(() => cobrar(this), () => PuedeCobrar);
        QuitarCommand = new ComandoRelay(() => quitar(this), () => PuedeQuitar);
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

    /// <summary>Una cuenta abierta sin consumos activos (vacía o con todo cancelado) se puede quitar; ocupa el lugar de "Cobrar".</summary>
    public bool PuedeQuitar => Cuenta.EstaAbierta && SinConsumos;

    /// <summary>Consumos activos de la cuenta, agrupados por producto y precio, en orden de captura.</summary>
    public IReadOnlyList<ConsumoViewModel> Consumos { get; }

    /// <summary>Se ven tachados al final de la cuenta, agrupados también por motivo. No suman.</summary>
    public IReadOnlyList<ConsumoViewModel> Cancelados { get; }

    public bool SinConsumos => Consumos.Count == 0;
    public string SinConsumosTexto => Cancelados.Count == 0 ? "Sin consumos todavía" : "Sin consumos activos";

    /// <summary>Renglones (grupos) marcados para mover o cancelar.</summary>
    public IReadOnlyList<ConsumoViewModel> Seleccionados => Consumos.Where(c => c.EsSeleccionado).ToList();

    public string SeleccionTexto
    {
        get
        {
            var marcados = Seleccionados;
            return $"«{Nombre}»: {Formato.Piezas(marcados.Sum(c => c.Cantidad))} · " +
                   Formato.Dinero(marcados.Sum(c => c.Subtotal));
        }
    }

    public void LimpiarSeleccion()
    {
        foreach (var c in Consumos) c.EsSeleccionado = false;
    }

    public ComandoRelay CapturarCommand { get; }
    public ComandoRelay CobrarCommand { get; }
    public ComandoRelay QuitarCommand { get; }
}

/// <summary>
/// Renglón de consumo ya confirmado en pantalla ("2× Cerveza ... $140.00"). Junta los consumos de la base con el
/// mismo producto, precio unitario y estado (los cancelados, también con el mismo motivo). Es solo visual: en la base
/// siguen separados, cada uno con su hora y quién lo capturó.
/// </summary>
public sealed class ConsumoViewModel : BaseViewModel
{
    private bool _esSeleccionado;

    /// <param name="renglones">Consumos de la base que forman el grupo, en orden de captura.</param>
    /// <param name="alCambiar">Se llama al marcarlo o desmarcarlo. Null = no se puede marcar (cuenta pagada o cobro).</param>
    private ConsumoViewModel(IReadOnlyList<Consumo> renglones, Action? alCambiar)
    {
        Renglones = renglones;
        Seleccionable = alCambiar is not null;
        AlternarCommand = new ComandoRelay(() =>
        {
            EsSeleccionado = !EsSeleccionado;
            alCambiar?.Invoke();
        }, () => Seleccionable);
    }

    /// <summary>
    /// Agrupa por producto, precio unitario y motivo de cancelación (null en los activos), en el orden en que
    /// aparece cada grupo por primera vez. No mezclar activos con cancelados en la misma llamada.
    /// </summary>
    public static IReadOnlyList<ConsumoViewModel> Agrupar(IEnumerable<Consumo> consumos, Action? alCambiar = null)
        => consumos
            .GroupBy(c => (c.ProductoId, c.PrecioUnitario, c.MotivoCancelacion))
            .Select(g => new ConsumoViewModel(g.ToList(), alCambiar))
            .ToList();

    /// <summary>Consumos de la base que forman el renglón, en orden de captura.</summary>
    public IReadOnlyList<Consumo> Renglones { get; }

    public string ProductoNombre => Renglones[0].ProductoNombre;
    public decimal PrecioUnitario => Renglones[0].PrecioUnitario;
    public int Cantidad => Renglones.Sum(r => r.Cantidad);
    public decimal Subtotal => Renglones.Sum(r => r.Subtotal);

    public string Descripcion => $"{Cantidad}× {ProductoNombre}";
    public string SubtotalTexto => Formato.Dinero(Subtotal);

    public string MotivoTexto => $"Cancelado: {Renglones[0].MotivoCancelacion}";

    public bool Seleccionable { get; }
    public ComandoRelay AlternarCommand { get; }

    public bool EsSeleccionado
    {
        get => _esSeleccionado;
        set => SetProperty(ref _esSeleccionado, value);
    }
}
