-- =====================================================================
-- La Casa de Papá · Limpiar la operación de prueba ANTES de empezar a usar
-- el sistema en el negocio.
--
-- ¡CUIDADO! BORRA DE VERDAD Y NO SE PUEDE DESHACER.
-- Es la única excepción a la regla "nada se borra", y se usa UNA sola vez,
-- sobre la base que va a producción y antes de la primera venta real.
--
-- Borra:     mesas, cuentas, consumos, pagos, cortes, movimientos de
--            inventario y bitácora (menos la entrada 'carga_menu').
-- Desactiva: productos "(ejemplo)" y "[PRUEBA RESUMEN]".
-- Conserva:  usuarios y sus PIN, productos, precios, costos, categorías y
--            configuración.
--
-- Antes: haz un respaldo y cierra la aplicación.
-- Se ejecuta como root (el usuario de la aplicación no puede borrar).
-- Para que haga algo hay que cambiar 'NO' por 'SI' en la línea de abajo.
-- Todo va en una transacción: si algo falla, no cambia nada.
--
-- Al terminar deja 'limpiar_operacion' en la bitácora. Si esa entrada ya
-- existe se niega a correr, para que nadie borre ventas reales después.
-- Los números internos (id) no vuelven a empezar en 1; no afecta en nada.
-- =====================================================================

USE lacasadepapa;
SET NAMES utf8mb4 COLLATE utf8mb4_unicode_ci;

SET @confirmo = 'NO';

-- Workbench bloquea los DELETE y UPDATE sin llave; se restaura al final.
SET @safe_updates_antes := @@SQL_SAFE_UPDATES;
SET SQL_SAFE_UPDATES = 0;

DROP PROCEDURE IF EXISTS limpiar_operacion;

DELIMITER $$
CREATE PROCEDURE limpiar_operacion()
limpiar: BEGIN
  DECLARE v_mesas, v_cuentas, v_consumos, v_pagos, v_bitacora, v_productos INT DEFAULT 0;

  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  IF @confirmo IS NULL OR @confirmo <> 'SI' THEN
    SELECT 'No se cambió nada. Para limpiar, cambia SET @confirmo = ''NO'' por ''SI''.' AS resultado;
    LEAVE limpiar;
  END IF;

  IF EXISTS (SELECT 1 FROM bitacora WHERE accion = 'limpiar_operacion') THEN
    SELECT 'No se cambió nada: esta base ya se limpió antes y puede tener ventas reales.' AS resultado;
    LEAVE limpiar;
  END IF;

  START TRANSACTION;

  -- Primero lo que depende de otras tablas
  DELETE FROM movimientos_inventario;
  DELETE FROM pagos;
  SET v_pagos = ROW_COUNT();
  DELETE FROM consumos;
  SET v_consumos = ROW_COUNT();
  DELETE FROM cuentas;
  SET v_cuentas = ROW_COUNT();
  DELETE FROM mesas;
  SET v_mesas = ROW_COUNT();
  DELETE FROM cortes;
  DELETE FROM bitacora WHERE accion <> 'carga_menu';
  SET v_bitacora = ROW_COUNT();

  UPDATE productos SET activo = 0
  WHERE activo = 1 AND (nombre LIKE '%(ejemplo)' OR nombre LIKE '[PRUEBA RESUMEN]%');
  SET v_productos = ROW_COUNT();
  UPDATE categorias SET activa = 0 WHERE activa = 1 AND nombre = '[PRUEBA RESUMEN]';

  INSERT INTO bitacora (usuario_id, accion, entidad, detalle)
  VALUES (NULL, 'limpiar_operacion', 'sistema',
          CONCAT('Limpieza antes de producción, por script. Borrados: ', v_mesas, ' mesas, ', v_cuentas, ' cuentas, ',
                 v_consumos, ' consumos, ', v_pagos, ' pagos, ', v_bitacora, ' de bitácora. Productos de prueba desactivados: ',
                 v_productos, '.'));

  COMMIT;
  SELECT 'Listo: la operación de prueba se borró.' AS resultado;
END$$
DELIMITER ;

CALL limpiar_operacion();

DROP PROCEDURE IF EXISTS limpiar_operacion;
SET SQL_SAFE_UPDATES = @safe_updates_antes;
SET @confirmo = 'NO';

-- ---------------------------------------------------------------------
-- Revisión (solo consulta). Después de limpiar: las seis primeras en 0 y
-- la bitácora en 2 (carga_menu y limpiar_operacion), o en 1 si el menú no
-- se cargó con el script 03.
-- ---------------------------------------------------------------------
SELECT 'mesas' AS tabla, COUNT(*) AS filas FROM mesas
UNION ALL SELECT 'cuentas', COUNT(*) FROM cuentas
UNION ALL SELECT 'consumos', COUNT(*) FROM consumos
UNION ALL SELECT 'pagos', COUNT(*) FROM pagos
UNION ALL SELECT 'cortes', COUNT(*) FROM cortes
UNION ALL SELECT 'movimientos_inventario', COUNT(*) FROM movimientos_inventario
UNION ALL SELECT 'bitacora', COUNT(*) FROM bitacora
UNION ALL SELECT 'usuarios', COUNT(*) FROM usuarios
UNION ALL SELECT 'productos activos', COUNT(*) FROM productos WHERE activo = 1;
