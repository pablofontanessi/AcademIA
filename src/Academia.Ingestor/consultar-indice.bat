@echo off
REM AcademIA - consulta al indice desde la consola, como la va a hacer el chat (busqueda hibrida).
REM Ejemplos:
REM   consultar-indice.bat "existe alguna investigacion sobre turismo rural"
REM   consultar-indice.bat "violencia" --Busqueda:Carrera=psicologia --Busqueda:AnioDesde=2015
REM   consultar-indice.bat "" --Busqueda:RelacionadosDe=112
setlocal
cd /d "%~dp0"
chcp 65001 > nul
set TEXTO=%~1
shift
"%~dp0Academia.Ingestor.exe" --consultar "--Busqueda:Texto=%TEXTO%" %1 %2 %3 %4 %5 %6 %7 %8 %9
exit /b %ERRORLEVEL%