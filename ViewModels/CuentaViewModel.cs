using System.Collections.ObjectModel;
using System.Globalization;
using lacasadepapa.Modelos;

namespace lacasadepapa.ViewModels;

/// <summary>Cuenta de la mesa seleccionada en el panel derecho.</summary>
public sealed class CuentaViewModel : BaseViewModel
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");

    public CuentaViewModel(Cuenta cuenta) => Cuenta = cuenta;

    public Cuenta Cuenta { get; }
    public int Id => Cuenta.Id;
    public string Nombre => Cuenta.Nombre;
    public string TotalTexto => Cuenta.Total.ToString("C2", Cultura);

    /// <summary>Cuenta cerrada = ya cobrada. Se muestra atenuada con la etiqueta "Pagada".</summary>
    public bool Pagada => !Cuenta.EstaAbierta;

    /// <summary>Consumos de la cuenta. Se llenan en el paso de captura de comanda.</summary>
    public ObservableCollection<string> Consumos { get; } = [];

    public bool SinConsumos => Consumos.Count == 0;
}
