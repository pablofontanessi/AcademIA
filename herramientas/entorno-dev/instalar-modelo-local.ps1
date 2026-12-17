<#
.SYNOPSIS
  Instala el modelo de lenguaje local de AcademIA (Fase 3), portable y sin administrador:
    - llama.cpp (llama-server) para CPU de Windows x64, desde las releases de github.com/ggml-org/llama.cpp
    - Qwen3-4B (Apache 2.0) cuantizado Q4_K_M (2,4 GB), desde el repositorio oficial Qwen/Qwen3-4B-GGUF de Hugging Face
  Si la PC tiene una placa de video NVIDIA (o con -Aceleracion gpu), ademas:
    - llama.cpp compilado con CUDA 12.4 y su runtime (cudart), 764 MB, desde la misma release
    - Qwen3-8B (Apache 2.0) Q4_K_M (4,8 GB), desde Qwen/Qwen3-8B-GGUF, si la placa tiene 8 GB o mas
  Cada archivo se verifica con el SHA-256 que publica su origen. Se puede ejecutar varias veces: lo verificado se saltea.

.DESCRIPTION
  Queda en <Raiz>\llm\llama.cpp (CPU), <Raiz>\llm\llama.cpp-cuda (GPU) y <Raiz>\llm\modelos.
  La version para CPU y Qwen3-4B se instalan siempre: son el respaldo si la placa no se puede usar.
  iniciar-modelo-local.ps1 elige al iniciar: placa NVIDIA usable -> CUDA (Qwen3-8B si hay 8 GB); si no -> CPU con Qwen3-4B.

  -Aceleracion auto  (por defecto) instala la version CUDA solo si detecta una placa NVIDIA con driver.
  -Aceleracion gpu   la instala aunque esta PC no tenga placa (para armar el kit de otra PC con preparar-kit.ps1).
  -Aceleracion cpu   no la instala.

  Otro modelo para CPU: -Repositorio y -Archivo; para GPU: -RepositorioGpu y -ArchivoGpu. El hash se toma de Hugging Face.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\instalar-modelo-local.ps1
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    [ValidateSet('auto', 'gpu', 'cpu')][string]$Aceleracion = 'auto',
    # Compilacion fijada (las de llama.cpp salen varias por dia): se actualiza a mano, con sus hashes.
    [string]$VersionLlama = 'b13269',
    [string]$Sha256Llama = 'a3e2427a5b3ad338328836e5a1567b3b93a0ac03a80551a3dc129255c45e5a8a',
    # CUDA 12.4 y no 13.x: funciona con drivers de NVIDIA desde 527 (CUDA 13 pide 580 o mas) y con placas mas viejas.
    [string]$Sha256LlamaCuda = 'ed10ef113d381b33a4aa66efdfacf762e43c47030b986d100893683ac771887b',
    [string]$Sha256Cudart = '8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6',
    [string]$Repositorio = 'Qwen/Qwen3-4B-GGUF',
    [string]$Archivo = 'Qwen3-4B-Q4_K_M.gguf',
    [string]$RepositorioGpu = 'Qwen/Qwen3-8B-GGUF',
    [string]$ArchivoGpu = 'Qwen3-8B-Q4_K_M.gguf',
    # Memoria de video minima (MiB) para el modelo grande: Qwen3-8B + contexto ocupan ~6,5 GB.
    [int]$MemoriaMinimaGpu = 7500
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$carpetaLlama = Join-Path $Raiz 'llm\llama.cpp'
$carpetaCuda = Join-Path $Raiz 'llm\llama.cpp-cuda'
$carpetaModelos = Join-Path $Raiz 'llm\modelos'
$descargas = Join-Path $Raiz 'descargas'
New-Item -ItemType Directory -Force $carpetaLlama, $carpetaModelos, $descargas | Out-Null
$curl = Get-Command curl.exe -ErrorAction SilentlyContinue

# Descarga con curl y, ante un corte de red, sigue desde donde quedo: son archivos de varios GB. Cada reintento es un
# curl nuevo con -C - (continua desde el tamano del archivo). No se usa --retry de curl: si ya escribio datos, al
# reintentar descarta lo bajado en esa llamada y empieza de nuevo.
function Invoke-DescargaCurl([string]$url, [string]$temporal) {
    # Con 'Stop', PowerShell 5.1 puede convertir el mensaje de error de curl en excepcion y cortar los reintentos.
    $ErrorActionPreference = 'Continue'
    $intentos = 8
    for ($i = 1; $i -le $intentos; $i++) {
        # --speed-limit/--speed-time: si la conexion queda colgada (un minuto sin datos, por ejemplo al cambiar de
        # red), curl corta y se reintenta.
        & $curl.Source -L --fail --silent --show-error --speed-limit 1 --speed-time 60 -C - -o $temporal $url
        $codigo = $LASTEXITCODE
        if ($codigo -eq 0) { return }
        # 33: el servidor no permite continuar una descarga. Solo en ese caso se borra lo bajado y se empieza de cero.
        if ($codigo -eq 33) { Remove-Item $temporal -Force -ErrorAction SilentlyContinue }
        if ($i -lt $intentos) {
            $mb = if (Test-Path $temporal) { [math]::Round((Get-Item $temporal).Length / 1MB) } else { 0 }
            Write-Host "  Se corto la descarga (curl $codigo, $mb MB bajados). Reintento $i de $($intentos - 1) en $(10 * $i) s, desde donde quedo..."
            Start-Sleep -Seconds (10 * $i)
        }
    }
    throw "curl fallo al descargar $url (codigo $codigo). Revisar la conexion y volver a ejecutar: continua donde quedo."
}

function Get-Archivo([string]$url, [string]$destino, [string]$sha256) {
    if ((Test-Path $destino) -and (Get-FileHash $destino -Algorithm SHA256).Hash.ToLower() -eq $sha256) {
        Write-Host "[ok] $(Split-Path $destino -Leaf) ya esta descargado y verificado."
        return
    }
    $temporal = "$destino.descarga"
    Write-Host "Descargando $url ..."
    if ($curl) {
        Invoke-DescargaCurl $url $temporal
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

function Get-ModeloHuggingFace([string]$repositorio, [string]$archivo) {
    $destino = Join-Path $carpetaModelos $archivo
    $arbol = Invoke-RestMethod "https://huggingface.co/api/models/$repositorio/tree/main" -TimeoutSec 120
    $entrada = $arbol | Where-Object { $_.path -eq $archivo } | Select-Object -First 1
    if (-not $entrada -or -not $entrada.lfs.oid) { throw "No se encontro $archivo (con su SHA-256) en $repositorio." }
    Get-Archivo "https://huggingface.co/$repositorio/resolve/main/$archivo" $destino $entrada.lfs.oid
}

# Descomprime uno o mas zips en una carpeta (que se vacia antes) y deja llama-server.exe en su raiz.
function Install-Zips([string[]]$zips, [string]$carpeta, [string]$version) {
    $marca = Join-Path $carpeta 'version.txt'
    if ((Test-Path (Join-Path $carpeta 'llama-server.exe')) -and (Get-Content $marca -ErrorAction SilentlyContinue) -eq $version) { return }
    New-Item -ItemType Directory -Force $carpeta | Out-Null
    Get-ChildItem $carpeta -Force | Remove-Item -Recurse -Force
    foreach ($zip in $zips) { Expand-Archive -Path $zip -DestinationPath $carpeta -Force }
    # Algunas versiones traen todo dentro de una subcarpeta.
    $servidor = Get-ChildItem $carpeta -Recurse -Filter 'llama-server.exe' | Select-Object -First 1
    if (-not $servidor) { throw "El zip de llama.cpp no trae llama-server.exe ($carpeta)." }
    if ($servidor.DirectoryName -ne $carpeta) {
        Get-ChildItem $servidor.DirectoryName -Force | Move-Item -Destination $carpeta -Force
    }
    Set-Content $marca $version -Encoding ASCII
    Write-Host "llama.cpp $version instalado en $carpeta."
}

# llama.cpp necesita el runtime de Visual C++ 2015-2022. Si esta el PostgreSQL del entorno (conda-forge trae esas DLL),
# se copian junto a llama-server: asi funciona aunque la PC no tenga el redistribuible instalado.
function Copy-RuntimeVC([string]$carpeta) {
    $runtime = Join-Path $Raiz 'pg\Library\bin'
    foreach ($dll in 'vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll', 'msvcp140_1.dll', 'msvcp140_2.dll', 'concrt140.dll') {
        $o = Join-Path $runtime $dll; $d = Join-Path $carpeta $dll
        # Solo si falta o cambio: con llama-server corriendo, la DLL esta abierta y no se puede reemplazar.
        if ((Test-Path $o) -and (-not (Test-Path $d) -or (Get-Item $o).Length -ne (Get-Item $d).Length)) { Copy-Item $o $d -Force }
    }
}

# Placa NVIDIA con driver: nvidia-smi viene con el driver. Devuelve $null si no hay.
function Get-GpuNvidia {
    # Con 'Stop', PowerShell 5.1 convierte cualquier linea en la salida de error de nvidia-smi en excepcion.
    $ErrorActionPreference = 'Continue'
    $smi = (Get-Command nvidia-smi.exe -ErrorAction SilentlyContinue).Source
    if (-not $smi) {
        $c = Join-Path $env:ProgramFiles 'NVIDIA Corporation\NVSMI\nvidia-smi.exe'
        if (Test-Path $c) { $smi = $c } else { return $null }
    }
    # Se lee toda la salida y despues la primera linea: con "| Select-Object -First 1", PowerShell 5.1 corta el
    # pipeline y mata a nvidia-smi antes de que termine; $LASTEXITCODE queda en -1 y la placa no se detectaba.
    try { $linea = @(& $smi --query-gpu=name,memory.total,driver_version --format=csv,noheader,nounits 2>$null)[0] } catch { return $null }
    if ($LASTEXITCODE -ne 0 -or -not $linea) { return $null }
    $c = $linea -split ',\s*'
    $mem = 0; [void][int]::TryParse($c[1], [ref]$mem)
    [pscustomobject]@{ Nombre = $c[0].Trim(); MemoriaMB = $mem; Driver = $c[2].Trim() }
}

# --- llama.cpp para CPU y Qwen3-4B (siempre: son el respaldo) ------------------------------------
$zipLlama = Join-Path $descargas "llama-$VersionLlama-bin-win-cpu-x64.zip"
Get-Archivo "https://github.com/ggml-org/llama.cpp/releases/download/$VersionLlama/llama-$VersionLlama-bin-win-cpu-x64.zip" $zipLlama $Sha256Llama
Install-Zips @($zipLlama) $carpetaLlama $VersionLlama
Copy-RuntimeVC $carpetaLlama
Get-ModeloHuggingFace $Repositorio $Archivo

# --- version para placas NVIDIA (CUDA) -----------------------------------------------------------
$gpu = Get-GpuNvidia
$instalarCuda = switch ($Aceleracion) {
    'gpu' { $true }
    'cpu' { $false }
    default {
        if (-not $gpu) { $false }
        elseif ([version]$gpu.Driver -lt [version]'527.41') {
            Write-Warning "La placa $($gpu.Nombre) tiene el driver $($gpu.Driver); CUDA 12.4 pide 527.41 o mas. Se usara la CPU. Actualizar el driver de NVIDIA y volver a ejecutar."
            $false
        } else { $true }
    }
}
if ($gpu) { Write-Host "Placa de video: $($gpu.Nombre), $($gpu.MemoriaMB) MiB, driver $($gpu.Driver)." }
else { Write-Host 'No se detecto una placa NVIDIA con driver: el modelo correra en la CPU.' }

if ($instalarCuda) {
    $zipCuda = Join-Path $descargas "llama-$VersionLlama-bin-win-cuda-12.4-x64.zip"
    $zipCudart = Join-Path $descargas 'cudart-llama-bin-win-cuda-12.4-x64.zip'
    Get-Archivo "https://github.com/ggml-org/llama.cpp/releases/download/$VersionLlama/llama-$VersionLlama-bin-win-cuda-12.4-x64.zip" $zipCuda $Sha256LlamaCuda
    Get-Archivo "https://github.com/ggml-org/llama.cpp/releases/download/$VersionLlama/cudart-llama-bin-win-cuda-12.4-x64.zip" $zipCudart $Sha256Cudart
    Install-Zips @($zipCuda, $zipCudart) $carpetaCuda "$VersionLlama-cuda-12.4"
    Copy-RuntimeVC $carpetaCuda
    # Modelo grande: con -Aceleracion gpu siempre (kit para otra PC); en auto, solo si la placa tiene la memoria.
    if ($Aceleracion -eq 'gpu' -or ($gpu -and $gpu.MemoriaMB -ge $MemoriaMinimaGpu)) {
        Get-ModeloHuggingFace $RepositorioGpu $ArchivoGpu
    } else {
        Write-Host "La placa tiene menos de $MemoriaMinimaGpu MiB: se usara $Archivo en la placa (no se descarga $ArchivoGpu)."
    }
}

Write-Host "`nListo. Para iniciarlo: powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\iniciar-modelo-local.ps1" -ForegroundColor Green
