# Desinstala MyForest. Ejecutar en PowerShell como administrador:
#
#   powershell -ExecutionPolicy Bypass -File .\desinstalar.ps1
#
# Quita la app, la tarea de inicio, las reglas de firewall, el acceso directo y la sección de
# MyForest del archivo hosts. Los datos (%APPDATA%\MyForest) se conservan salvo -BorrarDatos.
# Si se instaló con MyForest-Setup.exe, mejor desinstalar desde "Agregar o quitar programas",
# que llama a este script con -ConservarArchivos y luego borra los archivos él mismo.
param(
    [string]$Destino = "$env:ProgramFiles\MyForest",
    [switch]$BorrarDatos,
    [switch]$ConservarArchivos
)
$ErrorActionPreference = 'Stop'

Get-Process MyForest -ErrorAction SilentlyContinue | Stop-Process -Force
Unregister-ScheduledTask -TaskName 'MyForest' -Confirm:$false -ErrorAction SilentlyContinue
Get-NetFirewallRule -DisplayName 'MyForest*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
foreach ($carpeta in 'Programs', 'CommonPrograms') {
    Remove-Item (Join-Path ([Environment]::GetFolderPath($carpeta)) 'MyForest.lnk') -ErrorAction SilentlyContinue
}

# Misma lógica que HostsFile.Strip: borra desde el marcador de inicio hasta el de fin.
$hosts = "$env:SystemRoot\System32\drivers\etc\hosts"
$lineas = Get-Content $hosts
if ($lineas -like '# >>> MyForest*') {
    $fuera = $false
    $limpio = foreach ($l in $lineas) {
        if ($l -like '# >>> MyForest*') { $fuera = $true; continue }
        if ($fuera -and $l -eq '# <<< MyForest <<<') { $fuera = $false; continue }
        if (-not $fuera) { $l }
    }
    Set-Content -Path $hosts -Value $limpio -Encoding ascii
    ipconfig /flushdns | Out-Null
}

if (-not $ConservarArchivos) { Remove-Item $Destino -Recurse -Force -ErrorAction SilentlyContinue }
if ($BorrarDatos) { Remove-Item "$env:APPDATA\MyForest" -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host 'MyForest desinstalado.'
