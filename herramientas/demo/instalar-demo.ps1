<#
.SYNOPSIS
  Instala AcademIA (Fase 1) en la PC de la demo, sin permisos de administrador.

.DESCRIPTION
  1. Bases: PostgreSQL 16 + pgvector y MariaDB con la copia de la base del sitio (instalar-entorno-dev.ps1).
  2. Modelo BGE-M3 verificado con su hash (descargar-modelo.ps1) y, para el chat (Fase 3), el modelo de lenguaje local:
     llama.cpp + Qwen3-4B, 2,4 GB (instalar-modelo-local.ps1). -SinModeloLocal lo omite (chat con Claude en la nube).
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
.PARAMETER MySqlDelSitio
  Cadena de conexion al MySQL del sitio (usuario de solo lectura). Si se indica, el ingestor lee esa base y la
  MariaDB propia no se inicia (por ejemplo, cuando WampServer ya usa el puerto 3306).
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
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    [string]$RaizSitio,
    [string]$UrlBaseSitio = 'http://localhost/investigacion',
    [switch]$EnlacesALosArchivos,
    [string]$MySqlDelSitio,
    [string]$Publicacion,
    [string]$CacheEmbeddings,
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
            if (Test-Path $archivo) { Copy-Item $archivo $d -Force }
        }
    }
}
function Invoke-Ingestor([string[]]$argumentos, [string]$descripcion) {
    & $exe @argumentos
    if ($LASTEXITCODE -ne 0) { throw "$descripcion fallo (codigo $LASTEXITCODE). Ver $Raiz\datos\logs." }
}

$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$entornoDev = Join-Path $repo 'herramientas\entorno-dev'
if (-not $RaizSitio) {
    $RaizSitio = Join-Path $repo 'Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\_ sistema completo\investigacion'
}
if (-not (Test-Path (Join-Path $RaizSitio 'pdf'))) { throw "No se encontro la carpeta pdf del sitio en: $RaizSitio" }
$RaizSitio = (Resolve-Path $RaizSitio).Path
if ($EnlacesALosArchivos) { $UrlBaseSitio = ([Uri]$RaizSitio).AbsoluteUri.TrimEnd('/') }

$carpetaIngestor = Join-Path $Raiz 'ingestor'
$carpetaApi = Join-Path $Raiz 'api'
$carpetaScripts = Join-Path $Raiz 'scripts'
$carpetaModelo = Join-Path $Raiz 'modelos\bge-m3'
$exe = Join-Path $carpetaIngestor 'Academia.Ingestor.exe'

# ---------------------------------------------------------------------------------------------
Write-Paso 'Bases de datos (PostgreSQL + pgvector y, si no se usa el MySQL del sitio, MariaDB)'
# Con el MySQL del sitio no se instala la MariaDB propia: usarian el mismo puerto (3306).
& (Join-Path $entornoDev 'instalar-entorno-dev.ps1') -Raiz $Raiz -SinMariaDb:([bool]$MySqlDelSitio)

Write-Paso 'Modelo BGE-M3'
& (Join-Path $entornoDev 'descargar-modelo.ps1') -Carpeta $carpetaModelo

if (-not $SinModeloLocal) {
    Write-Paso 'Modelo de lenguaje local para el chat (llama.cpp + Qwen3-4B)'
    & (Join-Path $entornoDev 'instalar-modelo-local.ps1') -Raiz $Raiz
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

Copy-RuntimeVC @($carpetaIngestor, $carpetaApi, (Join-Path $Raiz 'llm\llama.cpp'))
Write-Host 'Runtime de Visual C++ copiado junto al ingestor, la API y llama.cpp.'

New-Item -ItemType Directory -Force $carpetaScripts | Out-Null
foreach ($s in (Join-Path $entornoDev 'iniciar-bases.ps1'), (Join-Path $entornoDev 'detener-bases.ps1'),
               (Join-Path $entornoDev 'iniciar-modelo-local.ps1'),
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
