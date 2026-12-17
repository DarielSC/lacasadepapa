namespace lacasadepapa.Modelos;

/// <summary>Consumo activo de una cuenta, tal como se muestra en el detalle de la mesa.</summary>
public class Consumo
{
    public int Id { get; set; }
    public int CuentaId { get; set; }
    public int ProductoId { get; set; }
    public string ProductoNombre { get; set; } = "";
    public int Cantidad { get; set; }

    /// <summary>Precio copiado del producto al capturar (no cambia si después cambia el precio del producto).</summary>
    public decimal PrecioUnitario { get; set; }

    public DateTime CreadoEn { get; set; }

    public decimal Subtotal => Cantidad * PrecioUnitario;
}

/// <summary>Un renglón de la comanda en curso que se manda a guardar.</summary>
/// <param name="PrecioEsperado">Precio que vio el cajero; si en la BD ya es otro, no se guarda.</param>
public sealed record RenglonComanda(int ProductoId, int Cantidad, decimal PrecioEsperado);

/// <summary>Lo guardado al confirmar una comanda: total de piezas y monto.</summary>
public sealed record ResultadoComanda(int Piezas, decimal Total);
