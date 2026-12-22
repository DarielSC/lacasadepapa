using System.Globalization;
using Dapper;
using lacasadepapa.Modelos;
using lacasadepapa.Utilidades;
using MySqlConnector;

namespace lacasadepapa.Datos;

/// <summary>
/// Consumos de las cuentas: listar, confirmar una comanda, mover entre cuentas de la misma mesa y cancelar.
/// Los consumos copian precio y costo del producto al guardarse. Nunca se borran: cancelar cambia el estado y
/// exige motivo y la autorización de un dueño.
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

    /// <summary>Consumos cancelados de las cuentas no canceladas de la mesa. Solo para mostrarlos: no suman.</summary>
    public async Task<List<Consumo>> ListarCanceladosPorMesaAsync(int mesaId)
    {
        await using var conn = _db.ObtenerConexion();
        var filas = await conn.QueryAsync<Consumo>(@"
            SELECT co.id, co.cuenta_id, co.producto_id, p.nombre AS producto_nombre,
                   co.cantidad, co.precio_unitario, co.creado_en, co.motivo_cancelacion
              FROM consumos co
              JOIN cuentas c   ON c.id = co.cuenta_id
              JOIN productos p ON p.id = co.producto_id
             WHERE c.mesa_id = @mesaId AND c.estado <> 'cancelada' AND co.estado = 'cancelado'
             ORDER BY co.cancelado_en, co.id", new { mesaId });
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

    // =====================================================================
    // Corregir consumos ya confirmados
    // =====================================================================

    /// <summary>Fila bloqueada de un consumo que se va a mover o cancelar.</summary>
    private sealed class ConsumoActual
    {
        public int Id { get; set; }
        public int CuentaId { get; set; }
        public int ProductoId { get; set; }
        public string ProductoNombre { get; set; } = "";
        public int Cantidad { get; set; }
        public decimal PrecioUnitario { get; set; }
        public string Estado { get; set; } = "";
    }

    /// <summary>
    /// Mueve consumos a otra cuenta abierta de la misma mesa, en una sola transacción con la bitácora "mover_consumos".
    /// Si se mueven menos piezas de las que tiene el renglón, se divide: el original se queda con el resto y el nuevo
    /// conserva precio, costo, hora y quién capturó. Si algo cambió desde que se mostró, no se guarda nada.
    /// Los renglones con Cantidad 0 son del mismo grupo en pantalla: solo se comprueba que no hayan cambiado.
    /// </summary>
    public async Task MoverAsync(int origenId, int destinoId, IReadOnlyList<RenglonConsumo> renglones, int actorId)
    {
        if (origenId == destinoId)
            throw new ReglaNegocioException("Elige una cuenta distinta a la de origen.");
        ValidarRenglones(renglones);

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        var (mesa, cuentas) = await BloquearAbiertasAsync(conn, tx, [origenId, destinoId]);
        var actuales = await BloquearConsumosAsync(conn, tx, origenId, renglones);

        foreach (var r in renglones.Where(r => r.Cantidad > 0))
        {
            if (r.Cantidad == actuales[r.ConsumoId].Cantidad)
            {
                await conn.ExecuteAsync("UPDATE consumos SET cuenta_id = @destinoId WHERE id = @ConsumoId",
                    new { destinoId, r.ConsumoId }, tx);
                continue;
            }
            await conn.ExecuteAsync(@"
                INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario,
                                      folio_comanda, nota, usuario_id, creado_en)
                SELECT @destinoId, producto_id, @Cantidad, precio_unitario, costo_unitario,
                       folio_comanda, nota, usuario_id, creado_en
                  FROM consumos WHERE id = @ConsumoId", new { destinoId, r.Cantidad, r.ConsumoId }, tx);
            await RestarAsync(conn, tx, r);
        }

        var prefijo = $"Mesa «{mesa}» · de «{cuentas[origenId]}» a «{cuentas[destinoId]}»: ";
        foreach (var detalle in DetallesMover(prefijo, renglones, actuales))
            await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "mover_consumos", "cuentas", origenId, detalle);

        await tx.CommitAsync();
    }

    /// <summary>
    /// Junta las piezas por producto y precio, como se ven en pantalla ("2 de 3× Cerveza"), y las reparte en los
    /// registros que hagan falta: el detalle admite 500 caracteres.
    /// </summary>
    private static IEnumerable<string> DetallesMover(string prefijo, IReadOnlyList<RenglonConsumo> renglones,
        Dictionary<int, ConsumoActual> actuales)
    {
        const int espacioTotal = 30;   // " · total $123456.00"
        var grupos = renglones
            .GroupBy(r => (actuales[r.ConsumoId].ProductoId, actuales[r.ConsumoId].PrecioUnitario))
            .Select(g => new
            {
                actuales[g.First().ConsumoId].ProductoNombre,
                g.Key.PrecioUnitario,
                Movidas = g.Sum(r => r.Cantidad),
                Habia = g.Sum(r => r.CantidadEsperada)
            })
            .Where(g => g.Movidas > 0);

        var texto = "";
        var total = 0m;
        foreach (var g in grupos)
        {
            var pieza = g.Movidas == g.Habia
                ? $"{g.Movidas}× {g.ProductoNombre}"
                : $"{g.Movidas} de {g.Habia}× {g.ProductoNombre}";
            if (texto.Length > 0 && prefijo.Length + texto.Length + 2 + pieza.Length + espacioTotal > 500)
            {
                yield return $"{prefijo}{texto} · total {Dinero(total)}";
                texto = "";
                total = 0;
            }
            texto += (texto.Length > 0 ? ", " : "") + pieza;
            total += g.Movidas * g.PrecioUnitario;
        }
        yield return $"{prefijo}{texto} · total {Dinero(total)}";
    }

    /// <summary>Largo máximo del motivo (VARCHAR(200) en el esquema).</summary>
    private const int LargoMotivo = 200;

    /// <summary>
    /// Cancela piezas de un renglón de pantalla (un grupo del mismo producto y precio, que en la base pueden ser varios
    /// consumos) de una cuenta abierta, en una sola transacción. Si a un consumo se le cancelan menos piezas de las
    /// que tiene, se divide: el original sigue activo con el resto y el nuevo queda cancelado. Cada consumo cancelado
    /// lleva su registro "cancelar_consumo" (el resumen saca de ahí quién lo pidió). Los renglones con Cantidad 0
    /// solo se comprueban. El PIN del dueño ya se validó (DatoUsuario.ValidarPinDuenoAsync); aquí se comprueba que
    /// siga siendo un dueño activo.
    /// </summary>
    public async Task CancelarAsync(int cuentaId, IReadOnlyList<RenglonConsumo> renglones, string motivo, int duenoId, int actorId)
    {
        motivo = motivo.Trim();
        if (motivo.Length == 0)
            throw new ReglaNegocioException("Escribe el motivo de la cancelación.");
        if (motivo.Length > LargoMotivo)
            throw new ReglaNegocioException($"El motivo no puede pasar de {LargoMotivo} caracteres.");
        ValidarRenglones(renglones);

        await using var conn = _db.ObtenerConexion();
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await ApoyoDatos.ExigirUsuarioActivoAsync(conn, tx, actorId);

        var dueno = await conn.ExecuteScalarAsync<string?>(
            "SELECT nombre FROM usuarios WHERE id = @duenoId AND activo = 1 AND rol = 'dueno'", new { duenoId }, tx);
        if (dueno is null)
            throw new ReglaNegocioException("Solo un dueño activo puede autorizar la cancelación.");
        var pidio = await conn.ExecuteScalarAsync<string>(
            "SELECT nombre FROM usuarios WHERE id = @actorId", new { actorId }, tx);

        var (mesa, cuentas) = await BloquearAbiertasAsync(conn, tx, [cuentaId]);
        var actuales = await BloquearConsumosAsync(conn, tx, cuentaId, renglones);
        if (actuales.Values.Select(c => (c.ProductoId, c.PrecioUnitario)).Distinct().Count() != 1)
            throw new ReglaNegocioException("Se cancela un producto a la vez.");

        foreach (var renglon in renglones.Where(r => r.Cantidad > 0))
        {
            var actual = actuales[renglon.ConsumoId];
            var canceladoId = renglon.ConsumoId;
            if (renglon.Cantidad == actual.Cantidad)
            {
                await conn.ExecuteAsync(@"
                    UPDATE consumos
                       SET estado = 'cancelado', cancelado_por = @duenoId, cancelado_en = NOW(), motivo_cancelacion = @motivo
                     WHERE id = @ConsumoId", new { duenoId, motivo, renglon.ConsumoId }, tx);
            }
            else
            {
                await conn.ExecuteAsync(@"
                    INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario,
                                          folio_comanda, nota, usuario_id, creado_en,
                                          estado, cancelado_por, cancelado_en, motivo_cancelacion)
                    SELECT cuenta_id, producto_id, @Cantidad, precio_unitario, costo_unitario,
                           folio_comanda, nota, usuario_id, creado_en,
                           'cancelado', @duenoId, NOW(), @motivo
                      FROM consumos WHERE id = @ConsumoId",
                    new { renglon.Cantidad, duenoId, motivo, renglon.ConsumoId }, tx);
                canceladoId = (int)await conn.ExecuteScalarAsync<long>("SELECT LAST_INSERT_ID()", transaction: tx);
                await RestarAsync(conn, tx, renglon);
            }

            // El motivo va al final: si el detalle se corta a 500, el motivo completo está en el consumo
            var cantidad = renglon.Cantidad == actual.Cantidad ? $"{renglon.Cantidad}×" : $"{renglon.Cantidad} de {actual.Cantidad}×";
            await ApoyoDatos.RegistrarBitacoraAsync(conn, tx, actorId, "cancelar_consumo", "consumos", canceladoId,
                $"Mesa «{mesa}» · cuenta «{cuentas[cuentaId]}»: {cantidad} {actual.ProductoNombre} " +
                $"{Dinero(renglon.Cantidad * actual.PrecioUnitario)} · pidió {pidio} · autorizó {dueno} · motivo: {motivo}");
        }

        await tx.CommitAsync();
    }

    private static void ValidarRenglones(IReadOnlyList<RenglonConsumo> renglones)
    {
        // Cantidad 0 = renglón del mismo grupo en pantalla que no se toca: solo se comprueba que no haya cambiado
        if (!renglones.Any(r => r.Cantidad > 0))
            throw new ReglaNegocioException("Elige al menos un consumo.");
        if (renglones.Any(r => r.Cantidad < 0 || r.Cantidad > r.CantidadEsperada))
            throw new ReglaNegocioException("La cantidad debe ser de 1 a las piezas que tiene el renglón.");
        if (renglones.Select(r => r.ConsumoId).Distinct().Count() != renglones.Count)
            throw new ReglaNegocioException("Hay un consumo repetido en la selección.");
    }

    /// <summary>
    /// Bloquea la mesa y luego las cuentas por id (el mismo orden que cobrar y cerrar mesa: no hay abrazo mortal).
    /// Todas deben seguir abiertas y ser de la misma mesa. Devuelve el nombre de la mesa y los de las cuentas.
    /// </summary>
    private static async Task<(string Mesa, Dictionary<int, string> Cuentas)> BloquearAbiertasAsync(
        MySqlConnection conn, MySqlTransaction tx, int[] cuentaIds)
    {
        var mesas = (await conn.QueryAsync<int>(
            "SELECT mesa_id FROM cuentas WHERE id IN @cuentaIds", new { cuentaIds }, tx)).ToList();
        if (mesas.Count != cuentaIds.Length)
            throw new ConsumosCambiadosException("Esa cuenta ya no existe. No se cambió nada.");
        if (mesas.Distinct().Count() != 1)
            throw new ReglaNegocioException("Solo se pueden mover consumos entre cuentas de la misma mesa.");

        var mesa = await conn.QueryFirstAsync<CuentaYMesa>(
            "SELECT nombre, estado FROM mesas WHERE id = @mesaId FOR UPDATE", new { mesaId = mesas[0] }, tx);
        if (mesa.Estado != "abierta")
            throw new ConsumosCambiadosException($"La mesa «{mesa.Nombre}» ya está cerrada. No se cambió nada.");

        var nombres = new Dictionary<int, string>();
        foreach (var cuentaId in cuentaIds.Order())
        {
            var cuenta = await conn.QueryFirstAsync<CuentaYMesa>(
                "SELECT nombre, estado FROM cuentas WHERE id = @cuentaId FOR UPDATE", new { cuentaId }, tx);
            if (cuenta.Estado != "abierta")
                throw new ConsumosCambiadosException(cuenta.Estado == "cerrada"
                    ? $"La cuenta «{cuenta.Nombre}» ya está pagada. No se cambió nada."
                    : $"La cuenta «{cuenta.Nombre}» está cancelada. No se cambió nada.");
            nombres[cuentaId] = cuenta.Nombre;
        }
        return (mesa.Nombre, nombres);
    }

    /// <summary>Bloquea los consumos y comprueba que sigan activos, en esa cuenta y con la cantidad que se vio.</summary>
    private static async Task<Dictionary<int, ConsumoActual>> BloquearConsumosAsync(
        MySqlConnection conn, MySqlTransaction tx, int cuentaId, IReadOnlyList<RenglonConsumo> renglones)
    {
        var actuales = (await conn.QueryAsync<ConsumoActual>(@"
                SELECT co.id, co.cuenta_id, co.producto_id, p.nombre AS producto_nombre, co.cantidad, co.precio_unitario, co.estado
                  FROM consumos co JOIN productos p ON p.id = co.producto_id
                 WHERE co.id IN @ids ORDER BY co.id FOR UPDATE OF co",
                new { ids = renglones.Select(r => r.ConsumoId).ToList() }, tx))
            .ToDictionary(c => c.Id);

        foreach (var r in renglones)
        {
            if (!actuales.TryGetValue(r.ConsumoId, out var c))
                throw new ConsumosCambiadosException("Ese consumo ya no existe. No se cambió nada.");
            if (c.Estado != "activo")
                throw new ConsumosCambiadosException($"«{c.ProductoNombre}» ya estaba cancelado. No se cambió nada.");
            if (c.CuentaId != cuentaId)
                throw new ConsumosCambiadosException($"«{c.ProductoNombre}» ya se movió a otra cuenta. No se cambió nada.");
            if (c.Cantidad != r.CantidadEsperada)
                throw new ConsumosCambiadosException(
                    $"La cantidad de «{c.ProductoNombre}» cambió de {r.CantidadEsperada} a {c.Cantidad}. No se cambió nada: revisa la cuenta y vuelve a intentarlo.");
        }
        return actuales;
    }

    /// <summary>Al dividir un renglón, el original se queda con el resto.</summary>
    private static Task RestarAsync(MySqlConnection conn, MySqlTransaction tx, RenglonConsumo r)
        => conn.ExecuteAsync("UPDATE consumos SET cantidad = cantidad - @Cantidad WHERE id = @ConsumoId",
            new { r.Cantidad, r.ConsumoId }, tx);

    private static string Dinero(decimal monto) => "$" + monto.ToString("0.00", CultureInfo.InvariantCulture);
}
