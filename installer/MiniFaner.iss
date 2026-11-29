#define MyAppName "MiniFaner"
#define MyAppPublisher "MiniFaner"
#ifndef MyAppVersion
  #error MyAppVersion is not defined: pass /DMyAppVersion=<version> to ISCC, as build\publish.ps1 does
#endif

[Setup]
AppId={{0F8C6B2E-7A51-4C0D-9F3B-6D2A8E1C4B77}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\MiniFaner
DefaultGroupName=MiniFaner
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=MiniFanerSetup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
UninstallDisplayIcon={app}\MiniFaner.exe
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#MyAppVersion}
VersionInfoDescription=MiniFaner installer
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}

[Languages]
#if FileExists(AddBackslash(CompilerPath) + 'Languages\Russian.isl')
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.AdditionalTasks=Драйвер контроллера
english.AdditionalTasks=Fan controller driver
russian.PawnIoTask=Установить PawnIO 2.2.0, если его ещё нет (без драйвера служба не видит контроллер вентилятора)
english.PawnIoTask=Install PawnIO 2.2.0 if it is not present yet (without the driver the service cannot reach the fan controller)
russian.PawnIoPrompt=Драйвер PawnIO не установлен. Установить его сейчас?%n%nСлужба скачает закреплённый PawnIO 2.2.0, проверит размер и SHA-256 и поставит его скрыто; может потребоваться перезагрузка. Без драйвера служба не увидит контроллер вентилятора.
english.PawnIoPrompt=The PawnIO driver is not installed. Install it now?%n%nThe service downloads the pinned PawnIO 2.2.0, verifies its size and SHA-256 and installs it silently; a reboot may be required. Without the driver the service cannot reach the fan controller.
russian.PawnIoRequired=PawnIO не установлен, и согласие на его установку не дано.%n%nВернитесь на шаг «Дополнительные задачи», отметьте установку PawnIO и повторите установку.
english.PawnIoRequired=PawnIO is not installed and consent to install it was not given.%n%nReturn to the "Additional tasks" page, select the PawnIO installation and start the installation again.
russian.InstallingService=Установка и запуск службы MiniFaner…
english.InstallingService=Installing and starting the MiniFaner service…
russian.RemovingService=Остановка и удаление службы MiniFaner…
english.RemovingService=Stopping and removing the MiniFaner service…
russian.UninstallShortcut=Удаление MiniFaner
english.UninstallShortcut=Uninstall MiniFaner
russian.ServiceMissing=Служба MiniFanerSvc не зарегистрирована после установки.%n%nЗапустите %1\MiniFanerSvc.exe --install --target "%1" от имени администратора и посмотрите журнал logs\service.log.
english.ServiceMissing=The MiniFanerSvc service is not registered after installation.%n%nRun %1\MiniFanerSvc.exe --install --target "%1" as administrator and check logs\service.log.
russian.RemoveDataQuestion=Удалить настройки и журналы MiniFaner?%n%nПри удалении службы каталог %1 остаётся на диске. Если нажать «Да», он будет удалён целиком: config.json, profiles, models, logs, diagnostics и калибровка. Восстановить эти данные не получится.%n%nНажмите «Нет», чтобы сохранить настройки.
english.RemoveDataQuestion=Remove the MiniFaner settings and logs?%n%nWhen the service and files are removed, the folder %1 stays on disk. Choosing "Yes" deletes it entirely: config.json, profiles, models, logs, diagnostics and calibration. That data cannot be restored.%n%nChoose "No" to keep the settings.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce
Name: "pawnio"; Description: "{cm:PawnIoTask}"; GroupDescription: "{cm:AdditionalTasks}"; Flags: unchecked

[Files]
Source: "..\dist\MiniFaner\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\MiniFaner\MiniFaner"; Filename: "{app}\MiniFaner.exe"; WorkingDir: "{app}"; Comment: "{#MyAppName}"
Name: "{autoprograms}\MiniFaner\{cm:UninstallShortcut}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\MiniFaner"; Filename: "{app}\MiniFaner.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\MiniFanerSvc.exe"; Parameters: "{code:ServiceInstallParameters}"; StatusMsg: "{cm:InstallingService}"; Flags: runhidden waituntilterminated
Filename: "{app}\MiniFaner.exe"; Description: "{cm:LaunchProgram,MiniFaner}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM MiniFaner.exe /F"; Flags: runhidden waituntilterminated; RunOnceId: "StopUi"
Filename: "{app}\MiniFanerSvc.exe"; Parameters: "--uninstall"; StatusMsg: "{cm:RemovingService}"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveService"

[Code]
const
  ServiceKey = 'SYSTEM\CurrentControlSet\Services\MiniFanerSvc';
  PawnIoDriverKey = 'SYSTEM\CurrentControlSet\Services\PawnIO';
  ServiceName = 'MiniFanerSvc';
  DataFolder = '{commonappdata}\MiniFaner';

var
  PawnIoAccepted: Boolean;

function ServiceInstallParameters(Param: String): String;
begin
  Result := '--install --target "' + ExpandConstant('{app}') + '"';
  if PawnIoAccepted then
    Result := Result + ' --accept-pawnio';
end;

function PawnIoInstalled: Boolean;
begin
  Result := RegKeyExists(HKLM64, PawnIoDriverKey) or RegKeyExists(HKLM32, PawnIoDriverKey);
end;

procedure SplitCommandLine(const CommandLine: String; var Executable, Arguments: String);
var
  Gap, Quote: Integer;
begin
  Executable := '';
  Arguments := '';
  if Trim(CommandLine) = '' then
    Exit;
  if CommandLine[1] = '"' then
  begin
    Quote := Pos('"', Copy(CommandLine, 2, Length(CommandLine) - 1));
    if Quote > 0 then
    begin
      Executable := Copy(CommandLine, 2, Quote - 1);
      Arguments := Trim(Copy(CommandLine, Quote + 2, Length(CommandLine)));
      Exit;
    end;
  end;
  Gap := Pos(' ', CommandLine);
  if Gap > 0 then
  begin
    Executable := Copy(CommandLine, 1, Gap - 1);
    Arguments := Trim(Copy(CommandLine, Gap + 1, Length(CommandLine)));
  end
  else
    Executable := CommandLine;
end;

function CommandLineHas(const Value: String): Boolean;
var
  Index: Integer;
begin
  Result := False;
  for Index := 1 to ParamCount do
    if CompareText(ParamStr(Index), Value) = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

procedure StopRunningUi;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM MiniFaner.exe /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure RemoveExistingService;
var
  ImagePath, Executable, Arguments: String;
  Code: Integer;
begin
  if not RegQueryStringValue(HKLM64, ServiceKey, 'ImagePath', ImagePath) then
    Exit;
  SplitCommandLine(ImagePath, Executable, Arguments);
  if (Executable <> '') and FileExists(Executable) then
  begin
    Exec(Executable, '--uninstall', ExtractFileDir(Executable), SW_HIDE, ewWaitUntilTerminated, Code);
    Exit;
  end;
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop ' + ServiceName, '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
  Exec(ExpandConstant('{sys}\sc.exe'), 'delete ' + ServiceName, '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  NeedsRestart := False;
  PawnIoAccepted := WizardIsTaskSelected('pawnio');
  if (not PawnIoInstalled) and (not PawnIoAccepted) then
  begin
    if WizardSilent then
    begin
      Result := CustomMessage('PawnIoRequired');
      Exit;
    end;
    if MsgBox(CustomMessage('PawnIoPrompt'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      PawnIoAccepted := True
    else
    begin
      Result := CustomMessage('PawnIoRequired');
      Exit;
    end;
  end;
  StopRunningUi();
  RemoveExistingService();
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  AppFolder: String;
begin
  if CurStep <> ssDone then
    Exit;
  if RegKeyExists(HKLM64, ServiceKey) then
    Exit;
  AppFolder := ExpandConstant('{app}');
  MsgBox(FmtMessage(CustomMessage('ServiceMissing'), [AppFolder]), mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RemoveData: Boolean;
  DataPath: String;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  DataPath := ExpandConstant(DataFolder);
  RemoveData := CommandLineHas('/REMOVEDATA');
  if (not RemoveData) and (not CommandLineHas('/SILENT')) and (not CommandLineHas('/VERYSILENT')) then
    RemoveData := MsgBox(FmtMessage(CustomMessage('RemoveDataQuestion'), [DataPath]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  if RemoveData and DirExists(DataPath) then
    DelTree(DataPath, True, True, True);
end;
