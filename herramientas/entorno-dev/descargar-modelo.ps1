<#
.SYNOPSIS
    Descarga los archivos del modelo BGE-M3 (BAAI/bge-m3, licencia MIT) desde Hugging Face y verifica su SHA-256.

.DESCRIPTION
    Paso 3: solo el tokenizador (sentencepiece.bpe.model, ~5 MB), que se usa para medir los fragmentos.
    El Paso 4 agrega el modelo ONNX.
    Se puede ejecutar mas de una vez: los archivos ya descargados y verificados se saltean.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\descargar-modelo.ps1
#>
param(
    [string]$Carpeta = 'C:\AcademIA\modelos\bge-m3'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Hashes publicados por Hugging Face (LFS) para la revision principal de BAAI/bge-m3.
$archivos = @(
    @{ Nombre = 'sentencepiece.bpe.model'; Sha256 = 'cfc8146abe2a0488e9e2a0c56de7952f7c11ab059eca145a0a727afce0db2865' }
)

New-Item -ItemType Directory -Force $Carpeta | Out-Null
foreach ($a in $archivos) {
    $destino = Join-Path $Carpeta $a.Nombre
    if ((Test-Path $destino) -and (Get-FileHash $destino -Algorithm SHA256).Hash.ToLower() -eq $a.Sha256) {
        Write-Host "[ok] $($a.Nombre) ya esta descargado y verificado."
        continue
    }
    $url = "https://huggingface.co/BAAI/bge-m3/resolve/main/$($a.Nombre)"
    Write-Host "Descargando $url ..."
    $temporal = "$destino.descarga"
    Invoke-WebRequest $url -OutFile $temporal -UseBasicParsing -TimeoutSec 600
    $hash = (Get-FileHash $temporal -Algorithm SHA256).Hash.ToLower()
    if ($hash -ne $a.Sha256) {
        Remove-Item $temporal -Force
        throw "El SHA-256 de $($a.Nombre) no coincide (esperado $($a.Sha256), obtenido $hash). No se guardo el archivo."
    }
    Move-Item $temporal $destino -Force
    Write-Host "[ok] $($a.Nombre) descargado y verificado."
}
