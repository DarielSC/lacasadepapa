-- =====================================================================
-- La Casa de Papá · SOLO PARA PRUEBAS · NO EJECUTAR EN PRODUCCIÓN
--
-- Este script mete datos FALSOS en la base para probar a mano la pantalla
-- de Mesas antes de que existan la captura de consumos, la cancelación y
-- el cobro en la aplicación. Nada de lo que crea es una venta real.
--
-- Prueba los puntos:
--   10. Un consumo ACTIVO en una cuenta ABIERTA (la mesa no se deja cerrar).
--   11. Cancelar ese consumo con motivo (como lo haría el dueño).
--   12. Marcar una cuenta como CERRADA (= pagada), con su pago registrado.
--
-- Requisitos:
--   * Base de DESARROLLO con 01_esquema y 02_datos_ejemplo ya ejecutados.
--   * Un usuario dueño ya creado desde la app (primer arranque).
--   * No debe haber una mesa abierta llamada 'Prueba SQL'.
--
-- Cómo usarlo: ejecuta UN PASO a la vez en MySQL Workbench y, entre pasos,
-- revisa la pantalla de Mesas en la app (botón de actualizar o reabrir).
-- Como "nada se borra", los datos de prueba se quedan en la base: usa una
-- base de desarrollo que puedas recrear con 01 y 02.
-- =====================================================================

USE lacasadepapa;

-- ---------------------------------------------------------------------
-- PASO 0. Preparación: mesa 'Prueba SQL' con dos cuentas
-- Equivale a "Abrir mesa" + "Agregar cuenta" en la app.
-- ---------------------------------------------------------------------

-- Usuario que firma las acciones de prueba: el primer dueño activo.
SET @dueno_id := (SELECT id FROM usuarios WHERE rol = 'dueno' AND activo = 1 ORDER BY id LIMIT 1);
SELECT @dueno_id AS dueno_id;   -- si sale NULL, crea primero al dueño desde la app

START TRANSACTION;

INSERT INTO mesas (nombre, usuario_id) VALUES ('Prueba SQL', @dueno_id);
SET @mesa_id := LAST_INSERT_ID();

INSERT INTO cuentas (mesa_id, nombre, usuario_id) VALUES (@mesa_id, 'Cuenta A', @dueno_id);
SET @cuenta_a := LAST_INSERT_ID();

INSERT INTO cuentas (mesa_id, nombre, usuario_id) VALUES (@mesa_id, 'Cuenta B', @dueno_id);
SET @cuenta_b := LAST_INSERT_ID();

INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle) VALUES
  (@dueno_id, 'abrir_mesa',     'mesas',   @mesa_id,  '[PRUEBA SQL] Mesa abierta con Cuenta A'),
  (@dueno_id, 'agregar_cuenta', 'cuentas', @cuenta_b, '[PRUEBA SQL] Cuenta B agregada');

COMMIT;

SELECT @mesa_id AS mesa_id, @cuenta_a AS cuenta_a, @cuenta_b AS cuenta_b;
-- Anota estos ids: si cierras Workbench se pierden las variables @ y tendrás
-- que volver a asignarlas a mano (SET @cuenta_a := <id>; etc.).

-- ---------------------------------------------------------------------
-- PASO 10. Consumo ACTIVO en una cuenta ABIERTA
-- 2 cervezas en la Cuenta A. El consumo COPIA precio y costo del producto
-- en ese momento (no se enlazan: cambiar el precio después no lo altera).
-- ---------------------------------------------------------------------
INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, folio_comanda, nota, usuario_id)
SELECT @cuenta_a, p.id, 2, p.precio_venta, p.costo, 'PRUEBA-1', '[PRUEBA SQL]', @dueno_id
  FROM productos p
 WHERE p.nombre = 'Cerveza (ejemplo)';
SET @consumo_cerveza := LAST_INSERT_ID();

-- Qué revisar en la app:
--   * La mesa 'Prueba SQL' muestra total $100.00 (2 x $50.00).
--   * La Cuenta A muestra $100.00.
--   * Intentar "Cerrar mesa" debe NEGARSE: la Cuenta A tiene consumos activos.
SELECT id, cuenta_id, cantidad, precio_unitario, costo_unitario, estado
  FROM consumos WHERE id = @consumo_cerveza;

-- ---------------------------------------------------------------------
-- PASO 11. Cancelar el consumo con MOTIVO
-- No se borra: cambia a 'cancelado' con quién, cuándo y por qué.
-- El esquema RECHAZA la cancelación sin cancelado_por o sin motivo
-- (CHECK ck_consumos_cancelacion). Cancelar siempre lo autoriza el dueño.
-- ---------------------------------------------------------------------
START TRANSACTION;

UPDATE consumos
   SET estado             = 'cancelado',
       cancelado_por      = @dueno_id,
       cancelado_en       = NOW(),
       motivo_cancelacion = '[PRUEBA SQL] Capturado por error'
 WHERE id = @consumo_cerveza
   AND estado = 'activo';          -- solo si sigue activo (no cancelar dos veces)

INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle) VALUES
  (@dueno_id, 'cancelar_consumo', 'consumos', @consumo_cerveza,
   '[PRUEBA SQL] 2 x Cerveza (ejemplo) $50.00. Motivo: Capturado por error');

COMMIT;

-- Qué revisar en la app:
--   * La mesa y la Cuenta A vuelven a $0.00 (solo suman consumos activos).
--   * La Cuenta A queda abierta pero sin consumos activos.

-- (Opcional) Comprobar que el esquema protege la regla: sobre OTRO consumo
-- activo, una cancelación sin motivo DEBE fallar con
-- "Check constraint 'ck_consumos_cancelacion' is violated":
--   UPDATE consumos SET estado = 'cancelado', cancelado_por = @dueno_id WHERE id = <id>;

-- ---------------------------------------------------------------------
-- PASO 12. Marcar una cuenta como CERRADA (= pagada)
-- Cuenta B: 1 hamburguesa, se paga en efectivo con $20 de propina libre.
-- Cerrar = registrar el pago y cambiar el estado, en UNA transacción.
-- ---------------------------------------------------------------------
INSERT INTO consumos (cuenta_id, producto_id, cantidad, precio_unitario, costo_unitario, folio_comanda, nota, usuario_id)
SELECT @cuenta_b, p.id, 1, p.precio_venta, p.costo, 'PRUEBA-2', '[PRUEBA SQL]', @dueno_id
  FROM productos p
 WHERE p.nombre = 'Hamburguesa (ejemplo)';

START TRANSACTION;

-- Pago: monto = total de consumos activos de la cuenta. La propina va aparte
-- y, si es mayor que 0, exige metodo_propina (CHECK ck_pagos_metodo_propina).
INSERT INTO pagos (cuenta_id, metodo, monto, propina, metodo_propina, usuario_id)
SELECT @cuenta_b, 'efectivo', SUM(co.cantidad * co.precio_unitario), 20.00, 'efectivo', @dueno_id
  FROM consumos co
 WHERE co.cuenta_id = @cuenta_b AND co.estado = 'activo';

UPDATE cuentas
   SET estado = 'cerrada', cerrada_en = NOW()
 WHERE id = @cuenta_b
   AND estado = 'abierta';

INSERT INTO bitacora (usuario_id, accion, entidad, entidad_id, detalle) VALUES
  (@dueno_id, 'cobrar_cuenta', 'cuentas', @cuenta_b,
   '[PRUEBA SQL] Cuenta B pagada: $120.00 efectivo + $20.00 propina efectivo');

COMMIT;

-- Qué revisar en la app:
--   * La Cuenta B aparece atenuada con la etiqueta "Pagada", después de la Cuenta A.
--   * El total de la mesa es $120.00: NO baja al cobrar una cuenta.
--   * La mesa sigue abierta: no se cierra sola.
--   * Ahora "Cerrar mesa" SÍ debe dejar: la Cuenta A no tiene consumos activos,
--     así que pasa a 'cerrada' con $0 y queda 'cerrar_cuenta_vacia' en bitácora.

-- ---------------------------------------------------------------------
-- Consultas de revisión
-- ---------------------------------------------------------------------
SELECT id, nombre, estado, abierta_en, cerrada_en FROM mesas WHERE id = @mesa_id;

SELECT id, nombre, estado, cerrada_en FROM cuentas WHERE mesa_id = @mesa_id ORDER BY id;

SELECT co.id, c.nombre AS cuenta, co.cantidad, co.precio_unitario, co.estado, co.motivo_cancelacion
  FROM consumos co JOIN cuentas c ON c.id = co.cuenta_id
 WHERE c.mesa_id = @mesa_id ORDER BY co.id;

SELECT * FROM pagos WHERE cuenta_id IN (@cuenta_a, @cuenta_b);

SELECT id, accion, entidad, entidad_id, detalle, creado_en
  FROM bitacora WHERE detalle LIKE '[PRUEBA SQL]%' ORDER BY id;
