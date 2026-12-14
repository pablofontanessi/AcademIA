<#
.SYNOPSIS
  Instala el entorno de desarrollo/demo de AcademIA en modo portable (sin administrador ni servicios):
    - PostgreSQL 16 + pgvector (paquetes de conda-forge, instalados con micromamba)
    - MariaDB 11.4 LTS (zip oficial, verificado con SHA-256), compatible con MySQL
  y carga la copia de la base del sitio (investiga_20261130.sql).

.DESCRIPTION
  Todo queda en C:\AcademIA (o -Raiz). Para desinstalar: detener-bases.ps1 y borrar la carpeta.
  Se puede ejecutar varias veces: cada paso se saltea si ya esta hecho.
  Las claves se generan al azar, se guardan en <Raiz>\credenciales-dev.json (solo para desarrollo)
  y las cadenas de conexion quedan en variables de entorno del usuario:
    ConnectionStrings__Indice, ConnectionStrings__Investigaciones, Ingesta__RaizSitio.
  No modifica nada dentro de "Proyecto UCSE": solo copia el dump para cargarlo.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File herramientas\entorno-dev\instalar-entorno-dev.ps1
#>
param(
    [string]$Raiz = 'C:\AcademIA',
    # conda-forge compila pgvector para Windows solo contra PostgreSQL 16 (soporte hasta nov. 2028).
    [string]$VersionPostgres = '16',
    [string]$VersionMariaDb = '11.4.14',
    [int]$PuertoPostgres = 5432,
    [int]$PuertoMariaDb = 3306,
    # No instala ni inicia MariaDB: el ingestor lee el MySQL del sitio (ver herramientas\demo\instalar-demo.ps1 -MySqlDelSitio).
    [switch]$SinMariaDb
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$repo = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$sitio = Join-Path $repo 'Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\_ sistema completo\investigacion'
$dumpOriginal = Join-Path $repo 'Proyecto UCSE\sistema_completo_2026\SISTEMA INVESTIGACION\_ base de datos\investiga_20261130.sql'

$dir = @{
    Herramientas = Join-Path $Raiz 'herramientas'
    Descargas    = Join-Path $Raiz 'descargas'
    Mamba        = Join-Path $Raiz 'mamba'
    Pg           = Join-Path $Raiz 'pg'
    PgData       = Join-Path $Raiz 'pgdata'
    MariaDb      = Join-Path $Raiz 'mariadb'
    MariaDbData  = Join-Path $Raiz 'mariadb-data'
    Logs         = Join-Path $Raiz 'logs'
    Datos        = Join-Path $Raiz 'datos'
}
$pgBin = Join-Path $dir.Pg 'Library\bin'
$mariaBin = Join-Path $dir.MariaDb 'bin'
$archivoCredenciales = Join-Path $Raiz 'credenciales-dev.json'

function Write-Paso($texto) { Write-Host "`n==> $texto" -ForegroundColor Cyan }

function New-Clave {
    $b = New-Object byte[] 18
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    ([Convert]::ToBase64String($b) -replace '[+/=]', 'x')
}

function Invoke-Nativo([string]$exe, [string[]]$argumentos, [string]$descripcion) {
    & $exe @argumentos
    if ($LASTEXITCODE -ne 0) { throw "$descripcion fallo (codigo $LASTEXITCODE)." }
}

function Test-Puerto([int]$puerto) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.Connect('127.0.0.1', $puerto); $true } catch { $false } finally { $c.Dispose() }
}

function Wait-Puerto([int]$puerto, [string]$nombre, [int]$segundos = 60) {
    for ($i = 0; $i -lt $segundos; $i++) { if (Test-Puerto $puerto) { return }; Start-Sleep -Seconds 1 }
    throw "$nombre no respondio en el puerto $puerto. Ver logs en $($dir.Logs)."
}

# ---------------------------------------------------------------------------------------------
Write-Paso "Carpetas en $Raiz"
foreach ($d in $dir.Values) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
if (-not $SinMariaDb -and -not (Test-Path $dumpOriginal)) { throw "No se encontro el dump: $dumpOriginal" }
if (-not $SinMariaDb -and -not (Test-Path $sitio)) { throw "No se encontro la carpeta del sitio: $sitio" }

if (Test-Path $archivoCredenciales) {
    $cred = Get-Content $archivoCredenciales -Raw | ConvertFrom-Json
    Write-Host "Se reutilizan las claves de $archivoCredenciales"
} else {
    $cred = [pscustomobject]@{
        postgres_superusuario = New-Clave
        postgres_academia     = New-Clave
        mariadb_root          = New-Clave
        mariadb_lectura       = New-Clave
    }
    $cred | ConvertTo-Json | Set-Content -Encoding UTF8 $archivoCredenciales
}

# ---------------------------------------------------------------------------------------------
Write-Paso "PostgreSQL $VersionPostgres + pgvector (conda-forge)"
$mm = Join-Path $dir.Herramientas 'micromamba.exe'
if (-not (Test-Path $mm)) {
    Write-Host "Descargando micromamba (github.com/mamba-org/micromamba-releases)..."
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/mamba-org/micromamba-releases/releases/latest/download/micromamba-win-64' -OutFile $mm
}
if (-not (Test-Path (Join-Path $pgBin 'pg_ctl.exe'))) {
    Invoke-Nativo $mm @('create', '-y', '-r', $dir.Mamba, '-p', $dir.Pg, '-c', 'conda-forge', '--override-channels',
        "postgresql=$VersionPostgres", 'pgvector') 'La instalacion de PostgreSQL/pgvector'
}
$extVector = Get-ChildItem (Join-Path $dir.Pg 'Library') -Recurse -Filter 'vector.control' -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $extVector) { throw 'pgvector no quedo instalado (no se encontro vector.control).' }

if (-not (Test-Path (Join-Path $dir.PgData 'PG_VERSION'))) {
    Write-Host 'Inicializando el cluster...'
    $pw = Join-Path $env:TEMP "pg-$([guid]::NewGuid()).txt"
    Set-Content -Path $pw -Value $cred.postgres_superusuario -NoNewline -Encoding ASCII
    try {
        Invoke-Nativo (Join-Path $pgBin 'initdb.exe') @('-D', $dir.PgData, '-U', 'postgres', "--pwfile=$pw",
            '-A', 'scram-sha-256', '-E', 'UTF8', '--locale=C') 'initdb'
    } finally { Remove-Item $pw -Force -ErrorAction SilentlyContinue }
}

if (-not (Test-Puerto $PuertoPostgres)) {
    Write-Host 'Iniciando PostgreSQL...'
    Invoke-Nativo (Join-Path $pgBin 'pg_ctl.exe') @('-D', $dir.PgData, '-l', (Join-Path $dir.Logs 'postgresql.log'),
        '-o', "-p $PuertoPostgres -c listen_addresses=localhost", '-w', 'start') 'pg_ctl start'
}

$env:PGPASSWORD = $cred.postgres_superusuario
$psql = Join-Path $pgBin 'psql.exe'
$base = @('-h', 'localhost', '-p', "$PuertoPostgres", '-U', 'postgres', '-v', 'ON_ERROR_STOP=1', '-q')
$existeRol = & $psql @base -d postgres -tAc "SELECT 1 FROM pg_roles WHERE rolname = 'academia'"
if ($existeRol -ne '1') {
    Invoke-Nativo $psql ($base + @('-d', 'postgres', '-c', "CREATE ROLE academia LOGIN PASSWORD '$($cred.postgres_academia)'")) 'Crear rol academia'
}
$existeDb = & $psql @base -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = 'academia'"
if ($existeDb -ne '1') {
    Invoke-Nativo $psql ($base + @('-d', 'postgres', '-c', 'CREATE DATABASE academia OWNER academia ENCODING ''UTF8''')) 'Crear base academia'
}
# pgvector no es una extension "trusted": la crea el superusuario y la migracion solo la encuentra hecha.
Invoke-Nativo $psql ($base + @('-d', 'academia', '-c', 'CREATE EXTENSION IF NOT EXISTS vector; CREATE EXTENSION IF NOT EXISTS unaccent;')) 'Crear extensiones'
$versionVector = & $psql @base -d academia -tAc "SELECT extversion FROM pg_extension WHERE extname = 'vector'"
Remove-Item Env:\PGPASSWORD
Write-Host "PostgreSQL listo en el puerto $PuertoPostgres (pgvector $versionVector)."

# ---------------------------------------------------------------------------------------------
# -SinMariaDb: el ingestor lee el MySQL del propio sitio (por ejemplo, WampServer en el puerto 3306).
if (-not $SinMariaDb) {
    Write-Paso "MariaDB $VersionMariaDb"
    if (-not (Test-Path (Join-Path $mariaBin 'mariadbd.exe'))) {
        $info = Invoke-RestMethod "https://downloads.mariadb.org/rest-api/mariadb/$VersionMariaDb/"
        $nombreZip = "mariadb-$VersionMariaDb-winx64.zip"
        $archivo = $info.release_data.$VersionMariaDb.files | Where-Object { $_.file_name -eq $nombreZip } | Select-Object -First 1
        if (-not $archivo) { throw "No se encontro $nombreZip en downloads.mariadb.org." }
        $zip = Join-Path $dir.Descargas $nombreZip
        if (-not (Test-Path $zip)) {
            Write-Host "Descargando $nombreZip..."
            Invoke-WebRequest -UseBasicParsing -Uri ($archivo.file_download_url -replace '^http:', 'https:') -OutFile $zip
        }
        $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($hash -ne $archivo.checksum.sha256sum) {
            Remove-Item $zip -Force
            throw "SHA-256 de $nombreZip no coincide (esperado $($archivo.checksum.sha256sum), obtenido $hash). Se borro la descarga."
        }
        Write-Host 'SHA-256 verificado.'
        $tmp = Join-Path $Raiz 'tmp-mariadb'
        if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
        Expand-Archive -Path $zip -DestinationPath $tmp
        $interior = Get-ChildItem $tmp -Directory | Select-Object -First 1
        if (Test-Path $dir.MariaDb) { Remove-Item $dir.MariaDb -Recurse -Force }
        Move-Item $interior.FullName $dir.MariaDb
        Remove-Item $tmp -Recurse -Force
    }

    $miIni = Join-Path $dir.MariaDbData 'my.ini'
    if (-not (Test-Path $miIni)) {
        Write-Host 'Inicializando el directorio de datos...'
        Remove-Item $dir.MariaDbData -Recurse -Force -ErrorAction SilentlyContinue
        Invoke-Nativo (Join-Path $mariaBin 'mariadb-install-db.exe') @("--datadir=$($dir.MariaDbData)",
            "--password=$($cred.mariadb_root)", "--port=$PuertoMariaDb") 'mariadb-install-db'
    }

    if (-not (Test-Puerto $PuertoMariaDb)) {
        Write-Host 'Iniciando MariaDB...'
        Start-Process -FilePath (Join-Path $mariaBin 'mariadbd.exe') -ArgumentList "--defaults-file=`"$miIni`"", '--console' `
            -WindowStyle Hidden -RedirectStandardError (Join-Path $dir.Logs 'mariadb.log') -RedirectStandardOutput (Join-Path $dir.Logs 'mariadb.out.log')
        Wait-Puerto $PuertoMariaDb 'MariaDB'
    }

    $mariadb = Join-Path $mariaBin 'mariadb.exe'
    $raizMaria = @('-h', '127.0.0.1', '-P', "$PuertoMariaDb", '-u', 'root', "--password=$($cred.mariadb_root)")
    $existeInvestiga = & $mariadb @raizMaria -N -e "SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = 'investiga'"
    if ($existeInvestiga -ne '1') {
        Write-Host 'Cargando investiga_20261130.sql...'
        $dump = Join-Path $dir.Descargas 'investiga.sql'
        Copy-Item $dumpOriginal $dump -Force
        Invoke-Nativo $mariadb ($raizMaria + @('-e', 'CREATE DATABASE investiga CHARACTER SET latin1 COLLATE latin1_swedish_ci')) 'Crear base investiga'
        Invoke-Nativo $mariadb ($raizMaria + @('--default-character-set=utf8mb4', 'investiga', '-e', "source $($dump -replace '\\', '/')")) 'Cargar el dump'
    }
    # Ojo: en PowerShell la coma tiene mas precedencia que '+'; armar el SQL aparte para que sea un solo argumento.
    $sqlUsuario = "CREATE USER IF NOT EXISTS 'academia_lectura'@'localhost' IDENTIFIED BY '$($cred.mariadb_lectura)'; " +
        "ALTER USER 'academia_lectura'@'localhost' IDENTIFIED BY '$($cred.mariadb_lectura)'; " +
        "GRANT SELECT ON investiga.* TO 'academia_lectura'@'localhost'; FLUSH PRIVILEGES;"
    Invoke-Nativo $mariadb ($raizMaria + @('-e', $sqlUsuario)) 'Crear usuario de solo lectura'
    $conteo = & $mariadb @raizMaria -N -e "SELECT CONCAT((SELECT COUNT(*) FROM investiga.investigaciones), ' investigaciones, ', (SELECT COUNT(*) FROM investiga.actividades WHERE actividad = 'FINALIZACION' AND ruta_pdf IS NOT NULL), ' informes finales')"
    Write-Host "MariaDB listo en el puerto $PuertoMariaDb ($conteo)."
} else {
    Write-Paso 'MariaDB: se omite (-SinMariaDb). El ingestor va a leer el MySQL del sitio.'
}

# ---------------------------------------------------------------------------------------------
Write-Paso 'Variables de entorno del usuario para el ingestor'
$variables = @{
    'ConnectionStrings__Indice'          = "Host=localhost;Port=$PuertoPostgres;Database=academia;Username=academia;Password=$($cred.postgres_academia)"
    'Ingesta__CarpetaDatos'              = $dir.Datos
}
if (-not $SinMariaDb) {
    $variables['ConnectionStrings__Investigaciones'] = "Server=localhost;Port=$PuertoMariaDb;Database=investiga;User ID=academia_lectura;Password=$($cred.mariadb_lectura)"
    $variables['Ingesta__RaizSitio'] = $sitio
}
foreach ($v in $variables.GetEnumerator()) {
    [Environment]::SetEnvironmentVariable($v.Key, $v.Value, 'User')
    Set-Item -Path "Env:\$($v.Key)" -Value $v.Value
    Write-Host "  $($v.Key)"
}

Write-Host "`nListo. Abrir una consola nueva para que tome las variables y ejecutar:" -ForegroundColor Green
Write-Host '  dotnet run --project src\Academia.Ingestor -- --migrar'
Write-Host '  dotnet run --project src\Academia.Ingestor'
Write-Host "Las bases quedan corriendo; tras reiniciar la PC: herramientas\entorno-dev\iniciar-bases.ps1"
