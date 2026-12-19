namespace lacasadepapa.Modelos;

/// <summary>Métodos de pago tal como se guardan en pagos.metodo y pagos.metodo_propina.</summary>
public static class MetodoPago
{
    public const string Efectivo = "efectivo";
    public const string Tarjeta = "tarjeta";               // terminal Clip, cobro manual
    public const string Transferencia = "transferencia";

    public static IReadOnlyList<string> Todos { get; } = [Efectivo, Tarjeta, Transferencia];

    /// <summary>Nombre para pantalla y bitácora.</summary>
    public static string Nombre(string metodo) => metodo switch
    {
        Efectivo => "Efectivo",
        Tarjeta => "Tarjeta (Clip)",
        Transferencia => "Transferencia",
        _ => metodo
    };
}

/// <summary>Parte de la cuenta que se paga con un método (sin propina).</summary>
public sealed record PagoCobro(string Metodo, decimal Monto);

/// <summary>Cobro completo de una cuenta, listo para guardar.</summary>
/// <param name="TotalEsperado">Total que vio el cajero; si en la BD ya es otro, no se guarda.</param>
/// <param name="MetodoPropina">Obligatorio si hay propina; puede ser un método distinto a los de los pagos.</param>
public sealed record SolicitudCobro(int CuentaId, decimal TotalEsperado, IReadOnlyList<PagoCobro> Pagos,
    decimal Propina, string? MetodoPropina);
