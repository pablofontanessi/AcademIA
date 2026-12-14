<#
.SYNOPSIS
  Arma, en esta PC (la de desarrollo, con todo instalado), un "kit" para instalar AcademIA en otra PC con menos
  descargas y sin el SDK de .NET. Se copia el kit a la PC nueva (disco externo o red) y se sigue
  docs\INSTALACION-PC-NUEVA.md.

.DESCRIPTION
  El kit contiene:
    repo\          copia del repositorio CON la carpeta "Proyecto UCSE" (sin bin, obj, .git ni .claude)
    publicacion\   ingestor y API ya publicados (self-contained: no hace falta .NET en la PC nueva)
    AcademIA\      archivos que se copian sobre C:\AcademIA antes de instalar, para no descargarlos de nuevo:
                   modelo BGE-M3 (2,2 GB), modelo local Qwen3-4B (2,4 GB), zips de MariaDB y llama.cpp, micromamba
                   y su cache de paquetes. Los instaladores igual verifican cada archivo con su SHA-256.
    cache-bge-m3.bin   vectores ya calculados: la carga inicial pasa de ~2 horas a minutos.
    LEEME.txt
  Tamano aproximado: 6 GB.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\demo\preparar-kit.ps1 -Destino E:\kit-academia
#>
param(
    [Parameter(Mandatory)][string]$Destino,
    [string]$Raiz = 'C:\AcademIA'
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path

function Write-Paso($texto) { Write-Host "`n==> $texto" -ForegroundColor Cyan }
function Copy-Carpeta([string]$origen, [string]$destino, [string[]]$excluir = @()) {
    $argumentos = @($origen, $destino, '/E', '/NFL', '/NDL', '/NJH', '/NJS', '/NP', '/R:2', '/W:2')
    if ($excluir.Count -gt 0) { $argumentos += '/XD'; $argumentos += $excluir }
    & robocopy @argumentos | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy fallo copiando $origen (codigo $LASTEXITCODE)." }
}
function Copy-Requerido([string]$origen, [string]$destino) {
    if (-not (Test-Path $origen)) { throw "No se encontro $origen. Instalar primero todo en esta PC (instalar-demo.ps1)." }
    New-Item -ItemType Directory -Force (Split-Path $destino) | Out-Null
    Copy-Item $origen $destino -Force
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Falta el SDK de .NET 10 en esta PC para publicar.' }
if (-not (Test-Path (Join-Path $repo 'Proyecto UCSE'))) { throw 'Falta la carpeta "Proyecto UCSE" en el repositorio.' }
New-Item -ItemType Directory -Force $Destino | Out-Null
$Destino = (Resolve-Path $Destino).Path

Write-Paso 'Repositorio (con Proyecto UCSE, sin bin/obj/.git/.claude)'
Copy-Carpeta $repo (Join-Path $Destino 'repo') @('bin', 'obj', '.git', '.vs', '.claude', 'TestResults')

Write-Paso 'Ingestor y API publicados (self-contained, win-x64)'
foreach ($p in @(@{ Proyecto = 'Academia.Ingestor'; Sub = 'ingestor' }, @{ Proyecto = 'Academia.Api'; Sub = 'api' })) {
    $salida = Join-Path $Destino "publicacion\$($p.Sub)"
    if (Test-Path $salida) { Remove-Item -Recurse -Force $salida }
    & dotnet publish (Join-Path $repo "src\$($p.Proyecto)") -c Release -r win-x64 --self-contained -o $salida -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish de $($p.Proyecto) fallo." }
}

Write-Paso 'Modelos, instaladores descargados y cache (se copian sobre C:\AcademIA en la PC nueva)'
$kit = Join-Path $Destino 'AcademIA'
Copy-Carpeta (Join-Path $Raiz 'modelos\bge-m3') (Join-Path $kit 'modelos\bge-m3')
Get-ChildItem (Join-Path $Raiz 'llm\modelos') -Filter *.gguf | ForEach-Object { Copy-Requerido $_.FullName (Join-Path $kit "llm\modelos\$($_.Name)") }
Get-ChildItem (Join-Path $Raiz 'descargas') -File | Where-Object { $_.Extension -eq '.zip' } |
    ForEach-Object { Copy-Requerido $_.FullName (Join-Path $kit "descargas\$($_.Name)") }
Copy-Requerido (Join-Path $Raiz 'herramientas\micromamba.exe') (Join-Path $kit 'herramientas\micromamba.exe')
if (Test-Path (Join-Path $Raiz 'mamba\pkgs')) { Copy-Carpeta (Join-Path $Raiz 'mamba\pkgs') (Join-Path $kit 'mamba\pkgs') }
Copy-Requerido (Join-Path $Raiz 'datos\embeddings\cache-bge-m3.bin') (Join-Path $Destino 'cache-bge-m3.bin')

@"
Kit de instalacion de AcademIA, armado el $(Get-Date -Format 'dd/MM/yyyy HH:mm') desde $env:COMPUTERNAME.

Seguir repo\docs\INSTALACION-PC-NUEVA.md (seccion "Instalacion con el kit"). Resumen:
  1. Copiar la carpeta "AcademIA" de este kit a C:\  (queda C:\AcademIA\modelos, C:\AcademIA\llm, ...).
  2. Copiar la carpeta "repo" a, por ejemplo, C:\AcademIA-repo.
  3. En PowerShell, desde C:\AcademIA-repo:
     powershell -ExecutionPolicy Bypass -File herramientas\demo\instalar-demo.ps1 -EnlacesALosArchivos -Publicacion <kit>\publicacion -CacheEmbeddings <kit>\cache-bge-m3.bin
"@ | Set-Content (Join-Path $Destino 'LEEME.txt') -Encoding UTF8

$total = (Get-ChildItem $Destino -Recurse -File | Measure-Object Length -Sum).Sum / 1GB
Write-Host ("`nKit listo en {0} ({1:N1} GB)." -f $Destino, $total) -ForegroundColor Green
