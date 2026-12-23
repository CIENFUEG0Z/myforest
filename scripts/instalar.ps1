# Instala MyForest desde el zip, sin el instalador .exe. Ejecutar en PowerShell como
# administrador, desde la carpeta que contiene MyForest.exe (la carpeta publicada) o pasando -Origen:
#
#   powershell -ExecutionPolicy Bypass -File .\instalar.ps1
#
# Copia la app a "C:\Program Files\MyForest", crea el acceso directo del menú Inicio y deja el
# resto (firewall, tarea de inicio elevada, arranque) a configurar.ps1. MyForest-Setup.exe hace lo
# mismo con un doble clic.
param(
    [string]$Origen = $PSScriptRoot,
    [string]$Destino = "$env:ProgramFiles\MyForest"
)
$ErrorActionPreference = 'Stop'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Abre PowerShell como administrador (clic derecho > Ejecutar como administrador).'
}
if (-not (Test-Path (Join-Path $Origen 'MyForest.exe'))) {
    throw "No encuentro MyForest.exe en $Origen. Pasa la carpeta publicada con -Origen."
}

Write-Host 'Copiando la app...'
Get-Process MyForest -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType Directory -Force -Path $Destino | Out-Null
Copy-Item -Path (Join-Path $Origen '*') -Destination $Destino -Recurse -Force

Write-Host 'Acceso directo en el menú Inicio...'
$menu = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'MyForest.lnk'
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut($menu)
$lnk.TargetPath = Join-Path $Destino 'MyForest.exe'
$lnk.WorkingDirectory = $Destino
$lnk.Description = 'MyForest: foco y bloqueo de ocio'
$lnk.Save()

& (Join-Path $Destino 'configurar.ps1') -Destino $Destino

Write-Host ''
Write-Host 'Listo. MyForest queda en la bandeja del sistema (junto al reloj) y arranca solo al iniciar sesión.'
Write-Host 'Para el celular: abre MyForest > Bloqueo > Conectar celular y escanea el QR.'
