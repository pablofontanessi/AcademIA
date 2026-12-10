<#
.SYNOPSIS
  Detiene PostgreSQL y MariaDB del entorno portable (instalar-entorno-dev.ps1).
#>
param([string]$Raiz = 'C:\AcademIA', [int]$PuertoMariaDb = 3306)
$ErrorActionPreference = 'Continue'

& (Join-Path $Raiz 'pg\Library\bin\pg_ctl.exe') -D (Join-Path $Raiz 'pgdata') -m fast stop

$cred = Get-Content (Join-Path $Raiz 'credenciales-dev.json') -Raw | ConvertFrom-Json
& (Join-Path $Raiz 'mariadb\bin\mariadb-admin.exe') -h 127.0.0.1 -P $PuertoMariaDb -u root "--password=$($cred.mariadb_root)" shutdown
if ($LASTEXITCODE -eq 0) { Write-Host 'MariaDB detenido.' }
