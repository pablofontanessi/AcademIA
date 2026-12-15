<#
.SYNOPSIS
  Instala AcademIA (Fase 1) en la PC de la demo, sin permisos de administrador.

.DESCRIPTION
  1. Bases: PostgreSQL 16 + pgvector y MariaDB con la copia de la base del sitio (instalar-entorno-dev.ps1).
  2. Modelo BGE-M3 verificado con su hash (descargar-modelo.ps1) y, para el chat (Fase 3), el modelo de lenguaje local:
     llama.cpp + Qwen3-4B, 2,4 GB (instalar-modelo-local.ps1). Si la PC tiene una placa NVIDIA, ademas la version CUDA
     de llama.cpp y Qwen3-8B (4,8 GB): respuestas en segundos. -SinModeloLocal lo omite (chat con Claude en la nube).
  3. Ingestor y API de busqueda publicados "self-contained" en <Raiz>\ingestor y <Raiz>\api: no hace falta instalar
     .NET en la PC.
  4. Scripts de arranque y parada en <Raiz>\scripts y configuracion en variables de entorno del usuario.
  5. Esquema del indice en PostgreSQL (--migrar) y verificacion del modelo (--verificar-modelo).
  6. Tarea programada "AcademIA" (al iniciar sesion, sin ventana): inicia las bases, la API (http://localhost:5080)
     y deja el ingestor en modo vigilancia. La primera vez hace la carga inicial de los informes finales.
  Se puede ejecutar varias veces (por ejemplo, para actualizar el ingestor): lo ya hecho se saltea o se reemplaza.

  Requisitos: Windows 10/11, PowerShell 5.1, conexion a internet la primera vez, y el .NET 10 SDK para publicar el
  ingestor (o -Publicacion con una carpeta ya publicada en otra PC). La carpeta "Proyecto UCSE" tiene que estar en
  el repositorio: de ahi salen la copia de la base y, por defecto, los PDF del sitio. No se modifica.

.PARAMETER RaizSitio
  Carpeta "investigacion" del sitio PHP (la que contiene pdf\). Por defecto, la de "Proyecto UCSE" del repositorio.
.PARAMETER UrlBaseSitio
  URL con la que se abre el sitio, para los enlaces a los PDF. Por defecto http://localhost/investigacion.
.PARAMETER EnlacesALosArchivos
  Si el sitio PHP no esta publicado en la PC, los enlaces abren el PDF directo desde la carpeta (file:///...#page=N).
.PARAMETER SitioLocal
  Integra AcademIA con la copia local del sitio PHP (herramientas\sitio-local): la instala si falta, el ingestor lee su
  base (MariaDB 3307, usuario de solo lectura) y su carpeta pdf, los enlaces del chat abren el PDF por el sitio
  (http://localhost/investigacion) y la tarea de inicio levanta tambien el sitio. Asi, un informe final cargado desde
  la administracion del sitio llega solo a AcademIA.
.PARAMETER MySqlDelSitio
  Cadena de conexion al MySQL del sitio (usuario de solo lectura). Si se indica, el ingestor lee esa base y la
  MariaDB propia no se inicia (por ejemplo, cuando WampServer ya usa el puerto 3306).
.PARAMETER Aceleracion
  auto (por defecto): usa la placa de video NVIDIA si hay una usable y, si no, la CPU; lo decide cada vez que inicia.
  gpu: instala la version para placa aunque esta PC no tenga (para armar el kit de otra PC).
  cpu: no instala ni usa la placa. En una PC sin placa, auto y cpu hacen lo mismo.
.PARAMETER SinModeloLocal
  No instala ni inicia el modelo de lenguaje local (por ejemplo, si el chat va a usar Claude: Chat:Proveedor = nube).
.PARAMETER Publicacion
  Carpeta con lo ya publicado en otra PC, para PCs sin el SDK de .NET: subcarpetas ingestor\ y api\
  (dotnet publish src\Academia.Ingestor y src\Academia.Api -c Release -r win-x64 --self-contained).
.PARAMETER CacheEmbeddings
  Archivo cache-bge-m3.bin de otra PC con el mismo indice: evita recalcular los vectores y la carga inicial pasa de
  unas 2 horas a unos minutos.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -EnlacesALosArchivos -CacheEmbeddings D:\cache-bge-m3.bin
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -SitioLocal
  (en la PC con placa NVIDIA no hace falta nada mas: la detecta sola)
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    [string]$RaizSitio,
    [string]$UrlBaseSitio = 'http://localhost/investigacion',
    [switch]$EnlacesALosArchivos,
    [switch]$SitioLocal,
    [string]$MySqlDelSitio,
    [string]$Publicacion,
    [string]$CacheEmbeddings,
    [ValidateSet('auto', 'gpu', 'cpu')][string]$Aceleracion = 'auto',
    [switch]$SinModeloLocal,
    [switch]$SinTarea,
    [switch]$SinVerificar
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Write-Paso($texto) { Write-Host "`n==> $texto" -ForegroundColor Cyan }

# llama.cpp y ONNX Runtime (ingestor y API) necesitan el runtime de Visual C++ 2015-2022 (msvcp140.dll, vcruntime140.dll...).
# Una PC recien instalada puede no tenerlo, e instalarlo pide administrador. El paquete de PostgreSQL de conda-forge trae
# esas DLL (redistribuibles): se copian junto a cada programa ("app-local"), asi no depende del sistema.
function Copy-RuntimeVC([string[]]$destinos) {
    $origen = Join-Path $Raiz 'pg\Library\bin'
    $dlls = 'vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll', 'msvcp140_1.dll', 'msvcp140_2.dll', 'concrt140.dll'
    foreach ($d in $destinos | Where-Object { Test-Path $_ }) {
        foreach ($dll in $dlls) {
            $archivo = Join-Path $origen $dll
            $destino = Join-Path $d $dll
            if ((Test-Path $archivo) -and (-not (Test-Path $destino) -or (Get-Item $archivo).Length -ne (Get-Item $destino).Length)) {
                Copy-Item $archivo $destino -Force
            }
        }
    }
}
function Invoke-Ingestor([string[]]$argumentos, [string]$descripcion) {
    & $exe @argumentos
    if ($LASTEXITCODE -ne 0) { throw "$descripcion fallo (codigo $LASTEXITCODE). Ver $Raiz\datos\logs." }
}

$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$entornoDev = Join-Path $repo 'herramientas\entorno-dev'
if ($SitioLocal) {
    if ($EnlacesALosArchivos -or $MySqlDelSitio -or $RaizSitio) { throw '-SitioLocal no se combina con -EnlacesALosArchivos, -MySqlDelSitio ni -RaizSitio.' }
    $RaizSitio = Join-Path $Raiz 'sitio\www\investigacion'   # se crea en el paso "Sitio PHP local"
} else {
    if (-not $RaizSitio) {
        $RaizSitio = Join-Path $repo 'Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\_ sistema completo\investigacion'
    }
    if (-not (Test-Path (Join-Path $RaizSitio 'pdf'))) { throw "No se encontro la carpeta pdf del sitio en: $RaizSitio" }
    $RaizSitio = (Resolve-Path $RaizSitio).Path
    if ($EnlacesALosArchivos) { $UrlBaseSitio = ([Uri]$RaizSitio).AbsoluteUri.TrimEnd('/') }
}

$carpetaIngestor = Join-Path $Raiz 'ingestor'
$carpetaApi = Join-Path $Raiz 'api'
$carpetaScripts = Join-Path $Raiz 'scripts'
$carpetaModelo = Join-Path $Raiz 'modelos\bge-m3'
$exe = Join-Path $carpetaIngestor 'Academia.Ingestor.exe'

# ---------------------------------------------------------------------------------------------
Write-Paso 'Bases de datos (PostgreSQL + pgvector y, si no se usa el MySQL del sitio, MariaDB)'
# Con el MySQL de otro sitio (Wamp) no se instala la MariaDB propia: usarian el mismo puerto (3306). Con -SitioLocal si:
# sus programas sirven tambien para la base del sitio local (3307).
& (Join-Path $entornoDev 'instalar-entorno-dev.ps1') -Raiz $Raiz -SinMariaDb:([bool]$MySqlDelSitio)

if ($SitioLocal) {
    Write-Paso 'Sitio PHP local (copia del sitio de UCSE, PHP 7.0 + MariaDB 3307)'
    & (Join-Path $repo 'herramientas\sitio-local\instalar-sitio-local.ps1') -Raiz $Raiz
    $configSitio = Get-Content (Join-Path $Raiz 'sitio\sitio-local.json') -Raw | ConvertFrom-Json
    $credSitio = Get-Content (Join-Path $Raiz 'credenciales-dev.json') -Raw | ConvertFrom-Json
    $MySqlDelSitio = "Server=127.0.0.1;Port=$($configSitio.PuertoMySql);Database=investiga;User ID=academia_lectura;Password=$($credSitio.sitio_lectura)"
    # Si el puerto 80 estaba ocupado, el sitio quedo en el 8080.
    $puertoWeb = if (Get-NetTCPConnection -LocalPort 80 -State Listen -ErrorAction SilentlyContinue |
                     Where-Object { (Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).Path -eq (Join-Path $Raiz 'sitio\php\php.exe') }) { 80 } else { 8080 }
    $UrlBaseSitio = "http://localhost$(if ($puertoWeb -ne 80) { ":$puertoWeb" })/investigacion"
    if (-not (Test-Path (Join-Path $RaizSitio 'pdf'))) { throw "No se encontro la carpeta pdf del sitio local en: $RaizSitio" }
}

Write-Paso 'Modelo BGE-M3'
& (Join-Path $entornoDev 'descargar-modelo.ps1') -Carpeta $carpetaModelo

if (-not $SinModeloLocal) {
    Write-Paso 'Modelo de lenguaje local para el chat (llama.cpp: Qwen3-4B en CPU; Qwen3-8B si hay placa NVIDIA)'
    & (Join-Path $entornoDev 'instalar-modelo-local.ps1') -Raiz $Raiz -Aceleracion $Aceleracion
}

# ---------------------------------------------------------------------------------------------
Write-Paso "Ingestor y API en $carpetaIngestor y $carpetaApi"
$detener = Join-Path $carpetaScripts 'detener-academia.ps1'
if (Test-Path $detener) { & $detener -Raiz $Raiz -DejarBases }   # para poder reemplazar los archivos

foreach ($p in @(@{ Proyecto = 'Academia.Ingestor'; Destino = $carpetaIngestor; Sub = 'ingestor' },
                 @{ Proyecto = 'Academia.Api'; Destino = $carpetaApi; Sub = 'api' })) {
    if ($Publicacion) {
        $origen = Join-Path $Publicacion $p.Sub
        if (-not (Test-Path (Join-Path $origen "$($p.Proyecto).exe"))) { throw "No esta $($p.Proyecto).exe en $origen" }
    } else {
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
            throw 'Falta el SDK de .NET 10 para publicar. Instalarlo o usar -Publicacion con una carpeta ya publicada.'
        }
        $origen = Join-Path $Raiz "descargas\publicacion\$($p.Sub)"
        if (Test-Path $origen) { Remove-Item -Recurse -Force $origen }
        & dotnet publish (Join-Path $repo "src\$($p.Proyecto)") -c Release -r win-x64 --self-contained -o $origen -nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish de $($p.Proyecto) fallo (codigo $LASTEXITCODE)." }
    }
    if (Test-Path $p.Destino) { Remove-Item -Recurse -Force $p.Destino }
    Copy-Item -Recurse $origen $p.Destino
    Write-Host "$($p.Proyecto) publicado ($([int]((Get-ChildItem $p.Destino -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)) MB)."
}

Copy-RuntimeVC @($carpetaIngestor, $carpetaApi, (Join-Path $Raiz 'llm\llama.cpp'), (Join-Path $Raiz 'llm\llama.cpp-cuda'))
Write-Host 'Runtime de Visual C++ copiado junto al ingestor, la API y llama.cpp.'

New-Item -ItemType Directory -Force $carpetaScripts | Out-Null
foreach ($s in (Join-Path $entornoDev 'iniciar-bases.ps1'), (Join-Path $entornoDev 'detener-bases.ps1'),
               (Join-Path $entornoDev 'iniciar-modelo-local.ps1'),
               (Join-Path $repo 'herramientas\sitio-local\iniciar-sitio-local.ps1'),
               (Join-Path $repo 'herramientas\sitio-local\detener-sitio-local.ps1'),
               (Join-Path $PSScriptRoot 'iniciar-academia.ps1'), (Join-Path $PSScriptRoot 'detener-academia.ps1'),
               (Join-Path $PSScriptRoot 'desinstalar-demo.ps1')) {
    Copy-Item $s $carpetaScripts -Force
}

# ---------------------------------------------------------------------------------------------
Write-Paso 'Configuracion'
$variables = [ordered]@{
    'Ingesta__RaizSitio'     = $RaizSitio
    'Busqueda__UrlBaseSitio' = $UrlBaseSitio
    'Modelo__Carpeta'        = $carpetaModelo
}
if ($MySqlDelSitio) { $variables['ConnectionStrings__Investigaciones'] = $MySqlDelSitio }
if ($SitioLocal) {
    # El chat del sitio (web/academia.php) llama a la API desde el navegador: se permite solo el origen del sitio local.
    $origen = ([Uri]$UrlBaseSitio).GetLeftPart([UriPartial]::Authority)
    $variables['Api__OrigenesPermitidos__0'] = $origen
    $variables['Api__OrigenesPermitidos__1'] = $origen -replace '//localhost', '//127.0.0.1'
}
foreach ($v in $variables.GetEnumerator()) {
    [Environment]::SetEnvironmentVariable($v.Key, $v.Value, 'User')
    Set-Item -Path "Env:\$($v.Key)" -Value $v.Value
    Write-Host "  $($v.Key) = $(if ($v.Key -like 'ConnectionStrings*') { '(oculta)' } else { $v.Value })"
}
foreach ($n in 'ConnectionStrings__Indice', 'ConnectionStrings__Investigaciones', 'Ingesta__CarpetaDatos') {
    Set-Item -Path "Env:\$n" -Value ([Environment]::GetEnvironmentVariable($n, 'User'))
}
[ordered]@{
    Instalado      = (Get-Date).ToString('s')
    IniciarMariaDb = -not $MySqlDelSitio
    IniciarModeloLocal = -not $SinModeloLocal
    Aceleracion    = $Aceleracion
    IniciarSitioLocal = [bool]$SitioLocal
    RaizSitio      = $RaizSitio
    UrlBaseSitio   = $UrlBaseSitio
} | ConvertTo-Json | Set-Content -Path (Join-Path $Raiz 'academia-demo.json') -Encoding UTF8

if ($CacheEmbeddings) {
    $destino = Join-Path $Raiz 'datos\embeddings\cache-bge-m3.bin'
    New-Item -ItemType Directory -Force (Split-Path $destino) | Out-Null
    if (-not (Test-Path $destino) -or (Get-Item $CacheEmbeddings).Length -gt (Get-Item $destino).Length) {
        Copy-Item $CacheEmbeddings $destino -Force
        Write-Host "Cache de vectores copiado ($([int]((Get-Item $destino).Length / 1MB)) MB)."
    }
}

# ---------------------------------------------------------------------------------------------
Write-Paso 'Esquema del indice en PostgreSQL'
Invoke-Ingestor @('--migrar') 'La migracion'

if (-not $SinVerificar) {
    Write-Paso 'Verificacion del modelo'
    Invoke-Ingestor @('--verificar-modelo') 'La verificacion del modelo'
}

# ---------------------------------------------------------------------------------------------
if (-not $SinTarea) {
    Write-Paso 'Tarea programada "AcademIA" (al iniciar sesion)'
    $usuario = "$env:USERDOMAIN\$env:USERNAME"
    $accion = New-ScheduledTaskAction -Execute 'powershell.exe' `
        -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$carpetaScripts\iniciar-academia.ps1`" -Raiz `"$Raiz`""
    $disparador = New-ScheduledTaskTrigger -AtLogOn -User $usuario
    # Sin limite de tiempo (el ingestor queda en vigilancia) y tambien con la notebook a bateria.
    $opciones = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries `
        -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -StartWhenAvailable
    $principal = New-ScheduledTaskPrincipal -UserId $usuario -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA' -Action $accion -Trigger $disparador `
        -Settings $opciones -Principal $principal -Description 'AcademIA: bases e ingestor en modo vigilancia' -Force | Out-Null
    Start-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA'
    Write-Host 'Tarea registrada e iniciada. Desde ahora arranca sola al iniciar sesion.'
}

Write-Host "`nListo." -ForegroundColor Green
Write-Host "  API de busqueda:     http://localhost:5080/api/estado   (descripcion: /openapi/v1.json)"
Write-Host "  Estado del indice:   $carpetaIngestor\reporte-ingesta.bat"
Write-Host "  Consultar:           $carpetaIngestor\consultar-indice.bat `"existe alguna investigacion sobre ...`""
Write-Host "  Detener todo:        powershell -ExecutionPolicy Bypass -File $carpetaScripts\detener-academia.ps1"
Write-Host "  Desinstalar:         powershell -ExecutionPolicy Bypass -File $carpetaScripts\desinstalar-demo.ps1 [-BorrarTodo]"
Write-Host "  Registro del arranque: $Raiz\logs\academia-inicio.log   Logs del ingestor y la API: $Raiz\datos\logs"
if (-not $SinTarea) {
    Write-Host "`nSi el indice esta vacio, la tarea hace ahora la carga inicial (unas 2 horas sin -CacheEmbeddings)."
    Write-Host 'Se puede seguir el avance con reporte-ingesta.bat o en el log del ingestor.'
}
