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
- **Versión de MySQL:** producción usa **8.4 LTS**, probada con **8.4.13** el 2026-12-23. La máquina de Dariel sigue en 8.0.46, también probada. 9.x no se ha probado.
- Cadena de conexión en `appsettings.json` (Copiar en el directorio de salida: "Copiar si es posterior").

## Estructura
```
Modelos/       clases de datos (Usuario, Producto, ...)
Datos/         clases Dato* (DatoUsuario, DatoProducto...), DatabaseHelper, ContenedorDatos
Logica/        reglas de negocio (ServicioRespaldo)
Vistas/        Windows y UserControls (LoginWindow, VistaUsuarios, VistaProductos, VistaResumen...)
ViewModels/    solo para pantallas complejas
Utilidades/    HashPin, SesionUsuario, ReglaNegocioException, Registro
Recursos/      Colores.xaml, Estilos.xaml, logo.png, logo.ico
Sql/           01_esquema_lacasadepapa.sql, 02_datos_ejemplo_lacasadepapa.sql, 03_menu_real.sql, 04_metodo_transferencia.sql, 05_usuario_app.sql, limpiar_operacion.sql, pruebas_mesas.sql, pruebas_resumen.sql, RESTAURAR_RESPALDO.txt
Properties/PublishProfiles/Produccion.pubxml   publicación para la laptop del negocio
lacasadepapa.Pruebas/   pruebas automáticas (xUnit v3 + FlaUI); no se publica. Guía: su LEEME.txt
docker-compose.yml, .env.ejemplo, global.json   solo desarrollo y pruebas
INSTALACION.txt   guía de instalación en lenguaje sencillo
```
- Piezas compartidas que ya existen (reutilizarlas, no duplicarlas):
  - `ViewModels/BaseViewModel` (INotifyPropertyChanged), `ComandoRelay`, `ComandoAsync`.
  - `ViewModels/IDialogos` + `Vistas/DialogosWpf`: el ViewModel pide confirmaciones sin depender de WPF.
  - `Datos/ApoyoDatos`: `LimpiarNombre` (trim + máx. 60), `ExigirUsuarioActivoAsync`, `ExigirDuenoAsync` (con el mensaje de cada pantalla; `DatoUsuario` y `DatoProducto` aún tienen su copia privada), `RegistrarBitacoraAsync` (corta el detalle a 500).
  - `Utilidades/DiaOperacion`: a qué día de operación pertenece un momento y su rango, según la hora de corte.
  - `Utilidades/TextoBusqueda.Normalizar`: buscadores sin acentos ni mayúsculas ("Café" = "cafe").
  - `Vistas/VistaPendiente`: marcador para pestañas aún no construidas.
  - `Vistas/IConfirmaSalida`: una pantalla con trabajo sin guardar; `MainWindow` le pregunta antes de cambiar de pestaña, cerrar sesión o salir.
  - `Utilidades/DetectorEscaner`: distingue escaneo de tecleo por la velocidad entre teclas (sin WPF).
  - `ViewModels/Formato`: `Dinero` (es-MX) y `Piezas` ("1 producto" / "3 productos").
- `appsettings.ejemplo.json` sí va en git: plantilla para crear `appsettings.json` (`ConnectionStrings:Default` y, opcionales, `Escaner:UmbralMs`, `Respaldo:CarpetaMySql` y `Respaldo:CarpetaLocal`).
- `Registro.Aviso` escribe notas que no son errores en `Logs/avisos_AAAA-MM-DD.log` (hoy, las pausas medidas del escáner).
- `Sql/pruebas_resumen.sql` es **solo para pruebas, nunca en producción**: crea cobros y cancelaciones del 21 al 23 nov 2026 alrededor de las 23:00, con productos inactivos `[PRUEBA RESUMEN]`, y trae en comentarios lo que debe mostrar el resumen. No se puede quitar desde la app: usarlo en una copia de la base.
- `Sql/pruebas_mesas.sql` es **solo para pruebas en desarrollo, nunca en producción**: crea la mesa "Prueba SQL" y prueba a mano consumo activo, cancelación con motivo y cuenta cerrada con pago (todo marcado `[PRUEBA SQL]`).
- **Una sola `MainWindow`** con un `ContentControl` que cambia UserControls (no Pages). Barra superior con pestañas (RadioButtons): Mesas, Productos, Resumen del día, Usuarios. Según el rol se ocultan pestañas.
- El login es una `Window` que se muestra con `ShowDialog`. "Cerrar sesión" vuelve al login (ciclo en `App.xaml.cs`).
- `ContenedorDatos` agrupa las clases `Dato*` y se pasa a `MainWindow` y a las vistas.
- Ojo al copiar archivos: **no duplicar la carpeta `Utilidades`** dentro de `Modelos` (ya causó errores CS0101/CS0111).

## Base de datos
Esquema en `Sql/01_esquema_lacasadepapa.sql` (leerlo antes de tocar datos). Tablas: version_esquema, configuracion, usuarios, categorias, productos, mesas, cuentas, consumos, pagos, movimientos_inventario, cortes, bitacora.
- `02_datos_ejemplo_lacasadepapa.sql` son datos **de ejemplo**, no reales.
- `03_menu_real.sql` carga el menú real (30 productos). Corre una sola vez: se detiene si ya hay un `carga_menu` en la bitácora. Desactiva los productos "(ejemplo)" y las categorías sin productos activos.
- `04_metodo_transferencia.sql` sube una base de la versión 1 a la 2 (pagos por transferencia, un pago por método en cada cuenta). `01_esquema` ya crea la versión 2. Todo cambio de esquema: script numerado nuevo + `version_esquema` + `01` al día.
- `05_usuario_app.sql` crea (o repone) el usuario limitado; se niega si la contraseña sigue en `CAMBIAR_AQUI`. **No guardar el script con la contraseña escrita.**
- Los scripts 03 y 05 borran su procedimiento también cuando se niegan: el handler guarda el motivo en `@error_script`, se hace el `DROP` y luego `UUID_TO_BIN(@error_script)` muestra el error (con NULL no hace nada). Un procedimiento no puede borrarse a sí mismo. `04` y `limpiar_operacion` siguen sin handler.
- `limpiar_operacion.sql` borra la operación de prueba **una sola vez**, antes de la primera venta real. Pide `@confirmo = 'SI'` y se niega si la bitácora ya tiene `limpiar_operacion`: no quitar esa barrera.
- Categorías inactivas: no salen en el ComboBox de Productos; al guardar un producto con el nombre de una inactiva, se reactiva en vez de crear otra.
- Claves de `configuracion`: nombre_negocio, hora_corte_dia=23:00, pin_max_intentos=5, pin_bloqueo_minutos=1, respaldo_alerta_horas=24, moneda.
- El esquema usa CHECKs y un índice único generado (una sola mesa abierta con el mismo nombre; el nombre se puede reutilizar tras cerrarla). No debilitarlos: la app no es la única barrera.

## Convenciones del negocio
- **Dinero:** `DECIMAL(10,2)` en BD y `decimal` en C#. Nunca `double`. **Cantidades enteras.**
- **Nada se borra** (única excepción: `Sql/limpiar_operacion.sql`, antes de producción). Se usan estados: usuarios/productos activo/inactivo, consumos activo/cancelado, cuentas abierta/cerrada/cancelada, mesas **solo** abierta/cerrada (lo dice el esquema, que manda: "cancelada" aplica a cuentas y consumos, no a mesas). Cancelar exige **motivo**.
- Los **consumos copian precio y costo** del producto al capturarse; cambiar el precio después no altera cuentas pasadas.
- **Propina libre** (monto que decida el cliente), con método de propina; se permite pago mixto (efectivo, tarjeta Clip y transferencia). Ver "Cobro".
- **PIN:** hash PBKDF2-SHA256 con sal, formato `pbkdf2$120000$sal$hash`. Bloqueo tras 5 intentos fallidos por 1 minuto (valores en `configuracion`).
- **Bitácora:** registrar acciones relevantes (altas, cambios de precio/costo con detalle, cancelaciones, cambios de PIN, activar/desactivar). Nombres de `accion` en uso (snake_case, reutilizarlos):
  - usuarios: `crear_usuario`, `cambiar_pin`, `activar_usuario`, `desactivar_usuario`, `bloqueo_pin`
  - productos: `crear_categoria`, `activar_categoria` (al guardar un producto en una categoría inactiva), `carga_menu` (script 03), `crear_producto`, `editar_producto`, `cambiar_precio`, `cambiar_costo`, `activar_producto`, `desactivar_producto`
  - mesas: `abrir_mesa`, `agregar_cuenta`, `quitar_cuenta` (entidad `cuentas`; detalle con cuenta, mesa y motivo), `cerrar_cuenta_vacia`, `cerrar_mesa`
  - consumos: `capturar_consumos` (entidad `cuentas`; detalle con mesa, cuenta, "2× Cerveza, 1× Tacos" y total)
  - cobro: `cobrar_cuenta` (entidad `cuentas`; detalle con mesa, cuenta, total, cada pago y propina con su método)
  - corregir consumos: `mover_consumos` (entidad `cuentas`, la de origen; detalle con mesa, origen, destino, productos y total; si no cabe en 500 caracteres se reparte en varios registros), `cancelar_consumo` (entidad `consumos`; el usuario es quien lo pidió; detalle con quién autorizó, cantidad, monto y motivo)
- **Día de operación:** el corte es a las 23:00 (`hora_corte_dia`). Solo define cuándo corta el día, **no** la hora de cierre del negocio. El día D va de D−1 23:00 a D 22:59:59 (`DiaOperacion`). Con un corte antes del mediodía, iría de D a D+1.
- **Transacciones:** toda operación que toque varias tablas va en una transacción (Dapper en las clases `Dato*`; a futuro se pueden pasar a procedimientos almacenados).
- **Leer después de bloquear:** en InnoDB la primera lectura normal de la transacción (p. ej. `ExigirUsuarioActivoAsync`) fija la "foto" de la base. Tras esperar un `FOR UPDATE`, una lectura normal o una subconsulta sigue viendo esa foto vieja. Todo conteo o suma que decida algo después de un bloqueo lleva `FOR SHARE`/`FOR UPDATE` propio, o el bloqueo va antes de cualquier lectura. Así lo hacen `DatoPago`, `DatoMesa.CerrarAsync` y `DatoCuenta.QuitarAsync`; `DatoUsuario.CambiarActivoAsync` bloquea primero a los dueños, y `DatoProducto.GuardarAsync`, las categorías (el nombre de producto no tiene índice único).
- **Errores:** nunca tragarse excepciones. Reglas de negocio → `ReglaNegocioException` (su mensaje se muestra al usuario). Cualquier otra excepción → mensaje genérico en UI y detalle con `Registro.Error(contexto, ex)` (archivo diario en `Logs/` junto al ejecutable; no depende de MySQL). Nunca mostrar `ex.Message` salvo de `ReglaNegocioException`.
- Validar reglas **antes** de pedir confirmaciones al usuario (ej.: "No puedes desactivarte a ti mismo" debe salir antes del diálogo "¿Desactivar a X?").

## Modelo de mesas y cuentas
- No hay mapa fijo de mesas. Una mesa se **abre con nombre + nombre de la primera cuenta**. La pantalla principal es la lista de mesas abiertas.
- Una mesa puede tener varias cuentas (ej.: grupo de 10 con 3-4 cuentas que pagan por separado).
- Se pueden **mover consumos** entre cuentas. El cobro es por cuenta, al final.
- Una mesa **solo es abierta o cerrada**; "cancelada" aplica a cuentas y consumos, nunca a mesas. Una mesa abierta por error se cierra vacía.
- **La mesa no se cierra sola:** la cierra el cajero (o el dueño) a mano, aunque todas sus cuentas estén pagadas.
- No se puede cerrar una mesa con cuentas abiertas que tengan consumos activos (sin cobrar). Las cuentas abiertas sin consumos activos (vacías o con todo cancelado) pasan a `cerrada` con total $0 al cerrar la mesa y queda en bitácora.
- Cuenta `cerrada` = pagada. En el detalle de la mesa se ven atenuadas con la etiqueta "Pagada", después de las abiertas.
- **Quitar cuenta:** una cuenta abierta sin consumos activos (vacía o con todo cancelado) muestra "Quitar cuenta" en lugar de "Cobrar". Confirma "¿Quitar la cuenta «X» de la mesa «Y»?", sin PIN; cajero y dueño. Pasa a `cancelada` (motivo "Cuenta agregada por error", `cancelada_por` = quien la quitó), deja de verse en el detalle (con sus cancelados, que siguen en el resumen) y libera el nombre. No se permite si es la única cuenta de la mesa sin cuentas pagadas: para eso está "Cerrar mesa". `DatoCuenta.QuitarAsync` bloquea mesa → cuenta y, si ya tiene consumos activos (otra ventana capturó), no la quita.
- Total de la mesa = consumos activos de sus cuentas no canceladas (no baja al cobrar una cuenta).
- Los nombres de mesa y cuenta siguen la intercalación de la BD: "Mesa 1", "mesa 1" y "Mésa 1" chocan.

## Captura de comandas
- En el detalle de la mesa, cada cuenta abierta tiene "Capturar": el panel derecho pasa a la captura de esa cuenta (la lista de mesas sigue a la izquierda). "Listo" regresa al detalle. Cajero y dueño pueden capturar.
- Las pestañas de categoría son **botones** (`ItemsControl` + estilo `PestanaCategoria`, `CategoriaCapturaViewModel.SeleccionarCommand`/`EsSeleccionada`) que no toman el foco, para que el buscador y el escáner lo conserven. No usar `ListBox`: un `ListBoxItem` con `Focusable="False"` no cambia la selección al hacer clic (ya pasó: solo se veía la primera categoría).
- Se agrega por botón (pestañas de categoría, solo productos activos), buscador (sin acentos ni mayúsculas; Enter agrega el resaltado o el primero; flechas cambian el resaltado; Esc limpia) o escáner.
- Cada clic o escaneo suma 1; si el producto ya está en la comanda en curso, sube su cantidad. Cantidades enteras, máximo 999 por renglón.
- La comanda en curso vive **en memoria** y se corrige libremente con + y − (− en 1 quita el renglón). Solo "Confirmar comanda" guarda, en una transacción (`DatoConsumo.ConfirmarComandaAsync`): bloquea mesa y cuenta (`FOR UPDATE`, mismo orden que cerrar mesa), exige que sigan abiertas, copia precio y costo actuales, y escribe `capturar_consumos` en la bitácora.
- **Un renglón por producto por comanda confirmada.** Si después se confirma otra comanda con el mismo producto, va en otro renglón (conserva hora y usuario de cada captura).
- Si un producto se desactivó antes de confirmar: no se guarda nada y se avisa. Si **cambió el precio** antes de confirmar: no se guarda nada, se avisa y la comanda se actualiza al precio nuevo para revisar el total y volver a confirmar.
- Confirmar y Descartar se deshabilitan con la comanda vacía; Confirmar se bloquea mientras guarda (doble clic no guarda dos veces). Al guardar: mensaje verde "Comanda guardada: 3 productos, $180.00." y regresa al detalle con el total actualizado.
- Ya confirmado, un consumo **no se modifica** en la captura: corregirlo es mover o cancelar (ver "Mover y cancelar consumos").
- Salir con comanda sin confirmar (Listo, otra mesa, abrir mesa, otra pestaña, cerrar sesión, cerrar la ventana) pregunta si se descarta.
- Sin notas por consumo: la cocina usa la comanda en papel.

### Escáner (Steren en modo teclado)
- `VistaMesas` escucha `PreviewTextInput`/`PreviewKeyDown` de la **ventana** mientras la pantalla de Mesas está cargada (en Productos el escáner escribe en su campo como siempre).
- Es escaneo si 4+ caracteres llegan con ≤ `UmbralMs` entre cada uno y el Enter igual de rápido. Predeterminado 30 ms; se ajusta en `appsettings.json` → `"Escaner": { "UmbralMs": 30 }` (5 a 200) sin recompilar. Cada escaneo detectado, y cada probable intento no detectado, deja una línea con las pausas medidas en `Logs/avisos_*.log`.
- El Enter de un escaneo **siempre se consume** (no pulsa el botón enfocado ni dispara "Agregar cuenta") y el campo con foco recupera el texto que tenía antes de la ráfaga.
- Con la captura abierta: código de producto activo suma 1; si no existe o está inactivo, mensaje en la franja y no agrega nada. Con la captura cerrada, el escaneo se ignora en silencio.

## Cobro
- Por cuenta: "Cobrar" (cuentas abiertas con consumos activos) cambia el panel derecho al cobro (`CobroViewModel`); "Volver" regresa. Cajero y dueño pueden cobrar.
- Métodos (`MetodoPago`): `efectivo`, `tarjeta` (Clip) y `transferencia`. Máximo **un pago de cada método por cuenta** (índice único `uq_pagos_cuenta_metodo`). Los pagos deben sumar **exactamente** el total de la cuenta.
- "Todo" pone la cuenta entera en un método y vacía los demás; "Resto" completa lo que falta.
- **Propina:** monto libre en un solo método, aunque ese método no pague la cuenta. Si toda la cuenta va en un método, se propone ese. Se guarda en una sola fila de `pagos`: **sumarla por `metodo_propina`, no por `metodo`**.
- **"Pagó con"** aparece si se recibe efectivo y debe cubrir efectivo + propina en efectivo. Cambio = pagó con − (efectivo + propina en efectivo). Vacío = efectivo exacto. No se guarda en la base.
- **Cada medio muestra lo que se recibe de verdad** (pago + propina si va por ahí), en pantalla y en la confirmación: "Cobrar en terminal Clip: $260.00 (incluye propina $80.00)". También si el medio solo lleva la propina.
- **Transferencia:** el sistema no la verifica; la confirmación pregunta "¿Ya verificaste que llegó la transferencia de $X?" (X incluye la propina por transferencia).
- **Un cobro no se puede deshacer:** antes de guardar se confirma el desglose.
- `DatoPago.CobrarAsync` guarda en una transacción: bloquea mesa y cuenta, recalcula el total y, si cambió mientras se cobraba, no guarda nada y actualiza la pantalla.
- Salir con montos escritos pregunta si se descartan. Un escaneo durante el cobro se ignora.

## Mover y cancelar consumos
- En el detalle de la mesa, un clic marca un consumo de una cuenta **abierta**; solo se marca en una cuenta a la vez. Con algo marcado, la barra con "Mover a…" y "Cancelar consumo" ocupa el lugar de "Nueva cuenta" y "Cerrar mesa" (`MesasViewModel.CuentaConSeleccion`). Esas acciones quedan `Hidden`, no `Collapsed`, para que los renglones no se muevan bajo el cursor.
- Cada acción abre su panel (`MoverConsumosViewModel`, `CancelarConsumoViewModel`) en lugar del detalle, como la captura y el cobro. Salir de estos dos **no pregunta**: solo se pierde la selección.
- **Dividir:** si se eligen menos piezas de las que tiene el renglón, el original se queda con el resto y se crea uno nuevo con lo movido o cancelado, que copia precio, costo, hora, quién capturó, folio y nota. No se juntan renglones iguales en el destino.
- **Mover** (cajero y dueño): uno o varios consumos, solo entre cuentas abiertas de la **misma mesa**. Entre mesas distintas no está permitido.
- **Cancelar:** un renglón (grupo) a la vez, con motivo (tres rápidos u "Otro" con texto) y **siempre** el PIN de un dueño activo, aunque el dueño esté en sesión. El PIN es la confirmación. No se puede deshacer ni hacer en una cuenta pagada.
- `DatoUsuario.ValidarPinDuenoAsync` valida el PIN con los mismos intentos y bloqueo que el login (bloquearse aquí también bloquea el login). Va **antes** y aparte de la transacción de cancelar, para que el intento fallido siempre se cuente.
- Los cancelados se ven al final de su cuenta, tachados y con su motivo; no suman ni salen en el cobro. `ListarActivosPorMesaAsync` y `ListarCanceladosPorMesaAsync` van separados a propósito.
- **Agrupar al mostrar (solo visual):** en el detalle y en el cobro, `ConsumoViewModel.Agrupar` junta en un renglón los consumos con el mismo producto, precio unitario y estado (los cancelados, además, con el mismo motivo): "2× Cerveza 1 Litro $140.00". En la base siguen separados. Si el precio cambió entre comandas, van en renglones distintos.
- Mover y cancelar trabajan sobre el renglón agrupado: se eligen de 1 al total del grupo y `LineaCantidadViewModel.ARenglones` toma las piezas de los consumos **más recientes** primero (divide el último si hace falta). Manda **todos** los consumos del grupo con la cantidad que se vio (los que no se tocan, con 0) para que `BloquearConsumosAsync` detecte cualquier cambio. Cancelar un grupo escribe un `cancelar_consumo` **por cada consumo cancelado** (el resumen saca de ahí quién lo pidió); `mover_consumos` junta el detalle por producto ("2 de 3× Cerveza").
- `DatoConsumo.MoverAsync`/`CancelarAsync` bloquean mesa → cuentas (por id) → consumos. Si algo cambió desde que se mostró (pagada, movido, cancelado, otra cantidad) lanzan `ConsumosCambiadosException`: no se guarda nada, se cierra el panel y se recarga.

## Resumen del día
- Pantalla simple (`VistaResumen`, code-behind), solo lectura y solo dueño: pestaña oculta y `ExigirDuenoAsync` en `DatoResumen`. Consultarla no se registra en la bitácora.
- Abre en el día actual según la hora de **MySQL** (`NOW()`). Tiene ←, →, selector de fecha y "Hoy"; no deja ir a días futuros, y si se escribe una fecha futura, avisa y regresa. Arriba muestra el rango exacto.
- Todas las consultas van en una transacción de solo lectura, así que todo sale de la misma foto de la base.
- **Lo vendido cuenta por la hora del cobro**, no la de captura. Una cuenta va completa al día de su **primer** `pagado_en`, para que un cobro guardado a las 22:59:59 y 23:00:00 no quede partido.
- Vendido = pagos sin propina. Por método, separados efectivo, Clip y transferencia. Propinas sumadas por `metodo_propina`. Efectivo en caja = efectivo cobrado + propinas en efectivo (informativo; el conteo de caja es Fase 2).
- Productos: consumos activos de las cuentas cobradas en el día, ordenados por monto, con precio y costo copiados al capturar. Ganancia = venta − costo. Si alguno tiene costo 0, aviso en terracota con la lista (N = productos distintos). Si la venta por productos no coincide con lo cobrado, también avisa.
- Cancelaciones por `cancelado_en`. Quién lo pidió sale de la bitácora `cancelar_consumo`; quién autorizó, de `cancelado_por`.
- "Pendiente ahora" (mesas abiertas y cuentas sin cobrar) solo aparece en el día actual.

## Respaldo a USB
- Botón "Respaldo" en la barra superior (cajero y dueño) → `RespaldoWindow` (simple, code-behind). El historial solo lo ve el dueño. La barra inferior muestra el último respaldo, en terracota si pasó de `respaldo_alerta_horas`.
- Se guardan **dos copias**: en `C:\LaCasaDePapa\Respaldos` (fija; se conservan las últimas 30, solo se quitan archivos con el nombre exacto del sistema) y en la USB. Son independientes: si una falla se intenta la otra. Sin USB queda la local y avisa "Falta copiar a la USB".
- **El respaldo vencido solo cuenta los que llegaron a la USB** (`respaldo_usb`).
- Al **salir del sistema** con el respaldo vencido (cerrar `MainWindow` o el login) se ofrece hacerlo, con `RespaldoWindow.PermiteSalir`: Sí (si no quedó ninguna copia, no sale; con la local basta), No (sale) o Cancelar. "Cerrar sesión" no pregunta: vuelve al login. Desde el login no hay sesión: se permite y la bitácora queda sin usuario. En el primer uso o sin conexión no se ofrece.
- `Logica/ServicioRespaldo`: `mysqldump` (se ubica con `@@basedir`) a un temporal → revisa la marca final y que estén todas las tablas → copia a cada destino como `.parcial` → compara SHA-256 leyendo del dispositivo, sin caché → le pone su nombre `.sql`. El temporal siempre se borra.
- Se verifica el **archivo**, no se prueba restaurarlo. Restauración probada a mano el 2026-12-23: las 12 tablas idénticas a la base real. Pasos para el dueño en `Sql/RESTAURAR_RESPALDO.txt` (siempre en una base nueva: el volcado trae `DROP TABLE` y encima de `lacasadepapa` la reemplazaría).
- En la USB (`Respaldos La Casa de Papá/lacasadepapa_AAAA-MM-DD_HHmmss.sql`) **nunca se borran respaldos anteriores**; avisa si queda poco espacio.
- Solo memorias extraíbles: los discos externos aparecen como fijos y no se listan. Con varias memorias se elige a mano.
- El `.sql` **no va cifrado** y no trae `CREATE DATABASE`: se restaura sobre una base vacía. Si se agregan procedimientos almacenados, añadir `--routines` y sus permisos.
- Bitácora (entidad `respaldos`): `respaldo_usb` (de aquí sale el último respaldo), `respaldo_local` (falta copiar a la USB) y `respaldo_fallido`.

## Roles (Fase 1)
- **Cajero:** abre mesas y cuentas, captura comandas, mueve consumos, cobra. Solo ve la pestaña Mesas. También puede hacer el respaldo a USB.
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

### Logo
- `logo.png` **no tiene transparencia real** (los cuadritos del fondo son parte de la imagen). `BrushLogo` y el estilo `LogoCircular` (`Estilos.xaml`) recortan el sello en círculo; el `Viewbox` del recorte está **ajustado a esta imagen**: si se cambia el archivo, ajustarlo y regenerar `logo.ico`.
- Usos: login (180 px; 72 px en "Primer uso" para que quepa en pantallas de 768), ícono de las ventanas y del `.exe`, y marca de agua en `MainWindow` (opacidad 0.07, sin clics).
- La marca de agua casi no se ve detrás de las tarjetas y **así se queda**: no hacer translúcidas las tarjetas.

## Fases
- **Fase 1:** login con PIN, lista de mesas abiertas, cuentas, captura por botón / buscador / escáner, mover y cancelar consumos, cobro (propina libre, mixto, Clip manual), productos, resumen del día, respaldo a USB revisado por el dueño.
- **Fase 2:** inventario (entradas con escáner), dividir producto, corte formal, alertas de stock.
- **Fase 3:** pedidos desde el celular, en sitio web visible solo en la red local, que se ven en la app WPF. Sin decidir aún si lo usan clientes o meseros.

## Producción
- Publicar: `dotnet publish -p:PublishProfile=Produccion` → `bin\Produccion\LaCasaDePapa` (Release, win-x64, self-contained: no necesita .NET instalado; unos 145 MB). Sin recorte de código: WPF no lo admite.
- La publicación lleva `appsettings.ejemplo.json`, `INSTALACION.txt` y, en `Sql/`, los scripts 01, 03, 05, `limpiar_operacion` y `RESTAURAR_RESPALDO.txt`. **Nunca** el `appsettings.json` de desarrollo (`CopyToPublishDirectory=Never`).
- En la laptop va en `C:\LaCasaDePapa\Sistema` (no en Archivos de programa: escribe en `Logs/`).
- Datos iniciales: restaurar un respaldo de la base de Dariel → `limpiar_operacion` → `05` (conserva costos y productos agregados a mano). Alternativa desde cero: `01` → `05` → crear al dueño en la app → `03` (el 03 exige un dueño activo).
- La ventana mide mínimo 1100×600: en 1366×768 la escala de Windows debe ser 100%.
- Para probar scripts sin tocar la base real: un `mysqld` temporal en otro puerto con su propia carpeta de datos, donde la base también se llama `lacasadepapa`.

- Probado en 8.4.13 (dos instancias temporales): scripts 01, 03, 05 y `limpiar_operacion`, respaldo con el `mysqldump` 8.4 y su restauración, y 21 operaciones con el usuario limitado, tanto restaurando un respaldo hecho en 8.0 como desde cero. Restaurar en 8.0 un respaldo hecho en 8.4 también funciona (y al revés), con las 12 tablas idénticas (2026-12-26).
- En 8.4 el servicio se llama `MySQL84` y ya no hay instalador único: servidor y Workbench van por separado.

## Pruebas automáticas
- Proyecto `lacasadepapa.Pruebas`. Categorías: `Logica`, `Datos`, `ViewModels`, `Scripts`, `Migracion`, `Pantallas`. Por defecto usa MySQL 8.4 en Docker (3308 copia real, 3309 desde cero); con `LACASA_DESTINO=mysql80`, la 8.0 de desarrollo.
- En 3308, 3309 y 3310 la base **se borra y se recrea**; en la 8.0 de desarrollo nunca, pero quedan datos "ZZ": respaldarla antes.
- `Pantallas` toma el mouse y el teclado: se omite salvo con `LACASA_PANTALLAS=1`. **Avisar a Dariel antes de correrla.**
- Docker es solo para desarrollo; la palapa usa MySQL 8.4 nativo. `Sql/backup*.sql`, `.env` y cualquier volcado con datos reales nunca van a git.
- Última corrida (2026-12-26): 365 de 365 (140 en 8.4, 140 en 8.0, 83 de lógica y 2 de migración). Las 4 de pantallas pasaron antes de las correcciones de concurrencia, montos y productos; falta repetirlas.

## Estado actual
- **Hecho y probado en la máquina de Dariel:** login (incluye creación del primer dueño y bloqueo por intentos), marco principal con pestañas, pantalla de Usuarios (crear cajero, cambiar PIN, activar/desactivar). El aviso "No puedes desactivarte a ti mismo" ya sale antes del diálogo de confirmación. Pantalla de Productos y `ContenedorDatos`. Pantalla de Mesas paso 1 (MVVM: `ViewModels/MesasViewModel`, `Datos/DatoMesa` y `DatoCuenta`): lista de mesas abiertas, abrir mesa con primera cuenta, agregar cuentas, cerrar mesa.
- **Script de pruebas** `Sql/pruebas_mesas.sql` creado para probar a mano el cierre de mesas antes de que existan captura, cancelación y cobro.
- **Hecho y probado a mano:** captura de comandas: botón "Capturar" por cuenta, panel de captura (categorías, buscador, escáner, comanda con + y −), confirmar en una transacción, consumos confirmados visibles en el detalle de cada cuenta, pregunta antes de salir con comanda sin confirmar. Por confirmar: prueba con el Steren real y calibración del umbral.
- **Menú real cargado** en la base de Dariel con `Sql/03_menu_real.sql`. Los 27 productos nuevos tienen **costo $0**: falta que el dueño los capture.
- **Logo integrado** en login, marca de agua e ícono.
- **Hecho y probado a mano:** cobro por cuenta (efectivo con cambio, Clip, transferencia, mixto y propina). Requiere la base en versión 2 (`Sql/04_metodo_transferencia.sql`).
- **Mover y cancelar consumos** ya están en master.
- **Hecho y probado a mano:** resumen del día (ya en master).
- **Hecho y probado a mano:** quitar cuenta vacía y agrupar consumos iguales al mostrarlos (ya en master).
- **Hecho, falta probar con una USB real:** respaldo a USB con verificación (rama `fase1-respaldo`).
- **Hecho y probado en MySQL temporales (8.0.46 y 8.4.13):** usuario limitado, limpieza y publicación (rama `fase1-produccion`, sale de `fase1-respaldo`). Falta instalar en la laptop del negocio siguiendo `INSTALACION.txt`.
- **Hecho y probado:** pruebas automáticas y corrección de los errores que encontraron (rama `fase1-pruebas`, sin push).
- **Siguiente:** unir `fase1-pruebas` → probar el respaldo con USB → instalar → pendientes cosméticos y por verificar de la Fase 1.
- **Cosmético pendiente:** estilizar el ComboBox del login, agrandar el texto de introducción, el panel derecho de Usuarios requiere scroll. En el cobro: confirmación más grande y con los colores del sistema (hoy es un `MessageBox`), y quitar el "Recibir en efectivo" repetido (sale bajo el renglón Efectivo y bajo "Pagó con").
- Verificado con pruebas automáticas: el cajero solo ve Mesas, la bitácora registra y los PIN llevan el prefijo `pbkdf2$`.

## Pendientes de negocio (no inventar)
- Costos reales de los productos del menú (hoy en $0).
- Archivo original del logo con fondo transparente (el actual no lo tiene).
- Manejo de cortesías (hoy una cuenta con consumos que suman $0 no se puede cobrar e impide cerrar la mesa).
- Corregir un cobro equivocado: requiere cambio al esquema, función del dueño con PIN.
- Si el cajero ve o no el Resumen del día (hoy: no).
- Procedimiento escrito del dueño si MySQL no arranca (restaurar un respaldo ya está en `Sql/RESTAURAR_RESPALDO.txt`).
- Pedidos desde el celular: clientes o meseros.
- Captura de consumos: ¿el cajero escribe el número de comanda en papel (`folio_comanda`, opcional en el esquema)? Hoy no se captura.

## Seguridad
- `root` / `root1234` en `appsettings.json` es **solo para desarrollo**. En producción: usuario limitado `lacasadepapa_app` (script 05) solo con SELECT/INSERT/UPDATE, y contraseña fuerte para root. Toda la app y el respaldo funcionan con esos permisos: no usar `DELETE`, DDL ni tablas temporales en el código. No hace falta otro usuario para respaldos. Si algún día hay procedimientos almacenados, añadir EXECUTE.
- **`appsettings.json` no se sube a git** (está en `.gitignore`).

## Cómo trabajar aquí
- Compilar siempre al terminar un cambio (`dotnet build`) y corregir errores antes de decir que está listo.
- Cambios pequeños y revisables; un commit por pantalla o función, con mensaje en español.
- Si una decisión de negocio no está aquí, preguntar en vez de suponer.
