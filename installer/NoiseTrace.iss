; NoiseTrace installer. Built by package.ps1, which passes AppVersion, SourceDir and OutputDir.
#ifndef AppVersion
  #error AppVersion must be passed with /DAppVersion=x.y.z
#endif
#ifndef SourceDir
  #error SourceDir must be passed with /DSourceDir=...
#endif
#ifndef OutputDir
  #error OutputDir must be passed with /DOutputDir=...
#endif

[Setup]
; Never change AppId: upgrades and uninstall depend on it.
AppId={{6B0F3C0E-5C0D-4C58-9C0B-2E6B6F5B7A11}
AppName=NoiseTrace
AppVersion={#AppVersion}
AppVerName=NoiseTrace {#AppVersion}
AppPublisher=NoiseTrace contributors
DefaultDirName={autopf}\NoiseTrace
DefaultGroupName=NoiseTrace
DisableProgramGroupPage=yes
; Per-user by default: no administrator rights needed.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile={#SourceDir}\LICENSE.txt
SetupIconFile=..\src\NoiseTrace.App\Assets\noisetrace.ico
UninstallDisplayIcon={app}\NoiseTrace.exe
UninstallDisplayName=NoiseTrace
OutputDir={#OutputDir}
OutputBaseFilename=NoiseTrace-Setup-win-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh_CN"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
en.DeleteData=Also delete your NoiseTrace recordings and settings?%n%n%1%n%nChoose No to keep them.
zh_CN.DeleteData=是否同时删除 NoiseTrace 的检测记录和设置？%n%n%1%n%n选择“否”将予以保留。

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Remove libraries of an older version so stale files cannot be loaded after an upgrade.
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\NoiseTrace"; Filename: "{app}\NoiseTrace.exe"
Name: "{autodesktop}\NoiseTrace"; Filename: "{app}\NoiseTrace.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\NoiseTrace.exe"; Description: "{cm:LaunchProgram,NoiseTrace}"; Flags: nowait postinstall skipifsilent

[Code]
{ User data is never removed silently: it is kept in silent mode and only deleted after an explicit Yes. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
  begin
    DataDir := ExpandConstant('{localappdata}\NoiseTrace');
    if DirExists(DataDir) then
      if MsgBox(FmtMessage(CustomMessage('DeleteData'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;
