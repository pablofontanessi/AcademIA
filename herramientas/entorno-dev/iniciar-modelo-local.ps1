<#
.SYNOPSIS
  Inicia el modelo de lenguaje local (llama-server) en http://127.0.0.1:8081, sin ventana. Solo escucha en esta PC.
  Expone una API compatible con OpenAI (/v1/chat/completions), que es la que usa el chat de AcademIA (Chat:Proveedor=local).
  Registro en <Raiz>\logs\llama-server.log; lo que quedo andando, en <Raiz>\llm\modelo-activo.json.

.DESCRIPTION
  Elige solo donde correr (-Aceleracion auto, por defecto):
    - Placa NVIDIA usable (la version CUDA de llama.cpp la encuentra): el modelo va a la placa. Qwen3-8B si la placa
      tiene 8 GB o mas y esta descargado; si no, Qwen3-4B. Atiende 2 consultas a la vez.
    - Sin placa, sin la version CUDA o si la placa falla al cargar: CPU con Qwen3-4B, igual que siempre.
  Si la placa falla, se registra el motivo y se sigue con la CPU: el chat anda igual, mas lento.
  -Aceleracion cpu fuerza la CPU; -Aceleracion gpu avisa si no puede usar la placa (y tambien sigue con la CPU).
  -Archivo fuerza un modelo de <Raiz>\llm\modelos (por ejemplo Qwen3-4B-Q4_K_M.gguf tambien en la placa).
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    [ValidateSet('auto', 'gpu', 'cpu')][string]$Aceleracion = 'auto',
    [string]$Archivo = '',
    [string]$ArchivoCpu = 'Qwen3-4B-Q4_K_M.gguf',
    [string]$ArchivoGpu = 'Qwen3-8B-Q4_K_M.gguf',
    # Memoria de video (MiB) para usar el modelo grande: Qwen3-8B + contexto ocupan ~6,5 GB.
    [int]$MemoriaMinimaGpu = 7500,
    [int]$Puerto = 8081,
    # Contexto en tokens (0 = 8192 en CPU; 16384 en la placa, compartido por 2 consultas a la vez). Mas contexto = mas memoria.
    [int]$Contexto = 0,
    # 0 = los nucleos fisicos de la PC (llama.cpp rinde peor con los hilos logicos).
    [int]$Hilos = 0,
    # Cargar Qwen3-8B desde un disco lento puede tardar mas de un minuto.
    [int]$EsperaSegundos = 180
)
$ErrorActionPreference = 'Stop'

function Test-Puerto([int]$p) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.Connect('127.0.0.1', $p); $true } catch { $false } finally { $c.Dispose() }
}

if (Test-Puerto $Puerto) { Write-Host "El modelo local ya esta corriendo (puerto $Puerto)."; exit 0 }

$servidorCpu = Join-Path $Raiz 'llm\llama.cpp\llama-server.exe'
$servidorCuda = Join-Path $Raiz 'llm\llama.cpp-cuda\llama-server.exe'
$modelos = Join-Path $Raiz 'llm\modelos'
$logs = Join-Path $Raiz 'logs'
$registro = Join-Path $logs 'llama-server.log'
$estado = Join-Path $Raiz 'llm\modelo-activo.json'
New-Item -ItemType Directory -Force $logs | Out-Null
if ($Hilos -le 0) { $Hilos = (Get-CimInstance Win32_Processor | Measure-Object NumberOfCores -Sum).Sum }

# Placas que ve la version CUDA de llama.cpp. Vacio si no esta instalada, no hay placa NVIDIA o el driver no sirve.
# Es la misma comprobacion que hace llama-server al cargar, asi que si aca aparece la placa, la va a poder usar.
function Get-PlacasCuda {
    if (-not (Test-Path $servidorCuda)) { return @() }
    # llama.cpp escribe en la salida de error; con 'Stop', PowerShell 5.1 la convierte en excepcion.
    $ErrorActionPreference = 'Continue'
    try { $salida = & $servidorCuda --list-devices 2>&1 | ForEach-Object { "$_" } } catch { return @() }
    foreach ($linea in $salida) {
        if ($linea -match '^\s*(CUDA\d+):\s*(.+?)\s*\((\d+) MiB,\s*(\d+) MiB free\)') {
            [pscustomobject]@{ Id = $Matches[1]; Nombre = $Matches[2]; MemoriaMB = [int]$Matches[3]; LibreMB = [int]$Matches[4] }
        }
    }
}

function Resolve-Modelo([string]$preferido) {
    if ($Archivo) { $preferido = $Archivo }
    $ruta = Join-Path $modelos $preferido
    if (Test-Path $ruta) { return $ruta }
    if ($Archivo) { throw "Falta $ruta. Ejecutar instalar-modelo-local.ps1." }
    # Respaldo: el modelo mas chico que haya (el mas rapido en CPU).
    $otro = Get-ChildItem $modelos -Filter *.gguf -ErrorAction SilentlyContinue | Sort-Object Length | Select-Object -First 1
    if (-not $otro) { throw "No hay modelos en $modelos. Ejecutar instalar-modelo-local.ps1." }
    $otro.FullName
}

# Arranca llama-server con un plan y espera /health. Devuelve el proceso si quedo listo; $null si fallo.
function Start-Plan($plan) {
    if (Test-Path $registro) {
        try { Move-Item $registro (Join-Path $logs 'llama-server.anterior.log') -Force } catch { }
    }
    $nombre = [IO.Path]::GetFileNameWithoutExtension($plan.Modelo)
    # --jinja: usa la plantilla de chat del modelo (necesaria para desactivar el modo "pensar" de Qwen3 por pedido).
    # --alias: el nombre que informa el servidor (el chat lo muestra en cada respuesta).
    $argumentos = @('-m', "`"$($plan.Modelo)`"", '--host', '127.0.0.1', '--port', "$Puerto", '-c', "$($plan.Contexto)",
                    '-t', "$Hilos", '--jinja', '--no-webui', '--alias', $nombre, '--log-file', "`"$registro`"")
    if ($plan.Aceleracion -eq 'gpu') {
        # Sin -ngl: por defecto llama.cpp mete en la placa todas las capas que entran (--fit). Atencion "flash" y
        # contexto en 8 bits: el contexto ocupa la mitad de memoria de video, con perdida de calidad despreciable.
        $argumentos += @('-fa', 'on', '-ctk', 'q8_0', '-ctv', 'q8_0', '-np', '2')
    }
    $proceso = Start-Process -FilePath $plan.Servidor -ArgumentList $argumentos -WindowStyle Hidden `
                            -WorkingDirectory (Split-Path $plan.Servidor) -PassThru
    for ($i = 0; $i -lt $EsperaSegundos; $i++) {
        if ($proceso.HasExited) { return $null }
        try {
            $r = Invoke-WebRequest "http://127.0.0.1:$Puerto/health" -UseBasicParsing -TimeoutSec 2
            if ($r.StatusCode -eq 200) { return $proceso }
        } catch { }
        Start-Sleep -Seconds 1
    }
    Stop-Process -Id $proceso.Id -Force -ErrorAction SilentlyContinue
    return $null
}

function Get-FinRegistro {
    if (-not (Test-Path $registro)) { return '' }
    ((Get-Content $registro -Tail 6 -ErrorAction SilentlyContinue) -replace '\x1b\[[0-9;]*m', '') -join ' | '
}

# --- planes, en orden: placa (si se puede) y CPU (siempre, como respaldo) -------------------------
$planes = @()
if ($Aceleracion -ne 'cpu') {
    $placa = Get-PlacasCuda | Select-Object -First 1
    if ($placa) {
        $preferido = if ($placa.MemoriaMB -ge $MemoriaMinimaGpu -and (Test-Path (Join-Path $modelos $ArchivoGpu))) { $ArchivoGpu } else { $ArchivoCpu }
        $planes += [pscustomobject]@{ Aceleracion = 'gpu'; Servidor = $servidorCuda; Modelo = (Resolve-Modelo $preferido)
                                      Contexto = $(if ($Contexto -gt 0) { $Contexto } else { 16384 })
                                      Dispositivo = "$($placa.Nombre) ($($placa.MemoriaMB) MiB)" }
    } elseif ($Aceleracion -eq 'gpu') {
        Write-Warning 'Se pidio usar la placa de video, pero la version CUDA de llama.cpp no encontro una placa NVIDIA usable (falta la placa, el driver o instalar-modelo-local.ps1 -Aceleracion gpu). Se usa la CPU.'
    } elseif (Test-Path $servidorCuda) {
        Write-Host 'Esta instalada la version CUDA, pero no encontro una placa NVIDIA usable: se usa la CPU.'
    }
}
if (-not (Test-Path $servidorCpu)) { throw "Falta $servidorCpu. Ejecutar instalar-modelo-local.ps1." }
$cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
$planes += [pscustomobject]@{ Aceleracion = 'cpu'; Servidor = $servidorCpu; Modelo = (Resolve-Modelo $ArchivoCpu)
                              Contexto = $(if ($Contexto -gt 0) { $Contexto } else { 8192 }); Dispositivo = $cpu }

foreach ($plan in $planes) {
    $archivoModelo = Split-Path $plan.Modelo -Leaf
    $inicio = Get-Date
    $proceso = Start-Plan $plan
    if (-not $proceso) {
        $motivo = Get-FinRegistro
        if ($plan.Aceleracion -eq 'gpu') {
            # El intento siguiente renombra este registro a llama-server.anterior.log.
            if (-not $motivo) { $motivo = '(vacio: fallo antes de abrir el registro; probar a mano llama.cpp-cuda\llama-server.exe --list-devices)' }
            Write-Warning "No se pudo cargar $archivoModelo en la placa ($($plan.Dispositivo)). Se sigue con la CPU. Registro de ese intento: $logs\llama-server.anterior.log. Ultimas lineas: $motivo"
            continue
        }
        throw "El modelo local no quedo listo en $EsperaSegundos s. Ver $registro. $motivo"
    }
    $activo = [ordered]@{
        Modelo      = [IO.Path]::GetFileNameWithoutExtension($archivoModelo)
        Archivo     = $archivoModelo
        Aceleracion = $plan.Aceleracion
        Dispositivo = $plan.Dispositivo
        Puerto      = $Puerto
        Contexto    = $plan.Contexto
        Proceso     = $proceso.Id
        Iniciado    = (Get-Date).ToString('s')
        CargaSegundos = [int]((Get-Date) - $inicio).TotalSeconds
    }
    $activo | ConvertTo-Json | Set-Content $estado -Encoding UTF8
    $donde = if ($plan.Aceleracion -eq 'gpu') { "placa de video $($plan.Dispositivo)" } else { "CPU ($Hilos nucleos)" }
    Write-Host "Modelo local listo en http://127.0.0.1:$Puerto ($archivoModelo en $donde, contexto $($plan.Contexto), cargado en $($activo.CargaSegundos) s)."
    exit 0
}
