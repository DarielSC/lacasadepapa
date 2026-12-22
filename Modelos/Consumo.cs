namespace lacasadepapa.Modelos;

/// <summary>Consumo de una cuenta (activo o cancelado), tal como se muestra en el detalle de la mesa.</summary>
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

    /// <summary>Solo en los cancelados.</summary>
    public string? MotivoCancelacion { get; set; }

    public decimal Subtotal => Cantidad * PrecioUnitario;
}

/// <summary>Un renglón de la comanda en curso que se manda a guardar.</summary>
/// <param name="PrecioEsperado">Precio que vio el cajero; si en la BD ya es otro, no se guarda.</param>
public sealed record RenglonComanda(int ProductoId, int Cantidad, decimal PrecioEsperado);

/// <summary>Lo guardado al confirmar una comanda: total de piezas y monto.</summary>
public sealed record ResultadoComanda(int Piezas, decimal Total);

/// <summary>Piezas de un consumo ya confirmado que se mueven o se cancelan.</summary>
/// <param name="CantidadEsperada">Cantidad que tenía el renglón en pantalla; si en la BD ya es otra, no se guarda.</param>
/// <param name="Cantidad">Cuántas mover o cancelar (0 a CantidadEsperada). Si son menos, se divide el renglón;
/// 0 = es del mismo grupo en pantalla pero no se toca: solo se comprueba que no haya cambiado.</param>
public sealed record RenglonConsumo(int ConsumoId, int CantidadEsperada, int Cantidad);
