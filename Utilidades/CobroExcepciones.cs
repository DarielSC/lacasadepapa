namespace lacasadepapa.Utilidades;

/// <summary>
/// El total de la cuenta cambió mientras se cobraba (por ejemplo, se capturó otra comanda).
/// No se guardó nada: hay que mostrar el total nuevo y revisar los pagos.
/// </summary>
public sealed class TotalCambiadoException(string mensaje) : ReglaNegocioException(mensaje);

/// <summary>La cuenta o su mesa ya no están abiertas: no tiene caso seguir en la pantalla de cobro.</summary>
public sealed class CuentaNoCobrableException(string mensaje) : ReglaNegocioException(mensaje);
