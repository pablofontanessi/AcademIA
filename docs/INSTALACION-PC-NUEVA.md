# Instalar AcademIA de punta a punta en una PC nueva

Esta guía deja funcionando, en una PC con Windows que no tiene nada instalado, todo lo que se mostró en la demo:

- **El índice:** PostgreSQL + pgvector, con los 73 informes finales indexados.
- **La copia del sistema de investigaciones:** MariaDB, con la base del sitio.
- **El ingestor** en modo vigilancia: detecta solo los informes finales nuevos.
- **La API de búsqueda y el chat:** `http://localhost:5080`.
- **El modelo de lenguaje local del chat:** llama.cpp + Qwen3-4B, en `http://127.0.0.1:8081`. Si la PC tiene una
  placa NVIDIA, el instalador la detecta y usa Qwen3-8B en la placa (respuestas en segundos); no hay que hacer nada
  distinto. Si la placa no se puede usar, sigue con la CPU.

Todo arranca solo al iniciar sesión en Windows, sin ventanas y **sin permisos de administrador**.

Seguí los pasos en orden. Cada uno dice qué tenés que ver si salió bien y qué hacer si no. Los comandos se copian y se
pegan tal cual en **Windows PowerShell**: Inicio, escribir "PowerShell" y abrir "Windows PowerShell".

---

## Índice

0. [Qué queda instalado y dónde](#0-qué-queda-instalado-y-dónde)
1. [Requisitos de la PC nueva y cómo comprobarlos](#1-requisitos-de-la-pc-nueva-y-cómo-comprobarlos)
2. [Elegir el camino: con kit (recomendado) o desde cero](#2-elegir-el-camino)
3. [Camino A: instalación con el kit](#3-camino-a-instalación-con-el-kit-recomendado)
4. [Camino B: instalación desde cero](#4-camino-b-instalación-desde-cero)
5. [Verificación completa](#5-verificación-completa)
6. [Uso diario](#6-uso-diario)
7. [Problemas frecuentes](#7-problemas-frecuentes)
8. [Desinstalar](#8-desinstalar)

---

## 0. Qué queda instalado y dónde

```
C:\AcademIA\                     todo lo instalado (se puede borrar entera para desinstalar)
  pg\  pgdata\                   PostgreSQL 16 + pgvector (programa y datos)        puerto 5432
  mariadb\  mariadb-data\        MariaDB 11.4 con la copia de la base del sitio      puerto 3306
  modelos\bge-m3\                modelo de búsqueda por significado (2,2 GB)
  llm\llama.cpp\  llm\modelos\   modelo de lenguaje local del chat (2,4 GB)         puerto 8081
  ingestor\                      Academia.Ingestor.exe y los .bat
  api\                           Academia.Api.exe (búsqueda y chat)                 puerto 5080
  scripts\                       iniciar, detener y desinstalar
  datos\                         copias de los PDF, logs, reportes, caché de vectores
  credenciales-dev.json          claves de las bases, generadas al azar (no compartir)
C:\AcademIA-repo\                el repositorio con la carpeta "Proyecto UCSE" (solo se lee)
```

Además quedan:
- Una tarea programada de Windows, `\AcademIA\AcademIA`, que arranca todo al iniciar sesión.
- Variables de entorno del usuario: `ConnectionStrings__Indice`, `ConnectionStrings__Investigaciones`,
  `Ingesta__RaizSitio`, `Ingesta__CarpetaDatos`, `Busqueda__UrlBaseSitio` y `Modelo__Carpeta`.

**Espacio total: unos 7 GB en `C:\AcademIA`, más unos 300 MB del repositorio.**

---

## 1. Requisitos de la PC nueva y cómo comprobarlos

| Requisito | Mínimo | Por qué |
|---|---|---|
| Windows | 10 u 11 de 64 bits | Los programas son de 64 bits |
| Memoria | 16 GB (con 12 GB anda justo) | Modelo local ~5,3 GB + API ~1,4 GB + bases |
| Procesador | 4 núcleos con AVX2 (Intel desde 2013, AMD desde 2015) | El modelo local corre en el procesador |
| Disco libre en C: | 15 GB (25 GB con placa NVIDIA) | 7 GB de instalación, más descargas y margen; con placa, Qwen3-8B y la versión CUDA suman ~7 GB |
| Internet | Sí, durante la instalación | PostgreSQL y MariaDB se descargan siempre; con el kit, unos 400 MB |
| Usuario de Windows | El que va a usar la demo | La tarea y las variables son de ese usuario. **No hace falta ser administrador** |
| Energía | Enchufada, sin suspensión durante la instalación | La primera indexación no tiene que cortarse |

Abrí PowerShell y pegá este bloque. Muestra todo lo que hay que comprobar:

```powershell
"Windows: " + (Get-CimInstance Win32_OperatingSystem).Caption + " " + (Get-CimInstance Win32_OperatingSystem).OSArchitecture
"Memoria: {0:N0} GB" -f ((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory/1GB)
"Procesador: " + (Get-CimInstance Win32_Processor).Name + " | nucleos: " + (Get-CimInstance Win32_Processor).NumberOfCores
"Disco C: libre {0:N0} GB" -f ((Get-PSDrive C).Free/1GB)
"PowerShell: " + $PSVersionTable.PSVersion
foreach ($h in 'github.com','huggingface.co','conda.anaconda.org','downloads.mariadb.org') {
  "{0,-24} {1}" -f $h, $(if (Test-NetConnection $h -Port 443 -InformationLevel Quiet -WarningAction SilentlyContinue) {'OK'} else {'SIN ACCESO'}) }
foreach ($p in 5432,3306,5080,8081) {
  "Puerto {0}: {1}" -f $p, $(if (Get-NetTCPConnection -LocalPort $p -State Listen -ErrorAction SilentlyContinue) {'OCUPADO'} else {'libre'}) }
```

Qué tenés que ver:
- 64 bits, 16 GB o más, 4 núcleos o más, 15 GB libres o más y PowerShell 5.1.
- Los cuatro sitios en **OK**. Con el kit, `github.com` puede faltar; los otros tres hacen falta (PostgreSQL se instala
  desde conda-forge, y de MariaDB y Hugging Face se consultan los hashes para verificar los archivos del kit).
- Los cuatro puertos **libres**.

Si algo no da:
- **Puerto 3306 ocupado:** hay otro MySQL, por ejemplo WampServer o XAMPP. Detenelo, o usá el MySQL del sitio
  (ver [Problemas frecuentes](#7-problemas-frecuentes)).
- **Puerto 5432 ocupado:** hay otro PostgreSQL. Detené su servicio, o instalá en otra PC.
- **Un sitio SIN ACCESO:** la red de la institución lo bloquea. Pedí la excepción para esos dominios y sus servidores
  de descarga, o usá otra red durante la instalación.

---

## 2. Elegir el camino

| | **A: con kit (recomendado)** | **B: desde cero** |
|---|---|---|
| Qué hace falta | La PC de desarrollo (esta) con todo instalado, y un disco externo de 16 GB o más (8 GB con `-SinGpu`) | Internet y el SDK de .NET 10 en la PC nueva |
| Descargas en la PC nueva | ~400 MB (PostgreSQL y MariaDB) | ~5 GB |
| .NET en la PC nueva | No hace falta | Hay que instalar el SDK |
| Primera indexación | Minutos (usa los vectores ya calculados) | ~2 horas |
| Puntos de falla | Mínimos | Más descargas y más tiempo |

---

## 3. Camino A: instalación con el kit (recomendado)

### 3.1. En la PC de desarrollo: armar el kit

1. Conectá un disco externo **formateado en NTFS o exFAT** (FAT32 no sirve para archivos de más de 4 GB) con
   16 GB libres. Supongamos que es `E:`. Para una PC sin placa NVIDIA, agregá `-SinGpu` al comando y alcanza con 8 GB.
2. Abrí PowerShell en la carpeta del repositorio y ejecutá:

   ```powershell
   cd C:\Users\Pola\Documents\Repo\AcademIA
   powershell -ExecutionPolicy Bypass -File herramientas\demo\preparar-kit.ps1 -Destino E:\kit
   ```

   **Usá una ruta corta como `E:\kit`.** Algunos PDF del sitio tienen nombres muy largos, y una ruta larga pasa el
   límite de 260 caracteres de Windows.
3. Tarda unos 7 minutos. Al final tiene que decir `Kit listo en E:\kit (12,1 GB).` (6,6 GB con `-SinGpu`). Adentro quedan:
   `AcademIA\`, `publicacion\`, `repo\`, `cache-bge-m3.bin` y `LEEME.txt`.

> El kit tiene la copia de la base del sitio y los PDF, con datos personales. Guardalo y transportalo con cuidado.

### 3.2. En la PC nueva: copiar el kit

Conectá el disco y abrí PowerShell **común, sin "Ejecutar como administrador"**. Copiá con `robocopy`, que maneja
las rutas largas (el Explorador de Windows puede fallar con algunos PDF):

```powershell
robocopy E:\kit\AcademIA C:\AcademIA /E /NFL /NDL /NP
robocopy E:\kit\repo C:\AcademIA-repo /E /NFL /NDL /NP
robocopy E:\kit C:\AcademIA-kit cache-bge-m3.bin /NFL /NDL /NP
robocopy E:\kit\publicacion C:\AcademIA-kit\publicacion /E /NFL /NDL /NP
```

Qué tenés que ver: cada comando termina sin la palabra `ERROR`. Robocopy no muestra "listo"; si no aparece
`ERROR`, salió bien. Comprobalo con:

```powershell
Test-Path "C:\AcademIA\modelos\bge-m3\onnx\model.onnx_data"      # True
Test-Path "C:\AcademIA\llm\modelos\Qwen3-4B-Q4_K_M.gguf"          # True
Test-Path "C:\AcademIA\llm\modelos\Qwen3-8B-Q4_K_M.gguf"          # True si el kit trae lo de la placa
Test-Path "C:\AcademIA-repo\Proyecto UCSE"                        # True
Test-Path "C:\AcademIA-kit\publicacion\api\Academia.Api.exe"      # True
Test-Path "C:\AcademIA-kit\cache-bge-m3.bin"                      # True
```

**Desbloquear los archivos.** Windows marca como "descargado de internet" lo que viene de otra PC, y en algunos
equipos eso bloquea los scripts. Por las dudas:

```powershell
Get-ChildItem C:\AcademIA-repo, C:\AcademIA, C:\AcademIA-kit -Recurse -File -ErrorAction SilentlyContinue | Unblock-File
```

### 3.3. En la PC nueva: instalar

```powershell
cd C:\AcademIA-repo
powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -SitioLocal -Publicacion C:\AcademIA-kit\publicacion -CacheEmbeddings C:\AcademIA-kit\cache-bge-m3.bin
```

`-SitioLocal` instala también la copia local del sitio PHP de UCSE, integrada con AcademIA: queda en
`http://localhost/investigacion/`, con el chat en el botón "AcademIA" del menú de `web/index.php`, y un informe cargado
desde su administración llega solo a AcademIA. **Sin el sitio:** reemplazar `-SitioLocal` por `-EnlacesALosArchivos`.

**Con placa NVIDIA** no hay que agregar nada: el instalador la detecta y deja Qwen3-8B corriendo en la placa. Para
confirmarlo, después de instalar: `Get-Content C:\AcademIA\llm\modelo-activo.json` tiene que decir
`"Aceleracion": "gpu"`, y `powershell -ExecutionPolicy Bypass -File herramientas\pruebas\medir-modelo-local.ps1` mide
el tiempo por respuesta.

Qué significa cada opción:
- `-EnlacesALosArchivos`: los enlaces del chat abren el PDF directo desde la carpeta, en la página citada. Sirve
  cuando la PC no tiene el sitio PHP publicado. Si lo tiene, ver la sección "Prueba con el sitio PHP de UCSE" del
  README.
- `-Publicacion`: usa el ingestor y la API del kit, así no hace falta .NET.
- `-CacheEmbeddings`: usa los vectores ya calculados, así la primera indexación tarda minutos.

Tarda entre 10 y 20 minutos. Vas a ver estos pasos, en este orden, sin ningún mensaje en rojo:

```
==> Bases de datos (PostgreSQL + pgvector y, si no se usa el MySQL del sitio, MariaDB)
   ... PostgreSQL listo en el puerto 5432 (pgvector 0.8.6).
   ... MariaDB listo en el puerto 3306 (135 investigaciones, 73 informes finales).
==> Modelo BGE-M3                          [ok] ... ya esta descargado y verificado.  (x4)
==> Modelo de lenguaje local para el chat  [ok] ... descargado/verificado
==> Ingestor y API en C:\AcademIA\ingestor y C:\AcademIA\api
   Academia.Ingestor publicado (135 MB).  Academia.Api publicado (176 MB).
   Runtime de Visual C++ copiado junto al ingestor, la API y llama.cpp.
==> Configuracion
   ... Cache de vectores copiado (22 MB).
==> Esquema del indice en PostgreSQL       Esquema actualizado.
==> Verificacion del modelo                ... Verificacion OK.
==> Tarea programada "AcademIA"            Tarea registrada e iniciada.
Listo.
```

Si el script se corta con un error en rojo: leé el mensaje, buscalo en [Problemas frecuentes](#7-problemas-frecuentes),
corregí la causa y **volvé a ejecutar el mismo comando**. Es seguro repetirlo: saltea lo que ya está hecho.

### 3.4. Esperar la primera indexación

Al terminar el instalador, la tarea programada arranca y el ingestor indexa los 73 informes. Con el caché del kit
tarda entre 5 y 15 minutos. Para seguir el avance, abrí **una consola nueva** (para que tome las variables de entorno):

```powershell
C:\AcademIA\ingestor\reporte-ingesta.bat
```

Está listo cuando dice `| **Indexados (consultables)** | 73 |`. Seguí con la [verificación](#5-verificación-completa).

---

## 4. Camino B: instalación desde cero

Sirve si no tenés acceso a la PC de desarrollo. Hace falta internet durante todo el proceso.

1. **Instalar el SDK de .NET 10.**
   - **Con administrador:** descargarlo de `https://dotnet.microsoft.com/download/dotnet/10.0` (SDK, Windows x64)
     e instalarlo.
   - **Sin administrador:** con el script oficial de Microsoft, instalado solo para el usuario:
     ```powershell
     Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile $env:TEMP\dotnet-install.ps1
     powershell -ExecutionPolicy Bypass -File $env:TEMP\dotnet-install.ps1 -Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet"
     [Environment]::SetEnvironmentVariable('PATH', "$env:LOCALAPPDATA\Microsoft\dotnet;" + [Environment]::GetEnvironmentVariable('PATH','User'), 'User')
     ```
   - Cerrá y abrí PowerShell. `dotnet --version` tiene que mostrar `10.0.xxx`.
2. **Traer el repositorio** a `C:\AcademIA-repo`: con `git clone` (rama `main`), o copiando la carpeta con
   `robocopy`. **Agregar la carpeta `Proyecto UCSE`**, que no está en git, en `C:\AcademIA-repo\Proyecto UCSE`. Hay
   que copiarla aparte, también con robocopy, porque tiene rutas largas.
   - **Respetar la estructura:** los instaladores buscan
     `Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\...`. Si lo que hay es `sistema_completo_2026.zip`,
     descomprimirlo **dentro de una carpeta `sistema_completo_2026`** (el zip trae `SISTEMA INVESTIGACION` en la raíz,
     sin esa carpeta). Comprobarlo con:
     ```powershell
     Test-Path "C:\AcademIA-repo\Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\_ base de datos\investiga_20261130.sql"   # True
     ```
3. **Instalar:**
   ```powershell
   cd C:\AcademIA-repo
   powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -SitioLocal
   ```
   Baja unos 5 GB (modelos, PostgreSQL, MariaDB y PHP), y unos 5 GB más si la PC tiene una placa NVIDIA (la versión
   CUDA y Qwen3-8B). Según la conexión, tarda de 30 a 90 minutos.
   - **Atajo opcional:** el caché de vectores de la PC de desarrollo (`C:\AcademIA\datos\embeddings\cache-bge-m3.bin`, unos
     22 MB) se puede pasar en un pendrive y agregar `-CacheEmbeddings <ruta del archivo>`. La primera indexación baja de
     unas 2 horas a minutos.
4. **Primera indexación:** la tarea la hace sola y, sin el caché, tarda **entre 1 y 2 horas** según el procesador
   (unos 85 minutos con un i5-11400F, 2 h 15 min con un i5-1035G1), porque calcula los vectores de cero. Seguila con `reporte-ingesta.bat`, como en el paso 3.4. La PC no tiene que suspenderse mientras tanto.

---

## 5. Verificación completa

Hacé todas las comprobaciones en una **consola nueva**. Si algo no da lo esperado, buscá el síntoma en
[Problemas frecuentes](#7-problemas-frecuentes).

| # | Comando | Resultado esperado |
|---|---|---|
| 1 | `Get-ScheduledTask -TaskPath '\AcademIA\' \| Select TaskName, State` | `AcademIA  Running` |
| 2 | `Get-Process llama-server, Academia.Api, Academia.Ingestor \| Select Name, Id` | Los tres procesos |
| 3 | `Invoke-RestMethod http://localhost:5080/api/estado` | `modeloCargado: True`, `informesIndexados: 73`, chat `local / Qwen3-4B-Q4_K_M` (con placa NVIDIA de 8 GB: `Qwen3-8B-Q4_K_M`) |
| 4 | `C:\AcademIA\ingestor\reporte-ingesta.bat` | 73 indexados, ninguno con error |
| 5 | `C:\AcademIA\ingestor\consultar-indice.bat "existe alguna investigacion sobre turismo rural"` | Proyectos 79, 112 y 128 con enlaces |
| 6 | `& C:\AcademIA\ingestor\Academia.Ingestor.exe --piloto` | `criterios de aceptacion OK; ... 39/39; ... 5/5` |
| 7 | Prueba del chat (abajo) | Respuesta en castellano con citas [n]: en 1 a 3 minutos en CPU; con placa NVIDIA, en 3 a 12 segundos |
| 8 | `powershell -ExecutionPolicy Bypass -File C:\AcademIA-repo\herramientas\pruebas\probar-chat.ps1` | 10 casos, 0 con error. Deja el reporte en `C:\AcademIA\datos\reportes` |
| 9 | Abrir un enlace de la respuesta del chat | El PDF se abre en el navegador, en la página citada |
| 10 | **Reiniciar la PC**, iniciar sesión, esperar 2 minutos y repetir 1, 2 y 3 | Todo arranca solo |

Prueba del chat (7):

```powershell
$cuerpo = [Text.Encoding]::UTF8.GetBytes((@{ pregunta = '¿Existe alguna investigación sobre turismo rural?' } | ConvertTo-Json))
$r = Invoke-RestMethod http://localhost:5080/api/chat -Method Post -ContentType 'application/json; charset=utf-8' -Body $cuerpo -TimeoutSec 900
$r.respuesta; $r.fuentes | Select numero, citada, idInv, pagina, enlace
```

**Prueba de punta a punta del disparo (opcional, pero muy útil para la demo):** simular que un investigador sube un
informe y ver que el ingestor lo indexa solo en unos 70 segundos. El procedimiento exacto, con el alta y la baja de
una actividad de prueba en la copia local de la base, está en el README, Paso 8, "Prueba de punta a punta del
disparo".

---

## 6. Uso diario

- **Encender:** no hace falta nada. Al iniciar sesión, la tarea "AcademIA" levanta las bases, el modelo local, la API
  y el ingestor. Tarda 1 o 2 minutos en estar todo listo.
- **Ver el estado:** `C:\AcademIA\ingestor\reporte-ingesta.bat` o `http://localhost:5080/api/estado` en el navegador.
- **Consultar:** `consultar-indice.bat "..."`, o la API (`POST /api/chat`). En `C:\AcademIA-repo\src\Academia.Api\Academia.Api.http`
  hay ejemplos listos para usar con VS Code.
- **Detener todo:** `powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\detener-academia.ps1`.
- **Volver a arrancar sin reiniciar:** `Start-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA'`.
- **Logs:** el arranque en `C:\AcademIA\logs\academia-inicio.log`, el ingestor y la API en
  `C:\AcademIA\datos\logs\` (`ingesta-*.log` y `api-*.log`), y el modelo local en `C:\AcademIA\logs\llama-server.log`.
- **Reportes:** `C:\AcademIA\datos\reportes\` (`ultima-corrida.md`, `estado-indice.md`, `piloto.md` y `prueba-chat-*.md`).

---

## 7. Problemas frecuentes

| Síntoma | Causa | Qué hacer |
|---|---|---|
| "No se puede cargar el archivo ... porque la ejecución de scripts está deshabilitada" | Política de ejecución de PowerShell | Ejecutar siempre con `powershell -ExecutionPolicy Bypass -File ...`, como en esta guía |
| El script no arranca o Windows dice que el archivo está bloqueado | Archivos marcados como descargados | El comando `Unblock-File` del paso 3.2 |
| El antivirus o SmartScreen borra o bloquea `llama-server.exe`, `mariadbd.exe` o `micromamba.exe` | Programas descargados, sin firma conocida por el antivirus | Permitirlos o agregar `C:\AcademIA` como excepción, y volver a ejecutar el instalador |
| `MariaDB no respondio en el puerto 3306` o error de clave de root | El puerto 3306 lo usa otro MySQL (Wamp, XAMPP) | Detener ese MySQL y repetir. O, si se va a usar el MySQL del sitio: instalar con `-MySqlDelSitio "..."` (ver README, "Prueba con el sitio PHP de UCSE") |
| `PostgreSQL ... no respondio` o el puerto 5432 está ocupado | Hay otro PostgreSQL instalado | Detener su servicio (`services.msc`, "postgresql-...") y repetir |
| `El hash de ... no coincide` o se cortó una descarga | Conexión inestable o archivo incompleto | Ante un corte (también al cambiar de wifi a cable), los modelos se reintentan solos y siguen desde donde quedaron. Si igual se corta, volver a ejecutar el instalador: continúa la descarga; si el hash no coincide, el archivo se borra y se descarga de nuevo |
| `No se encontro el dump: ...\Proyecto UCSE\sistema_completo_2026\...` | La carpeta `Proyecto UCSE` tiene otra estructura (por ejemplo, el zip se descomprimió sin la carpeta `sistema_completo_2026`) | Dejar `SISTEMA INVESTIGACION` dentro de `Proyecto UCSE\sistema_completo_2026` (ver camino B, paso 2) y repetir |
| `SIN ACCESO` a github.com, huggingface.co o conda.anaconda.org | La red institucional bloquea | Usar el kit (camino A), pedir la excepción, o instalar con otra red |
| Falla `VCRUNTIME140.dll` o `MSVCP140.dll` | Falta el runtime de Visual C++ | Volver a ejecutar `instalar-demo.ps1`: copia esas DLL junto a cada programa. Como alternativa, con administrador, instalar el "Visual C++ Redistributable 2015-2022 x64" de Microsoft |
| Robocopy o el Explorador fallan con algunos PDF, o "la ruta es demasiado larga" | Pasa el límite de 260 caracteres | Repositorio en una ruta corta (`C:\AcademIA-repo`, 50 caracteres como máximo) y copiar con `robocopy` |
| `/api/estado` responde 503 "Índice no disponible" | PostgreSQL detenido | `powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\iniciar-bases.ps1` |
| La PC tiene placa NVIDIA pero el chat sigue tardando minutos | El modelo arrancó en la CPU: falta el driver, es anterior a 527.41, la versión CUDA no se instaló, u otro programa ocupaba la memoria de la placa al iniciar (juegos, Wallpaper Engine) | Ver el motivo en `C:\AcademIA\logs\academia-inicio.log` y qué quedó andando en `C:\AcademIA\llm\modelo-activo.json`. Si falta `C:\AcademIA\llm\llama.cpp-cuda`, volver a ejecutar `instalar-demo.ps1` (actualizar antes el driver si hace falta; pide administrador). Cerrar los programas que usan la placa y reiniciar la tarea. Qwen3-8B ocupa ~6 GB de los 8 GB de la placa |
| `/api/chat` responde 503 "Modelo de lenguaje no disponible" | El modelo local no está corriendo o se quedó sin memoria | `powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\iniciar-modelo-local.ps1`. Si no arranca, ver `C:\AcademIA\logs\llama-server.log`; cerrar programas para liberar memoria (necesita ~5 GB) |
| El chat tarda más de 3 minutos | Procesador ocupado (por ejemplo, la primera indexación) o PC más lenta | Esperar a que termine la indexación. Para acelerar: en `C:\AcademIA\api\appsettings.json`, bajar `Chat:MaxFragmentos` a 3 y reiniciar la tarea |
| `reporte-ingesta.bat` muestra informes pendientes durante mucho tiempo | Primera indexación sin caché (~2 h) | Es normal en el camino B. No suspender la PC |
| Los comandos no encuentran la base o dicen "Falta ConnectionStrings" | La consola se abrió antes de la instalación | Abrir una consola nueva, o cerrar sesión y volver a entrar |
| Después de reiniciar no arrancó nada | La tarea es del usuario que instaló | Iniciar sesión con ese mismo usuario. Ver `C:\AcademIA\logs\academia-inicio.log` |
| Los enlaces del chat no abren el PDF | Instalado sin `-EnlacesALosArchivos` y sin sitio PHP publicado | Volver a ejecutar el instalador con `-EnlacesALosArchivos` |

Si nada de esto aplica, guardá los cuatro logs de la sección 6 y el mensaje exacto del error.

---

## 8. Desinstalar

```powershell
powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\desinstalar-demo.ps1             # detiene todo y borra la tarea
powershell -ExecutionPolicy Bypass -File C:\AcademIA\scripts\desinstalar-demo.ps1 -BorrarTodo # ademas borra C:\AcademIA y las variables
```

`C:\AcademIA-repo` y `C:\AcademIA-kit` se borran a mano. Como tienen rutas largas, conviene usar
`[IO.Directory]::Delete("\\?\C:\AcademIA-repo", $true)` en PowerShell.
