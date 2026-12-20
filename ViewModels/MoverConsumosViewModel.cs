using lacasadepapa.Datos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.ViewModels;

/// <summary>
/// Mover consumos de una cuenta abierta a otra cuenta abierta de la misma mesa. Se elige el destino y, en los
/// renglones de más de una pieza, cuántas se mueven. Nada se guarda hasta pulsar "Mover".
/// </summary>
public sealed class MoverConsumosViewModel : BaseViewModel
{
    private readonly DatoConsumo _datoConsumo;
    private readonly Action<string, bool> _avisar;          // (texto, esError); texto vacío = limpiar la franja
    private readonly Func<string, bool, Task> _alTerminar;  // (mensaje, esError): cerrar el panel y recargar la mesa
    private OpcionViewModel? _destino;
    private bool _ocupado;

    public MoverConsumosViewModel(int mesaId, string mesaNombre, CuentaViewModel origen,
        IEnumerable<CuentaViewModel> destinos, DatoConsumo datoConsumo,
        Action<string, bool> avisar, Func<string, bool, Task> alTerminar, Action alSalir)
    {
        MesaId = mesaId;
        MesaNombre = mesaNombre;
        CuentaId = origen.Id;
        CuentaNombre = origen.Nombre;
        _datoConsumo = datoConsumo;
        _avisar = avisar;
        _alTerminar = alTerminar;

        Lineas = origen.Seleccionados.Select(c => new LineaCantidadViewModel(c.Consumo, Actualizar)).ToList();
        Destinos = destinos.Select(d => new OpcionViewModel(d.Id, d.Nombre, ElegirDestino)).ToList();
        MoverCommand = new ComandoAsync(MoverAsync, () => _destino is not null && !Ocupado);
        VolverCommand = new ComandoRelay(alSalir, () => !Ocupado);
        if (Destinos.Count == 1) ElegirDestino(Destinos[0]);
    }

    public int MesaId { get; }
    public string MesaNombre { get; }
    public int CuentaId { get; }
    public string CuentaNombre { get; }
    public IReadOnlyList<LineaCantidadViewModel> Lineas { get; }
    public IReadOnlyList<OpcionViewModel> Destinos { get; }

    public ComandoAsync MoverCommand { get; }
    public ComandoRelay VolverCommand { get; }

    private int Piezas => Lineas.Sum(l => l.Cantidad);
    private decimal Total => Lineas.Sum(l => l.Subtotal);

    public string ResumenTexto => $"{Formato.Piezas(Piezas)} · {Formato.Dinero(Total)}";
    public string BotonTexto => _destino is null ? "Elige la cuenta destino" : $"Mover a «{_destino.Nombre}»";

    public bool Ocupado
    {
        get => _ocupado;
        private set
        {
            if (!SetProperty(ref _ocupado, value)) return;
            OnPropertyChanged(nameof(Editable));
            MoverCommand.Notificar();
            VolverCommand.Notificar();
        }
    }

    public bool Editable => !Ocupado;

    private void ElegirDestino(OpcionViewModel destino)
    {
        _destino = destino;
        foreach (var d in Destinos) d.EsSeleccionada = d == destino;
        Actualizar();
        MoverCommand.Notificar();
    }

    private void Actualizar()
    {
        OnPropertyChanged(nameof(ResumenTexto));
        OnPropertyChanged(nameof(BotonTexto));
    }

    private async Task MoverAsync()
    {
        if (_destino is not { } destino || Ocupado) return;

        var exito = $"{(Piezas == 1 ? "Se movió" : "Se movieron")} {Formato.Piezas(Piezas)} ({Formato.Dinero(Total)}) " +
                    $"de «{CuentaNombre}» a «{destino.Nombre}».";
        string? cierreConError = null;
        var guardado = false;
        Ocupado = true;
        _avisar("", false);
        try
        {
            await _datoConsumo.MoverAsync(CuentaId, destino.Id, Lineas.Select(l => l.ARenglon()).ToList(),
                SesionUsuario.Actual?.Id ?? 0);
            guardado = true;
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
            Registro.Error($"Mover consumos de la cuenta {CuentaId} a la {destino.Id}", ex);
            _avisar("No se pudieron mover los consumos. Revisa la conexión con la base de datos e intenta de nuevo.", true);
        }
        finally
        {
            Ocupado = false;
        }

        if (guardado) await _alTerminar(exito, false);
        else if (cierreConError is not null) await _alTerminar(cierreConError, true);
    }
}
