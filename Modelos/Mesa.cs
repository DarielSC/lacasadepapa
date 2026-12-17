namespace lacasadepapa.Modelos;

/// <summary>Mesa abierta tal como se muestra en la lista (con número de cuentas y total).</summary>
public class Mesa
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public DateTime AbiertaEn { get; set; }

    /// <summary>Cuentas no canceladas (abiertas y ya pagadas).</summary>
    public int NumeroCuentas { get; set; }

    /// <summary>Suma de consumos activos de las cuentas no canceladas: no baja al cobrar una cuenta.</summary>
    public decimal Total { get; set; }
}
