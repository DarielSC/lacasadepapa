using System.Windows.Controls;

namespace lacasadepapa.Vistas;

public partial class VistaPendiente : UserControl
{
    public VistaPendiente() : this("", "") { }

    public VistaPendiente(string titulo, string descripcion)
    {
        InitializeComponent();
        txtTitulo.Text = titulo;
        txtDescripcion.Text = descripcion;
    }
}
