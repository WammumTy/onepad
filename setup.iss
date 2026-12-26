; Builds Onepad-Setup.exe with Inno Setup 6: ISCC /DVersion=1.0.0 /DBuild=<folder with Onepad.exe> setup.iss
#ifndef Version
  #error Pass /DVersion
#endif
#ifndef Build
  #define Build "dist"
#endif

[Setup]
AppId={{6B0C5C0E-7C5B-4E0A-9C55-2D1E8F3A7B41}
AppName=Onepad
AppVersion={#Version}
AppVerName=Onepad
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Onepad
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.19041
OutputBaseFilename=Onepad-Setup
SetupIconFile=UI\app.ico
UninstallDisplayIcon={app}\Onepad.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: signin; Description: "Open Onepad when I sign in"; Flags: unchecked
Name: desktop; Description: "Add a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#Build}\Onepad.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Build}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Onepad"; Filename: "{app}\Onepad.exe"
Name: "{userdesktop}\Onepad"; Filename: "{app}\Onepad.exe"; Tasks: desktop

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Onepad"; ValueData: """{app}\Onepad.exe"""; Tasks: signin; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Onepad.exe"; Description: "Open Onepad"; Flags: nowait postinstall skipifsilent

[Code]
function InitializeSetup(): Boolean;
begin
  // A copy set up another way uses the same shortcuts, and has its own data.
  Result := not FileExists(ExpandConstant('{localappdata}\Programs\Onepad\Onepad.exe'));
  if not Result then
    SuppressibleMsgBox('Another copy of Onepad is already installed. Remove it in Windows Settings, Apps first.', mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if (Step = usPostUninstall) and DirExists(ExpandConstant('{app}\data')) then
    if SuppressibleMsgBox('Delete your favorites and saved covers too?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(ExpandConstant('{app}\data'), True, True, True);
end;
