-- =====================================================================
-- La Casa de Papá · Script 04: pagos por transferencia (esquema versión 2)
--
-- Para bases creadas con la versión 1 de 01_esquema. Las instalaciones
-- nuevas ya lo traen: ahí este script se detiene solo, sin cambiar nada.
--
-- Haz un respaldo antes y cierra la aplicación. Se ejecuta completo (en
-- Workbench: el rayo sin nada seleccionado).
--
-- Qué hace, sin borrar ni cambiar pagos existentes:
--  * pagos.metodo y pagos.metodo_propina pasan de VARCHAR(10) a VARCHAR(20)
--    ('transferencia' tiene 13 letras) y aceptan 'transferencia'.
--  * Índice único (cuenta_id, metodo): un solo pago de cada método por cuenta.
--  * Registra la versión 2 en version_esquema.
--
-- MySQL no deshace un ALTER con ROLLBACK, pero todo va en un solo ALTER: se
-- aplica completo o nada. Si se corta antes de registrar la versión, basta
-- con volver a ejecutarlo.
-- =====================================================================

USE lacasadepapa;
SET NAMES utf8mb4 COLLATE utf8mb4_unicode_ci;

DROP PROCEDURE IF EXISTS aplicar_version_2;

DELIMITER $$
CREATE PROCEDURE aplicar_version_2()
BEGIN
  IF EXISTS (SELECT 1 FROM version_esquema WHERE version >= 2) THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'La base ya tiene la versión 2 (transferencia). No se cambió nada.';
  END IF;

  IF NOT EXISTS (SELECT 1 FROM version_esquema WHERE version = 1) THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'No se encontró la versión 1 del esquema. No se cambió nada.';
  END IF;

  IF EXISTS (SELECT 1 FROM pagos GROUP BY cuenta_id, metodo HAVING COUNT(*) > 1) THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Hay cuentas con dos pagos del mismo método. Avisa a soporte. No se cambió nada.';
  END IF;

  -- Si el índice ya existe, el ALTER se aplicó antes y solo faltó registrar la versión
  IF NOT EXISTS (SELECT 1 FROM information_schema.statistics
                 WHERE table_schema = DATABASE() AND table_name = 'pagos'
                   AND index_name = 'uq_pagos_cuenta_metodo') THEN
    ALTER TABLE pagos
      DROP CHECK ck_pagos_metodo,
      DROP CHECK ck_pagos_metodo_propina,
      MODIFY metodo         VARCHAR(20) NOT NULL,
      MODIFY metodo_propina VARCHAR(20) NULL,
      ADD UNIQUE KEY uq_pagos_cuenta_metodo (cuenta_id, metodo),
      ADD CONSTRAINT ck_pagos_metodo CHECK (metodo IN ('efectivo','tarjeta','transferencia')),
      ADD CONSTRAINT ck_pagos_metodo_propina CHECK (
        (propina = 0 AND metodo_propina IS NULL) OR
        (propina > 0 AND metodo_propina IS NOT NULL AND metodo_propina IN ('efectivo','tarjeta','transferencia'))
      );
  END IF;

  INSERT INTO version_esquema (version, descripcion)
  VALUES (2, 'Pagos por transferencia y un solo pago por método en cada cuenta');
END$$
DELIMITER ;

CALL aplicar_version_2();

DROP PROCEDURE IF EXISTS aplicar_version_2;

-- ---------------------------------------------------------------------
-- Revisión (solo consulta): debe salir la versión 2 y dos columnas varchar(20)
-- ---------------------------------------------------------------------
SELECT version, descripcion, aplicado_en FROM version_esquema ORDER BY version;

SELECT column_name AS columna, column_type AS tipo
FROM information_schema.columns
WHERE table_schema = DATABASE() AND table_name = 'pagos' AND column_name IN ('metodo','metodo_propina');
