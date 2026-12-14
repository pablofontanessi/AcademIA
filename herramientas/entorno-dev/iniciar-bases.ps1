<#
.SYNOPSIS
  Inicia PostgreSQL y MariaDB del entorno portable (instalar-entorno-dev.ps1). Sin administrador.
  -SinMariaDb: solo PostgreSQL (cuando el ingestor lee el MySQL del propio sitio PHP).
#>
param([string]$Raiz = 'C:\AcademIA', [int]$PuertoPostgres = 5432, [int]$PuertoMariaDb = 3306, [switch]$SinMariaDb)
$ErrorActionPreference = 'Stop'

function Test-Puerto([int]$puerto) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.Connect('127.0.0.1', $puerto); $true } catch { $false } finally { $c.Dispose() }
}

$logs = Join-Path $Raiz 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null

if (Test-Puerto $PuertoPostgres) {
    Write-Host "PostgreSQL ya esta corriendo (puerto $PuertoPostgres)."
} else {
    & (Join-Path $Raiz 'pg\Library\bin\pg_ctl.exe') -D (Join-Path $Raiz 'pgdata') -l (Join-Path $logs 'postgresql.log') `
        -o "-p $PuertoPostgres -c listen_addresses=localhost" -w start
    if ($LASTEXITCODE -ne 0) { throw "No se pudo iniciar PostgreSQL. Ver $logs\postgresql.log" }
}

if ($SinMariaDb) {
    Write-Host 'MariaDB no se inicia (-SinMariaDb).'
} elseif (Test-Puerto $PuertoMariaDb) {
    Write-Host "MariaDB ya esta corriendo (puerto $PuertoMariaDb)."
} else {
    $ini = Join-Path $Raiz 'mariadb-data\my.ini'
    Start-Process -FilePath (Join-Path $Raiz 'mariadb\bin\mariadbd.exe') -ArgumentList "--defaults-file=`"$ini`"", '--console' `
        -WindowStyle Hidden -RedirectStandardError (Join-Path $logs 'mariadb.log') -RedirectStandardOutput (Join-Path $logs 'mariadb.out.log')
    for ($i = 0; $i -lt 60 -and -not (Test-Puerto $PuertoMariaDb); $i++) { Start-Sleep -Seconds 1 }
    if (-not (Test-Puerto $PuertoMariaDb)) { throw "No se pudo iniciar MariaDB. Ver $logs\mariadb.log" }
    Write-Host "MariaDB iniciado (puerto $PuertoMariaDb)."
}
