# Configura Windows para MyForest ya copiado en -Destino. Lo usan el instalador
# (MyForest-Setup.exe) y instalar.ps1; requiere administrador. Se puede volver a ejecutar sin
# riesgo, por ejemplo después de instalar Tailscale:
#
#   powershell -ExecutionPolicy Bypass -File "C:\Program Files\MyForest\configurar.ps1"
#
# Qué hace:
#   1. Abre en el firewall el puerto web (8765/TCP) y el DNS para el celular (53/UDP), sólo
#      para la red local en perfil Privado y, si está instalado, para la interfaz de Tailscale.
#   2. Registra la tarea "MyForest", que arranca la app al iniciar sesión con privilegios
#      elevados y sin pedir UAC (los necesita para escribir hosts y abrir el puerto 53).
#   3. Arranca la app.
param(
    [string]$Destino = $PSScriptRoot,
    [string]$Usuario = "$env:USERDOMAIN\$env:USERNAME"
)
$ErrorActionPreference = 'Stop'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Abre PowerShell como administrador (clic derecho > Ejecutar como administrador).'
}
$exe = Join-Path $Destino 'MyForest.exe'
if (-not (Test-Path $exe)) { throw "No encuentro MyForest.exe en $Destino." }

Write-Host 'Reglas de firewall (red local, perfil Privado)...'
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

Write-Host 'Tarea de inicio elevada...'
$accion = New-ScheduledTaskAction -Execute $exe -Argument '--oculto' -WorkingDirectory $Destino
$disparador = New-ScheduledTaskTrigger -AtLogOn -User $Usuario
$cuenta = New-ScheduledTaskPrincipal -UserId $Usuario -LogonType Interactive -RunLevel Highest
$ajustes = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName 'MyForest' -Action $accion -Trigger $disparador -Principal $cuenta `
    -Settings $ajustes -Force | Out-Null

Write-Host 'Arrancando MyForest...'
Start-ScheduledTask -TaskName 'MyForest'
