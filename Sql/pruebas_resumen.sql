-- =====================================================================
-- La Casa de Papá · SOLO PARA PRUEBAS: datos para revisar el Resumen del día
--
-- NUNCA en producción. Lo que crea no se puede quitar desde la app: son
-- ventas de días pasados (21 al 23 nov 2026) que se quedan en la base.
-- Úsalo en una copia de prueba de la base o en una base de desarrollo.
--
-- Requisitos: esquema versión 2 (script 04) y un dueño activo.
-- Se ejecuta completo una sola vez; si ya se corrió, se detiene sin cambiar nada.
-- Todo va en una transacción: si algo falla, no queda nada.
--
-- Crea (todo marcado "[PRUEBA RESUMEN]" y con productos inactivos, para que
-- no aparezcan en la captura):
--   Productos: Cerveza $30 (costo $12), Pizza $280 (costo $100), Agua $20 (costo $0).
--   Mesa A:
--     Ana  · cobrada 21 nov 23:30:00 → cuenta para el día 22
--            2× Cerveza + 1× Pizza = $340 · efectivo $340 · propina $40 en tarjeta
--            1× Cerveza más, CANCELADA el 22 nov 22:59:00 → cancelación del día 22 ($30)
--     Beto · cobrada 22 nov 22:59:59 → día 22 (un segundo antes del corte)
--            1× Pizza + 2× Agua = $320 · efectivo $120 + tarjeta $200 · propina $30 en efectivo
--   Mesa B:
--     Caro · cobrada 22 nov 23:00:00 → día 23 (justo en el corte)
--            3× Cerveza = $90 · transferencia $90 · propina $10 en transferencia
--            1× Agua más, CANCELADA el 22 nov 23:00:00 → cancelación del día 23 ($20)
--     Dani · cobrada 23 nov 12:00:00 → día 23
--            1× Agua + 1× Pizza = $300 · tarjeta $300 · sin propina
--
-- LO QUE DEBE MOSTRAR EL RESUMEN
--   Domingo 22 nov (del sábado 21, 23:00 al domingo 22, 22:59):
--     Vendido $660 · 2 cuentas · ticket promedio $330
--     Efectivo $460 (propina $30) · Tarjeta $200 (propina $40) · Transferencia $0
--     Propinas $70 · Efectivo en caja $490
--     Productos: Pizza 2 $560 · Cerveza 2 $60 · Agua 2 $40
--     Ganancia $436 ($660 − $224) · aviso: 1 producto sin costo (Agua, 2 piezas)
--     Cancelaciones: 22:59 · 1× Cerveza · Mesa A · Ana · $30 · total cancelado $30
--   Lunes 23 nov (del domingo 22, 23:00 al lunes 23, 22:59):
--     Vendido $390 · 2 cuentas · ticket promedio $195
--     Efectivo $0 · Tarjeta $300 · Transferencia $90 (propina $10)
--     Propinas $10 · Efectivo en caja $0
--     Productos: Pizza 1 $280 · Cerveza 3 $90 · Agua 1 $20
--     Ganancia $254 ($390 − $136) · aviso: 1 producto sin costo (Agua, 1 pieza)
--     Cancelaciones: 23:00 (22 nov) · 1× Agua · Mesa B · Caro · $20
--   Sábado 21 y martes 24 nov: nada de esto.
--   (Si tu base ya tenía otras ventas en esos días, se suman.)
-- =====================================================================

USE lacasadepapa;
SET NAMES utf8mb4 COLLATE utf8mb4_unicode_ci;

DROP PROCEDURE IF EXISTS crear_pruebas_resumen;

DELIMITER $$
CREATE PROCEDURE crear_pruebas_resumen()
BEGIN
  DECLARE v_dueno INT DEFAULT NULL;
  DECLARE v_cajero INT DEFAULT NULL;
  DECLARE v_cat INT;
  DECLARE v_cerveza INT; DECLARE v_pizza INT; DECLARE v_agua INT;
  DECLARE v_mesa_a INT; DECLARE v_mesa_b INT;
  DECLARE v_ana INT; DECLARE v_beto INT; DECLARE v_caro INT; DECLARE v_dani INT;
  DECLARE v_consumo INT;

  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  IF (SELECT MAX(version) FROM version_esquema) < 2 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Falta el script 04 (versión 2 del esquema). No se cambió nada.';
  END IF;
  IF EXISTS (SELECT 1 FROM categorias WHERE nombre = '[PRUEBA RESUMEN]') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Este script ya se ejecutó en esta base. No se cambió nada.';
  END IF;

  SELECT id INTO v_dueno FROM usuarios WHERE rol = 'dueno' AND activo = 1 ORDER BY id LIMIT 1;
  IF v_dueno IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'No hay un dueño activo. No se cambió nada.';
  END IF;
  -- Quien "pide" las cancelaciones: un cajero si hay; si no, el mismo dueño
  SELECT COALESCE((SELECT id FROM usuarios WHERE rol = 'cajero' AND activo = 1 ORDER BY id LIMIT 1), v_dueno)
    INTO v_cajero;

  START TRANSACTION;

  INSERT INTO categorias (nombre, activa) VALUES ('[PRUEBA RESUMEN]', 0);
  SET v_cat = LAST_INSERT_ID();
  INSERT INTO productos (nombre, categoria_id, precio_venta, costo, activo) VALUES ('[PRUEBA RESUMEN] Cerveza', v_cat, 30, 12, 0);
  SET v_cerveza = LAST_INSERT_ID();
  INSERT INTO productos (nombre, categoria_id, precio_venta, costo, activo) VALUES ('[PRUEBA RESUMEN] Pizza', v_cat, 280, 100, 0);
  SET v_pizza = LAST_INSERT_ID();
  INSERT INTO productos (nombre, categoria_id, precio_venta, costo, activo) VALUES ('[PRUEBA RESUMEN] Agua', v_cat, 20, 0, 0);
  SET v_agua = LAST_INSERT_ID();

  -- Mesa A: Ana y Beto ------------------------------------------------
  INSERT INTO mesas (nombre, estado, abierta_en, cerrada_en, usuario_id)
  VALUES ('[PRUEBA RESUMEN] Mesa A', 'cerrada', '2026-11-21 22:00:00', '2026-11-22 23:05:00', v_cajero);
  SET v_mesa_a = LAST_INSERT_ID();

  INSERT INTO cuentas (mesa_id, nombre, estado, abierta_en, cerrada_en, usuario_id)
  VALUES (v_mesa_a, 'Ana', 'cerrada', '2026-11-21 22:00:00', '2026-11-21 23:30:00', v_cajero);
  SET v_ana = LAST_INSERT_ID();
  INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id, creado_en) VALUES
    (v_ana, v_cerveza, 2, 30, 12, v_cajero, '2026-11-21 22:10:00'),
    (v_ana, v_pizza,   1, 280, 100, v_cajero, '2026-11-21 22:10:00');
  INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id, creado_en,
                        estado, cancelado_por, cancelado_en, motivo_cancelacion)
  VALUES (v_ana, v_cerveza, 1, 30, 12, v_cajero, '2026-11-21 22:10:00',
          'cancelado', v_dueno, '2026-11-22 22:59:00', '[PRUEBA RESUMEN] Error de captura');
  SET v_consumo = LAST_INSERT_ID();
  INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle, creado_en)
  VALUES (v_cajero, 'cancelar_consumo', 'consumos', v_consumo,
          '[PRUEBA RESUMEN] Mesa A · cuenta Ana: 1× Cerveza $30.00 · motivo: Error de captura', '2026-11-22 22:59:00');
  INSERT INTO pagos (cuenta_id, metodo, monto, propina, metodo_propina, pagado_en, usuario_id)
  VALUES (v_ana, 'efectivo', 340, 40, 'tarjeta', '2026-11-21 23:30:00', v_cajero);

  INSERT INTO cuentas (mesa_id, nombre, estado, abierta_en, cerrada_en, usuario_id)
  VALUES (v_mesa_a, 'Beto', 'cerrada', '2026-11-22 20:00:00', '2026-11-22 22:59:59', v_cajero);
  SET v_beto = LAST_INSERT_ID();
  INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id, creado_en) VALUES
    (v_beto, v_pizza, 1, 280, 100, v_cajero, '2026-11-22 20:10:00'),
    (v_beto, v_agua,  2, 20, 0,    v_cajero, '2026-11-22 20:10:00');
  INSERT INTO pagos (cuenta_id, metodo, monto, propina, metodo_propina, pagado_en, usuario_id) VALUES
    (v_beto, 'efectivo', 120, 30, 'efectivo', '2026-11-22 22:59:59', v_cajero),
    (v_beto, 'tarjeta',  200, 0,  NULL,       '2026-11-22 22:59:59', v_cajero);

  -- Mesa B: Caro y Dani -----------------------------------------------
  INSERT INTO mesas (nombre, estado, abierta_en, cerrada_en, usuario_id)
  VALUES ('[PRUEBA RESUMEN] Mesa B', 'cerrada', '2026-11-22 22:30:00', '2026-11-23 12:05:00', v_cajero);
  SET v_mesa_b = LAST_INSERT_ID();

  INSERT INTO cuentas (mesa_id, nombre, estado, abierta_en, cerrada_en, usuario_id)
  VALUES (v_mesa_b, 'Caro', 'cerrada', '2026-11-22 22:30:00', '2026-11-22 23:00:00', v_cajero);
  SET v_caro = LAST_INSERT_ID();
  INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id, creado_en)
  VALUES (v_caro, v_cerveza, 3, 30, 12, v_cajero, '2026-11-22 22:35:00');
  INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id, creado_en,
                        estado, cancelado_por, cancelado_en, motivo_cancelacion)
  VALUES (v_caro, v_agua, 1, 20, 0, v_cajero, '2026-11-22 22:35:00',
          'cancelado', v_dueno, '2026-11-22 23:00:00', '[PRUEBA RESUMEN] Producto agotado');
  SET v_consumo = LAST_INSERT_ID();
  INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle, creado_en)
  VALUES (v_cajero, 'cancelar_consumo', 'consumos', v_consumo,
          '[PRUEBA RESUMEN] Mesa B · cuenta Caro: 1× Agua $20.00 · motivo: Producto agotado', '2026-11-22 23:00:00');
  INSERT INTO pagos (cuenta_id, metodo, monto, propina, metodo_propina, pagado_en, usuario_id)
  VALUES (v_caro, 'transferencia', 90, 10, 'transferencia', '2026-11-22 23:00:00', v_cajero);

  INSERT INTO cuentas (mesa_id, nombre, estado, abierta_en, cerrada_en, usuario_id)
  VALUES (v_mesa_b, 'Dani', 'cerrada', '2026-11-23 11:00:00', '2026-11-23 12:00:00', v_cajero);
  SET v_dani = LAST_INSERT_ID();
  INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, usuario_id, creado_en) VALUES
    (v_dani, v_agua,  1, 20, 0,    v_cajero, '2026-11-23 11:10:00'),
    (v_dani, v_pizza, 1, 280, 100, v_cajero, '2026-11-23 11:10:00');
  INSERT INTO pagos (cuenta_id, metodo, monto, propina, metodo_propina, pagado_en, usuario_id)
  VALUES (v_dani, 'tarjeta', 300, 0, NULL, '2026-11-23 12:00:00', v_cajero);

  COMMIT;
END$$
DELIMITER ;

CALL crear_pruebas_resumen();
DROP PROCEDURE IF EXISTS crear_pruebas_resumen;

-- Revisión (solo consulta): cobros creados, con la hora exacta
SELECT c.nombre AS cuenta, p.metodo, p.monto, p.propina, p.metodo_propina, p.pagado_en
  FROM pagos p JOIN cuentas c ON c.id = p.cuenta_id JOIN mesas m ON m.id = c.mesa_id
 WHERE m.nombre LIKE '[PRUEBA RESUMEN]%'
 ORDER BY p.pagado_en, c.nombre;
