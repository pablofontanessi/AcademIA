<#
.SYNOPSIS
  Inicia la copia local del sitio PHP: su MariaDB (3307) y el servidor web de PHP (http://localhost, puerto 80 u 8080).
  Sin administrador y sin ventanas. Registro en <Raiz>\sitio\logs.
  -SoloBase: inicia solo la base (lo usa el instalador).
#>
param([string]$Raiz = 'C:\AcademIA', [switch]$SoloBase)
$ErrorActionPreference = 'Stop'

$sitio = Join-Path $Raiz 'sitio'
$config = if (Test-Path (Join-Path $sitio 'sitio-local.json')) { Get-Content (Join-Path $sitio 'sitio-local.json') -Raw | ConvertFrom-Json } else { $null }
$puertoMySql = if ($config) { [int]$config.PuertoMySql } else { 3307 }
$puertoWeb = if ($config) { [int]$config.PuertoWeb } else { 80 }
$logs = Join-Path $sitio 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null

function Test-Puerto([int]$p) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.Connect('127.0.0.1', $p); $true } catch { $false } finally { $c.Dispose() }
}

# --- base del sitio
if (Test-Puerto $puertoMySql) {
    Write-Host "La base del sitio ya esta corriendo (puerto $puertoMySql)."
} else {
    $ini = Join-Path $sitio 'mysql-data\my.ini'
    if (-not (Test-Path $ini)) { throw "Falta $ini. Ejecutar instalar-sitio-local.ps1." }
    Start-Process -FilePath (Join-Path $Raiz 'mariadb\bin\mariadbd.exe') -ArgumentList "--defaults-file=`"$ini`"", '--console' `
        -WindowStyle Hidden -RedirectStandardError (Join-Path $logs 'mariadb.log') -RedirectStandardOutput (Join-Path $logs 'mariadb.out.log')
    for ($i = 0; $i -lt 60 -and -not (Test-Puerto $puertoMySql); $i++) { Start-Sleep -Seconds 1 }
    if (-not (Test-Puerto $puertoMySql)) { throw "La base del sitio no inicio. Ver $logs\mariadb.log" }
    Write-Host "Base del sitio iniciada (puerto $puertoMySql)."
}
if ($SoloBase) { exit 0 }

# --- servidor web
$php = Join-Path $sitio 'php\php.exe'
$enUso = Get-Process -Name php -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $php }
if ($enUso) {
    $puertoActual = if (Test-Puerto $puertoWeb) { $puertoWeb } else { 8080 }
    Write-Host "El sitio ya esta corriendo: http://localhost$(if ($puertoActual -ne 80) { ":$puertoActual" })/investigacion/"
    exit 0
}
if (Test-Puerto $puertoWeb) {
    Write-Host "El puerto $puertoWeb esta ocupado por otro programa: se usa el 8080."
    $puertoWeb = 8080
    if (Test-Puerto $puertoWeb) { throw 'Los puertos 80 y 8080 estan ocupados.' }
}
# Solo escucha en esta PC (127.0.0.1). El servidor de PHP atiende de a un pedido por vez: alcanza para probar.
Start-Process -FilePath $php -ArgumentList '-c', "`"$(Join-Path $sitio 'php\php.ini')`"", '-S', "127.0.0.1:$puertoWeb",
    '-t', "`"$(Join-Path $sitio 'www')`"", "`"$(Join-Path $sitio 'router.php')`"" `
    -WorkingDirectory (Join-Path $sitio 'www') -WindowStyle Hidden `
    -RedirectStandardError (Join-Path $logs 'php-servidor.log') -RedirectStandardOutput (Join-Path $logs 'php-servidor.out.log')
for ($i = 0; $i -lt 20 -and -not (Test-Puerto $puertoWeb); $i++) { Start-Sleep -Milliseconds 500 }
if (-not (Test-Puerto $puertoWeb)) { throw "El servidor web no inicio. Ver $logs\php-servidor.log" }
$url = "http://localhost$(if ($puertoWeb -ne 80) { ":$puertoWeb" })/investigacion/"
Write-Host "Sitio local listo: $url  (administracion: ${url}admin/iniciar.php)" -ForegroundColor Green
