; Instalador do Karaokê Pro, para o Inno Setup 7. Quem o monta é gerar.ps1, que passa:
;   Versao      versão do programa, como 1.0.0
;   Programa    pasta do programa publicado, com a lista arquivos.txt
;   Saida       onde fica o instalador pronto
;   WebView2    instalador do WebView2, para os computadores que ainda não o têm (opcional)
;   Bits        x86 abre até num Windows de 32 bits, para poder explicar que ele não serve

#ifndef Bits
  #define Bits "x86"
#endif
#define Nome "Karaokê Pro"
#define Exe "KaraokePro.exe"
#define Id "{6E260819-D7BE-4399-9CB3-395C1F37773C}"

[Setup]
AppId={{#Id}
AppName={#Nome}
AppVersion={#Versao}
AppVerName={#Nome} {#Versao}
AppPublisher={#Nome}
VersionInfoVersion={#Versao}
OutputDir={#Saida}
OutputBaseFilename=KaraokePro-Instalador-{#Versao}

; O .NET 10 pede o Windows 10 de agosto de 2016 em diante.
MinVersion=10.0.14393
SetupArchitecture={#Bits}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
SetupMutex=KaraokeProInstalador,Global\KaraokeProInstalador

DefaultDirName={autopf}\Karaoke Pro
DirExistsWarning=no
DisableWelcomePage=no
DisableProgramGroupPage=yes
DisableReadyPage=yes
; Quem fecha e reabre o karaokê é este roteiro. O Windows só entra em cena se ele não responder, e à força: não há
; nada por salvar.
CloseApplications=force
RestartApplications=no
SetupLogging=yes

Compression=lzma2/ultra64
SolidCompression=yes
LZMANumBlockThreads=2

SetupIconFile=..\src\KaraokePro.Desktop\karaokepro.ico
UninstallDisplayName={#Nome}
UninstallDisplayIcon={app}\{#Exe}
WizardStyle=modern dark hidebevels
WizardBackColor=#141013
WizardBackImageFile=arte\muro-*.png
WizardImageFile=arte\cartaz-*.png
WizardSmallImageFile=arte\selo-*.png

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Messages]
SetupWindowTitle=%1
UninstallAppFullTitle=%1
WindowsVersionNotSupported=O Karaokê Pro precisa do Windows 10 ou 11 de 64 bits, e o deste computador é outro.
WinVersionTooLowError=O Karaokê Pro precisa do Windows 10 ou 11 atualizado. O deste computador é mais antigo.
ExitSetupMessage=O Karaokê Pro ainda não foi instalado. Sair mesmo assim?
ButtonNext=&Continuar
ButtonBack=&Voltar
ButtonFinish=&Pronto
ClickNext=
WelcomeLabel1=Vamos montar o palco
WelcomeLabel2=O Karaokê Pro toca as músicas, mostra a letra na televisão, ouve quem canta e dá a nota. O tablet e o celular viram o controle.%n%nTudo de que ele precisa está neste instalador.
WizardSelectDir=Onde instalar
SelectDirDesc=A pasta sugerida serve para quase todo mundo.
SelectDirLabel3=As músicas e os dados da festa ficam em outro lugar.
SelectDirBrowseLabel=O programa vai ficar nesta pasta. Para mudar, clique em Procurar.
DiskSpaceMBLabel=O programa ocupa [mb] MB.
WizardSelectTasks=Como abrir
SelectTasksDesc=Dá para mudar depois.
SelectTasksLabel2=O Karaokê Pro sempre aparece no menu Iniciar. Quer mais algum jeito de abrir?
PreparingDesc=Fechando o karaokê antes de trocar os arquivos.
ApplicationsFound=O karaokê ainda está aberto. Deixe o instalador fechar para poder trocar os arquivos.
CloseApplications=&Fechar para mim
DontCloseApplications=&Não fechar
InstallingLabel=Copiando o programa para este computador.
StatusClosingApplications=Fechando o karaokê...
StatusCreateDirs=Criando as pastas...
StatusExtractFiles=Copiando os arquivos...
StatusRunProgram=Terminando...
FinishedHeadingLabel=Pronto para a festa
FinishedLabelNoIcons=O Karaokê Pro está instalado.
FinishedLabel=O Karaokê Pro está instalado. Na primeira vez, um roteiro ajuda a ligar o som, os microfones, a televisão e o tablet.
ClickFinish=
ConfirmUninstall=Desinstalar o %1 deste computador?
WizardUninstalling=Desmontando o palco
UninstallStatusLabel=Tirando o %1 deste computador.
UninstalledAll=O %1 foi desinstalado.
UninstalledMost=O %1 foi desinstalado, mas alguns arquivos estavam em uso e ficaram na pasta. Depois de reiniciar o computador, ela pode ser apagada.

[Tasks]
; Só na primeira vez: numa atualização, vale o que a pessoa já escolheu.
Name: atalho; Description: "Atalho na área de trabalho"; Check: IsFirstTime
Name: iniciar; Description: "Abrir junto com o Windows, para o computador que fica pronto para a festa"; Flags: unchecked; Check: IsFirstTime

[Files]
Source: "{#Programa}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
#ifdef WebView2
Source: "{#WebView2}"; DestDir: "{tmp}"; DestName: "webview2.exe"; Flags: deleteafterinstall; Check: IsBrowserMissing
#endif

[Icons]
Name: "{autoprograms}\{#Nome}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#Nome}"; Filename: "{app}\{#Exe}"; Tasks: atalho

[Run]
; Se alguém respondeu "não" à pergunta do firewall do Windows, ficou uma regra que bloqueia o programa.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=all program=""{app}\{#Exe}"""; Flags: runhidden; StatusMsg: "Deixando o tablet e o celular entrarem..."
; Vale em qualquer perfil, porque muito Wi-Fi de casa está marcado como público, mas só para aparelhos da mesma rede.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""{#Nome}"" description=""Deixa os tablets e celulares da mesma rede controlarem o karaokê."" dir=in action=allow profile=any remoteip=localsubnet program=""{app}\{#Exe}"""; Flags: runhidden; StatusMsg: "Deixando o tablet e o celular entrarem..."
#ifdef WebView2
Filename: "{tmp}\webview2.exe"; Parameters: "/silent /install"; Check: IsBrowserMissing; StatusMsg: "Instalando um componente do Windows (WebView2)..."
#endif
Filename: "{app}\{#Exe}"; Parameters: "--iniciar-com-windows"; Flags: runasoriginaluser; Tasks: iniciar
Filename: "{app}\{#Exe}"; Description: "Abrir o Karaokê Pro agora"; Flags: postinstall nowait skipifsilent
Filename: "{app}\{#Exe}"; Parameters: "--bandeja"; Flags: nowait runasoriginaluser skipifnotsilent; Check: WasRunning

[UninstallRun]
Filename: "{app}\{#Exe}"; Parameters: "--encerrar"; RunOnceId: "encerrar"
; O que não respondeu, ou o que outra conta deste computador deixou aberto.
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im {#Exe}"; Flags: runhidden; RunOnceId: "fechar"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=all program=""{app}\{#Exe}"""; Flags: runhidden; RunOnceId: "firewall"

[Code]
var
  Installed: String;         { a versão que já está no computador, ou nada }
  Running: Boolean;          { o karaokê estava aberto e este instalador o fechou }
  OldFiles: TArrayOfString;  { o que a versão anterior tinha instalado }
  EraseData: Boolean;        { na desinstalação, a pessoa quis apagar também os dados }

function IsFirstTime: Boolean;
begin
  Result := Installed = '';
end;

function WasRunning: Boolean;
begin
  Result := Running;
end;

{ O WebView2 já vem no Windows 11 e em quase todo Windows 10. }
function IsBrowserMissing: Boolean;
var
  Version: String;
begin
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) then
    RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version);
  Result := (Version = '') or (Version = '0.0.0.0');
end;

function InitializeSetup: Boolean;
var
  Old, New: Int64;
begin
  RegQueryStringValue(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Id}_is1', 'DisplayVersion', Installed);
  Result := not StrToVersion(Installed, Old) or not StrToVersion('{#Versao}', New) or (ComparePackedVersion(New, Old) >= 0);
  if not Result then
    SuppressibleMsgBox('Este computador já tem uma versão mais nova do Karaokê Pro, a ' + Installed + '. Este instalador é da ' + '{#Versao}' + ', e nada foi mudado.', mbInformation, MB_OK, IDOK);
end;

{ Título de cartaz, com respiro até o texto. }
procedure Announce(Title, Text: TNewStaticText);
begin
  Title.Font.Size := 18;
  WizardForm.AdjustLabelHeight(Title);
  Text.Top := Title.Top + Title.Height + ScaleY(12);
end;

procedure InitializeWizard;
begin
  if Installed = '{#Versao}' then
  begin
    WizardForm.WelcomeLabel1.Caption := 'Instalar de novo';
    WizardForm.WelcomeLabel2.Caption := 'A versão {#Versao} já está neste computador. Instalar de novo conserta o programa se faltar algum arquivo.' + #13#10#13#10 +
      'As músicas, as pessoas, os recordes e os ajustes continuam como estão.';
  end
  else if not IsFirstTime then
  begin
    WizardForm.WelcomeLabel1.Caption := 'Atualizar para a versão {#Versao}';
    WizardForm.WelcomeLabel2.Caption := 'Este computador tem a ' + Installed + '. As músicas, as pessoas, os recordes e os ajustes continuam como estão.' + #13#10#13#10 +
      'Se o karaokê estiver aberto, ele fecha durante a troca. Melhor esperar a música acabar.';
  end;
  Announce(WizardForm.WelcomeLabel1, WizardForm.WelcomeLabel2);
  Announce(WizardForm.FinishedHeadingLabel, WizardForm.FinishedLabel);
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Text: String;
begin
  if (CurPageID = wpSelectTasks) or ((CurPageID = wpWelcome) and (Installed = '{#Versao}')) then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall)
  else if (CurPageID = wpWelcome) and not IsFirstTime then
    WizardForm.NextButton.Caption := '&Atualizar'
  else if CurPageID = wpFinished then
  begin
    if IsFirstTime then
      Text := Trim(WizardForm.FinishedLabel.Caption)
    else
      Text := 'O Karaokê Pro {#Versao} está instalado, com tudo o que você já tinha.';
    if IsBrowserMissing then
      Text := Text + #13#10#13#10 +
        'Faltou um componente do Windows, o WebView2, que vem da internet. Sem ele o painel abre no navegador e a tela da televisão não abre sozinha. Com a internet ligada, rode este instalador de novo.';
    WizardForm.FinishedLabel.Caption := Text;
    WizardForm.AdjustLabelHeight(WizardForm.FinishedLabel);
    WizardForm.RunList.Top := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(16);
  end;
end;

{ Misturado com arquivos dos outros, o programa não poderia ser atualizado nem desinstalado com segurança. }
function IsFreeOrOurs(const Folder: String): Boolean;
var
  Found: TFindRec;
begin
  Result := True;
  if not FileExists(AddBackslash(Folder) + '{#Exe}') and FindFirst(AddBackslash(Folder) + '*', Found) then
  try
    repeat
      Result := (Found.Name = '.') or (Found.Name = '..');
    until not Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := (CurPageID <> wpSelectDir) or IsFreeOrOurs(WizardDirValue);
  if not Result then
    SuppressibleMsgBox('Esta pasta já tem outros arquivos. Escolha uma pasta vazia, ou escreva o nome de uma que ainda não existe.', mbError, MB_OK, IDOK);
end;

{ O programa responde que fechou um instante antes de o Windows soltar o arquivo dele. }
procedure WaitUntilFree(const FileName: String);
var
  I: Integer;
begin
  for I := 1 to 50 do
  begin
    try
      TFileStream.Create(FileName, fmOpenReadWrite or fmShareExclusive).Free;
      exit;
    except
      Sleep(100);
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Target: String;
  Code: Integer;
begin
  Target := ExpandConstant('{app}\{#Exe}');
  LoadStringsFromFile(ExpandConstant('{app}\arquivos.txt'), OldFiles);
  if not FileExists(Target) then
    exit;
  Running := ExecAsOriginalUser(Target, '--encerrar', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code) and (Code = 0);
  if Running then
    WaitUntilFree(Target);
end;

{ O que só existia na versão anterior não pode ficar: as telas dela, por exemplo, se acumulariam a cada troca. }
procedure RemoveOldFiles;
var
  Names: TArrayOfString;
  Current: TStringList;
  I: Integer;
begin
  if not LoadStringsFromFile(ExpandConstant('{app}\arquivos.txt'), Names) then
    exit;
  Current := TStringList.Create;
  try
    for I := 0 to GetArrayLength(Names) - 1 do
      Current.Add(Uppercase(Names[I]));
    Current.Sorted := True;
    for I := 0 to GetArrayLength(OldFiles) - 1 do
      if (OldFiles[I] <> '') and (Pos('..', OldFiles[I]) = 0) and (Current.IndexOf(Uppercase(OldFiles[I])) < 0) then
      begin
        Log('Só da versão anterior: ' + OldFiles[I]);
        DeleteFile(ExpandConstant('{app}\') + OldFiles[I]);
        RemoveDir(ExtractFileDir(ExpandConstant('{app}\') + OldFiles[I]));
      end;
  finally
    Current.Free;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    RemoveOldFiles;
end;

{ O início com o Windows é de cada pessoa que usa o computador, e pode ter sido ligado pelo painel. }
procedure StopStartingWithWindows;
var
  Users: TArrayOfString;
  Key, Command: String;
  I: Integer;
begin
  RegGetSubkeyNames(HKEY_USERS, '', Users);
  for I := 0 to GetArrayLength(Users) - 1 do
  begin
    Key := Users[I] + '\Software\Microsoft\Windows\CurrentVersion\Run';
    if RegQueryStringValue(HKEY_USERS, Key, 'KaraokePro', Command) and (Pos(Uppercase(ExpandConstant('{app}\')), Uppercase(Command)) > 0) then
      RegDeleteValue(HKEY_USERS, Key, 'KaraokePro');
  end;
end;

{ Só apaga quando alguém escolhe apagar. Em silêncio, é preciso pedir com /APAGARDADOS=sim. }
function WantsToErase: Boolean;
begin
  if ExpandConstant('{param:apagardados|não}') = 'sim' then
    Result := True
  else
    Result := SuppressibleTaskDialogMsgBox(
      'Guardar os dados da festa?',
      'São as pessoas, o histórico, os recordes e os ajustes. As músicas são suas e ficam onde estão nos dois casos.',
      mbConfirmation, MB_YESNO, ['&Guardar' + #13#10 + 'Se o Karaokê Pro voltar um dia, tudo volta junto.', '&Apagar' + #13#10 + 'Não dá para desfazer.'],
      0, IDYES) = IDNO;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
  I: Integer;
begin
  Data := ExpandConstant('{localappdata}\KaraokePro');
  if CurUninstallStep = usUninstall then
  begin
    StopStartingWithWindows;
    EraseData := DirExists(Data) and WantsToErase;
  end
  else if (CurUninstallStep = usPostUninstall) and EraseData then
    { O navegador interno ainda pode levar uns segundos para soltar a pasta dele. }
    for I := 1 to 20 do
    begin
      if DelTree(Data, True, True, True) then
        exit;
      Sleep(500);
    end;
end;
