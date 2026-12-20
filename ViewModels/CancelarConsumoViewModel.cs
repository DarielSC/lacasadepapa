using lacasadepapa.Datos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Cancelar un consumo (o parte de sus piezas) de una cuenta abierta: motivo obligatorio y PIN de un dueño activo,
/// aunque quien esté en sesión sea dueño. El PIN es la confirmación; solo vive en memoria mientras se valida.
/// </summary>
public sealed class CancelarConsumoViewModel : BaseViewModel
{
    private const int MotivoOtro = -1;
    private static readonly string[] MotivosRapidos = ["Error de captura", "El cliente no lo quiso", "Producto agotado"];

    private readonly DatoConsumo _datoConsumo;
    private readonly DatoUsuario _datoUsuario;
    private readonly Action<string, bool> _avisar;          // (texto, esError); texto vacío = limpiar la franja
    private readonly Func<string, bool, Task> _alTerminar;  // (mensaje, esError): cerrar el panel y recargar la mesa

    private IReadOnlyList<OpcionViewModel> _duenos = [];
    private OpcionViewModel? _motivo;
    private OpcionViewModel? _dueno;
    private string _motivoTexto = "";
    private string _pin = "";
    private bool _ocupado;

    public CancelarConsumoViewModel(int mesaId, string mesaNombre, CuentaViewModel cuenta, ConsumoViewModel consumo,
        DatoConsumo datoConsumo, DatoUsuario datoUsuario,
        Action<string, bool> avisar, Func<string, bool, Task> alTerminar, Action alSalir)
    {
        MesaId = mesaId;
        MesaNombre = mesaNombre;
        CuentaId = cuenta.Id;
        CuentaNombre = cuenta.Nombre;
        _datoConsumo = datoConsumo;
        _datoUsuario = datoUsuario;
        _avisar = avisar;
        _alTerminar = alTerminar;

        Linea = new LineaCantidadViewModel(consumo.Consumo, Actualizar);
        Motivos = MotivosRapidos.Select((m, i) => new OpcionViewModel(i, m, ElegirMotivo))
            .Append(new OpcionViewModel(MotivoOtro, "Otro", ElegirMotivo)).ToList();
        CancelarCommand = new ComandoAsync(CancelarAsync, () => !HayAyuda && !Ocupado);
        VolverCommand = new ComandoRelay(alSalir, () => !Ocupado);
    }

    /// <summary>El PIN se escribe en un PasswordBox, que no se puede enlazar: la vista lo borra cuando se le avisa.</summary>
    public event Action? PinBorrado;

    public int MesaId { get; }
    public string MesaNombre { get; }
    public int CuentaId { get; }
    public string CuentaNombre { get; }
    public LineaCantidadViewModel Linea { get; }
    public IReadOnlyList<OpcionViewModel> Motivos { get; }

    public IReadOnlyList<OpcionViewModel> Duenos
    {
        get => _duenos;
        private set { if (SetProperty(ref _duenos, value)) OnPropertyChanged(nameof(HayVariosDuenos)); }
    }

    public bool HayVariosDuenos => Duenos.Count > 1;
    public string PinEtiqueta => _dueno is null ? "PIN del dueño" : $"PIN del dueño ({_dueno.Nombre})";

    public bool EsOtroMotivo => _motivo?.Id == MotivoOtro;

    public string MotivoTexto
    {
        get => _motivoTexto;
        set { if (SetProperty(ref _motivoTexto, value ?? "")) Actualizar(); }
    }

    /// <summary>Lo pone la vista conforme se escribe. Nunca se guarda ni se registra.</summary>
    public string Pin
    {
        private get => _pin;
        set
        {
            if (_pin == value) return;
            _pin = value;
            Actualizar();
        }
    }

    private string MotivoFinal => _motivo is null ? "" : EsOtroMotivo ? MotivoTexto.Trim() : _motivo.Nombre;

    public string BotonTexto => $"Cancelar {Formato.Piezas(Linea.Cantidad)} · {Linea.SubtotalTexto}";

    /// <summary>Qué falta para poder cancelar. Vacío si ya se puede.</summary>
    public string Ayuda
    {
        get
        {
            if (_motivo is null) return "Elige el motivo.";
            if (MotivoFinal.Length == 0) return "Escribe el motivo.";
            if (_dueno is null) return "Elige qué dueño autoriza.";
            return _pin.Length == 0 ? "Falta el PIN del dueño." : "";
        }
    }

    public bool HayAyuda => Ayuda.Length > 0;

    public bool Ocupado
    {
        get => _ocupado;
        private set
        {
            if (!SetProperty(ref _ocupado, value)) return;
            OnPropertyChanged(nameof(Editable));
            CancelarCommand.Notificar();
            VolverCommand.Notificar();
        }
    }

    public bool Editable => !Ocupado;

    public ComandoAsync CancelarCommand { get; }
    public ComandoRelay VolverCommand { get; }

    /// <summary>Trae los dueños activos. Si solo hay uno, o el dueño es quien está en sesión, queda elegido.</summary>
    public async Task CargarAsync()
    {
        try
        {
            var duenos = await _datoUsuario.ListarDuenosActivosAsync();
            Duenos = duenos.Select(d => new OpcionViewModel(d.Id, d.Nombre, ElegirDueno)).ToList();
            var inicial = Duenos.FirstOrDefault(d => d.Id == SesionUsuario.Actual?.Id)
                          ?? (Duenos.Count == 1 ? Duenos[0] : null);
            if (inicial is not null) ElegirDueno(inicial);
        }
        catch (Exception ex)
        {
            Registro.Error("Cancelar consumo: cargar dueños", ex);
            _avisar("No se pudo cargar quién autoriza. Revisa la conexión con la base de datos, pulsa «Volver» y entra de nuevo.", true);
        }
    }

    private void ElegirMotivo(OpcionViewModel motivo)
    {
        _motivo = motivo;
        foreach (var m in Motivos) m.EsSeleccionada = m == motivo;
        Actualizar();
    }

    private void ElegirDueno(OpcionViewModel dueno)
    {
        // Un PIN escrito para otro dueño no debe contarle como intento fallido a este
        if (_dueno is not null && _dueno != dueno) BorrarPin();
        _dueno = dueno;
        foreach (var d in Duenos) d.EsSeleccionada = d == dueno;
        Actualizar();
    }

    private void Actualizar()
    {
        OnPropertyChanged(nameof(BotonTexto));
        OnPropertyChanged(nameof(EsOtroMotivo));
        OnPropertyChanged(nameof(PinEtiqueta));
        OnPropertyChanged(nameof(Ayuda));
        OnPropertyChanged(nameof(HayAyuda));
        CancelarCommand.Notificar();
    }

    private void BorrarPin()
    {
        Pin = "";
        PinBorrado?.Invoke();
    }

    private async Task CancelarAsync()
    {
        if (HayAyuda || Ocupado || _dueno is not { } dueno) return;

        var pin = _pin;
        var motivo = MotivoFinal;
        var exito = $"{(Linea.Cantidad == 1 ? "Cancelado" : "Cancelados")}: {Linea.Cantidad}× {Linea.Nombre} " +
                    $"({Linea.SubtotalTexto}) de «{CuentaNombre}». Motivo: {motivo}.";
        string? cierreConError = null;
        var guardado = false;
        Ocupado = true;
        _avisar("", false);
        try
        {
            // Aparte de la cancelación: un intento fallido se cuenta aunque no se cancele nada
            var resultado = await _datoUsuario.ValidarPinDuenoAsync(dueno.Id, pin);
            if (resultado.Exito)
            {
                await _datoConsumo.CancelarAsync(CuentaId, Linea.ARenglon(), motivo, dueno.Id, SesionUsuario.Actual?.Id ?? 0);
                guardado = true;
            }
            else
            {
                _avisar(resultado.Mensaje, true);
            }
        }
        catch (ConsumosCambiadosException ex)
        {
            cierreConError = ex.Message;
        }
        catch (ReglaNegocioException ex)
        {
            _avisar(ex.Message, true);
        }
        catch (Exception ex)
        {
            Registro.Error($"Cancelar consumo de la cuenta {CuentaId}", ex);
            _avisar("No se pudo cancelar el consumo. Revisa la conexión con la base de datos e intenta de nuevo.", true);
        }
        finally
        {
            Ocupado = false;
            BorrarPin();
        }

        if (guardado) await _alTerminar(exito, false);
        else if (cierreConError is not null) await _alTerminar(cierreConError, true);
    }
}
