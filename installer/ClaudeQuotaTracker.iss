#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\out\publish-fd"
#endif

[Setup]
AppId={{8F6C6E49-9B83-4C5E-A28D-3D5C9B6F4A1E}
AppName=Claude Quota Tracker
AppVersion={#MyAppVersion}
AppPublisher=ClaudeQuotaTracker
DefaultDirName={localappdata}\Programs\ClaudeQuotaTracker
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
SetupIconFile=..\src\ClaudeQuotaTracker\Assets\app.ico
UninstallDisplayIcon={app}\ClaudeQuotaTracker.exe
OutputDir=..\out\installer
OutputBaseFilename=ClaudeQuotaTracker-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\ClaudeQuotaTracker.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Claude Quota Tracker"; Filename: "{app}\ClaudeQuotaTracker.exe"
Name: "{autodesktop}\Claude Quota Tracker"; Filename: "{app}\ClaudeQuotaTracker.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ClaudeQuotaTracker.exe"; Description: "{cm:LaunchProgram,Claude Quota Tracker}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM ClaudeQuotaTracker.exe"; Flags: runhidden; RunOnceId: "StopClaudeQuotaTracker"

[Code]
const
  DotNet8DesktopUrl = 'https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe';
  DotNet8InstallerName = 'windowsdesktop-runtime-8-win-x64.exe';

var
  DownloadPage: TDownloadWizardPage;

function IsDotNet8DesktopInstalled(): Boolean;
var
  FindRec: TFindRec;
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;

  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\8.*'), FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Exit;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;

  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Pos('8.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax <> 0 then
    Log(Format('Downloading %s: %d of %d bytes', [FileName, Progress, ProgressMax]));
  Result := True;
end;

procedure InitializeWizard();
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), @OnDownloadProgress);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;

  if (CurPageID = wpReady) and (not IsDotNet8DesktopInstalled()) then
  begin
    DownloadPage.Clear;
    DownloadPage.Add(DotNet8DesktopUrl, DotNet8InstallerName, '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
      except
        if DownloadPage.AbortedByUser then
          Log('Download aborted by user.')
        else
          SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbError, MB_OK, IDOK);
        Result := False;
      end;
    finally
      DownloadPage.Hide;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  RuntimeInstaller: String;
  ResultCode: Integer;
begin
  Result := '';

  // Stop any running instance so ClaudeQuotaTracker.exe can be overwritten cleanly.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ClaudeQuotaTracker.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

  if not IsDotNet8DesktopInstalled() then
  begin
    RuntimeInstaller := ExpandConstant('{tmp}\') + DotNet8InstallerName;
    if FileExists(RuntimeInstaller) then
    begin
      if not ShellExec('', RuntimeInstaller, '/install /quiet /norestart', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
      begin
        Result := 'Failed to launch the .NET 8 Desktop Runtime installer.';
        Exit;
      end;

      if ResultCode = 3010 then
        NeedsRestart := True
      else if ResultCode <> 0 then
      begin
        Result := Format('The .NET 8 Desktop Runtime installer exited with code %d.', [ResultCode]);
        Exit;
      end;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ClaudeQuotaTracker');
end;
