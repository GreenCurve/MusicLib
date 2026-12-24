; Inno Setup 6 script for MusicLib (Windows x64)
;
; Build the published app first:
;   dotnet publish src/MusicLib.WinApp/MusicLib.WinApp.csproj -c Release -r win-x64 -p:Platform=x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true -o publish/win-x64
;
; Then compile this installer:
;   iscc /DMyAppVersion=1.0.0 /DSourceDir=..\publish\win-x64 installer\MusicLib.iss

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0"
#endif

#ifndef SourceDir
  #define SourceDir "..\publish\win-x64"
#endif

#define MyAppName "MusicLib"
#define MyAppPublisher "GreenCurve"
#define MyAppURL "https://github.com/GreenCurve/MusicLib"
#define MyAppExeName "MusicLib.WinApp.exe"

[Setup]
; Matches the MusicLib.WinApp project GUID in MusicLib.sln so upgrades replace cleanly
AppId={{8A3D4D91-112F-4FC3-9713-3682ABB59968}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
LicenseFile=..\LICENSE

; Per-user install by default (no admin prompt required); user can choose system-wide if desired
DefaultDirName={localappdata}\Programs\{#MyAppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DisableProgramGroupPage=yes

; Output installer
OutputDir=..\dist
OutputBaseFilename=MusicLib-Setup-{#MyAppVersion}-win-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern

; Architecture & upgrade behavior
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
UninstallDisplayIcon={app}\{#MyAppExeName}

; Note: User data lives OUTSIDE {app} and is intentionally preserved across upgrades and uninstall:
;   Local DB/settings/covers: %LocalAppData%\MusicLib
;   Default synced library:   %UserProfile%\Documents\Music\MusicLib

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Includes MusicLib.WinApp.exe, .NET runtime, WinUI 3 runtime, and libvlc\win-x64\*
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
