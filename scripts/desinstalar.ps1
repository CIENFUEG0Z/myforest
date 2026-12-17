# Desinstala MyForest. Ejecutar en PowerShell como administrador:
#
#   powershell -ExecutionPolicy Bypass -File .\desinstalar.ps1
#
# Quita la app, la tarea de inicio, las reglas de firewall, el acceso directo y la sección de
# MyForest del archivo hosts. Los datos (%APPDATA%\MyForest) se conservan salvo -BorrarDatos.
param(
    [string]$Destino = "$env:ProgramFiles\MyForest",
    [switch]$BorrarDatos
)
$ErrorActionPreference = 'Stop'

Get-Process MyForest -ErrorAction SilentlyContinue | Stop-Process -Force
Unregister-ScheduledTask -TaskName 'MyForest' -Confirm:$false -ErrorAction SilentlyContinue
Get-NetFirewallRule -DisplayName 'MyForest*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'MyForest.lnk') -ErrorAction SilentlyContinue

# Misma lógica que HostsFile.Strip: borra desde el marcador de inicio hasta el de fin.
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$lineas = Get-Content $hosts
$fuera = $false
$limpio = foreach ($l in $lineas) {
    if ($l -like '# >>> MyForest*') { $fuera = $true; continue }
    if ($fuera -and $l -eq '# <<< MyForest <<<') { $fuera = $false; continue }
    if (-not $fuera) { $l }
}
Set-Content -Path $hosts -Value $limpio -Encoding ascii
ipconfig /flushdns | Out-Null

Remove-Item $Destino -Recurse -Force -ErrorAction SilentlyContinue
if ($BorrarDatos) { Remove-Item "$env:APPDATA\MyForest" -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host 'MyForest desinstalado.'
