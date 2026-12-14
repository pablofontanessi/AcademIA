@echo off
REM AcademIA - una corrida de ingesta.
REM Codigos de salida: 0 = OK | 1 = hubo archivos con error | 2 = ya hay una corrida en curso | 3 = fallo inesperado
REM Las contrasenas van en variables de entorno, no en appsettings.json:
REM   set ConnectionStrings__Indice=Host=localhost;Database=academia;Username=academia;Password=...
REM   set ConnectionStrings__Investigaciones=Server=localhost;Database=investiga;User ID=academia_lectura;Password=...
setlocal
cd /d "%~dp0"
"%~dp0Academia.Ingestor.exe" %*
set CODIGO=%ERRORLEVEL%
if %CODIGO%==0 echo Ingesta finalizada correctamente.
if %CODIGO%==1 echo Ingesta finalizada con errores en algunos archivos. Ver el log en la carpeta de datos.
if %CODIGO%==2 echo Ya hay una corrida en curso. Intente mas tarde.
if %CODIGO%==3 echo La ingesta fallo. Ver el log en la carpeta de datos.
exit /b %CODIGO%
