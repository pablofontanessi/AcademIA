# Dependencias de AcademIA

Este documento lista todo lo que AcademIA necesita para compilarse, instalarse y funcionar: programas, modelos,
paquetes, servicios externos, puertos, variables de entorno y carpetas. Para cada uno se indican la versión fijada,
la licencia y de dónde sale. Versiones relevadas el 14/12/2026.

---

## 1. Componentes que se instalan en la PC (runtime)

Todos quedan en `C:\AcademIA`, se instalan sin administrador y se verifican con el hash que publica su origen.

| Componente | Versión | Licencia | Para qué | De dónde | Tamaño |
|---|---|---|---|---|---|
| PostgreSQL | 16.15 | PostgreSQL License | Índice (proyectos, documentos, páginas, fragmentos y vectores) | conda-forge (`postgresql`), con micromamba | ~300 MB |
| pgvector | 0.8.6 | PostgreSQL License | Tipo `vector(1024)` e índice HNSW | conda-forge (`pgvector`) | incluido |
| unaccent | (de PostgreSQL) | PostgreSQL License | Búsqueda por palabras sin tildes | contrib de PostgreSQL | incluido |
| micromamba | 2.10.0 | BSD-3-Clause | Instala PostgreSQL y pgvector sin administrador | github.com/mamba-org/micromamba-releases | ~15 MB + caché ~360 MB |
| MariaDB | 11.4.14 LTS | GPL v2 (servidor aparte; AcademIA no lo enlaza) | Copia local de la base del sistema de investigaciones | downloads.mariadb.org (zip oficial, SHA-256) | ~300 MB |
| BGE-M3 (BAAI) | revisión `main` (ONNX + tokenizador) | MIT | Vectores para la búsqueda por significado (1024 dimensiones) | huggingface.co/BAAI/bge-m3 | 2,2 GB |
| llama.cpp (`llama-server`) | b13269 (CPU, Windows x64) | MIT | Sirve el modelo de lenguaje local, con API compatible con OpenAI | github.com/ggml-org/llama.cpp (release, SHA-256) | 26 MB |
| Qwen3-4B | Q4_K_M (GGUF) | Apache 2.0 | Modelo de lenguaje local del chat (CPU, y respaldo si la placa falla) | huggingface.co/Qwen/Qwen3-4B-GGUF | 2,4 GB |
| llama.cpp con CUDA (solo con placa NVIDIA) | b13269 (CUDA 12.4, Windows x64) + `cudart` 12.4 | MIT (llama.cpp); licencia de redistribución de NVIDIA (`cudart`, cuBLAS) | El mismo servidor, corriendo el modelo en la placa de video | github.com/ggml-org/llama.cpp (release, SHA-256) | 764 MB |
| Qwen3-8B (solo con placa de 8 GB o más) | Q4_K_M (GGUF) | Apache 2.0 | Modelo de lenguaje del chat en la placa de video | huggingface.co/Qwen/Qwen3-8B-GGUF | 4,8 GB |
| Driver de NVIDIA (solo con placa) | 527.41 o posterior | Propietaria de NVIDIA | Lo necesita la versión CUDA. Suele venir instalado; actualizarlo pide administrador | nvidia.com | — |
| Runtime de Visual C++ 2015-2022 | 14.52 | Licencia de redistribución de Microsoft | Lo necesitan llama.cpp y ONNX Runtime | conda-forge (`vc14_runtime`), copiado junto a cada programa | ~2 MB |
| PHP (solo para la copia local del sitio) | 7.0.33 NTS x64 | PHP License 3.01 | Correr el sitio PHP de UCSE sin WampServer (`herramientas/sitio-local`) | windows.php.net (archivo; SHA-256 fijado en el script) | ~25 MB |
| Runtime de .NET | 10.0 | MIT | Ejecuta el ingestor y la API | Incluido en la publicación *self-contained* | dentro de ~135 y ~176 MB |

Hashes fijados en el código:
- **llama.cpp:** en `herramientas/entorno-dev/instalar-modelo-local.ps1`.
- **BGE-M3:** en `herramientas/entorno-dev/descargar-modelo.ps1`.
- **MariaDB y Qwen:** el SHA-256 se toma de la API del origen en el momento de descargar y se verifica antes de usar el
  archivo.

## 2. Para compilar y desarrollar

| Herramienta | Versión | Licencia | Para qué |
|---|---|---|---|
| SDK de .NET | 10.0 (probado con 10.0.401) | MIT | Compilar, probar y publicar. No hace falta en la PC de la demo si se usa el kit |
| dotnet-ef (herramienta local, `dotnet-tools.json`) | 10.0.16 | MIT | Generar migraciones y el script `db/esquema-inicial.sql` |
| Windows PowerShell | 5.1 (viene con Windows) | Propietaria (Microsoft) | Scripts de instalación |
| robocopy, curl.exe | (vienen con Windows 10/11) | Propietaria (Microsoft) | Copias con rutas largas y descargas |
| Git | cualquiera | GPL v2 | Control de versiones |
| VS Code + extensión REST Client (opcional) | — | MIT | Probar la API con `src/Academia.Api/Academia.Api.http` |

## 3. Paquetes NuGet por proyecto

| Paquete | Versión | Licencia | Proyecto | Para qué |
|---|---|---|---|---|
| Npgsql | 10.0.4 | PostgreSQL | Domain | Tipos de PostgreSQL (`NpgsqlTsVector`) |
| Pgvector | 0.3.2 | MIT | Domain | Tipo `Vector` |
| Microsoft.Extensions.Logging.Abstractions | 10.0.16 | MIT | Ingestion | Logs |
| Microsoft.Extensions.Options | 10.0.16 | MIT | Ingestion | Configuración |
| PdfPig | 0.1.16 | Apache 2.0 | Ingestion | Extracción de texto de los PDF (Paso 2) |
| Microsoft.ML.Tokenizers | 3.0.0 | MIT | Ingestion | Tokenizador SentencePiece de BGE-M3 (Pasos 3 y 4) |
| Microsoft.ML.OnnxRuntime | 1.32.0 | MIT | Ingestion | Ejecuta BGE-M3 en CPU (Paso 4) |
| Microsoft.EntityFrameworkCore.Relational | 10.0.16 | MIT | Infrastructure | Acceso a datos |
| Microsoft.EntityFrameworkCore.Design | 10.0.16 | MIT | Infrastructure | Migraciones (solo en desarrollo) |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4 | PostgreSQL | Infrastructure | Proveedor de EF Core para PostgreSQL |
| Pgvector.EntityFrameworkCore | 0.3.0 | MIT | Infrastructure | Vectores en EF Core |
| MySqlConnector | 3.0.0 | MIT | Infrastructure | Lectura del MySQL del sitio (solo lectura) |
| Microsoft.Extensions.Configuration.Abstractions | 10.0.16 | MIT | Infrastructure | Configuración |
| Microsoft.Extensions.Options.ConfigurationExtensions | 10.0.16 | MIT | Infrastructure | Configuración |
| Microsoft.Extensions.Hosting | 10.0.16 | MIT | Ingestor | Host del ejecutable |
| Serilog.Extensions.Hosting | 10.0.0 | Apache 2.0 | Ingestor | Logs |
| Serilog.Settings.Configuration | 10.0.1 | Apache 2.0 | Ingestor | Logs |
| Serilog.Sinks.Console | 6.1.2 | Apache 2.0 | Ingestor | Logs en consola |
| Serilog.Sinks.File | 7.0.0 | Apache 2.0 | Ingestor, Api | Logs en archivo |
| Microsoft.AspNetCore.OpenApi | 10.0.16 | MIT | Api | Descripción OpenAPI (`/openapi/v1.json`) |
| Serilog.AspNetCore | 10.0.0 | Apache 2.0 | Api | Logs de la API |
| Anthropic | 13.21.0 | Apache 2.0 | Chat | SDK oficial de Claude (solo con `Chat:Proveedor = nube`) |
| Microsoft.Extensions.Http | 10.0.16 | MIT | Chat | Cliente HTTP del modelo local |
| xunit | 2.9.3 | Apache 2.0 | Tests | Pruebas |
| xunit.runner.visualstudio | 3.1.4 | Apache 2.0 | Tests | Pruebas |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT | Tests | Pruebas |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.16 | MIT | Tests | Pruebas de la API |
| coverlet.collector | 6.0.4 | MIT | Tests | Cobertura |

Las versiones están fijadas en cada `.csproj`. Para revisar vulnerabilidades conocidas:
`dotnet list package --vulnerable --include-transitive`.

## 4. Servicios externos

| Servicio | Cuándo se usa | Qué hace falta | Costo |
|---|---|---|---|
| Sitios de descarga: github.com, huggingface.co, conda.anaconda.org, downloads.mariadb.org (y sus servidores de descarga) | Solo durante la instalación | Acceso a internet por el puerto 443 | Gratis |
| api.nuget.org | Solo para compilar | Internet en la PC de desarrollo | Gratis |
| API de Anthropic (Claude) | Solo si `Chat:Proveedor = nube` | Variable de entorno `ANTHROPIC_API_KEY` y créditos (el plan Pro de Claude no incluye API) | Por uso: Haiku 5.5 ~US$0,002, Sonnet 5.5 ~US$0,04 y Opus 5.5 ~US$0,08 por respuesta (estimado) |

Con el chat en modo local, **ningún dato sale de la PC** después de la instalación.

## 5. Sistema existente (referencia, no se modifica)

| Componente | Versión | Notas |
|---|---|---|
| Sitio PHP del área de investigación | — | En `Proyecto UCSE/` (fuera de git). AcademIA solo lee la carpeta `pdf/` |
| PHP | 5.5 (WampServer 2.5) | La administración usa `mysql_*`, que no existe desde PHP 7 |
| MySQL | 5.6 (WampServer 2.5); copia local en MariaDB 11.4 | Base `investiga`, en latin1 |
| Bootstrap | 5.3.3 (sección pública) y 3.2.0 (administración) | Para integrar el chat (ver `INTEGRACION-CHAT-PHP.md`) |
| jQuery | 3.5.1 *slim* (sin `$.ajax`) | Para llamar a la API se usa `fetch` |

## 6. Puertos (todos solo en la misma PC)

| Puerto | Programa | Dirección |
|---|---|---|
| 5432 | PostgreSQL | `localhost` |
| 3306 | MariaDB (o el MySQL del sitio) | `127.0.0.1` |
| 5080 | API de AcademIA | `http://localhost:5080` |
| 8081 | Modelo local (`llama-server`) | `http://127.0.0.1:8081` |
| 80 (u 8080) | Copia local del sitio PHP (opcional) | `http://localhost/investigacion/` |
| 3307 | MariaDB de la copia local del sitio (opcional) | `127.0.0.1` |

## 7. Variables de entorno del usuario

| Variable | La crea | Contenido |
|---|---|---|
| `ConnectionStrings__Indice` | `instalar-entorno-dev.ps1` | PostgreSQL, con la clave generada al azar |
| `ConnectionStrings__Investigaciones` | `instalar-entorno-dev.ps1` o `-MySqlDelSitio` | MySQL o MariaDB del sitio (usuario de solo lectura) |
| `Ingesta__RaizSitio` | `instalar-demo.ps1` | Carpeta `investigacion` del sitio |
| `Ingesta__CarpetaDatos` | `instalar-entorno-dev.ps1` | `C:\AcademIA\datos` |
| `Busqueda__UrlBaseSitio` | `instalar-demo.ps1` | Base de los enlaces a los PDF |
| `Modelo__Carpeta` | `instalar-demo.ps1` | `C:\AcademIA\modelos\bge-m3` |
| `ANTHROPIC_API_KEY` | A mano, solo para el chat en la nube | Clave de la API de Anthropic |

Las contraseñas de las bases están además en `C:\AcademIA\credenciales-dev.json`. **No van al repositorio.**

## 8. Hardware recomendado

| | Mínimo probado | Recomendado |
|---|---|---|
| Procesador | Intel i5-1035G1 (4 núcleos, AVX2) | 6 a 8 núcleos sin placa; con placa NVIDIA alcanza un i5 o Ryzen 5 de los últimos 5 años |
| Placa de video | Ninguna (el modelo corre en la CPU) | NVIDIA con 8 GB o más (por ejemplo RTX 3060 Ti, 3060 12 GB, 4060): Qwen3-8B en la placa |
| Memoria | 16 GB | 16 a 32 GB |
| Disco | 15 GB libres | SSD |
| Tiempo de respuesta del chat local | 30 a 160 s (promedio ~96 s) | Con placa NVIDIA de 8 GB, estimado 5 a 6 s con Qwen3-8B (medir con `medir-modelo-local.ps1`); con Claude, pocos segundos |
