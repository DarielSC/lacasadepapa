-- =====================================================================
-- La Casa de Papá · Sistema de caja y mesas · Fase 1
-- Script 01: creación del esquema (MySQL 8.0.16 o superior)
-- Versión del esquema: 2 (las bases con versión 1 se actualizan con 04_metodo_transferencia.sql)
--
-- Reglas de diseño:
--  * Nada se borra: los registros cambian de estado (abierta, cerrada, cancelado...).
--  * Dinero en DECIMAL(10,2). Cantidades siempre enteras.
--  * Cada consumo copia precio y costo del producto al capturarse.
--  * Las mesas se crean al abrirse, con el nombre que se les ponga.
--  * Fechas en hora local de la computadora (DATETIME).
-- =====================================================================

CREATE DATABASE IF NOT EXISTS lacasadepapa
  CHARACTER SET utf8mb4
  COLLATE utf8mb4_unicode_ci;

USE lacasadepapa;

SET NAMES utf8mb4;

-- ---------------------------------------------------------------------
-- Control de versión del esquema y configuración
-- ---------------------------------------------------------------------
CREATE TABLE version_esquema (
  version      INT          NOT NULL,
  descripcion  VARCHAR(200) NOT NULL,
  aplicado_en  DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (version)
) ENGINE=InnoDB;

CREATE TABLE configuracion (
  clave        VARCHAR(50)  NOT NULL,
  valor        VARCHAR(255) NOT NULL,
  descripcion  VARCHAR(200) NULL,
  PRIMARY KEY (clave)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Usuarios (se elige el usuario y luego se escribe el PIN)
-- pin_hash guarda el hash con sal generado por la aplicación (PBKDF2 o BCrypt)
-- ---------------------------------------------------------------------
CREATE TABLE usuarios (
  id                INT          NOT NULL AUTO_INCREMENT,
  nombre            VARCHAR(60)  NOT NULL,
  pin_hash          VARCHAR(255) NOT NULL,
  rol               VARCHAR(10)  NOT NULL,
  activo            TINYINT(1)   NOT NULL DEFAULT 1,
  intentos_fallidos TINYINT UNSIGNED NOT NULL DEFAULT 0,
  bloqueado_hasta   DATETIME     NULL,
  creado_en         DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (id),
  UNIQUE KEY uq_usuarios_nombre (nombre),
  CONSTRAINT ck_usuarios_rol CHECK (rol IN ('dueno','cajero'))
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Catálogo
-- ---------------------------------------------------------------------
CREATE TABLE categorias (
  id      INT         NOT NULL AUTO_INCREMENT,
  nombre  VARCHAR(60) NOT NULL,
  activa  TINYINT(1)  NOT NULL DEFAULT 1,
  PRIMARY KEY (id),
  UNIQUE KEY uq_categorias_nombre (nombre)
) ENGINE=InnoDB;

CREATE TABLE productos (
  id             INT           NOT NULL AUTO_INCREMENT,
  codigo_barras  VARCHAR(50)   NULL,
  nombre         VARCHAR(100)  NOT NULL,
  categoria_id   INT           NOT NULL,
  precio_venta   DECIMAL(10,2) NOT NULL,
  costo          DECIMAL(10,2) NOT NULL DEFAULT 0,
  controla_stock TINYINT(1)    NOT NULL DEFAULT 0,   -- Fase 2: inventario
  stock_minimo   INT UNSIGNED  NOT NULL DEFAULT 0,   -- Fase 2: alertas
  activo         TINYINT(1)    NOT NULL DEFAULT 1,
  creado_en      DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  actualizado_en DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (id),
  UNIQUE KEY uq_productos_codigo (codigo_barras),    -- varios NULL permitidos
  KEY ix_productos_nombre (nombre),
  KEY ix_productos_categoria (categoria_id),
  CONSTRAINT fk_productos_categoria FOREIGN KEY (categoria_id) REFERENCES categorias (id),
  CONSTRAINT ck_productos_precio CHECK (precio_venta >= 0),
  CONSTRAINT ck_productos_costo  CHECK (costo >= 0)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Mesas y cuentas
-- Una mesa se crea al abrirse. No puede haber dos mesas abiertas con el mismo
-- nombre, ni dos cuentas abiertas con el mismo nombre dentro de la misma mesa.
-- ---------------------------------------------------------------------
CREATE TABLE mesas (
  id             INT         NOT NULL AUTO_INCREMENT,
  nombre         VARCHAR(60) NOT NULL,
  estado         VARCHAR(10) NOT NULL DEFAULT 'abierta',
  abierta_en     DATETIME    NOT NULL DEFAULT CURRENT_TIMESTAMP,
  cerrada_en     DATETIME    NULL,
  usuario_id     INT         NOT NULL,
  nombre_abierta VARCHAR(60) GENERATED ALWAYS AS (IF(estado = 'abierta', nombre, NULL)) VIRTUAL,
  PRIMARY KEY (id),
  UNIQUE KEY uq_mesas_nombre_abierta (nombre_abierta),
  KEY ix_mesas_estado (estado),
  CONSTRAINT fk_mesas_usuario FOREIGN KEY (usuario_id) REFERENCES usuarios (id),
  CONSTRAINT ck_mesas_estado CHECK (estado IN ('abierta','cerrada'))
) ENGINE=InnoDB;

CREATE TABLE cuentas (
  id                 INT          NOT NULL AUTO_INCREMENT,
  mesa_id            INT          NOT NULL,
  nombre             VARCHAR(60)  NOT NULL,
  estado             VARCHAR(10)  NOT NULL DEFAULT 'abierta',
  abierta_en         DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
  cerrada_en         DATETIME     NULL,
  usuario_id         INT          NOT NULL,
  cancelada_por      INT          NULL,
  motivo_cancelacion VARCHAR(200) NULL,
  nombre_abierta     VARCHAR(60)  GENERATED ALWAYS AS (IF(estado = 'abierta', nombre, NULL)) VIRTUAL,
  PRIMARY KEY (id),
  UNIQUE KEY uq_cuentas_nombre_abierta (mesa_id, nombre_abierta),
  KEY ix_cuentas_mesa_estado (mesa_id, estado),
  KEY ix_cuentas_cerrada_en (cerrada_en),
  CONSTRAINT fk_cuentas_mesa      FOREIGN KEY (mesa_id)       REFERENCES mesas (id),
  CONSTRAINT fk_cuentas_usuario   FOREIGN KEY (usuario_id)    REFERENCES usuarios (id),
  CONSTRAINT fk_cuentas_cancelada FOREIGN KEY (cancelada_por) REFERENCES usuarios (id),
  CONSTRAINT ck_cuentas_estado CHECK (estado IN ('abierta','cerrada','cancelada')),
  CONSTRAINT ck_cuentas_cancelacion CHECK (
    estado <> 'cancelada' OR (cancelada_por IS NOT NULL AND motivo_cancelacion IS NOT NULL AND motivo_cancelacion <> '')
  )
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Consumos: lo que se captura en cada cuenta
-- ---------------------------------------------------------------------
CREATE TABLE consumos (
  id                 INT           NOT NULL AUTO_INCREMENT,
  cuenta_id          INT           NOT NULL,
  producto_id        INT           NOT NULL,
  cantidad           INT UNSIGNED  NOT NULL,
  precio_unitario    DECIMAL(10,2) NOT NULL,   -- copiado del producto al capturar
  costo_unitario     DECIMAL(10,2) NOT NULL,   -- copiado del producto al capturar
  folio_comanda      VARCHAR(20)   NULL,
  nota               VARCHAR(200)  NULL,
  estado             VARCHAR(10)   NOT NULL DEFAULT 'activo',
  usuario_id         INT           NOT NULL,
  creado_en          DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  cancelado_por      INT           NULL,
  cancelado_en       DATETIME      NULL,
  motivo_cancelacion VARCHAR(200)  NULL,
  PRIMARY KEY (id),
  KEY ix_consumos_cuenta_estado (cuenta_id, estado),
  KEY ix_consumos_producto (producto_id),
  KEY ix_consumos_folio (folio_comanda, creado_en),
  CONSTRAINT fk_consumos_cuenta    FOREIGN KEY (cuenta_id)     REFERENCES cuentas (id),
  CONSTRAINT fk_consumos_producto  FOREIGN KEY (producto_id)   REFERENCES productos (id),
  CONSTRAINT fk_consumos_usuario   FOREIGN KEY (usuario_id)    REFERENCES usuarios (id),
  CONSTRAINT fk_consumos_cancelado FOREIGN KEY (cancelado_por) REFERENCES usuarios (id),
  CONSTRAINT ck_consumos_cantidad CHECK (cantidad > 0),
  CONSTRAINT ck_consumos_precio   CHECK (precio_unitario >= 0),
  CONSTRAINT ck_consumos_costo    CHECK (costo_unitario >= 0),
  CONSTRAINT ck_consumos_estado   CHECK (estado IN ('activo','cancelado')),
  CONSTRAINT ck_consumos_cancelacion CHECK (
    estado = 'activo' OR (cancelado_por IS NOT NULL AND motivo_cancelacion IS NOT NULL AND motivo_cancelacion <> '')
  )
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Pagos: una cuenta puede tener hasta uno de cada método (pago mixto).
-- 'tarjeta' es la terminal Clip.
-- La propina es libre y va aparte de la venta.
-- ---------------------------------------------------------------------
CREATE TABLE pagos (
  id             INT           NOT NULL AUTO_INCREMENT,
  cuenta_id      INT           NOT NULL,
  metodo         VARCHAR(20)   NOT NULL,
  monto          DECIMAL(10,2) NOT NULL,
  propina        DECIMAL(10,2) NOT NULL DEFAULT 0,
  metodo_propina VARCHAR(20)   NULL,
  pagado_en      DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  usuario_id     INT           NOT NULL,
  PRIMARY KEY (id),
  UNIQUE KEY uq_pagos_cuenta_metodo (cuenta_id, metodo),
  KEY ix_pagos_cuenta (cuenta_id),
  KEY ix_pagos_fecha (pagado_en),
  CONSTRAINT fk_pagos_cuenta  FOREIGN KEY (cuenta_id)  REFERENCES cuentas (id),
  CONSTRAINT fk_pagos_usuario FOREIGN KEY (usuario_id) REFERENCES usuarios (id),
  CONSTRAINT ck_pagos_metodo  CHECK (metodo IN ('efectivo','tarjeta','transferencia')),
  CONSTRAINT ck_pagos_monto   CHECK (monto > 0),
  CONSTRAINT ck_pagos_propina CHECK (propina >= 0),
  CONSTRAINT ck_pagos_metodo_propina CHECK (
    (propina = 0 AND metodo_propina IS NULL) OR
    (propina > 0 AND metodo_propina IS NOT NULL AND metodo_propina IN ('efectivo','tarjeta','transferencia'))
  )
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Inventario (se crea ahora, se usa en Fase 2)
-- cantidad con signo: positivo suma stock, negativo lo resta
-- ---------------------------------------------------------------------
CREATE TABLE movimientos_inventario (
  id             INT           NOT NULL AUTO_INCREMENT,
  producto_id    INT           NOT NULL,
  tipo           VARCHAR(12)   NOT NULL,
  cantidad       INT           NOT NULL,
  costo_unitario DECIMAL(10,2) NULL,
  consumo_id     INT           NULL,
  motivo         VARCHAR(200)  NULL,
  usuario_id     INT           NOT NULL,
  creado_en      DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (id),
  KEY ix_mov_producto (producto_id, creado_en),
  KEY ix_mov_consumo (consumo_id),
  CONSTRAINT fk_mov_producto FOREIGN KEY (producto_id) REFERENCES productos (id),
  CONSTRAINT fk_mov_consumo  FOREIGN KEY (consumo_id)  REFERENCES consumos (id),
  CONSTRAINT fk_mov_usuario  FOREIGN KEY (usuario_id)  REFERENCES usuarios (id),
  CONSTRAINT ck_mov_tipo CHECK (tipo IN ('entrada','venta','devolucion','merma','ajuste')),
  CONSTRAINT ck_mov_cantidad CHECK (cantidad <> 0)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Cortes de caja (se crea ahora, el corte formal es de Fase 2)
-- ---------------------------------------------------------------------
CREATE TABLE cortes (
  id                INT           NOT NULL AUTO_INCREMENT,
  fecha_operacion   DATE          NOT NULL,
  usuario_id        INT           NOT NULL,
  efectivo_esperado DECIMAL(10,2) NOT NULL,
  efectivo_contado  DECIMAL(10,2) NOT NULL,
  total_tarjeta     DECIMAL(10,2) NOT NULL,
  total_propinas    DECIMAL(10,2) NOT NULL,
  notas             VARCHAR(500)  NULL,
  creado_en         DATETIME      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (id),
  UNIQUE KEY uq_cortes_fecha (fecha_operacion),
  CONSTRAINT fk_cortes_usuario FOREIGN KEY (usuario_id) REFERENCES usuarios (id)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Bitácora: cancelaciones, movimientos entre cuentas, bloqueos de PIN, respaldos
-- ---------------------------------------------------------------------
CREATE TABLE bitacora (
  id          INT          NOT NULL AUTO_INCREMENT,
  usuario_id  INT          NULL,
  accion      VARCHAR(50)  NOT NULL,
  entidad     VARCHAR(50)  NOT NULL,
  entidad_id  INT          NULL,
  detalle     VARCHAR(500) NULL,
  creado_en   DATETIME     NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (id),
  KEY ix_bitacora_fecha (creado_en),
  KEY ix_bitacora_entidad (entidad, entidad_id),
  CONSTRAINT fk_bitacora_usuario FOREIGN KEY (usuario_id) REFERENCES usuarios (id)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- Datos iniciales
-- Los usuarios NO se insertan aquí: la aplicación crea al dueño en el primer
-- arranque, para generar el hash del PIN correctamente.
-- ---------------------------------------------------------------------
INSERT INTO configuracion (clave, valor, descripcion) VALUES
  ('nombre_negocio',        'La Casa de Papá', 'Nombre que aparece en pantallas y pre-cuenta'),
  ('hora_corte_dia',        '23:00',           'Hora en que termina el día de operación'),
  ('pin_max_intentos',      '5',               'Intentos fallidos antes de bloquear'),
  ('pin_bloqueo_minutos',   '1',               'Minutos de bloqueo tras exceder intentos'),
  ('respaldo_alerta_horas', '24',              'Avisar si el último respaldo tiene más horas que estas'),
  ('moneda',                'MXN',             'Moneda del sistema');

INSERT INTO version_esquema (version, descripcion)
VALUES (1, 'Esquema inicial Fase 1'),
       (2, 'Pagos por transferencia y un solo pago por método en cada cuenta');

-- ---------------------------------------------------------------------
-- Usuario de la aplicación (NO es root). Sin DELETE: nada se borra.
-- Quita los comentarios y cambia la contraseña antes de ejecutarlo.
-- Usa EXECUTE solo cuando existan los procedimientos almacenados.
-- ---------------------------------------------------------------------
-- CREATE USER 'lacasadepapa_app'@'localhost' IDENTIFIED BY 'CAMBIAR_ESTA_CONTRASENA';
-- GRANT SELECT, INSERT, UPDATE, EXECUTE ON lacasadepapa.* TO 'lacasadepapa_app'@'localhost';
-- FLUSH PRIVILEGES;
