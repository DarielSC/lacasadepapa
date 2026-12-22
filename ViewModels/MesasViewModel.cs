using System.Collections.ObjectModel;
using lacasadepapa.Datos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Pantalla de Mesas: lista de mesas abiertas (izquierda) y cuentas de la mesa seleccionada (derecha).
/// Abre mesas con su primera cuenta, agrega cuentas, cierra mesas y abre la captura de comanda o el cobro de una
/// cuenta (CapturaViewModel o CobroViewModel reemplaza el detalle en el panel derecho; nunca los dos a la vez). Las reglas viven en las clases Dato*;
/// aquí solo se coordina la pantalla, se muestran los mensajes y se registran los errores.
/// </summary>
public sealed class MesasViewModel : BaseViewModel
{
    private readonly DatoMesa _datoMesa;
    private readonly DatoCuenta _datoCuenta;
    private readonly DatoProducto _datoProducto;
    private readonly DatoConsumo _datoConsumo;
    private readonly DatoPago _datoPago;
    private readonly DatoUsuario _datoUsuario;
    private readonly IDialogos _dialogos;

    private MesaTarjetaViewModel? _mesaSeleccionada;
    private CapturaViewModel? _capturaActual;
    private CobroViewModel? _cobroActual;
    private MoverConsumosViewModel? _moverActual;
    private CancelarConsumoViewModel? _cancelarActual;
    private CuentaViewModel? _cuentaConSeleccion;
    private bool _formularioAbrirVisible;
    private string _nombreMesaNueva = "";
    private string _nombreCuentaNueva = "";
    private string _nombreCuentaAgregar = "";
    private string _mensaje = "";
    private bool _mensajeEsError;
    private bool _ocupado;

    /// <summary>Cada carga de cuentas lleva un número; si llega tarde una carga vieja, se descarta.</summary>
    private int _versionCuentas;

    /// <summary>True mientras se reconstruye la lista: los cambios de selección no vienen del usuario.</summary>
    private bool _recargando;

    public MesasViewModel(DatoMesa datoMesa, DatoCuenta datoCuenta, DatoProducto datoProducto,
        DatoConsumo datoConsumo, DatoPago datoPago, DatoUsuario datoUsuario, IDialogos dialogos)
    {
        _datoMesa = datoMesa;
        _datoCuenta = datoCuenta;
        _datoProducto = datoProducto;
        _datoConsumo = datoConsumo;
        _datoPago = datoPago;
        _datoUsuario = datoUsuario;
        _dialogos = dialogos;

        RecargarCommand = new ComandoAsync(
            () => EjecutarAsync("cargar las mesas", () => RecargarAsync(MesaSeleccionada?.Id)),
            () => !Ocupado);
        MostrarAbrirMesaCommand = new ComandoRelay(MostrarAbrirMesa, () => !Ocupado);
        CancelarAbrirMesaCommand = new ComandoRelay(() => FormularioAbrirVisible = false);
        AbrirMesaCommand = new ComandoAsync(AbrirMesaAsync,
            () => !Ocupado && !string.IsNullOrWhiteSpace(NombreMesaNueva) && !string.IsNullOrWhiteSpace(NombreCuentaNueva));
        AgregarCuentaCommand = new ComandoAsync(AgregarCuentaAsync,
            () => !Ocupado && HaySeleccion && !string.IsNullOrWhiteSpace(NombreCuentaAgregar));
        CerrarMesaCommand = new ComandoAsync(CerrarMesaAsync, () => !Ocupado && HaySeleccion);
        MoverConsumosCommand = new ComandoRelay(AbrirMover, () => !Ocupado && HayDestino);
        CancelarConsumoCommand = new ComandoRelay(AbrirCancelar, () => !Ocupado && HayUnoMarcado);
        QuitarSeleccionCommand = new ComandoRelay(QuitarSeleccion);
    }

    private static int ActorId => SesionUsuario.Actual?.Id ?? 0;

    // =====================================================================
    // Estado para la vista
    // =====================================================================

    public ObservableCollection<MesaTarjetaViewModel> Mesas { get; } = [];
    public ObservableCollection<CuentaViewModel> Cuentas { get; } = [];

    public MesaTarjetaViewModel? MesaSeleccionada
    {
        get => _mesaSeleccionada;
        set
        {
            if (!SetProperty(ref _mesaSeleccionada, value)) return;
            if (!_recargando) NombreCuentaAgregar = "";   // otra mesa: no arrastrar lo escrito
            // La vista ya preguntó si se descarta lo que hay en el panel (PuedeSalirDelPanel); al recargar la misma mesa, sigue
            if (CapturaActual is { } captura && value?.Id != captura.MesaId) CerrarCaptura();
            if (CobroActual is { } cobro && value?.Id != cobro.MesaId) CobroActual = null;
            if (MoverActual is { } mover && value?.Id != mover.MesaId) MoverActual = null;
            if (CancelarActual is { } cancelar && value?.Id != cancelar.MesaId) CancelarActual = null;
            OnPropertyChanged(nameof(HaySeleccion));
            OnPropertyChanged(nameof(MostrarVacioDetalle));
            OnPropertyChanged(nameof(MostrarDetalle));
            ActualizarComandos();
            _ = CargarCuentasAsync(value);
        }
    }

    public bool HayMesas => Mesas.Count > 0;
    public bool HaySeleccion => MesaSeleccionada is not null;

    /// <summary>Texto "no hay mesas" en la columna izquierda (se oculta mientras se llena el formulario).</summary>
    public bool MostrarVacioMesas => !HayMesas && !FormularioAbrirVisible;
    public bool MostrarVacioDetalle => !HaySeleccion;

    /// <summary>Captura de comanda abierta (reemplaza el detalle de la mesa). Null si no se está capturando.</summary>
    public CapturaViewModel? CapturaActual
    {
        get => _capturaActual;
        private set
        {
            if (!SetProperty(ref _capturaActual, value)) return;
            OnPropertyChanged(nameof(EnCaptura));
            OnPropertyChanged(nameof(MostrarDetalle));
        }
    }

    /// <summary>Cobro abierto (reemplaza el detalle de la mesa). Null si no se está cobrando.</summary>
    public CobroViewModel? CobroActual
    {
        get => _cobroActual;
        private set
        {
            if (!SetProperty(ref _cobroActual, value)) return;
            OnPropertyChanged(nameof(EnCobro));
            OnPropertyChanged(nameof(MostrarDetalle));
        }
    }

    /// <summary>Panel para mover consumos (reemplaza el detalle de la mesa). Null si está cerrado.</summary>
    public MoverConsumosViewModel? MoverActual
    {
        get => _moverActual;
        private set
        {
            if (!SetProperty(ref _moverActual, value)) return;
            OnPropertyChanged(nameof(EnMover));
            OnPropertyChanged(nameof(MostrarDetalle));
        }
    }

    /// <summary>Panel para cancelar un consumo (reemplaza el detalle de la mesa). Null si está cerrado.</summary>
    public CancelarConsumoViewModel? CancelarActual
    {
        get => _cancelarActual;
        private set
        {
            if (!SetProperty(ref _cancelarActual, value)) return;
            OnPropertyChanged(nameof(EnCancelar));
            OnPropertyChanged(nameof(MostrarDetalle));
        }
    }

    public bool EnCaptura => CapturaActual is not null;
    public bool EnCobro => CobroActual is not null;
    public bool EnMover => MoverActual is not null;
    public bool EnCancelar => CancelarActual is not null;

    /// <summary>El panel derecho no muestra el detalle: antes de salir hay que pasar por PuedeSalirDelPanel.</summary>
    public bool PanelOcupado => EnCaptura || EnCobro || EnMover || EnCancelar;
    public bool MostrarDetalle => HaySeleccion && !PanelOcupado;

    /// <summary>La única cuenta con consumos marcados. Null si no hay ninguno.</summary>
    public CuentaViewModel? CuentaConSeleccion
    {
        get => _cuentaConSeleccion;
        private set
        {
            _cuentaConSeleccion = value;
            // Sin comparar: al marcar otro consumo es la misma cuenta, pero cambian los textos y los botones
            OnPropertyChanged(nameof(CuentaConSeleccion));
            OnPropertyChanged(nameof(HayConsumosMarcados));
            OnPropertyChanged(nameof(TextoSeleccion));
            OnPropertyChanged(nameof(AyudaSeleccion));
            MoverConsumosCommand.Notificar();
            CancelarConsumoCommand.Notificar();
        }
    }

    /// <summary>Con consumos marcados, la barra de selección ocupa el lugar de "Nueva cuenta" y "Cerrar mesa".</summary>
    public bool HayConsumosMarcados => CuentaConSeleccion is not null;
    public string TextoSeleccion => CuentaConSeleccion?.SeleccionTexto ?? "";
    private bool HayDestino => CuentaConSeleccion is { } origen && Destinos(origen).Any();

    /// <summary>Se cancela uno a la vez: cada cancelación lleva su motivo y su PIN.</summary>
    private bool HayUnoMarcado => CuentaConSeleccion?.Seleccionados.Count == 1;

    /// <summary>Por qué un botón de la barra está deshabilitado.</summary>
    public string AyudaSeleccion => !HayConsumosMarcados ? "" : string.Join(" ", new[]
    {
        HayDestino ? "" : "Para mover hace falta otra cuenta abierta en esta mesa.",
        HayUnoMarcado ? "" : "Para cancelar, marca un solo consumo."
    }.Where(t => t.Length > 0));

    public string TextoVacioDetalle => HayMesas
        ? "Elige una mesa de la izquierda para ver sus cuentas."
        : "Cuando abras una mesa, aquí verás sus cuentas.";

    public bool FormularioAbrirVisible
    {
        get => _formularioAbrirVisible;
        set
        {
            if (!SetProperty(ref _formularioAbrirVisible, value)) return;
            OnPropertyChanged(nameof(MostrarVacioMesas));
        }
    }

    public string NombreMesaNueva
    {
        get => _nombreMesaNueva;
        set { if (SetProperty(ref _nombreMesaNueva, value)) AbrirMesaCommand.Notificar(); }
    }

    public string NombreCuentaNueva
    {
        get => _nombreCuentaNueva;
        set { if (SetProperty(ref _nombreCuentaNueva, value)) AbrirMesaCommand.Notificar(); }
    }

    public string NombreCuentaAgregar
    {
        get => _nombreCuentaAgregar;
        set { if (SetProperty(ref _nombreCuentaAgregar, value)) AgregarCuentaCommand.Notificar(); }
    }

    public string Mensaje
    {
        get => _mensaje;
        private set
        {
            if (SetProperty(ref _mensaje, value)) OnPropertyChanged(nameof(HayMensaje));
        }
    }

    public bool HayMensaje => Mensaje.Length > 0;

    public bool MensajeEsError
    {
        get => _mensajeEsError;
        private set => SetProperty(ref _mensajeEsError, value);
    }

    public bool Ocupado
    {
        get => _ocupado;
        private set
        {
            if (SetProperty(ref _ocupado, value)) ActualizarComandos();
        }
    }

    // =====================================================================
    // Comandos
    // =====================================================================

    public ComandoAsync RecargarCommand { get; }
    public ComandoRelay MostrarAbrirMesaCommand { get; }
    public ComandoRelay CancelarAbrirMesaCommand { get; }
    public ComandoAsync AbrirMesaCommand { get; }
    public ComandoAsync AgregarCuentaCommand { get; }
    public ComandoAsync CerrarMesaCommand { get; }
    public ComandoRelay MoverConsumosCommand { get; }
    public ComandoRelay CancelarConsumoCommand { get; }
    public ComandoRelay QuitarSeleccionCommand { get; }

    private void MostrarAbrirMesa()
    {
        // Abrir otra mesa saca de la captura o del cobro: primero se pregunta por lo que esté a medias
        if (!PuedeSalirDelPanel()) return;
        NombreMesaNueva = "";
        NombreCuentaNueva = "";
        Mensaje = "";
        FormularioAbrirVisible = true;
    }

    private Task AbrirMesaAsync() => EjecutarAsync("abrir la mesa", async () =>
    {
        var nombre = NombreMesaNueva.Trim();
        var id = await _datoMesa.AbrirAsync(NombreMesaNueva, NombreCuentaNueva, ActorId);

        FormularioAbrirVisible = false;
        NombreMesaNueva = "";
        NombreCuentaNueva = "";
        await RecargarAsync(id);
        Exito($"Mesa «{nombre}» abierta.");
    });

    private Task AgregarCuentaAsync() => EjecutarAsync("agregar la cuenta", async () =>
    {
        if (MesaSeleccionada is not { } mesa) return;
        var nombre = NombreCuentaAgregar.Trim();
        await _datoCuenta.AgregarAsync(mesa.Id, NombreCuentaAgregar, ActorId);

        NombreCuentaAgregar = "";
        await RecargarAsync(mesa.Id);
        Exito($"Cuenta «{nombre}» agregada a la mesa «{mesa.Nombre}».");
    });

    private Task CerrarMesaAsync() => EjecutarAsync("cerrar la mesa", async () =>
    {
        if (MesaSeleccionada is not { } mesa) return;

        // Primero las reglas (cuentas con consumos sin cobrar), después la confirmación
        var vacias = await _datoMesa.RevisarCierreAsync(mesa.Id);
        var pregunta = $"¿Cerrar la mesa «{mesa.Nombre}»?";
        if (vacias.Count > 0)
            pregunta += vacias.Count == 1
                ? $"\n\nLa cuenta «{vacias[0]}» no tiene consumos y se cerrará en $0.00."
                : $"\n\nLas cuentas {string.Join(", ", vacias.Select(v => $"«{v}»"))} no tienen consumos y se cerrarán en $0.00.";
        if (!_dialogos.Confirmar(pregunta)) return;

        await _datoMesa.CerrarAsync(mesa.Id, ActorId);
        await RecargarAsync(null);
        Exito($"Mesa «{mesa.Nombre}» cerrada.");
    });

    /// <summary>
    /// Botón "Quitar cuenta" de una cuenta abierta sin consumos activos. Sin PIN: no hay dinero de por medio.
    /// Primero la regla (no quitar la única cuenta de la mesa), después la confirmación; la base vuelve a revisarlo todo.
    /// </summary>
    private void QuitarCuenta(CuentaViewModel cuenta)
    {
        if (Ocupado || PanelOcupado || MesaSeleccionada is not { } mesa || !cuenta.PuedeQuitar) return;
        _ = QuitarCuentaAsync(mesa, cuenta);
    }

    private Task QuitarCuentaAsync(MesaTarjetaViewModel mesa, CuentaViewModel cuenta) => EjecutarAsync("quitar la cuenta", async () =>
    {
        if (Cuentas.All(c => c.Id == cuenta.Id))
        {
            Error($"«{cuenta.Nombre}» es la única cuenta de la mesa «{mesa.Nombre}». Si la mesa se abrió por error, usa «Cerrar mesa».");
            return;
        }
        if (!_dialogos.Confirmar($"¿Quitar la cuenta «{cuenta.Nombre}» de la mesa «{mesa.Nombre}»?")) return;

        await _datoCuenta.QuitarAsync(cuenta.Id, ActorId);
        await RecargarAsync(mesa.Id);
        Exito($"Cuenta «{cuenta.Nombre}» quitada de la mesa «{mesa.Nombre}».");
    });

    // =====================================================================
    // Captura de comanda
    // =====================================================================

    /// <summary>Botón "Capturar" de una cuenta abierta: el panel derecho pasa a la captura de esa cuenta.</summary>
    private void AbrirCaptura(CuentaViewModel cuenta)
    {
        if (Ocupado || PanelOcupado || MesaSeleccionada is not { } mesa || !cuenta.PuedeCapturar) return;

        Mensaje = "";
        CapturaActual = new CapturaViewModel(mesa.Id, mesa.Nombre, cuenta.Id, cuenta.Nombre,
            _datoProducto, _datoConsumo, _dialogos,
            avisar: MostrarMensaje,
            alConfirmar: TerminarCapturaAsync,
            alSalir: () => { CerrarCaptura(); _ = RecargarTrasPanelAsync("", false); });
        _ = CapturaActual.CargarAsync();
    }

    /// <summary>
    /// Antes de salir de la captura o del cobro (otra mesa, abrir mesa, otra pestaña, cerrar sesión o salir).
    /// Si hay comanda sin confirmar o montos escritos pregunta si se descartan.
    /// Devuelve true si se puede salir (y cierra el panel).
    /// </summary>
    public bool PuedeSalirDelPanel()
    {
        if (CobroActual is { } cobro)
        {
            if (!cobro.PuedeDescartar()) return false;
            CobroActual = null;
            return true;
        }
        if (MoverActual is { } mover)
        {
            // Solo se perdería la selección: no se pregunta
            if (mover.Ocupado)
            {
                Error("Espera a que se muevan los consumos.");
                return false;
            }
            MoverActual = null;
            return true;
        }
        if (CancelarActual is { } cancelar)
        {
            if (cancelar.Ocupado)
            {
                Error("Espera a que se cancele el consumo.");
                return false;
            }
            CancelarActual = null;
            return true;
        }
        if (CapturaActual is not { } captura) return true;
        if (!captura.PuedeDescartar()) return false;
        CerrarCaptura();
        return true;
    }

    /// <summary>La vista detectó un escaneo. Con la captura cerrada (también durante un cobro) se ignora sin avisar.</summary>
    public void EscaneoRecibido(string codigo)
    {
        if (CapturaActual is { } captura) _ = captura.AgregarPorCodigoAsync(codigo);
    }

    private void CerrarCaptura()
    {
        CapturaActual?.Cerrar();
        CapturaActual = null;
    }

    /// <summary>Comanda confirmada: regresar al detalle de la mesa con el total actualizado y el mensaje verde.</summary>
    private async Task TerminarCapturaAsync(string mensajeExito)
    {
        CerrarCaptura();
        await RecargarTrasPanelAsync(mensajeExito, false);
    }

    /// <summary>Al cerrar la captura o el cobro: recarga la mesa y muestra el mensaje (vacío = ninguno).</summary>
    private async Task RecargarTrasPanelAsync(string mensaje, bool esError)
    {
        try
        {
            await RecargarAsync(MesaSeleccionada?.Id);
            if (mensaje.Length > 0) MostrarMensaje(mensaje, esError);
        }
        catch (Exception ex)
        {
            Registro.Error("Mesas: recargar después de la captura o el cobro", ex);
            Error(mensaje.Length == 0
                ? "No se pudo actualizar la mesa. Revisa la conexión con la base de datos y pulsa «Recargar»."
                : $"{mensaje} Pero no se pudo actualizar la pantalla: pulsa «Recargar».");
        }
    }

    // =====================================================================
    // Cobro
    // =====================================================================

    /// <summary>Botón "Cobrar" de una cuenta abierta con consumos: el panel derecho pasa al cobro de esa cuenta.</summary>
    private void AbrirCobro(CuentaViewModel cuenta)
    {
        if (Ocupado || PanelOcupado || MesaSeleccionada is not { } mesa || !cuenta.PuedeCobrar) return;

        Mensaje = "";
        CobroActual = new CobroViewModel(mesa.Id, mesa.Nombre, cuenta, _datoPago, _datoConsumo, _dialogos,
            avisar: MostrarMensaje,
            alTerminar: (mensaje, esError) => { CobroActual = null; return RecargarTrasPanelAsync(mensaje, esError); },
            alSalir: () => { CobroActual = null; Mensaje = ""; _ = RecargarTrasPanelAsync("", false); });
    }

    // =====================================================================
    // Mover y cancelar consumos
    // =====================================================================

    /// <summary>Se marcó o desmarcó un consumo. Solo una cuenta a la vez: marcar en otra limpia la anterior.</summary>
    private void AlCambiarSeleccion(CuentaViewModel cuenta)
    {
        if (CuentaConSeleccion is { } anterior && anterior != cuenta) anterior.LimpiarSeleccion();
        CuentaConSeleccion = cuenta.Seleccionados.Count > 0 ? cuenta : null;
    }

    private void QuitarSeleccion()
    {
        CuentaConSeleccion?.LimpiarSeleccion();
        CuentaConSeleccion = null;
    }

    private IEnumerable<CuentaViewModel> Destinos(CuentaViewModel origen)
        => Cuentas.Where(c => c.Cuenta.EstaAbierta && c.Id != origen.Id);

    private void AbrirMover()
    {
        if (Ocupado || PanelOcupado || MesaSeleccionada is not { } mesa || CuentaConSeleccion is not { } origen) return;

        Mensaje = "";
        MoverActual = new MoverConsumosViewModel(mesa.Id, mesa.Nombre, origen, Destinos(origen), _datoConsumo,
            avisar: MostrarMensaje,
            alTerminar: (mensaje, esError) => { MoverActual = null; return RecargarTrasPanelAsync(mensaje, esError); },
            alSalir: () => { MoverActual = null; Mensaje = ""; });
    }

    private void AbrirCancelar()
    {
        if (Ocupado || PanelOcupado || MesaSeleccionada is not { } mesa || CuentaConSeleccion is not { } cuenta) return;
        if (cuenta.Seleccionados is not [var consumo]) return;

        Mensaje = "";
        CancelarActual = new CancelarConsumoViewModel(mesa.Id, mesa.Nombre, cuenta, consumo, _datoConsumo, _datoUsuario,
            avisar: MostrarMensaje,
            alTerminar: (mensaje, esError) => { CancelarActual = null; return RecargarTrasPanelAsync(mensaje, esError); },
            alSalir: () => { CancelarActual = null; Mensaje = ""; });
        _ = CancelarActual.CargarAsync();
    }

    /// <summary>Mensajes de los paneles en la misma franja. Texto vacío = limpiar la franja.</summary>
    private void MostrarMensaje(string texto, bool esError)
    {
        if (texto.Length == 0) Mensaje = "";
        else if (esError) Error(texto);
        else Exito(texto);
    }

    // =====================================================================
    // Carga de datos
    // =====================================================================

    /// <summary>Vuelve a leer las mesas abiertas y selecciona la indicada (si sigue abierta).</summary>
    private async Task RecargarAsync(int? seleccionarId)
    {
        var mesas = await _datoMesa.ListarAbiertasAsync();

        _recargando = true;
        try
        {
            Mesas.Clear();
            foreach (var m in mesas) Mesas.Add(new MesaTarjetaViewModel(m));
            OnPropertyChanged(nameof(HayMesas));
            OnPropertyChanged(nameof(MostrarVacioMesas));
            OnPropertyChanged(nameof(TextoVacioDetalle));

            // Siempre se asigna un objeto nuevo, así se recargan las cuentas aunque sea la misma mesa
            var anterior = seleccionarId;
            MesaSeleccionada = anterior is null ? null : Mesas.FirstOrDefault(m => m.Id == anterior);
            if (MesaSeleccionada is null)
            {
                // Por si la selección ya era null y el setter no hizo nada: descartar cargas pendientes
                _versionCuentas++;
                CuentaConSeleccion = null;
                Cuentas.Clear();
                NombreCuentaAgregar = "";
            }
        }
        finally
        {
            _recargando = false;
        }
    }

    private async Task CargarCuentasAsync(MesaTarjetaViewModel? mesa)
    {
        var version = ++_versionCuentas;
        CuentaConSeleccion = null;
        Cuentas.Clear();
        if (mesa is null) return;

        try
        {
            var cuentas = await _datoCuenta.ListarPorMesaAsync(mesa.Id);
            var consumos = await _datoConsumo.ListarActivosPorMesaAsync(mesa.Id);
            var cancelados = await _datoConsumo.ListarCanceladosPorMesaAsync(mesa.Id);
            if (version != _versionCuentas) return;   // ya se eligió otra mesa

            var porCuenta = consumos.ToLookup(c => c.CuentaId);
            var canceladosPorCuenta = cancelados.ToLookup(c => c.CuentaId);
            foreach (var c in cuentas)
                Cuentas.Add(new CuentaViewModel(c, porCuenta[c.Id], AbrirCaptura, AbrirCobro, QuitarCuenta, AlCambiarSeleccion, canceladosPorCuenta[c.Id]));
        }
        catch (Exception ex)
        {
            Registro.Error($"Mesas: cargar cuentas de la mesa {mesa.Id}", ex);
            if (version == _versionCuentas)
                Error("No se pudieron cargar las cuentas. Revisa la conexión con la base de datos y pulsa «Recargar».");
        }
    }

    // =====================================================================
    // Apoyo
    // =====================================================================

    /// <summary>
    /// Ejecuta una acción mostrando los errores: las reglas del negocio con su mensaje,
    /// cualquier otro error con un mensaje genérico y el detalle en Registro.
    /// </summary>
    private async Task EjecutarAsync(string contexto, Func<Task> accion)
    {
        Ocupado = true;
        Mensaje = "";
        try
        {
            await accion();
        }
        catch (ReglaNegocioException ex)
        {
            Error(ex.Message);
            await RecargarSinMensajeAsync();   // la mesa pudo cambiar (por ejemplo, ya estaba cerrada)
        }
        catch (Exception ex)
        {
            Registro.Error("Mesas: " + contexto, ex);
            Error($"No se pudo {contexto}. Revisa la conexión con la base de datos e intenta de nuevo.");
        }
        finally
        {
            Ocupado = false;
        }
    }

    /// <summary>Recarga después de una regla rota; si falla, solo lo registra para no tapar el mensaje de la regla.</summary>
    private async Task RecargarSinMensajeAsync()
    {
        try { await RecargarAsync(MesaSeleccionada?.Id); }
        catch (Exception ex) { Registro.Error("Mesas: recargar tras regla de negocio", ex); }
    }

    private void Exito(string texto)
    {
        MensajeEsError = false;
        Mensaje = texto;
    }

    private void Error(string texto)
    {
        MensajeEsError = true;
        Mensaje = texto;
    }

    private void ActualizarComandos()
    {
        RecargarCommand.Notificar();
        MostrarAbrirMesaCommand.Notificar();
        AbrirMesaCommand.Notificar();
        AgregarCuentaCommand.Notificar();
        CerrarMesaCommand.Notificar();
        MoverConsumosCommand.Notificar();
        CancelarConsumoCommand.Notificar();
    }
}
