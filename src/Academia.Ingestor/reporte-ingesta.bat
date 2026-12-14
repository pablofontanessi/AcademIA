@echo off
REM AcademIA - estado del indice: documentos por estado, documentos con error y ultimas corridas.
REM No procesa nada; solo lee PostgreSQL. Tambien queda guardado en la carpeta de datos (reportes\estado-indice.md).
REM Opcional: reporte-ingesta.bat --Reporte:Corridas=50
setlocal
cd /d "%~dp0"
chcp 65001 > nul
"%~dp0Academia.Ingestor.exe" --reporte %*
exit /b %ERRORLEVEL%