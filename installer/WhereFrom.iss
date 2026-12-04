#ifndef PackageDir
  #error PackageDir is required
#endif
#ifndef ExtensionId
  #error ExtensionId is required
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif
#ifdef InstallerTest
  #define Identity "WhereFrom-InstallerTest"
  #define EnvironmentKey "Software\WhereFrom\InstallerTest\Environment"
  #define StateKey "Software\WhereFrom\InstallerTest\State"
  #define SetupName "WhereFrom-InstallerTest"
  #define ChromeHostKey "Software\WhereFrom\InstallerTest\ChromeNativeMessagingHosts\org.wherefrom.provenance"
  #define EdgeHostKey "Software\WhereFrom\InstallerTest\EdgeNativeMessagingHosts\org.wherefrom.provenance"
  #define ExplorerKey "Software\WhereFrom\InstallerTest\Classes\*\shell\WhereFrom"
#else
  #define Identity "WhereFrom"
  #define EnvironmentKey "Environment"
  #define StateKey "Software\WhereFrom\Installer"
  #define SetupName "WhereFrom-0.5.0-win-x64-Setup"
  #define ChromeHostKey "Software\Google\Chrome\NativeMessagingHosts\org.wherefrom.provenance"
  #define EdgeHostKey "Software\Microsoft\Edge\NativeMessagingHosts\org.wherefrom.provenance"
  #define ExplorerKey "Software\Classes\*\shell\WhereFrom"
#endif

#define GuiExe "{app}\WhereFrom Desktop.exe"
#define LegacyGuiExe "{app}\GUI\WhereFrom.App.exe"
#ifdef InstallerTest
  #define StartMenuLink "{app}\TestShortcuts\Start Menu\WhereFrom"
  #define DesktopLink "{app}\TestShortcuts\Desktop\WhereFrom"
#else
  #define StartMenuLink "{autoprograms}\WhereFrom"
  #define DesktopLink "{userdesktop}\WhereFrom"
#endif

[Setup]
AppId={#Identity}
AppName=WhereFrom
AppVersion=0.5.0
AppPublisher=WhereFrom
AppPublisherURL=https://github.com/WhereFromProject/WhereFrom
DefaultDirName={localappdata}\Programs\WhereFrom
DisableDirPage=auto
UsePreviousAppDir=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename={#SetupName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ChangesEnvironment=yes
UninstallDisplayIcon={#GuiExe}
#ifdef LocalBrandIcon
SetupIconFile={#LocalBrandIcon}
#endif
LicenseFile={#PackageDir}\LICENSE
CloseApplications=yes
RestartApplications=no
LanguageDetectionMethod=none
UsePreviousLanguage=no
ShowLanguageDialog=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zhcn"; MessagesFile: "languages\ChineseSimplified.isl"

[Files]
Source: "{#PackageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
Name: "{#StartMenuLink}"; Filename: "{#GuiExe}"; WorkingDir: "{app}"; Comment: "{cm:OpenDesktopApp}"
Name: "{#DesktopLink}"; Filename: "{#GuiExe}"; WorkingDir: "{app}"; Comment: "{cm:OpenDesktopApp}"; Tasks: desktopicon

[Run]
Filename: "{#GuiExe}"; Description: "{cm:LaunchProgram,WhereFrom}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Messages]
en.FinishedLabel=Open WhereFrom from the Start menu, or choose to launch it now. For command-line use, open a new terminal and run wherefrom --version.
zhcn.FinishedLabel=可以从开始菜单打开 WhereFrom，也可以选择立即启动。要使用命令行工具，请打开新的终端并运行 wherefrom --version。

[CustomMessages]
en.OpenDesktopApp=Open the WhereFrom desktop app
zhcn.OpenDesktopApp=打开 WhereFrom 桌面版
en.ExplorerLabel=Check file origin (WhereFrom)
zhcn.ExplorerLabel=查看文件来源 (WhereFrom)
en.InstallPathSemicolon=The installation directory cannot contain a semicolon.
zhcn.InstallPathSemicolon=安装目录不能包含分号。
en.ReadPathError=Unable to read the user PATH.
zhcn.ReadPathError=无法读取用户 PATH。
en.ReadPathTypeError=Unable to read the user PATH type.
zhcn.ReadPathTypeError=无法读取用户 PATH 的数据类型。
en.InvalidPathType=The user PATH is not a string. It has not been changed.
zhcn.InvalidPathType=用户 PATH 不是字符串，未对其进行更改。
en.UpdatePathError=Unable to update the user PATH.
zhcn.UpdatePathError=无法更新用户 PATH。
en.RecordPathError=Unable to record PATH ownership.
zhcn.RecordPathError=无法记录由 WhereFrom 添加的 PATH 条目。
en.MissingNativeHost=Native Host executable is missing.
zhcn.MissingNativeHost=找不到浏览器连接组件的可执行文件。
en.BackupNativeHostError=Unable to preserve the previous Native Host registration.
zhcn.BackupNativeHostError=无法备份之前的浏览器连接注册项。
en.WriteNativeHostManifestError=Unable to write the Native Host manifest.
zhcn.WriteNativeHostManifestError=无法写入浏览器连接组件的清单。
en.RegisterNativeHostError=Unable to register the Native Host.
zhcn.RegisterNativeHostError=无法注册浏览器连接组件。
en.RestoreNativeHostError=Unable to restore the previous Native Host registration.
zhcn.RestoreNativeHostError=无法恢复之前的浏览器连接注册项。
en.MissingDesktopApp=GUI executable is missing.
zhcn.MissingDesktopApp=找不到桌面版可执行文件。
en.RegisterExplorerError=Unable to register the Explorer menu.
zhcn.RegisterExplorerError=无法注册文件资源管理器右键菜单。

[Code]
const
  EnvKey = '{#EnvironmentKey}';
  StateKey = '{#StateKey}';
  ExplorerKey = '{#ExplorerKey}';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Identity}_is1';

var
  PreviousInstallVersion: String;

function RegOpenKeyEx(hKey: Integer; SubKey: String; Options, Access: LongWord; var Handle: Integer): Integer;
  external 'RegOpenKeyExW@advapi32.dll stdcall';
function RegQueryValueEx(Handle: Integer; Name: String; Reserved: Integer; var Kind: LongWord; Data: Integer; var Size: LongWord): Integer;
  external 'RegQueryValueExW@advapi32.dll stdcall';
function RegCloseKey(Handle: Integer): Integer;
  external 'RegCloseKey@advapi32.dll stdcall';
function ExpandEnvironmentStrings(Source, Destination: String; Size: LongWord): LongWord;
  external 'ExpandEnvironmentStringsW@kernel32.dll stdcall';

function Normalized(Value: String): String;
var Buffer: String; Count: LongWord;
begin
  Value := RemoveQuotes(Trim(Value));
  SetLength(Buffer, 32768);
  Count := ExpandEnvironmentStrings(Value, Buffer, 32768);
  if (Count > 0) and (Count <= 32768) then begin
    SetLength(Buffer, Count - 1);
    Value := Buffer;
  end;
  StringChangeEx(Value, '/', '\', True);
  while (Length(Value) > 3) and (Value[Length(Value)] = '\') do
    Delete(Value, Length(Value), 1);
  Result := Lowercase(Value);
end;

function HasEntry(Value, Entry: String): Boolean;
var Parts: TArrayOfString; I: Integer;
begin
  Result := False;
  Parts := StringSplit(Value, [';'], stAll);
  for I := 0 to GetArrayLength(Parts) - 1 do
    if Normalized(Parts[I]) = Normalized(Entry) then begin
      Result := True;
      Exit;
    end;
end;

{ Replaces only the recorded entry, preserving user duplicates and empty segments. }
function ReplacePathEntry(Value, Entry, Replacement: String): String;
var Parts: TArrayOfString; I, Match: Integer; First: Boolean;
begin
  Parts := StringSplit(Value, [';'], stAll);
  Match := -1;
  for I := 0 to GetArrayLength(Parts) - 1 do begin
    if Normalized(Parts[I]) = Normalized(Entry) then begin
      if Match < 0 then Match := I;
      if Parts[I] = Entry then begin
        Match := I;
        Break;
      end;
    end;
  end;
  Result := '';
  First := True;
  for I := 0 to GetArrayLength(Parts) - 1 do begin
    if (I <> Match) or (Replacement <> '') then begin
      if not First then Result := Result + ';';
      if I = Match then Result := Result + Replacement
      else Result := Result + Parts[I];
      First := False;
    end;
  end;
end;

function PathKind: LongWord;
var Handle, Code: Integer; Size, Kind: LongWord;
begin
  Result := 2;
  if not RegValueExists(HKCU, EnvKey, 'Path') then Exit;
  if RegOpenKeyEx(HKCU, EnvKey, 0, 1, Handle) <> 0 then
    RaiseException(CustomMessage('ReadPathError'));
  try
    Size := 0;
    Code := RegQueryValueEx(Handle, 'Path', 0, Kind, 0, Size);
    if Code <> 0 then RaiseException(CustomMessage('ReadPathTypeError'));
    if (Kind <> 1) and (Kind <> 2) then
      RaiseException(CustomMessage('InvalidPathType'));
    Result := Kind;
  finally
    RegCloseKey(Handle);
  end;
end;

procedure WritePath(Value: String; Kind: LongWord);
var OK: Boolean;
begin
  if Kind = 1 then OK := RegWriteStringValue(HKCU, EnvKey, 'Path', Value)
  else OK := RegWriteExpandStringValue(HKCU, EnvKey, 'Path', Value);
  if not OK then RaiseException(CustomMessage('UpdatePathError'));
end;

procedure RememberPreviousInstall;
var InstallLocation, UninstallProgram, DisplayVersion: String;
begin
  PreviousInstallVersion := '';
  if not RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', InstallLocation) or
     (Normalized(InstallLocation) <> Normalized(ExpandConstant('{app}'))) or
     not RegQueryStringValue(HKCU, UninstallKey, 'UninstallString', UninstallProgram) then Exit;
  UninstallProgram := RemoveQuotes(UninstallProgram);
  if (Normalized(ExtractFileDir(UninstallProgram)) = Normalized(InstallLocation)) and
     (Pos('unins', Lowercase(ExtractFileName(UninstallProgram))) = 1) and
     FileExists(UninstallProgram) and
     RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', DisplayVersion) then
    PreviousInstallVersion := DisplayVersion;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Kind: LongWord;
begin
  Result := '';
  if Pos(';', ExpandConstant('{app}')) > 0 then begin
    Result := CustomMessage('InstallPathSemicolon');
    Exit;
  end;
  try
    Kind := PathKind;
    RememberPreviousInstall;
  except
    Result := GetExceptionMessage;
  end;
end;

function HostKey(Browser: String): String;
begin
  if Browser = 'chrome' then Result := '{#ChromeHostKey}'
  else Result := '{#EdgeHostKey}';
end;

function HostManifestPath(Browser: String): String;
begin
  Result := ExpandConstant('{app}\NativeHost\native-host-' + Browser + '.json');
end;

function HostManifest: String;
var HostExe: String;
begin
  HostExe := ExpandConstant('{app}\NativeHost\WhereFrom.NativeHost.exe');
  StringChangeEx(HostExe, '\', '\\', True);
  Result := '{"name":"org.wherefrom.provenance","description":"WhereFrom browser download provenance",' +
    '"path":"' + HostExe + '","type":"stdio",' +
    '"allowed_origins":["chrome-extension://{#ExtensionId}/"]}';
end;

procedure RegisterHost(Browser: String);
var Key, ManifestPath, Existing, BackupName: String;
begin
  Key := HostKey(Browser);
  ManifestPath := HostManifestPath(Browser);
  BackupName := 'Previous' + Browser + 'Host';
  if not FileExists(ExpandConstant('{app}\NativeHost\WhereFrom.NativeHost.exe')) then
    RaiseException(CustomMessage('MissingNativeHost'));
  if RegQueryStringValue(HKCU, Key, '', Existing) and
     (Normalized(Existing) <> Normalized(ManifestPath)) and
     not RegValueExists(HKCU, StateKey, BackupName) then
    if not RegWriteStringValue(HKCU, StateKey, BackupName, Existing) then
      RaiseException(CustomMessage('BackupNativeHostError'));
  if not SaveStringToFile(ManifestPath, Utf8Encode(HostManifest), False) then
    RaiseException(CustomMessage('WriteNativeHostManifestError'));
  if not RegWriteStringValue(HKCU, Key, '', ManifestPath) then
    RaiseException(CustomMessage('RegisterNativeHostError'));
end;

procedure UnregisterHost(Browser: String);
var Key, ManifestPath, Registered, Previous, BackupName: String;
    Contents: AnsiString;
begin
  Key := HostKey(Browser);
  ManifestPath := HostManifestPath(Browser);
  BackupName := 'Previous' + Browser + 'Host';
  if RegQueryStringValue(HKCU, Key, '', Registered) and
     (Normalized(Registered) = Normalized(ManifestPath)) then begin
    if RegQueryStringValue(HKCU, StateKey, BackupName, Previous) then begin
      if not RegWriteStringValue(HKCU, Key, '', Previous) then
        RaiseException(CustomMessage('RestoreNativeHostError'));
    end else begin
      RegDeleteValue(HKCU, Key, '');
      RegDeleteKeyIfEmpty(HKCU, Key);
    end;
  end;
  RegDeleteValue(HKCU, StateKey, BackupName);
  if LoadStringFromFile(ManifestPath, Contents) and
     (Contents = Utf8Encode(HostManifest)) then
    DeleteFile(ManifestPath);
end;

function ExplorerCommand: String;
begin
  Result := '"' + ExpandConstant('{#GuiExe}') + '" "%1"';
end;

function LegacyExplorerCommand: String;
begin
  Result := '"' + ExpandConstant('{#LegacyGuiExe}') + '" "%1"';
end;

procedure RegisterExplorer;
var Command, Existing, Owned, LabelText, LegacyIcon, LegacyMode: String;
begin
  Command := ExplorerCommand;
  LabelText := CustomMessage('ExplorerLabel');
  { Do not take over an existing user-defined menu. }
  if RegKeyExists(HKCU, ExplorerKey) then begin
    if not RegQueryStringValue(HKCU, ExplorerKey + '\command', '', Existing) then Exit;
    if RegQueryStringValue(HKCU, StateKey, 'ExplorerCommand', Owned) then begin
      if Existing <> Owned then Exit;
    end else begin
      { Only an installed WhereFrom with its exact old command can migrate without state. }
      if (PreviousInstallVersion = '') or (Existing <> LegacyExplorerCommand) or
         not RegQueryStringValue(HKCU, ExplorerKey, 'Icon', LegacyIcon) or
         (Normalized(LegacyIcon) <> Normalized(ExpandConstant('{#LegacyGuiExe}'))) or
         not RegQueryStringValue(HKCU, ExplorerKey, 'MultiSelectModel', LegacyMode) or
         (LegacyMode <> 'Single') then Exit;
    end;
  end;
  if not FileExists(ExpandConstant('{#GuiExe}')) then
    RaiseException(CustomMessage('MissingDesktopApp'));
  if not RegWriteStringValue(HKCU, StateKey, 'ExplorerCommand', Command) or
     not RegWriteStringValue(HKCU, StateKey, 'ExplorerLabel', LabelText) or
     not RegWriteStringValue(HKCU, ExplorerKey, '', LabelText) or
     not RegWriteStringValue(HKCU, ExplorerKey, 'Icon',
       ExpandConstant('{#GuiExe}')) or
     not RegWriteStringValue(HKCU, ExplorerKey, 'MultiSelectModel', 'Single') or
     not RegWriteStringValue(HKCU, ExplorerKey + '\command', '', Command) then
    RaiseException(CustomMessage('RegisterExplorerError'));
end;

procedure UnregisterExplorer;
var Owned, Existing, LabelText: String;
begin
  if not RegQueryStringValue(HKCU, StateKey, 'ExplorerCommand', Owned) then Exit;
  { Older installers always wrote the Chinese label without storing it. }
  if not RegQueryStringValue(HKCU, StateKey, 'ExplorerLabel', LabelText) then
    LabelText := '查看文件来源 (WhereFrom)';
  if RegQueryStringValue(HKCU, ExplorerKey + '\command', '', Existing) and
     (Existing = Owned) then begin
    RegDeleteValue(HKCU, ExplorerKey + '\command', '');
    RegDeleteKeyIfEmpty(HKCU, ExplorerKey + '\command');
    if RegQueryStringValue(HKCU, ExplorerKey, '', Existing) and
       (Existing = LabelText) then
      RegDeleteValue(HKCU, ExplorerKey, '');
    if RegQueryStringValue(HKCU, ExplorerKey, 'Icon', Existing) and
       (Existing = ExpandConstant('{#GuiExe}')) then
      RegDeleteValue(HKCU, ExplorerKey, 'Icon');
    if RegQueryStringValue(HKCU, ExplorerKey, 'MultiSelectModel', Existing) and
       (Existing = 'Single') then
      RegDeleteValue(HKCU, ExplorerKey, 'MultiSelectModel');
    RegDeleteKeyIfEmpty(HKCU, ExplorerKey);
  end;
  RegDeleteValue(HKCU, StateKey, 'ExplorerCommand');
  RegDeleteValue(HKCU, StateKey, 'ExplorerLabel');
end;
procedure InstallCliPath;
var Value, Entry, Root, Owned, Updated: String; Kind: LongWord;
begin
  Root := ExpandConstant('{app}');
  Entry := Root + '\CLI';
  Kind := PathKind;
  Value := '';
  if RegValueExists(HKCU, EnvKey, 'Path') and
     not RegQueryStringValue(HKCU, EnvKey, 'Path', Value) then
    RaiseException(CustomMessage('ReadPathError'));

  if RegQueryStringValue(HKCU, StateKey, 'AddedPath', Owned) and
     (Normalized(Owned) = Normalized(Root)) then begin
    if HasEntry(Value, Entry) then begin
      { The CLI entry already belongs to the user. Only remove our old root entry. }
      Updated := ReplacePathEntry(Value, Owned, '');
      if Updated <> Value then WritePath(Updated, Kind);
      RegDeleteValue(HKCU, StateKey, 'AddedPath');
      Exit;
    end;
    if HasEntry(Value, Owned) then
      Updated := ReplacePathEntry(Value, Owned, Entry)
    else if Value = '' then Updated := Entry
    else Updated := Value + ';' + Entry;
  end else begin
    { Ownership survives reinstall; a pre-existing entry is never claimed. }
    if HasEntry(Value, Entry) then Exit;
    if Value = '' then Updated := Entry
    else Updated := Value + ';' + Entry;
  end;
  if not RegWriteStringValue(HKCU, StateKey, 'AddedPath', Entry) then
    RaiseException(CustomMessage('RecordPathError'));
  WritePath(Updated, Kind);
end;

function IsLegacyCli(Path: String): Boolean;
var Version: String;
begin
  Result := GetVersionNumbersString(Path, Version) and
    ((Version = PreviousInstallVersion) or (Version = PreviousInstallVersion + '.0'));
#ifdef InstallerTest
  { The CLI-only test fixture reuses current binaries to exercise the prior Setup script. }
  if not Result and (PreviousInstallVersion = '0.1.1') then
    Result := GetSHA256OfFile(Path) = GetSHA256OfFile(ExpandConstant('{app}\CLI\wherefrom.exe'));
#endif
end;

procedure RemoveLegacyLayout;
var Cli, Shortcut, Target, WorkingDir, Arguments: String;
    Shell, Link: Variant;
begin
  if PreviousInstallVersion = '' then Exit;
  Cli := ExpandConstant('{app}\wherefrom.exe');
  if FileExists(Cli) then
    if IsLegacyCli(Cli) then
      if not DeleteFile(Cli) then
        Log('Could not remove the obsolete WhereFrom command from the installation root.');

  Shortcut := ExpandConstant('{app}\WhereFrom (Desktop App).lnk');
  if not FileExists(Shortcut) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(Shortcut);
    Target := Link.TargetPath;
    WorkingDir := Link.WorkingDirectory;
    Arguments := Link.Arguments;
    if (Normalized(Target) = Normalized(ExpandConstant('{#LegacyGuiExe}'))) and
       (Normalized(WorkingDir) = Normalized(ExpandConstant('{app}\GUI'))) and
       (Arguments = '') then
      if not DeleteFile(Shortcut) then
        Log('Could not remove the obsolete WhereFrom shortcut.');
  except
    { Leave the user's file untouched if it is not a readable WhereFrom shortcut. }
    Log('Could not establish ownership of the old WhereFrom shortcut.');
  end;
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step <> ssPostInstall then Exit;
  InstallCliPath;
  RegisterHost('chrome');
  RegisterHost('edge');
  RegisterExplorer;
  RemoveLegacyLayout;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Value, Entry: String; Kind: LongWord;
begin
  if Step <> usUninstall then Exit;
  UnregisterHost('chrome');
  UnregisterHost('edge');
  UnregisterExplorer;
  if RegQueryStringValue(HKCU, StateKey, 'AddedPath', Entry) then begin
    Kind := PathKind;
    if RegValueExists(HKCU, EnvKey, 'Path') then begin
      if not RegQueryStringValue(HKCU, EnvKey, 'Path', Value) then
        RaiseException(CustomMessage('ReadPathError'));
      WritePath(ReplacePathEntry(Value, Entry, ''), Kind);
    end;
  end;
  RegDeleteValue(HKCU, StateKey, 'AddedPath');
  RegDeleteKeyIfEmpty(HKCU, StateKey);
end;
