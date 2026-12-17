using System.Windows;
using lacasadepapa.ViewModels;

namespace lacasadepapa.Vistas;

/// <summary>Implementación de IDialogos con MessageBox sobre la ventana principal.</summary>
public sealed class DialogosWpf : IDialogos
{
    public bool Confirmar(string mensaje)
    {
        var dueno = Application.Current?.MainWindow;
        var respuesta = dueno is null
            ? MessageBox.Show(mensaje, "La Casa de Papá", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(dueno, mensaje, "La Casa de Papá", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return respuesta == MessageBoxResult.Yes;
    }
}
