using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using lacasadepapa.Datos;
using lacasadepapa.Utilidades;
using lacasadepapa.Vistas;

namespace lacasadepapa;

public partial class MainWindow : Window
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");
    private readonly DatoUsuario _datosUsuario;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromSeconds(15) };

    /// <summary>True si el usuario pulsó "Cerrar sesión" (volver al login). False si cerró la ventana para salir.</summary>
    public bool CerrarSesionSolicitado { get; private set; }

    public MainWindow(DatoUsuario datosUsuario)
    {
        InitializeComponent();
        _datosUsuario = datosUsuario;

        ConfigurarSegunUsuario();
        ActualizarReloj();
        _reloj.Tick += (_, _) => ActualizarReloj();
        _reloj.Start();

        Loaded += (_, _) => rbMesas.IsChecked = true;
        Closing += MainWindow_Closing;
        Closed += (_, _) => _reloj.Stop();
    }

    // ---------- Usuario y permisos ----------

    private void ConfigurarSegunUsuario()
    {
        var usuario = SesionUsuario.Actual;
        txtUsuario.Text = usuario?.Nombre ?? "";
        txtRol.Text = SesionUsuario.EsDueno ? "Dueño" : "Cajero";

        // Cajero: abrir mesas, capturar, mover y cobrar. Todo lo demás es del dueño.
        var visibleDueno = SesionUsuario.EsDueno ? Visibility.Visible : Visibility.Collapsed;
        rbProductos.Visibility = rbResumen.Visibility = rbUsuarios.Visibility = visibleDueno;
    }

    private static bool EsSoloDueno(string? clave) => clave is "productos" or "resumen" or "usuarios";

    // ---------- Navegación ----------

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb) return;
        var clave = rb.Tag as string;

        // Segunda barrera: aunque el botón estuviera visible, un cajero no entra a pantallas de dueño
        if (EsSoloDueno(clave) && !SesionUsuario.EsDueno) return;

        AreaContenido.Content = clave switch
        {
            "mesas" => new VistaPendiente("Mesas abiertas", "Aquí se abren mesas y cuentas, y se capturan las comandas."),
            "productos" => new VistaPendiente("Productos", "Alta, edición y activación de productos y precios."),
            "resumen" => new VistaPendiente("Resumen del día", "Ventas, efectivo, tarjeta, propinas y mesas abiertas. Corte a las 23:00."),
            "usuarios" => new VistaUsuarios(_datosUsuario),
            _ => AreaContenido.Content
        };
    }

    // ---------- Sesión y cierre ----------

    private void BtnCerrarSesion_Click(object sender, RoutedEventArgs e)
    {
        CerrarSesionSolicitado = true;
        SesionUsuario.Cerrar();
        Close();
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (CerrarSesionSolicitado) return;

        // Evita cerrar el sistema por accidente en pleno servicio
        var respuesta = MessageBox.Show(this, "¿Salir del sistema?", "La Casa de Papá",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (respuesta != MessageBoxResult.Yes) e.Cancel = true;
    }

    // ---------- Barra inferior ----------

    private void ActualizarReloj() => txtReloj.Text = DateTime.Now.ToString("ddd d MMM · HH:mm", Cultura);
}
