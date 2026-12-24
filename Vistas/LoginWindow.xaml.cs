using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Vistas;

public partial class LoginWindow : Window
{
    private enum Modo { Entrada, PrimerUso, SinConexion }

    private readonly DatoUsuario _datos;
    private readonly DatoRespaldo _respaldos;

    /// <summary>Null si no se ha consultado, no se pudo o es el primer uso: entonces no se pregunta al salir.</summary>
    private EstadoRespaldo? _respaldo;

    public LoginWindow(DatoUsuario datos, DatoRespaldo respaldos)
    {
        InitializeComponent();
        _datos = datos;
        _respaldos = respaldos;
        Loaded += async (_, _) => await CargarAsync();
        Closing += AlCerrar;
    }

    /// <summary>Cerrar el login sin entrar es salir del sistema: se ofrece el respaldo igual que en MainWindow.</summary>
    private void AlCerrar(object? sender, CancelEventArgs e)
    {
        if (DialogResult == true) return;
        if (!RespaldoWindow.PermiteSalir(this, _respaldos, _respaldo)) e.Cancel = true;
    }

    private async Task CargarRespaldoAsync()
    {
        try
        {
            _respaldo = await _respaldos.ObtenerEstadoAsync();
        }
        catch (Exception ex)
        {
            // No impide entrar: solo no se ofrecerá el respaldo al salir
            Registro.Error("Login: consultar el último respaldo", ex);
        }
    }

    // ---------- Carga inicial ----------

    private async Task CargarAsync()
    {
        Mensaje("");
        try
        {
            if (!await _datos.HayUsuariosAsync())
            {
                MostrarModo(Modo.PrimerUso);
                return;
            }

            var usuarios = await _datos.ListarActivosAsync();
            cmbUsuario.ItemsSource = usuarios;
            if (usuarios.Count > 0) cmbUsuario.SelectedIndex = 0;
            MostrarModo(Modo.Entrada);
            await CargarRespaldoAsync();
        }
        catch (Exception ex)
        {
            Registro.Error("Login: cargar usuarios", ex);
            txtDetalleConexion.Text = "El detalle técnico quedó guardado en la carpeta Logs.";
            MostrarModo(Modo.SinConexion);
        }
    }

    private void MostrarModo(Modo modo)
    {
        PanelEntrada.Visibility = modo == Modo.Entrada ? Visibility.Visible : Visibility.Collapsed;
        PanelPrimerUso.Visibility = modo == Modo.PrimerUso ? Visibility.Visible : Visibility.Collapsed;
        PanelSinConexion.Visibility = modo == Modo.SinConexion ? Visibility.Visible : Visibility.Collapsed;

        // El formulario de primer uso es más alto: con el logo completo no cabe en una pantalla de 768
        Logo.Width = Logo.Height = modo == Modo.PrimerUso ? 72 : 180;

        // Enter activa el botón del panel que se está viendo
        btnEntrar.IsDefault = modo == Modo.Entrada;
        btnCrearDueno.IsDefault = modo == Modo.PrimerUso;
        btnReintentar.IsDefault = modo == Modo.SinConexion;

        Dispatcher.InvokeAsync(() =>
        {
            switch (modo)
            {
                case Modo.Entrada: pwdPin.Focus(); break;
                case Modo.PrimerUso: txtNombreDueno.Focus(); break;
                case Modo.SinConexion: btnReintentar.Focus(); break;
            }
        }, DispatcherPriority.Input);
    }

    private void Mensaje(string texto, bool esError = true)
    {
        txtMensaje.Text = texto;
        txtMensaje.Foreground = (Brush)FindResource(esError ? "BrushPeligro" : "BrushExito");
        txtMensaje.Visibility = string.IsNullOrEmpty(texto) ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- Eventos ----------

    private void SoloDigitos(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    private void CmbUsuario_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) pwdPin.Focus();
    }

    private async void BtnEntrar_Click(object sender, RoutedEventArgs e)
    {
        if (cmbUsuario.SelectedItem is not Usuario usuario)
        {
            Mensaje("Elige un usuario.");
            return;
        }
        if (pwdPin.Password.Length == 0)
        {
            Mensaje("Escribe tu PIN.");
            pwdPin.Focus();
            return;
        }

        btnEntrar.IsEnabled = false;
        try
        {
            var resultado = await _datos.ValidarPinAsync(usuario.Id, pwdPin.Password);
            if (resultado.Exito)
            {
                SesionUsuario.Iniciar(resultado.Usuario!);
                DialogResult = true;
                return;
            }

            Mensaje(resultado.Mensaje);
            pwdPin.Clear();
            pwdPin.Focus();
        }
        catch (Exception ex)
        {
            Registro.Error("Login: validar PIN", ex);
            Mensaje("No se pudo verificar el PIN porque la base de datos no responde. Intenta de nuevo.");
        }
        finally
        {
            btnEntrar.IsEnabled = true;
        }
    }

    private async void BtnCrearDueno_Click(object sender, RoutedEventArgs e)
    {
        var nombre = txtNombreDueno.Text.Trim();
        var pin = pwdNuevoPin.Password;

        if (nombre.Length < 2) { Mensaje("Escribe el nombre del dueño."); return; }
        if (!Regex.IsMatch(pin, "^[0-9]{4,6}$")) { Mensaje("El PIN debe tener de 4 a 6 números."); return; }
        if (pin != pwdConfirmarPin.Password) { Mensaje("Los PIN no coinciden."); return; }

        btnCrearDueno.IsEnabled = false;
        try
        {
            await _datos.CrearDuenoAsync(nombre, pin);
            pwdNuevoPin.Clear();
            pwdConfirmarPin.Clear();
            await CargarAsync();
            Mensaje("Dueño creado. Ya puedes entrar con tu PIN.", esError: false);
        }
        catch (ReglaNegocioException ex)
        {
            Mensaje(ex.Message);
        }
        catch (Exception ex)
        {
            Registro.Error("Login: crear dueño", ex);
            Mensaje("No se pudo crear el dueño porque la base de datos no responde. Intenta de nuevo.");
        }
        finally
        {
            btnCrearDueno.IsEnabled = true;
        }
    }

    private async void BtnReintentar_Click(object sender, RoutedEventArgs e) => await CargarAsync();
}
