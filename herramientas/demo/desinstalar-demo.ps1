<#
.SYNOPSIS
  Quita lo que instalo instalar-demo.ps1.
    Sin parametros: detiene todo y borra la tarea programada. Las bases, el indice y el modelo quedan.
    -BorrarTodo: ademas borra las variables de entorno del usuario y la carpeta <Raiz> completa (bases, indice,
                 modelo, copias de los PDF y logs). No toca el sitio PHP.
#>
param([string]$Raiz = 'C:\AcademIA', [switch]$BorrarTodo)
$ErrorActionPreference = 'Stop'

& (Join-Path $Raiz 'scripts\detener-academia.ps1') -Raiz $Raiz

if (Get-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA' -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskPath '\AcademIA\' -TaskName 'AcademIA' -Confirm:$false
    Write-Host 'Tarea programada "AcademIA" eliminada.'
}

if ($BorrarTodo) {
    foreach ($v in 'ConnectionStrings__Indice', 'ConnectionStrings__Investigaciones', 'Ingesta__RaizSitio', 'Ingesta__CarpetaDatos',
                   'Busqueda__UrlBaseSitio', 'Modelo__Carpeta', 'Api__OrigenesPermitidos__0', 'Api__OrigenesPermitidos__1') {
        [Environment]::SetEnvironmentVariable($v, $null, 'User')
    }
    Write-Host 'Variables de entorno eliminadas.'
    Start-Sleep -Seconds 3   # que terminen de cerrarse las bases
    Remove-Item -Recurse -Force $Raiz
    Write-Host "Carpeta $Raiz eliminada."
}
