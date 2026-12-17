namespace lacasadepapa.Modelos;

public class Producto
{
    public int Id { get; set; }                     // 0 = producto nuevo
    public string? CodigoBarras { get; set; }       // opcional; único si existe
    public string Nombre { get; set; } = "";
    public int CategoriaId { get; set; }
    public string CategoriaNombre { get; set; } = "";
    public decimal PrecioVenta { get; set; }
    public decimal Costo { get; set; }
    public bool Activo { get; set; } = true;
}
