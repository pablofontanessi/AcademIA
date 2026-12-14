@echo off
REM AcademIA - modo vigilancia: detecta informes finales nuevos o modificados en el sistema
REM de investigaciones y los ingesta. Pensado para el Programador de tareas de Windows
REM ("Al iniciar el sistema"). Ctrl+C para detener si se ejecuta a mano.
setlocal
cd /d "%~dp0"
"%~dp0Academia.Ingestor.exe" --vigilar %*
exit /b %ERRORLEVEL%
