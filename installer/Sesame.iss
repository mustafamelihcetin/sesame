; Sesame installer (Inno Setup 6). Build: tools\build-setup.ps1
; Just for the current user, in %LocalAppData%\Programs\Sesame: no admin prompt. Same look as Kestrel's installer.
; The vault (%LocalAppData%\Sesame) is never touched by install or uninstall.

#ifndef AppVersion
  #define AppVersion "0.2.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif

[Setup]
AppId={{B7E4C1D2-5A93-4F6E-8C21-3D9A7F5E2B14}
AppName=Sesame
AppVersion={#AppVersion}
AppVerName=Sesame {#AppVersion}
AppPublisher=Malthen
AppPublisherURL=https://github.com/mustafamelihcetin/sesame
AppSupportURL=https://github.com/mustafamelihcetin/sesame/issues
AppUpdatesURL=https://github.com/mustafamelihcetin/sesame/releases
DefaultDirName={localappdata}\Programs\Sesame
DefaultGroupName=Sesame
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts
OutputBaseFilename=Sesame-Setup-{#AppVersion}
SetupIconFile=..\src\Sesame\Assets\sesame.ico
UninstallDisplayIcon={app}\Sesame.exe
UninstallDisplayName=Sesame
WizardStyle=modern dynamic
WizardSmallImageFile=small-light-55.bmp,small-light-110.bmp
WizardSmallImageFileDynamicDark=small-dark-55.bmp,small-dark-110.bmp
; Few pages: the licence (the disclaimer matters for a password vault), a short choice of extras, then done.
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ShowLanguageDialog=auto
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"; LicenseFile: "EULA-en.txt"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"; LicenseFile: "EULA-tr.txt"

[Messages]
en.WizardLicense=Before you install
en.LicenseLabel=Sesame keeps your passwords only on this PC. Please read who is responsible for what.
en.LicenseLabel3=Sesame comes without any warranty, and only you can recover your vault.
tr.WizardLicense=Kurmadan önce
tr.LicenseLabel=Sesame parolalarını yalnız bu bilgisayarda tutar. Lütfen neyin kimin sorumluluğunda olduğunu oku.
tr.LicenseLabel3=Sesame hiçbir garanti olmadan sunulur ve kasanı yalnız sen kurtarabilirsin.
en.FinishedHeadingLabel=Sesame is ready
en.FinishedLabelNoIcons=Your passwords stay on this PC. Open Sesame to create your vault.
en.FinishedLabel=Your passwords stay on this PC. Open Sesame to create your vault.
tr.FinishedHeadingLabel=Sesame hazır
tr.FinishedLabelNoIcons=Parolaların bu bilgisayarda kalır. Kasanı oluşturmak için Sesame'i aç.
tr.FinishedLabel=Parolaların bu bilgisayarda kalır. Kasanı oluşturmak için Sesame'i aç.

[CustomMessages]
en.Desktop=Put Sesame on the desktop
tr.Desktop=Masaüstüne Sesame kısayolu koy
en.Startup=Start with Windows (quietly in the tray, locked)
tr.Startup=Windows ile başlat (tepside, kilitli ve sessiz)
en.OpenNow=Open Sesame
tr.OpenNow=Sesame'i aç
en.ChromeNow=Add Sesame to Chrome (step-by-step guide)
tr.ChromeNow=Sesame'i Chrome'a ekle (adım adım rehber)
en.VaultKept=Sesame is removed. Your vault is still in:%n%n%1%n%nIt stays encrypted. Delete that folder yourself only if you are sure you no longer need your passwords.%n%nIf you added the Chrome extension, remove it in chrome://extensions.
tr.VaultKept=Sesame kaldırıldı. Kasan hâlâ şu klasörde:%n%n%1%n%nŞifreli olarak durur. O klasörü yalnız parolalarına artık ihtiyacın olmadığından eminsen kendin sil.%n%nChrome eklentisini eklediysen chrome://extensions sayfasından kaldır.

[Tasks]
Name: "desktopicon"; Description: "{cm:Desktop}"
Name: "startup"; Description: "{cm:Startup}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Sesame"; Filename: "{app}\Sesame.exe"
Name: "{autodesktop}\Sesame"; Filename: "{app}\Sesame.exe"; Tasks: desktopicon

[Registry]
; Same value Sesame itself writes from its tray menu, so the two never disagree.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Sesame"; ValueData: """{app}\Sesame.exe"" --tray"; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Sesame.exe"; Description: "{cm:OpenNow}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Sesame.exe"; Parameters: "--chrome-guide"; Description: "{cm:ChromeNow}"; Flags: nowait postinstall skipifsilent unchecked
; After an update (/SILENT), start Sesame again, quietly in the tray.
Filename: "{app}\Sesame.exe"; Parameters: "--tray"; Flags: nowait; Check: WizardSilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
; The unpacked Chrome extension Sesame writes next to the vault (the vault itself stays).
Type: filesandordirs; Name: "{localappdata}\Sesame\chrome-extension"

[Code]
{ Uninstall: take back what Sesame set up in Windows (the Chrome/Edge bridge and autostart), never the vault. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Google\Chrome\NativeMessagingHosts\dev.malthen.sesame');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Microsoft\Edge\NativeMessagingHosts\dev.malthen.sesame');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Sesame');
  end;
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    MsgBox(FmtMessage(ExpandConstant('{cm:VaultKept}'), [ExpandConstant('{localappdata}\Sesame')]), mbInformation, MB_OK);
end;
