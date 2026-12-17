using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace lacasadepapa.ViewModels;

/// <summary>Base de los ViewModels de pantallas complejas: avisa a la vista cuando cambia una propiedad.</summary>
public abstract class BaseViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propiedad = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propiedad));

    /// <summary>Asigna el valor y avisa solo si cambió. Devuelve true si cambió.</summary>
    protected bool SetProperty<T>(ref T campo, T valor, [CallerMemberName] string? propiedad = null)
    {
        if (EqualityComparer<T>.Default.Equals(campo, valor)) return false;
        campo = valor;
        OnPropertyChanged(propiedad);
        return true;
    }
}
