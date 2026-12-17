# Instala MyForest en Windows 11. Ejecutar en PowerShell como administrador, desde la carpeta
# que contiene MyForest.exe (la carpeta publicada) o pasando -Origen:
#
#   powershell -ExecutionPolicy Bypass -File .\instalar.ps1
#
# Qué hace:
#   1. Copia la app a "C:\Program Files\MyForest".
#   2. Abre en el firewall, sólo para la red local y perfil Privado, el puerto web (8765/TCP)
#      y el DNS para el celular (53/UDP).
#   3. Registra la tarea "MyForest", que arranca la app al iniciar sesión con privilegios
#      elevados y sin pedir UAC (los necesita para escribir hosts y abrir el puerto 53).
#   4. Crea el acceso directo del menú Inicio y arranca la app.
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

$usuario = "$env:USERDOMAIN\$env:USERNAME"

Write-Host '1/4 Copiando la app...'
Get-Process MyForest -ErrorAction SilentlyContinue | Stop-Process -Force
New-Item -ItemType Directory -Force -Path $Destino | Out-Null
Copy-Item -Path (Join-Path $Origen '*') -Destination $Destino -Recurse -Force
$exe = Join-Path $Destino 'MyForest.exe'

Write-Host '2/4 Reglas de firewall (red local, perfil Privado)...'
Get-NetFirewallRule -DisplayName 'MyForest*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName 'MyForest web (celular)' -Direction Inbound -Protocol TCP -LocalPort 8765 `
    -RemoteAddress LocalSubnet -Profile Private -Action Allow -Program $exe | Out-Null
New-NetFirewallRule -DisplayName 'MyForest DNS (celular)' -Direction Inbound -Protocol UDP -LocalPort 53 `
    -RemoteAddress LocalSubnet -Profile Private -Action Allow -Program $exe | Out-Null

# Tailscale: su interfaz no siempre queda como red Privada, así que lleva reglas propias, limitadas
# a esa interfaz y al rango de Tailscale (100.64.0.0/10).
$tailscale = Get-NetAdapter -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*Tailscale*' -or $_.InterfaceDescription -like '*Tailscale*' } | Select-Object -First 1
if ($tailscale) {
    New-NetFirewallRule -DisplayName 'MyForest web (Tailscale)' -Direction Inbound -Protocol TCP -LocalPort 8765 `
        -InterfaceAlias $tailscale.Name -RemoteAddress 100.64.0.0/10 -Profile Any -Action Allow -Program $exe | Out-Null
    New-NetFirewallRule -DisplayName 'MyForest DNS (Tailscale)' -Direction Inbound -Protocol UDP -LocalPort 53 `
        -InterfaceAlias $tailscale.Name -RemoteAddress 100.64.0.0/10 -Profile Any -Action Allow -Program $exe | Out-Null
    Write-Host "    Tailscale detectado ('$($tailscale.Name)'): el celular podrá conectarse desde cualquier red."
} else {
    Write-Host '    Tailscale no está instalado: el celular sólo se conectará en la Wi-Fi de la casa.'
    Write-Host '    Si lo instalas después, vuelve a ejecutar este script.'
}

$perfiles = Get-NetConnectionProfile | Where-Object { $_.NetworkCategory -ne 'Private' -and $_.IPv4Connectivity -eq 'Internet' }
foreach ($p in $perfiles) {
    Write-Warning "La red '$($p.Name)' está como Pública: el celular no podrá conectarse. Cámbiala a Privada en Configuración > Red e Internet > Wi-Fi > (tu red) > Tipo de perfil de red."
}

Write-Host '3/4 Tarea de inicio elevada...'
$accion = New-ScheduledTaskAction -Execute $exe -Argument '--oculto' -WorkingDirectory $Destino
$disparador = New-ScheduledTaskTrigger -AtLogOn -User $usuario
$cuenta = New-ScheduledTaskPrincipal -UserId $usuario -LogonType Interactive -RunLevel Highest
$ajustes = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName 'MyForest' -Action $accion -Trigger $disparador -Principal $cuenta `
    -Settings $ajustes -Force | Out-Null

Write-Host '4/4 Acceso directo y arranque...'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'MyForest.lnk'
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut($menu)
$lnk.TargetPath = $exe
$lnk.WorkingDirectory = $Destino
$lnk.Description = 'MyForest: foco y bloqueo de ocio'
$lnk.Save()
Start-ScheduledTask -TaskName 'MyForest'

Write-Host ''
Write-Host 'Listo. MyForest queda en la bandeja del sistema (junto al reloj) y arranca solo al iniciar sesión.'
Write-Host 'Para el celular: abre MyForest > Bloqueo > Conectar celular y escanea el QR.'
