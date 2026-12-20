using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using lacasadepapa.Utilidades;
using lacasadepapa.ViewModels;

namespace lacasadepapa.Vistas;

/// <summary>
/// Pantalla de Mesas (compleja, MVVM). La lógica está en MesasViewModel y en el ViewModel de cada panel;
/// aquí solo se asigna el DataContext, se maneja el foco del teclado, se detecta el escáner
/// y se pregunta por la comanda o el cobro en curso antes de cambiar de mesa.
/// </summary>
public partial class VistaMesas : UserControl, IConfirmaSalida
{
    private readonly DetectorEscaner _detector = new();
    private Window? _ventana;

    // Campo de texto que tenía el foco cuando empezó la última ráfaga rápida, y su texto en ese momento:
    // si resulta ser un escaneo, se le devuelve el texto (los dígitos del código no se quedan en el buscador).
    private TextBox? _campoAntes;
    private string _textoAntes = "";
    private int _cursorAntes;

    // Solo para el diseñador de Visual Studio
    public VistaMesas() => InitializeComponent();

    public VistaMesas(MesasViewModel viewModel) : this()
    {
        DataContext = viewModel;
        Loaded += (_, _) =>
        {
            EngancharEscaner();
            viewModel.RecargarCommand.Execute(null);
        };
        Unloaded += (_, _) => SoltarEscaner();
    }

    private MesasViewModel? ViewModel => DataContext as MesasViewModel;

    public bool PuedeSalir() => ViewModel?.PuedeSalirDelPanel() ?? true;

    // =====================================================================
    // Foco
    // =====================================================================

    private void PanelAbrirMesa_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(() => txtNombreMesa.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Enter en el nombre de la mesa pasa al nombre de la cuenta.</summary>
    private void TxtNombreMesa_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        txtNombreCuenta.Focus();
    }

    /// <summary>Al abrir la captura, el teclado va al buscador.</summary>
    private void PanelCaptura_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(() => txtBuscar.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Al abrir el cobro, el teclado va al monto en efectivo.</summary>
    private void PanelCobro_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(() => listaPagos.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)),
                DispatcherPriority.Input);
    }

    // ---------- Cancelar consumo: el PIN vive en un PasswordBox, que no se puede enlazar ----------

    private void PanelCancelar_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is CancelarConsumoViewModel anterior) anterior.PinBorrado -= BorrarPin;
        pwdAutoriza?.Clear();
        if (e.NewValue is CancelarConsumoViewModel nuevo) nuevo.PinBorrado += BorrarPin;
    }

    private void PwdAutoriza_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.CancelarActual is { } cancelar) cancelar.Pin = pwdAutoriza.Password;
    }

    /// <summary>PIN rechazado o cambio de dueño: se borra y queda listo para escribirlo otra vez.</summary>
    private void BorrarPin()
    {
        pwdAutoriza.Clear();
        Dispatcher.BeginInvoke(() => { if (pwdAutoriza.IsVisible) pwdAutoriza.Focus(); }, DispatcherPriority.Input);
    }

    private void TxtMotivo_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(() => txtMotivo.Focus(), DispatcherPriority.Input);
    }

    private void SoloDigitos(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    private void SoloMonto(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '.');

    /// <summary>Flechas en el buscador: cambian el resultado resaltado que agrega Enter.</summary>
    private void TxtBuscar_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel?.CapturaActual is not { } captura) return;
        if (e.Key == Key.Down) { captura.MoverSeleccion(1); e.Handled = true; }
        else if (e.Key == Key.Up) { captura.MoverSeleccion(-1); e.Handled = true; }
    }

    // =====================================================================
    // Cambiar de mesa con una comanda sin confirmar o un cobro a medias
    // =====================================================================

    private void ListaMesas_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is not { PanelOcupado: true } vm) return;
        if (ItemsControl.ContainerFromElement((ItemsControl)sender, (DependencyObject)e.OriginalSource) is not ListBoxItem item)
            return;
        if (item.DataContext is MesaTarjetaViewModel mesa && mesa != vm.MesaSeleccionada && !vm.PuedeSalirDelPanel())
            e.Handled = true;
    }

    private void ListaMesas_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { PanelOcupado: true } vm) return;
        var navega = e.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown;
        if (navega && !vm.PuedeSalirDelPanel())
            e.Handled = true;
    }

    // =====================================================================
    // Escáner (modo teclado). Se escucha en la ventana para que funcione sin foco en ningún campo.
    // Solo mientras esta pantalla está cargada: en Productos el escáner escribe el código en su campo.
    // =====================================================================

    private void EngancharEscaner()
    {
        SoltarEscaner();
        _ventana = Window.GetWindow(this);
        if (_ventana is null) return;
        _ventana.PreviewTextInput += Ventana_PreviewTextInput;
        _ventana.PreviewKeyDown += Ventana_PreviewKeyDown;
    }

    private void SoltarEscaner()
    {
        if (_ventana is null) return;
        _ventana.PreviewTextInput -= Ventana_PreviewTextInput;
        _ventana.PreviewKeyDown -= Ventana_PreviewKeyDown;
        _ventana = null;
        _detector.Reiniciar();
    }

    private void Ventana_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        // El carácter sigue su camino normal (no se sabe aún si es escaneo); solo se mide y se guarda el campo
        if (!_detector.RecibirCaracter(e.Text, e.Timestamp)) return;
        _campoAntes = Keyboard.FocusedElement as TextBox;
        _textoAntes = _campoAntes?.Text ?? "";
        _cursorAntes = _campoAntes?.CaretIndex ?? 0;
    }

    private void Ventana_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        var codigo = _detector.RecibirEnter(e.Timestamp, out var diagnostico);
        if (diagnostico is not null) Registro.Aviso("Escáner", diagnostico);
        if (codigo is null) return;   // tecleo normal: el Enter hace lo de siempre

        // Siempre se consume el Enter de un escaneo: que no pulse el botón enfocado ni dispare "Agregar cuenta"
        e.Handled = true;
        RestaurarCampo();
        if (pwdAutoriza.IsKeyboardFocused) pwdAutoriza.Clear();   // un código escaneado no es un PIN
        ViewModel?.EscaneoRecibido(codigo);
    }

    /// <summary>Quita del campo con foco los caracteres que escribió el lector.</summary>
    private void RestaurarCampo()
    {
        var campo = _campoAntes;
        _campoAntes = null;
        if (campo is null || !ReferenceEquals(Keyboard.FocusedElement, campo) || campo.Text == _textoAntes) return;
        campo.Text = _textoAntes;
        campo.CaretIndex = Math.Min(_cursorAntes, _textoAntes.Length);
    }
}
