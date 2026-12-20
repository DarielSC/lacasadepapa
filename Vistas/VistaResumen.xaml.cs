using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Vistas;

/// <summary>
/// Resumen del día (solo dueño). Pantalla simple: code-behind y solo lectura.
/// Los cálculos y el corte del día viven en DatoResumen y DiaOperacion; aquí solo se muestran.
/// </summary>
public partial class VistaResumen : UserControl
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");

    private readonly DatoResumen _datos;
    private ResumenDia? _resumen;

    /// <summary>Cada carga lleva un número: si llega tarde una carga vieja, se descarta.</summary>
    private int _version;

    /// <summary>True mientras el código cambia la fecha del selector (no es el usuario).</summary>
    private bool _poniendoFecha;

    // Solo para el diseñador de Visual Studio
    public VistaResumen()
    {
        InitializeComponent();
        _datos = null!;
    }

    public VistaResumen(DatoResumen datos) : this()
    {
        _datos = datos;
        Loaded += async (_, _) => await CargarAsync(null);
    }

    // ---------- Navegación ----------

    private async void BtnAnterior_Click(object sender, RoutedEventArgs e)
    {
        if (_resumen is { } r) await CargarAsync(r.Dia.AddDays(-1));
    }

    private async void BtnSiguiente_Click(object sender, RoutedEventArgs e)
    {
        if (_resumen is { EsHoy: false } r) await CargarAsync(r.Dia.AddDays(1));
    }

    private async void BtnHoy_Click(object sender, RoutedEventArgs e) => await CargarAsync(null);

    private async void DpDia_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_poniendoFecha || dpDia.SelectedDate is not { } fecha) return;
        await CargarAsync(DateOnly.FromDateTime(fecha));
    }

    // ---------- Carga ----------

    /// <summary>Carga el día indicado; null = el día de operación actual.</summary>
    private async Task CargarAsync(DateOnly? dia)
    {
        var version = ++_version;
        Mensaje("");
        try
        {
            var resumen = await _datos.ObtenerAsync(dia, SesionUsuario.Actual?.Id ?? 0);
            if (version != _version) return;
            Mostrar(resumen);
        }
        catch (ReglaNegocioException ex)
        {
            if (version != _version) return;
            Mensaje(ex.Message);
            PonerFecha(_resumen?.Dia);   // el selector regresa al día que se está viendo
        }
        catch (Exception ex)
        {
            Registro.Error($"Resumen: cargar el día {dia?.ToString("yyyy-MM-dd") ?? "actual"}", ex);
            if (version != _version) return;
            Mensaje("No se pudo cargar el resumen. Revisa la conexión con la base de datos e intenta de nuevo.");
            PonerFecha(_resumen?.Dia);
        }
    }

    private void Mostrar(ResumenDia r)
    {
        _resumen = r;
        PonerFecha(r.Dia);
        dpDia.DisplayDateEnd = r.DiaActual.ToDateTime(TimeOnly.MinValue);   // el calendario no ofrece días futuros
        btnSiguiente.IsEnabled = btnHoy.IsEnabled = !r.EsHoy;

        txtTitulo.Text = r.EsHoy ? "Resumen de hoy" : "Resumen del " + Fecha(r.Dia);
        var ultimo = r.Hasta.AddMinutes(-1);
        txtRango.Text = $"Del {FechaHora(r.Desde)} al {FechaHora(ultimo)} (cobros en ese horario)" +
                        (r.CorteValido ? "" : " · Ojo: la hora de corte en la configuración no es válida; se usó 23:00.");

        // Totales
        txtVendido.Text = Dinero(r.Vendido);
        txtCuentas.Text = r.CuentasCobradas.ToString(Cultura);
        txtTicket.Text = $"Ticket promedio {Dinero(r.TicketPromedio)}";
        txtPropinas.Text = Dinero(r.Propinas);
        txtCaja.Text = Dinero(r.EfectivoEnCaja);
        txtGanancia.Text = Dinero(r.Ganancia);

        var sinCosto = r.SinCosto;
        var confiable = sinCosto.Count == 0;
        txtGananciaNota.Text = confiable ? "Venta − costo" : "No es confiable: faltan costos";
        txtGananciaNota.Foreground = (System.Windows.Media.Brush)FindResource(confiable ? "BrushTextoSuave" : "BrushPeligro");
        bordeGanancia.BorderBrush = (System.Windows.Media.Brush)FindResource(confiable ? "BrushBorde" : "BrushPeligro");

        avisoSinCosto.Visibility = confiable ? Visibility.Collapsed : Visibility.Visible;
        txtSinCosto.Text = sinCosto.Count == 1
            ? "1 producto vendido sin costo capturado; la ganancia no es confiable."
            : $"{sinCosto.Count} productos vendidos sin costo capturado; la ganancia no es confiable.";
        txtSinCostoLista.Text = string.Join(" · ", sinCosto.Select(p => $"{p.Nombre} ({p.PiezasSinCosto})")) +
                                ". El dueño captura el costo en la pestaña Productos; los consumos ya vendidos conservan el costo que tenían.";

        // La venta por productos y los pagos deben coincidir: si no, algo raro pasó y hay que verlo
        var cuadra = r.VentaProductos == r.Vendido;
        txtDescuadre.Visibility = cuadra ? Visibility.Collapsed : Visibility.Visible;
        txtDescuadre.Text = $"Ojo: la venta por productos ({Dinero(r.VentaProductos)}) no coincide con lo cobrado " +
                            $"({Dinero(r.Vendido)}). Avisa a soporte.";

        // Por método
        var filas = r.Metodos.Select(m => new FilaMetodo(MetodoPago.Nombre(m.Metodo), m.Cobrado, m.Propina, false)).ToList();
        filas.Add(new FilaMetodo("Total", r.Vendido, r.Propinas, true));
        listaMetodos.ItemsSource = filas;
        var efectivo = r.Metodos.First(m => m.Metodo == MetodoPago.Efectivo);
        txtCajaDetalle.Text = $"Efectivo que debería haber en caja: {Dinero(efectivo.Cobrado)} cobrados + " +
                              $"{Dinero(efectivo.Propina)} de propinas = {Dinero(r.EfectivoEnCaja)}. " +
                              "Es solo informativo: el conteo de caja llega en la Fase 2.";

        // Productos
        listaProductos.ItemsSource = r.Productos.Select(p => new FilaProducto(p)).ToList();
        txtSinProductos.Visibility = r.Productos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Cancelaciones
        listaCancelaciones.ItemsSource = r.Cancelaciones.Select(c => new FilaCancelacion(c, r.Dia)).ToList();
        txtSinCancelaciones.Visibility = r.Cancelaciones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        txtTotalCancelado.Text = r.Cancelaciones.Count == 0 ? "" : $"Total cancelado {Dinero(r.TotalCancelado)}";

        // Pendientes: solo en el día actual
        bordePendientes.Visibility = r.Pendientes is null ? Visibility.Collapsed : Visibility.Visible;
        if (r.Pendientes is { } p)
            txtPendientes.Text = p.MesasAbiertas == 0
                ? "No hay mesas abiertas."
                : $"{(p.MesasAbiertas == 1 ? "1 mesa abierta" : $"{p.MesasAbiertas} mesas abiertas")} · " +
                  $"{(p.CuentasPorCobrar == 1 ? "1 cuenta" : $"{p.CuentasPorCobrar} cuentas")} sin cobrar por {Dinero(p.MontoPorCobrar)}.";

        scroll.ScrollToTop();
    }

    // ---------- Apoyo ----------

    private void PonerFecha(DateOnly? dia)
    {
        _poniendoFecha = true;
        try { dpDia.SelectedDate = dia?.ToDateTime(TimeOnly.MinValue); }
        finally { _poniendoFecha = false; }
    }

    private void Mensaje(string texto)
    {
        txtMensaje.Text = texto;
        txtMensaje.Visibility = texto.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal static string Dinero(decimal monto) => monto.ToString("C2", Cultura);
    private static string Fecha(DateOnly dia) => dia.ToString("dddd d 'de' MMMM", Cultura);
    private static string FechaHora(DateTime momento) => momento.ToString("dddd d 'de' MMMM, HH:mm", Cultura);

    private sealed record FilaMetodo(string Nombre, decimal CobradoMonto, decimal PropinaMonto, bool EsTotal)
    {
        public string Cobrado => Dinero(CobradoMonto);
        public string Propina => Dinero(PropinaMonto);
        public string Total => Dinero(CobradoMonto + PropinaMonto);
        public FontWeight Peso => EsTotal ? FontWeights.Bold : FontWeights.Normal;
    }

    private sealed class FilaProducto(ProductoVendido p)
    {
        public string Nombre => p.Nombre;
        public string Categoria => p.Categoria;
        public int Cantidad => p.Cantidad;
        public string Monto => Dinero(p.Monto);
    }

    private sealed class FilaCancelacion(CancelacionDia c, DateOnly dia)
    {
        /// <summary>Lo cancelado antes de medianoche (de 23:00 a 23:59) lleva también su fecha.</summary>
        public string Hora => DateOnly.FromDateTime(c.CanceladoEn) == dia
            ? c.CanceladoEn.ToString("HH:mm", Cultura)
            : c.CanceladoEn.ToString("HH:mm '('d MMM')'", Cultura);
        public string Que => $"{c.Cantidad}× {c.Producto} · {c.Mesa} · cuenta «{c.Cuenta}»";
        public string Quien => $"Pidió {c.Pidio ?? "—"} · autorizó {c.Autorizo} · motivo: {c.Motivo}";
        public string Monto => Dinero(c.Monto);
    }
}
