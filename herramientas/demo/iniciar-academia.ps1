<#
.SYNOPSIS
  Arranque de AcademIA en la PC de la demo. Lo ejecuta la tarea programada "AcademIA" al iniciar sesion
  (instalar-demo.ps1), sin ventana:
    1. Inicia PostgreSQL y, si corresponde, MariaDB (iniciar-bases.ps1).
    2. Deja el ingestor en modo vigilancia: cada 2 minutos consulta el sistema de investigaciones e indexa los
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

# El ingestor en vigilancia no termina solo. Si se cae (o falla la configuracion), se reintenta cada 5 minutos.
while ($true) {
    Write-Registro 'Iniciando el ingestor en modo vigilancia.'
    & $exe --vigilar *> $null
    $codigo = $LASTEXITCODE
    Write-Registro "El ingestor termino con codigo $codigo. Ver $Raiz\datos\logs."
    if ($codigo -eq 0) { break }   # detenido a proposito
    Start-Sleep -Seconds 300
}
