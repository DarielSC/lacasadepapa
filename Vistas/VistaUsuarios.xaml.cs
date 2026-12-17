using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Vistas;

/// <summary>Fila que se muestra en la lista de usuarios.</summary>
public sealed class FilaUsuario
{
    public FilaUsuario(Usuario usuario) => Usuario = usuario;

    public Usuario Usuario { get; }
    public string Nombre => Usuario.Nombre;
    public string RolTexto => Usuario.EsDueno ? "Dueño" : "Cajero";
    public string EstadoTexto => Usuario.Activo ? "Activo" : "Inactivo";
}

public partial class VistaUsuarios : UserControl
{
    private readonly DatoUsuario _datos;

    // Solo para el diseñador de Visual Studio
    public VistaUsuarios()
    {
        InitializeComponent();
        _datos = null!;
    }

    public VistaUsuarios(DatoUsuario datos) : this()
    {
        _datos = datos;
        Loaded += async (_, _) =>
        {
            try { await MostrarListaAsync(null); }
            catch (Exception ex)
            {
                Registro.Error("Usuarios: cargar lista", ex);
                Mensaje("No se pudo cargar la lista de usuarios. Revisa la conexión con la base de datos.");
            }
        };
    }

    private static int ActorId => SesionUsuario.Actual?.Id ?? 0;
    private FilaUsuario? Seleccionada => lvUsuarios.SelectedItem as FilaUsuario;

    // ---------- Lista y selección ----------

    private async Task MostrarListaAsync(int? seleccionarId)
    {
        var filas = (await _datos.ListarTodosAsync()).Select(u => new FilaUsuario(u)).ToList();
        lvUsuarios.ItemsSource = filas;
        lvUsuarios.SelectedItem = filas.FirstOrDefault(f => f.Usuario.Id == seleccionarId);
        ActualizarSeleccion();
    }

    private void LvUsuarios_SelectionChanged(object sender, SelectionChangedEventArgs e) => ActualizarSeleccion();

    private void ActualizarSeleccion()
    {
        var fila = Seleccionada;
        PanelSeleccion.IsEnabled = fila is not null;
        pwdCambioPin.Clear();
        pwdCambioConfirmar.Clear();

        if (fila is null)
        {
            txtSeleccionado.Text = "Selecciona un usuario de la lista";
            btnCambiarEstado.Content = "Desactivar usuario";
            btnCambiarEstado.Style = (Style)FindResource("BotonPeligro");
            return;
        }

        txtSeleccionado.Text = $"{fila.Nombre} · {fila.RolTexto}";
        btnCambiarEstado.Content = fila.Usuario.Activo ? "Desactivar usuario" : "Activar usuario";
        btnCambiarEstado.Style = (Style)FindResource(fila.Usuario.Activo ? "BotonPeligro" : "BotonPrincipal");
    }

    // ---------- Acciones ----------

    private async void BtnCrear_Click(object sender, RoutedEventArgs e)
    {
        var nombre = txtNuevoNombre.Text.Trim();
        var pin = pwdNuevoPin.Password;

        if (nombre.Length < 2) { Mensaje("Escribe el nombre del cajero."); return; }
        if (!PinValido(pin)) { Mensaje("El PIN debe tener de 4 a 6 números."); return; }
        if (pin != pwdNuevoConfirmar.Password) { Mensaje("Los PIN no coinciden."); return; }

        await EjecutarAsync(async () =>
        {
            await _datos.CrearCajeroAsync(nombre, pin, ActorId);
            txtNuevoNombre.Clear();
            pwdNuevoPin.Clear();
            pwdNuevoConfirmar.Clear();
        }, $"Cajero «{nombre}» creado.", null);
    }

    private async void BtnCambiarPin_Click(object sender, RoutedEventArgs e)
    {
        var fila = Seleccionada;
        if (fila is null) return;

        var pin = pwdCambioPin.Password;
        if (!PinValido(pin)) { Mensaje("El PIN debe tener de 4 a 6 números."); return; }
        if (pin != pwdCambioConfirmar.Password) { Mensaje("Los PIN no coinciden."); return; }

        await EjecutarAsync(
            () => _datos.CambiarPinAsync(fila.Usuario.Id, pin, ActorId),
            $"PIN de «{fila.Nombre}» actualizado.", fila.Usuario.Id);   
    }

    private async void BtnCambiarEstado_Click(object sender, RoutedEventArgs e)
    {
        var fila = Seleccionada;
        if (fila is null) return;

        var nuevoActivo = !fila.Usuario.Activo;

        // Nadie puede desactivarse a sí mismo: se avisa antes de preguntar nada
        if (!nuevoActivo && fila.Usuario.Id == ActorId)
        {
            Mensaje("No puedes desactivarte a ti mismo.");
            return;
        }

        if (!nuevoActivo)
        {
            var respuesta = MessageBox.Show(Window.GetWindow(this),
                $"¿Desactivar a «{fila.Nombre}»? Ya no podrá entrar al sistema.",
                "Usuarios", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (respuesta != MessageBoxResult.Yes) return;
        }

        await EjecutarAsync(
            () => _datos.CambiarActivoAsync(fila.Usuario.Id, nuevoActivo, ActorId),
            nuevoActivo ? $"«{fila.Nombre}» activado." : $"«{fila.Nombre}» desactivado.",
            fila.Usuario.Id);
    }

    /// <summary>Ejecuta un cambio, recarga la lista y muestra el resultado. Nada falla en silencio.</summary>
    private async Task EjecutarAsync(Func<Task> accion, string mensajeExito, int? seleccionarId)
    {
        Mensaje("");
        IsEnabled = false;
        try
        {
            await accion();
            await MostrarListaAsync(seleccionarId);
            Mensaje(mensajeExito, esError: false);
        }
        catch (ReglaNegocioException ex)
        {
            Mensaje(ex.Message);
        }
        catch (Exception ex)
        {
            Registro.Error("Usuarios: " + mensajeExito, ex);
            Mensaje("No se pudo guardar el cambio. Revisa la conexión con la base de datos e intenta de nuevo.");
        }
        finally
        {
            IsEnabled = true;
        }
    }

    // ---------- Apoyo ----------

    private static bool PinValido(string pin) => Regex.IsMatch(pin, "^[0-9]{4,6}$");

    private void SoloDigitos(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    private void Mensaje(string texto, bool esError = true)
    {
        txtMensaje.Text = texto;
        txtMensaje.Foreground = (Brush)FindResource(esError ? "BrushPeligro" : "BrushExito");
        txtMensaje.Visibility = string.IsNullOrEmpty(texto) ? Visibility.Collapsed : Visibility.Visible;
    }
}
