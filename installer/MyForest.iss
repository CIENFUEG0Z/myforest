; Instalador de MyForest para Windows (Inno Setup 6). Lo compila el flujo
; .github/workflows/release.yml en un Windows de GitHub; a mano, en Windows:
;
;   dotnet publish src/MyForest.App -c Release -o publish/MyForest
;   copy scripts\configurar.ps1 scripts\desinstalar.ps1 publish\MyForest\
;   iscc /DAppVersion=0.1.0 /DAppNumericVersion=0.1.0 installer\MyForest.iss
;
; Deja publish\MyForest-Setup-<versión>.exe. Instala en "C:\Program Files\MyForest", crea el
; acceso directo y deja la configuración del sistema (firewall, tarea de inicio elevada y
; arranque) a configurar.ps1; al desinstalar, desinstalar.ps1 deshace eso y limpia hosts.

; AppVersion es la versión que se muestra (puede ser "0.2.0-dev.7"); AppNumericVersion, la
; numérica que exige la ficha de propiedades del .exe.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef AppNumericVersion
  #define AppNumericVersion "0.0.0"
#endif

[Setup]
; AppId fijo: identifica la app entre versiones para que una nueva instale encima de la anterior.
AppId={{6F1E5B2A-3C4D-4E8F-9A0B-1C2D3E4F5A6B}
AppName=MyForest
AppVersion={#AppVersion}
VersionInfoVersion={#AppNumericVersion}
AppPublisher=CIENFUEG0Z
AppPublisherURL=https://github.com/CIENFUEG0Z/myforest
AppSupportURL=https://github.com/CIENFUEG0Z/myforest/issues
DefaultDirName={autopf}\MyForest
DefaultGroupName=MyForest
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\publish
OutputBaseFilename=MyForest-Setup-{#AppVersion}
SetupIconFile=..\assets\myforest.ico
UninstallDisplayIcon={app}\MyForest.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Files]
Source: "..\publish\MyForest\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\MyForest"; Filename: "{app}\MyForest.exe"; WorkingDir: "{app}"; Comment: "Foco y bloqueo de ocio"

[Run]
Filename: "powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\configurar.ps1"" -Destino ""{app}"""; \
  StatusMsg: "Configurando el firewall y el arranque automático..."; Flags: runhidden waituntilterminated

[UninstallRun]
Filename: "powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\desinstalar.ps1"" -Destino ""{app}"" -ConservarArchivos"; \
  RunOnceId: "LimpiarSistema"; Flags: runhidden waituntilterminated

[Code]
// Una instalación encima de otra: cierra MyForest antes de reemplazar sus archivos. Una sesión
// de foco en curso se retoma al volver a abrirse (si pasan menos de 2 minutos).
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM MyForest.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;
