; Installateur de PoE2 Compagnon. Se construit avec Inno Setup 6 :
;   ISCC /DSource="<dossier du programme>" /DSortie="<dossier>" setup\compagnon.iss
#ifndef Version
  #define Version "1.4"
#endif
#define Nom "PoE2 Compagnon"

[Setup]
AppId={{7E0C3B52-5D1B-4C8E-9C1F-2A6D94E0B7F3}
AppName={#Nom}
AppVersion={#Version}
AppVerName={#Nom} {#Version}
AppPublisher=PoE2 Compagnon
DefaultDirName={localappdata}\Programs\{#Nom}
DisableProgramGroupPage=yes
; Pour l'utilisateur seulement : pas de droits d'administrateur, et le programme peut écrire ses réglages chez lui.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#Sortie}
OutputBaseFilename=PoE2-Compagnon-Setup
SetupIconFile=..\compagnon.ico
UninstallDisplayIcon={app}\{#Nom}.exe
WizardStyle=modern
WizardImageFile=cote.bmp
WizardSmallImageFile=coin.bmp
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "bureau"; Description: "Créer un raccourci sur le Bureau"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#Nom}"; Filename: "{app}\{#Nom}.exe"
Name: "{autodesktop}\{#Nom}"; Filename: "{app}\{#Nom}.exe"; Tasks: bureau

[Run]
Filename: "{app}\{#Nom}.exe"; Description: "Lancer {#Nom}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\LISEZ-MOI.txt"; Description: "Lire la notice"; Flags: postinstall shellexec skipifsilent unchecked

[UninstallDelete]
; Ce que le programme refait tout seul.
Type: files; Name: "{app}\Avec le jeu.lnk"
Type: files; Name: "{app}\en-cours"
Type: files; Name: "{app}\journal.txt"
Type: files; Name: "{app}\moteur.log"
Type: files; Name: "{app}\moteur\Settings.xml"
Type: filesandordirs; Name: "{app}\prix"
Type: filesandordirs; Name: "{app}\icones"

[Code]
const
  Demarrage = 'Software\Microsoft\Windows\CurrentVersion\Run';

function InitializeUninstall(): Boolean;
begin
  { Sans le programme, la ligne laissée dans Steam empêcherait le jeu de démarrer. }
  Result := SuppressibleMsgBox('Avant de continuer : si vous avez collé la ligne du Compagnon dans Steam, videz-la.' + #13#10#13#10 +
    'Steam, clic droit sur Path of Exile 2, Propriétés, Options de lancement.' + #13#10 +
    'Sinon le jeu ne démarrera plus depuis Steam.' + #13#10#13#10 + 'Désinstaller maintenant ?', mbConfirmation, MB_YESNO, IDYES) = IDYES;
end;

procedure CurUninstallStepChanged(Etape: TUninstallStep);
var
  Ligne: String;
begin
  if Etape <> usPostUninstall then Exit;
  { « Démarrer avec Windows », seulement si l'entrée vise bien cette installation. }
  if RegQueryStringValue(HKCU, Demarrage, '{#Nom}', Ligne) and (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Ligne)) > 0) then
    RegDeleteValue(HKCU, Demarrage, '{#Nom}');
  if DirExists(ExpandConstant('{app}')) and (SuppressibleMsgBox('Effacer aussi vos réglages et votre historique (coffre, points d''Atlas, personnages et builds importés) ?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES) then
  begin
    DeleteFile(ExpandConstant('{app}\reglages.json'));
    DeleteFile(ExpandConstant('{app}\atlas-pris.json'));
    DeleteFile(ExpandConstant('{app}\fortune.json'));
    DeleteFile(ExpandConstant('{app}\butins.json'));
    DeleteFile(ExpandConstant('{app}\bilan-jour.json'));
    DeleteFile(ExpandConstant('{app}\progression.json'));
    DeleteFile(ExpandConstant('{app}\personnages.json'));
    DelTree(ExpandConstant('{app}\personnages'), True, True, True);
    DelTree(ExpandConstant('{app}\moteur\Builds'), True, True, True);
    RemoveDir(ExpandConstant('{app}\moteur'));
    RemoveDir(ExpandConstant('{app}'));
  end;
end;
