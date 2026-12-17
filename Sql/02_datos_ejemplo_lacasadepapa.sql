-- Datos de EJEMPLO para pruebas. No usar como catálogo real: faltan los
-- productos y precios del dueño. Ejecutar después de 01_esquema_lacasadepapa.sql.
USE lacasadepapa;

INSERT INTO categorias (nombre) VALUES
  ('Cervezas'), ('Refrescos y agua'), ('Botanas'), ('Comida');

INSERT INTO productos (codigo_barras, nombre, categoria_id, precio_venta, costo, controla_stock) VALUES
  ('7501000000011', 'Cerveza (ejemplo)',    (SELECT id FROM categorias WHERE nombre='Cervezas'),         50.00, 30.00, 1),
  ('7501000000028', 'Refresco (ejemplo)',   (SELECT id FROM categorias WHERE nombre='Refrescos y agua'), 30.00, 18.00, 1),
  ('7501000000035', 'Botana (ejemplo)',     (SELECT id FROM categorias WHERE nombre='Botanas'),          25.00, 15.00, 1),
  (NULL,            'Hamburguesa (ejemplo)',(SELECT id FROM categorias WHERE nombre='Comida'),         120.00, 55.00, 0),
  (NULL,            'Pizza (ejemplo)',      (SELECT id FROM categorias WHERE nombre='Comida'),         180.00, 80.00, 0);
