# AcademIA

Módulo RAG del *Ecosistema Inteligente UCSE DAR*: permite preguntar en lenguaje natural sobre las
investigaciones del área (por ejemplo, "¿existe alguna investigación sobre X?") y responder con el
proyecto, un fragmento y el enlace al PDF en la página exacta.

Este repositorio contiene la **Fase 1: ingesta y pre-indexación**. El sitio PHP existente
(`Proyecto UCSE/`) es solo de referencia y **no se modifica**.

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
- **Proyectos sin informe final:** en el Paso 3 se indexará además una *ficha* por proyecto (título, resumen, palabras
  clave, carrera, director), para que el chat pueda decir "existe una investigación sobre X, todavía en curso".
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
5. Deja los documentos nuevos o modificados en estado `pendiente` para los pasos 2 a 5 (parsing, chunking, embeddings, indexación).
6. Registra la corrida y el detalle de cada novedad. En modo vigilancia, las corridas sin novedades no se guardan.

Protección: si MySQL no devuelve ninguna actividad pero el índice tiene documentos activos, la
corrida se aborta, para no dar de baja todo el índice por un error de conexión o de configuración.

### Estados de un documento

| Estado      | Significado |
|-------------|-------------|
| `pendiente` | Copiado; falta parsing, chunking e indexación (pasos 2-5). |
| `indexado`  | Consultable por el chat. Es el único estado que debe usar la Fase 2. |
| `error`     | Ver `motivo`. Se reintenta en cada corrida. |
| `duplicado` | Mismo contenido que `duplicado_de`. |
| `baja`      | La actividad ya no existe; sin páginas ni chunks. |

## Disparo de la ingesta

El sitio PHP no se modifica, así que el ingestor **consulta MySQL periódicamente** y detecta
cuando se carga un PDF en una actividad FINALIZACION:

- `vigilar-ingesta.bat` → modo `--vigilar`, consulta cada `IntervaloVigilanciaSegundos` (120 por defecto). Para la demo, se puede programar en el Programador de tareas de Windows con el disparador "Al iniciar el sistema".
- `ejecutar-ingesta.bat` → una sola corrida (manual o programada).

Cada ciclo sin cambios solo hace dos consultas y compara tamaño y fecha de unos 70 archivos: es liviano.

## Estructura

```
Academia.slnx
src/Academia.Domain          Entidades (Proyecto, Documento, Pagina, Chunk, Corrida) y enums
src/Academia.Ingestion       Orquestador del Paso 1, resolución de rutas, copia+hash, bloqueo;
                             Extraccion/ con la lectura y limpieza de PDF del Paso 2
src/Academia.Infrastructure  EF Core + Npgsql + pgvector (DbContext, migración), lector MySQL
src/Academia.Ingestor        El .exe, appsettings.json y los .bat
tests/Academia.Tests         Pruebas (xUnit)
db/esquema-inicial.sql       Script SQL idempotente generado desde la migración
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
```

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

Las contraseñas **no** van en el archivo: se definen como variables de entorno
`ConnectionStrings__Indice` y `ConnectionStrings__Investigaciones`. Cualquier clave también se puede
pasar por línea de comandos, por ejemplo `--Ingesta:RaizSitio=D:\www\investigacion`.

## Uso

```bat
dotnet build
dotnet test

REM Crear o actualizar el esquema en PostgreSQL (o aplicar db\esquema-inicial.sql a mano)
Academia.Ingestor.exe --migrar

REM Una corrida
ejecutar-ingesta.bat

REM Vigilancia continua (Ctrl+C para salir)
vigilar-ingesta.bat
```

Códigos de salida: `0` OK · `1` hubo archivos con error · `2` ya hay una corrida en curso · `3` fallo general o configuración inválida.
Los logs quedan en `CarpetaDatos\logs\ingesta-AAAAMMDD.log`.

Publicación para el servidor:
```bat
dotnet publish src/Academia.Ingestor -c Release -r win-x64 --self-contained -o publish
```

## Estado de la Fase 1

| Paso | Descripción | Estado |
|------|-------------|--------|
| 0 | Esqueleto, modelo de datos y migración | Hecho |
| 1 | Sincronización con MySQL, detección de cambios, copia, corridas | Hecho. Probado contra las bases reales: 73 nuevos en la primera corrida, 73 sin cambios en la segunda |
| 2 | Parsing del PDF por página (PdfPig), limpieza de encabezados y pies | En curso (ver abajo) |
| 3 | Chunking (~400 tokens, solapamiento 60-80, encabezado de contexto) + ficha por proyecto | Pendiente |
| 4 | Embeddings BGE-M3 en ONNX Runtime (CPU) | Pendiente |
| 5 | Indexación transaccional de `pendiente` → `indexado` | Pendiente |
| 6 | Reporte de corridas | Parcial (tablas y log hechos en el Paso 1) |
| 7 | Integración con PostgreSQL/MySQL reales y piloto | Pendiente |
| 8 | Instalación y publicación en el servidor | Pendiente |

## Paso 2: extracción de texto (en curso)

Código en `src/Academia.Ingestion/Extraccion/`. Todavía no está conectado a la corrida: por ahora solo se usa en el
modo de revisión, que lee las copias de `CarpetaDatos\documentos` y escribe un reporte para revisarlo a mano.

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
- [ ] Conectar la extracción con la indexación (se guarda en el Paso 5, junto con las páginas y los chunks).

## Pendientes generales

- [x] Push de la rama `fase1/ingesta`.
- [ ] Paso 3: chunking por sección usando los títulos del Paso 2, excluyendo índice y bibliografía, y descartando
      chunks que sean solo números de tablas. Ficha por proyecto (título, resumen, equipo, carrera), también para los
      62 proyectos sin informe final.
- [ ] Paso 4: embeddings BGE-M3 en ONNX (CPU), medir el tiempo de los 73 documentos en la PC de la demo.
- [ ] Paso 5: indexación transaccional `pendiente` → `indexado`, que guarde páginas y chunks y conecte el disparo.
- [ ] Paso 6: reporte de corridas.
- [ ] Paso 7: piloto de punta a punta y consultas de prueba de los casos de uso CU-01 a CU-08.
- [ ] Paso 8: instalación en la PC de la demo (bases como servicio, ingestor programado o en vigilancia).
- [ ] Decidir si `Context/` (documentos de contexto) se versiona en el repo.
