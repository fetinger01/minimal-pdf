; Minimal PDF installer, for Inno Setup 6 (6.3 or later recommended; 6.2 is the minimum).
;
; One installer per architecture. scripts\build.ps1 passes all of these:
;   ISCC /DArch=x64   /DAppVersion=1.0.0 /DAppVersionNumeric=1.0.0 installer\MinimalPdf.iss
;   ISCC /DArch=arm64 /DAppVersion=1.0.0 /DAppVersionNumeric=1.0.0 installer\MinimalPdf.iss
; Optional: /DPublishDir=<folder holding MinimalPdf.exe> /DOutputDir=<folder for the setup file>
;
; What it does:
;   - installs for the current user only, without admin rights, to %LOCALAPPDATA%\Programs\Minimal PDF
;   - adds a Start menu entry
;   - registers Minimal PDF under "Open with" for .pdf files in HKCU\Software\Classes and lists it in
;     Settings > Apps > Default apps; it never makes itself the default, which Windows leaves to the user
;   - opens Minimal PDF at the end, after a first install with --welcome, so the window shows how to make it the default
;   - downloads and runs Microsoft's .NET Desktop Runtime 10 installer when that runtime is missing;
;     Microsoft installs the runtime for all users, so Windows asks for administrator approval for that step
;   - uninstalls cleanly: files, shortcut and every registry entry it created, closing the installed copy
;     first if it is running; the runtime stays
;
; Silent install:   MinimalPdf-Setup-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
; Silent uninstall: "%LOCALAPPDATA%\Programs\Minimal PDF\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART

#if VER < EncodeVer(6, 2, 0)
  #error Inno Setup 6.2 or later is required.
#endif

#ifndef Arch
  #define Arch "x64"
#endif
#if Arch != "x64" && Arch != "arm64"
  #error Pass /DArch=x64 or /DArch=arm64.
#endif

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif
#ifndef AppVersionNumeric
  #define AppVersionNumeric "0.0.0"
#endif

#define RepoRoot SourcePath + ".."
#ifndef PublishDir
  #define PublishDir RepoRoot + "\dist\publish\" + Arch
#endif
#ifndef OutputDir
  #define OutputDir RepoRoot + "\dist\release"
#endif

; Inno Setup AppId. The x64 and Arm64 installers share it on purpose: installing the other
; architecture upgrades in place, so a PC never ends up with two entries, two shortcuts or two
; sets of Open-with keys. winget knows this installer by ProductCode {5361DD15-1105-41BF-8FE2-C65D8DE5349B}_is1.
; Never change it.
#define AppGuid "{{5361DD15-1105-41BF-8FE2-C65D8DE5349B}"

; Microsoft's permanent link to the newest .NET 10 Windows Desktop Runtime installer for this
; architecture. It follows the aka.ms scheme Microsoft's own dotnet-install.ps1 builds in
; Get-AkaMSDownloadLink, https://aka.ms/dotnet/<channel>/<product>-win-<arch><ext>
; (https://github.com/dotnet/install-scripts/blob/main/src/dotnet-install.ps1), and resolves to the
; latest 10.0.x file in the official release metadata,
; https://github.com/dotnet/core/blob/main/release-notes/10.0/releases.json, for example
; https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.10/windowsdesktop-runtime-10.0.10-win-x64.exe
; Switches /install /quiet /passive /norestart: https://learn.microsoft.com/dotnet/core/install/windows
#define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-" + Arch + ".exe"

; x64compatible (Inno Setup 6.3+) also lets the x64 build install on Arm64 Windows 11.
#if VER >= EncodeVer(6, 3, 0)
  #define X64Arch "x64compatible"
#else
  #define X64Arch "x64"
#endif
#if Arch == "arm64"
  #define ArchId "arm64"
#else
  #define ArchId X64Arch
#endif

[Setup]
AppId={#AppGuid}
AppName=Minimal PDF
AppVersion={#AppVersion}
AppVerName=Minimal PDF {#AppVersion}
AppPublisher=Federico Etinger
AppPublisherURL=https://minimalsoftware.org
AppSupportURL=https://github.com/fetinger01/minimal-pdf/issues
AppUpdatesURL=https://github.com/fetinger01/minimal-pdf/releases
AppCopyright=Copyright (c) 2026 Federico Etinger
VersionInfoVersion={#AppVersionNumeric}
VersionInfoTextVersion={#AppVersion}
VersionInfoProductName=Minimal PDF
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription=Minimal PDF Setup
VersionInfoCompany=Federico Etinger
VersionInfoCopyright=Copyright (c) 2026 Federico Etinger
PrivilegesRequired=lowest
DefaultDirName={autopf}\Minimal PDF
DisableDirPage=yes
AlwaysShowDirOnReadyPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed={#ArchId}
ArchitecturesInstallIn64BitMode={#ArchId}
MinVersion=10.0.19041
ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no
UninstallDisplayName=Minimal PDF
UninstallDisplayIcon={app}\MinimalPdf.exe
OutputDir={#OutputDir}
OutputBaseFilename=MinimalPdf-Setup-{#Arch}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
#if FileExists(RepoRoot + "\app.ico")
SetupIconFile={#RepoRoot}\app.ico
#endif

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishDir}\MinimalPdf.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "{#RepoRoot}\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; DestName: "THIRD-PARTY-NOTICES.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Minimal PDF"; Filename: "{app}\MinimalPdf.exe"; Comment: "PDF viewer where the window is the page"

[Registry]
; ProgId: how Minimal PDF opens a PDF, with its icon.
Root: HKCU; Subkey: "Software\Classes\MinimalSoftware.MinimalPDF"; ValueType: string; ValueName: ""; ValueData: "PDF Document"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\MinimalSoftware.MinimalPDF"; ValueType: string; ValueName: "FriendlyTypeName"; ValueData: "PDF Document"
Root: HKCU; Subkey: "Software\Classes\MinimalSoftware.MinimalPDF\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\MinimalPdf.exe,0"
Root: HKCU; Subkey: "Software\Classes\MinimalSoftware.MinimalPDF\shell\open"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "Minimal PDF"
Root: HKCU; Subkey: "Software\Classes\MinimalSoftware.MinimalPDF\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\MinimalPdf.exe"" ""%1"""
; Offer the ProgId in the Open with list for .pdf. The .pdf default itself is never touched. The two
; keys are removed again only when nothing else is left in them, the inner one first.
Root: HKCU; Subkey: "Software\Classes\.pdf"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: string; ValueName: "MinimalSoftware.MinimalPDF"; ValueData: ""; Flags: uninsdeletevalue uninsdeletekeyifempty
; The application entry used by "Choose another app". The Applications key above it goes too when
; nothing else is left in it.
Root: HKCU; Subkey: "Software\Classes\Applications"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\Applications\MinimalPdf.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "Minimal PDF"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\MinimalPdf.exe\SupportedTypes"; ValueType: string; ValueName: ".pdf"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\MinimalPdf.exe\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\MinimalPdf.exe"" ""%1"""
; Capabilities, so Minimal PDF appears in Settings > Apps > Default apps for the user to choose.
Root: HKCU; Subkey: "Software\MinimalSoftware"; Flags: uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\MinimalSoftware\MinimalPDF"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\MinimalSoftware\MinimalPDF\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Minimal PDF"
Root: HKCU; Subkey: "Software\MinimalSoftware\MinimalPDF\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "PDF viewer where the window is the page."
Root: HKCU; Subkey: "Software\MinimalSoftware\MinimalPDF\Capabilities\FileAssociations"; ValueType: string; ValueName: ".pdf"; ValueData: "MinimalSoftware.MinimalPDF"
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Minimal PDF"; ValueData: "Software\MinimalSoftware\MinimalPDF\Capabilities"; Flags: uninsdeletevalue

[Run]
; After a first install the window opens with a card that shows how to make Minimal PDF the default PDF
; viewer, which Windows leaves to the user. An update opens the window as it always opens.
Filename: "{app}\MinimalPdf.exe"; Parameters: "--welcome"; Description: "{cm:LaunchProgram,Minimal PDF}"; Flags: nowait postinstall skipifsilent; Check: RuntimeReady and FirstInstall
Filename: "{app}\MinimalPdf.exe"; Description: "{cm:LaunchProgram,Minimal PDF}"; Flags: nowait postinstall skipifsilent; Check: RuntimeReady and not FirstInstall

[Code]
const
  RuntimeName = 'Microsoft .NET Desktop Runtime 10 ({#Arch})';
  RuntimeUrl = '{#RuntimeUrl}';
  RuntimeFile = 'windowsdesktop-runtime-10-win-{#Arch}.exe';
  RuntimeHelpUrl = 'https://dotnet.microsoft.com/download/dotnet/10.0';

var
  DownloadPage: TDownloadWizardPage;
  RuntimeNeeded: Boolean;   // decided once, when Setup starts
  Fresh: Boolean;           // no Minimal PDF was installed when Setup started
  RuntimeHandled: Boolean;  // download and install already attempted

// ---- Detecting the runtime ------------------------------------------------------------

// The folder holding this architecture's .NET, found the way the .NET host finds it: the
// registered install location first, which lives in the 32-bit registry view
// (https://github.com/dotnet/designs/blob/main/accepted/2020/install-locations.md), then the
// default folder. On Arm64 Windows, x64 .NET lives in its own dotnet\x64 folder.
function DotNetRoot(): String;
var
  Location: String;
begin
  if RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\{#Arch}', 'InstallLocation', Location)
     and (Location <> '') then
    Result := RemoveBackslashUnlessRoot(Location)
  else if ('{#Arch}' = 'x64') and IsArm64 then
    Result := ExpandConstant('{commonpf64}\dotnet\x64')
  else
    Result := ExpandConstant('{commonpf64}\dotnet');
end;

// True when Parent holds a released, non-preview version folder whose name starts with Prefix.
function HasReleaseFolder(const Parent, Prefix: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Parent) + Prefix + '*', FindRec) then
  begin
    try
      repeat
        if ((FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and (Pos('-', FindRec.Name) = 0) then
          Result := True;
      until Result or not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function DesktopRuntimeInstalled(): Boolean;
var
  Root: String;
begin
  Root := DotNetRoot();
  Result := HasReleaseFolder(Root + '\shared\Microsoft.WindowsDesktop.App', '10.') and
            HasReleaseFolder(Root + '\shared\Microsoft.NETCore.App', '10.');
end;

// Check function for the "Launch Minimal PDF" box on the last page.
function RuntimeReady(): Boolean;
begin
  Result := DesktopRuntimeInstalled();
end;

// Check function for the two "Launch Minimal PDF" entries: a first install opens the window with
// its card about the default PDF viewer, an update does not. Setup's own uninstall entry, written
// under the AppId for the current user, tells the two apart.
function FirstInstall(): Boolean;
begin
  Result := Fresh;
end;

// ---- Installing the runtime -----------------------------------------------------------

procedure WarnRuntimeMissing(const Reason: String);
begin
  Log('.NET Desktop Runtime not installed: ' + Reason);
  SuppressibleMsgBox(Reason + #13#10#13#10 +
    'Minimal PDF will be installed, but it will not start until the ' + RuntimeName +
    ' is installed. Get it from ' + RuntimeHelpUrl + ', or run this setup again.',
    mbInformation, MB_OK, IDOK);
end;

// 1602 and 1223 mean the user cancelled or declined the Windows permission prompt; the two
// negative values are the same results as HRESULTs, which the runtime's installer may return.
function IsCancelCode(Code: Integer): Boolean;
begin
  Result := (Code = 1602) or (Code = 1223) or (Code = -2147023294) or (Code = -2147023673);
end;

procedure RunRuntimeInstaller();
var
  Installer, Params: String;
  Code: Integer;
begin
  Installer := ExpandConstant('{tmp}\' + RuntimeFile);
  if WizardSilent then
    Params := '/install /quiet /norestart'
  else
    Params := '/install /passive /norestart';
  Log('Running ' + Installer + ' ' + Params);
  // The runtime installs for all users, so its own installer asks Windows for permission.
  // Windows shows Microsoft Corporation as the verified publisher on that prompt.
  if not ShellExec('', Installer, Params, '', SW_SHOW, ewWaitUntilTerminated, Code) then
    WarnRuntimeMissing('The runtime installer could not start: ' + SysErrorMessage(Code))
  else if IsCancelCode(Code) then
    WarnRuntimeMissing('The runtime installation was cancelled.')
  else if (Code <> 0) and (Code <> 3010) and (Code <> 1641) then
    WarnRuntimeMissing(Format('The runtime installer stopped with exit code %d.', [Code]))
  else if not DesktopRuntimeInstalled() then
    WarnRuntimeMissing('The runtime installer finished, but the runtime was not found afterwards.')
  else
    Log('.NET Desktop Runtime installed, exit code ' + IntToStr(Code));
end;

// ---- Setup events ---------------------------------------------------------------------

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

function InitializeSetup(): Boolean;
begin
  Fresh := not RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{5361DD15-1105-41BF-8FE2-C65D8DE5349B}_is1');
  if Fresh then
    Log('No earlier install found: the window opens with --welcome')
  else
    Log('An earlier install was found: this is an update');
  RuntimeNeeded := not DesktopRuntimeInstalled();
  if RuntimeNeeded then
    Log(RuntimeName + ' not found in ' + DotNetRoot() + '; it will be downloaded from ' + RuntimeUrl)
  else
    Log(RuntimeName + ' found in ' + DotNetRoot());
  Result := True;
end;

procedure InitializeWizard();
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), @OnDownloadProgress);
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo;
  if RuntimeNeeded then
    Result := Result + NewLine + NewLine + 'Also needed, downloaded from Microsoft:' + NewLine + Space + RuntimeName;
end;

// Interactive installs: after Install is pressed, download the runtime with a progress bar and
// run its installer from the same page.
function NextButtonClick(CurPageID: Integer): Boolean;
var
  Downloaded: Boolean;
begin
  Result := True;
  if (CurPageID <> wpReady) or (not RuntimeNeeded) or RuntimeHandled or WizardSilent then
    Exit;
  RuntimeHandled := True;
  Downloaded := False;
  DownloadPage.Clear;
  DownloadPage.Add(RuntimeUrl, RuntimeFile, '');
  DownloadPage.AbortButton.Visible := True;
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      Downloaded := True;
    except
      if DownloadPage.AbortedByUser then
      begin
        // Stopped on purpose: back to the Ready page with nothing installed. Install starts over.
        Log('The runtime download was stopped by the user.');
        RuntimeHandled := False;
        Result := False;
      end
      else
        WarnRuntimeMissing('The runtime was not downloaded: ' + GetExceptionMessage);
    end;
    if Downloaded then
    begin
      DownloadPage.AbortButton.Visible := False;
      DownloadPage.SetText('Installing the ' + RuntimeName + '...', 'Windows may ask for permission to install it.');
      DownloadPage.ProgressBar.Style := npbstMarquee;
      RunRuntimeInstaller();
    end;
  finally
    DownloadPage.Hide;
  end;
end;

// Silent installs, and any install that skipped the page above: download and install here.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if (not RuntimeNeeded) or RuntimeHandled then
    Exit;
  RuntimeHandled := True;
  try
    DownloadTemporaryFile(RuntimeUrl, RuntimeFile, '', @OnDownloadProgress);
  except
    WarnRuntimeMissing('Setup could not download the runtime: ' + GetExceptionMessage);
    Exit;
  end;
  RunRuntimeInstaller();
end;

// ---- Uninstalling ---------------------------------------------------------------------

// True while the installed MinimalPdf.exe is running: Windows then refuses to open it for writing.
function ViewerRunning(): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  if not FileExists(ExpandConstant('{app}\MinimalPdf.exe')) then
    Exit;
  try
    Stream := TFileStream.Create(ExpandConstant('{app}\MinimalPdf.exe'), fmOpenReadWrite or fmShareExclusive);
    Stream.Free;
  except
    Result := True;
  end;
end;

// Ends the processes of the installed copy, and only of that copy: a portable MinimalPdf.exe in
// another folder is left alone. The viewer holds nothing unsaved. Backslash and apostrophe are the
// escape and quote characters of the query language, so both are escaped in the path.
procedure CloseViewers();
var
  Path: String;
  Locator, Services, Processes, Process: Variant;
  I: Integer;
begin
  Path := ExpandConstant('{app}\MinimalPdf.exe');
  StringChangeEx(Path, '\', '\\', True);
  StringChangeEx(Path, '''', '\''', True);
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Services := Locator.ConnectServer('.', 'root\CIMV2');
    Processes := Services.ExecQuery('SELECT * FROM Win32_Process WHERE ExecutablePath = ''' + Path + '''');
    for I := 0 to Processes.Count - 1 do
    begin
      // One at a time: a window the user closed in the meantime must not keep the others from being ended.
      try
        Process := Processes.ItemIndex(I);
        Process.Terminate(0);
      except
        Log('A Minimal PDF process could not be ended: ' + GetExceptionMessage);
      end;
    end;
  except
    Log('Minimal PDF could not be closed: ' + GetExceptionMessage);
  end;
end;

// Windows cannot delete a program that is running, and the uninstaller would leave MinimalPdf.exe
// behind and still report success. Every exception is caught above: one raised here would stop the
// uninstall.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Tries: Integer;
begin
  if (CurUninstallStep <> usUninstall) or not ViewerRunning() then
    Exit;
  CloseViewers();
  Tries := 0;
  while ViewerRunning() and (Tries < 30) do
  begin
    Sleep(100);
    Tries := Tries + 1;
  end;
end;
