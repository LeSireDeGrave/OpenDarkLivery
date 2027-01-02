; SPDX-License-Identifier: GPL-3.0-or-later
; DISTRIBUTION-001-FIX1 : conditionnement natif ; aucun processus PowerShell.
#ifndef PackageRoot
  #error PackageRoot requis
#endif
#define AppVersion "1.1.0"
#define VersionPath "Versions\" + AppVersion
#define StatePath "Installation\" + AppVersion
#include PackageRoot + "\work\Manifest.iss"
[Setup]
AppId={code:ProductId}
AppName=OpenDarkLivery
AppVersion={#AppVersion}
AppVerName=OpenDarkLivery {#AppVersion}
AppPublisher=Le Sire de Grave
VersionInfoVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}.0
VersionInfoProductTextVersion={#AppVersion}
VersionInfoTextVersion={#AppVersion}
VersionInfoDescription=OpenDarkLivery Windows x64
SetupArchitecture=x64
DefaultDirName={code:InstallDirectory}
DisableProgramGroupPage=yes
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
LicenseFile={#PackageRoot}\payload\LICENSE
InfoBeforeFile={#PackageRoot}\dist\INFORMATIONS-INSTALLATION.txt
SetupIconFile={#PackageRoot}\work\OpenDarkLivery.ico
WizardSmallImageFile={#PackageRoot}\work\logo.bmp
WizardStyle=modern
OutputDir={#PackageRoot}\dist
OutputBaseFilename=OpenDarkLivery-Setup-v{#AppVersion}-win-x64
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=no
RestartApplications=no
UninstallFilesDir={app}\{#StatePath}
UninstallDisplayIcon={app}\{#StatePath}\OpenDarkLivery.ico
UninstallDisplayName=OpenDarkLivery {#AppVersion}{code:TestLabel}
UsePreviousAppDir=yes
UsePreviousTasks=no
UsePreviousLanguage=no
[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
[Files]
Source: "{#PackageRoot}\work\dotnet-runtime-x64.exe"; Flags: dontcopy nocompression
Source: "{#PackageRoot}\work\MicrosoftEdgeWebView2RuntimeInstallerX64.exe"; Flags: dontcopy nocompression
#include PackageRoot + "\work\Payload.iss"
[Dirs]
Name: "{code:GetProfile}"; Flags: uninsneveruninstall
[Icons]
Name: "{code:GetDesktopDirectory}\OpenDarkLivery"; Filename: "{app}\{#VersionPath}\OpenDarkLivery.Candidate.exe"; Parameters: "--no-desktop-extension --candidate-state ""{code:GetProfile}"""; WorkingDir: "{app}\{#VersionPath}"; IconFilename: "{app}\{#StatePath}\OpenDarkLivery.ico"; IconIndex: 0; Flags: uninsneveruninstall
Name: "{code:GetMenuDirectory}\OpenDarkLivery"; Filename: "{app}\{#VersionPath}\OpenDarkLivery.Candidate.exe"; Parameters: "--no-desktop-extension --candidate-state ""{code:GetProfile}"""; WorkingDir: "{app}\{#VersionPath}"; IconFilename: "{app}\{#StatePath}\OpenDarkLivery.ico"; IconIndex: 0; Flags: uninsneveruninstall
[Run]
Filename: "{app}\{#VersionPath}\OpenDarkLivery.Candidate.exe"; Parameters: "--no-desktop-extension --candidate-state ""{code:GetProfile}"""; WorkingDir: "{app}\{#VersionPath}"; Description: "Lancer OpenDarkLivery"; Flags: postinstall nowait skipifsilent
[Code]
var
  ProfilePath: String;
  Prepared: Boolean;
  Installed: Boolean;
  UninstallLines: TArrayOfString;

function GetFileAttributesW(Name: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function PhysicalPath(Path: String): Boolean;
var Attr: Cardinal; Parent: String;
begin
  Result := False;
  Path := RemoveBackslash(ExpandFileName(Path));
  while Length(Path) > 3 do begin
    Attr := GetFileAttributesW(Path);
    if (Attr <> $FFFFFFFF) and ((Attr and $400) <> 0) then Exit;
    Parent := ExtractFileDir(Path);
    if Parent = Path then Break;
    Path := Parent;
  end;
  Result := True;
end;

function StateDir: String;
begin
  Result := ExpandConstant('{app}\{#StatePath}');
end;

function StateFile: String;
begin
  Result := StateDir + '\installation.ini';
end;

function ProductId(Param: String): String;
begin
  Result := 'OpenDarkLivery-{#AppVersion}';
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then Result := Result + '-temoin';
end;

function TestLabel(Param: String): String;
begin
  Result := '';
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then Result := ' (témoin isolé)';
end;

function InstallDirectory(Param: String): String;
var Key, Previous: String;
begin
  Result := ExpandConstant('{localappdata}\Programs\OpenDarkLivery');
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenDarkLivery-1.0.3';
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then Key := Key + '-temoin';
  if RegQueryStringValue(HKCU64, Key + '_is1', 'InstallLocation', Previous) and
     DirExists(Previous) and PhysicalPath(Previous) then begin
    Result := RemoveBackslash(Previous);
    Exit;
  end;
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenDarkLivery-1.0.2';
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then Key := Key + '-temoin';
  if RegQueryStringValue(HKCU64, Key + '_is1', 'InstallLocation', Previous) and
     DirExists(Previous) and PhysicalPath(Previous) then begin
    Result := RemoveBackslash(Previous);
    Exit;
  end;
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenDarkLivery-1.0.1';
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then Key := Key + '-temoin';
  if RegQueryStringValue(HKCU64, Key + '_is1', 'InstallLocation', Previous) and
     DirExists(Previous) and PhysicalPath(Previous) then begin
    Result := RemoveBackslash(Previous);
    Exit;
  end;
  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenDarkLivery-1.0.0-rc.3.finalisation001';
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then Key := Key + '-temoin';
  if RegQueryStringValue(HKCU64, Key + '_is1', 'InstallLocation', Previous) and
     DirExists(Previous) and PhysicalPath(Previous) then begin
    Result := RemoveBackslash(Previous);
    Log('OpenDarkLivery 1.0.0 : '+Result);
  end;
end;

function GetDesktopBase(Param: String): String;
begin
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then
    Result := ExpandConstant('{param:ODLTestRoot|}') + '\Raccourcis\Bureau\OpenDarkLivery'
  else Result := ExpandConstant('{userdesktop}\OpenDarkLivery');
end;

function GetMenuBase(Param: String): String;
begin
  if ExpandConstant('{param:ODLTestRoot|}') <> '' then
    Result := ExpandConstant('{param:ODLTestRoot|}') + '\Raccourcis\Demarrer\OpenDarkLivery'
  else Result := ExpandConstant('{userprograms}\OpenDarkLivery\OpenDarkLivery');
end;

function GetProfile(Param: String): String;
begin
  Result := ProfilePath;
end;

{ Inno exige un séparateur visible dans le paramètre Name des icônes. }
function GetDesktopDirectory(Param: String): String;
begin
  Result := ExtractFileDir(GetDesktopBase(''));
end;

function GetMenuDirectory(Param: String): String;
begin
  Result := ExtractFileDir(GetMenuBase(''));
end;

function HasDotNet: Boolean;
var Values: TArrayOfString; I: Integer; Runtime: TFindRec; Base: String;
begin
  Result := False;
  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.NETCore.App', Values) then
    for I := 0 to GetArrayLength(Values)-1 do
      if (Pos('10.', Values[I]) = 1) and (Pos('-', Values[I]) = 0) then Result := True;
  Base := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.NETCore.App\');
  if not Result then
    if FindFirst(Base+'10.0.*', Runtime) then begin
      try
        repeat
          if (Pos('-',Runtime.Name) = 0) and FileExists(Base+Runtime.Name+'\coreclr.dll') then Result := True;
        until not FindNext(Runtime);
      finally
        FindClose(Runtime);
      end;
    end;
  Log('Prérequis .NET 10 x64 : '+IntToStr(Ord(Result)));
end;

function HasWebView: Boolean;
var V: String;
begin
  Result := (RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', V) and (V <> '') and (V <> '0.0.0.0'));
  if not Result then Result := (RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', V) and (V <> '') and (V <> '0.0.0.0'));
  Log('Prérequis WebView2 : '+IntToStr(Ord(Result))+' '+V);
end;

function InstallRuntime(FileName, Arguments: String; var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  Result := '';
  ExtractTemporaryFile(FileName);
  if not Exec(ExpandConstant('{tmp}\') + FileName, Arguments, '', SW_SHOW, ewWaitUntilTerminated, Code) then
    Result := FileName + ' : ' + SysErrorMessage(Code)
  else if Code = 3010 then begin
    NeedsRestart := True;
    Result := 'Redémarrage requis par ' + FileName + '. Relancez ensuite cet assistant.';
  end else if Code <> 0 then
    Result := FileName + ' : erreur ' + IntToStr(Code);
end;

procedure SaveState(Key, Value: String);
begin
  if not SetIniString('Installation', Key, Value, StateFile) then
    RaiseException('Impossible de conserver les informations de retour arrière.');
end;

procedure BackupShortcut(Key, Path: String);
var Backup: String;
begin
  SaveState(Key, Path);
  if FileExists(Path) then begin
    Backup := StateDir+'\'+Key+'-before.lnk';
    if not CopyFile(Path, Backup, True) then RaiseException('Sauvegarde du raccourci impossible : '+Path);
    SaveState(Key+'Backup', Backup);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Root, TestRoot, LinkPath, Args, Tail: String; Shell, Link: Variant; P, Q: Integer;
begin
  Result := '';
  Root := RemoveBackslash(ExpandFileName(ExpandConstant('{app}')));
  if (Length(Root) <= 3) or not PhysicalPath(Root) then begin
    Result := 'Choisissez un dossier propre à ODL, hors des jonctions et des racines de volumes.'; Exit;
  end;
  if DirExists(Root+'\{#VersionPath}') or DirExists(StateDir) then begin
    Result := 'Cette candidate existe déjà dans ce dossier. Elle est conservée ; choisissez un autre dossier.'; Exit;
  end;
  TestRoot := ExpandConstant('{param:ODLTestRoot|}');
  if TestRoot <> '' then begin
    TestRoot := RemoveBackslash(ExpandFileName(TestRoot));
    if Pos(Lowercase(TestRoot+'\'), Lowercase(Root+'\')) <> 1 then begin
      Result := 'La destination témoin doit rester dans son dossier isolé.'; Exit;
    end;
    ProfilePath := TestRoot+'\Profil';
  end else begin
    ProfilePath := ExpandConstant('{localappdata}\OpenDarkLivery\Profil');
    LinkPath := GetDesktopBase('')+'.lnk';
    if FileExists(LinkPath) then begin
      try
        Shell := CreateOleObject('WScript.Shell');
        Link := Shell.CreateShortcut(LinkPath);
        Args := Link.Arguments;
        P := Pos('--candidate-state "', Args);
        if P > 0 then begin
          Tail := Copy(Args, P+19, Length(Args));
          Q := Pos('"', Tail);
          if Q > 1 then ProfilePath := Copy(Tail, 1, Q-1);
        end;
      except
        Result := 'Lecture du profil du raccourci existant impossible. Aucune modification effectuée.'; Exit;
      end;
    end;
  end;
  ProfilePath := ExpandFileName(ProfilePath);
  if Pos(Lowercase(Root+'\'), Lowercase(RemoveBackslash(ProfilePath)+'\')) = 1 then begin
    Result := 'Le profil doit rester extérieur au dossier d’installation.'; Exit;
  end;
  if not PhysicalPath(GetDesktopBase('')+'.lnk') or not PhysicalPath(GetMenuBase('')+'.lnk') then begin
    Result := 'Un chemin de raccourci est redirigé par une jonction. Il est conservé sans modification.'; Exit;
  end;
  if (TestRoot <> '') and (not HasDotNet or not HasWebView) then begin
    Result := 'Les prérequis système doivent être présents pour une installation isolée.'; Exit;
  end;
  if not HasDotNet then begin
    Result := InstallRuntime('dotnet-runtime-x64.exe', '/install /passive /norestart', NeedsRestart);
    if Result <> '' then Exit;
    if not HasDotNet then begin Result := '.NET 10 x64 indisponible après installation.'; Exit; end;
  end;
  if not HasWebView then begin
    Result := InstallRuntime('MicrosoftEdgeWebView2RuntimeInstallerX64.exe', '/silent /install', NeedsRestart);
    if Result <> '' then Exit;
    if not HasWebView then Result := 'WebView2 indisponible après installation.';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then begin
    if not ForceDirectories(StateDir) then RaiseException('Dossier de retour arrière inaccessible.');
    SaveState('Root', ExpandConstant('{app}'));
    SaveState('Profile', ProfilePath);
    BackupShortcut('Desktop', GetDesktopBase('')+'.lnk');
    BackupShortcut('Menu', GetMenuBase('')+'.lnk');
    Prepared := True;
  end;
  if CurStep = ssPostInstall then begin
    SaveState('DesktopInstalledHash', GetSHA256OfFile(GetDesktopBase('')+'.lnk'));
    SaveState('MenuInstalledHash', GetSHA256OfFile(GetMenuBase('')+'.lnk'));
    Installed := True;
    Log('Installation native terminée ; profil séparé conservé : '+ProfilePath);
  end;
end;

procedure RestoreShortcut(Key: String; Rollback: Boolean);
var Path, Backup, Expected, Target: String; Shell, Link: Variant; Owned: Boolean;
begin
  Path := GetIniString('Installation', Key, '', StateFile);
  Backup := GetIniString('Installation', Key+'Backup', '', StateFile);
  Expected := GetIniString('Installation', Key+'InstalledHash', '', StateFile);
  if (Path = '') or not PhysicalPath(Path) then Exit;
  Owned := False;
  if FileExists(Path) then begin
    if Expected <> '' then Owned := CompareText(GetSHA256OfFile(Path), Expected) = 0
    else if Rollback then begin
      Shell := CreateOleObject('WScript.Shell');
      Link := Shell.CreateShortcut(Path);
      Target := Link.TargetPath;
      Owned := CompareText(Target, ExpandConstant('{app}\{#VersionPath}\OpenDarkLivery.Candidate.exe')) = 0;
    end;
  end;
  if not Owned then Exit;
  if Backup <> '' then begin
    if (CompareText(Backup, StateDir+'\'+Key+'-before.lnk') <> 0) or not PhysicalPath(Backup) then Exit;
    if FileExists(Backup) then begin
      if not CopyFile(Backup, Path, False) then RaiseException('Restauration du raccourci impossible.');
      DeleteFile(Backup);
    end;
  end else if not DeleteFile(Path) then RaiseException('Retrait du raccourci témoin impossible.');
end;

procedure DeinitializeSetup;
begin
  if Prepared and not Installed then begin
    RestoreShortcut('Desktop', True);
    RestoreShortcut('Menu', True);
  end;
end;

function ManifestPath: String;
begin
  Result := StateDir+'\files.sha256';
end;

function InitializeUninstall: Boolean;
var Root: String;
begin
  Result := False;
  Root := ExpandConstant('{app}');
  try
    if not PhysicalPath(Root) or not PhysicalPath(StateDir) then RaiseException('Installation redirigée : aucune suppression.');
    if CompareText(GetSHA256OfFile(ManifestPath), '{#OdlManifestSha256}') <> 0 then RaiseException('Manifeste modifié : aucune suppression.');
    if not LoadStringsFromFile(ManifestPath, UninstallLines) then RaiseException('Manifeste illisible.');
    Result := True;
  except
    MsgBox(GetExceptionMessage, mbError, MB_OK);
  end;
end;

function ManifestFile(Line: String): String;
var Rel, Root: String;
begin
  if (Length(Line) < 67) or (Copy(Line,65,1) <> '|') then RaiseException('Ligne de manifeste invalide.');
  Rel := Copy(Line,66,Length(Line));
  Root := RemoveBackslash(ExpandConstant('{app}'))+'\';
  Result := ExpandFileName(Root+Rel);
  if (Pos(':',Rel) <> 0) or (Pos('..',Rel) <> 0) or (Copy(Rel,1,1) = '\') or
     (Pos(Lowercase(Root),Lowercase(Result)) <> 1) then RaiseException('Chemin de manifeste invalide.');
end;

procedure RemoveEmptyParents(Path: String);
var Root, Parent: String;
begin
  Root := RemoveBackslash(ExpandConstant('{app}'));
  Path := ExtractFileDir(Path);
  while (Length(Path) > Length(Root)) and PhysicalPath(Path) do begin
    if not RemoveDir(Path) then Break;
    Parent := ExtractFileDir(Path);
    if Parent = Path then Break;
    Path := Parent;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var I: Integer; Path: String;
begin
  if CurUninstallStep = usUninstall then begin
    { Prévalider tous les chemins avant la première suppression. }
    for I := 0 to GetArrayLength(UninstallLines)-1 do Path := ManifestFile(UninstallLines[I]);
    RestoreShortcut('Desktop', False);
    RestoreShortcut('Menu', False);
    for I := 0 to GetArrayLength(UninstallLines)-1 do begin
      Path := ManifestFile(UninstallLines[I]);
      if PhysicalPath(Path) and FileExists(Path) then begin
        if CompareText(GetSHA256OfFile(Path),Copy(UninstallLines[I],1,64)) = 0 then begin
          if not DeleteFile(Path) then RaiseException('Fichier occupé : '+Path);
        end else Log('Fichier modifié conservé : '+Path);
      end;
    end;
    for I := GetArrayLength(UninstallLines)-1 downto 0 do RemoveEmptyParents(ManifestFile(UninstallLines[I]));
    DeleteFile(ManifestPath);
    if not FileExists(StateDir+'\Desktop-before.lnk') and not FileExists(StateDir+'\Menu-before.lnk') then DeleteFile(StateFile);
    Log('Profil, fichiers personnels et jonctions conservés.');
  end;
end;
