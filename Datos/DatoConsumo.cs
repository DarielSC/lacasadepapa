using System.Globalization;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;

namespace lacasadepapa.Datos;

/// <summary>
/// Consumos de las cuentas: listar los activos y confirmar una comanda.
/// Los consumos copian precio y costo del producto al guardarse. Ya confirmado, un consumo no se modifica:
/// corregirlo es cancelarlo (con motivo y PIN del dueño), que llega en el paso siguiente.
/// </summary>
public class DatoConsumo
{
    /// <summary>Tope por renglón: evita que un error de dedo capture 1000 cervezas.</summary>
    public const int CantidadMaxima = 999;

    private readonly DatabaseHelper _db;

    public DatoConsumo(DatabaseHelper db) => _db = db;

    /// <summary>Consumos activos de las cuentas no canceladas de la mesa, en orden de captura.</summary>
    public async Task<List<Consumo>> ListarActivosPorMesaAsync(int mesaId)
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Consumo>(@"
            SELECT co.id, co.cuenta_id, co.producto_id, p.nombre AS producto_nombre,
                   co.cantidad, co.precio_unitario, co.creado_en
              FROM consumos co
              JOIN cuentas c   ON c.id = co.cuenta_id
              JOIN productos p ON p.id = co.producto_id
             WHERE c.mesa_id = @mesaId AND c.estado <> 'cancelada' AND co.estado = 'activo'
             ORDER BY co.creado_en, co.id", new { mesaId });
        return filas.ToList();
    }

    private sealed class CuentaYMesa
    {
        public string Nombre { get; set; } = "";
        public string Estado { get; set; } = "";
    }

    private sealed class ProductoActual
    {
        public int Id { get; set; }
        public string Nombre { get; set; } = "";
        public decimal PrecioVenta { get; set; }
        public decimal Costo { get; set; }
        public bool Activo { get; set; }
    }

    /// <summary>
    /// Guarda la comanda en una sola transacción: un consumo por renglón con el precio y costo actuales del producto,
    /// y la bitácora "capturar_consumos". La cuenta y su mesa tienen que seguir abiertas.
    /// Si un producto ya no está activo, o si su precio cambió, no se guarda nada.
    /// </summary>
    public async Task<ResultadoComanda> ConfirmarComandaAsync(int cuentaId, IReadOnlyList<RenglonComanda> renglones, int actorId)
    {
        if (renglones.Count == 0)
            throw new ReglaNegocioException("La comanda está vacía.");
        if (renglones.Any(r => r.Cantidad <= 0 || r.Cantidad > CantidadMaxima))
            throw new ReglaNegocioException($"Las cantidades deben ser de 1 a {CantidadMaxima}.");
        if (renglones.Select(r => r.ProductoId).Distinct().Count() != renglones.Count)
            throw new ReglaNegocioException("La comanda tiene un producto repetido. Descártala y vuelve a capturarla.");

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        // Mismo orden de bloqueo que cerrar mesa (primero la mesa, luego la cuenta): no hay abrazo mortal
        var mesaId = await conn.ExecuteScalarAsync<int?>(
            "SELECT mesa_id FROM cuentas WHERE id = @cuentaId", new { cuentaId }, tx);
        if (mesaId is null)
            throw new ReglaNegocioException("Esa cuenta ya no existe.");

        var mesa = await conn.QueryFirstAsync<CuentaYMesa>(
            "SELECT nombre, estado FROM mesas WHERE id = @mesaId FOR UPDATE", new { mesaId }, tx);
        if (mesa.Estado != "abierta")
            throw new ReglaNegocioException($"La mesa «{mesa.Nombre}» ya está cerrada. No se le pueden capturar consumos.");

        var cuenta = await conn.QueryFirstAsync<CuentaYMesa>(
            "SELECT nombre, estado FROM cuentas WHERE id = @cuentaId FOR UPDATE", new { cuentaId }, tx);
        if (cuenta.Estado != "abierta")
            throw new ReglaNegocioException(cuenta.Estado == "cerrada"
                ? $"La cuenta «{cuenta.Nombre}» ya está pagada. No se le pueden capturar consumos."
                : $"La cuenta «{cuenta.Nombre}» está cancelada. No se le pueden capturar consumos.");

        // FOR SHARE: nadie cambia el precio mientras se copia
        var ids = renglones.Select(r => r.ProductoId).ToList();
        var productos = (await conn.QueryAsync<ProductoActual>(
                "SELECT id, nombre, precio_venta, costo, activo FROM productos WHERE id IN @ids FOR SHARE",
                new { ids }, tx))
            .ToDictionary(p => p.Id);

        var inactivos = renglones
            .Where(r => !productos.TryGetValue(r.ProductoId, out var p) || !p.Activo)
            .Select(r => productos.TryGetValue(r.ProductoId, out var p) ? $"«{p.Nombre}»" : $"(producto {r.ProductoId})")
            .ToList();
        if (inactivos.Count > 0)
            throw new ReglaNegocioException(inactivos.Count == 1
                ? $"El producto {inactivos[0]} ya no está activo. Quítalo de la comanda con «−» y vuelve a confirmar."
                : $"Ya no están activos: {string.Join(", ", inactivos)}. Quítalos de la comanda con «−» y vuelve a confirmar.");

        var cambiados = renglones.Where(r => productos[r.ProductoId].PrecioVenta != r.PrecioEsperado).ToList();
        if (cambiados.Count > 0)
        {
            var detalle = string.Join(", ", cambiados.Select(r =>
                $"«{productos[r.ProductoId].Nombre}» {Dinero(r.PrecioEsperado)} → {Dinero(productos[r.ProductoId].PrecioVenta)}"));
            throw new PreciosCambiadosException(
                $"Cambió el precio de {detalle}. No se guardó nada: la comanda ya muestra el precio nuevo. Revisa el total y vuelve a confirmar.",
                cambiados.ToDictionary(r => r.ProductoId, r => productos[r.ProductoId].PrecioVenta));
        }

        foreach (var r in renglones)
        {
            var p = productos[r.ProductoId];
            await conn.ExecuteAsync(@"
                INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id)
                VALUES (@cuentaId, @productoId, @cantidad, @precio, @costo, @actorId)",
                new { cuentaId, productoId = p.Id, cantidad = r.Cantidad, precio = p.PrecioVenta, costo = p.Costo, actorId }, tx);
        }

        var piezas = renglones.Sum(r => r.Cantidad);
        var total = renglones.Sum(r => r.Cantidad * productos[r.ProductoId].PrecioVenta);
        await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "capturar_consumos", "cuentas", cuentaId,
            $"Mesa «{mesa.Nombre}» · cuenta «{cuenta.Nombre}»: " +
            string.Join(", ", renglones.Select(r => $"{r.Cantidad}× {productos[r.ProductoId].Nombre}")) +
            $" · total {Dinero(total)}");

        await tx.CommitAsync();
        return new ResultadoComanda(piezas, total);
    }

    private static string Dinero(decimal monto) => "$" + monto.ToString("0.00", CultureInfo.InvariantCulture);
}
