# Prépare le moteur de calcul de la version partagée : les formules de Path of Building (licence MIT), sans
# rien qui touche à un compte, au site de vente ou à un joueur. Usage : python preparer_moteur.py <moteur> <sortie>
import os, re, shutil, sys
source, sortie = sys.argv[1:3]
GARDER = ["Classes", "Data", "Modules", "TreeData", "lua", "GameVersions.lua", "LICENSE.md", "Launch.lua", "hote.lua", "manifest.xml",
          "lcurl.dll", "libcurl.dll", "lua-utf8.dll", "lua51.dll", "msvcp140.dll", "msvcr100.dll", "socket.dll", "vcruntime140.dll", "vcruntime140_1.dll", "z.dll", "zlib1.dll"]
if os.path.exists(sortie): shutil.rmtree(sortie)
os.makedirs(sortie)
for n in GARDER:
    a, b = os.path.join(source, n), os.path.join(sortie, n)
    shutil.copytree(a, b) if os.path.isdir(a) else shutil.copy2(a, b)

def changer(fichier, *paires):
    f = os.path.join(sortie, *fichier.split("/")); s = open(f, encoding="utf8", newline="").read()
    for a, b in paires:
        if len(re.findall(a, s)) == 0: raise SystemExit(f"{fichier} : introuvable : {a}")
        s = re.sub(a, b, s)
    open(f, "w", encoding="utf8", newline="").write(s)

# Ni import par le compte, ni site de vente.
for n in ("Import", "Trade"): os.remove(os.path.join(sortie, "Modules", "McpTools", n + ".lua"))
changer("Modules/McpTools.lua", (r'\t"Import",\r?\n', ""), (r'\t"Trade",\r?\n', ""))
# La connexion de Path of Building ne sert qu'à Path of Building.
changer("Classes/PoEAPI.lua",
        (r"(function PoEAPIClass:ValidateAuth\(callback\)\r?\n)", r"\1\tdo callback(false, false) return end -- Compagnon : pas de compte\n"),
        (r"(function PoEAPIClass:FetchAuthToken\([^)]*\)\r?\n)", r"\1\tdo return end -- Compagnon : pas de compte\n"),
        (r"client_id=pob", "client_id="))
interdits = [os.path.join(r, f) for r, _, fs in os.walk(sortie) for f in fs if f.lower() in ("settings.xml", "poe_api_response.json", "moteur.log")]
if interdits or os.path.exists(os.path.join(sortie, "Builds")): raise SystemExit(f"donnée personnelle dans le moteur : {interdits}")
print("moteur prêt :", sum(len(fs) for _, _, fs in os.walk(sortie)), "fichiers")
