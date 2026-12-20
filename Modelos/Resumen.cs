namespace lacasadepapa.Modelos;

/// <summary>Resumen de un día de operación. Lo vendido cuenta por la hora del cobro, no la de captura.</summary>
public sealed class ResumenDia
{
    public DateOnly Dia { get; init; }
    public DateOnly DiaActual { get; init; }
    public DateTime Desde { get; init; }
    public DateTime Hasta { get; init; }
    public bool EsHoy => Dia == DiaActual;

    /// <summary>False si hora_corte_dia falta o está mal escrita (se usó 23:00).</summary>
    public bool CorteValido { get; init; }

    public int CuentasCobradas { get; init; }

    /// <summary>Uno por método (efectivo, tarjeta, transferencia), aunque esté en cero.</summary>
    public IReadOnlyList<TotalMetodo> Metodos { get; init; } = [];

    public decimal Vendido => Metodos.Sum(m => m.Cobrado);
    public decimal Propinas => Metodos.Sum(m => m.Propina);
    public decimal TicketPromedio => CuentasCobradas == 0 ? 0 : decimal.Round(Vendido / CuentasCobradas, 2);

    /// <summary>Efectivo cobrado + propinas en efectivo. Informativo: el conteo de caja es Fase 2.</summary>
    public decimal EfectivoEnCaja => Metodos.Where(m => m.Metodo == MetodoPago.Efectivo).Sum(m => m.Cobrado + m.Propina);

    public IReadOnlyList<ProductoVendido> Productos { get; init; } = [];
    public decimal VentaProductos => Productos.Sum(p => p.Monto);
    public decimal Ganancia => Productos.Sum(p => p.Monto - p.Costo);
    public IReadOnlyList<ProductoVendido> SinCosto => Productos.Where(p => p.PiezasSinCosto > 0).ToList();

    public IReadOnlyList<CancelacionDia> Cancelaciones { get; init; } = [];
    public decimal TotalCancelado => Cancelaciones.Sum(c => c.Monto);

    /// <summary>Solo en el día actual: lo que sigue abierto al momento de consultar.</summary>
    public PendientesAhora? Pendientes { get; init; }
}

public sealed record TotalMetodo(string Metodo, decimal Cobrado, decimal Propina);

/// <summary>Consumos activos de las cuentas cobradas en el día, agrupados por producto.</summary>
public sealed class ProductoVendido
{
    public string Nombre { get; set; } = "";
    public string Categoria { get; set; } = "";
    public int Cantidad { get; set; }
    public decimal Monto { get; set; }      // cantidad × precio copiado al capturar
    public decimal Costo { get; set; }      // cantidad × costo copiado al capturar
    public int PiezasSinCosto { get; set; }
}

public sealed class CancelacionDia
{
    public DateTime CanceladoEn { get; set; }
    public string Mesa { get; set; } = "";
    public string Cuenta { get; set; } = "";
    public string Producto { get; set; } = "";
    public int Cantidad { get; set; }
    public decimal Monto { get; set; }
    public string? Pidio { get; set; }      // de la bitácora "cancelar_consumo"
    public string Autorizo { get; set; } = "";
    public string Motivo { get; set; } = "";
}

public sealed record PendientesAhora(int MesasAbiertas, int CuentasPorCobrar, decimal MontoPorCobrar);
