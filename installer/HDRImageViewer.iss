#ifndef PayloadDir
  #error PayloadDir must point to the prepared signed package and dependencies
#endif
#ifndef OutputDir
  #error OutputDir must be specified
#endif
#ifndef AppVersion
  #error AppVersion must be specified
#endif
#ifndef BuildTag
  #error BuildTag must be specified
#endif

[Setup]
AppId={{A2BEE9F0-A0CE-4BD5-8AC6-2B9201B4F300}
AppName=HDR Image Viewer 测试版
AppVersion={#AppVersion}
AppPublisher=HDR Image Viewer Community
CreateAppDir=no
Uninstallable=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=HDRImageViewer-Setup-x64-{#AppVersion}-test-{#BuildTag}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "zh_CN"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupAppTitle=安装程序
SetupWindowTitle=安装 - %1
WelcomeLabel1=欢迎安装 [name]
WelcomeLabel2=此向导将为当前 Windows 用户安装 [name/ver]。%n%n安装前请关闭正在运行的该应用。
ClickNext=单击“下一步”继续，或单击“取消”退出。
ButtonBack=< 上一步(&B)
ButtonNext=下一步(&N) >
ButtonInstall=安装(&I)
ButtonCancel=取消
ButtonYes=是(&Y)
ButtonNo=否(&N)
ButtonFinish=完成(&F)
ReadyLabel1=安装程序已准备好安装 [name]。
ReadyLabel2a=单击“安装”继续，或单击“上一步”检查设置。
PreparingDesc=正在准备安装 [name]。
InstallingLabel=正在安装 [name]，请稍候。
FinishedHeadingLabel=[name] 安装完成
FinishedLabelNoIcons=已为当前用户安装 [name]，可从开始菜单启动。
FinishedLabel=已为当前用户安装 [name]，可从开始菜单启动。

[Files]
Source: "{#PayloadDir}\HDRImageViewer.msix"; Flags: dontcopy
Source: "{#PayloadDir}\HDRImageViewer.cer"; Flags: dontcopy
Source: "{#PayloadDir}\Install-App.ps1"; Flags: dontcopy
Source: "{#PayloadDir}\Microsoft.NET.Native.Framework.2.2.appx"; Flags: dontcopy
Source: "{#PayloadDir}\Microsoft.NET.Native.Runtime.2.2.appx"; Flags: dontcopy
Source: "{#PayloadDir}\Microsoft.UI.Xaml.2.8.appx"; Flags: dontcopy
Source: "{#PayloadDir}\Microsoft.VCLibs.x64.14.00.appx"; Flags: dontcopy
Source: "{#PayloadDir}\Microsoft.VCLibs.x64.14.00.Desktop.appx"; Flags: dontcopy

[Code]
var
  TrustPage: TInputOptionWizardPage;

procedure InitializeWizard;
begin
  TrustPage := CreateInputOptionPage(wpWelcome, '测试版签名证书',
    '安装前请确认签名方式',
    '此测试版使用自签名证书。继续安装会请求管理员授权，将该发布者证书添加到本机“受信任的人员”证书存储；该信任对本机所有用户有效。正式公开发布建议使用受信任的代码签名证书。',
    False, False);
  TrustPage.Add('我了解并同意在此电脑上信任该测试版发布者');
  TrustPage.Values[0] := False;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = TrustPage.ID) and not TrustPage.Values[0] then begin
    if not WizardSilent then
      MsgBox('安装此测试版需要先确认并信任其发布者证书。', mbInformation, MB_OK);
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  CertUtil, PowerShell, Params: String;
begin
  Result := '';
  if not TrustPage.Values[0] then begin
    Result := '安装此测试版需要先确认并信任其发布者证书。';
    exit;
  end;
  ExtractTemporaryFile('HDRImageViewer.msix');
  ExtractTemporaryFile('HDRImageViewer.cer');
  ExtractTemporaryFile('Install-App.ps1');
  ExtractTemporaryFile('Microsoft.NET.Native.Framework.2.2.appx');
  ExtractTemporaryFile('Microsoft.NET.Native.Runtime.2.2.appx');
  ExtractTemporaryFile('Microsoft.UI.Xaml.2.8.appx');
  ExtractTemporaryFile('Microsoft.VCLibs.x64.14.00.appx');
  ExtractTemporaryFile('Microsoft.VCLibs.x64.14.00.Desktop.appx');

  CertUtil := ExpandConstant('{sys}\certutil.exe');
  Params := '-addstore -f TrustedPeople "' + ExpandConstant('{tmp}\HDRImageViewer.cer') + '"';
  if not ShellExec('runas', CertUtil, Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then begin
    Result := '无法获得管理员授权以信任测试版证书。错误代码：' + IntToStr(ResultCode);
    exit;
  end;
  if ResultCode <> 0 then begin
    Result := '无法安装测试版证书。错误代码：' + IntToStr(ResultCode);
    exit;
  end;

  PowerShell := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
  Params := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\Install-App.ps1') + '"';
  if not Exec(PowerShell, Params, ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then begin
    Result := '无法启动应用安装程序。错误代码：' + IntToStr(ResultCode);
    exit;
  end;
  if ResultCode <> 0 then
    Result := '应用安装失败。请关闭正在运行的 HDR Image Viewer 后重试。详细信息：' +
      ExpandConstant('{%TEMP}\HDRImageViewer-Install.log');
end;
