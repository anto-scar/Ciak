; Programma di installazione di Ciak (Inno Setup 6). Istruzioni in README.md.
#define Ver "1.1.0"

[Setup]
AppId={{6F0C1B0E-6B0C-4B7E-9E57-3C1A5D2F7A41}
AppName=Ciak
AppVersion={#Ver}
AppVerName=Ciak {#Ver}
AppPublisher=anto-scar
AppPublisherURL=https://github.com/anto-scar/Ciak
VersionInfoVersion={#Ver}
; Per utente, senza amministratore: l'aggiornamento del motore deve poter scrivere in engine\.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Ciak
DisableProgramGroupPage=yes
DisableDirPage=no
UninstallDisplayIcon={app}\Ciak.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Lo stesso mutex che Ciak usa per non aprirsi due volte.
AppMutex=Ciak.unica
WizardStyle=modern
SetupIconFile=..\src\Ciak.App\Assets\Ciak.ico
OutputDir=output
OutputBaseFilename=Ciak-Setup-{#Ver}
; ffmpeg.exe e ffprobe.exe sono quasi uguali: con un dizionario più grande di uno di loro il secondo non pesa quasi nulla.
Compression=lzma2/max
SolidCompression=yes
LZMADictionarySize=262144
LZMAUseSeparateProcess=yes

[Files]
Source: "..\engine\ffmpeg.exe"; DestDir: "{app}\engine"; Flags: ignoreversion
Source: "..\engine\ffprobe.exe"; DestDir: "{app}\engine"; Flags: ignoreversion
Source: "..\engine\sd-*.exe"; DestDir: "{app}\engine"; Flags: ignoreversion
Source: "..\engine\*.dll"; DestDir: "{app}\engine"; Flags: ignoreversion
Source: "..\engine\*.txt"; DestDir: "{app}\engine"; Excludes: "versione.txt"; Flags: ignoreversion
#if FileExists(AddBackslash(SourcePath) + "..\engine\versione.txt")
Source: "..\engine\versione.txt"; DestDir: "{app}\engine"; Flags: ignoreversion
#else
Source: "versione.txt"; DestDir: "{app}\engine"; Flags: ignoreversion
#endif
Source: "runtime\*.dll"; DestDir: "{app}\runtime"; Flags: ignoreversion
Source: "THIRD-PARTY.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "..\dist\Ciak.exe"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; Librerie di un motore aggiornato dall'app: mescolate a quelle nuove potrebbero essere caricate per errore.
Type: files; Name: "{app}\engine\*.dll"

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Icons]
Name: "{userprograms}\Ciak"; Filename: "{app}\Ciak.exe"
Name: "{userdesktop}\Ciak"; Filename: "{app}\Ciak.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Ciak.exe"; Description: "{cm:LaunchProgram,Ciak}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Anche i file arrivati con un aggiornamento del motore.
Type: filesandordirs; Name: "{app}\engine"

[Code]
var DeleteData: Boolean;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  DeleteData := False;
  if not UninstallSilent then
    DeleteData := MsgBox('Do you also want to delete Ciak''s settings and history, and the models in this folder?' + #13#10 + #13#10 +
      ExpandConstant('{app}\models') + #13#10 + #13#10 +
      'Your videos and any models in other folders are not deleted.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if (Step = usPostUninstall) and DeleteData then
  begin
    DelTree(ExpandConstant('{app}\models'), True, True, True);
    DelTree(ExpandConstant('{localappdata}\Ciak'), True, True, True);
    RemoveDir(ExpandConstant('{app}'));
  end;
end;
