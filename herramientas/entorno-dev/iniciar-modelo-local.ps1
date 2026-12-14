<#
.SYNOPSIS
  Inicia el modelo de lenguaje local (llama-server) en http://127.0.0.1:8081, sin ventana. Solo escucha en esta PC.
  Expone una API compatible con OpenAI (/v1/chat/completions), que es la que usa el chat de AcademIA (Chat:Proveedor=local).
  Registro en <Raiz>\logs\llama-server.log.
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    [string]$Archivo = 'Qwen3-4B-Q4_K_M.gguf',
    [int]$Puerto = 8081,
    # Contexto en tokens: alcanza para las instrucciones, 5 fragmentos y la respuesta. Mas contexto = mas memoria.
    [int]$Contexto = 8192,
    # 0 = los nucleos fisicos de la PC (llama.cpp rinde peor con los hilos logicos).
    [int]$Hilos = 0
)
$ErrorActionPreference = 'Stop'

function Test-Puerto([int]$p) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.Connect('127.0.0.1', $p); $true } catch { $false } finally { $c.Dispose() }
}

if (Test-Puerto $Puerto) { Write-Host "El modelo local ya esta corriendo (puerto $Puerto)."; exit 0 }

$servidor = Join-Path $Raiz 'llm\llama.cpp\llama-server.exe'
$modelo = Join-Path $Raiz "llm\modelos\$Archivo"
if (-not (Test-Path $servidor)) { throw "Falta $servidor. Ejecutar instalar-modelo-local.ps1." }
if (-not (Test-Path $modelo)) { throw "Falta $modelo. Ejecutar instalar-modelo-local.ps1." }
if ($Hilos -le 0) { $Hilos = (Get-CimInstance Win32_Processor | Measure-Object NumberOfCores -Sum).Sum }

$logs = Join-Path $Raiz 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
# --jinja: usa la plantilla de chat del modelo (necesaria para desactivar el modo "pensar" de Qwen3 por pedido).
$argumentos = @('-m', "`"$modelo`"", '--host', '127.0.0.1', '--port', "$Puerto", '-c', "$Contexto", '-t', "$Hilos",
                '--jinja', '--no-webui', '--log-file', "`"$(Join-Path $logs 'llama-server.log')`"")
Start-Process -FilePath $servidor -ArgumentList $argumentos -WindowStyle Hidden -WorkingDirectory (Split-Path $servidor)

# Cargar el modelo tarda unos segundos; /health responde 200 cuando esta listo.
for ($i = 0; $i -lt 120; $i++) {
    try {
        $r = Invoke-WebRequest "http://127.0.0.1:$Puerto/health" -UseBasicParsing -TimeoutSec 2
        if ($r.StatusCode -eq 200) { Write-Host "Modelo local listo en http://127.0.0.1:$Puerto ($Archivo, $Hilos hilos, contexto $Contexto)."; exit 0 }
    } catch { }
    Start-Sleep -Seconds 1
}
throw "El modelo local no respondio en 2 minutos. Ver $logs\llama-server.log"
