<#
.SYNOPSIS
  Detiene AcademIA en la PC de la demo: la tarea programada, el ingestor y las bases.
  Cortar el ingestor a mitad de una indexacion es seguro: cada documento se guarda en una transaccion y los
  vectores ya calculados quedan en el cache; la proxima corrida retoma donde quedo.
  -DejarBases: detiene solo el ingestor.
#>
param([string]$Raiz = 'C:\AcademIA', [switch]$DejarBases)
$ErrorActionPreference = 'Continue'

$tarea = Get-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA' -ErrorAction SilentlyContinue
if ($tarea -and $tarea.State -eq 'Running') {
    Stop-ScheduledTask -InputObject $tarea
    Write-Host 'Tarea programada detenida.'
}

$exe = Join-Path $Raiz 'ingestor\Academia.Ingestor.exe'
$procesos = Get-Process -Name 'Academia.Ingestor' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
foreach ($p in $procesos) {
    Stop-Process -Id $p.Id -Force
    Write-Host "Ingestor detenido (proceso $($p.Id))."
}

if (-not $DejarBases) {
    & (Join-Path $Raiz 'scripts\detener-bases.ps1') -Raiz $Raiz
}
