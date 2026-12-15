<#
.SYNOPSIS
  Levanta una COPIA local del sitio PHP del Area de Investigacion (UCSE DAR), sin administrador y sin WampServer.

.DESCRIPTION
  La carpeta "Proyecto UCSE" no se modifica: el sitio se copia a <Raiz>\sitio\www\investigacion.
    - PHP 7.0.33 portable (windows.php.net), con el servidor web integrado de PHP en http://localhost (puerto 80,
      u 8080 si el 80 esta ocupado). El sitio fue escrito para PHP 5.5: compat-php5.php (auto_prepend_file) agrega
      las funciones mysql_* y ereg que PHP 7 elimino, sin tocar el codigo del sitio. Se usa 7.0 y no una posterior
      porque desde 7.1 llamar a una funcion con menos argumentos es un error fatal, y el sitio lo hace (menu()).
      PHP 5.6 necesitaria el runtime de Visual C++ 2012, que pide administrador.
    - Una instancia de MariaDB SOLO para el sitio, en el puerto 3307, configurada como el MySQL 5.6 de WampServer:
      root sin clave (es lo que espera el codigo), latin1 por defecto y sql_mode permisivo. Solo escucha en esta PC.
      Usa los programas de MariaDB ya instalados por instalar-entorno-dev.ps1 (no la base de AcademIA, que sigue en 3306).
    - Carga la copia de la base (investiga_20261130.sql).
  Se puede ejecutar varias veces: lo ya hecho se saltea; los archivos nuevos del sitio original se copian sin pisar
  los que se subieron a la copia.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\sitio-local\instalar-sitio-local.ps1
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    [int]$PuertoWeb = 80,
    [int]$PuertoMySql = 3307
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$origenSitio = Join-Path $repo 'Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\_ sistema completo\investigacion'
$dump = Join-Path $repo 'Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\_ base de datos\investiga_20261130.sql'

$sitio = Join-Path $Raiz 'sitio'
$dir = @{
    Php      = Join-Path $sitio 'php'
    Www      = Join-Path $sitio 'www'
    Datos    = Join-Path $sitio 'mysql-data'
    Sesiones = Join-Path $sitio 'sesiones'
    Tmp      = Join-Path $sitio 'tmp'
    Logs     = Join-Path $sitio 'logs'
}
$mariaBin = Join-Path $Raiz 'mariadb\bin'

# PHP 7.0.33 (ultima 7.0). php.net no publica hashes de las versiones archivadas: este se fijo con la primera descarga.
$versionPhp = '7.0.33'
$zipPhp = "php-$versionPhp-nts-Win32-VC14-x64.zip"
$sha256Php = 'bba39bde5b0bd50efadc11e2716c7528669945f9d1397d707486e401e67e89fb'

function Write-Paso($texto) { Write-Host "`n==> $texto" -ForegroundColor Cyan }
function Test-Puerto([int]$p) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.Connect('127.0.0.1', $p); $true } catch { $false } finally { $c.Dispose() }
}
function Invoke-Nativo([string]$exe, [string[]]$argumentos, [string]$descripcion) {
    & $exe @argumentos
    if ($LASTEXITCODE -ne 0) { throw "$descripcion fallo (codigo $LASTEXITCODE)." }
}

if (-not (Test-Path $origenSitio)) { throw "No se encontro el sitio en $origenSitio" }
if (-not (Test-Path $dump)) { throw "No se encontro la copia de la base: $dump" }
if (-not (Test-Path (Join-Path $mariaBin 'mariadbd.exe'))) {
    throw "Falta MariaDB en $mariaBin. Ejecutar antes herramientas\entorno-dev\instalar-entorno-dev.ps1."
}
foreach ($d in $dir.Values) { New-Item -ItemType Directory -Force $d | Out-Null }

# ---------------------------------------------------------------------------------------------
Write-Paso "PHP $versionPhp portable"
$zip = Join-Path $Raiz "descargas\$zipPhp"
if (-not (Test-Path $zip) -or (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower() -ne $sha256Php) {
    New-Item -ItemType Directory -Force (Split-Path $zip) | Out-Null
    & curl.exe -L --fail --silent --show-error --retry 5 --retry-delay 5 --retry-all-errors -o "$zip.descarga" "https://windows.php.net/downloads/releases/archives/$zipPhp"
    if ($LASTEXITCODE -ne 0) { throw "No se pudo descargar $zipPhp." }
    if ((Get-FileHash "$zip.descarga" -Algorithm SHA256).Hash.ToLower() -ne $sha256Php) {
        Remove-Item "$zip.descarga" -Force
        throw "El SHA-256 de $zipPhp no coincide con el esperado. No se guardo."
    }
    Move-Item "$zip.descarga" $zip -Force
}
$marca = Join-Path $dir.Php 'version.txt'
if (-not (Test-Path (Join-Path $dir.Php 'php.exe')) -or (Get-Content $marca -ErrorAction SilentlyContinue) -ne $versionPhp) {
    Get-ChildItem $dir.Php -Force | Remove-Item -Recurse -Force
    Expand-Archive -Path $zip -DestinationPath $dir.Php -Force
    Set-Content $marca $versionPhp -Encoding ASCII
}
# PHP 7.0 (VC14) necesita el runtime de Visual C++ 2015-2022: se copia el de PostgreSQL (conda-forge) junto a php.exe.
foreach ($dll in 'vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll') {
    $origen = Join-Path $Raiz "pg\Library\bin\$dll"
    $destino = Join-Path $dir.Php $dll
    # Solo si falta o cambio: con el sitio corriendo, php.exe la tiene abierta y no se puede reemplazar.
    if ((Test-Path $origen) -and (-not (Test-Path $destino) -or (Get-Item $origen).Length -ne (Get-Item $destino).Length)) {
        Copy-Item $origen $destino -Force
    }
}
Copy-Item (Join-Path $PSScriptRoot 'compat-php5.php') $sitio -Force
Copy-Item (Join-Path $PSScriptRoot 'router.php') $sitio -Force

$extensiones = @('mysqli', 'mbstring', 'fileinfo', 'gd2', 'openssl') |
    Where-Object { Test-Path (Join-Path $dir.Php "ext\php_$_.dll") } | ForEach-Object { "extension=php_$_.dll" }
@"
; php.ini de la copia local del sitio (generado por instalar-sitio-local.ps1)
[PHP]
engine = On
short_open_tag = On
memory_limit = 256M
max_execution_time = 300
max_input_time = 300
file_uploads = On
upload_max_filesize = 64M
post_max_size = 64M
upload_tmp_dir = "$($dir.Tmp)"
; Como PHP 5.5: sin charset en la cabecera (la administracion no lo declara y sus textos salen en latin1).
default_charset = ""
; Los avisos sobre codigo de PHP 5 van al log, no a la pagina.
error_reporting = E_ALL & ~E_DEPRECATED & ~E_STRICT & ~E_NOTICE
display_errors = Off
log_errors = On
error_log = "$($dir.Logs)\php-errores.log"
auto_prepend_file = "$sitio\compat-php5.php"
extension_dir = "$($dir.Php)\ext"
$($extensiones -join "`n")

[Date]
date.timezone = America/Argentina/Buenos_Aires

[Session]
session.save_path = "$($dir.Sesiones)"

[MySQLi]
; El codigo del sitio se conecta a "localhost" sin puerto: se usa la base del sitio (3307), no la de AcademIA (3306).
mysqli.default_port = $PuertoMySql
mysqli.default_host = localhost
"@ | Set-Content (Join-Path $dir.Php 'php.ini') -Encoding ASCII
Write-Host "PHP listo: $((& (Join-Path $dir.Php 'php.exe') -r 'echo PHP_VERSION;'))."

# ---------------------------------------------------------------------------------------------
Write-Paso 'Copia del sitio (la carpeta Proyecto UCSE no se modifica)'
$destinoSitio = Join-Path $dir.Www 'investigacion'
# /XO: no pisa archivos mas nuevos de la copia (por ejemplo, PDF subidos desde la administracion local).
& robocopy $origenSitio $destinoSitio /E /XO /NFL /NDL /NJH /NJS /NP /R:2 /W:2 | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy fallo copiando el sitio (codigo $LASTEXITCODE)." }
Write-Host "Sitio copiado en $destinoSitio."

# Boton "AcademIA" en el menu de secciones de la seccion web (al lado de "Investigaciones") y la pagina del chat
# (web/academia.php). Solo en la COPIA: se agrega una linea a web/menu.php (portada) y a web/menu-inv.php (pagina de
# Investigaciones), sin tocar nada mas.
$utf8 = New-Object Text.UTF8Encoding $false
$web = Join-Path $destinoSitio 'web'
Copy-Item (Join-Path $PSScriptRoot 'academia\academia.php') $web -Force
$itemAcademia = '<li><a href="academia.php" target="_blank">AcademIA</a></li>'
foreach ($menu in @(@{ Archivo = 'menu.php'; Item = '<li><a href="index-investigacion.php">' },
                    @{ Archivo = 'menu-inv.php'; Item = '<li><a href="#investigacion"' })) {
    $ruta = Join-Path $web $menu.Archivo
    if (-not (Test-Path $ruta)) { continue }
    $texto = [IO.File]::ReadAllText($ruta, $utf8)
    if ($texto.Contains('academia.php')) { continue }
    $patron = [regex]('(?m)^(?<sangria>[ \t]*)(?<item>' + [regex]::Escape($menu.Item) + '[^\r\n]*</li>)(?<fin>\r?\n)')
    $nuevo = $patron.Replace($texto, [Text.RegularExpressions.MatchEvaluator]{ param($m)
        $m.Groups['sangria'].Value + $m.Groups['item'].Value + $m.Groups['fin'].Value +
        $m.Groups['sangria'].Value + $itemAcademia + $m.Groups['fin'].Value }, 1)
    if ($nuevo -eq $texto) { Write-Warning "No se encontro el item 'Investigaciones' en web/$($menu.Archivo); el boton no se agrego ahi."; continue }
    [IO.File]::WriteAllText($ruta, $nuevo, $utf8)
}
# Version anterior: el boton estaba en el menu de SACTin. Se quita de la copia, si quedo.
$sactin = Join-Path $destinoSitio 'sactin'
Remove-Item (Join-Path $sactin 'academia.php') -Force -ErrorAction SilentlyContinue
foreach ($archivo in 'navbar.php', 'investigaciones2.php') {
    $ruta = Join-Path $sactin $archivo
    if (-not (Test-Path $ruta)) { continue }
    $texto = [IO.File]::ReadAllText($ruta, $utf8)
    $limpio = [regex]::Replace($texto, '(?m)^[ \t]*<li><a href="academia\.php"[^\r\n]*</li>\r?\n', '')
    if ($limpio -ne $texto) { [IO.File]::WriteAllText($ruta, $limpio, $utf8) }
}
Write-Host 'Boton "AcademIA" agregado al menu de secciones (web/academia.php).'

# ---------------------------------------------------------------------------------------------
Write-Paso "MariaDB del sitio (puerto $PuertoMySql, como el MySQL 5.6 de WampServer)"
$ini = Join-Path $dir.Datos 'my.ini'
if (-not (Test-Path $ini)) {
    Invoke-Nativo (Join-Path $mariaBin 'mariadb-install-db.exe') @("--datadir=$($dir.Datos)", "--port=$PuertoMySql") 'mariadb-install-db'
    # mariadb-install-db deja [client] al final: se abre [mysqld] de nuevo (las secciones se pueden repetir).
    Add-Content $ini @"

[mysqld]
# Como el MySQL 5.6 de WampServer 2.5, que es para lo que se escribio el sitio:
bind-address=127.0.0.1
character-set-server=latin1
collation-server=latin1_swedish_ci
skip-character-set-client-handshake
sql_mode=NO_ENGINE_SUBSTITUTION
"@
}
& (Join-Path $PSScriptRoot 'iniciar-sitio-local.ps1') -Raiz $Raiz -SoloBase

$mariadb = Join-Path $mariaBin 'mariadb.exe'
# root sin clave (como WampServer): sin la opcion, el cliente avisa por stderr que no verifica el certificado.
$conexion = @('-h', '127.0.0.1', '-P', "$PuertoMySql", '-u', 'root', '--skip-ssl-verify-server-cert')
$existe = & $mariadb @conexion -N -e "SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = 'investiga'"
if ($existe -ne '1') {
    Write-Host 'Cargando investiga_20261130.sql...'
    $copiaDump = Join-Path $dir.Tmp 'investiga.sql'
    Copy-Item $dump $copiaDump -Force
    Invoke-Nativo $mariadb ($conexion + @('-e', 'CREATE DATABASE investiga CHARACTER SET latin1 COLLATE latin1_swedish_ci')) 'Crear base investiga'
    Invoke-Nativo $mariadb ($conexion + @('--default-character-set=utf8', 'investiga', '-e', "source $($copiaDump -replace '\\', '/')")) 'Cargar la base'
    Remove-Item $copiaDump -Force
}
$conteo = & $mariadb @conexion -N -e "SELECT CONCAT((SELECT COUNT(*) FROM investiga.investigaciones), ' investigaciones, ', (SELECT COUNT(*) FROM investiga.usuarios), ' usuarios')"
Write-Host "Base del sitio lista ($conteo)."

# Usuario de SOLO LECTURA para el ingestor de AcademIA (instalar-demo.ps1 -SitioLocal). La clave se genera al azar y
# se guarda en <Raiz>\credenciales-dev.json (campo sitio_lectura), junto a las demas claves del entorno.
$archivoCredenciales = Join-Path $Raiz 'credenciales-dev.json'
$cred = if (Test-Path $archivoCredenciales) { Get-Content $archivoCredenciales -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
if (-not $cred.PSObject.Properties['sitio_lectura']) {
    $bytes = New-Object byte[] 18
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $cred | Add-Member -NotePropertyName sitio_lectura -NotePropertyValue ([Convert]::ToBase64String($bytes) -replace '[+/=]', 'x')
    $cred | ConvertTo-Json | Set-Content -Encoding UTF8 $archivoCredenciales
}
$sqlUsuario = "CREATE USER IF NOT EXISTS 'academia_lectura'@'localhost' IDENTIFIED BY '$($cred.sitio_lectura)'; " +
    "CREATE USER IF NOT EXISTS 'academia_lectura'@'127.0.0.1' IDENTIFIED BY '$($cred.sitio_lectura)'; " +
    "ALTER USER 'academia_lectura'@'localhost' IDENTIFIED BY '$($cred.sitio_lectura)'; " +
    "ALTER USER 'academia_lectura'@'127.0.0.1' IDENTIFIED BY '$($cred.sitio_lectura)'; " +
    "GRANT SELECT ON investiga.* TO 'academia_lectura'@'localhost'; GRANT SELECT ON investiga.* TO 'academia_lectura'@'127.0.0.1'; FLUSH PRIVILEGES;"
Invoke-Nativo $mariadb ($conexion + @('-e', $sqlUsuario)) 'Crear el usuario de solo lectura para AcademIA'
Write-Host 'Usuario de solo lectura para AcademIA listo (academia_lectura).'

# ---------------------------------------------------------------------------------------------
@{ PuertoWeb = $PuertoWeb; PuertoMySql = $PuertoMySql } | ConvertTo-Json | Set-Content (Join-Path $sitio 'sitio-local.json') -Encoding ASCII
& (Join-Path $PSScriptRoot 'iniciar-sitio-local.ps1') -Raiz $Raiz
