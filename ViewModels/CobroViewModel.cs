using lacasadepapa.Datos;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Cobro de una cuenta: un renglón por método, propina libre en un solo método y cambio del efectivo.
/// Todo vive en memoria hasta pulsar "Cobrar" y confirmar el desglose. "Pagó con" y el cambio no se guardan.
/// </summary>
public sealed class CobroViewModel : BaseViewModel
{
    private readonly DatoPago _datoPago;
    private readonly DatoConsumo _datoConsumo;
    private readonly IDialogos _dialogos;
    private readonly Action<string, bool> _avisar;          // (texto, esError); texto vacío = limpiar la franja
    private readonly Func<string, bool, Task> _alTerminar;  // (mensaje, esError): cerrar el cobro y recargar la mesa
    private readonly Action _alSalir;

    private IReadOnlyList<ConsumoViewModel> _consumos;
    private decimal _total;
    private string _propinaTexto = "";
    private string _pagoConTexto = "";
    private string? _metodoPropinaElegido;
    private bool _ocupado;

    public CobroViewModel(int mesaId, string mesaNombre, CuentaViewModel cuenta,
        DatoPago datoPago, DatoConsumo datoConsumo, IDialogos dialogos,
        Action<string, bool> avisar, Func<string, bool, Task> alTerminar, Action alSalir)
    {
        MesaId = mesaId;
        MesaNombre = mesaNombre;
        CuentaId = cuenta.Id;
        CuentaNombre = cuenta.Nombre;
        _consumos = cuenta.Consumos;
        _total = cuenta.Cuenta.Total;
        _datoPago = datoPago;
        _datoConsumo = datoConsumo;
        _dialogos = dialogos;
        _avisar = avisar;
        _alTerminar = alTerminar;
        _alSalir = alSalir;

        Pagos = MetodoPago.Todos.Select(m => new RenglonPagoViewModel(m, Actualizar, Llenar)).ToList();
        MetodosPropina = MetodoPago.Todos.Select(m => new OpcionPropinaViewModel(m, ElegirMetodoPropina)).ToList();
        CobrarCommand = new ComandoAsync(CobrarAsync, () => PuedeCobrar && !Ocupado);
        VolverCommand = new ComandoRelay(Volver, () => !Ocupado);
        Actualizar();
    }

    private static int ActorId => SesionUsuario.Actual?.Id ?? 0;

    // =====================================================================
    // Estado para la vista
    // =====================================================================

    public int MesaId { get; }
    public string MesaNombre { get; }
    public int CuentaId { get; }
    public string CuentaNombre { get; }

    public IReadOnlyList<ConsumoViewModel> Consumos
    {
        get => _consumos;
        private set => SetProperty(ref _consumos, value);
    }

    public IReadOnlyList<RenglonPagoViewModel> Pagos { get; }
    public IReadOnlyList<OpcionPropinaViewModel> MetodosPropina { get; }

    public string PropinaTexto
    {
        get => _propinaTexto;
        set { if (SetProperty(ref _propinaTexto, value ?? "")) Actualizar(); }
    }

    public string PagoConTexto
    {
        get => _pagoConTexto;
        set { if (SetProperty(ref _pagoConTexto, value ?? "")) Actualizar(); }
    }

    public bool Ocupado
    {
        get => _ocupado;
        private set
        {
            if (!SetProperty(ref _ocupado, value)) return;
            OnPropertyChanged(nameof(Editable));
            CobrarCommand.Notificar();
            VolverCommand.Notificar();
        }
    }

    /// <summary>Mientras se guarda no se cambian los montos.</summary>
    public bool Editable => !Ocupado;

    private RenglonPagoViewModel PagoDe(string metodo) => Pagos.First(p => p.Metodo == metodo);

    private bool PropinaValida => LectorMonto.Leer(PropinaTexto, true, out _);
    private bool PagoConValido => LectorMonto.Leer(PagoConTexto, true, out _);
    private decimal Propina => LectorMonto.Leer(PropinaTexto, true, out var m) ? m : 0;
    private decimal PagoCon => LectorMonto.Leer(PagoConTexto, true, out var m) ? m : 0;
    private bool EscribioPagoCon => PagoConTexto.Trim().Length > 0;

    /// <summary>El método elegido o, si no se ha elegido y toda la cuenta va en un solo método, ese mismo.</summary>
    private string? MetodoPropina
    {
        get
        {
            if (_metodoPropinaElegido is not null) return _metodoPropinaElegido;
            var usados = Pagos.Where(p => p.Monto > 0).ToList();
            return usados.Count == 1 ? usados[0].Metodo : null;
        }
    }

    private decimal PropinaEn(string metodo) => MetodoPropina == metodo ? Propina : 0;
    private decimal SumaPagos => Pagos.Sum(p => p.Monto);
    private decimal Pendiente => _total - SumaPagos;

    /// <summary>Lo que se recibe en billetes: monto en efectivo más la propina si va en efectivo.</summary>
    private decimal EfectivoARecibir => PagoDe(MetodoPago.Efectivo).Monto + PropinaEn(MetodoPago.Efectivo);

    private decimal Cambio => EscribioPagoCon ? Math.Max(0, PagoCon - EfectivoARecibir) : 0;

    public string TotalTexto => Formato.Dinero(_total);
    public string PropinaResumen => Formato.Dinero(Propina);
    public string TotalACobrarTexto => Formato.Dinero(_total + Propina);

    /// <summary>Incluye la propina cuando ya se sabe su método, para que cuadre con "Total a cobrar".</summary>
    public string PagadoTexto => Formato.Dinero(SumaPagos + (MetodoPropina is null ? 0 : Propina));

    public string PendienteEtiqueta => Pendiente < 0 ? "Sobra" : "Pendiente";
    public string PendienteTexto =>
        Formato.Dinero(Pendiente < 0 ? -Pendiente : Pendiente + (MetodoPropina is null ? Propina : 0));
    public bool PagosCuadran => _total > 0 && Pendiente == 0 && (Propina == 0 || MetodoPropina is not null);

    /// <summary>"Pagó con" solo aplica si se recibe efectivo.</summary>
    public bool HayEfectivo => EfectivoARecibir > 0;
    public string EfectivoTexto
    {
        get
        {
            var texto = $"Recibir en efectivo: {Formato.Dinero(EfectivoARecibir)}";
            var cuenta = PagoDe(MetodoPago.Efectivo).Monto;
            var propina = PropinaEn(MetodoPago.Efectivo);
            if (propina == 0) return texto;
            return cuenta == 0
                ? $"{texto} (solo propina)"
                : $"{texto} (cuenta {Formato.Dinero(cuenta)} + propina {Formato.Dinero(propina)})";
        }
    }

    public string CambioTexto => Formato.Dinero(Cambio);

    /// <summary>Por qué no se puede cobrar todavía. Vacío si ya se puede.</summary>
    public string Ayuda
    {
        get
        {
            if (_total <= 0) return "Esta cuenta está en $0.00: no hay nada que cobrar.";
            if (Pagos.FirstOrDefault(p => !p.EsValido) is { } malo) return $"Revisa el monto de {malo.Nombre}: usa un formato como 45 o 45.50.";
            if (!PropinaValida) return "Revisa la propina: usa un formato como 45 o 45.50.";
            if (Pendiente > 0) return $"Faltan {Formato.Dinero(Pendiente)} para completar la cuenta.";
            if (Pendiente < 0) return $"Los pagos se pasan por {Formato.Dinero(-Pendiente)}.";
            if (Propina > 0 && MetodoPropina is null) return "Elige con qué método se paga la propina.";
            if (HayEfectivo && !PagoConValido) return "Revisa «Pagó con»: usa un formato como 200 o 200.50.";
            if (HayEfectivo && EscribioPagoCon && PagoCon < EfectivoARecibir)
                return $"«Pagó con» no alcanza: faltan {Formato.Dinero(EfectivoARecibir - PagoCon)}.";
            return "";
        }
    }

    public bool HayAyuda => Ayuda.Length > 0;
    private bool PuedeCobrar => !HayAyuda;

    private bool HayMontos => Pagos.Any(p => p.MontoTexto.Trim().Length > 0)
                              || PropinaTexto.Trim().Length > 0 || EscribioPagoCon;

    // =====================================================================
    // Comandos
    // =====================================================================

    public ComandoAsync CobrarCommand { get; }
    public ComandoRelay VolverCommand { get; }

    /// <summary>
    /// Botón del renglón: "Resto" completa lo que falta; "Todo" pone la cuenta entera en ese método
    /// y vacía los demás (un solo clic también para cambiar de método).
    /// </summary>
    private void Llenar(RenglonPagoViewModel renglon)
    {
        var resto = _total - Pagos.Where(p => p != renglon).Sum(p => p.Monto);
        if (resto <= 0)
        {
            foreach (var otro in Pagos.Where(p => p != renglon)) otro.MontoTexto = "";
            resto = _total;
        }
        renglon.PonerMonto(resto);
    }

    private void ElegirMetodoPropina(string metodo)
    {
        _metodoPropinaElegido = metodo;
        Actualizar();
    }

    private void Actualizar()
    {
        foreach (var p in Pagos)
        {
            var otros = Pagos.Where(x => x != p).Sum(x => x.Monto);
            p.TextoBoton = otros > 0 && otros < _total ? "Resto" : "Todo";
            p.MedioTexto = TextoMedio(p);
        }
        foreach (var opcion in MetodosPropina) opcion.EsSeleccionada = opcion.Metodo == MetodoPropina;
        OnPropertyChanged("");   // todos los totales dependen de todos los campos
        CobrarCommand.Notificar();
    }

    private async Task CobrarAsync()
    {
        if (!PuedeCobrar || Ocupado) return;

        // Se arma antes de preguntar: lo que se confirma es exactamente lo que se guarda
        var propina = Propina;
        var solicitud = new SolicitudCobro(CuentaId, _total,
            Pagos.Where(p => p.Monto > 0).Select(p => new PagoCobro(p.Metodo, p.Monto)).ToList(),
            propina, propina > 0 ? MetodoPropina : null);
        if (!_dialogos.Confirmar(TextoConfirmacion())) return;

        var exito = TextoExito();
        string? cierreConError = null;
        var guardado = false;
        Ocupado = true;
        _avisar("", false);
        try
        {
            await _datoPago.CobrarAsync(solicitud, ActorId);
            guardado = true;
        }
        catch (TotalCambiadoException ex)
        {
            _avisar(ex.Message, true);
            await RecargarConsumosAsync();
        }
        catch (CuentaNoCobrableException ex)
        {
            cierreConError = ex.Message;
        }
        catch (ReglaNegocioException ex)
        {
            _avisar(ex.Message, true);
        }
        catch (Exception ex)
        {
            // Si la conexión se cortó justo al guardar, reintentar no cobra dos veces: la cuenta ya estaría pagada
            Registro.Error($"Cobro: cobrar la cuenta {CuentaId}", ex);
            _avisar("No se pudo guardar el cobro. Revisa la conexión con la base de datos e intenta de nuevo; los montos siguen en pantalla.", true);
        }
        finally
        {
            Ocupado = false;
        }

        if (guardado) await _alTerminar(exito, false);
        else if (cierreConError is not null) await _alTerminar(cierreConError, true);
    }

    /// <summary>Trae los consumos y el total actuales; los montos escritos se conservan para corregirlos.</summary>
    private async Task RecargarConsumosAsync()
    {
        try
        {
            var consumos = (await _datoConsumo.ListarActivosPorMesaAsync(MesaId)).Where(c => c.CuentaId == CuentaId).ToList();
            Consumos = consumos.Select(c => new ConsumoViewModel(c)).ToList();
            _total = consumos.Sum(c => c.Subtotal);
            Actualizar();
        }
        catch (Exception ex)
        {
            Registro.Error($"Cobro: recargar consumos de la cuenta {CuentaId}", ex);
            _avisar("El total de la cuenta cambió y no se pudo actualizar la pantalla. No se cobró nada: pulsa «Volver» y entra de nuevo.", true);
        }
    }

    // ---------- Textos ----------

    /// <summary>Lo que se recibe de verdad en ese medio (pago + propina). Vacío si no se recibe nada.</summary>
    private string TextoMedio(RenglonPagoViewModel p)
    {
        var recibir = p.Monto + PropinaEn(p.Metodo);
        if (recibir == 0) return "";
        var accion = p.Metodo switch
        {
            MetodoPago.Efectivo => "Recibir en efectivo",
            MetodoPago.Tarjeta => "Cobrar en terminal Clip",
            _ => $"{p.Nombre} a recibir"
        };
        return $"{accion}: {Formato.Dinero(recibir)}{NotaPropina(p)}";
    }

    private string NotaPropina(RenglonPagoViewModel p)
    {
        var propina = PropinaEn(p.Metodo);
        if (propina == 0) return "";
        return p.Monto == 0 ? " (solo propina)" : $" (incluye propina {Formato.Dinero(propina)})";
    }

    private string TextoConfirmacion()
    {
        var lineas = new List<string>
        {
            $"Mesa «{MesaNombre}» · cuenta «{CuentaNombre}»",
            "",
            $"Total de la cuenta: {TotalTexto}",
            $"Propina: {PropinaResumen}",
            $"Total a cobrar: {TotalACobrarTexto}",
            ""
        };
        foreach (var p in Pagos)
        {
            var recibir = p.Monto + PropinaEn(p.Metodo);
            if (recibir == 0) continue;
            var monto = Formato.Dinero(recibir);
            lineas.Add(p.Metodo switch
            {
                MetodoPago.Efectivo => $"Efectivo: recibir {monto}",
                MetodoPago.Tarjeta => $"Clip: cobrar {monto} en la terminal",
                _ => $"{p.Nombre}: verificar {monto}"
            } + NotaPropina(p));
        }
        if (HayEfectivo)
            lineas.Add(EscribioPagoCon
                ? $"Pagó con {Formato.Dinero(PagoCon)} · Cambio: {CambioTexto}"
                : "Pagó con el efectivo exacto · Cambio: $0.00");

        lineas.Add("");
        lineas.Add("El cobro no se puede deshacer.");
        lineas.Add("");

        var transferencia = PagoDe(MetodoPago.Transferencia).Monto + PropinaEn(MetodoPago.Transferencia);
        lineas.Add(transferencia > 0
            ? $"¿Ya verificaste que llegó la transferencia de {Formato.Dinero(transferencia)}?\n(Sí = cobrar la cuenta)"
            : "¿Cobrar la cuenta?");
        return string.Join("\n", lineas);
    }

    private string TextoExito()
    {
        var usados = Pagos.Where(p => p.Monto > 0).ToList();
        var metodos = usados.Count == 1
            ? usados[0].Nombre
            : string.Join(" + ", usados.Select(p => $"{p.Nombre} {Formato.Dinero(p.Monto)}"));
        var propina = "";
        if (Propina > 0)
        {
            propina = $" + {Formato.Dinero(Propina)} propina";
            if (usados.Count > 1 || usados[0].Metodo != MetodoPropina) propina += $" en {MetodoPago.Nombre(MetodoPropina!)}";
        }
        return $"Cuenta «{CuentaNombre}» pagada: {TotalTexto}{propina} · {metodos}" +
               (Cambio > 0 ? $", cambio {CambioTexto}" : "") + ".";
    }

    // ---------- Salir ----------

    private void Volver()
    {
        if (PuedeDescartar()) _alSalir();
    }

    /// <summary>Antes de salir del cobro: si hay montos escritos, pregunta si se descartan. True si se puede salir.</summary>
    public bool PuedeDescartar()
    {
        if (Ocupado)
        {
            _avisar("Espera a que se guarde el cobro.", true);
            return false;
        }
        if (!HayMontos) return true;
        return _dialogos.Confirmar(
            $"La cuenta «{CuentaNombre}» de la mesa «{MesaNombre}» tiene un cobro sin terminar.\n\nNo se ha guardado nada. ¿Descartar los montos escritos?");
    }
}

/// <summary>Renglón de un método de pago: monto y botón "Todo"/"Resto".</summary>
public sealed class RenglonPagoViewModel : BaseViewModel
{
    private readonly Action _alCambiar;
    private string _montoTexto = "";
    private string _textoBoton = "Todo";
    private string _medioTexto = "";

    public RenglonPagoViewModel(string metodo, Action alCambiar, Action<RenglonPagoViewModel> llenar)
    {
        Metodo = metodo;
        _alCambiar = alCambiar;
        LlenarCommand = new ComandoRelay(() => llenar(this));
    }

    public string Metodo { get; }
    public string Nombre => MetodoPago.Nombre(Metodo);
    public ComandoRelay LlenarCommand { get; }

    public string MontoTexto
    {
        get => _montoTexto;
        set { if (SetProperty(ref _montoTexto, value ?? "")) _alCambiar(); }
    }

    public string TextoBoton
    {
        get => _textoBoton;
        set => SetProperty(ref _textoBoton, value);
    }

    /// <summary>Cuánto se cobra realmente en este medio, con la propina si va por aquí.</summary>
    public string MedioTexto
    {
        get => _medioTexto;
        set { if (SetProperty(ref _medioTexto, value)) OnPropertyChanged(nameof(HayMedio)); }
    }

    public bool HayMedio => MedioTexto.Length > 0;

    public bool EsValido => LectorMonto.Leer(MontoTexto, true, out _);
    public decimal Monto => LectorMonto.Leer(MontoTexto, true, out var m) ? m : 0;

    public void PonerMonto(decimal monto)
        => MontoTexto = monto.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Botón para elegir el método de la propina (usa el estilo PestanaCategoria).</summary>
public sealed class OpcionPropinaViewModel : BaseViewModel
{
    private bool _esSeleccionada;

    public OpcionPropinaViewModel(string metodo, Action<string> elegir)
    {
        Metodo = metodo;
        SeleccionarCommand = new ComandoRelay(() => elegir(metodo));
    }

    public string Metodo { get; }
    public string Nombre => MetodoPago.Nombre(Metodo);
    public ComandoRelay SeleccionarCommand { get; }

    public bool EsSeleccionada
    {
        get => _esSeleccionada;
        set => SetProperty(ref _esSeleccionada, value);
    }
}
