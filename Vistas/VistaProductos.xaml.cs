using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Vistas;

/// <summary>Fila que se muestra en la lista de productos.</summary>
public sealed class FilaProducto
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-MX");

    public FilaProducto(Producto producto)
    {
        Producto = producto;
        TextoBuscable = TextoBusqueda.Normalizar($"{producto.Nombre} {producto.CategoriaNombre} {producto.CodigoBarras}");
    }

    public Producto Producto { get; }
    public string TextoBuscable { get; }

    public string Nombre => Producto.Nombre;
    public string Categoria => Producto.CategoriaNombre;
    public string PrecioTexto => Producto.PrecioVenta.ToString("C2", Cultura);
    public string CostoTexto => Producto.Costo.ToString("C2", Cultura);
    public string Codigo => Producto.CodigoBarras ?? "";
    public bool Activo => Producto.Activo;
    public string EstadoTexto => Producto.Activo ? "Activo" : "Inactivo";
}

/// <summary>
/// Catálogo de productos (solo dueño). Pantalla simple: code-behind.
/// Las reglas (únicos, montos, permisos, bitácora) viven en DatoProducto.
/// </summary>
public partial class VistaProductos : UserControl
{
    private static readonly Regex FormatoMonto = new(@"^\d{1,8}(\.\d{1,2})?$");

    private readonly DatoProducto _datos;
    private List<FilaProducto> _todos = [];

    /// <summary>Producto que está en el formulario; null = producto nuevo.</summary>
    private Producto? _editando;

    /// <summary>Evita que un cambio de lista hecho por código cargue el formulario y pise lo escrito.</summary>
    private bool _actualizandoLista;

    // Solo para el diseñador de Visual Studio
    public VistaProductos()
    {
        InitializeComponent();
        _datos = null!;
    }

    public VistaProductos(DatoProducto datos) : this()
    {
        _datos = datos;
        Loaded += async (_, _) =>
        {
            LimpiarFormulario();
            try { await RecargarAsync(null); }
            catch (Exception ex)
            {
                Registro.Error("Productos: cargar lista", ex);
                Mensaje("No se pudo cargar la lista de productos. Revisa la conexión con la base de datos.");
            }
            txtBuscar.Focus();
        };
    }

    private static int ActorId => SesionUsuario.Actual?.Id ?? 0;

    // ---------- Lista, búsqueda y selección ----------

    private async Task RecargarAsync(int? seleccionarId)
    {
        _todos = (await _datos.ListarAsync()).Select(p => new FilaProducto(p)).ToList();
        cbCategoria.ItemsSource = await _datos.ListarCategoriasAsync();
        Filtrar(seleccionarId);
    }

    /// <summary>Aplica el buscador a la lista. Si se indica un id, deja ese producto seleccionado.</summary>
    private void Filtrar(int? seleccionarId)
    {
        var busqueda = txtBuscar.Text;
        var visibles = string.IsNullOrWhiteSpace(busqueda)
            ? _todos
            : _todos.Where(f => TextoBusqueda.Coincide(f.TextoBuscable, busqueda)).ToList();

        _actualizandoLista = true;
        try
        {
            lvProductos.ItemsSource = visibles;
            var idMarcar = seleccionarId ?? _editando?.Id;
            lvProductos.SelectedItem = visibles.FirstOrDefault(f => f.Producto.Id == idMarcar);
            if (lvProductos.SelectedItem is not null) lvProductos.ScrollIntoView(lvProductos.SelectedItem);
        }
        finally
        {
            _actualizandoLista = false;
        }

        var activos = _todos.Count(f => f.Activo);
        txtConteo.Text = visibles.Count == _todos.Count
            ? $"{_todos.Count} productos ({activos} activos)"
            : $"{visibles.Count} de {_todos.Count} productos";
    }

    private void TxtBuscar_TextChanged(object sender, TextChangedEventArgs e) => Filtrar(null);

    /// <summary>
    /// El escáner escribe el código y manda Enter. Con Enter se abre el producto con ese código exacto,
    /// o el único que coincida con la búsqueda.
    /// </summary>
    private void TxtBuscar_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;

        var texto = txtBuscar.Text.Trim();
        if (texto.Length == 0) return;

        var visibles = (List<FilaProducto>)lvProductos.ItemsSource;
        var fila = _todos.FirstOrDefault(f => string.Equals(f.Producto.CodigoBarras, texto, StringComparison.OrdinalIgnoreCase))
                   ?? (visibles.Count == 1 ? visibles[0] : null);

        if (fila is null)
        {
            Mensaje(visibles.Count == 0
                ? $"No hay ningún producto con «{texto}». Si es nuevo, captúralo en el formulario."
                : "Hay varios productos que coinciden. Elige uno de la lista.");
            if (visibles.Count == 0 && Regex.IsMatch(texto, @"^\S+$"))
            {
                // Probablemente es un código escaneado de un producto que aún no existe
                LimpiarFormulario();
                txtCodigo.Text = texto;
                txtNombre.Focus();
            }
            return;
        }

        Mensaje("");
        lvProductos.SelectedItem = fila;   // dispara la carga del formulario
        lvProductos.ScrollIntoView(fila);
        txtNombre.Focus();
    }

    private void LvProductos_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_actualizandoLista) return;
        if (lvProductos.SelectedItem is FilaProducto fila)
        {
            Mensaje("");
            CargarFormulario(fila.Producto);
        }
    }

    // ---------- Formulario ----------

    private void CargarFormulario(Producto producto)
    {
        _editando = producto;
        txtTituloFormulario.Text = $"Editar: {producto.Nombre}";
        txtNombre.Text = producto.Nombre;
        cbCategoria.Text = producto.CategoriaNombre;
        txtPrecio.Text = producto.PrecioVenta.ToString("0.00", CultureInfo.InvariantCulture);
        txtCosto.Text = producto.Costo.ToString("0.00", CultureInfo.InvariantCulture);
        txtCodigo.Text = producto.CodigoBarras ?? "";

        btnGuardar.Content = "Guardar cambios";
        btnCambiarEstado.Visibility = Visibility.Visible;
        btnCambiarEstado.Content = producto.Activo ? "Desactivar producto" : "Activar producto";
        btnCambiarEstado.Style = (Style)FindResource(producto.Activo ? "BotonPeligro" : "BotonPrincipal");
    }

    private void LimpiarFormulario()
    {
        _editando = null;
        txtTituloFormulario.Text = "Nuevo producto";
        txtNombre.Clear();
        cbCategoria.Text = "";
        txtPrecio.Clear();
        txtCosto.Clear();
        txtCodigo.Clear();

        btnGuardar.Content = "Crear producto";
        btnCambiarEstado.Visibility = Visibility.Collapsed;

        _actualizandoLista = true;
        lvProductos.SelectedItem = null;
        _actualizandoLista = false;
    }

    private void BtnNuevo_Click(object sender, RoutedEventArgs e)
    {
        Mensaje("");
        LimpiarFormulario();
        txtNombre.Focus();
    }

    /// <summary>El Enter del escáner en el campo de código no debe hacer nada más.</summary>
    private void TxtCodigo_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) e.Handled = true;
    }

    // ---------- Acciones ----------

    private async void BtnGuardar_Click(object sender, RoutedEventArgs e)
    {
        var nombre = txtNombre.Text.Trim();
        var categoria = cbCategoria.Text.Trim();

        if (nombre.Length < 2) { Mensaje("Escribe el nombre del producto."); txtNombre.Focus(); return; }
        if (categoria.Length < 2) { Mensaje("Escribe o elige la categoría."); cbCategoria.Focus(); return; }
        if (!LeerMonto(txtPrecio.Text, permitirVacio: false, out var precio))
        {
            Mensaje("Escribe el precio de venta en pesos, por ejemplo 45 o 45.50.");
            txtPrecio.Focus();
            return;
        }
        if (!LeerMonto(txtCosto.Text, permitirVacio: true, out var costo))
        {
            Mensaje("Escribe el costo en pesos, por ejemplo 20 o 20.50 (déjalo vacío si no lo sabes).");
            txtCosto.Focus();
            return;
        }

        var esNuevo = _editando is null;
        var producto = new Producto
        {
            Id = _editando?.Id ?? 0,
            Nombre = nombre,
            CategoriaNombre = categoria,
            PrecioVenta = precio,
            Costo = costo,
            CodigoBarras = txtCodigo.Text,
        };

        await EjecutarAsync(
            () => _datos.GuardarAsync(producto, ActorId),
            esNuevo ? $"Producto «{nombre}» creado." : $"Cambios de «{nombre}» guardados.");
    }

    private async void BtnCambiarEstado_Click(object sender, RoutedEventArgs e)
    {
        var producto = _editando;
        if (producto is null) return;

        var nuevoActivo = !producto.Activo;
        if (!nuevoActivo)
        {
            var respuesta = MessageBox.Show(Window.GetWindow(this),
                $"¿Desactivar «{producto.Nombre}»? Ya no se podrá capturar en las cuentas.",
                "Productos", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (respuesta != MessageBoxResult.Yes) return;
        }

        await EjecutarAsync(async () =>
            {
                await _datos.CambiarActivoAsync(producto.Id, nuevoActivo, ActorId);
                return producto.Id;
            },
            nuevoActivo ? $"«{producto.Nombre}» activado." : $"«{producto.Nombre}» desactivado.");
    }

    /// <summary>
    /// Ejecuta un cambio, recarga la lista, deja seleccionado el producto y muestra el resultado.
    /// Nada falla en silencio.
    /// </summary>
    private async Task EjecutarAsync(Func<Task<int>> accion, string mensajeExito)
    {
        Mensaje("");
        IsEnabled = false;
        try
        {
            var id = await accion();
            await RecargarAsync(id);
            var fila = _todos.FirstOrDefault(f => f.Producto.Id == id);
            if (fila is not null) CargarFormulario(fila.Producto);
            Mensaje(mensajeExito, esError: false);
        }
        catch (ReglaNegocioException ex)
        {
            Mensaje(ex.Message);
        }
        catch (Exception ex)
        {
            Registro.Error("Productos: " + mensajeExito, ex);
            Mensaje("No se pudo guardar el cambio. Revisa la conexión con la base de datos e intenta de nuevo.");
        }
        finally
        {
            IsEnabled = true;
        }
    }

    // ---------- Apoyo ----------

    /// <summary>Acepta "45", "45.5", "45.50" o "$45.50". Sin comas, para no confundir miles con decimales.</summary>
    private static bool LeerMonto(string texto, bool permitirVacio, out decimal monto)
    {
        monto = 0;
        var limpio = texto.Replace("$", "").Trim();
        if (limpio.Length == 0) return permitirVacio;
        if (!FormatoMonto.IsMatch(limpio)) return false;
        monto = decimal.Parse(limpio, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return true;
    }

    private void SoloMonto(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '.');

    private void Mensaje(string texto, bool esError = true)
    {
        txtMensaje.Text = texto;
        txtMensaje.Foreground = (Brush)FindResource(esError ? "BrushPeligro" : "BrushExito");
        txtMensaje.Visibility = string.IsNullOrEmpty(texto) ? Visibility.Collapsed : Visibility.Visible;
    }
}
