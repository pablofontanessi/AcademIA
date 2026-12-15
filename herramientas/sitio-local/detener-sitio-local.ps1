<#
.SYNOPSIS
  Detiene la copia local del sitio PHP: el servidor web de PHP y su MariaDB (3307). No toca AcademIA.
#>
param([string]$Raiz = 'C:\AcademIA')
$ErrorActionPreference = 'Continue'

$sitio = Join-Path $Raiz 'sitio'
$php = Join-Path $sitio 'php\php.exe'
foreach ($p in Get-Process -Name php -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $php }) {
    Stop-Process -Id $p.Id -Force
    Write-Host "Servidor web detenido (proceso $($p.Id))."
}

$config = if (Test-Path (Join-Path $sitio 'sitio-local.json')) { Get-Content (Join-Path $sitio 'sitio-local.json') -Raw | ConvertFrom-Json } else { $null }
$puerto = if ($config) { [int]$config.PuertoMySql } else { 3307 }
& (Join-Path $Raiz 'mariadb\bin\mariadb-admin.exe') -h 127.0.0.1 -P $puerto -u root --skip-ssl-verify-server-cert shutdown 2>$null
if ($LASTEXITCODE -eq 0) { Write-Host "Base del sitio detenida (puerto $puerto)." }
