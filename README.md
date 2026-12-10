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
- **Enlace para citas (Fases 2/3):** `http://<servidor>/investigacion` + `documentos.ruta_pdf_sitio` + `#page=N`.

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
src/Academia.Ingestion       Orquestador del Paso 1, resolución de rutas, copia+hash, bloqueo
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
| 1 | Sincronización con MySQL, detección de cambios, copia, corridas | Hecho (probado con pruebas unitarias; falta probarlo contra bases reales) |
| 2 | Parsing del PDF por página (PdfPig), limpieza de encabezados y pies | Pendiente |
| 3 | Chunking (~400 tokens, solapamiento 60-80, encabezado de contexto) | Pendiente |
| 4 | Embeddings BGE-M3 en ONNX Runtime (CPU) | Pendiente |
| 5 | Indexación transaccional de `pendiente` → `indexado` | Pendiente |
| 6 | Reporte de corridas | Parcial (tablas y log hechos en el Paso 1) |
| 7 | Integración con PostgreSQL/MySQL reales y piloto | Pendiente |
| 8 | Instalación y publicación en el servidor | Pendiente |
