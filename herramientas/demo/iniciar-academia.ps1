<#
.SYNOPSIS
  Arranque de AcademIA en la PC de la demo. Lo ejecuta la tarea programada "AcademIA" al iniciar sesion
  (instalar-demo.ps1), sin ventana:
    1. Inicia PostgreSQL y, si corresponde, MariaDB (iniciar-bases.ps1).
    2. Inicia el modelo de lenguaje local del chat (llama-server, http://127.0.0.1:8081), si se instalo: en la placa
       de video NVIDIA si hay una usable (Qwen3-8B), si no en la CPU (Qwen3-4B).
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

# El Programador de tareas pasa las variables de entorno de cuando se inicio sesion: si el instalador las cambio
# despues (por ejemplo, para apuntar al sitio local), los programas arrancarian con las viejas. Se leen las actuales.
foreach ($v in [Environment]::GetEnvironmentVariables('User').GetEnumerator()) {
    if ($v.Key -match '^(ConnectionStrings__|Ingesta__|Busqueda__|Modelo__|Chat__|Api__|ANTHROPIC_API_KEY$)') {
        [Environment]::SetEnvironmentVariable($v.Key, $v.Value, 'Process')
    }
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

# Copia local del sitio PHP (instalar-demo.ps1 -SitioLocal): el ingestor lee su base, y los enlaces abren por el sitio.
if ($config.IniciarSitioLocal) {
    try {
        & (Join-Path $Raiz 'scripts\iniciar-sitio-local.ps1') -Raiz $Raiz *>> $log
        Write-Registro 'Sitio PHP local iniciado (http://localhost/investigacion).'
    } catch {
        Write-Registro "No se pudo iniciar el sitio PHP local: $($_.Exception.Message)"
    }
}

# El chat sin modelo local responde 503 en /api/chat, pero la busqueda y el ingestor siguen: un error aca no frena.
if ($config.IniciarModeloLocal) {
    try {
        # auto: la placa NVIDIA si hay una usable; si no (o si falla), la CPU. Ver iniciar-modelo-local.ps1.
        $aceleracion = if ($config.Aceleracion) { $config.Aceleracion } else { 'auto' }
        & (Join-Path $Raiz 'scripts\iniciar-modelo-local.ps1') -Raiz $Raiz -Aceleracion $aceleracion *>> $log
        $activo = Get-Content (Join-Path $Raiz 'llm\modelo-activo.json') -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
        if ($activo -and (Get-Process -Id $activo.Proceso -ErrorAction SilentlyContinue)) {
            # La API informa en cada respuesta que modelo contesto: el que quedo cargado, no el de appsettings.json.
            $env:Chat__Local__Modelo = $activo.Modelo
            Write-Registro "Modelo de lenguaje local iniciado: $($activo.Modelo) en $($activo.Aceleracion) ($($activo.Dispositivo))."
        } else {
            Write-Registro 'Modelo de lenguaje local iniciado (http://127.0.0.1:8081).'
        }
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
