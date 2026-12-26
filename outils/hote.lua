-- Hôte sans écran pour les formules de Path of Building (Community, licence MIT).
-- Fournit ce que le programme d'origine attend de sa fenêtre : les fonctions de dessin ne font rien,
-- le reste (fichiers, compression, téléchargements) passe par le Compagnon (fonctions cs_*).
local rien = function() end
for _, nom in ipairs({ "RenderInit", "SetWindowTitle", "SetClearColor", "SetDrawLayer", "SetViewport", "SetDrawColor", "SetBlendMode",
	"DrawImage", "DrawImageQuad", "DrawString", "SetCursorPos", "ShowCursor", "ConExecute", "ConClear", "ConPrintTable", "SetForeground",
	"SetProfiling", "TakeScreenshot", "Copy", "SetDPIScaleOverridePercent", "SpawnProcess", "Restart", "SetCallback" }) do
	_G[nom] = rien
end
function GetDrawLayer() return 0, 0 end
function GetDrawColor() return 1, 1, 1, 1 end
function GetScreenSize() return 1920, 1080 end
function GetScreenScale() return 1 end
function GetDPIScaleOverridePercent() return 0 end
function GetCursorPos() return 0, 0 end
function GetAsyncCount() return 0 end
function IsKeyDown() return false end
function Paste() return nil end
function GetCloudProvider() return nil end
function StripEscapes(t) return (t:gsub("%^x%x%x%x%x%x%x", ""):gsub("%^%d", "")) end
function DrawStringWidth(h, police, t) return math.floor(#StripEscapes(tostring(t)) * h * 0.5) end
function DrawStringCursorIndex(h, police, t, x) return math.min(#t, math.max(0, math.floor(x / (h * 0.5)))) + 1 end

local image = { Load = rien, Unload = rien, SetLoadingPriority = rien, IsValid = function() return true end, IsLoading = function() return false end, ImageSize = function() return 1, 1 end }
image.__index = image
function NewImageHandle() return setmetatable({}, image) end
NewArtHandle = NewImageHandle

GetTime = cs_time
GetScriptPath = function() return cs_racine() end
GetRuntimePath = GetScriptPath
GetWorkDir = GetScriptPath
SetWorkDir = rien
GetUserPath = GetScriptPath
OpenURL = cs_url
MakeDir = cs_mkdir
RemoveDir = cs_rmdir
Exit = cs_fin
Inflate = function(d) return cs_inflate(d) end
Deflate = function(d) return cs_deflate(d) end
function ConPrintf(f, ...) if tostring(f):find("^Image") then return end local ok, t = pcall(string.format, tostring(f), ...); cs_log(ok and t or tostring(f)) end

local recherche = {}
recherche.__index = recherche
function recherche:NextFile() self.i = self.i + 1; return self.l[self.i] ~= nil end
function recherche:GetFileName() return self.l[self.i][1] end
function recherche:GetFileSize() return self.l[self.i][2] end
function recherche:GetFileModifiedTime() return self.l[self.i][3] end
function NewFileSearch(quoi, dossiers)
	local l = {}
	for nom, taille, date in cs_fichiers(quoi, dossiers and true or false):gmatch("([^\n]+)\t(%d+)\t(%d+)\n") do l[#l + 1] = { nom, tonumber(taille), tonumber(date) } end
	if l[1] then return setmetatable({ l = l, i = 1 }, recherche) end
end

local function fichier(nom) return nom:match("%.lua$") and nom or nom .. ".lua" end
function LoadModule(nom, ...)
	local f, err = loadfile(fichier(nom))
	if not f then error("LoadModule() error loading '" .. nom .. "': " .. tostring(err)) end
	return f(...)
end
local function suite(ok, ...) if ok then return nil, ... end return (...) end
local function trace(e) return debug.traceback(tostring(e), 2) end
function PCall(f, ...)
	local a, n = { ... }, select("#", ...)
	return suite(xpcall(function() return f(unpack(a, 1, n)) end, trace))
end
function PLoadModule(nom, ...)
	local f, err = loadfile(fichier(nom))
	if not f then return tostring(err) end
	return PCall(f, ...)
end

-- Tâches en arrière-plan (téléchargements, connexion au compte).
LaunchSubScript = cs_tache
AbortSubScript = cs_abandon
IsSubScriptRunning = cs_tourne

local objet
function SetMainObject(o) objet = o end
function GetMainObject() return objet end
local function appel(nom, ...) if objet and objet[nom] then local e = PCall(objet[nom], objet, ...); if e then cs_log("erreur " .. nom .. " : " .. e) end end end

arg = {}
local f, err = loadfile("Launch.lua")
if not f then error(err) end
f()
objet.CheckForUpdate = rien -- les formules se mettent à jour avec le Compagnon
appel("OnInit")
collectgarbage("setpause", 200)
if objet.promptMsg then cs_log("démarrage : " .. StripEscapes(objet.promptMsg)) end

-- Appelées par le Compagnon.
function hote_image()
	if cs_connexion() then
		-- Même geste que le bouton « Authorize with Path of Exile » : la connexion se fait dans le navigateur.
		local b = main and main.modes and main.modes["BUILD"]
		local bouton = b and b.importTab and b.importTab.controls.authenticateButton
		if bouton then PCall(bouton.onClick) end
	end
	appel("OnFrame"); if objet.promptMsg then cs_log("message : " .. StripEscapes(objet.promptMsg)); objet.promptMsg = nil end end
function hote_fin() appel("OnExit") end
function hote_tache_finie(id, ...) appel("OnSubFinished", id, ...) end
function hote_tache_erreur(id, e) appel("OnSubError", id, e) end
function hote_appel(nom, ...) appel("OnSubCall", nom, ...) end
