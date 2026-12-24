using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using lacasadepapa.ViewModels;
using lacasadepapa.Vistas;

namespace lacasadepapa;

public partial class MainWindow : Window
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");
    private readonly ContenedorDatos _datos;
    private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromSeconds(15) };

    /// <summary>True si el usuario pulsó "Cerrar sesión" (volver al login). False si cerró la ventana para salir.</summary>
    public bool CerrarSesionSolicitado { get; private set; }

    public MainWindow(ContenedorDatos datos)
    {
        InitializeComponent();
        _datos = datos;

        ConfigurarSegunUsuario();
        ActualizarReloj();
        _reloj.Tick += (_, _) =>
        {
            ActualizarReloj();
            MostrarRespaldo();   // puede vencerse con la ventana abierta
        };
        _reloj.Start();

        Loaded += async (_, _) =>
        {
            rbMesas.IsChecked = true;
            await CargarRespaldoAsync();
        };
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

    /// <summary>Pestaña que se está mostrando (para regresar a ella si el usuario no quiere salir).</summary>
    private string? _claveActual;
    private bool _regresandoPestana;

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_regresandoPestana || sender is not RadioButton rb) return;
        var clave = rb.Tag as string;
        if (clave == _claveActual) return;

        // Segunda barrera: aunque el botón estuviera visible, un cajero no entra a pantallas de dueño
        if (EsSoloDueno(clave) && !SesionUsuario.EsDueno) return;

        // Una comanda sin confirmar: se pregunta antes de dejar la pantalla
        if (!PantallaPermiteSalir())
        {
            RegresarPestana();
            return;
        }

        _claveActual = clave;
        AreaContenido.Content = clave switch
        {
            "mesas" => new VistaMesas(new MesasViewModel(_datos.Mesas, _datos.Cuentas, _datos.Productos,
                _datos.Consumos, _datos.Pagos, _datos.Usuarios, new DialogosWpf())),
            "productos" => new VistaProductos(_datos.Productos),
            "resumen" => new VistaResumen(_datos.Resumen),
            "usuarios" => new VistaUsuarios(_datos.Usuarios),
            _ => AreaContenido.Content
        };
    }

    private bool PantallaPermiteSalir() => AreaContenido.Content is not IConfirmaSalida pantalla || pantalla.PuedeSalir();

    /// <summary>Vuelve a marcar la pestaña de la pantalla que sigue visible, sin recrearla.</summary>
    private void RegresarPestana()
    {
        var anterior = new[] { rbMesas, rbProductos, rbResumen, rbUsuarios }
            .FirstOrDefault(r => (r.Tag as string) == _claveActual);
        if (anterior is null) return;

        _regresandoPestana = true;
        try { anterior.IsChecked = true; }
        finally { _regresandoPestana = false; }
    }

    // ---------- Sesión y cierre ----------

    private void BtnCerrarSesion_Click(object sender, RoutedEventArgs e)
    {
        if (!PantallaPermiteSalir()) return;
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
        if (respuesta != MessageBoxResult.Yes || !PantallaPermiteSalir() || !RespaldoPermiteSalir()) e.Cancel = true;
    }

    // ---------- Respaldo a USB ----------

    /// <summary>Último estado leído; null si no se pudo consultar (entonces no se pregunta al salir).</summary>
    private EstadoRespaldo? _respaldo;

    private async void BtnRespaldo_Click(object sender, RoutedEventArgs e)
    {
        AbrirRespaldo();
        await CargarRespaldoAsync();
    }

    private bool AbrirRespaldo()
    {
        var ventana = new RespaldoWindow(_datos.Respaldos) { Owner = this };
        ventana.ShowDialog();
        return ventana.RespaldoHecho;
    }

    private async Task CargarRespaldoAsync()
    {
        try
        {
            _respaldo = await _datos.Respaldos.ObtenerEstadoAsync();
        }
        catch (Exception ex)
        {
            Registro.Error("Respaldo: consultar el último", ex);
            _respaldo = null;
        }
        _respaldoConsultado = true;
        MostrarRespaldo();
    }

    private bool _respaldoConsultado;

    private void MostrarRespaldo()
    {
        if (!_respaldoConsultado) return;
        var vencido = _respaldo?.EstaVencido(DateTime.Now) == true;
        txtEstado.Text = _respaldo is null
            ? "No se pudo consultar el último respaldo"
            : RespaldoWindow.TextoUltimo(_respaldo.Ultimo) + (vencido ? " · Hace falta respaldar" : "");
        txtEstado.Foreground = (Brush)FindResource(vencido || _respaldo is null ? "BrushPeligro" : "BrushTextoSuave");
    }

    /// <summary>Al salir con el respaldo vencido se ofrece hacerlo. Si no se completa, la ventana sigue abierta.</summary>
    private bool RespaldoPermiteSalir()
    {
        if (_respaldo?.EstaVencido(DateTime.Now) != true) return true;

        var respuesta = MessageBox.Show(this,
            RespaldoWindow.TextoUltimo(_respaldo.Ultimo) + ".\n\n¿Hacer el respaldo a USB antes de salir?",
            "La Casa de Papá", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return respuesta switch
        {
            MessageBoxResult.Yes => AbrirRespaldo(),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    // ---------- Barra inferior ----------

    private void ActualizarReloj() => txtReloj.Text = DateTime.Now.ToString("ddd d MMM · HH:mm", Cultura);
}
