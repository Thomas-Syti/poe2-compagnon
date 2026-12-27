#!/bin/bash
# Construit la version à télécharger. Il faut le SDK .NET 10, Git Bash et Python.
# Usage : bash construire.sh <dossier de travail court> <fichier.zip>
set -e
P="$(cd "$(dirname "$0")" && pwd)"; F="$1/PoE2 Compagnon"; cd "$P"
rm -rf "$F"; dotnet publish -c Release -o "$F" -p:SelfContained=true -p:PublishSingleFile=true -p:DebugType=none --nologo -v q
rm -rf "$F/moteur"
# Le moteur de calcul (formules de Path of Building), sans rien qui touche à un compte. MOTEUR : son dossier.
[ -n "$MOTEUR" ] && python outils/preparer_moteur.py "$MOTEUR" "$F/moteur"
cp LISEZ-MOI.txt "$F/LISEZ-MOI.txt"; cp LICENCE-poe2pricer.txt THIRD_PARTY_NOTICES.md "$F/"
python - "$F" "$2" <<'PY'
import sys, os, zipfile
source, sortie = sys.argv[1:]
interdits = {"Settings.xml", "reglages.json", "fortune.json", "journal.txt", "atlas-pris.json", "butins.json", "bilan-jour.json", "progression.json", "personnages.json", "moteur.log", "en-cours", "Avec le jeu.lnk"}
if os.path.exists(sortie): os.remove(sortie)
with zipfile.ZipFile(sortie, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for r, dossiers, fichiers in os.walk(source):
        if {"personnages", "Builds", "prix", "icones"} & set(dossiers): raise SystemExit("données d'un joueur dans la version : " + r)
        for f in fichiers:
            c = os.path.join(r, f)
            if f in interdits: raise SystemExit("donnée personnelle dans la version : " + c)
            z.write(c, os.path.join("PoE2 Compagnon", os.path.relpath(c, source)))
print(os.path.getsize(sortie) // 1048576, "Mo")
PY
# L'installateur, si Inno Setup 6 est là.
for I in "$LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe" "/c/Program Files (x86)/Inno Setup 6/ISCC.exe" "/c/Program Files/Inno Setup 6/ISCC.exe"; do
  [ -f "$I" ] || continue
  "$I" -Q "-DSource=$(cygpath -aw "$F")" "-DSortie=$(cygpath -aw "$1")" "$(cygpath -aw setup/compagnon.iss)"
  echo "setup construit"; break
done
