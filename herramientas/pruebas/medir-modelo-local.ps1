<#
.SYNOPSIS
  Mide la velocidad del modelo de lenguaje local que esta corriendo (llama-server, http://127.0.0.1:8081) con un pedido
  del tamano de una respuesta tipica del chat: ~2.300 tokens de entrada (instrucciones + 5 fragmentos) y 300 de salida.
  Sirve para comparar CPU y placa de video, o Qwen3-4B y Qwen3-8B, sin depender del indice ni de la API.
  Deja el resultado en <Raiz>\datos\reportes\medicion-modelo-<fecha>.md.

.DESCRIPTION
  Dos numeros definen el tiempo de cada respuesta del chat:
    - lectura (tokens/s): que tan rapido el modelo procesa la pregunta y los fragmentos;
    - escritura (tokens/s): que tan rapido genera la respuesta.
  La primera repeticion incluye el "calentamiento" del modelo; se informan todas.
  Para la prueba de punta a punta con preguntas reales (y la calidad de las respuestas): probar-chat.ps1.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\pruebas\medir-modelo-local.ps1
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    [int]$Puerto = 8081,
    [int]$Repeticiones = 2,
    [int]$TokensSalida = 300
)
$ErrorActionPreference = 'Stop'

try { Invoke-WebRequest "http://127.0.0.1:$Puerto/health" -UseBasicParsing -TimeoutSec 5 | Out-Null }
catch { throw "El modelo local no responde en el puerto $Puerto. Iniciarlo con herramientas\entorno-dev\iniciar-modelo-local.ps1." }

$activo = Get-Content (Join-Path $Raiz 'llm\modelo-activo.json') -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
# Solo si describe el servidor que esta corriendo en este puerto (no uno anterior ya detenido).
if ($activo -and ($activo.Puerto -ne $Puerto -or -not (Get-Process -Id $activo.Proceso -ErrorAction SilentlyContinue))) { $activo = $null }
$modelo = if ($activo) { "$($activo.Modelo) en $($activo.Aceleracion) ($($activo.Dispositivo))" } else { '(sin datos: iniciado antes de esta version)' }
$cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name.Trim()
$ram = '{0:N0} GB' -f ((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB)
$placas = (Get-CimInstance Win32_VideoController | ForEach-Object Name) -join ', '

# Texto parecido al de los informes, en castellano: 5 "fragmentos" de ~400 tokens (~1.500 caracteres), como los del chat.
$oraciones = @(
    'El proyecto analizo la situacion de los productores de la cuenca lechera santafesina entre 2015 y 2019.',
    'Se realizaron entrevistas en profundidad a referentes institucionales y una encuesta a 120 hogares de la region.',
    'Los resultados muestran que la diversificacion de ingresos depende del acceso al credito y de la capacitacion.',
    'La metodologia combino tecnicas cualitativas y cuantitativas, con un muestreo intencional por localidad.',
    'Entre las conclusiones se destaca la necesidad de politicas publicas que articulen a municipios y universidades.',
    'El equipo de investigacion estuvo integrado por docentes y estudiantes avanzados de la carrera.',
    'Se relevaron antecedentes nacionales e internacionales sobre turismo rural, cooperativismo y desarrollo local.',
    'La sistematizacion de los datos se hizo con planillas de calculo y software de analisis estadistico.',
    'Los participantes manifestaron dificultades para sostener emprendimientos familiares en contextos de crisis.',
    'El informe final propone lineas de trabajo para profundizar el estudio en otras regiones de la provincia.'
)
$fragmentos = for ($f = 1; $f -le 5; $f++) {
    $texto = (1..16 | ForEach-Object { $oraciones[($_ * 7 + $f * 3) % $oraciones.Count] }) -join ' '
    "[$f] Proyecto $(100 + $f) - Informe final, pagina $($f * 3):`n$texto"
}
$sistema = 'Sos un asistente que responde preguntas sobre las investigaciones de la universidad usando solo las fuentes ' +
           'que se te dan. Cita cada dato con su numero de fuente entre corchetes, por ejemplo [1]. Responde en castellano.'
$usuario = "Fuentes:`n`n$($fragmentos -join "`n`n")`n`nPregunta: Existe alguna investigacion sobre turismo rural? Resumi que encontraron."

$cuerpo = @{
    messages              = @(@{ role = 'system'; content = $sistema }, @{ role = 'user'; content = $usuario })
    max_tokens            = $TokensSalida
    temperature           = 0.2
    # Sin cache de la entrada (cada repeticion lee todo) y siempre $TokensSalida tokens: mediciones comparables.
    cache_prompt          = $false
    ignore_eos            = $true
    chat_template_kwargs  = @{ enable_thinking = $false }
} | ConvertTo-Json -Depth 5
$bytes = [Text.Encoding]::UTF8.GetBytes($cuerpo)

Write-Host "Modelo: $modelo"
Write-Host "PC: $cpu, $ram de RAM, video: $placas"
$filas = @()
for ($i = 1; $i -le $Repeticiones; $i++) {
    Write-Host "Repeticion $i de $Repeticiones..."
    $reloj = [Diagnostics.Stopwatch]::StartNew()
    $r = Invoke-RestMethod "http://127.0.0.1:$Puerto/v1/chat/completions" -Method Post -Body $bytes `
                           -ContentType 'application/json; charset=utf-8' -TimeoutSec 1800
    $reloj.Stop()
    $t = $r.timings
    $fila = [pscustomobject]@{
        Repeticion      = $i
        TokensEntrada   = if ($t) { [int]$t.prompt_n } else { [int]$r.usage.prompt_tokens }
        LecturaTokS     = if ($t) { [math]::Round($t.prompt_per_second, 1) } else { $null }
        TokensSalida    = if ($t) { [int]$t.predicted_n } else { [int]$r.usage.completion_tokens }
        EscrituraTokS   = if ($t) { [math]::Round($t.predicted_per_second, 1) } else { $null }
        TotalSegundos   = [math]::Round($reloj.Elapsed.TotalSeconds, 1)
    }
    $filas += $fila
    Write-Host ("  entrada {0} tokens a {1} t/s; salida {2} tokens a {3} t/s; total {4} s" -f $fila.TokensEntrada,
                $fila.LecturaTokS, $fila.TokensSalida, $fila.EscrituraTokS, $fila.TotalSegundos)
}

# Estimacion para una respuesta tipica: 2.300 tokens de entrada, 300 de salida y ~0,5 s de busqueda.
$ultima = $filas[-1]
$estimado = if ($ultima.LecturaTokS -and $ultima.EscrituraTokS) {
    [math]::Round(2300 / $ultima.LecturaTokS + 300 / $ultima.EscrituraTokS + 0.5, 1)
} else { $ultima.TotalSegundos }

$carpeta = Join-Path $Raiz 'datos\reportes'
New-Item -ItemType Directory -Force $carpeta | Out-Null
$archivo = Join-Path $carpeta ("medicion-modelo-{0:yyyyMMdd-HHmm}.md" -f (Get-Date))
$tabla = $filas | ForEach-Object { "| $($_.Repeticion) | $($_.TokensEntrada) | $($_.LecturaTokS) | $($_.TokensSalida) | $($_.EscrituraTokS) | $($_.TotalSegundos) |" }
@"
# Medicion del modelo local

- Fecha: $(Get-Date -Format 'dd/MM/yyyy HH:mm')
- Modelo: $modelo
- PC: $cpu, $ram de RAM
- Placas de video: $placas

| Repeticion | Tokens de entrada | Lectura (tokens/s) | Tokens de salida | Escritura (tokens/s) | Total (s) |
|---:|---:|---:|---:|---:|---:|
$($tabla -join "`n")

**Respuesta tipica del chat (2.300 tokens de entrada, 300 de salida): ~$("{0:N1}" -f $estimado) s.**
"@ | Set-Content $archivo -Encoding UTF8

Write-Host ("`nRespuesta tipica del chat: ~{0:N1} s. Reporte: {1}" -f $estimado, $archivo) -ForegroundColor Green
