; Inno Setup 6 betiği. Önce build.ps1 çalıştırılmalı, sonra: iscc /DVersion=1.0.0 installer\DinamikAda.iss
#ifndef Version
  #define Version "1.0.0"
#endif

[Setup]
AppId={{6B0C2B7E-3E0B-4C52-9D5B-0D1A7C1F2A27}
AppName=Dinamik Ada
AppVersion={#Version}
AppPublisher=Dinamik Ada
DefaultDirName={localappdata}\Programs\DinamikAda
DisableProgramGroupPage=yes
DisableDirPage=yes
; Yönetici izni istemez, yalnızca geçerli kullanıcıya kurar.
PrivilegesRequired=lowest
MinVersion=10.0.22000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
; Adında sürüm yok: README'deki "son sürümü indir" bağlantısı hiç değişmesin.
OutputBaseFilename=DinamikAda-Kurulum-x64
SetupIconFile=..\src\DinamikAda\Assets\icon.ico
UninstallDisplayIcon={app}\DinamikAda.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=force

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
turkish.Startup=Windows ile birlikte başlat
english.Startup=Start with Windows

[Tasks]
Name: "startup"; Description: "{cm:Startup}"

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Dinamik Ada"; Filename: "{app}\DinamikAda.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DinamikAda"; ValueData: """{app}\DinamikAda.exe"" --startup"; Tasks: startup
; Uygulama içinden açılmış olsa bile kaldırınca temizle.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "DinamikAda"; Flags: uninsdeletevalue dontcreatekey

[Run]
; Güncelleme açık uygulamayı zorla kapatmış olabilir, gizli görev çubuğu geri gelsin.
Filename: "{app}\DinamikAda.exe"; Parameters: "--restore-taskbar"; Flags: runhidden
Filename: "{app}\DinamikAda.exe"; Description: "{cm:LaunchProgram,Dinamik Ada}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/im DinamikAda.exe /f"; Flags: runhidden; RunOnceId: "StopApp"
Filename: "{app}\DinamikAda.exe"; Parameters: "--restore-taskbar"; Flags: runhidden; RunOnceId: "RestoreTaskbar"
