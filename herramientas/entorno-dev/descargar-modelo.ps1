<#
.SYNOPSIS
    Descarga los archivos del modelo BGE-M3 (BAAI/bge-m3, licencia MIT) desde Hugging Face y los verifica.

.DESCRIPTION
    - sentencepiece.bpe.model (~5 MB): tokenizador (Pasos 3 y 4).
    - onnx\model.onnx + onnx\model.onnx_data (~2,2 GB) + onnx\Constant_7_attr__value: modelo ONNX (Paso 4).
    Los archivos grandes se verifican con el SHA-256 que publica Hugging Face; los chicos, con el hash de git
    (SHA-1 del blob). Se puede ejecutar mas de una vez: lo ya descargado y verificado se saltea.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\descargar-modelo.ps1
#>
param(
    [string]$Carpeta = 'C:\AcademIA\modelos\bge-m3'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Hashes de la revision principal de BAAI/bge-m3 (API de Hugging Face: lfs.oid = SHA-256, oid = SHA-1 de git).
$archivos = @(
    @{ Origen = 'sentencepiece.bpe.model';      Destino = 'sentencepiece.bpe.model';      Sha256 = 'cfc8146abe2a0488e9e2a0c56de7952f7c11ab059eca145a0a727afce0db2865' }
    @{ Origen = 'onnx/model.onnx';              Destino = 'onnx\model.onnx';              Sha256 = 'f84251230831afb359ab26d9fd37d5936d4d9bb5d1d5410e66442f630f24435b' }
    @{ Origen = 'onnx/model.onnx_data';         Destino = 'onnx\model.onnx_data';         Sha256 = '1eebfb28493f67bba03ce0ef64bfdc7fc5a3bd9d7493f818bb1d78cd798416b4' }
    @{ Origen = 'onnx/Constant_7_attr__value';  Destino = 'onnx\Constant_7_attr__value';  GitSha1 = '3cdc05e5f550d8bd136f28efcea0ad5e6b4169c8' }
)

function Get-GitBlobSha1([string]$ruta) {
    $bytes = [IO.File]::ReadAllBytes($ruta)
    $cabecera = [Text.Encoding]::ASCII.GetBytes("blob $($bytes.Length)`0")
    $sha1 = [Security.Cryptography.SHA1]::Create()
    try { return (($sha1.ComputeHash([byte[]]($cabecera + $bytes)) | ForEach-Object { $_.ToString('x2') }) -join '') }
    finally { $sha1.Dispose() }
}

function Test-Archivo($a, [string]$ruta) {
    if (-not (Test-Path $ruta)) { return $false }
    if ($a.Sha256) { return (Get-FileHash $ruta -Algorithm SHA256).Hash.ToLower() -eq $a.Sha256 }
    return (Get-GitBlobSha1 $ruta) -eq $a.GitSha1
}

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

foreach ($a in $archivos) {
    $destino = Join-Path $Carpeta $a.Destino
    New-Item -ItemType Directory -Force (Split-Path $destino) | Out-Null
    if (Test-Archivo $a $destino) {
        Write-Host "[ok] $($a.Destino) ya esta descargado y verificado."
        continue
    }
    $url = "https://huggingface.co/BAAI/bge-m3/resolve/main/$($a.Origen)"
    $temporal = "$destino.descarga"
    Write-Host "Descargando $url ..."
    if ($curl) {
        Invoke-DescargaCurl $url $temporal
    } else {
        Invoke-WebRequest $url -OutFile $temporal -UseBasicParsing -TimeoutSec 3600
    }
    if (-not (Test-Archivo $a $temporal)) {
        Remove-Item $temporal -Force
        throw "El hash de $($a.Destino) no coincide con el publicado. No se guardo el archivo."
    }
    Move-Item $temporal $destino -Force
    Write-Host "[ok] $($a.Destino) descargado y verificado."
}
