using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using lacasadepapa.Datos;
using lacasadepapa.Logica;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Vistas;

/// <summary>
/// Respaldo a USB (cajero y dueño; el historial solo lo ve el dueño). Pantalla simple: code-behind.
/// El archivo lo hace y lo comprueba ServicioRespaldo.
/// </summary>
public partial class RespaldoWindow : Window
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");
    private readonly DatoRespaldo _datos;
    private bool _trabajando;

    /// <summary>True si en esta ventana se completó al menos un respaldo.</summary>
    public bool RespaldoHecho { get; private set; }

    public RespaldoWindow(DatoRespaldo datos)
    {
        InitializeComponent();
        _datos = datos;
        Loaded += async (_, _) =>
        {
            BuscarUnidades();
            await CargarAsync();
        };
        Closing += AlCerrar;
    }

    private static int ActorId => SesionUsuario.Actual?.Id ?? 0;

    private void AlCerrar(object? sender, CancelEventArgs e)
    {
        if (!_trabajando) return;
        e.Cancel = true;
        Mensaje("Espera a que termine el respaldo.", "BrushTexto");
    }

    // ---------- Memorias ----------

    private void BtnBuscar_Click(object sender, RoutedEventArgs e) => BuscarUnidades();

    private void BuscarUnidades()
    {
        Mensaje("", "BrushTexto");
        try
        {
            var unidades = ServicioRespaldo.UnidadesUsb().Select(d => new OpcionUnidad(d)).ToList();
            cmbUnidad.ItemsSource = unidades;
            // Con varias memorias se elige a mano, para no guardar en la equivocada
            cmbUnidad.SelectedIndex = unidades.Count == 1 ? 0 : -1;
            if (unidades.Count == 0)
                Mensaje("No hay ninguna memoria USB conectada. Conéctala y pulsa «Buscar USB».", "BrushPeligro");
        }
        catch (Exception ex)
        {
            Registro.Error("Respaldo: buscar memorias USB", ex);
            Mensaje("No se pudieron revisar las memorias USB. Vuelve a conectarla e intenta de nuevo.", "BrushPeligro");
        }
    }

    // ---------- Respaldo ----------

    private async void BtnRespaldar_Click(object sender, RoutedEventArgs e)
    {
        if (_trabajando) return;
        if (cmbUnidad.SelectedItem is not OpcionUnidad unidad)
        {
            Mensaje("Elige la memoria USB.", "BrushPeligro");
            return;
        }

        Trabajando(true);
        Mensaje("Haciendo y revisando el respaldo. No quites la USB…", "BrushTexto");
        try
        {
            var origen = await _datos.PrepararAsync(ActorId);
            var resultado = await ServicioRespaldo.RespaldarAsync(origen, unidad.Raiz);
            RespaldoHecho = true;

            var archivo = Path.GetFileName(resultado.Ruta);
            var texto = $"Respaldo guardado y comprobado: {archivo} ({Tamano(resultado.Bytes)}).";
            if (resultado.PocoEspacio) texto += "\nQueda poco espacio en la USB: prepara otra memoria.";
            try
            {
                await _datos.RegistrarCorrectoAsync(ActorId, $"{archivo}, {Tamano(resultado.Bytes)}, en {unidad.Nombre}");
            }
            catch (Exception ex)
            {
                Registro.Error("Respaldo: anotar en la bitácora", ex);
                texto += "\nNo se pudo anotar en el historial, pero el archivo está bien.";
            }
            Mensaje(texto, resultado.PocoEspacio ? "BrushPeligro" : "BrushExito");
        }
        catch (ReglaNegocioException ex)
        {
            await FallarAsync(ex.Message);
        }
        catch (Exception ex)
        {
            Registro.Error("Respaldo a USB", ex);
            await FallarAsync("No se pudo hacer el respaldo. Intenta de nuevo; si sigue igual, avisa a soporte.");
        }
        finally
        {
            Trabajando(false);
        }
        await CargarAsync();
    }

    private async Task FallarAsync(string mensaje)
    {
        Mensaje(mensaje, "BrushPeligro");
        try
        {
            await _datos.RegistrarFallidoAsync(ActorId, mensaje);
        }
        catch (Exception ex)
        {
            Registro.Error("Respaldo: anotar el fallo en la bitácora", ex);
        }
    }

    private void Trabajando(bool si)
    {
        _trabajando = si;
        btnRespaldar.IsEnabled = btnBuscar.IsEnabled = btnCerrar.IsEnabled = cmbUnidad.IsEnabled = !si;
    }

    // ---------- Estado e historial ----------

    private async Task CargarAsync()
    {
        try
        {
            var estado = await _datos.ObtenerEstadoAsync();
            txtUltimo.Text = TextoUltimo(estado.Ultimo);
            txtUltimo.Foreground = Pincel(estado.EstaVencido(DateTime.Now) ? "BrushPeligro" : "BrushExito");

            if (!SesionUsuario.EsDueno) return;
            var historial = await _datos.ListarHistorialAsync(ActorId);
            listaHistorial.ItemsSource = historial.Select(r => new FilaHistorial(
                $"{r.CreadoEn.ToString("ddd d MMM yyyy, HH:mm", Cultura)} · {(r.Correcto ? "Correcto" : "Falló")} · {r.Usuario ?? "—"}",
                r.Detalle ?? "", Pincel(r.Correcto ? "BrushTexto" : "BrushPeligro"))).ToList();
            txtSinHistorial.Visibility = historial.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            panelHistorial.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Registro.Error("Respaldo: cargar estado e historial", ex);
            txtUltimo.Text = "No se pudo consultar cuándo fue el último respaldo.";
            txtUltimo.Foreground = Pincel("BrushPeligro");
        }
    }

    internal static string TextoUltimo(DateTime? ultimo) => ultimo is { } u
        ? "Último respaldo: " + u.ToString("ddd d MMM, HH:mm", Cultura)
        : "Todavía no se ha hecho ningún respaldo";

    private static string Tamano(long bytes) => bytes < 1024 * 1024
        ? $"{Math.Max(1, bytes / 1024)} KB"
        : (bytes / 1024m / 1024m).ToString("0.0", Cultura) + " MB";

    private Brush Pincel(string clave) => (Brush)FindResource(clave);

    private void Mensaje(string texto, string pincel)
    {
        txtMensaje.Text = texto;
        txtMensaje.Foreground = Pincel(pincel);
        txtMensaje.Visibility = texto.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed class OpcionUnidad(DriveInfo unidad)
    {
        public string Raiz { get; } = unidad.RootDirectory.FullName;
        public string Nombre { get; } = $"{unidad.Name.TrimEnd('\\')} {unidad.VolumeLabel}".Trim();
        public string Texto => Nombre + Libre;
        private string Libre { get; } = $" ({Tamano(unidad.AvailableFreeSpace)} libres)";
    }

    private sealed record FilaHistorial(string Titulo, string Detalle, Brush Color);
}
