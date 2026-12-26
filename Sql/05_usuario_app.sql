-- =====================================================================
-- La Casa de Papá · Script 05: usuario limitado de la aplicación
--
-- El sistema NO debe entrar a MySQL como root. Este script crea el usuario
--     lacasadepapa_app (solo desde esta misma computadora)
-- que puede consultar, agregar y modificar, pero no borrar registros ni
-- cambiar o quitar tablas (sin DELETE, DROP ni ALTER).
--
-- Cómo se usa (entrando como root, con la base lacasadepapa ya creada):
--  1. Cambia CAMBIAR_AQUI por una contraseña nueva, distinta de la de root:
--     12 caracteres o más, solo letras sin acento, números, punto, guion
--     y guion bajo.
--  2. Ejecuta el script completo (en Workbench: el rayo sin nada seleccionado).
--  3. Escribe la misma contraseña en appsettings.json.
--  4. NO guardes este archivo con la contraseña escrita ni lo subas a git.
--
-- Se puede ejecutar otra vez para cambiar la contraseña o reponer permisos.
--
-- El respaldo a USB usa este mismo usuario: con las opciones que le pasa la
-- aplicación (--single-transaction, --skip-lock-tables, --no-tablespaces) a
-- mysqldump le basta SELECT; no necesita LOCK TABLES, PROCESS ni SHOW VIEW.
-- =====================================================================

USE lacasadepapa;
SET NAMES utf8mb4 COLLATE utf8mb4_unicode_ci;

SET @contrasena = 'CAMBIAR_AQUI';

DROP PROCEDURE IF EXISTS crear_usuario_app;

DELIMITER $$
CREATE PROCEDURE crear_usuario_app()
BEGIN
  -- Se guarda el motivo y se muestra al final, después de borrar este procedimiento
  DECLARE EXIT HANDLER FOR SQLEXCEPTION
    GET DIAGNOSTICS CONDITION 1 @error_script = MESSAGE_TEXT;

  IF @contrasena IS NULL OR @contrasena = 'CAMBIAR_AQUI' THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Falta escribir la contraseña en lugar de CAMBIAR_AQUI. No se cambió nada.';
  END IF;
  -- Sin comillas, punto y coma ni espacios: romperían la cadena de conexión de appsettings.json
  IF NOT REGEXP_LIKE(@contrasena, '^[A-Za-z0-9._-]{12,}$', 'c') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Contraseña no válida: usa 12 o más letras sin acento, números, punto o guiones. No se cambió nada.';
  END IF;

  -- CREATE USER no acepta variables: se arma el texto y se ejecuta
  SET @sql_usuario = CONCAT('CREATE USER IF NOT EXISTS ''lacasadepapa_app''@''localhost'' IDENTIFIED BY ', QUOTE(@contrasena));
  PREPARE orden FROM @sql_usuario;
  EXECUTE orden;
  DEALLOCATE PREPARE orden;

  -- Si ya existía, le pone la contraseña nueva
  SET @sql_usuario = CONCAT('ALTER USER ''lacasadepapa_app''@''localhost'' IDENTIFIED BY ', QUOTE(@contrasena));
  PREPARE orden FROM @sql_usuario;
  EXECUTE orden;
  DEALLOCATE PREPARE orden;

  -- Quita cualquier permiso anterior y deja solo los necesarios
  REVOKE ALL PRIVILEGES, GRANT OPTION FROM 'lacasadepapa_app'@'localhost';
  GRANT SELECT, INSERT, UPDATE ON lacasadepapa.* TO 'lacasadepapa_app'@'localhost';
END$$
DELIMITER ;

SET @error_script = NULL;
CALL crear_usuario_app();

DROP PROCEDURE IF EXISTS crear_usuario_app;
SET @contrasena = NULL, @sql_usuario = NULL;

-- Si algo falló, el script se detiene aquí. El motivo sale entre comillas:
--   Incorrect string value: '(motivo)' for function uuid_to_bin
-- (UUID_TO_BIN solo sirve para mostrarlo; si no hubo error, no hace nada.)
SET @error_script = UUID_TO_BIN(@error_script);

-- ---------------------------------------------------------------------
-- Revisión: deben salir solo dos renglones,
--   GRANT USAGE ON *.*  y  GRANT SELECT, INSERT, UPDATE ON `lacasadepapa`.*
-- ---------------------------------------------------------------------
SHOW GRANTS FOR 'lacasadepapa_app'@'localhost';
