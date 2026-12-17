using System.Collections.ObjectModel;
using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Captura de una comanda para una cuenta (panel derecho de Mesas).
/// La comanda vive en memoria y se corrige libremente con + y −; solo "Confirmar comanda" la guarda
/// (DatoConsumo, una transacción). Los mensajes van a la franja de MesasViewModel.
/// </summary>
public sealed class CapturaViewModel : BaseViewModel
{
    private readonly DatoProducto _datoProducto;
    private readonly DatoConsumo _datoConsumo;
    private readonly IDialogos _dialogos;
    private readonly Action<string, bool> _avisar;           // (texto, esError); texto vacío = limpiar la franja
    private readonly Func<string, Task> _alConfirmar;        // recibe el mensaje de éxito
    private readonly Action _alSalir;

    private List<ProductoBotonViewModel> _productos = [];
    private CategoriaCapturaViewModel? _categoriaSeleccionada;
    private string _busqueda = "";
    private ProductoBotonViewModel? _resultadoSeleccionado;
    private bool _cargando;
    private bool _ocupado;
    private bool _cerrada;

    public CapturaViewModel(int mesaId, string mesaNombre, int cuentaId, string cuentaNombre,
        DatoProducto datoProducto, DatoConsumo datoConsumo, IDialogos dialogos,
        Action<string, bool> avisar, Func<string, Task> alConfirmar, Action alSalir)
    {
        MesaId = mesaId;
        MesaNombre = mesaNombre;
        CuentaId = cuentaId;
        CuentaNombre = cuentaNombre;
        _datoProducto = datoProducto;
        _datoConsumo = datoConsumo;
        _dialogos = dialogos;
        _avisar = avisar;
        _alConfirmar = alConfirmar;
        _alSalir = alSalir;

        ConfirmarCommand = new ComandoAsync(ConfirmarAsync, () => HayLineas && !Ocupado);
        DescartarCommand = new ComandoRelay(Descartar, () => HayLineas && !Ocupado);
        ListoCommand = new ComandoRelay(Listo, () => !Ocupado);
        AgregarBusquedaCommand = new ComandoRelay(AgregarDeBusqueda);
        LimpiarBusquedaCommand = new ComandoRelay(() => Busqueda = "");
    }

    private static int ActorId => SesionUsuario.Actual?.Id ?? 0;

    // =====================================================================
    // Estado para la vista
    // =====================================================================

    public int MesaId { get; }
    public string MesaNombre { get; }
    public int CuentaId { get; }
    public string CuentaNombre { get; }

    public ObservableCollection<CategoriaCapturaViewModel> Categorias { get; } = [];
    public ObservableCollection<ProductoBotonViewModel> Resultados { get; } = [];
    public ObservableCollection<LineaComandaViewModel> Lineas { get; } = [];

    public CategoriaCapturaViewModel? CategoriaSeleccionada
    {
        get => _categoriaSeleccionada;
        set
        {
            var anterior = _categoriaSeleccionada;
            if (!SetProperty(ref _categoriaSeleccionada, value)) return;
            if (anterior is not null) anterior.EsSeleccionada = false;
            if (value is not null) value.EsSeleccionada = true;
        }
    }

    public string Busqueda
    {
        get => _busqueda;
        set
        {
            if (!SetProperty(ref _busqueda, value ?? "")) return;
            Filtrar();
            OnPropertyChanged(nameof(HayBusqueda));
            OnPropertyChanged(nameof(MostrarCategorias));
            OnPropertyChanged(nameof(SinResultados));
        }
    }

    public bool HayBusqueda => Busqueda.Trim().Length > 0;
    public bool MostrarCategorias => !HayBusqueda;
    public bool SinResultados => HayBusqueda && Resultados.Count == 0 && !Cargando;

    public bool Cargando
    {
        get => _cargando;
        private set
        {
            if (!SetProperty(ref _cargando, value)) return;
            OnPropertyChanged(nameof(SinProductos));
            OnPropertyChanged(nameof(SinResultados));
        }
    }

    /// <summary>Ya cargó y no hay productos activos (el dueño aún no los da de alta).</summary>
    public bool SinProductos => !Cargando && _productos.Count == 0;

    public bool Ocupado
    {
        get => _ocupado;
        private set
        {
            if (SetProperty(ref _ocupado, value)) ActualizarComandos();
        }
    }

    public bool HayLineas => Lineas.Count > 0;
    public bool ComandaVacia => !HayLineas;
    public int Piezas => Lineas.Sum(l => l.Cantidad);
    public decimal Total => Lineas.Sum(l => l.Subtotal);
    public string TotalTexto => Formato.Dinero(Total);
    public string PiezasTexto => Formato.Piezas(Piezas);

    // =====================================================================
    // Comandos
    // =====================================================================

    public ComandoAsync ConfirmarCommand { get; }
    public ComandoRelay DescartarCommand { get; }
    public ComandoRelay ListoCommand { get; }
    public ComandoRelay AgregarBusquedaCommand { get; }
    public ComandoRelay LimpiarBusquedaCommand { get; }

    /// <summary>Carga los productos activos y arma las pestañas por categoría.</summary>
    public async Task CargarAsync()
    {
        Cargando = true;
        try
        {
            var productos = await _datoProducto.ListarActivosAsync();
            if (_cerrada) return;

            _productos = productos.Select(p => new ProductoBotonViewModel(p, AgregarDesdeBoton)).ToList();
            Categorias.Clear();
            foreach (var grupo in productos.Zip(_productos).GroupBy(par => par.First.CategoriaNombre))
                Categorias.Add(new CategoriaCapturaViewModel(grupo.Key, grupo.Select(par => par.Second).ToList(),
                    categoria => CategoriaSeleccionada = categoria));
            CategoriaSeleccionada = Categorias.FirstOrDefault();
            Filtrar();
        }
        catch (Exception ex)
        {
            Registro.Error("Captura: cargar productos", ex);
            if (!_cerrada)
                _avisar("No se pudieron cargar los productos. Revisa la conexión con la base de datos, pulsa «Listo» y vuelve a «Capturar».", true);
        }
        finally
        {
            Cargando = false;
        }
    }

    // ---------- Agregar ----------

    private void AgregarDesdeBoton(ProductoBotonViewModel producto)
    {
        if (Agregar(producto.Id, producto.Nombre, producto.Precio) is not null)
            _avisar("", false);
    }

    private void AgregarDeBusqueda()
    {
        if (!HayBusqueda) return;
        var producto = _resultadoSeleccionado ?? Resultados.FirstOrDefault();
        if (producto is null)
        {
            _avisar($"Ningún producto coincide con «{Busqueda.Trim()}».", true);
            return;
        }
        if (Agregar(producto.Id, producto.Nombre, producto.Precio) is null) return;
        Busqueda = "";
        _avisar("", false);
    }

    /// <summary>Lo llama la vista cuando detecta un escaneo con este panel abierto.</summary>
    public async Task AgregarPorCodigoAsync(string codigo)
    {
        if (Ocupado)
        {
            _avisar("Espera a que se guarde la comanda y vuelve a escanear.", true);
            return;
        }

        try
        {
            var producto = await _datoProducto.BuscarPorCodigoAsync(codigo);
            if (_cerrada) return;   // se salió de la captura mientras se buscaba

            if (producto is null)
            {
                _avisar($"No hay ningún producto con el código {codigo}. No se agregó nada.", true);
                return;
            }
            if (!producto.Activo)
            {
                _avisar($"«{producto.Nombre}» (código {codigo}) está inactivo. No se agregó.", true);
                return;
            }

            var linea = Agregar(producto.Id, producto.Nombre, producto.PrecioVenta);
            if (linea is not null)
                _avisar($"Agregado: {producto.Nombre} ({linea.Cantidad} en la comanda).", false);
        }
        catch (Exception ex)
        {
            Registro.Error($"Captura: buscar código de barras {codigo}", ex);
            if (!_cerrada)
                _avisar("No se pudo buscar el código. Revisa la conexión con la base de datos y vuelve a escanear.", true);
        }
    }

    /// <summary>Suma 1 al renglón del producto o lo crea. Devuelve el renglón, o null si no se pudo.</summary>
    private LineaComandaViewModel? Agregar(int productoId, string nombre, decimal precio)
    {
        if (Ocupado)
        {
            _avisar("Espera a que se guarde la comanda.", true);
            return null;
        }

        var linea = Lineas.FirstOrDefault(l => l.ProductoId == productoId);
        if (linea is null)
        {
            linea = new LineaComandaViewModel(productoId, nombre, precio, Sumar, Restar);
            Lineas.Add(linea);
        }
        else if (!Sumar1(linea))
        {
            return null;
        }

        ActualizarTotales();
        return linea;
    }

    private void Sumar(LineaComandaViewModel linea)
    {
        if (Ocupado || !Sumar1(linea)) return;
        _avisar("", false);
        ActualizarTotales();
    }

    private bool Sumar1(LineaComandaViewModel linea)
    {
        if (linea.Cantidad >= DatoConsumo.CantidadMaxima)
        {
            _avisar($"No se pueden capturar más de {DatoConsumo.CantidadMaxima} de «{linea.Nombre}» en una comanda.", true);
            return false;
        }
        linea.Cantidad++;
        return true;
    }

    private void Restar(LineaComandaViewModel linea)
    {
        if (Ocupado) return;
        if (linea.Cantidad > 1) linea.Cantidad--;
        else Lineas.Remove(linea);
        _avisar("", false);
        ActualizarTotales();
    }

    // ---------- Buscador ----------

    private void Filtrar()
    {
        Resultados.Clear();
        if (HayBusqueda)
            foreach (var p in _productos.Where(p => TextoBusqueda.Coincide(p.NombreNormalizado, Busqueda)))
                Resultados.Add(p);
        Seleccionar(Resultados.FirstOrDefault());
        OnPropertyChanged(nameof(SinResultados));
    }

    /// <summary>Flechas arriba/abajo en el buscador: cambia el resultado que agrega Enter.</summary>
    public void MoverSeleccion(int delta)
    {
        if (Resultados.Count == 0) return;
        var i = _resultadoSeleccionado is null ? -1 : Resultados.IndexOf(_resultadoSeleccionado);
        Seleccionar(Resultados[Math.Clamp(i + delta, 0, Resultados.Count - 1)]);
    }

    private void Seleccionar(ProductoBotonViewModel? producto)
    {
        if (_resultadoSeleccionado is not null) _resultadoSeleccionado.EsSeleccionado = false;
        _resultadoSeleccionado = producto;
        if (producto is not null) producto.EsSeleccionado = true;
    }

    // ---------- Confirmar, descartar, salir ----------

    private async Task ConfirmarAsync()
    {
        if (!HayLineas || Ocupado) return;

        string? exito = null;
        Ocupado = true;
        _avisar("", false);
        try
        {
            var renglones = Lineas.Select(l => new RenglonComanda(l.ProductoId, l.Cantidad, l.PrecioUnitario)).ToList();
            var resultado = await _datoConsumo.ConfirmarComandaAsync(CuentaId, renglones, ActorId);

            Lineas.Clear();
            ActualizarTotales();
            exito = $"Comanda guardada: {Formato.Piezas(resultado.Piezas)}, {Formato.Dinero(resultado.Total)}.";
        }
        catch (PreciosCambiadosException ex)
        {
            AplicarPrecios(ex.PreciosNuevos);
            _avisar(ex.Message, true);
        }
        catch (ReglaNegocioException ex)
        {
            _avisar(ex.Message, true);
        }
        catch (Exception ex)
        {
            Registro.Error($"Captura: confirmar comanda de la cuenta {CuentaId}", ex);
            _avisar("No se pudo guardar la comanda. Revisa la conexión con la base de datos e intenta de nuevo; la comanda sigue en pantalla.", true);
        }
        finally
        {
            Ocupado = false;
        }

        if (exito is not null) await _alConfirmar(exito);
    }

    private void AplicarPrecios(IReadOnlyDictionary<int, decimal> precios)
    {
        foreach (var linea in Lineas)
            if (precios.TryGetValue(linea.ProductoId, out var precio)) linea.PrecioUnitario = precio;
        foreach (var producto in _productos)
            if (precios.TryGetValue(producto.Id, out var precio)) producto.Precio = precio;
        ActualizarTotales();
    }

    private void Descartar()
    {
        if (!HayLineas || Ocupado) return;
        if (!_dialogos.Confirmar($"¿Descartar la comanda de la cuenta «{CuentaNombre}» ({PiezasTexto}, {TotalTexto})?\n\nNo se guardará nada."))
            return;
        Lineas.Clear();
        ActualizarTotales();
        _avisar("Comanda descartada.", false);
    }

    private void Listo()
    {
        if (PuedeDescartar()) _alSalir();
    }

    /// <summary>
    /// Antes de salir de la captura (Listo, otra mesa, otra pestaña, cerrar sesión): si hay comanda sin confirmar,
    /// pregunta si se descarta. Devuelve true si se puede salir.
    /// </summary>
    public bool PuedeDescartar()
    {
        if (Ocupado)
        {
            _avisar("Espera a que se guarde la comanda.", true);
            return false;
        }
        if (!HayLineas) return true;
        return _dialogos.Confirmar(
            $"La cuenta «{CuentaNombre}» de la mesa «{MesaNombre}» tiene una comanda sin confirmar ({PiezasTexto}, {TotalTexto}).\n\n¿Descartarla?");
    }

    /// <summary>MesasViewModel avisa que esta captura ya no está en pantalla: lo que llegue tarde se ignora.</summary>
    public void Cerrar() => _cerrada = true;

    private void ActualizarTotales()
    {
        OnPropertyChanged(nameof(HayLineas));
        OnPropertyChanged(nameof(ComandaVacia));
        OnPropertyChanged(nameof(Piezas));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(TotalTexto));
        OnPropertyChanged(nameof(PiezasTexto));
        ActualizarComandos();
    }

    private void ActualizarComandos()
    {
        ConfirmarCommand.Notificar();
        DescartarCommand.Notificar();
        ListoCommand.Notificar();
    }
}
