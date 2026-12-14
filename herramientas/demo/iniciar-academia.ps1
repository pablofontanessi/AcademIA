<#
.SYNOPSIS
  Arranque de AcademIA en la PC de la demo. Lo ejecuta la tarea programada "AcademIA" al iniciar sesion
  (instalar-demo.ps1), sin ventana:
    1. Inicia PostgreSQL y, si corresponde, MariaDB (iniciar-bases.ps1).
    2. Inicia el modelo de lenguaje local del chat (llama-server, http://127.0.0.1:8081), si se instalo.
    3. Inicia la API de busqueda (Fase 2) en http://localhost:5080, sin ventana, si no esta corriendo. Tambien se
       revisa cada vez que se reinicia el ingestor.
    4. Deja el ingestor en modo vigilancia: cada 2 minutos consulta el sistema de investigaciones e indexa los
       informes finales nuevos. Si el ingestor se cae, lo vuelve a iniciar.
  Registro en <Raiz>\logs\academia-inicio.log.
#>
param([string]$Raiz = 'C:\AcademIA')
$ErrorActionPreference = 'Stop'

$logs = Join-Path $Raiz 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
$log = Join-Path $logs 'academia-inicio.log'
function Write-Registro([string]$texto) {
    Add-Content -Path $log -Value ("{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $texto) -Encoding UTF8
}

$config = Get-Content (Join-Path $Raiz 'academia-demo.json') -Raw | ConvertFrom-Json
$exe = Join-Path $Raiz 'ingestor\Academia.Ingestor.exe'
$api = Join-Path $Raiz 'api\Academia.Api.exe'

# La API corre aparte: la inicia esta tarea y no frena si falla (el ingestor sigue funcionando sin ella).
function Start-Api {
    if (-not (Test-Path $api)) { return }
    if (Get-Process -Name 'Academia.Api' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $api }) { return }
    Start-Process -FilePath $api -WorkingDirectory (Split-Path $api) -WindowStyle Hidden
    Write-Registro 'API de busqueda iniciada (http://localhost:5080).'
}

if (Get-Process -Name 'Academia.Ingestor' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    Write-Registro 'El ingestor ya esta corriendo; no se inicia otro.'
    exit 0
}

# Las bases pueden tardar en responder justo despues de iniciar sesion: se reintenta.
for ($intento = 1; $intento -le 5; $intento++) {
    try {
        $argumentos = @{ Raiz = $Raiz }
        if (-not $config.IniciarMariaDb) { $argumentos.SinMariaDb = $true }
        & (Join-Path $Raiz 'scripts\iniciar-bases.ps1') @argumentos *>> $log
        Write-Registro 'Bases iniciadas.'
        break
    } catch {
        Write-Registro "No se pudieron iniciar las bases (intento $intento): $($_.Exception.Message)"
        if ($intento -eq 5) { throw }
        Start-Sleep -Seconds 30
    }
}

# El chat sin modelo local responde 503 en /api/chat, pero la busqueda y el ingestor siguen: un error aca no frena.
if ($config.IniciarModeloLocal) {
    try {
        & (Join-Path $Raiz 'scripts\iniciar-modelo-local.ps1') -Raiz $Raiz *>> $log
        Write-Registro 'Modelo de lenguaje local iniciado (http://127.0.0.1:8081).'
    } catch {
        Write-Registro "No se pudo iniciar el modelo de lenguaje local: $($_.Exception.Message)"
    }
}

Start-Api

# El ingestor en vigilancia no termina solo. Si se cae (o falla la configuracion), se reintenta cada 5 minutos.
while ($true) {
    Start-Api
    Write-Registro 'Iniciando el ingestor en modo vigilancia.'
    & $exe --vigilar *> $null
    $codigo = $LASTEXITCODE
    Write-Registro "El ingestor termino con codigo $codigo. Ver $Raiz\datos\logs."
    if ($codigo -eq 0) { break }   # detenido a proposito
    Start-Sleep -Seconds 300
}
