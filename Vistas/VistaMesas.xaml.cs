using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using lacasadepapa.ViewModels;

namespace lacasadepapa.Vistas;

/// <summary>
/// Pantalla de Mesas (compleja, MVVM). La lógica está en MesasViewModel;
/// aquí solo se asigna el DataContext y se maneja el foco del teclado.
/// </summary>
public partial class VistaMesas : UserControl
{
    // Solo para el diseñador de Visual Studio
    public VistaMesas() => InitializeComponent();

    public VistaMesas(MesasViewModel viewModel) : this()
    {
        DataContext = viewModel;
        Loaded += (_, _) => viewModel.RecargarCommand.Execute(null);
    }

    private void PanelAbrirMesa_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(() => txtNombreMesa.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Enter en el nombre de la mesa pasa al nombre de la cuenta.</summary>
    private void TxtNombreMesa_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        txtNombreCuenta.Focus();
    }
}
