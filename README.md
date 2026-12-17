# AcademIA

Módulo RAG del *Ecosistema Inteligente UCSE DAR*: permite preguntar en lenguaje natural sobre las
investigaciones del área (por ejemplo, "¿existe alguna investigación sobre X?") y responder con el
proyecto, un fragmento y el enlace al PDF en la página exacta.

Este repositorio contiene la **Fase 1: ingesta y pre-indexación**, la **Fase 2: API de búsqueda**
(ver [Fase 2](#fase-2-api-de-búsqueda)) y la **Fase 3: chat** con modelo local o en la nube (ver
[Fase 3](#fase-3-chat-modelo-local-o-en-la-nube)).

**Documentación aparte:**
- [docs/INSTALACION-PC-NUEVA.md](docs/INSTALACION-PC-NUEVA.md): paso a paso para dejar todo funcionando en una PC nueva,
  con verificación y problemas frecuentes.
- [docs/DEPENDENCIAS.md](docs/DEPENDENCIAS.md): programas, modelos, paquetes NuGet, licencias, puertos y variables.
- [docs/INTEGRACION-CHAT-PHP.md](docs/INTEGRACION-CHAT-PHP.md): lo que falta para usar el chat desde el sitio PHP con
  el modelo local. El sitio PHP existente (`Proyecto UCSE/`) es solo de referencia y
**no se modifica**.

## Cómo encaja con el sistema de investigaciones

```
Sitio PHP + MySQL "investiga"                Ingestor (.NET 10)                PostgreSQL + pgvector
-----------------------------                ------------------                ---------------------
investigaciones, programas,   --SELECT-->    1. lee metadatos y                proyectos
equipos, palabras_claves                        actividades FINALIZACION  -->  documentos (estado, hash, versión)
actividades (ruta_pdf)                       2. copia el PDF y calcula         paginas      (pasos 2-5)
investigacion/pdf/*.pdf      --lectura-->       el SHA-256                     chunks + embedding + tsv
                                             3. registra la corrida            corridas / corrida_detalle
```

- **Fuente de verdad:** la base MySQL del sitio, en solo lectura. No hay JSON por PDF.
- **Qué se indexa:** solo los archivos de actividades `FINALIZACION` (informes finales), es decir uno por proyecto. Se puede configurar.
- **Los PDF no se mueven:** el visor sigue usando `investigacion/pdf/...`. El ingestor trabaja sobre una copia en su propia carpeta (`CarpetaDatos\documentos`).
- **Identidad del documento:** `actividades.id_act`. El hash sirve para detectar cambios y duplicados (hay PDFs idénticos subidos con distinto nombre).
- **Enlace para citas (Fases 2/3):** URL base `http://localhost/investigacion` + `documentos.ruta_publica` + `#page=N`
  (ver `EnlacesPdf`). `ruta_publica` es el nombre real del archivo en disco, que puede diferir del de la base por codificación.
- **Proyectos sin informe final:** se indexa además una *ficha* por proyecto (título, resumen, carrera, director,
  integrantes, período y estado), para que el chat pueda decir "existe una investigación sobre X, todavía en curso".
  Ver el Paso 3.
- **Actividades mal clasificadas** (por ejemplo, un informe final cargado como AVANCES): quedan afuera; se corrigen en el sistema.
- **Calidad de metadatos** (copia del 30/11/2026): de 135 proyectos, 132 tienen resumen, 112 tienen equipo cargado y
  solo 18 tienen director. La tabla `palabras_claves` está vacía. Para CU-02, el filtro por "autor" debe usar
  `integrantes` además de `director`, y la temática sale de la búsqueda semántica, no de palabras clave.

### Casos de uso cubiertos (planilla *Casos de uso.xlsx*)

| CU | Cómo lo soporta la Fase 1 |
|----|---------------------------|
| CU-01, CU-03, CU-05 Buscar, consultar, recomendar | chunks con embedding (HNSW) + `tsv` para búsqueda híbrida; fichas de proyecto (Paso 3) |
| CU-02 Filtrar | `proyectos`: carreras, tipo, convocatoria, fechas, director, integrantes, palabras clave |
| CU-04 Resumir una investigación | `paginas` guarda el texto completo por página |
| CU-06 Acceder a la fuente | `EnlacesPdf` → PDF del sitio en la página citada |
| CU-07, CU-08 Incorporar, actualizar o retirar | El admin sigue usando el sitio PHP; el ingestor detecta altas, reemplazos y bajas |

## Paso 1: qué hace cada corrida

1. Toma el bloqueo de corrida única (`CarpetaDatos\.ingesta.lock`). Si ya hay una corrida, sale con código 2.
2. Lee de MySQL los proyectos y las actividades indexables que tienen archivo, y actualiza la tabla `proyectos`.
3. Da de baja los documentos cuya actividad ya no existe: borra sus páginas, chunks y copia.
4. Por cada actividad:
   - Mismo archivo, tamaño y fecha → **sin cambios**: no se lee el PDF.
   - Si no, copia el archivo calculando el hash en la misma lectura:
     - Archivo nuevo → **nuevo**.
     - Contenido distinto → **modificado**: sube la versión y se borra el contenido indexado anterior.
     - Mismo contenido que otro documento → **duplicado**: no se indexa dos veces.
     - Antes estaba en error, era duplicado o estaba dado de baja → **reactivado**.
   - Archivo inexistente o ruta fuera del sitio → **error**, que queda registrado en `documentos.motivo`.
   - Archivo modificado hace menos de 10 s o abierto por otro proceso → **en uso**, se reintenta en la próxima corrida.
   - `.doc`/`.docx` → **ignorado** (en el piloto solo se procesan PDF).
5. Deja los documentos nuevos o modificados en estado `pendiente`.
6. **Paso 5:** actualiza las fichas de los proyectos e indexa los documentos pendientes (texto, fragmentos y vectores).
   Ver [Paso 5: indexación](#paso-5-indexación).
7. Registra la corrida y el detalle de cada novedad. En modo vigilancia, las corridas sin novedades no se guardan.
8. **Paso 6:** escribe el reporte de la corrida en `CarpetaDatos\reportes`. Ver [Paso 6: reportes](#paso-6-reportes).

Protección: si MySQL no devuelve ninguna actividad pero el índice tiene documentos activos, la
corrida se aborta, para no dar de baja todo el índice por un error de conexión o de configuración.

### Estados de un documento

| Estado      | Significado |
|-------------|-------------|
| `pendiente` | Copiado; falta indexarlo (pasos 2 a 5). Normalmente dura hasta el final de la misma corrida. |
| `indexado`  | Consultable por el chat. Es el único estado que debe usar la Fase 2. |
| `error`     | Ver `motivo`. Si el problema es del PDF (sin texto, dañado), `error_indexacion` es verdadero y se reintenta recién cuando el archivo cambie o con `--reindexar`. Los demás (archivo no encontrado) se reintentan en cada corrida. |
| `duplicado` | Mismo contenido que `duplicado_de`. |
| `baja`      | La actividad ya no existe; sin páginas ni chunks. |

## Disparo de la ingesta

El sitio PHP no se modifica, así que el ingestor **consulta MySQL periódicamente** y detecta
cuando se carga un PDF en una actividad FINALIZACION:

- `vigilar-ingesta.bat` → modo `--vigilar`, consulta cada `IntervaloVigilanciaSegundos` (120 por defecto). En la PC de la demo lo deja corriendo la tarea programada que registra `instalar-demo.ps1` al iniciar sesión (ver [Paso 8](#paso-8-instalación-en-la-pc-de-la-demo)). Desde que se carga un informe final hasta que es consultable pasan unos 70 segundos.
- `ejecutar-ingesta.bat` → una sola corrida (manual o programada).

Cada ciclo sin cambios solo hace dos consultas y compara tamaño y fecha de unos 70 archivos: es liviano.

## Estructura

```
Academia.slnx
src/Academia.Domain          Entidades (Proyecto, Documento, Pagina, Chunk, Corrida) y enums
src/Academia.Ingestion       Orquestador del Paso 1, resolución de rutas, copia+hash, bloqueo;
                             Extraccion/ con la lectura y limpieza de PDF del Paso 2
                             Fragmentacion/ con los fragmentos y las fichas del Paso 3
                             Embeddings/ con el modelo BGE-M3 en ONNX y el caché de vectores del Paso 4
                             Indexacion/ con el indexador del Paso 5 (une los pasos 2 a 4 y guarda)
                             Reportes/ con los reportes de corrida y de estado del Paso 6
src/Academia.Infrastructure  EF Core + Npgsql + pgvector (DbContext, migración), lector MySQL;
                             Busqueda/ con la búsqueda híbrida y el piloto del Paso 7
src/Academia.Ingestor        El .exe, appsettings.json y los .bat
src/Academia.Api             Fase 2: API de búsqueda (ASP.NET Core), solo lectura sobre el índice
src/Academia.Chat            Fase 3: chat (flujo RAG) con modelo local (llama.cpp) o Claude (SDK de Anthropic)
tests/Academia.Tests         Pruebas (xUnit)
db/esquema-inicial.sql       Script SQL idempotente generado desde las migraciones
herramientas/entorno-dev     Instalación portable de las bases y descarga del modelo
herramientas/demo            Instalación en la PC de la demo: ingestor publicado, tarea programada, detener, desinstalar,
                             y preparar-kit.ps1 (kit para instalar en otra PC sin .NET ni descargas grandes)
docs/                        Instalación en una PC nueva, dependencias e integración con el sitio PHP
herramientas/pruebas         probar-chat.ps1: las mismas consultas al chat, para comparar modelos
herramientas/sitio-local     Copia local del sitio PHP de UCSE (PHP 7.0 portable + MariaDB 3307), sin WampServer
```

## Requisitos

- **.NET 10 SDK** para compilar. Al publicar como *self-contained* no hace falta instalar .NET en el servidor.
- **PostgreSQL 16 o 17 con pgvector.** En Windows, pgvector no viene en el instalador estándar: se puede compilar con Visual Studio Build Tools o usar binarios precompilados. También hace falta `unaccent`, que viene en `contrib`.
- **Usuario MySQL de solo lectura**:
  ```sql
  CREATE USER 'academia_lectura'@'localhost' IDENTIFIED BY '...';
  GRANT SELECT ON investiga.* TO 'academia_lectura'@'localhost';
  ```

### Entorno de desarrollo y demo (sin administrador)

`herramientas/entorno-dev/instalar-entorno-dev.ps1` instala en `C:\AcademIA`, en modo portable y sin servicios:

- PostgreSQL 16 + pgvector 0.8, desde conda-forge con micromamba. pgvector no publica binarios oficiales para Windows y compilarlo requiere las herramientas de C++ de Visual Studio. conda-forge solo lo compila para Windows contra PostgreSQL 16, que tiene soporte hasta noviembre de 2028.
- MariaDB 11.4 LTS, desde el zip oficial, verificando su SHA-256.

Además carga la copia `investiga_20261130.sql`, crea el usuario MySQL de solo lectura y deja las cadenas de conexión en variables de entorno del usuario.

```powershell
powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\instalar-entorno-dev.ps1
powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\iniciar-bases.ps1   # tras reiniciar la PC
powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\detener-bases.ps1
powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\descargar-modelo.ps1  # modelo BGE-M3 (2,2 GB)
```

`descargar-modelo.ps1` baja los archivos del modelo BGE-M3 desde el repositorio oficial `BAAI/bge-m3` de Hugging
Face (licencia MIT) a `C:\AcademIA\modelos\bge-m3` y verifica cada archivo con el hash que publica Hugging Face: el
tokenizador (`sentencepiece.bpe.model`, 5 MB) y el modelo ONNX (`onnx\model.onnx` + `onnx\model.onnx_data`, 2,2 GB).
Con la conexión de esta PC tardó unos 24 minutos. Después de instalarlo, `Academia.Ingestor.exe --verificar-modelo`
confirma que calcula lo mismo que el modelo original.

Las bases corren como procesos del usuario, no como servicios. Para instalarlas como servicio de Windows hacen falta
permisos de administrador (Paso 8). El servidor original de la base es MySQL 5.5: hay que confirmar la compatibilidad
del conector en el piloto (Paso 7).

## Configuración (`src/Academia.Ingestor/appsettings.json`)

| Clave | Descripción |
|-------|-------------|
| `ConnectionStrings:Indice` | PostgreSQL (índice). |
| `ConnectionStrings:Investigaciones` | MySQL del sitio (solo lectura). |
| `Ingesta:RaizSitio` | Carpeta `investigacion` del sitio (la que contiene `pdf/`). |
| `Ingesta:CarpetaDatos` | Copias, temporales, bloqueo y logs. No puede estar dentro del sitio. |
| `Ingesta:TiposActividadIndexables` | Por defecto `["FINALIZACION"]`. |
| `Ingesta:ExtensionesPermitidas` | Por defecto `[".pdf"]`. |
| `Ingesta:IntervaloVigilanciaSegundos` | Por defecto 120. |
| `Ingesta:SegundosEstabilidadArchivo` | Por defecto 10. |
| `Ingesta:MaxDocumentosPorCorrida` | Máximo de documentos a indexar por corrida. 0 (por defecto) = sin límite. Sirve para probar o para repartir la carga inicial. |
| `Fragmentacion:TokensObjetivo` | Tamaño buscado de cada fragmento. Por defecto 400. |
| `Fragmentacion:TokensSolapamiento` | Tokens que se repiten entre fragmentos consecutivos de una sección. Por defecto 70. |
| `Fragmentacion:TokensMinimos` | Por debajo de esto un fragmento no se cierra al cambiar de sección. Por defecto 80. |
| `Fragmentacion:TokensMaximosOracion` | Una oración más larga se corta por palabras. Por defecto 300. |
| `Modelo:Carpeta` | Archivos del modelo BGE-M3. Por defecto `C:\AcademIA\modelos\bge-m3`. |
| `Modelo:TamanoLote` / `Modelo:TokensPorLote` | Textos por lote y tope de tokens por lote. Por defecto 8 y 4096. |
| `Modelo:MaxTokens` | Largo máximo de entrada (BGE-M3 acepta 8192). |
| `Modelo:Hilos` | Hilos de ONNX Runtime. 0 = automático. |
| `Busqueda:UrlBaseSitio` | URL pública del sitio para los enlaces a los PDF. Por defecto `http://localhost/investigacion`. |
| `Busqueda:UmbralSimilitud` | Similitud mínima para mostrar un proyecto; por debajo se responde "sin evidencia". Por defecto 0,55 (calibrado en el piloto). |
| `Busqueda:UmbralRelacionados` | Lo mismo para proyectos relacionados (CU-05). Por defecto 0,65. |
| `Busqueda:Candidatos` / `Busqueda:FragmentosPorProyecto` | Chunks que trae cada búsqueda antes de combinar (60) y fragmentos por proyecto (3). |

Las contraseñas **no** van en el archivo: se definen como variables de entorno
`ConnectionStrings__Indice` y `ConnectionStrings__Investigaciones`. Cualquier clave también se puede
pasar por línea de comandos, por ejemplo `--Ingesta:RaizSitio=D:\www\investigacion`.

## Uso

```bat
dotnet build
dotnet test

REM Crear o actualizar el esquema en PostgreSQL (o aplicar db\esquema-inicial.sql a mano)
Academia.Ingestor.exe --migrar

REM Una corrida (sincroniza e indexa lo pendiente)
ejecutar-ingesta.bat

REM Rehacer todo el índice después de cambiar reglas de limpieza o fragmentación
Academia.Ingestor.exe --reindexar

REM Vigilancia continua (Ctrl+C para salir)
vigilar-ingesta.bat

REM Estado del índice y últimas corridas (no procesa nada)
reporte-ingesta.bat

REM Consultar el índice como lo hará el chat (Paso 7)
consultar-indice.bat "existe alguna investigación sobre turismo rural"
consultar-indice.bat "violencia" --Busqueda:Carrera=psicologia --Busqueda:AnioDesde=2015

REM Piloto: criterios de aceptación + consultas de prueba de los casos de uso
Academia.Ingestor.exe --piloto
```

Códigos de salida: `0` OK · `1` hubo archivos con error · `2` ya hay una corrida en curso · `3` fallo general o configuración inválida.
Los logs quedan en `CarpetaDatos\logs\ingesta-AAAAMMDD.log` y los reportes en `CarpetaDatos\reportes`.

Publicación para el servidor:
```bat
dotnet publish src/Academia.Ingestor -c Release -r win-x64 --self-contained -o publish
```

## Estado de la Fase 1

| Paso | Descripción | Estado |
|------|-------------|--------|
| 0 | Esqueleto, modelo de datos y migración | Hecho |
| 1 | Sincronización con MySQL, detección de cambios, copia, corridas | Hecho. Probado contra las bases reales: 73 nuevos en la primera corrida, 73 sin cambios en la segunda |
| 2 | Parsing del PDF por página (PdfPig), limpieza de encabezados y pies | Hecho |
| 3 | Chunking (~400 tokens, solapamiento 70, encabezado de contexto) + ficha por proyecto | Hecho |
| 4 | Embeddings BGE-M3 en ONNX Runtime (CPU) | Hecho y verificado |
| 5 | Indexación transaccional de `pendiente` → `indexado` | Hecho |
| 6 | Registro de corridas, logs y reporte final | Hecho |
| 7 | Integración con PostgreSQL/MySQL reales y piloto | Hecho: criterios de aceptación OK, 39 de 39 consultas con el proyecto esperado entre los 5 primeros |
| 8 | Instalación y publicación en el servidor | Hecho: instalador sin administrador, tarea al iniciar sesión, disparo probado de punta a punta (~70 s) |

## Paso 2: extracción de texto

Código en `src/Academia.Ingestion/Extraccion/`. Lo usa la indexación del Paso 5. Además hay un modo de revisión, que
lee las copias de `CarpetaDatos\documentos` y escribe un reporte para revisarlo a mano.

```bat
Academia.Ingestor.exe --revisar-extraccion
Academia.Ingestor.exe --revisar-extraccion --Revision:Filtro=451
```

Deja en `CarpetaDatos\revision\` un `.txt` por PDF, con los bloques etiquetados por página
(`[TITULO n]`, `[INDICE]`, `[BIBLIO]`), y un `resumen.csv` con páginas, títulos, idioma y advertencias.

### Qué hace, paso a paso

1. **`ExtractorPdfPig`** abre el PDF en modo tolerante y descarta el texto que está sobre imágenes (sellos, logos).
   Agrupa letras en palabras (vecino más cercano), palabras en bloques (Docstrum) y ordena los bloques en orden de
   lectura. Por cada línea guarda el texto, el tamaño de fuente, si está en negrita y su posición vertical.
2. **`LimpiadorPaginas`**:
   - Quita encabezados y pies: las líneas del 12% superior o inferior que se repiten en al menos el 30% de las
     páginas, y las del 25% que se repiten en al menos la mitad. Las compara con los dígitos reemplazados. También
     quita los números de página de los márgenes.
   - Calcula el tamaño del cuerpo como el tamaño de fuente más usado.
   - Descarta los rótulos chicos de gráficos y las viñetas sueltas.
   - Separa el título que quedó pegado al párrafo siguiente: hasta 3 líneas en negrita o en letra más grande al
     comienzo de un bloque.
   - Marca las páginas de índice (títulos de índice, líneas que terminan en número o con puntos guía).
   - Clasifica cada bloque como título (con nivel), texto, índice o bibliografía. No son títulos las oraciones, las
     preguntas, las líneas de diálogo ("Federico: ...") ni las celdas con más números que letras.
   - La bibliografía va desde su título hasta un anexo (aunque esté pegado a un párrafo, "Anexo 1 A continuación...")
     o el siguiente título del mismo nivel.
   - En páginas tipo formulario (CV, fichas, tablas), donde muchas celdas cortas en negrita parecen títulos, esos
     títulos "débiles" se tratan como texto. Un título que aparece 3 o más veces en el documento también pasa a
     texto: son rótulos de tablas.
   - Evalúa la calidad: páginas vacías, poco texto, caracteres raros o mojibake, letras separadas, palabras pegadas.
   - **PDF sin texto (escaneados):** si el 80% de las páginas está vacío o el documento tiene menos de 300
     caracteres, `DocumentoExtraido.SinTexto` es verdadero. En la indexación (Paso 5) ese documento queda en estado
     `error` con el motivo "El PDF no tiene texto extraíble (probablemente escaneado)". El OCR queda fuera del piloto.
3. **`EnmascaradorDatos`**: enmascara los datos personales antes de indexar, en el texto de las páginas y de los
   chunks. Reemplaza mails (`[email]`), teléfonos (`[teléfono]`), DNI, CUIL, CUIT y cédula (`[documento]`), domicilios
   (`[domicilio]`) y fechas de nacimiento. En las celdas de formulario, el valor corto con números que sigue a una
   etiqueta sola ("Domicilio:", "Teléfono") pasa a `[dato personal]`. Los nombres de las personas **no** se tocan:
   se usan para buscar por autor o integrante.
4. **`NormalizadorTexto`**: ligaduras, espacios raros, caracteres invisibles, NFC y unión de palabras cortadas con
   guion al final de línea.
5. **`DetectorIdioma`**: español o inglés, contando palabras funcionales.
6. **`RevisionExtraccion`**: genera el reporte de revisión. Incluye la columna `datos_enmascarados`, y los PDF sin
   texto se cuentan como error.

### Resultados de la primera revisión (73 informes finales)

- 4.143 páginas en 55 s, sin errores ni advertencias de calidad. Todos en español.
- 103 páginas vacías, en general portadas con imagen o separadores.
- 13 documentos con índice, 45 con bibliografía y 53 con encabezados o pies eliminados.
- Problema detectado: se marcaban como títulos celdas de formularios (CV en 416), números de tablas (293, 363) y
  líneas de diálogo de entrevistas (431, "Federico: ...").

### Ajuste de la detección de títulos (segunda revisión)

| | Antes | Después |
|---|---|---|
| Títulos detectados en los 73 documentos | 5.722 | 2.958 |
| 416 (CV y formularios, 273 páginas) | 1.648 | 517 |
| 431 (entrevistas transcriptas) | 323 | 77 |
| 293 / 363 (tablas numéricas) | 502 / 379 | 186 / 153 |
| Documentos con bibliografía detectada | 45 | 56 |

- En 449, 363 y 436 ahora aparecen las secciones numeradas reales ("2.1 Justificación", "4.2 Narrativas
  Transmedia"). Antes quedaban pegadas al párrafo siguiente.
- Las páginas vacías de 332 son anexos de fotos, sin texto. Las de 294 solo tienen el encabezado repetido, que se
  elimina. En los dos casos el resultado es correcto.
- Queda ruido menor, que se acepta para el piloto: celdas de los CV en 416 y encabezados de cronogramas
  ("2025 ABR MAY JUN..."). Los títulos solo se usan como contexto de sección de cada chunk.
- En 330 y 300 siguen sin detectarse títulos: no usan negrita ni otro tamaño de letra. El índice de 300 no se
  detecta porque PdfPig une sus líneas en un solo renglón; en el Paso 3 se pueden descartar los chunks con muchos
  puntos guía.

### Enmascarado de datos personales (73 informes finales)

Se enmascararon 218 datos en 10 documentos: 62 teléfonos, 58 mails, 57 documentos, 31 domicilios, 7 fechas de
nacimiento y 3 celdas de formulario. La mayoría están en los CV anexos (416) y en los escritos judiciales incluidos
en 447. También se enmascaran las direcciones y teléfonos de oficinas públicas (por ejemplo la guía de servicios de
328): se prefiere perder ese dato a dejar pasar uno personal. No se encontraron mails ni DNI sin enmascarar.

### Pendientes del Paso 2

- [x] Comparar el `resumen.csv` nuevo con el anterior.
- [x] Revisar los documentos sin títulos detectados (330, 296, 300) y las páginas vacías de 294 y 332.
- [x] Pruebas unitarias: `LimpiadorPaginas` con páginas sintéticas, `NormalizadorTexto`, `DetectorIdioma` y un PDF
      generado con `PdfDocumentBuilder` (`tests/Academia.Tests/ExtraccionTests.cs`).
- [x] PDF escaneados (sin texto): quedan con error y el OCR queda fuera del piloto. El estado se aplica al conectar
      el Paso 5.
- [x] Datos personales: se enmascaran antes de indexar.
- [x] Conectar la extracción con la indexación (Paso 5).

## Paso 3: fragmentos y fichas

Código en `src/Academia.Ingestion/Fragmentacion/`. El Paso 5 guarda los fragmentos y las fichas en la tabla `chunks`.
Para revisarlos sin escribir en la base:

```bat
Academia.Ingestor.exe --revisar-fragmentos
Academia.Ingestor.exe --revisar-fragmentos --Revision:Filtro=363
```

Deja en `CarpetaDatos\revision-fragmentos\` un `.txt` por informe (cada fragmento con su encabezado, páginas y
tokens, y al final los descartados), `fichas.txt` con las 135 fichas y `resumen.csv`. Lee documentos y proyectos de
PostgreSQL y no escribe en la base.

### Qué hace, paso a paso

1. **`Fragmentador`** recorre los bloques del Paso 2 en orden de lectura:
   - Los títulos marcan la sección. Se guardan los dos últimos niveles: "4 Marco teórico > 4.6 El turismo rural".
   - Una sección nueva empieza un fragmento nuevo, salvo que el actual tenga menos de 80 tokens.
   - Divide los párrafos en oraciones, sin cortar en abreviaturas ("Dr.", "pág.", "et al.") ni en iniciales
     ("Hernández, R. (2014)"). Una oración de más de 300 tokens (tablas volcadas como texto) se corta por palabras.
   - Acumula oraciones hasta 400 tokens. Al cortar, el fragmento siguiente repite las últimas oraciones del
     anterior, hasta 70 tokens. No hay solapamiento entre secciones distintas.
   - El último fragmento, si es muy corto, se une al anterior.
   - No usa el índice ni la bibliografía. Descarta los fragmentos que son tablas numéricas, restos de índice (puntos
     guía) o casi sin letras.
   - Cada fragmento guarda sus páginas (para el enlace `#page=N`) y un **encabezado de contexto**:
     ```
     Proyecto: LA NARRATIVA TRANSMEDIA EN LA PROMOCION DEL TURISMO RURAL EN RAMONA (DEPARTAMENTO CASTELLANOS) EN LOS ANOS DE POSPANDEMIA (2024)
     Carrera: LIC. EN COMUNICACION SOCIAL
     Sección: 4 MARCO TEÓRICO 4.1 Un mundo digital > 4.4 Turismo de cercanía y sustentable
     ```
     El encabezado se antepone al texto para el embedding y la búsqueda léxica, pero la cita muestra solo el texto.
2. **`FichaProyecto`** arma una ficha por proyecto con los datos de MySQL: título, tipo, convocatoria, carrera,
   director, integrantes, período, estado y resumen (con los datos personales enmascarados). El estado solo dice
   "en curso" si la fecha de fin todavía no pasó; si pasó y no hay informe, dice "sin informe final cargado".
3. **`ContadorTokensBgeM3`** cuenta los tokens con el tokenizador real de BGE-M3 (`Microsoft.ML.Tokenizers`), así el
   tamaño es exacto.

### Esquema (migración `Paso3FichasYContexto`)

Los fragmentos y las fichas van en la misma tabla `chunks`, para que la Fase 2 los busque con una sola consulta:

- `tipo`: `fragmento` o `ficha`.
- `id_inv`: proyecto, en los dos casos.
- `documento_id`, `pagina_inicio` y `pagina_fin`: solo en los fragmentos. Un CHECK lo garantiza.
- `contexto`: el encabezado.
- `tsv`: ahora se genera sobre `contexto` + `texto`.
- Un índice único garantiza una sola ficha por proyecto.

### Resultados (73 informes finales y 135 proyectos)

- **5.229 fragmentos** en 57 s (casi todo el tiempo es la extracción del Paso 2). En promedio tienen 319 tokens:
  3.826 tienen entre 300 y 450, y 1.384 entre 80 y 300 (secciones cortas).
- **32 descartados:** 16 restos de índice, 14 tablas numéricas y 2 casi sin letras. Todos correctos al revisarlos.
- 171 fragmentos sin sección: están antes del primer título o son de los informes sin títulos (300 y 330).
- **135 fichas** (mediana de 365 tokens; 6 superan los 1.000 por resúmenes largos, y la mayor tiene 2.672). Estado:
  73 finalizados con informe, 13 en curso, 32 sin informe con la fecha de fin vencida y 17 sin informe ni fecha de
  fin.
- Se corrigieron dos títulos de MySQL con entidades HTML mal guardadas ("A&NTILDEO" → "AÑO").
- **Calidad de los datos de origen:** muchos títulos y resúmenes están en mayúsculas y sin tildes, y a veces sin
  eñe ("ANOS", "durante el ano 2010"). La búsqueda semántica lo tolera, pero la léxica no encuentra "año" en
  "ano". Se corrige en el sistema.

## Paso 4: embeddings

Código en `src/Academia.Ingestion/Embeddings/`. El Paso 5 guarda los vectores en `chunks.embedding`.

```bat
Academia.Ingestor.exe --verificar-modelo
Academia.Ingestor.exe --probar-busqueda --Busqueda:Archivos="363_|319_|449_" --Busqueda:Consultas="turismo rural|violencia de género"
```

### Qué hace

- **`GeneradorEmbeddingsBgeM3`** carga el modelo ONNX (BAAI/bge-m3) con ONNX Runtime en CPU.
  - Tokeniza con el mismo tokenizador del Paso 3 y traduce los números de token al esquema que usa el modelo
    (`<s>`=0, `<pad>`=1, `</s>`=2, `<unk>`=3, el resto corrido en 1).
  - Ordena los textos por largo y los procesa en lotes de hasta 8, con un tope de 4.096 tokens por lote.
  - Toma el vector del primer token (`<s>`) y lo normaliza a longitud 1. Así la similitud coseno es un producto punto.
- **`CacheEmbeddings`** guarda en `CarpetaDatos\embeddings\cache-bge-m3.bin` los vectores ya calculados, indexados
  por el SHA-256 del modelo + texto. Si cambia el texto o el modelo, el vector se recalcula. Se guarda cada 64
  vectores, así que si el proceso se corta no se pierde lo hecho. El Paso 5 lo usa para no recalcular.
- **`--verificar-modelo`** comprueba la instalación:
  - el tokenizador da los mismos números que el original;
  - las similitudes del ejemplo de la ficha oficial de BGE-M3 coinciden;
  - mide la velocidad.
- **`--probar-busqueda`** vectoriza informes y fichas y muestra, para cada consulta, los proyectos y fragmentos más
  cercanos con su enlace. Deja el resultado en `CarpetaDatos\revision-busqueda\resultados.txt`. No escribe en la base.

### Verificación

| | Obtenido | Referencia (ficha oficial) |
|---|---|---|
| Ids de "Hello world" | 0, 35378, 8999, 2 | 0, 35378, 8999, 2 |
| Similitud pregunta 1 / pasaje 1 | 0,6259 | 0,6265 |
| Similitud pregunta 1 / pasaje 2 | 0,3475 | 0,3477 |
| Similitud pregunta 2 / pasaje 1 | 0,3499 | 0,3499 |
| Similitud pregunta 2 / pasaje 2 | 0,6782 | 0,6780 |

Las diferencias, de menos de 0,001, se deben a que la referencia se calculó en fp16 y acá se calcula en fp32.

### Velocidad en esta PC (Intel i5-1035G1, 4 núcleos, 16 GB)

- Textos sintéticos de 376 tokens: **1,6 s por texto**. Probé 1 a 16 por lote y 4 u 8 hilos, y la mejor
  combinación mejora apenas un 3%.
- Textos reales (fragmentos con su encabezado y fichas): **2,25 s por texto**. Se calcularon 442 en 16,6 minutos.
- Carga inicial completa (5.227 fragmentos + 135 fichas): **unas 3 horas y 20 minutos**. Se hace una sola vez, y el
  caché la conserva.
- Un informe nuevo (unos 70 fragmentos) tarda unos **3 minutos**.
- Memoria: 1,5 GB de pico.

### Prueba de búsqueda (3 informes + 135 fichas)

En las consultas específicas, el proyecto correcto sale primero y los fragmentos apuntan a la sección y la página
justas:

| Consulta | Primer resultado | Puntaje |
|---|---|---|
| "vulnerabilidades en sistemas operativos Windows" | 449, "3.4.2 Importancia en entornos Windows", pág. 5 | 0,665 |
| "los seguros y el crecimiento de la economía" | 319 (seguros y crecimiento económico) | 0,69 |
| "violencia de género" | Ficha del proyecto 135 (roles de género y violencia sexual) | 0,518 |

Problemas que encontró la prueba, ya corregidos:
- **Títulos y resúmenes con doble codificación** en MySQL ("GÃ©NERO", "RELACIÃ³N"): 14 títulos, 64 resúmenes y 16
  integrantes, todos de proyectos de 2025-2026. Se reparan al leerlos.
- **"6- Bibliografía" no se reconocía como bibliografía:** ahora la numeración de los títulos acepta guion o
  paréntesis.

## Paso 5: indexación

Código en `src/Academia.Ingestion/Indexacion/Indexador.cs`. Corre al final de cada corrida, después de la
sincronización del Paso 1, así que se dispara igual que ella: con `ejecutar-ingesta.bat` o en modo vigilancia, cuando
se carga un informe final.

### Qué hace, paso a paso

1. **Fichas.** Arma la ficha de cada proyecto vigente y la compara con la guardada. Solo vuelve a calcular el vector
   de las que cambiaron: metadatos nuevos en MySQL, un informe final que llegó o un proyecto "en curso" cuya fecha de
   fin pasó. Borra las fichas de los proyectos que ya no existen.
2. **Documentos.** Toma los documentos `pendiente`, más los `indexado` con otro modelo (o todos con `--reindexar`).
   Por cada uno, en orden de `id_act`:
   1. Extrae el texto (Paso 2) y lo fragmenta (Paso 3).
   2. Calcula los vectores (Paso 4), usando el caché.
   3. En **una sola transacción**: borra las páginas y chunks anteriores, inserta los nuevos y deja el documento en
      `indexado` con idioma, páginas, cantidad de chunks, modelo y fecha. Si algo falla, no queda nada a medias.
3. Registra cada documento indexado en `corrida_detalle` (resultado `indexado`, con la cantidad de fragmentos) y
   suma `corridas.indexados` y `corridas.fichas`.

El modelo (1,5 GB de memoria) se carga recién cuando hay un vector que no está en el caché: una corrida sin novedades
no lo carga.

### Errores

| Tipo | Ejemplos | Qué pasa |
|---|---|---|
| Del PDF | Sin texto (escaneado), dañado, sin ningún fragmento útil | Queda en `error` con `error_indexacion = true` y el motivo. No se reintenta hasta que suban otra versión del archivo o se corra `--reindexar`. La ficha del proyecto igual dice que tiene informe final. |
| Del entorno | Falta el modelo o el tokenizador, PostgreSQL no responde | El documento sigue `pendiente` y se reintenta en la próxima corrida. Si falta el modelo, la sincronización del Paso 1 igual se hace y la corrida termina con código 1. |

### Esquema (migración `Paso5Indexacion`)

- `documentos.error_indexacion`: distingue los errores del PDF de los demás.
- `corridas.indexados` y `corridas.fichas`.
- `corrida_detalle.resultado` acepta `indexado`.

### Cancelar y retomar

Con Ctrl+C la corrida termina el lote en curso y sale. Los documentos ya indexados quedan guardados, y el caché
conserva los vectores calculados (se guarda cada 64), así que la corrida siguiente retoma donde quedó.
`Ingesta:MaxDocumentosPorCorrida` permite repartir la carga inicial en varias corridas.

### Prueba con datos reales (3 informes + 135 fichas)

Corrida con `--Ingesta:MaxDocumentosPorCorrida=3`:

| | |
|---|---|
| Fichas | 135 guardadas; se calcularon 73 vectores (el resto salió del caché del Paso 4), 3,5 min |
| Informe 291 | 33 fragmentos, 26 páginas, 1,2 min |
| Informe 292 | 48 fragmentos, 46 páginas, 2 descartados, 1,6 min |
| Informe 293 | 119 fragmentos, 146 páginas, 3,1 min |
| Total | 9,6 min, 0 errores. Unos 2,2 s por fragmento |

Comprobado en PostgreSQL:
- Los 200 fragmentos y las 135 fichas tienen su vector.
- La búsqueda por vector usa el índice HNSW y devuelve, para un fragmento del problema de investigación de 292, las
  otras partes de esa sección y la metodología del mismo informe.
- La búsqueda por palabras (`tsv`) encuentra "metodología encuesta" sin tildes en 293.

### Carga inicial completa (los otros 70 informes)

| | |
|---|---|
| Duración | 2 h 15 min (21:14 a 23:29), sin errores. Unos 1,5 s por fragmento, menos de lo estimado en el Paso 4 |
| Índice | 73 informes `indexado`, 4.143 páginas, 5.227 fragmentos y 135 fichas, todos con vector |
| Tamaño | Base PostgreSQL: 104 MB. Caché de vectores: 22 MB |
| Corrida siguiente sin novedades | 9 s, sin cargar el modelo |
## Paso 6: reportes

Código en `src/Academia.Ingestion/Reportes/`. El registro de corridas (`corridas`, `corrida_detalle`) y los logs con
Serilog están desde el Paso 1; este paso agrega el **reporte final** legible, en Markdown (se lee en cualquier editor y
se ve con formato en VS Code o GitHub). Las fechas se muestran en la hora local de la PC.

| Archivo en `CarpetaDatos\reportes` | Cuándo se escribe | Qué tiene |
|---|---|---|
| `corrida-AAAAMMDD-HHMMSS.md` | Al terminar cada corrida manual, y en vigilancia solo si hubo novedades | Resumen (nuevos, modificados, duplicados, bajas, indexados, fichas, errores), una fila por archivo con novedades y el estado del índice después de la corrida |
| `ultima-corrida.md` | Igual que el anterior | Copia del último reporte |
| `estado-indice.md` | Con `reporte-ingesta.bat` (`--reporte`) | Documentos por estado, totales, documentos que requieren atención y últimas corridas |

- **Documentos que requieren atención:** los que están en `error` (con el motivo, por ejemplo un PDF escaneado) o
  quedaron `pendiente`. Es la lista que tiene que mirar quien administre el sistema.
- **Fragmentos sin vector:** si los hubiera, el reporte lo avisa, porque no aparecerían en las búsquedas.
- **El reporte no frena la ingesta:** si no se puede leer el estado (por ejemplo, PostgreSQL caído), el reporte sale
  igual con lo que hizo la corrida, y la corrida no cambia de estado. Se probó con las bases detenidas.
- Se conservan los últimos 200 reportes de corrida.
- `--reporte` sale con código 1 si hay documentos con error, así un script puede avisar.

Ejemplo real (`reporte-ingesta.bat --Reporte:Corridas=8`, después de la carga inicial):

```
| **Indexados (consultables)** | 73 |
...
Páginas: 4.143 · Fragmentos: 5.227 · Fichas: 135 · Proyectos: 135 (73 con informe final)

| Corrida | Inicio | Modo | Estado | Duración | Nuevos | Modificados | Bajas | Indexados | Fichas | Errores |
| 6 | 13/12/2026 21:13 | manual | OK | 2 h 14 min | 0 | 0 | 0 | 70 | 0 | 0 |
| 5 | 13/12/2026 21:03 | manual | OK | 9 min 37 s | 0 | 0 | 0 | 3 | 135 | 0 |
```

## Paso 7: piloto

Código en `src/Academia.Infrastructure/Busqueda/`. El índice ya tiene los 73 informes reales, así que el piloto se
hizo sobre todos, no sobre 3 a 5 como decía el plan.

```bat
Academia.Ingestor.exe --piloto        REM escribe CarpetaDatos\reportes\piloto.md
consultar-indice.bat "existe alguna investigación sobre turismo rural"
```

### Búsqueda híbrida (`BuscadorHibrido`)

Es la búsqueda que va a usar el chat en la Fase 2; se construyó acá para poder validar el índice.

1. **Por significado:** el vector de la consulta (BGE-M3, unos 130 ms) contra los fragmentos y las fichas.
2. **Por palabras:** las palabras de la consulta contra la columna `tsv` (español, sin tildes), combinadas con O. Se
   sacan las palabras de la forma de preguntar ("existe", "alguna", "investigación", "sobre"...), que están en casi
   todos los informes y no dicen nada del tema.
3. **Fusión:** los dos rankings se combinan con *Reciprocal Rank Fusion* (k = 60) y se agrupan por proyecto, con sus
   3 mejores fragmentos. Cada fragmento trae sección, página y enlace al PDF en esa página (CU-06).
4. **Umbral:** un proyecto se muestra solo si su similitud llega a `Busqueda:UmbralSimilitud`. Si no queda ninguno,
   el resultado es "sin evidencia", para que el chat lo diga en vez de forzar una respuesta (CU-01, CU-03).
5. **Filtros (CU-02):** carrera, año desde/hasta, autor (director o integrantes), tipo de proyecto y "solo con
   informe final". Se comparan sin tildes ni mayúsculas.
6. **Relacionados (CU-05):** toma el vector de la ficha del proyecto y busca los más parecidos de otros proyectos.

Solo se consideran documentos `indexado` y proyectos vigentes.

### Criterios de aceptación (todos OK)

| Control | Resultado |
|---|---|
| Informes sin indexar (pendientes o con error) | 0 |
| Total de fragmentos o de páginas que no coincide con lo guardado | 0 |
| Fragmentos sin página válida | 0 |
| Fragmentos o fichas sin vector de 1024 dimensiones | 0 |
| Fragmentos o fichas sin encabezado de metadatos | 0 |
| Fragmentos repetidos en un documento | 0 |
| Proyectos sin ficha o con más de una | 0 |
| Mails en el texto indexado (chunks y páginas) | 0 |
| Informes cuyo PDF no existe en el sitio (73 enlaces revisados, solo lectura) | 0 |
| Reprocesar no duplica (`--reindexar` de 5 informes y 135 fichas) | Mismos totales antes y después: 5.227 fragmentos, 135 fichas, 4.143 páginas. Tardó 19 s gracias al caché |
| Sin secretos en el código | Las contraseñas están en variables de entorno y en `C:\AcademIA\credenciales-dev.json`, fuera del repo. Solo queda una cadena de ejemplo sin uso en `AcademiaDbContextFactory` (sirve para generar migraciones y no se conecta) |

### Consultas de prueba (44)

Están en `src/Academia.Ingestor/piloto/consultas-piloto.json`, con los proyectos que deberían aparecer. Las escribí a
partir de los títulos y resúmenes, con otras palabras. Conviene sumar consultas reales de los investigadores, porque
las mías pueden estar sesgadas a favor del sistema. El filtro por autor toma el nombre de la base en el momento, para
no escribir nombres de personas en el repositorio.

| Caso | Consultas | Proyecto esperado primero | Entre los 5 primeros | MRR |
|---|---:|---:|---:|---:|
| CU-01 Buscar por consulta libre | 24 | 22 (92%) | 24 (100%) | 0,96 |
| CU-02 Filtrar (carrera, año, autor, con informe) | 5 | 4 (80%) | 5 (100%) | 0,90 |
| CU-03 Preguntas sobre un tema | 5 | 5 (100%) | 5 (100%) | 1,00 |
| CU-05 Proyectos relacionados | 5 | 4 (80%) | 5 (100%) | 0,90 |
| **Total** | **39** | **35 (90%)** | **39 (100%)** | **0,95** |

- **Consultas sin respuesta en el repositorio** ("receta de alfajores", "agujeros negros", "soja transgénica",
  "videojuegos en Unity", "dosis de ibuprofeno"): las 5 responden "sin evidencia".
- **Filtros:** ningún resultado incumple el filtro pedido (se vuelve a comprobar en C#, aparte del SQL).
- **Tiempo:** 130 ms por consulta en promedio y 256 ms como máximo, sin contar la carga del modelo (unos 8 s la
  primera vez).

**Calibración del umbral.** En la primera corrida el umbral era 0,50: la consulta sin respuesta más alta llegó a
0,500 y el proyecto esperado más bajo a 0,596. Se fijó en **0,55**, en el medio. Con eso, en "diferencias de sueldo
entre hombres y mujeres" el proyecto de brecha salarial sube del puesto 5 al 2, porque se descartan tres proyectos de
género que no hablaban de salarios. Para relacionados se usa **0,65**: las fichas comparten el mismo formato
("Proyecto de investigación... Carrera... Estado...") y eso sube la similitud entre ellas (casi todas pasan 0,60).

Cuando el primer resultado no es el esperado, el que aparece primero suele ser razonable. Por ejemplo, para el
proyecto de concurrencia en bases de datos orientadas a objetos, el relacionado más cercano es otro de optimización
de bases de datos, antes que el esperado.

### CU-04 (resumir) y CU-06 a CU-08

- **CU-04:** se guarda el texto completo de cada página. De 73 informes, se detectaron secciones de objetivos en 45
  (62%), de metodología en 43 (59%) y de resultados o conclusiones en 54 (74%). En los demás, el resumen de la Fase 3
  tendrá que trabajar sobre el texto completo, sin apoyarse en los títulos.
- **CU-06:** cada fragmento trae el enlace al PDF del sitio en su página, y los 73 archivos existen.
- **CU-07 y CU-08:** se cubren con las pruebas automáticas de la corrida (alta, reemplazo, duplicado, baja, PDF sin
  texto, falla de la base). En el piloto real, además, se vio que al corregirse datos de 8 proyectos en MySQL sus
  informes se volvieron a indexar solos. No se simularon altas en el sitio real, porque la carpeta `Proyecto UCSE` no
  se modifica.

### Cambios que salieron del piloto

- **Reindexar cuando cambian los datos del proyecto.** Si en MySQL cambiaba el título, la carrera o el año, el
  encabezado de los fragmentos quedaba viejo. Ahora el informe se vuelve a indexar; con el caché, si solo cambió el
  resumen, tarda segundos.
- **Tildes en minúscula dentro de títulos en mayúscula** ("CREACIóN", "LUDOPATíA"): al reparar la doble codificación,
  la letra se pasa a mayúscula si está entre mayúsculas. Se actualizaron 20 fichas.

### Limitaciones conocidas

- Algunas secciones tienen ruido de la detección de títulos del Paso 2: rótulos de formularios ("Director:",
  "Alumnas:") o nombres de personas tomados como título. No afecta la búsqueda, pero sí cómo se muestra la cita.
- La búsqueda por palabras pierde las palabras guardadas sin eñe ni tildes en MySQL ("ANOS" en vez de "AÑOS"); la
  búsqueda por significado lo compensa.
- 44 consultas es una muestra chica. Los umbrales hay que revisarlos con consultas reales en la Fase 2.

## Paso 8: instalación en la PC de la demo

Scripts en `herramientas/demo/`. Todo se instala en `C:\AcademIA` **sin permisos de administrador**, así que sirve
para una PC con Windows 10/11 sin acceso de administrador.

```powershell
powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -EnlacesALosArchivos
```

### Qué hace `instalar-demo.ps1`

1. **Bases:** PostgreSQL 16 + pgvector y MariaDB con la copia de la base del sitio (`instalar-entorno-dev.ps1`).
2. **Modelo:** BGE-M3 verificado con su hash (`descargar-modelo.ps1`).
3. **Ingestor y API:** los publica *self-contained* en `C:\AcademIA\ingestor` (135 MB) y `C:\AcademIA\api`
   (162 MB, Fase 2); no hace falta instalar .NET. Junto
   al `.exe` quedan `ejecutar-ingesta.bat`, `vigilar-ingesta.bat`, `reporte-ingesta.bat`, `consultar-indice.bat`
   y las consultas del piloto.
4. **Configuración:** en variables de entorno del usuario (las contraseñas nunca van al `appsettings.json`).
5. **Esquema y verificación:** `--migrar` y `--verificar-modelo`.
6. **Tarea programada `\AcademIA\AcademIA`:** se ejecuta al iniciar sesión, sin ventana. Corre
   `C:\AcademIA\scripts\iniciar-academia.ps1`, que inicia las bases (con reintentos), la API de búsqueda en
   `http://localhost:5080` y deja el ingestor en modo
   vigilancia. Si el ingestor se cae, lo vuelve a iniciar a los 5 minutos. No tiene límite de tiempo y sigue con la
   notebook a batería. Si el índice está vacío, la primera vuelta hace la carga inicial.

Se puede ejecutar de nuevo para actualizar el ingestor: detiene el que está corriendo, reemplaza los archivos y
vuelve a iniciar la tarea. Lo ya instalado (bases, modelo) se saltea.

| Parámetro | Para qué |
|---|---|
| `-RaizSitio` | Carpeta `investigacion` del sitio PHP. Por defecto, la de `Proyecto UCSE` del repositorio. |
| `-UrlBaseSitio` | URL del sitio para los enlaces (por defecto `http://localhost/investigacion`). |
| `-EnlacesALosArchivos` | Si el sitio PHP no está publicado en la PC: los enlaces abren el PDF directo desde la carpeta (`file:///...pdf#page=N`), en la página citada. |
| `-MySqlDelSitio` | Cadena de conexión al MySQL del propio sitio (usuario de solo lectura). La MariaDB propia no se inicia. Hace falta, por ejemplo, con WampServer, que también usa el puerto 3306. |
| `-Publicacion` | Carpeta con el ingestor ya publicado en otra PC, si la de la demo no tiene el SDK de .NET. |
| `-CacheEmbeddings` | `cache-bge-m3.bin` de otra PC: la carga inicial pasa de unas 2 horas a minutos, porque no recalcula vectores. |
| `-SinTarea`, `-SinVerificar` | Para no registrar la tarea o no verificar el modelo. |

**Runtime de Visual C++:** llama.cpp y ONNX Runtime lo necesitan, y una PC recién instalada puede no tenerlo (instalarlo
pide administrador). El instalador copia esas DLL, que vienen en el paquete de PostgreSQL de conda-forge, junto a
cada programa.

**Kit para otra PC:** `herramientas\demo\preparar-kit.ps1 -Destino E:\kit` arma en esta PC un kit de 6,6 GB con el
ingestor y la API ya publicados, los modelos, el caché de vectores y una copia del repositorio con `Proyecto UCSE`.
En la PC nueva no hace falta .NET, las descargas bajan a ~400 MB y la primera indexación tarda minutos. Paso a paso
completo: [docs/INSTALACION-PC-NUEVA.md](docs/INSTALACION-PC-NUEVA.md).

**Otros scripts** (quedan copiados en `C:\AcademIA\scripts`):
- `detener-academia.ps1`: detiene la tarea, el ingestor y las bases. `-DejarBases` detiene solo el ingestor.
  Cortar una indexación a la mitad es seguro.
- `desinstalar-demo.ps1`: detiene todo y borra la tarea. `-BorrarTodo` además borra las variables de entorno y
  `C:\AcademIA`. No toca el sitio PHP.

### Instalación en esta PC (14/12/2026)

- Instalado con `-EnlacesALosArchivos`, porque esta PC no tiene WampServer ni otro servidor web en el puerto 80.
- `--verificar-modelo` con el `.exe` publicado: OK, 1,37 s por fragmento.
- La tarea quedó registrada y corriendo. El ingestor en vigilancia usa 170 MB mientras no tiene nada que indexar (el
  modelo se carga recién cuando hace falta y después queda en memoria, unos 1,5 GB).
- No se probó un reinicio real de la PC: la tarea se inició a mano con la misma acción que usa al iniciar sesión.

**Prueba de punta a punta del disparo (CU-07 y CU-08).** Sin tocar la carpeta `Proyecto UCSE`, se simuló en la
copia local de la base (MariaDB de `C:\AcademIA`) que un investigador sube un informe final: se agregó una actividad
FINALIZACION al proyecto 85 que apunta a un PDF del sitio que ninguna actividad usaba.

| Momento | Qué pasó |
|---|---|
| 17:58:52 | Se agrega la actividad en MySQL |
| 17:59:22 | La vigilancia la detecta como **nueva** (siguiente ciclo) |
| 18:00:03 | **Indexada**: 18 fragmentos, 16 páginas, en 41 s. Ya aparece en las búsquedas, con enlace al PDF |
| 18:00:45 (aprox.) | Se borra la actividad en MySQL |
| 18:02:03 | La vigilancia la da de **baja** y borra sus fragmentos y su copia |

Desde que se carga el informe hasta que es consultable pasaron unos 70 segundos. La actividad de prueba se borró, así
que el índice quedó igual que antes (73 informes).

Durante la búsqueda de un archivo para la prueba apareció otro dato: varios PDF de la carpeta que ninguna actividad
usa son copias idénticas de informes ya indexados. Si alguien los vuelve a cargar, el ingestor los marca como
`duplicado` y no los indexa dos veces.

### Para la PC de la demo

- **Copiar el repositorio con la carpeta `Proyecto UCSE`** (no está en git): de ahí salen la copia de la base y los PDF.
- **Con el sitio PHP publicado** (WampServer): ver [Prueba con el sitio PHP de UCSE](#prueba-con-el-sitio-php-de-ucse-wampserver).
- **Para ahorrar las 2 horas de carga inicial**, copiar `C:\AcademIA\datos\embeddings\cache-bge-m3.bin` de esta PC y
  pasarlo con `-CacheEmbeddings`.
- Para producción (fuera del alcance de la demo), las bases conviene instalarlas como servicios de Windows, con
  permisos de administrador: `pg_ctl register` y `mariadbd --install`.

### Sitio PHP de UCSE en local (sin WampServer)

Para probar y para la integración del chat: una **copia** del sitio del Área de Investigación corriendo en esta PC, sin
administrador. La carpeta `Proyecto UCSE` no se modifica.

```powershell
powershell -ExecutionPolicy Bypass -File herramientas\sitio-local\instalar-sitio-local.ps1   # una vez (después, iniciar)
powershell -ExecutionPolicy Bypass -File herramientas\sitio-local\iniciar-sitio-local.ps1
powershell -ExecutionPolicy Bypass -File herramientas\sitio-local\detener-sitio-local.ps1
```

- **Sitio:** `http://localhost/investigacion/` (si el puerto 80 está ocupado, `:8080`). **Administración:**
  `http://localhost/investigacion/admin/iniciar.php`, con los usuarios de la copia de la base.
- **Qué instala en `C:\AcademIA\sitio`:**
  - PHP 7.0.33 portable, con el servidor web integrado de PHP.
  - Una copia del sitio en `www\investigacion`.
  - Una MariaDB **solo para el sitio** en el puerto 3307, con la copia de la base cargada. No es la de AcademIA, que
    sigue en el 3306.
- **Por qué PHP 7.0 y no 5.5:** PHP 5.6 necesita el runtime de Visual C++ 2012, que pide administrador. El sitio usa
  `mysql_*` y `ereg`, que PHP 7 eliminó: `compat-php5.php` las implementa con `mysqli` y `preg`. Se carga con
  `auto_prepend_file`, sin tocar el código del sitio. No se usa una versión posterior a 7.0 porque desde 7.1 llamar a
  una función con menos argumentos es un error fatal, y el sitio lo hace (`menu()`).
- **La base, configurada como el MySQL 5.6 de WampServer:** `root` sin clave (es lo que espera el código), solo en
  127.0.0.1, latin1 por defecto y `sql_mode` permisivo.
- **Probado:**
  - Las 25 páginas públicas y de administración que solo muestran datos responden bien.
  - La búsqueda pública con "Todas las carreras" lista los proyectos desde la base.
  - Los avisos que quedan en `C:\AcademIA\sitio\logs\php-errores.log` son del propio sitio, y PHP 5.5 también los
    daría: `menu()` sin argumentos, `web/visor.php` incluye un `mysql.php` que no existe, y páginas de prueba.
  - **Falta probar** el ingreso a la administración y la subida de un PDF, que necesitan un usuario del sitio.
- **Datos con doble codificación:** en la sección pública, 51 proyectos muestran `Ã¡` en lugar de `á`. Está así en la
  base original: se cargaron desde la administración (conexión latin1) con texto UTF-8. El sitio real se ve igual.
  AcademIA lo repara en su índice.
- **Integrado con AcademIA:** `instalar-demo.ps1 -SitioLocal` instala el sitio si falta y conecta todo:
  - el ingestor lee la base del sitio (puerto 3307), con el usuario de solo lectura `academia_lectura`, cuya clave se
    genera al azar y queda en `credenciales-dev.json`;
  - el ingestor lee también la carpeta `pdf` de la copia;
  - los enlaces del chat abren el PDF por `http://localhost/investigacion/pdf/...#page=N`;
  - la tarea "AcademIA" levanta también el sitio al iniciar sesión.
  ```powershell
  powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -SitioLocal
  ```
- **Prueba de punta a punta (15/12/2026), con el código del propio sitio:**

  | Hora | Qué pasó |
  |---|---|
  | 17:19:57 | `guardar_eliminar_actividades.php` crea una actividad FINALIZACION en el proyecto 85 y `subir_archivo_pdf.php` sube el PDF (`/pdf/investigacion_85_479.pdf`) |
  | 17:20:39 | La vigilancia de AcademIA la detecta (42 s después) |
  | 17:20:44 | Indexada: 18 fragmentos, 16 páginas. El proyecto 85 muestra los dos informes y el enlace abre el PDF por el sitio |
  | 17:26:07 | El sitio borra la actividad |
  | 17:27:45 | AcademIA la da de baja (~1,5 min) |

  La actividad de prueba se borró, así que el índice volvió a 73 informes. La baja del sitio no borra el PDF: arma la
  ruta como `DOCUMENT_ROOT` + `/pdf/...`, sin `investigacion`, y con WampServer falla igual. Es un error del sitio
  original; el archivo se borró a mano.
- **Chat en el sitio:** el menú de secciones de `web` (portada `web/index.php` y página de Investigaciones) tiene un
  botón **AcademIA** al lado de "Investigaciones". Abre en otra pestaña `web/academia.php`, una página con el diseño del
  sitio que incluye:
  - consulta, filtros por carrera y año, y ejemplos;
  - aviso con los segundos de espera;
  - citas [n] como enlaces al PDF en la página;
  - fuentes, y botón "Resumir proyecto" (CU-04).

  El navegador llama directo a la API de AcademIA (`http://localhost:5080`), que acepta solo el origen del sitio
  (CORS, `Api:OrigenesPermitidos`, que configura `-SitioLocal`). Así se evita un PHP intermedio, que trabaría el
  servidor de PHP (atiende de a un pedido por vez) mientras el modelo local responde. La página y la línea del menú se
  aplican **solo a la copia** (`herramientas\sitio-local\academia\academia.php`). Para el servidor real, ver
  `docs/INTEGRACION-CHAT-PHP.md`.
- **Seguridad:** solo para esta PC. La base del sitio no tiene clave de `root`, igual que en WampServer.
### Prueba con el sitio PHP de UCSE (WampServer)

Sirve para probar el circuito real: un administrador carga un informe final en el sitio y AcademIA lo indexa solo. La
carpeta `Proyecto UCSE` no se modifica: el sitio se **copia** a la carpeta de WampServer.

**Antes de empezar:**
- WampServer instala Apache y MySQL como servicios y necesita los redistribuibles de Visual C++: hacen falta
  **permisos de administrador** para esa parte.
- Usar **WampServer 2.5** (PHP 5.5, MySQL 5.6), que está en `_ instalacion WampServer`. La 3.3 no sirve: el panel
  de administración usa `mysql_connect`, que no existe desde PHP 7.
- WampServer usa el puerto 3306, el mismo que la MariaDB de AcademIA. Por eso, en esta prueba el ingestor lee el
  MySQL de Wamp y la MariaDB propia no se usa.

**Pasos:**

1. **Liberar el puerto 3306:** `powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\detener-academia.ps1`.
2. **Instalar Wamp:** los redistribuibles de `_ instalacion WampServer\all_vc_redist_x86_x64` y después
   `wampserver2.5-apache-2.4.9-mysql-5.6.17-php5.5.12-64b-USO.exe`. El ícono de Wamp tiene que quedar en verde.
3. **Copiar el sitio:** la carpeta `_ sistema completo\investigacion` a `C:\wamp\www\investigacion`.
4. **Cargar la base:** en `http://localhost/phpmyadmin`, crear la base `investiga` e importar
   `_ base de datos\investiga_20261130.sql` (0,3 MB). Después, en la pestaña SQL, crear el usuario de solo lectura
   del ingestor:
   ```sql
   CREATE USER 'academia_lectura'@'localhost' IDENTIFIED BY 'una-clave';
   GRANT SELECT ON investiga.* TO 'academia_lectura'@'localhost';
   ```
5. **Comprobar el sitio:** `http://localhost/investigacion/index.php` y el ingreso de administración
   `http://localhost/investigacion/admin/ingreso.php`, con un usuario de la tabla `usuarios`.
6. **Reinstalar AcademIA apuntando al sitio:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 `
     -RaizSitio C:\wamp\www\investigacion `
     -MySqlDelSitio "Server=localhost;Port=3306;Database=investiga;User ID=academia_lectura;Password=una-clave"
   ```
   El índice ya cargado se conserva: son los mismos informes y los mismos `id_act`, así que la primera corrida da
   73 "sin cambios" y no reindexa. Los enlaces quedan como `http://localhost/investigacion/pdf/...#page=N`.
7. **CU-07, cargar un informe final:** en la administración, entrar a un proyecto sin informe, ir a
   *Seguimientos*, agregar una actividad **FINALIZACION** y subirle un PDF. En unos 2 minutos:
   - `C:\AcademIA\ingestor\reporte-ingesta.bat` lo muestra como indexado, y `C:\AcademIA\datos\reportes\ultima-corrida.md`
     tiene el detalle;
   - `C:\AcademIA\ingestor\consultar-indice.bat "tema del informe"` lo encuentra, y el enlace abre el PDF del sitio
     en la página citada;
   - la ficha del proyecto pasa a decir "Finalizado, con informe final".
8. **CU-08, reemplazar o retirar:** subir otro PDF a la misma actividad (se reindexa como *modificado*) o borrar la
   actividad (se da de *baja* y sus fragmentos salen del índice).

**Qué valida esta prueba que la anterior no:** que el ingestor lea bien MySQL 5.6 (la versión del sitio; hasta ahora
se probó con MariaDB 11.4), que tome el PDF justo después de que el sitio lo sube (espera a que el archivo esté
estable 10 s), y que los enlaces abran en el visor del sitio.

**Para volver a la instalación anterior:** detener los servicios de Wamp (o desinstalarlo) y ejecutar
`instalar-demo.ps1 -EnlacesALosArchivos`.

## Fase 2: API de búsqueda

Código en `src/Academia.Api`. Es un servicio web local (ASP.NET Core, solo lectura) sobre el índice de PostgreSQL.
Lo va a usar el chat de la Fase 3 y, más adelante, el sitio PHP. **No toca el sitio ni su base MySQL**: solo lee el
índice.

```bat
REM En desarrollo (toma las variables de entorno del usuario, como el ingestor)
dotnet run --project src\Academia.Api
REM En la PC de la demo la inicia la tarea "AcademIA": http://localhost:5080/api/estado
```

Pedidos de ejemplo en `src/Academia.Api/Academia.Api.http`. La descripción OpenAPI está en `/openapi/v1.json`.

### Endpoints

| Método y ruta | Para qué | Casos de uso |
|---|---|---|
| `GET /api/estado` | Estado de la API, si el modelo está cargado y totales del índice. No pide clave | |
| `GET /api/buscar?q=...` | Búsqueda híbrida. Filtros opcionales: `carrera`, `anioDesde`, `anioHasta`, `autor`, `tipo`, `soloConInforme`; `max` de 1 a 20 (5 por defecto) | CU-01, CU-02, CU-03 |
| `GET /api/proyectos/{idInv}` | Ficha completa: metadatos, estado, informes finales con enlace y sus secciones con la página donde empiezan | CU-04, CU-06 |
| `GET /api/proyectos/{idInv}/relacionados` | Proyectos parecidos (umbral 0,65) | CU-05 |
| `GET /api/fragmentos/{chunkId}/contexto` | El fragmento con las páginas completas donde aparece. `paginasAlrededor` de 0 a 2 suma páginas antes y después | CU-03 (ventana ampliada para el chat) |
| `GET /api/informes/{documentoId}/paginas?desde=&hasta=` | Texto de hasta 30 páginas de un informe | CU-04 (resumir) |
| `GET /api/filtros` | Valores que existen para filtrar: carreras, tipos de proyecto y rango de años | CU-02 |

Cada fragmento de `/buscar` trae su `chunkId` y su `documentoId`, para que el chat pida después el contexto o las
páginas. Si ningún proyecto llega al umbral, la respuesta trae `sinEvidencia: true` y un `mensaje` para mostrar, y
el chat no tiene que inventar una respuesta.

Ejemplo (`GET /api/buscar?q=turismo rural&max=1`, recortado):

```json
{
  "consulta": "turismo rural",
  "sinEvidencia": false,
  "mejorSimilitud": 0.66,
  "milisegundos": 117,
  "proyectos": [{
    "idInv": 79,
    "titulo": "QUE PRINCIPIOS VINCULABLES A LA NARRATIVA TRANSMEDIA ... TURISMO RURAL DEL DEPARTAMENTO CASTELLANOS ...",
    "carreras": ["LIC. EN COMUNICACION SOCIAL"],
    "anio": 2023,
    "tieneInforme": true,
    "similitud": 0.659,
    "fragmentos": [{
      "chunkId": 2272,
      "documentoId": "01a261f6-bf50-7f19-8e51-b9fe3a8214b4",
      "tipo": "fragmento",
      "paginaInicio": 10,
      "paginaFin": 11,
      "texto": "A la hora de tomar el TR como eje de nuestra investigación, ...",
      "enlace": "http://localhost/investigacion/pdf/investigacion_79_331.pdf#page=10"
    }]
  }]
}
```

### Errores

Todos los errores salen en formato *problem details* (RFC 9457), con mensajes en castellano y sin datos internos:

| Código | Cuándo |
|---|---|
| 400 | Falta `q`, `max` fuera de rango, años al revés, más de 30 páginas |
| 401 | Falta la clave o no es correcta (solo si se configuró `Api:Clave`) |
| 404 | El proyecto, fragmento o informe no existe o no es consultable |
| 503 | PostgreSQL no responde o faltan los archivos del modelo |

### Configuración (`src/Academia.Api/appsettings.json`)

| Clave | Descripción |
|---|---|
| `Urls` | Dónde escucha. Por defecto `http://localhost:5080`: **solo desde la misma PC** |
| `ConnectionStrings:Indice` | PostgreSQL. Como en el ingestor, va en la variable de entorno `ConnectionStrings__Indice` |
| `Api:Clave` | Si tiene valor, cada pedido (salvo `/api/estado`) tiene que traer el encabezado `X-Api-Key`. Vacía por defecto |
| `Api:OrigenesPermitidos` | Orígenes que pueden llamar desde el navegador (CORS), por ejemplo `["http://localhost"]`. Vacío por defecto |
| `Api:PrecargarModelo` | Carga el modelo al iniciar (unos 5 s) para que la primera consulta no tarde. Por defecto `true` |
| `Busqueda:*`, `Modelo:*` | Los mismos que usa el ingestor (umbrales, URL del sitio, carpeta del modelo) |

### Integración futura con el sitio PHP

No está en el alcance actual, pero la API ya lo contempla. Hay dos formas:
- **Desde el navegador:** el JavaScript de la página llama a la API. Hay que agregar el origen del sitio en
  `Api:OrigenesPermitidos`.
- **Desde PHP (recomendada):** un archivo PHP chico reenvía la consulta a `http://localhost:5080`. La API sigue
  escuchando solo en la PC, y la clave (`Api:Clave`) queda en el servidor, no en el navegador.

### Pruebas

- **Automáticas** (`tests/Academia.Tests/ApiTests.cs`, 15): rutas, validaciones, 404, clave, 503 con la base caída,
  formato JSON (camelCase, enums como texto) y descripción OpenAPI. Usan un buscador falso: no necesitan
  PostgreSQL ni el modelo.
- **Con el índice real:** todos los endpoints responden. La búsqueda tarda entre 120 y 400 ms. La API publicada la
  inicia la tarea programada y usa unos 1,4 GB con el modelo cargado.

### Limitaciones conocidas

- **Consultas de una sola palabra:** "violencia" con filtros trae menos proyectos que una frase. El modelo tiene poco
  significado para comparar y varios quedan bajo el umbral. El agente de la Fase 3 va a reformular la pregunta del
  usuario en una frase completa antes de buscar.
- **Memoria:** la API y el ingestor cargan cada uno su propio modelo. Con los dos indexando a la vez son unos 3 GB:
  en una PC de 16 GB alcanza.
- **Secciones:** el detalle de un proyecto lista hasta 80 por informe, con el mismo ruido de títulos del Paso 2.

## Fase 3: chat (modelo local o en la nube)

Código en `src/Academia.Chat`. El chat se usa por la API: `POST /api/chat` y `POST /api/proyectos/{id}/resumen`.
El modelo de lenguaje se elige por configuración: `Chat:Proveedor` = `local` o `nube`. Cambiarlo es solo configuración y
reiniciar la API. Las instrucciones y el flujo son los mismos en los dos casos, así que las respuestas se pueden
comparar con las mismas preguntas.

### Cómo responde

Es un flujo fijo de recuperación y generación (RAG), no un agente que decide solo qué hacer. Así funciona igual con un
modelo local chico y con uno en la nube, y cada respuesta usa **una sola llamada al modelo**:

1. **Busca** con la búsqueda híbrida de la Fase 2, con los filtros que mande el pedido (CU-02). En una pregunta de
   seguimiento ("¿y qué metodología usó ese proyecto?") suma la pregunta anterior a la búsqueda.
2. **Sin evidencia:** si ningún proyecto supera el umbral, responde un mensaje fijo ("No encontré investigaciones sobre
   ese tema…") **sin llamar al modelo** (CU-01, CU-03). Así no puede inventar una respuesta.
3. **Con evidencia:** le pasa al modelo hasta 5 fragmentos numerados: el mejor de cada proyecto y, si sobra lugar, el
   segundo. Cada fragmento lleva su encabezado: proyecto, año, carrera, si tiene informe final, sección y página.
4. Las instrucciones le piden **usar solo esas fuentes, no inventar y citar [n]** después de cada dato.
5. Devuelve la respuesta con las fuentes (proyecto, sección, página y enlace al PDF en esa página) y marca cuáles citó.
   Si el modelo cita un número que no existe (por ejemplo [7] con 5 fuentes), esa cita se quita.

**Resumen (CU-04):** toma del informe final una página de cada parte detectada en el Paso 2 (resumen, objetivos,
metodología, resultados, conclusiones) y le pide al modelo un resumen con esos cuatro títulos, de hasta 250 palabras. Si
el proyecto no tiene informe, resume el resumen de la ficha y lo aclara.

### Endpoints

| Método y ruta | Cuerpo | Devuelve |
|---|---|---|
| `POST /api/chat` | `{ "pregunta": "...", "historial": [{ "rol": "usuario"\|"asistente", "texto": "..." }], "filtros": { "carrera", "anioDesde", "anioHasta", "autor", "tipo", "soloConInforme" } }` (historial y filtros opcionales) | `respuesta`, `sinEvidencia`, `fuentes` (número, proyecto, sección, página, enlace, `citada`), `consultaBusqueda`, proveedor, modelo, tokens y tiempos |
| `POST /api/proyectos/{idInv}/resumen` | — | `resumen`, `basadoEn` (informe final o ficha), `paginas` usadas con su enlace, proveedor, modelo, tokens y tiempo |

`/api/estado` informa además el proveedor y el modelo del chat. Si el modelo no responde, la API devuelve **503** con la
indicación (por ejemplo, cómo iniciar el modelo local).

### Modelo local

- **Motor:** [llama.cpp](https://github.com/ggml-org/llama.cpp) (`llama-server`, licencia MIT), compilación para CPU de
  Windows. Portable, sin administrador. Solo escucha en `127.0.0.1:8081` y expone una API compatible con OpenAI.
- **Modelo:** Qwen3-4B (Alibaba, licencia Apache 2.0), cuantizado Q4_K_M (2,4 GB), del repositorio oficial
  `Qwen/Qwen3-4B-GGUF`. Se usa sin la fase de "pensar": en CPU triplica el tiempo y aporta poco para responder sobre
  fuentes.
- **Instalación:** `herramientas\entorno-dev\instalar-modelo-local.ps1` descarga los dos y verifica el SHA-256 que
  publica cada origen. `iniciar-modelo-local.ps1` lo inicia; la tarea de la demo lo inicia sola.
- **Otro modelo:** cualquier GGUF compatible con llama.cpp (por ejemplo Ministral 3 3B o Granite 4.2 3B, también Apache
  2.0): `instalar-modelo-local.ps1 -Repositorio ... -Archivo ...` e `iniciar-modelo-local.ps1 -Archivo ...`. También
  sirve cualquier servidor compatible con OpenAI (Ollama, LM Studio) cambiando `Chat:Local:Url`.
- **Memoria:** unos 5 GB mientras está iniciado (modelo y contexto de 8.192 tokens).

### Modelo local con placa de video NVIDIA

En CPU cada respuesta tarda de 1 a 3 minutos. Con una placa NVIDIA, el modelo corre en la placa y responde en
segundos. Las mismas instrucciones sirven para las dos PC: **la placa se detecta sola y, si no hay, todo sigue igual
que en CPU.**

- **Qué se instala de más** (`instalar-modelo-local.ps1`, solo si detecta una placa NVIDIA con driver, o con
  `-Aceleracion gpu` para armar el kit en una PC sin placa):
  - llama.cpp compilado con CUDA 12.4 y su runtime (`cudart`), 764 MB, en `C:\AcademIA\llm\llama.cpp-cuda`. CUDA 12.4
    y no 13: funciona con drivers desde la versión 527 y con placas más viejas. No hace falta instalar el CUDA Toolkit.
  - Qwen3-8B Q4_K_M (Apache 2.0, 4,8 GB, `Qwen/Qwen3-8B-GGUF`), si la placa tiene 8 GB o más. Responde mejor que
    Qwen3-4B (por ejemplo, menos datos sin citar) y en la placa sigue siendo rápido.
  - La versión para CPU y Qwen3-4B se instalan siempre: son el respaldo.
- **Cómo elige al iniciar** (`iniciar-modelo-local.ps1`, cada vez que arranca la tarea):
  1. Pregunta a la versión CUDA qué placas ve (`--list-devices`). Es la misma comprobación que hace al cargar el modelo:
     si falta la placa, el driver o la versión CUDA, no aparece ninguna.
  2. Con placa: carga Qwen3-8B (Qwen3-4B si la placa tiene menos de 8 GB) con todas las capas que entren en la placa,
     contexto en 8 bits y **2 consultas a la vez**.
  3. Sin placa, o si la carga en la placa falla: CPU con Qwen3-4B, exactamente como antes. El motivo queda en
     `C:\AcademIA\logs\academia-inicio.log`.
  4. Lo que quedó andando se guarda en `C:\AcademIA\llm\modelo-activo.json`, y el chat informa ese modelo en cada
     respuesta.
- **Forzar:** `-Aceleracion cpu` en `instalar-demo.ps1` (queda guardado para cada inicio) o en
  `iniciar-modelo-local.ps1`.
- **Medir:** `herramientas\pruebas\medir-modelo-local.ps1` manda al modelo que está corriendo un pedido del tamaño de
  una respuesta típica (~2.300 tokens de entrada y 300 de salida) y deja un reporte en `C:\AcademIA\datos\reportes`.
  Para la calidad de las respuestas: `probar-chat.ps1`.

**Probado en esta PC (sin placa NVIDIA), sobre el puerto 8082 para no tocar el chat:**

| Caso | Resultado |
|---|---|
| Inicio normal | Detecta que no hay placa y usa la CPU con Qwen3-4B, como antes |
| Forzar la placa sin tenerla | Avisa y sigue con la CPU |
| Placa simulada que falla al cargar | Avisa y sigue con la CPU: el chat no se cae |
| Placa simulada que carga bien | La versión CUDA acepta las opciones de la placa: 2 consultas a la vez, 8.192 tokens cada una |
| Descarga de la versión CUDA y Qwen3-8B | Verificadas con su SHA-256. Ahora las descargas se reintentan ante cortes y continúan donde quedaron |

**Probado en la PC con placa (16/12/2026): i5-11400F, 16 GB, RTX 3060 Ti de 8 GB, driver 616.92, Windows 10 Pro.**
Instalada por el camino B (desde cero, sin kit) con `instalar-demo.ps1 -SitioLocal`.

| Medición (`medir-modelo-local.ps1`, ~2.300 tokens de entrada y 300 de salida) | CPU, Qwen3-4B (PC de desarrollo) | Placa, Qwen3-8B |
|---|---:|---:|
| Lectura | 39 tokens/s | ~2.370 tokens/s |
| Escritura | 11 tokens/s | ~63 tokens/s |
| Respuesta típica | 1 a 3 min | **~6 s** |

Coincide con lo estimado antes de probarlo (2.000 a 3.000 tokens/s de lectura, 60 a 75 de escritura, 5 a 6 s). Carga
del modelo: 11 s. Ocupa ~6 GB de los 8 GB de la placa y ~1,3 GB de RAM. Los tiempos de `probar-chat.ps1` están en
"Resultados con el modelo local en la placa", más abajo.

Problemas que aparecieron en esa PC y se corrigieron:
- **La placa no se detectaba:** `instalar-modelo-local.ps1` leía la salida de `nvidia-smi` con `| Select-Object -First 1`,
  y en PowerShell 5.1 eso corta el programa antes de que termine: `$LASTEXITCODE` quedaba en -1 (9 de cada 10 veces) y
  se instalaba solo lo de CPU, sin avisar. Ahora se lee toda la salida y se toma la primera línea.
- **Una descarga cortada empezaba de cero:** al cambiar de wifi a cable, curl falló y el script borró 1,2 GB ya bajados.
  Ahora cada reintento es un curl nuevo con `-C -` (el `--retry` propio de curl también descarta lo bajado en esa
  llamada), hasta 8 intentos con espera creciente, y se corta una conexión colgada (un minuto sin datos). Probado
  cortando curl dos veces a mitad de una descarga: siguió desde donde quedó y el SHA-256 coincidió.

Con la placa, el procesador y la RAM pesan poco, pero conviene cerrar juegos y programas que usan la placa (Wallpaper
Engine, por ejemplo): si al iniciar no queda memoria de video, el modelo arranca en la CPU.

### Modelo en la nube (Claude)

- `Chat:Proveedor` = `nube`, con la clave en la variable de entorno `ANTHROPIC_API_KEY` (nunca en el archivo).
- `Chat:Nube:Modelo`: `claude-opus-5-5` (por defecto, el de mejor calidad), `claude-sonnet-5-5` o `claude-haiku-5-5` (el
  más económico). `Chat:Nube:Esfuerzo`: `low` (por defecto; alcanza para responder sobre fuentes), `medium` o `high`.
- Usa el SDK oficial de Anthropic para .NET. En Opus y Sonnet activa el *fallback* del servidor: si el modelo rechaza
  un pedido por sus filtros de seguridad, Anthropic lo reintenta con el modelo recomendado en la misma llamada.
- **Todavía no se probó:** hace falta comprar créditos de API (mínimo US$5; el plan Pro de Claude no incluye API).
  Compila y tiene las mismas pruebas de flujo que el local, con un modelo falso.
- Qué viaja a la nube: la pregunta, el historial y los fragmentos elegidos (con los datos personales ya enmascarados
  en el Paso 2). No se envía el PDF ni la base.

### Configuración (`src/Academia.Api/appsettings.json`, sección `Chat`)

| Clave | Descripción |
|---|---|
| `Proveedor` | `local` o `nube` |
| `MaxFragmentos` / `MaxCaracteresPorFragmento` | Fuentes que recibe el modelo (5) y su largo (1.500 caracteres). Menos = más rápido en local |
| `MaxTokensRespuesta` | Largo máximo de la respuesta (700) |
| `MaxHistorial` | Mensajes anteriores que se usan en un seguimiento (4) |
| `MaxCaracteresResumen` | Texto del informe que se usa para resumir (9.000) |
| `Local:Url`, `Local:Modelo`, `Local:Temperatura`, `Local:TimeoutSegundos`, `Local:DesactivarPensamiento` | Servidor local |
| `Nube:Modelo`, `Nube:Esfuerzo`, `Nube:TimeoutSegundos` | Claude |

### Probar y comparar

`herramientas\pruebas\probar-chat.ps1` hace las mismas 10 consultas (CU-01, CU-02, CU-03, un seguimiento, dos sin
respuesta y un resumen) y guarda las respuestas, las fuentes, los tiempos y los tokens en
`CarpetaDatos\reportes\prueba-chat-<proveedor>-<fecha>.md`. Para comparar con la nube: cambiar `Chat:Proveedor`,
reiniciar la API y volver a correrlo.

### Resultados con el modelo local (Qwen3-4B en esta PC: i5 de 4 núcleos, 16 GB, sin placa de video)

Velocidad medida directamente en `llama-server`: lee unos 39 tokens por segundo y escribe unos 11.

| Caso | Tiempo | Tokens (entrada + salida) |
|---|---:|---:|
| CU-01 turismo rural | 160 s | 2.499 + 221 |
| CU-01 ludopatía en adolescentes | 102 s | 1.643 + 236 |
| CU-01 diferencia de sueldos | 31 s | 737 + 148 |
| CU-03 vulnerabilidades de Windows | 93 s | 2.184 + 165 |
| CU-03 aislamiento y comercios | 86 s | (similar) |
| CU-02 violencia, filtro Psicología | 106 a 129 s | 2.008 + 277 |
| Seguimiento ("¿y qué metodología usó el de Ramona?") | 118 s | 2.476 + 218 |
| Dos preguntas sin respuesta (ibuprofeno, alfajores) | 0,2 a 0,4 s | sin llamar al modelo |
| CU-04 resumen del proyecto 131 | 69 s | 920 + 318 |

**Calidad:** las respuestas están en castellano, nombran los proyectos correctos y las citas [n] apuntan al proyecto y
la página que corresponden. El seguimiento entendió que "el de Ramona" era el proyecto 112 y respondió su metodología.
Los resúmenes respetan los cuatro títulos y dicen "No figura en el texto disponible" cuando falta una parte.

Problemas que aparecieron en las pruebas y se corrigieron:
- **El modelo expandió mal la sigla:** escribió "Universidad de Cuyo". Ahora las instrucciones dan el nombre completo
  de la UCSE y piden no completar la sigla.
- **Nombraba dos veces el mismo proyecto** cuando dos fuentes eran fragmentos suyos. Las fuentes ahora van agrupadas
  bajo un único encabezado por proyecto.
- **El script de prueba mandaba las preguntas mal codificadas:** Windows PowerShell 5.1 lee como ANSI un `.ps1` UTF-8
  sin firma. Se guardó con BOM.

Lo que queda, propio de un modelo de 4B: a veces no da el año y la carrera de cada proyecto, a veces agrega un dato de
la ficha (por ejemplo, el director) sin citarlo, y hay algún error de concordancia. Algunas fuentes repiten casi el
mismo texto por el solapamiento entre fragmentos consecutivos.

**Memoria con todo corriendo:** modelo local 5,3 GB, API 1,4 GB, ingestor 0,2 GB, más PostgreSQL y MariaDB. Entra en
16 GB, pero conviene no abrir mucho más en la PC de la demo.

**Para que sea más rápido en local:** bajar `Chat:MaxFragmentos` a 3 o 4 y `MaxCaracteresPorFragmento` a 1.200 (menos
para leer), o usar un modelo de 3B. Una placa de video NVIDIA lo lleva a pocos segundos (ver "Modelo local con placa
de video NVIDIA"). Con Claude en la nube también serían segundos.

### Resultados con el modelo local en la placa (Qwen3-8B, RTX 3060 Ti)

Mismas 10 consultas de `probar-chat.ps1`, 16/12/2026, con los 73 informes indexados. 10 casos, 0 con error.

| Caso | Qwen3-4B en CPU (PC de desarrollo) | Qwen3-8B en la placa | Tokens (entrada + salida) |
|---|---:|---:|---:|
| CU-01 turismo rural | 160 s | 7,8 s | 2.746 + 473 |
| CU-01 ludopatía en adolescentes | 102 s | 3,3 s | 1.649 + 173 |
| CU-01 diferencia de sueldos | 31 s | 2,6 s | 781 + 153 |
| CU-03 vulnerabilidades de Windows | 93 s | 3,3 s | 2.068 + 161 |
| CU-03 aislamiento y comercios | 86 s | 3,1 s | 1.574 + 166 |
| CU-02 violencia, filtro Psicología | 106 a 129 s | 5,0 s | 2.018 + 278 |
| Seguimiento ("¿y qué metodología usó el de Ramona?") | 118 s | 5,0 s | 3.088 + 232 |
| Dos preguntas sin respuesta | 0,2 a 0,4 s | 0,1 s | sin llamar al modelo |
| CU-04 resumen del proyecto 131 | 69 s | 5,8 s | 932 + 334 |

La primera consulta después de iniciar tarda un poco más (12 s la de turismo rural). Las respuestas largas (~470
tokens) tardan 8 a 12 s.

**Calidad:** mejor que Qwen3-4B. Da el año y la carrera de cada proyecto, el seguimiento entendió que "el de Ramona" es
el proyecto 112 y respondió con su metodología (página 47), el resumen respeta los cuatro títulos y, en CU-02, avisa
que el proyecto 126 no tiene informe final cargado (dato de la ficha, citado). Para revisar: en turismo rural suma el
proyecto 114 a partir de un fragmento de su bibliografía y le atribuye temas que ese fragmento probablemente no dice; en
la consulta sobre Windows presenta como propias de Windows definiciones generales de vulnerabilidad del marco teórico.

## Pendientes generales

- [x] Push de la rama `fase1/ingesta`.
- [x] Paso 3: fragmentos por sección y ficha por proyecto.
- [x] Paso 4: embeddings BGE-M3 en ONNX (CPU). Falta medir en la PC de la demo, si no es esta.
- [x] Paso 5: indexación transaccional `pendiente` → `indexado`, conectada a la corrida.
- [x] Carga inicial completa de los 73 informes (2 h 15 min).
- [x] Paso 6: registro de corridas, logs y reporte final.
- [x] Paso 7: piloto de punta a punta y consultas de prueba de los casos de uso.
- [ ] Sumar al piloto consultas reales de los investigadores (las actuales las escribí a partir de los títulos).
- [x] Paso 8: instalación en la PC de la demo (instalador, tarea programada, vigilancia).
- [ ] Probar la instalación en la PC definitiva de la demo y un reinicio real.
- [x] Sitio PHP de UCSE corriendo en local sin WampServer (`herramientas\sitio-local`).
- [x] AcademIA integrado con el sitio local (`instalar-demo.ps1 -SitioLocal`): carga y baja de un informe con el código del sitio, de punta a punta.
- [ ] Probar el ingreso a la administración con un usuario real del sitio.
- [x] Botón "AcademIA" en el menú de secciones del sitio local, con el chat conectado al modelo local.
- [x] Fase 2: API de búsqueda (búsqueda, proyecto, relacionados, contexto, páginas, filtros), integrada a la instalación.
- [x] Fase 3: chat con modelo configurable (local o nube), probado en local con Qwen3-4B.
- [x] Fase 3: soporte para placa NVIDIA (CUDA + Qwen3-8B), con respaldo automático a CPU. Probado sin placa.
- [x] Fase 3: en la PC con RTX 3060 Ti, medir con `medir-modelo-local.ps1` y comparar la calidad con `probar-chat.ps1` (~6 s por respuesta).
- [x] Instalación desde cero (camino B) en la PC con RTX 3060 Ti: 73 informes indexados, piloto 39/39 y 5/5.
- [ ] En la PC con RTX 3060 Ti: reiniciar y comprobar que todo arranque solo y que el modelo siga en la placa.
- [x] Fusionar `fase2/api` a `main`.
- [ ] Fase 3: probar con Claude (`Chat:Proveedor = nube`, requiere créditos de API) y comparar con `probar-chat.ps1`.
- [ ] Fase 3: decidir el modelo definitivo (calidad, tiempo de respuesta, costo y privacidad).
- [ ] Integrar el chat al sitio PHP: ver [docs/INTEGRACION-CHAT-PHP.md](docs/INTEGRACION-CHAT-PHP.md) (~3 a 5 días).
- [ ] Probar la instalación con el kit en una PC limpia (docs/INSTALACION-PC-NUEVA.md).
- [ ] Decidir si `Context/` (documentos de contexto) se versiona en el repo.
