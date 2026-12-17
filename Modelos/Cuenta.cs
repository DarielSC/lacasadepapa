namespace lacasadepapa.Modelos;

/// <summary>Cuenta de una mesa. Estado: abierta, cerrada (pagada) o cancelada.</summary>
public class Cuenta
{
    public int Id { get; set; }
    public int MesaId { get; set; }
    public string Nombre { get; set; } = "";
    public string Estado { get; set; } = "abierta";
    public DateTime AbiertaEn { get; set; }

    /// <summary>Suma de consumos activos (cantidad × precio copiado al capturar).</summary>
    public decimal Total { get; set; }

    public bool EstaAbierta => Estado == "abierta";
}
