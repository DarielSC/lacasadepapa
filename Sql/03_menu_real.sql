-- =====================================================================
-- La Casa de Papá · Script 03: carga del menú real
--
-- Requisitos: 01_esquema ya ejecutado y un usuario dueño activo.
-- Haz un respaldo antes. Cierra la aplicación mientras se ejecuta.
--
-- Se ejecuta UNA sola vez, completo (en Workbench: el rayo sin nada
-- seleccionado). Todo va en una transacción: si algo falla, no cambia nada.
-- Si ya se ejecutó (hay un 'carga_menu' en la bitácora), se detiene.
--
-- Qué hace:
--  * Crea las categorías y productos que falten, con costo 0 y sin código.
--  * Si el producto ya existe (sin importar acentos ni mayúsculas, o con su
--    nombre anterior), lo actualiza: nombre, categoría y precio. Conserva su
--    costo y su código de barras.
--  * Desactiva los productos "(ejemplo)" y toda categoría que quede sin
--    productos activos (ej.: "Bebibas con Alcohol", "Comida"). Nada se borra.
--  * Deja una entrada 'carga_menu' en la bitácora, con las categorías
--    desactivadas y los productos actualizados.
-- Los consumos ya capturados conservan el precio que tenían.
-- =====================================================================

USE lacasadepapa;
SET NAMES utf8mb4 COLLATE utf8mb4_unicode_ci;

-- Workbench bloquea los UPDATE sin llave; se restaura al final.
SET @safe_updates_antes := @@SQL_SAFE_UPDATES;
SET SQL_SAFE_UPDATES = 0;

-- Procedimiento de un solo uso: permite deshacer todo si algo falla.
DROP PROCEDURE IF EXISTS cargar_menu_real;

DELIMITER $$
CREATE PROCEDURE cargar_menu_real()
BEGIN
  DECLARE v_dueno_id     INT DEFAULT NULL;
  DECLARE v_creados      INT DEFAULT 0;
  DECLARE v_actualizados INT DEFAULT 0;
  DECLARE v_desactivados INT DEFAULT 0;
  DECLARE v_cambios      TEXT DEFAULT NULL;
  DECLARE v_categorias   TEXT DEFAULT NULL;   -- categorías desactivadas

  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    -- Se guarda el motivo y se muestra al final, después de borrar este procedimiento
    GET DIAGNOSTICS CONDITION 1 @error_script = MESSAGE_TEXT;
    ROLLBACK;
    DROP TEMPORARY TABLE IF EXISTS tmp_menu;
  END;

  DROP TEMPORARY TABLE IF EXISTS tmp_menu;
  CREATE TEMPORARY TABLE tmp_menu (
    orden           INT           NOT NULL AUTO_INCREMENT PRIMARY KEY,
    categoria       VARCHAR(60)   NOT NULL,
    nombre          VARCHAR(100)  NOT NULL,
    precio          DECIMAL(10,2) NOT NULL,
    nombre_anterior VARCHAR(100)  NULL,   -- cómo se llamaba antes en la base
    producto_id     INT           NULL,   -- se llena si ya existe
    nombre_previo   VARCHAR(100)  NULL,
    precio_previo   DECIMAL(10,2) NULL
  ) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;

  INSERT INTO tmp_menu (categoria, nombre, precio, nombre_anterior) VALUES
    ('Pizzas especialidad',  'Pizza Pescador',          280.00, NULL),
    ('Pizzas especialidad',  'Pizza Del Mar',           280.00, NULL),
    ('Pizzas especialidad',  'Pizza Carnívora',         280.00, NULL),
    ('Pizzas clásicas',      'Pizza Margarita',         220.00, NULL),
    ('Pizzas clásicas',      'Pizza Hawaiana',          220.00, NULL),
    ('Pizzas clásicas',      'Pizza Mexicana',          220.00, NULL),
    ('Pizzas clásicas',      'Pizza Pepperoni',         220.00, NULL),
    ('Pizzas clásicas',      'Pizza 5 Quesos',          220.00, NULL),
    ('Pizzas clásicas',      'Pizza Carnes Frías',      220.00, NULL),
    ('Papas',                'Papas Naturales',          70.00, NULL),
    ('Papas',                'Papas Especiales',        100.00, NULL),
    ('Hamburguesas',         'Hamburguesa de la Casa',  150.00, NULL),
    ('Hamburguesas',         'Hamburguesa Mar y Tierra',200.00, NULL),
    ('Hamburguesas',         'Hamburguesa Doble Carne', 220.00, NULL),
    ('Hamburguesas',         'Extra Tocino',             40.00, NULL),
    ('Hamburguesas',         'Extra Chistorra',          40.00, NULL),
    ('Hamburguesas',         'Extra Chorizo Argentino',  40.00, NULL),
    ('Hamburguesas',         'Extra Queso',              40.00, NULL),
    ('Aguachiles',           'Agua Chile Rojo',         200.00, NULL),
    ('Aguachiles',           'Agua Chile Verde',        200.00, 'Aguachile Verde'),
    ('Aguachiles',           'Agua Chile Negro',        200.00, NULL),
    ('Bebidas sin alcohol',  'Refresco',                 35.00, NULL),
    ('Bebidas sin alcohol',  'Xoda Jumex',               35.00, NULL),
    ('Bebidas sin alcohol',  'Arizona Té',               35.00, NULL),
    ('Bebidas sin alcohol',  'Agua Embotellada',         25.00, NULL),
    ('Cervezas y bebidas',   'Cerveza 1 Litro',          70.00, NULL),
    ('Cervezas y bebidas',   'Caribe Cooler',            45.00, NULL),
    ('Cervezas y bebidas',   'Bacardí con Coca-Cola',    45.00, 'Bacardi C/ Coca'),
    ('Botellas',             'Botella Red Label',       650.00, NULL),
    ('Botellas',             'Botella Bacardí',         550.00, NULL);

  START TRANSACTION;

  -- Validaciones --------------------------------------------------------
  SELECT MIN(id) INTO v_dueno_id FROM usuarios WHERE rol = 'dueno' AND activo = 1;
  IF v_dueno_id IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'No hay un dueño activo. Créalo primero desde la aplicación.';
  END IF;

  IF EXISTS (SELECT 1 FROM bitacora WHERE accion = 'carga_menu') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'El menú real ya se cargó antes. No se cambió nada.';
  END IF;

  IF EXISTS (SELECT 1 FROM tmp_menu t
             JOIN productos p ON p.nombre = t.nombre OR p.nombre = t.nombre_anterior
             GROUP BY t.orden HAVING COUNT(*) > 1) THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Hay productos repetidos para un mismo nombre del menú. No se cambió nada.';
  END IF;

  -- Categorías ----------------------------------------------------------
  INSERT INTO categorias (nombre)
  SELECT t.categoria FROM tmp_menu t
  WHERE NOT EXISTS (SELECT 1 FROM categorias c WHERE c.nombre = t.categoria)
  GROUP BY t.categoria ORDER BY MIN(t.orden);

  UPDATE categorias c JOIN tmp_menu t ON c.nombre = t.categoria SET c.activa = 1;

  -- Productos que ya existen: la intercalación ignora acentos y mayúsculas
  UPDATE tmp_menu t
  JOIN productos p ON p.nombre = t.nombre OR p.nombre = t.nombre_anterior
  SET t.producto_id = p.id, t.nombre_previo = p.nombre, t.precio_previo = p.precio_venta;

  UPDATE productos p
  JOIN tmp_menu t   ON t.producto_id = p.id
  JOIN categorias c ON c.nombre = t.categoria
  SET p.nombre = t.nombre, p.categoria_id = c.id, p.precio_venta = t.precio, p.activo = 1;

  SELECT COUNT(*),
         GROUP_CONCAT(CONCAT(nombre_previo, ' → ', nombre,
                             IF(precio_previo <> precio, CONCAT(' ($', precio_previo, ' → $', precio, ')'), ''))
                      ORDER BY orden SEPARATOR '; ')
    INTO v_actualizados, v_cambios
  FROM tmp_menu WHERE producto_id IS NOT NULL;

  -- Productos nuevos ----------------------------------------------------
  INSERT INTO productos (codigo_barras, nombre, categoria_id, precio_venta, costo)
  SELECT NULL, t.nombre, c.id, t.precio, 0
  FROM tmp_menu t JOIN categorias c ON c.nombre = t.categoria
  WHERE t.producto_id IS NULL
  ORDER BY t.orden;
  SET v_creados = ROW_COUNT();

  -- Desactivar lo de ejemplo --------------------------------------------
  UPDATE productos SET activo = 0 WHERE nombre LIKE '%(ejemplo)' AND activo = 1;
  SET v_desactivados = ROW_COUNT();

  -- Categorías que quedaron sin ningún producto activo
  SELECT GROUP_CONCAT(c.nombre ORDER BY c.nombre SEPARATOR ', ') INTO v_categorias
  FROM categorias c
  WHERE c.activa = 1
    AND NOT EXISTS (SELECT 1 FROM productos p WHERE p.categoria_id = c.id AND p.activo = 1);

  UPDATE categorias c SET c.activa = 0
  WHERE c.activa = 1
    AND NOT EXISTS (SELECT 1 FROM productos p WHERE p.categoria_id = c.id AND p.activo = 1);

  -- Bitácora ------------------------------------------------------------
  INSERT INTO bitacora (usuario_id, accion, entidad, detalle)
  VALUES (v_dueno_id, 'carga_menu', 'productos',
          LEFT(CONCAT('Menú real cargado por script: ', v_creados, ' creados, ', v_actualizados,
                      ' actualizados, ', v_desactivados, ' de ejemplo desactivados.',
                      IF(v_categorias IS NULL, '', CONCAT(' Categorías desactivadas: ', v_categorias, '.')),
                      IF(v_cambios IS NULL, '', CONCAT(' Actualizados: ', v_cambios))), 500));

  COMMIT;
  DROP TEMPORARY TABLE IF EXISTS tmp_menu;
END$$
DELIMITER ;

SET @error_script = NULL;
CALL cargar_menu_real();

DROP PROCEDURE IF EXISTS cargar_menu_real;
SET SQL_SAFE_UPDATES = @safe_updates_antes;

-- Si algo falló, el script se detiene aquí. El motivo sale entre comillas:
--   Incorrect string value: '(motivo)' for function uuid_to_bin
-- (UUID_TO_BIN solo sirve para mostrarlo; si no hubo error, no hace nada.)
SET @error_script = UUID_TO_BIN(@error_script);

-- ---------------------------------------------------------------------
-- Revisión (solo consulta)
-- ---------------------------------------------------------------------
SELECT c.nombre AS categoria, p.nombre, p.precio_venta, p.costo, p.activo
FROM productos p JOIN categorias c ON c.id = p.categoria_id
ORDER BY p.activo DESC, c.nombre, p.nombre;

SELECT nombre AS categoria, activa FROM categorias ORDER BY activa DESC, nombre;

SELECT creado_en, accion, detalle FROM bitacora WHERE accion = 'carga_menu';
