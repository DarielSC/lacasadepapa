namespace lacasadepapa.Utilidades;

/// <summary>
/// Regla de negocio al confirmar una comanda: el precio de uno o más productos cambió
/// desde que se agregaron. No se guardó nada; trae los precios nuevos para actualizar la comanda.
/// </summary>
public sealed class PreciosCambiadosException : ReglaNegocioException
{
    public PreciosCambiadosException(string mensaje, IReadOnlyDictionary<int, decimal> preciosNuevos)
        : base(mensaje) => PreciosNuevos = preciosNuevos;

    /// <summary>Id del producto → precio de venta actual.</summary>
    public IReadOnlyDictionary<int, decimal> PreciosNuevos { get; }
}
