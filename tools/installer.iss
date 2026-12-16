; Inno Setup script for the Krypt installer.
; Built by tools\Release.ps1, which passes SourceDir, OutputDir, MyAppVersion and MyAppNumericVersion.

#ifndef MyAppVersion
  #define MyAppVersion "0.0.0"
#endif
#ifndef MyAppNumericVersion
  #define MyAppNumericVersion "0.0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\releases-dist\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\releases-dist"
#endif

[Setup]
AppId={{8B0E7E2C-5D3A-4F6B-9A17-2C4D6E8F0A1B}
AppName=Krypt
AppVersion={#MyAppVersion}
AppVerName=Krypt {#MyAppVersion}
AppPublisher=krypt
AppPublisherURL=https://github.com/vortexedvortex/krypt
AppSupportURL=https://github.com/vortexedvortex/krypt/issues
AppUpdatesURL=https://github.com/vortexedvortex/krypt/releases
DefaultDirName={localappdata}\Programs\Krypt
DefaultGroupName=Krypt
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=Krypt-Setup
SetupIconFile=..\Assets\app.ico
UninstallDisplayIcon={app}\KryptLauncher.exe
UninstallDisplayName=Krypt
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#MyAppNumericVersion}
VersionInfoProductVersion={#MyAppNumericVersion}
VersionInfoCompany=krypt
VersionInfoDescription=Krypt Setup
VersionInfoProductName=Krypt

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Krypt"; Filename: "{app}\KryptLauncher.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\app.ico"
Name: "{autodesktop}\Krypt"; Filename: "{app}\KryptLauncher.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\app.ico"

[Run]
Filename: "{app}\KryptLauncher.exe"; Description: "Launch Krypt"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
