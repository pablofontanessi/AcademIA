# AcademIA: contexto para Claude Code

Módulo RAG del *Ecosistema Inteligente UCSE DAR*: un chat interno (≤10 investigadores) para preguntar en lenguaje
natural sobre los informes finales de investigación de la universidad ("¿existe alguna investigación sobre X?") y
recibir la respuesta con fragmentos citados y enlace al PDF en la página exacta. Es el trabajo final para recibirse:
se presenta funcionando en una PC con Windows 11 y 16 GB; la puesta en producción se verá después.

El detalle técnico completo está en [README.md](README.md) (cada fase y paso, resultados medidos y pendientes) y en
[docs/](docs/). Este archivo resume lo necesario para retomar el trabajo en otra sesión o en otra PC.

## Cómo trabajar en este proyecto

- **Idioma:** todo en castellano rioplatense (respuestas, documentos, comentarios del código, mensajes de los scripts).
- **No tocar nada dentro de `Proyecto UCSE/`.** Es el sitio PHP original (PHP + Bootstrap + MySQL) y la copia de su
  base; solo se lee. Para probar el sitio se usa una copia en `C:\AcademIA\sitio` (`herramientas\sitio-local`).
  Está en `.gitignore` (221 MB de PDF y una base con datos personales): en una PC nueva se copia aparte o viene en el kit.
- **Commits y push solo cuando el usuario lo pide.** Rama de trabajo: `main` (el 16/12/2026 se
  fusionó `fase2/api`, que incluye la Fase 1).
- **Nunca contraseñas en el repositorio.** Las conexiones van en variables de entorno del usuario
  (`ConnectionStrings__Indice`, `ConnectionStrings__Investigaciones`, ...) y las claves generadas en
  `C:\AcademIA\credenciales-dev.json`. `herramientas/credenciales-sitio-local.txt` existe solo en la PC y está en
  `.gitignore`. No repetir credenciales en el chat.
- **Scripts de PowerShell:** tienen que andar en Windows PowerShell 5.1, sin administrador, y se pueden ejecutar varias
  veces (lo hecho se saltea). Escribirlos solo con caracteres ASCII (sin tildes): sin BOM, PowerShell 5.1 los lee como
  ANSI. Cada descarga se verifica con el SHA-256 del origen. Con `$ErrorActionPreference = 'Stop'`, la salida de error
  de un programa externo se vuelve excepción: en esas llamadas usar `'Continue'` localmente.
- **Antes de dar algo por terminado:** `dotnet build` sin advertencias y `dotnet test` (197 pruebas al 16/12/2026), y
  probarlo de verdad contra las bases y el índice reales cuando corresponda. Informar lo que no se pudo probar.

## Arquitectura

```
Sitio PHP (MySQL: investigaciones, actividades, pdf/)        <- origen, solo lectura
   │  el ingestor lee las actividades FINALIZACION y sus PDF
   ▼
Academia.Ingestor (.NET 10, consola; --vigilar cada 2 min)
   PdfPig → enmascarado de datos personales → fragmentos por sección (~400 tokens) + ficha por proyecto
   → vectores BGE-M3 (ONNX, CPU, 1024 dim, con caché) → PostgreSQL 16 + pgvector (una transacción por documento)
   ▼
Academia.Api (ASP.NET Core, http://localhost:5080, solo lectura)
   búsqueda híbrida (vector + texto, RRF) · proyectos · relacionados · contexto · páginas · filtros · /api/chat
   ▼
Chat (Academia.Chat): Chat:Proveedor = local (llama-server en 127.0.0.1:8081) o nube (Claude, SDK de Anthropic)
   ▼
web/academia.php en la copia local del sitio (botón "AcademIA" en el menú de secciones de web/index.php)
```

| Proyecto | Qué tiene |
|---|---|
| `src/Academia.Domain` | Entidades del índice (proyectos, documentos, páginas, chunks) |
| `src/Academia.Infrastructure` | EF Core + Npgsql/pgvector, lectura de MySQL, búsqueda híbrida |
| `src/Academia.Ingestion` | Extracción, enmascarado, fragmentación, embeddings, indexación, reportes |
| `src/Academia.Ingestor` | Ejecutable: corrida, `--vigilar`, `--migrar`, `--reporte`, `--consultar`, `--piloto`, ... |
| `src/Academia.Api` | API de búsqueda y chat |
| `src/Academia.Chat` | Asistente RAG, `ModeloLocal` (API compatible con OpenAI) y `ModeloClaude` |
| `tests/Academia.Tests` | xUnit |
| `herramientas/` | Scripts de instalación e inicio: ver [herramientas/PASO-A-PASO.md](herramientas/PASO-A-PASO.md) |

## Entorno en la PC (fuera del repositorio)

Todo en `C:\AcademIA`, portable y sin administrador:

| Componente | Dónde | Puerto |
|---|---|---|
| PostgreSQL 16.15 + pgvector 0.8.6 (conda-forge vía micromamba) | `C:\AcademIA\pg` | 5432 |
| MariaDB 11.4 propia (copia de la base del sitio) | `C:\AcademIA\mariadb` | 3306 |
| Copia local del sitio PHP: PHP 7.0.33 (servidor integrado) + MariaDB del sitio | `C:\AcademIA\sitio` | 80 y 3307 |
| Modelo local: llama.cpp b13269 + Qwen3-4B (CPU) o Qwen3-8B (placa NVIDIA, versión CUDA 12.4) | `C:\AcademIA\llm` | 8081 |
| Modelo de vectores BGE-M3 | `C:\AcademIA\modelos\bge-m3` | — |
| Ingestor, API y scripts publicados | `C:\AcademIA\ingestor`, `api`, `scripts` | 5080 |

- La tarea programada `\AcademIA\AcademIA` corre `C:\AcademIA\scripts\iniciar-academia.ps1` al iniciar sesión:
  bases → sitio local → modelo local → API → ingestor en vigilancia.
- Instalar todo: `powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -SitioLocal`.
  En otra PC: kit con `herramientas\demo\preparar-kit.ps1` y [docs/INSTALACION-PC-NUEVA.md](docs/INSTALACION-PC-NUEVA.md).
- El modelo local detecta solo una placa NVIDIA usable (Qwen3-8B en la placa); si no hay o falla, usa la CPU con
  Qwen3-4B. Lo que quedó andando: `C:\AcademIA\llm\modelo-activo.json`.
- Logs: `C:\AcademIA\logs` (inicio, llama-server, sitio) y `C:\AcademIA\datos\logs` (ingesta, API). Reportes:
  `C:\AcademIA\datos\reportes`.

## Decisiones tomadas (no volver a discutir sin motivo)

- Solo se indexan los **informes finales**: actividades de tipo FINALIZACION con PDF. Las mal clasificadas quedan afuera.
  Los `.doc/.docx` se ignoran. Los PDF escaneados se marcan con error "sin texto" (sin OCR en el piloto).
- Hay una **ficha por proyecto** (los 135, también los 62 sin informe), para responder "existe, está en curso".
- Los PDF quedan donde los toma el visor del sitio; el ingestor guarda una copia interna para procesar.
- La ingesta se dispara al detectar un informe final nuevo (vigilancia), no a mano.
- **Datos personales enmascarados** antes de indexar (mails, teléfonos, DNI/CUIL, domicilios, fechas de nacimiento);
  los nombres no, para buscar por autor o integrante.
- .NET 10 (el 8 quedó sin soporte). PostgreSQL 16 y no 17: conda-forge solo publica pgvector para Windows contra el 16.
- Embeddings BGE-M3 en CPU; fragmentos de 400 tokens con 70 de solapamiento; umbral de búsqueda 0,55 (relacionados 0,65).
- Chat: primero modelo local. Claude en la nube está implementado pero **sin probar**: el plan Pro no incluye créditos
  de API. El usuario decide después si pasar a la nube.
- El navegador llama a la API directamente (CORS solo para el origen del sitio): el servidor integrado de PHP atiende
  una solicitud por vez y un intermediario en PHP congelaría el sitio mientras el modelo responde.

## Estado al 16/12/2026

- **Fase 1 (ingesta), Pasos 0 a 8:** terminada. 73 informes indexados (4.143 páginas, 5.227 fragmentos, 135 fichas).
  Piloto: el proyecto esperado aparece entre los 5 primeros en 39 de 39 consultas.
- **Fase 2 (API):** terminada e instalada.
- **Fase 3 (chat):** funcionando con el modelo local. En la PC de desarrollo (i5-1035G1, sin placa) tarda 1 a 3 minutos
  por respuesta con Qwen3-4B en CPU. **En la PC con RTX 3060 Ti** (i5-11400F, 16 GB, instalada desde cero por el camino
  B): Qwen3-8B en la placa, ~6 s por respuesta (3 a 12 s en `probar-chat.ps1`, 10/10 sin error), mejor calidad que
  Qwen3-4B. Ahí se corrigieron la detección de la placa (`Select-Object -First 1` cortaba `nvidia-smi`) y las
  descargas, que ahora siguen desde donde quedaron tras un corte. Detalle en el README, Fase 3.
- **Sitio local:** corre sin WampServer, integrado con AcademIA (carga y baja de un informe de punta a punta).

## Pendientes

- En la PC con RTX 3060 Ti: reiniciar y comprobar que todo arranque solo y que `C:\AcademIA\llm\modelo-activo.json`
  siga en `gpu`.
- Probar la instalación con el kit (camino A) en una PC limpia.
- Probar el ingreso a la administración del sitio con un usuario real.
- Comparar con Claude en la nube (requiere créditos de API) y decidir el modelo definitivo.
- Sumar al piloto consultas reales de los investigadores.
- Respuesta en streaming y aviso de cola en el chat (ver [docs/INTEGRACION-CHAT-PHP.md](docs/INTEGRACION-CHAT-PHP.md)).
- Problemas del sitio PHP original para avisar a quien lo mantenga (no son de AcademIA): administración sin control de
  sesión, contraseñas guardadas sin cifrar, SQL armado concatenando texto, y la baja de una actividad no borra su PDF.
