using System.Globalization;
using lacasadepapa.Modelos;

namespace lacasadepapa.ViewModels;

/// <summary>Tarjeta de una mesa abierta en la columna izquierda.</summary>
public sealed class MesaTarjetaViewModel : BaseViewModel
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");

    public MesaTarjetaViewModel(Mesa mesa) => Mesa = mesa;

    public Mesa Mesa { get; }
    public int Id => Mesa.Id;
    public string Nombre => Mesa.Nombre;

    public string CuentasTexto => Mesa.NumeroCuentas == 1 ? "1 cuenta" : $"{Mesa.NumeroCuentas} cuentas";
    public string TotalTexto => Mesa.Total.ToString("C2", Cultura);

    /// <summary>Solo la hora si se abrió hoy; si viene de otro día, también la fecha (para que salte a la vista).</summary>
    public string HoraTexto => Mesa.AbiertaEn.Date == DateTime.Today
        ? "Abierta " + Mesa.AbiertaEn.ToString("HH:mm", Cultura)
        : "Abierta " + Mesa.AbiertaEn.ToString("d MMM HH:mm", Cultura);
}
