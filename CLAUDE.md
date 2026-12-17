# La Casa de Papá — Sistema de punto de venta e inventario

Sistema local para una palapa pequeña ("La Casa de Papá", Playa Azul). Controla mesas, cuentas, consumos, cobros y, más adelante, inventario. Irá escalando por fases.

Desarrollador: Dariel. Idioma de trabajo: **español** (código de dominio, mensajes de UI, comentarios y commits en español).

## REGLA PRINCIPAL
**Respeta el modelo MVVM acordado.**
- MVVM **solo en pantallas complejas**: captura de comanda, cobro, mesas abiertas. Llevan `ViewModels/` con `INotifyPropertyChanged` y comandos.
- Las pantallas simples (Usuarios, Productos, Resumen) usan **code-behind** como UserControl.
- No convertir pantallas simples a MVVM ni meter lógica de negocio en code-behind de las complejas.

## Entorno
- Una laptop Windows, un solo negocio, uso con mouse y teclado.
- Debe funcionar **sin internet** (Starlink puede fallar).
- Lector de código de barras inalámbrico (Steren COM-5960, receptor USB 2.4G) en **modo teclado**: escribe el código y manda Enter.
- Terminal de tarjeta Clip: **cobro manual, sin integración**. Solo se registra el método de pago.
- Personal: un cajero en la computadora, un mesero con pedidos en papel, dos en cocina.
- Soporte remoto con AnyDesk.

## Stack
- C#, WPF, `net10.0-windows` (SDK 11.0.101 instalado), Visual Studio 2026.
- MySQL local (MySQL Workbench en la misma laptop), **Dapper** + **MySqlConnector**.
- Cadena de conexión en `appsettings.json` (Copiar en el directorio de salida: "Copiar si es posterior").

## Estructura
```
Modelos/       clases de datos (Usuario, Producto, ...)
Datos/         clases Dato* (DatoUsuario, DatoProducto...), DatabaseHelper, ContenedorDatos
Logica/        reglas de negocio
Vistas/        Windows y UserControls (LoginWindow, VistaUsuarios, VistaProductos...)
ViewModels/    solo para pantallas complejas
Utilidades/    HashPin, SesionUsuario, ReglaNegocioException, Registro
Recursos/      Colores.xaml, Estilos.xaml
Sql/           01_esquema_lacasadepapa.sql, 02_datos_ejemplo_lacasadepapa.sql
```
- **Una sola `MainWindow`** con un `ContentControl` que cambia UserControls (no Pages). Barra superior con pestañas (RadioButtons): Mesas, Productos, Resumen del día, Usuarios. Según el rol se ocultan pestañas.
- El login es una `Window` que se muestra con `ShowDialog`. "Cerrar sesión" vuelve al login (ciclo en `App.xaml.cs`).
- `ContenedorDatos` agrupa las clases `Dato*` y se pasa a `MainWindow` y a las vistas.
- Ojo al copiar archivos: **no duplicar la carpeta `Utilidades`** dentro de `Modelos` (ya causó errores CS0101/CS0111).

## Base de datos
Esquema en `Sql/01_esquema_lacasadepapa.sql` (leerlo antes de tocar datos). Tablas: version_esquema, configuracion, usuarios, categorias, productos, mesas, cuentas, consumos, pagos, movimientos_inventario, cortes, bitacora.
- `02_datos_ejemplo_lacasadepapa.sql` son datos **de ejemplo**, no reales.
- Claves de `configuracion`: nombre_negocio, hora_corte_dia=23:00, pin_max_intentos=5, pin_bloqueo_minutos=1, respaldo_alerta_horas=24, moneda.
- El esquema usa CHECKs y un índice único generado (una sola mesa abierta con el mismo nombre; el nombre se puede reutilizar tras cerrarla). No debilitarlos: la app no es la única barrera.

## Convenciones del negocio
- **Dinero:** `DECIMAL(10,2)` en BD y `decimal` en C#. Nunca `double`. **Cantidades enteras.**
- **Nada se borra.** Se usan estados: usuarios/productos activo/inactivo, consumos activo/cancelado, cuentas abierta/cerrada/cancelada, mesas **solo** abierta/cerrada (lo dice el esquema, que manda: "cancelada" aplica a cuentas y consumos, no a mesas). Cancelar exige **motivo**.
- Los **consumos copian precio y costo** del producto al capturarse; cambiar el precio después no altera cuentas pasadas.
- **Propina libre** (monto que decida el cliente), con método de propina; se permite pago mixto (efectivo/tarjeta Clip).
- **PIN:** hash PBKDF2-SHA256 con sal, formato `pbkdf2$120000$sal$hash`. Bloqueo tras 5 intentos fallidos por 1 minuto (valores en `configuracion`).
- **Bitácora:** registrar acciones relevantes (altas, cambios de precio/costo con detalle, cancelaciones, cambios de PIN, activar/desactivar).
- **Día de operación:** el corte es a las 23:00. Solo define cuándo corta el día, **no** la hora de cierre del negocio.
- **Transacciones:** toda operación que toque varias tablas va en una transacción (Dapper en las clases `Dato*`; a futuro se pueden pasar a procedimientos almacenados).
- **Errores:** nunca tragarse excepciones. Reglas de negocio → `ReglaNegocioException` (su mensaje se muestra al usuario). Cualquier otra excepción → mensaje genérico en UI y detalle con `Registro.Error(contexto, ex)` (archivo diario en `Logs/` junto al ejecutable; no depende de MySQL). Nunca mostrar `ex.Message` salvo de `ReglaNegocioException`.
- Validar reglas **antes** de pedir confirmaciones al usuario (ej.: "No puedes desactivarte a ti mismo" debe salir antes del diálogo "¿Desactivar a X?").

## Modelo de mesas y cuentas
- No hay mapa fijo de mesas. Una mesa se **abre con nombre + nombre de la primera cuenta**. La pantalla principal es la lista de mesas abiertas.
- Una mesa puede tener varias cuentas (ej.: grupo de 10 con 3-4 cuentas que pagan por separado).
- Se pueden **mover consumos** entre cuentas. El cobro es por cuenta, al final.

## Roles (Fase 1)
- **Cajero:** abre mesas y cuentas, captura comandas, mueve consumos, cobra. Solo ve la pestaña Mesas.
- **Dueño:** todo lo anterior + cancelar (siempre con el PIN del dueño, aunque lo pida el cajero) + productos y precios + usuarios + reportes/resumen + revisar respaldos.

## Paleta (del sticker "La Casa de Papá")
| Uso | Color |
|---|---|
| Fondo | `#F5E0B2` |
| Tarjeta | `#FBF3E0` |
| Campo de texto | `#FFFDF7` |
| Acción (azul) | `#2F5373` (hover `#3A6489`, press `#264559`) |
| Éxito (verde) | `#4F7242` |
| Peligro (terracota) | `#A4534D` (hover `#8E4540`, press `#7A3A36`) |
| Borde dorado | `#B98A3E` (**nunca para texto**) |
| Texto | `#3B2F2A` |
| Texto suave | `#7A6E64` |
| Decisión | `#8FA9B8` |
| Deshabilitado | `#B9B0A0` |
| Fila hover | `#F1E6CC` |
Los colores viven en `Recursos/Colores.xaml` y los estilos (BotonNavegacion, BotonBarra, BotonPeligro, BotonSecundario...) en `Recursos/Estilos.xaml`. No poner colores sueltos en las vistas.

## Fases
- **Fase 1:** login con PIN, lista de mesas abiertas, cuentas, captura por botón / buscador / escáner, mover y cancelar consumos, cobro (propina libre, mixto, Clip manual), productos, resumen del día, respaldo a USB revisado por el dueño.
- **Fase 2:** inventario (entradas con escáner), dividir producto, corte formal, alertas de stock.
- **Fase 3:** pedidos desde el celular, en sitio web visible solo en la red local, que se ven en la app WPF. Sin decidir aún si lo usan clientes o meseros.

## Estado actual
- **Hecho y probado en la máquina de Dariel:** login (incluye creación del primer dueño y bloqueo por intentos), marco principal con pestañas, pantalla de Usuarios (crear cajero, cambiar PIN, activar/desactivar). El aviso "No puedes desactivarte a ti mismo" ya sale antes del diálogo de confirmación.
- **Pendiente de hacer:** pantalla de Productos (Modelos/Producto.cs, Datos/DatoProducto.cs, Vistas/VistaProductos con buscador sin acentos/mayúsculas, formulario nombre/categoría/precio/costo/código, alta y edición solo dueño, nombre y código únicos, categoría que se crea si no existe, bitácora de cambios de precio y costo, activar/desactivar) y `ContenedorDatos`.
- **Siguiente:** Mesas/cuentas/captura/mover/cancelar (MVVM), cobro, resumen del día, respaldo a USB con verificación.
- **Cosmético pendiente:** estilizar el ComboBox del login, agrandar el texto de introducción, el panel derecho de Usuarios requiere scroll.
- Por verificar: que el cajero solo vea Mesas, que la bitácora registre, y el prefijo `pbkdf2$` de los PIN.

## Pendientes de negocio (no inventar)
- Lista real de productos y precios.
- Archivo original del logo.
- Manejo de cortesías.
- Si el cajero ve o no el Resumen del día (hoy: no).
- Procedimiento escrito del dueño si MySQL no arranca.
- Pedidos desde el celular: clientes o meseros.

## Seguridad
- `root` / `root1234` en `appsettings.json` es **solo para desarrollo**. En producción: usuario limitado `lacasadepapa_app` con SELECT/INSERT/UPDATE/EXECUTE y contraseña fuerte para root.
- **`appsettings.json` no se sube a git** (está en `.gitignore`).

## Cómo trabajar aquí
- Compilar siempre al terminar un cambio (`dotnet build`) y corregir errores antes de decir que está listo.
- Cambios pequeños y revisables; un commit por pantalla o función, con mensaje en español.
- Si una decisión de negocio no está aquí, preguntar en vez de suponer.
