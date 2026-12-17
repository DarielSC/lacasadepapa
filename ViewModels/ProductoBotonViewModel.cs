using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.ViewModels;

/// <summary>Botón de un producto en la captura (por categoría o en los resultados del buscador).</summary>
public sealed class ProductoBotonViewModel : BaseViewModel
{
    private decimal _precio;
    private bool _esSeleccionado;

    public ProductoBotonViewModel(Producto producto, Action<ProductoBotonViewModel> agregar)
    {
        Id = producto.Id;
        Nombre = producto.Nombre;
        _precio = producto.PrecioVenta;
        NombreNormalizado = TextoBusqueda.Normalizar(producto.Nombre);
        AgregarCommand = new ComandoRelay(() => agregar(this));
    }

    public int Id { get; }
    public string Nombre { get; }
    public string NombreNormalizado { get; }

    /// <summary>Precio de venta que se ve en el botón. Se actualiza si al confirmar resulta que cambió.</summary>
    public decimal Precio
    {
        get => _precio;
        set { if (SetProperty(ref _precio, value)) OnPropertyChanged(nameof(PrecioTexto)); }
    }

    public string PrecioTexto => Formato.Dinero(Precio);

    /// <summary>Resultado del buscador que agrega Enter (se resalta).</summary>
    public bool EsSeleccionado
    {
        get => _esSeleccionado;
        set => SetProperty(ref _esSeleccionado, value);
    }

    public ComandoRelay AgregarCommand { get; }
}

/// <summary>Pestaña de categoría con sus productos activos.</summary>
public sealed class CategoriaCapturaViewModel(string nombre, IReadOnlyList<ProductoBotonViewModel> productos)
{
    public string Nombre { get; } = nombre;
    public IReadOnlyList<ProductoBotonViewModel> Productos { get; } = productos;
}
