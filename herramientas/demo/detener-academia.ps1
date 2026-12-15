<#
.SYNOPSIS
  Detiene AcademIA en la PC de la demo: la tarea programada, el ingestor, la API, el modelo local y las bases.
  Cortar el ingestor a mitad de una indexacion es seguro: cada documento se guarda en una transaccion y los
  vectores ya calculados quedan en el cache; la proxima corrida retoma donde quedo.
  -DejarBases: detiene solo el ingestor, la API y el modelo local.
#>
param([string]$Raiz = 'C:\AcademIA', [switch]$DejarBases)
$ErrorActionPreference = 'Continue'

$tarea = Get-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA' -ErrorAction SilentlyContinue
if ($tarea -and $tarea.State -eq 'Running') {
    Stop-ScheduledTask -InputObject $tarea
    Write-Host 'Tarea programada detenida.'
}

foreach ($programa in @(@{ Nombre = 'Academia.Ingestor'; Ruta = 'ingestor\Academia.Ingestor.exe'; Texto = 'Ingestor' },
                        @{ Nombre = 'Academia.Api'; Ruta = 'api\Academia.Api.exe'; Texto = 'API' },
                        @{ Nombre = 'llama-server'; Ruta = 'llm\llama.cpp\llama-server.exe'; Texto = 'Modelo local' },
                        @{ Nombre = 'llama-server'; Ruta = 'llm\llama.cpp-cuda\llama-server.exe'; Texto = 'Modelo local (placa de video)' })) {
    $ruta = Join-Path $Raiz $programa.Ruta
    foreach ($p in Get-Process -Name $programa.Nombre -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $ruta }) {
        Stop-Process -Id $p.Id -Force
        Write-Host "$($programa.Texto) detenido (proceso $($p.Id))."
    }
}

if (-not $DejarBases) {
    $sitio = Join-Path $Raiz 'scripts\detener-sitio-local.ps1'
    if (Test-Path (Join-Path $Raiz 'sitio\sitio-local.json')) { if (Test-Path $sitio) { & $sitio -Raiz $Raiz } }
    & (Join-Path $Raiz 'scripts\detener-bases.ps1') -Raiz $Raiz
}
