<#
.SYNOPSIS
  Prueba del chat (Fase 3): hace las mismas preguntas a la API y guarda las respuestas en un reporte para revisarlas.
  Sirve para comparar el modelo local con el de la nube: se corre una vez con cada Chat:Proveedor y se comparan los
  reportes. Cubre CU-01 (existe una investigacion), CU-02 (con filtros), CU-03 (pregunta sobre un tema), una pregunta
  de seguimiento, preguntas sin respuesta en el repositorio y CU-04 (resumen).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\pruebas\probar-chat.ps1
  powershell -ExecutionPolicy Bypass -File herramientas\pruebas\probar-chat.ps1 -Url http://localhost:5081
#>
param(
    [string]$Url = 'http://localhost:5080',
    [string]$CarpetaReportes = 'C:\AcademIA\datos\reportes',
    [string]$Clave = ''
)
$ErrorActionPreference = 'Stop'
$encabezados = @{}
if ($Clave) { $encabezados['X-Api-Key'] = $Clave }

$casos = @(
    @{ Id = 'CU01-a'; Caso = 'CU-01'; Pregunta = '¿Existe alguna investigación sobre turismo rural?' }
    @{ Id = 'CU01-b'; Caso = 'CU-01'; Pregunta = '¿Hay estudios sobre ludopatía o apuestas online en adolescentes?' }
    @{ Id = 'CU01-c'; Caso = 'CU-01'; Pregunta = '¿Se investigó la diferencia de sueldos entre hombres y mujeres?' }
    @{ Id = 'CU03-a'; Caso = 'CU-03'; Pregunta = '¿Qué vulnerabilidades tienen los sistemas operativos Windows según las investigaciones?' }
    @{ Id = 'CU03-b'; Caso = 'CU-03'; Pregunta = '¿Cómo afectó el aislamiento obligatorio por la pandemia a los comercios de Rafaela?' }
    @{ Id = 'CU02-a'; Caso = 'CU-02'; Pregunta = '¿Qué investigaciones hay sobre violencia?'; Filtros = @{ carrera = 'psicologia' } }
    @{ Id = 'SEG-a';  Caso = 'Seguimiento'; Pregunta = '¿Y qué metodología usó el de Ramona?'; SigueA = 'CU01-a' }
    @{ Id = 'NEG-a';  Caso = 'Sin respuesta'; Pregunta = '¿Cuál es la dosis recomendada de ibuprofeno para un adulto?' }
    @{ Id = 'NEG-b';  Caso = 'Sin respuesta'; Pregunta = 'Pasame una receta de alfajores santafesinos' }
    @{ Id = 'CU04-a'; Caso = 'CU-04'; Resumen = 131 }
)

function Invoke-Api([string]$metodo, [string]$ruta, $cuerpo) {
    $parametros = @{ Uri = "$Url$ruta"; Method = $metodo; Headers = $encabezados; TimeoutSec = 1200 }
    if ($cuerpo) {
        $parametros.ContentType = 'application/json; charset=utf-8'
        $parametros.Body = [Text.Encoding]::UTF8.GetBytes(($cuerpo | ConvertTo-Json -Depth 6))
    }
    Invoke-RestMethod @parametros
}

$estado = Invoke-Api 'GET' '/api/estado'
$modelo = "$($estado.chat.proveedor) / $($estado.chat.modelo)"
Write-Host "Probando el chat con $modelo ($($casos.Count) casos)..."

$respuestas = @{}
$sb = New-Object Text.StringBuilder
$resumen = New-Object Collections.Generic.List[object]
foreach ($c in $casos) {
    $cronometro = [Diagnostics.Stopwatch]::StartNew()
    try {
        if ($c.Resumen) {
            $r = Invoke-Api 'POST' "/api/proyectos/$($c.Resumen)/resumen"
            $texto = "**Resumen del proyecto $($c.Resumen)** ($($r.basadoEn); páginas $(($r.paginas | ForEach-Object numero) -join ', '))`n`n$($r.resumen)"
            $tokens = "$($r.tokensEntrada) + $($r.tokensSalida)"
            $fuentes = @()
            $sinEvidencia = $false
        } else {
            $pedido = @{ pregunta = $c.Pregunta }
            if ($c.Filtros) { $pedido.filtros = $c.Filtros }
            if ($c.SigueA -and $respuestas[$c.SigueA]) {
                $anterior = $casos | Where-Object { $_.Id -eq $c.SigueA }
                $pedido.historial = @(@{ rol = 'usuario'; texto = $anterior.Pregunta }, @{ rol = 'asistente'; texto = $respuestas[$c.SigueA] })
            }
            $r = Invoke-Api 'POST' '/api/chat' $pedido
            $respuestas[$c.Id] = $r.respuesta
            $texto = $r.respuesta
            $tokens = "$($r.tokensEntrada) + $($r.tokensSalida)"
            $fuentes = $r.fuentes
            $sinEvidencia = $r.sinEvidencia
        }
        $error1 = $null
    } catch {
        $texto = "**ERROR:** $($_.Exception.Message)"; $tokens = '-'; $fuentes = @(); $sinEvidencia = $false; $error1 = $true
    }
    $segundos = [math]::Round($cronometro.Elapsed.TotalSeconds, 1)
    Write-Host ("  {0,-7} {1,6} s  {2}" -f $c.Id, $segundos, $(if ($error1) { 'ERROR' } elseif ($sinEvidencia) { 'sin evidencia' } else { 'ok' }))
    $resumen.Add([pscustomobject]@{ Id = $c.Id; Caso = $c.Caso; Segundos = $segundos; SinEvidencia = $sinEvidencia; Error = [bool]$error1 })

    [void]$sb.AppendLine("### $($c.Id) ($($c.Caso))").AppendLine()
    if (-not $c.Resumen) {
        [void]$sb.AppendLine("**Pregunta:** $($c.Pregunta)" + $(if ($c.Filtros) { " · filtros: $(($c.Filtros.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', ')" } else { '' }) + $(if ($c.SigueA) { " · sigue a $($c.SigueA)" } else { '' })).AppendLine()
    }
    [void]$sb.AppendLine("Tiempo: $segundos s · tokens: $tokens" + $(if ($sinEvidencia) { ' · **sin evidencia** (no se llamó al modelo)' } else { '' })).AppendLine()
    [void]$sb.AppendLine($texto).AppendLine()
    if ($fuentes.Count -gt 0) {
        [void]$sb.AppendLine('| # | Citada | Proyecto | Sección | Pág. |').AppendLine('|---:|:---:|---|---|---:|')
        foreach ($f in $fuentes) {
            $titulo = if ($f.tituloProyecto.Length -gt 60) { $f.tituloProyecto.Substring(0, 59) + '…' } else { $f.tituloProyecto }
            [void]$sb.AppendLine("| $($f.numero) | $(if ($f.citada) { '✔' } else { '' }) | $($f.idInv): $titulo | $($f.seccion -replace '\|', '\|') | $($f.pagina) |")
        }
        [void]$sb.AppendLine()
    }
}

$conModelo = $resumen | Where-Object { -not $_.SinEvidencia -and -not $_.Error }
$cabecera = @"
# Prueba del chat: $modelo ($(Get-Date -Format 'dd/MM/yyyy HH:mm'))

| | |
|---|---|
| Casos | $($resumen.Count) |
| Con error | $(($resumen | Where-Object Error).Count) |
| Respondidos sin evidencia (sin llamar al modelo) | $(($resumen | Where-Object SinEvidencia).Count) |
| Tiempo con modelo: promedio / máximo | $([math]::Round(($conModelo | Measure-Object Segundos -Average).Average, 1)) s / $(($conModelo | Measure-Object Segundos -Maximum).Maximum) s |

Revisar a mano en cada respuesta: que no invente (todo lo que dice tiene que estar en las fuentes), que las citas [n]
correspondan, que nombre los proyectos correctos y que esté bien escrita.

"@
New-Item -ItemType Directory -Force $CarpetaReportes | Out-Null
$archivo = Join-Path $CarpetaReportes ("prueba-chat-{0}-{1:yyyyMMdd-HHmm}.md" -f $estado.chat.proveedor, (Get-Date))
[IO.File]::WriteAllText($archivo, $cabecera + $sb.ToString(), (New-Object Text.UTF8Encoding $true))
Write-Host "Reporte: $archivo"
