# Comunicaciones entre la Subsecretaría y las empresas — Especificación funcional

Documento para **trasladar la sección «Comunicaciones» del sistema Plan Anual de Inversiones a otro sistema**. Describe qué hace, quién puede hacer qué, los datos, las reglas de negocio y cómo se calculan los estados, sin depender de nuestra tecnología (nuestro sistema es ASP.NET Core + PostgreSQL; nada de lo que sigue obliga a usarlos).

> Origen: pantalla `/plananual/Comunicaciones` · código en `ComunicacionService`, `ComunicacionesController` y la vista `Comunicaciones/Index` del repositorio `plananual`. Las reglas de este documento están cubiertas por pruebas automáticas.

## 1. Para qué sirve

Es el **registro del ida y vuelta** entre la Subsecretaría de Hidrocarburos (personal **Administrador**) y cada **empresa operadora** alrededor de su plan anual: notas y mails que se mandan, respuestas, pedidos y otorgamientos de prórroga, y las decisiones sobre el plan (observado, rechazado, aprobado).

Ideas que conviene mantener al migrarlo:

1. **Se registra siempre; el mail es opcional.** Lo que se manda por GDE o por mail se asienta acá. Enviar el mail desde el sistema es un extra, y si el mail falla el movimiento queda registrado igual.
2. **Una línea de tiempo por empresa y por convocatoria** (año del plan), del movimiento más reciente al más antiguo.
3. **Los plazos son parte de la comunicación**: una nota puede fijar un plazo de respuesta; una prórroga otorgada cambia el límite de presentación de *esa* empresa.
4. **La empresa también escribe**: contesta notas y pide prórroga desde su pantalla; la Subsecretaría ve esos movimientos marcados y recibe un aviso.
5. **Lo interno no se ve afuera**: un movimiento puede marcarse como interno y la empresa no lo ve.

## 2. Quién participa

| Actor | Cómo se identifica | Qué puede hacer |
|---|---|---|
| **Administrador** (Subsecretaría) | Usuario del portal con el módulo de Administración | Ver todas las empresas; registrar cualquier tipo de movimiento; rechazar el plan; enviar mails; marcar movimientos como internos |
| **Subsecretaría (consulta)** | Usuario del portal en rol de solo lectura | Ver la línea de tiempo de cualquier empresa y los resúmenes. **No modifica nada** |
| **Empresa** | Usuario del portal asociado a uno o más CUIT | Ver **solo** su empresa y solo lo marcado como visible; contestar notas; pedir prórroga |

Una empresa se identifica por su **CUIT** (11 dígitos) y razón social. La identidad, los permisos y la asociación usuario–CUIT vienen del sistema de usuarios del portal; las áreas (bloques) y razones sociales, del servicio de Legajos de Áreas. El otro sistema debe proveer lo equivalente.

## 3. Conceptos

- **Convocatoria (ciclo):** el plan de un año. Tiene `anio`, `fecha_limite` (límite general de presentación) y `fecha_prorroga` opcional (prórroga **general**). El **límite vigente** es `fecha_prorroga` si existe, y si no, `fecha_limite`. Todas las comunicaciones pertenecen a una convocatoria.
- **Movimiento:** una fila de la línea de tiempo. Hay dos orígenes:
  - **Registro:** lo cargó una persona (Administración o la empresa). Se guarda en la tabla de comunicaciones.
  - **Sistema:** el sistema lo deduce de otros datos (envíos del plan y pedidos de rectificación). **No se guarda como comunicación**: se calcula al mostrar la línea. Ver sección 7.
- **Área (bloque):** un movimiento puede referirse a toda la empresa (por defecto) o a un área puntual (`id_bloque` y `nombre_area`).

## 4. Tipos de movimiento (los que se guardan)

| Código | Valor | Quién lo carga | Qué significa | `plazo_hasta` significa |
|---|---|---|---|---|
| `NotaEnviada` | 1 | Administración | Nota o mail de la Subsecretaría a la empresa (pide información, avisa algo) | Plazo de respuesta (opcional) |
| `RespuestaEmpresa` | 2 | Empresa (o Administración, si la recibió por GDE/mail) | Contesta una nota | — |
| `ProrrogaSolicitada` | 3 | Empresa (o Administración, si llegó por otra vía) | La empresa pide más plazo para presentar | Fecha hasta la que pide (opcional) |
| `ProrrogaOtorgada` | 4 | Administración | Se concede la prórroga | **Nuevo límite de presentación de esa empresa** (obligatorio) |
| `Observado` | 5 | Administración | El plan tiene observaciones a subsanar | — |
| `Rechazado` | 6 | Administración | El plan se rechaza | Hasta cuándo puede volver a presentarlo (obligatorio) |
| `Aprobado` | 7 | Administración | El plan se da por aprobado | — |

Etiquetas que ve el usuario: «Nota enviada a la empresa», «Respuesta de la empresa», «Prórroga solicitada», «Prórroga otorgada», «Plan observado», «Plan rechazado», «Plan aprobado».

## 5. Modelo de datos

Una sola tabla: `comunicaciones`. Índice por `(ciclo_id, cuit, fecha)`. Clave foránea a la convocatoria con borrado restringido (no se puede borrar una convocatoria con comunicaciones).

| Campo | Tipo | Nulo | Descripción |
|---|---|---|---|
| `id` | entero 64, autonumérico | no | Identificador |
| `ciclo_id` | entero | no | Convocatoria a la que pertenece |
| `cuit` | texto(11) | no | CUIT de la empresa |
| `razon_social` | texto(150) | no | Razón social al momento de registrar (copia, no se actualiza) |
| `id_bloque` | entero | sí | Área a la que se refiere; nulo = toda la empresa |
| `nombre_area` | texto(150) | sí | Nombre del área (copia); solo si hay `id_bloque` |
| `fecha` | fecha y hora local | no | Cuándo se registró (hora del servidor) |
| `tipo` | entero | no | Ver sección 4 |
| `asunto` | texto(200) | no | Título (mínimo 3 caracteres) |
| `detalle` | texto(4000) | sí | Cuerpo del mensaje |
| `numero_gde` | texto(80) | sí | Número de nota, expediente o documento de GDE (referencia; no se consulta al guardar) |
| `plazo_hasta` | fecha (sin hora) | sí | Según el tipo, ver sección 4 |
| `responde_a` | entero 64 | sí | `id` de la nota o del pedido de prórroga al que contesta este movimiento |
| `visible_para_empresa` | booleano | no | Si la empresa lo ve (por defecto sí) |
| `por_la_empresa` | booleano | no | Lo cargó la propia empresa desde su pantalla |
| `usuario_id` / `usuario` | entero / texto(150) | no | Quién lo cargó (id y nombre al momento) |
| `adjunto_nombre` / `adjunto_ruta` / `adjunto_tamano` / `adjunto_sha256` | texto / texto / entero 64 / texto(64) | sí | Un documento adjunto opcional por movimiento |
| `mail_enviado` / `mail_destinatarios` / `mail_error` | booleano / texto(1000) / texto(500) | — | Resultado del mail (si se pidió) |

Observaciones de diseño:
- **No hay tabla de estados**: «Pendiente», «Vencida», «Respondida», etc. se **calculan** (sección 6). Lo único que se guarda para vincular es `responde_a`.
- El vínculo `responde_a` es el que cierra una nota o un pedido de prórroga.
- Los adjuntos se guardan como archivos fuera de la base, bajo una carpeta por convocatoria (`<carpeta>/<ciclo_id>/<guid><extensión>`); `adjunto_ruta` es relativa a esa carpeta. Se guarda el SHA-256 del archivo.

## 6. Estados calculados

Se calculan siempre sobre las comunicaciones de **una empresa en una convocatoria**. Sea `hoy` la fecha actual y `contestadas` el conjunto de `id` referenciados por algún `responde_a`.

### 6.1. Estado de cada nota (`NotaEnviada`)
Solo las notas **con `plazo_hasta`** tienen estado (una nota sin plazo es informativa):

| Condición | Estado |
|---|---|
| Su `id` está en `contestadas` | **Respondida** |
| No contestada y `plazo_hasta < hoy` | **Vencida** |
| No contestada y `plazo_hasta ≥ hoy` | **Pendiente** |

### 6.2. Estado de cada pedido de prórroga (`ProrrogaSolicitada`)
- **Resuelta** si su `id` está en `contestadas` (la contesta una `ProrrogaOtorgada`, o una `NotaEnviada` que la deniega).
- **Pendiente** si no. Su `plazo_hasta` es lo que **pide** la empresa, no un vencimiento, así que nunca pasa a «vencida».

### 6.3. Límite de presentación de la empresa
`límite de la empresa = máx( límite vigente de la convocatoria, todas las plazo_hasta de sus ProrrogaOtorgada )`.

### 6.4. Estado general del plan de la empresa
Se evalúa en este orden (gana la primera que se cumple):

1. Si existe una **decisión** (`Aprobado`, `Rechazado` u `Observado`) cuya fecha sea **igual o posterior** a la última presentación enviada por la empresa → **Aprobado**, **Rechazado** u **Observado** según la decisión más reciente. (Si la empresa volvió a presentar *después* de la decisión, la decisión deja de regir.)
2. Si hay alguna nota pendiente o vencida (con plazo, sin contestar) → **Información solicitada**.
3. Si la empresa envió al menos un área → **Presentado**.
4. Si la empresa inició alguna planilla → **En carga**.
5. Si no → **Sin presentar**.

Los datos de presentaciones (envíos, iniciadas) vienen del módulo de carga del plan; el otro sistema debe poder responder «¿envió algo y cuándo fue lo último?» y «¿empezó a cargar?».

### 6.5. Indicadores de la pantalla
- **Límite de presentación:** el de la empresa (6.3), indicando si es con prórroga o vencido.
- **Próximo vencimiento:** el menor `plazo_hasta` entre las notas pendientes o vencidas con plazo.
- **Notas sin respuesta:** cantidad de notas pendientes o vencidas (con plazo).

## 7. La línea de tiempo

Es la unión de movimientos de **Registro** y movimientos de **Sistema**, ordenados por `fecha` descendente (y por `id` descendente si empatan).

**Registro:** todas las filas de `comunicaciones` de la empresa y convocatoria. Si el usuario es una empresa, solo las que tienen `visible_para_empresa = true`.

**Sistema** (siempre visibles; se derivan, no se guardan):

| Tipo | Origen | Título |
|---|---|---|
| `Presentacion` | Áreas enviadas en la versión 1, agrupadas por minuto de envío (varias áreas enviadas juntas = un movimiento) | «Plan presentado»; el detalle trae el área y el comprobante si es una sola, o «N áreas · A, B, C…» |
| `Rectificatoria` | Igual, para versiones 2 en adelante | «Rectificatoria presentada (vN)» |
| `RectificacionSolicitada` | Cada pedido de rectificación de un área | «Pedido de rectificación · <área>»; detalle = motivo |
| `RectificacionHabilitada` / `RectificacionRechazada` | Cuando Administración resuelve el pedido | «Rectificación autorizada · <área>» (detalle «Hasta el dd/MM/yyyy HH:mm») o «Rectificación no autorizada · <área>» |

Si el otro sistema no tiene el módulo de carga y rectificación del plan, puede omitir los movimientos de Sistema; el resto funciona igual.

Presentación visual (referencia): cada movimiento muestra un icono y color por tipo (nota = azul, respuesta = turquesa, prórroga solicitada y plan observado = amarillo, prórroga otorgada y plan aprobado = verde, plan rechazado = coral, los de sistema = gris), la etiqueta de tipo, el estado (Pendiente/Vencida/Respondida/Resuelta), el área si la tiene, «automático» si es de Sistema, «Cargado por la empresa» (visible solo para la Subsecretaría), «Interno» (visible solo para Administración), la fecha y hora, el título, el detalle, y una fila de metadatos: usuario, número de GDE, plazo, adjunto, mail enviado o fallido.

## 8. Operaciones y reglas de negocio

### 8.1. Registrar un movimiento (Administración)
Sirve para los tipos 1 a 5 y 7 (el 6 tiene su propia operación). Entradas: `tipo`, `asunto`, `detalle`, `numero_gde`, `plazo_hasta`, `responde_a`, `id_bloque` (área), `visible_para_empresa`, adjunto, `enviar_mail`, `destinatarios_extra`.

Validaciones (mensaje al usuario entre comillas):
- Solo el rol Administrador. Si no, acceso denegado.
- Hay que elegir una empresa y existir una convocatoria.
- `asunto` entre 3 y 200 caracteres: «Escribí el asunto (al menos 3 caracteres).» / «El asunto es demasiado largo (máximo 200 caracteres).»
- `detalle` hasta 4000: «El detalle es demasiado largo (máximo 4000 caracteres).»
- `numero_gde` hasta 80: «El número de GDE es demasiado largo (máximo 80 caracteres).»
- `tipo` debe ser uno de los siete.
- **`ProrrogaOtorgada`** exige `plazo_hasta`: «Indicá el nuevo plazo de la prórroga.» y ese plazo debe ser **posterior al límite vigente de la empresa** (6.3): «El nuevo plazo tiene que ser posterior al límite vigente de la empresa.»
- **`NotaEnviada` y `Rechazado`**: el `plazo_hasta` no puede ser una fecha pasada: «El plazo no puede ser una fecha pasada.»
- **`responde_a`** (si viene): debe existir, ser de la **misma empresa y convocatoria**, y ser una `NotaEnviada` o una `ProrrogaSolicitada`: «La nota a la que responde no existe.» Además, una **nota** de la Subsecretaría solo puede contestar un **pedido de prórroga** (por ejemplo, para denegarlo): «Una nota solo puede contestar un pedido de prórroga de la empresa.»
- Si el `id_bloque` elegido no es un área de la empresa en esa convocatoria, se guarda el `id_bloque` pero `nombre_area` queda nulo (la pantalla solo ofrece las áreas de la empresa, así que no debería ocurrir).

Efectos:
- Se guarda con `fecha` = ahora, `usuario` = quien la cargó.
- Una **`ProrrogaOtorgada` sin `responde_a`** contesta automáticamente el **pedido de prórroga más reciente** de la empresa (si lo hay).
- Si el área se omite, el movimiento es de toda la empresa (`id_bloque` y `nombre_area` nulos).
- Si se pidió mail, se envía después de guardar (sección 9). Un fallo de mail no deshace el registro.

### 8.2. Rechazar el plan (Administración)
Entradas: `motivo`, `plazo_hasta` (hasta cuándo puede volver a presentar), `habilitar_rectificacion` (por defecto sí), `numero_gde`, adjunto, mail.
- `motivo` de al menos 10 caracteres: «Contá el motivo del rechazo (al menos 10 caracteres).»; `plazo_hasta` obligatorio: «Indicá hasta cuándo puede volver a presentar.» y no puede ser pasado.
- Registra un movimiento `Rechazado` con asunto «Plan de Inversiones <año> rechazado», `detalle` = motivo, `visible_para_empresa = true`.
- Si `habilitar_rectificacion`: **habilita la rectificación de todas las áreas ya enviadas** de la empresa hasta el `plazo_hasta` (23:59 de esa fecha), salvo las que ya tienen una habilitación vigente. Estas habilitaciones se crean como pedidos de rectificación en estado «Habilitada», con motivo «Plan rechazado: <motivo>». Es el único acoplamiento con el módulo de carga del plan.

### 8.3. La empresa responde una nota
Entradas: `nota_id`, `detalle`, `numero_gde` (opcional), adjunto.
- Solo una persona de **esa empresa** (rol Empresa con el CUIT).
- La nota debe existir en esa empresa y convocatoria, ser `NotaEnviada` y **visible para la empresa**: «La nota no existe.»
- No puede haber ya una respuesta a esa nota: «Esa nota ya fue respondida.»
- `detalle` entre 10 y 4000 caracteres: «Escribí la respuesta (al menos 10 caracteres).»
- Se crea un movimiento `RespuestaEmpresa` con `asunto` = «Respuesta: <asunto de la nota>» (recortado a 200), el **mismo área** que la nota, `responde_a` = la nota, `visible = true`, `por_la_empresa = true`.
- Se avisa por mail a la Subsecretaría (9.2).

### 8.4. La empresa pide una prórroga
Entradas: `motivo`, `hasta_cuando` (opcional), adjunto.
- Solo una persona de esa empresa.
- `motivo` entre 10 y 4000 caracteres: «Contanos el motivo del pedido (al menos 10 caracteres).»
- **Un solo pedido pendiente a la vez**: «Ya tenés un pedido de prórroga pendiente: esperá la respuesta de la Subsecretaría.»
- `hasta_cuando`, si se indica, debe ser **posterior al límite actual de la empresa**: «La fecha que pedís tiene que ser posterior a tu límite actual (dd/MM/yyyy).»
- Se crea un `ProrrogaSolicitada` con asunto «Solicitud de prórroga», `plazo_hasta` = la fecha pedida, `por_la_empresa = true`.
- Se avisa por mail a la Subsecretaría.
- En la pantalla, el botón «Solicitar prórroga» no se ofrece si ya hay un pedido pendiente (se muestra «Pedido de prórroga pendiente de respuesta») ni si el plan está Aprobado o Rechazado.

### 8.5. Descargar un adjunto
Disponible para quien puede ver ese movimiento (la empresa solo si es visible y de su CUIT). Se sirve el archivo con su nombre original. Debe impedirse salir de la carpeta de adjuntos (path traversal).

### 8.6. Adjuntos: reglas
- Un archivo por movimiento, **máximo 25 MB** (configurable).
- Extensiones permitidas: `.pdf .xlsx .xls .docx .doc .png .jpg .jpeg .zip`.
- Se guarda con nombre aleatorio y se registra SHA-256. Si la operación falla después de subir, el archivo se borra.

## 9. Mails

El envío es **opcional** y nunca bloquea el registro. Cada mail queda anotado en el movimiento (`mail_enviado`, `mail_destinatarios`, `mail_error`).

### 9.1. De la Subsecretaría a la empresa (al registrar con «enviar mail»)
- **Destinatarios:** las casillas de quienes iniciaron o enviaron planillas de esa empresa en la convocatoria, más las casillas extra tipeadas (separadas por coma, punto y coma o espacio), más la lista de copia de la Subsecretaría. Sin duplicados. Si no hay ninguna casilla de la empresa se registra el error «No hay una casilla de la empresa para avisarle: agregala a mano.»
- **Asunto:** `[Plan de Inversiones <año>] <asunto>`.
- **Cuerpo:** título con la etiqueta del tipo; «Plan de Inversiones <año> · <razón social> · <área>»; asunto; detalle; filas con número de GDE y plazo (rotulado «Plazo de respuesta», «Nuevo plazo» o «Podés volver a presentar hasta» según el tipo); aviso de adjunto («Documento adjunto en el sistema: <nombre>»; el archivo **no** viaja en el mail); enlace «Ver el detalle en el sistema».

### 9.2. De la empresa a la Subsecretaría (al responder o pedir prórroga)
- **Destinatarios:** la lista de copia de la Subsecretaría. Si está vacía, no se envía mail (el movimiento queda registrado igual).
- **Asunto:** `[Plan de Inversiones <año>] <razón social>: <título>` con título «Respuesta de la empresa a la nota «<asunto>»» o «Pedido de prórroga de la empresa».
- **Cuerpo:** razón social, convocatoria, quién escribió, el texto, «Pide hasta el <fecha>» si corresponde, aviso de adjunto y enlace.

### 9.3. Modo de prueba
Existe un modo de prueba que **desvía todos los mails a una casilla de prueba** con el asunto precedido por `[PRUEBA]`; en ese caso `mail_destinatarios` aclara «modo de prueba: no llegó a la empresa / a la Subsecretaría».

## 10. Resumen para el listado de la Subsecretaría (tres alertas)

En la pantalla de seguimiento de presentaciones, por empresa:

| Alerta | Cálculo (en la convocatoria) |
|---|---|
| **Prórrogas por resolver** (rojo) | Cantidad de `ProrrogaSolicitada` sin contestar |
| **Notas sin respuesta** (ámbar) | Cantidad de `NotaEnviada` **con plazo** sin contestar (pendientes o vencidas) |
| **Respuestas recientes** (verde) | Cantidad de `RespuestaEmpresa` con `por_la_empresa = true` de los últimos 7 días |

## 11. Permisos (matriz)

| Operación | Administrador | Subsecretaría (consulta) | Empresa |
|---|---|---|---|
| Ver línea de tiempo de cualquier empresa | Sí | Sí | **Solo la suya**, y solo lo visible |
| Ver movimientos internos | Sí | Sí | No |
| Registrar movimiento (tipos 1–5, 7) | Sí | No | No |
| Rechazar el plan | Sí | No | No |
| Responder una nota | No | No | **Sí** (solo su empresa) |
| Pedir prórroga | No | No | **Sí** (solo su empresa) |
| Descargar adjunto | Sí | Sí | Solo de movimientos visibles de su empresa |

## 12. Pantalla (referencia de experiencia)

- **Encabezado:** razón social, convocatoria con selector si hay más de una (años anteriores se ven en solo lectura), y volver al listado.
- **Cuatro indicadores:** estado del plan, límite de presentación (con prórroga/vencido), próximo vencimiento, notas sin respuesta.
- **Barra de acciones:**
  - *Administración:* «Nota o mail enviado», «Respuesta de la empresa», «Prórroga solicitada», «Otorgar prórroga», «Observar el plan», «Aprobar el plan» y «Rechazar el plan» (a la derecha).
  - *Empresa:* mensaje guía y «Solicitar prórroga»; en cada nota pendiente o vencida, botón «Responder».
- **Formulario de registro** (modal, por tipo): campos que aparecen según el tipo (el plazo para nota y prórroga otorgada; «Responde a» para respuesta, prórroga otorgada y nota), selector de área («Toda la empresa» por defecto), adjunto, casilla «La empresa lo ve en su pantalla», casilla «Enviar también por mail desde el sistema» con las casillas de la empresa y un campo para otras.
- **Línea de tiempo** como se describe en la sección 7.

## 13. Ejemplos de datos

```json
[
  { "id": 4, "ciclo_id": 2, "cuit": "30695542476", "razon_social": "Pan American Energy SL Suc. Arg.",
    "id_bloque": null, "nombre_area": null, "fecha": "2026-11-10T10:15:00", "tipo": 1,
    "asunto": "Solicitud de información complementaria al Plan de Inversiones 2027",
    "detalle": "Se solicita ampliar la fundamentación de los supuestos de precio y de declino…",
    "numero_gde": "NO-2026-41230118-NEU-SSH#MEM", "plazo_hasta": "2026-11-17", "responde_a": null,
    "visible_para_empresa": true, "por_la_empresa": false, "usuario": "Laura Fernández" },
  { "id": 5, "ciclo_id": 2, "cuit": "30695542476", "fecha": "2026-11-13T16:40:00", "tipo": 2,
    "asunto": "Respuesta: Solicitud de información complementaria al Plan de Inversiones 2027",
    "responde_a": 4, "visible_para_empresa": true, "por_la_empresa": true,
    "adjunto_nombre": "Fundamentacion supuestos y contratos de equipos.pdf" },
  { "id": 7, "ciclo_id": 2, "cuit": "30695542476", "fecha": "2026-11-12T09:30:00", "tipo": 4,
    "asunto": "Prórroga otorgada para la presentación del plan", "plazo_hasta": "2027-04-05", "responde_a": 6 }
]
```

Resultado calculado para esa empresa: nota 4 → **Respondida**; pedido de prórroga 6 → **Resuelta**; límite de la empresa → **05/04/2027** (con prórroga; el general era 06/03/2027).

## 14. Sugerencia de interfaz (API) para el otro sistema

Equivalente a lo que hoy hace la pantalla, expresado como recursos (cualquier tecnología):

| Método y ruta | Quién | Efecto |
|---|---|---|
| `GET /empresas/{cuit}/convocatorias/{anio}/comunicaciones` | Admin, consulta, empresa (solo la suya) | Devuelve `estado`, `limiteGeneral`, `limiteEmpresa`, `proximoVencimiento`, `notasPendientes` y la lista de movimientos (8.1–8.4 y sección 7) |
| `POST …/comunicaciones` | Admin | Registrar movimiento (8.1); multipart si hay adjunto |
| `POST …/rechazo` | Admin | Rechazar el plan (8.2) |
| `POST …/comunicaciones/{notaId}/respuesta` | Empresa | Responder una nota (8.3) |
| `POST …/prorrogas` | Empresa | Pedir prórroga (8.4) |
| `GET /comunicaciones/{id}/adjunto` | Quien pueda verla | Descargar (8.5) |
| `GET /convocatorias/{anio}/resumen-comunicaciones` | Admin, consulta | Las tres alertas por empresa (sección 10) |

Los errores de validación devuelven los mensajes de la sección 8 (están pensados para mostrarse tal cual al usuario).

## 15. Lista de verificación para la migración

- [ ] Tabla `comunicaciones` (sección 5) con su índice, relacionada a la convocatoria.
- [ ] Catálogo de los 7 tipos y sus etiquetas.
- [ ] Cálculo de estados 6.1 a 6.5 (no se guardan).
- [ ] Reglas de validación de 8.1 a 8.4, con los mismos mensajes.
- [ ] Permisos de la sección 11 (la empresa nunca ve otra empresa ni lo interno).
- [ ] Almacén de adjuntos con tope de tamaño, extensiones permitidas, nombre aleatorio y SHA-256.
- [ ] Mails de 9.1 y 9.2, con modo de prueba y sin bloquear el registro.
- [ ] Integración de identidad: usuarios, rol y CUIT asociados; razón social y áreas de la empresa.
- [ ] (Opcional) Movimientos de Sistema: envíos del plan y rectificaciones.
- [ ] (Opcional) Habilitar rectificación masiva al rechazar (8.2), si existe el módulo de carga.
- [ ] Alertas de seguimiento (sección 10).
- [ ] Migración de datos existentes: copiar las filas de `comunicaciones` conservando `id` (por `responde_a`) y llevar la carpeta de adjuntos con las mismas rutas relativas.
