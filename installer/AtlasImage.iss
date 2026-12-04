; AtlasImage for Windows — Inno Setup 6 Installer Script
; Builds a lightweight, per-user (no UAC required) Windows x64 installer with "Open With > AtlasImage" registration.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\dist\publish-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{8E2D7A43-4E94-4F0D-9A7C-9D31E2D77C11}
AppName=AtlasImage
AppVersion={#AppVersion}
AppVerName=AtlasImage {#AppVersion}
AppPublisher=Gary Howe
AppPublisherURL=https://github.com/dogbewX/atlasImage-win
AppSupportURL=https://github.com/dogbewX/atlasImage-win/issues
AppUpdatesURL=https://github.com/dogbewX/AtlasSuite
DefaultDirName={autopf}\AtlasImage
DefaultGroupName=AtlasImage
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE.md
SetupIconFile=..\src\AtlasImage.App\Assets\AtlasImage.ico
UninstallDisplayIcon={app}\AtlasImage.exe
UninstallDisplayName=AtlasImage
OutputDir={#OutputDir}
OutputBaseFilename=AtlasImage-{#AppVersion}-setup-x64
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked
Name: "startup"; Description: "Start AtlasImage automatically when Windows starts"; GroupDescription: "Startup:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\AtlasImage"; Filename: "{app}\AtlasImage.exe"
Name: "{group}\Uninstall AtlasImage"; Filename: "{uninstallexe}"
Name: "{autodesktop}\AtlasImage"; Filename: "{app}\AtlasImage.exe"; Tasks: desktopicon

[Registry]
; Optional Start at Windows Login
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AtlasImage"; ValueData: """{app}\AtlasImage.exe"""; Tasks: startup; Flags: uninsdeletevalue

; Register as alternate "Open With > AtlasImage" viewer (never overrides user's default viewer)
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "AtlasImage"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\DefaultIcon"; ValueType: string; ValueData: """{app}\AtlasImage.exe"",0"
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\shell\open\command"; ValueType: string; ValueData: """{app}\AtlasImage.exe"" ""%1"""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".png"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".jpg"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".jpeg"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".bmp"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".gif"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".tif"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".tiff"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".webp"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\AtlasImage.exe\SupportedTypes"; ValueType: string; ValueName: ".heic"; ValueData: ""

[Run]
Filename: "{app}\AtlasImage.exe"; Description: "Launch AtlasImage"; Flags: nowait postinstall skipifsilent
