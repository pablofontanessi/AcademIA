<#
.SYNOPSIS
  Instala el modelo de lenguaje local de AcademIA (Fase 3), portable y sin administrador:
    - llama.cpp (llama-server, compilacion para CPU de Windows x64), desde las releases de github.com/ggml-org/llama.cpp
    - Qwen3-4B (Apache 2.0) cuantizado Q4_K_M (2,4 GB), desde el repositorio oficial Qwen/Qwen3-4B-GGUF de Hugging Face
  Cada archivo se verifica con el SHA-256 que publica su origen. Se puede ejecutar varias veces: lo verificado se saltea.

.DESCRIPTION
  Queda en <Raiz>\llm\llama.cpp y <Raiz>\llm\modelos. Para iniciarlo: iniciar-modelo-local.ps1.
  Otro modelo: -Repositorio y -Archivo (por ejemplo mistralai/Ministral-3-3B-Instruct-2512-GGUF y
  Ministral-3-3B-Instruct-2512-Q4_K_M.gguf); el hash se toma de la API de Hugging Face.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\instalar-modelo-local.ps1
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    # Compilacion fijada (las de llama.cpp salen varias por dia): se actualiza a mano, con su hash.
    [string]$VersionLlama = 'b13269',
    [string]$Sha256Llama = 'a3e2427a5b3ad338328836e5a1567b3b93a0ac03a80551a3dc129255c45e5a8a',
    [string]$Repositorio = 'Qwen/Qwen3-4B-GGUF',
    [string]$Archivo = 'Qwen3-4B-Q4_K_M.gguf'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$carpetaLlama = Join-Path $Raiz 'llm\llama.cpp'
$carpetaModelos = Join-Path $Raiz 'llm\modelos'
$descargas = Join-Path $Raiz 'descargas'
New-Item -ItemType Directory -Force $carpetaLlama, $carpetaModelos, $descargas | Out-Null
$curl = Get-Command curl.exe -ErrorAction SilentlyContinue

function Get-Archivo([string]$url, [string]$destino, [string]$sha256) {
    if ((Test-Path $destino) -and (Get-FileHash $destino -Algorithm SHA256).Hash.ToLower() -eq $sha256) {
        Write-Host "[ok] $(Split-Path $destino -Leaf) ya esta descargado y verificado."
        return
    }
    $temporal = "$destino.descarga"
    Write-Host "Descargando $url ..."
    if ($curl) {
        & $curl.Source -L --fail --silent --show-error --retry 3 -o $temporal $url
        if ($LASTEXITCODE -ne 0) { throw "curl fallo al descargar $url (codigo $LASTEXITCODE)." }
    } else {
        Invoke-WebRequest $url -OutFile $temporal -UseBasicParsing -TimeoutSec 7200
    }
    $hash = (Get-FileHash $temporal -Algorithm SHA256).Hash.ToLower()
    if ($hash -ne $sha256) {
        Remove-Item $temporal -Force
        throw "El SHA-256 de $(Split-Path $destino -Leaf) no coincide (esperado $sha256, obtenido $hash). No se guardo."
    }
    Move-Item $temporal $destino -Force
    Write-Host "[ok] $(Split-Path $destino -Leaf) descargado y verificado."
}

# --- llama.cpp -------------------------------------------------------------------------------
$zipLlama = Join-Path $descargas "llama-$VersionLlama-bin-win-cpu-x64.zip"
Get-Archivo "https://github.com/ggml-org/llama.cpp/releases/download/$VersionLlama/llama-$VersionLlama-bin-win-cpu-x64.zip" $zipLlama $Sha256Llama
$marca = Join-Path $carpetaLlama 'version.txt'
if (-not (Test-Path (Join-Path $carpetaLlama 'llama-server.exe')) -or (Get-Content $marca -ErrorAction SilentlyContinue) -ne $VersionLlama) {
    Get-ChildItem $carpetaLlama -Force | Remove-Item -Recurse -Force
    Expand-Archive -Path $zipLlama -DestinationPath $carpetaLlama
    # Algunas versiones traen todo dentro de una subcarpeta.
    $servidor = Get-ChildItem $carpetaLlama -Recurse -Filter 'llama-server.exe' | Select-Object -First 1
    if (-not $servidor) { throw 'El zip de llama.cpp no trae llama-server.exe.' }
    if ($servidor.DirectoryName -ne $carpetaLlama) {
        Get-ChildItem $servidor.DirectoryName -Force | Move-Item -Destination $carpetaLlama -Force
    }
    Set-Content $marca $VersionLlama -Encoding ASCII
    Write-Host "llama.cpp $VersionLlama instalado en $carpetaLlama."
}
# llama.cpp necesita el runtime de Visual C++ 2015-2022. Si esta el PostgreSQL del entorno (conda-forge trae esas DLL),
# se copian junto a llama-server: asi funciona aunque la PC no tenga el redistribuible instalado.
$runtime = Join-Path $Raiz 'pg\Library\bin'
foreach ($dll in 'vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll', 'msvcp140_1.dll', 'msvcp140_2.dll', 'concrt140.dll') {
    if (Test-Path (Join-Path $runtime $dll)) { Copy-Item (Join-Path $runtime $dll) $carpetaLlama -Force }
}

# --- modelo ----------------------------------------------------------------------------------
$arbol = Invoke-RestMethod "https://huggingface.co/api/models/$Repositorio/tree/main" -TimeoutSec 120
$entrada = $arbol | Where-Object { $_.path -eq $Archivo } | Select-Object -First 1
if (-not $entrada -or -not $entrada.lfs.oid) { throw "No se encontro $Archivo (con su SHA-256) en $Repositorio." }
Get-Archivo "https://huggingface.co/$Repositorio/resolve/main/$Archivo" (Join-Path $carpetaModelos $Archivo) $entrada.lfs.oid

Write-Host "`nListo. Para iniciarlo: powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\iniciar-modelo-local.ps1" -ForegroundColor Green
