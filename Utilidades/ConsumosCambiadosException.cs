namespace lacasadepapa.Utilidades;

/// <summary>
/// La mesa, la cuenta o el consumo cambió desde que se mostró en pantalla (pagada, movido, cancelado u otra cantidad).
/// No se guardó nada: hay que cerrar el panel y recargar la mesa.
/// </summary>
public sealed class ConsumosCambiadosException(string mensaje) : ReglaNegocioException(mensaje);
