using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Compagnon;

public sealed class ErreurCalcul(string message) : Exception(message);

// Le moteur de calcul du Compagnon (MoteurLua, dossier « moteur »). On lui parle par une porte locale
// (127.0.0.1), protégée par un jeton qui reste dans son fichier de réglages.
public sealed class Calculs : IDisposable
{
    private static readonly HttpClient client = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SemaphoreSlim ouverture = new(1, 1);
    private readonly EventWaitHandle fin = new(false, EventResetMode.ManualReset, @"Local\CompagnonMoteurFin" + Environment.ProcessId);
    private Process? moteur;
    private int appel;

    public static string? Racine { get; set; } // essais : un autre dossier de moteur
    public static string Dossier => Racine ?? MoteurLua.Dossier;
    private static string Fichier => Path.Combine(Dossier, "Settings.xml");

    // La version partagée n'a pas les outils du compte (Import.lua, Trade.lua) : le personnage y est apporté
    // à la main, et rien ne passe par le site de vente. Sans dossier « moteur » du tout : ni personnage ni calcul.
    public static bool Compte => File.Exists(Path.Combine(Dossier, "Modules", "McpTools", "Import.lua"));
    public static bool Present => File.Exists(Path.Combine(Dossier, "hote.lua"));

    public string Etat { get; private set; } = "Moteur de calcul arrêté";
    public bool Pret { get; private set; }
    public event Action? Change;
    private void Dire(string etat, bool pret) { (Etat, Pret) = (etat, pret); Change?.Invoke(); }

    public async Task<bool> OuvrirAsync()
    {
        await ouverture.WaitAsync();
        try
        {
            if (Pret && moteur?.HasExited == false) return true;
            if (!File.Exists(Path.Combine(Dossier, "hote.lua"))) { Dire("Moteur de calcul absent (dossier « moteur »)", false); return false; }
            if (!File.Exists(Fichier) && await ReprendreAncienAsync() is { } souci) { Dire(souci, false); return false; }
            Dire("Moteur de calcul : ouverture...", false);
            fin.Reset();
            moteur = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "--moteur", Environment.ProcessId.ToString(), Dossier }, UseShellExecute = false, CreateNoWindow = true });
            var debut = DateTime.UtcNow;
            bool demande = false;
            while (DateTime.UtcNow - debut < TimeSpan.FromSeconds(45) && moteur?.HasExited == false)
            {
                try
                {
                    var s = await AppelerAsync("app_status", null, 4);
                    if (s["screen"]?.GetValue<string>() == "build" && s["build"]?["file"] is not null) { Dire("Moteur de calcul prêt", true); return true; }
                    if (!demande && Dernier() is { } build) { demande = true; await AppelerAsync("build_open", new() { ["path"] = build }); continue; }
                    if (demande || Dernier() is null) { Dire("Aucun personnage : importez-le d'abord", true); return true; }
                }
                catch (Exception e) when (e is HttpRequestException or ErreurCalcul or OperationCanceledException or IOException or System.Xml.XmlException) { }
                await Task.Delay(150);
            }
            Dire("Le moteur de calcul ne répond pas (voir moteur.log)", false);
            return false;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { Dire("Moteur de calcul : " + e.Message, false); return false; }
        finally { ouverture.Release(); }
    }

    private static string? Dernier() => Personnages.Dernier();

    // Le moteur ne fait qu'un long calcul à la fois : le suivant attend son tour au lieu d'échouer.
    public async Task<JsonNode> AppelerAsync(string outil, JsonObject? args = null, int secondes = 60)
    {
        if (dedans.Value) return await RepeterAsync(outil, args, secondes);
        await places.WaitAsync();
        try { return await RepeterAsync(outil, args, secondes); }
        finally { places.Release(); }
    }

    // Pendant une suite d'essais sur le build ouvert, les autres appels attendent : ils liraient un équipement
    // qui n'est pas celui du joueur.
    private const int Places = 64;
    private readonly SemaphoreSlim places = new(Places), seul = new(1);
    private static readonly AsyncLocal<bool> dedans = new();
    private volatile bool enEssai; // le build ouvert n'est pas celui du joueur : ne jamais l'enregistrer

    public async Task<T> SeulAsync<T>(Func<Task<T>> suite)
    {
        await seul.WaitAsync();
        int pris = 0;
        try
        {
            for (; pris < Places; pris++) await places.WaitAsync();
            dedans.Value = enEssai = true;
            return await suite();
        }
        finally
        {
            dedans.Value = enEssai = false;
            if (pris > 0) places.Release(pris);
            seul.Release();
        }
    }

    // Une recherche sur le site de vente. S'il demande d'attendre, on attend en comptant à voix haute, cinq minutes au
    // plus ; au-delà, ou si le joueur arrête, l'erreur le dit en clair.
    public async Task<JsonNode> SiteAsync(JsonObject args, Action<string> etat, CancellationToken arret)
    {
        for (int essai = 0; ; essai++)
            try { return await AppelerAsync("trade_search", args.DeepClone().AsObject(), 280); }
            catch (ErreurCalcul e) when (Pause(e) is { } s)
            {
                if (s > 300 || essai >= 3 || arret.IsCancellationRequested) throw new ErreurCalcul($"Le site de vente demande une pause de {(s >= 90 ? $"{Math.Ceiling(s / 60.0):0} minutes" : $"{s} secondes")}. Relancez après.");
                for (; s > 0 && !arret.IsCancellationRequested; s--) { etat($"Le site de vente demande d'attendre encore {s} s. La recherche reprendra toute seule."); await Task.Delay(1000); }
                if (arret.IsCancellationRequested) throw new ErreurCalcul("Recherche arrêtée pendant la pause demandée par le site.");
            }
    }

    // Les secondes que le site demande d'attendre, s'il en demande.
    public static int? Pause(ErreurCalcul e) => System.Text.RegularExpressions.Regex.Match(e.Message, @"wait (\d+) more seconds") is { Success: true } m ? int.Parse(m.Groups[1].Value) + 2 : null;

    private async Task<JsonNode> RepeterAsync(string outil, JsonObject? args, int secondes)
    {
        for (int essai = 0; ; essai++)
            try { return await UnAppelAsync(outil, args, secondes); }
            catch (ErreurCalcul e) when (essai < 60 && e.Message.Contains("is still running")) { await Task.Delay(500); }
    }

    private async Task<JsonNode> UnAppelAsync(string outil, JsonObject? args, int secondes)
    {
        // Essais : des annonces enregistrées au lieu du site de vente.
        if (outil == "trade_search" && Environment.GetEnvironmentVariable("COMPAGNON_ANNONCES") is { Length: > 0 } f)
        {
            // Un dossier : une réponse par recherche déjà faite, sinon une liste par place.
            // COMPAGNON_ENREGISTRER : les recherches qui n'y sont pas encore vont sur le site, et y sont gardées.
            if (Directory.Exists(f))
            {
                // attente.txt : la prochaine réponse sera une demande de pause de tant de secondes.
                if (Path.Combine(f, "attente.txt") is var pause && File.Exists(pause)) { string s = File.ReadAllText(pause).Trim(); File.Delete(pause); throw new ErreurCalcul($"The trade site asks Path of Building to wait {s} more seconds (its rate limit); try again in {s} seconds."); }
                string demandee = Path.Combine(f, $"q-{Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(args!.ToJsonString())))[..20]}.json");
                if (File.Exists(demandee)) return JsonNode.Parse(await File.ReadAllTextAsync(demandee))!["reponse"]!;
                if (Environment.GetEnvironmentVariable("COMPAGNON_ENREGISTRER") is not null)
                {
                    var vraie = await UnAppelMoteurAsync(outil, args, secondes);
                    await File.WriteAllTextAsync(demandee, new JsonObject { ["demande"] = args.DeepClone(), ["reponse"] = vraie.DeepClone() }.ToJsonString());
                    return vraie;
                }
                f = Path.Combine(f, $"st-{args["slot"]}.json");
            }
            return File.Exists(f) && args?["offset"]?.GetValue<int>() is null or 0 ? JsonNode.Parse(await File.ReadAllTextAsync(f))! : new JsonObject { ["listings"] = new JsonArray() };
        }
        return await UnAppelMoteurAsync(outil, args, secondes);
    }

    private async Task<JsonNode> UnAppelMoteurAsync(string outil, JsonObject? args, int secondes)
    {
        if (!File.Exists(Fichier)) throw new ErreurCalcul("Le moteur de calcul n'est pas installé.");
        var porte = XDocument.Load(Fichier).Descendants("McpServer").FirstOrDefault();
        if (porte?.Attribute("token")?.Value is not { Length: > 0 } jeton) throw new ErreurCalcul("Réglages du moteur illisibles.");
        using var demande = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{porte.Attribute("port")?.Value ?? "49291"}/mcp")
        {
            Content = JsonContent.Create(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref appel), ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = outil, ["arguments"] = args?.DeepClone() ?? new JsonObject() } }),
        };
        await demande.Content.LoadIntoBufferAsync(); // longueur annoncée, pas d'envoi par morceaux
        demande.Headers.ConnectionClose = true; // une porte neuve à chaque appel : le moteur ferme parfois celle qu'on croit ouverte
        demande.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jeton);
        demande.Headers.Accept.ParseAdd("application/json, text/event-stream");
        demande.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(secondes));
        using var reponse = await client.SendAsync(demande, delai.Token);
        reponse.EnsureSuccessStatusCode();
        var r = JsonNode.Parse(await reponse.Content.ReadAsStringAsync(delai.Token));
        if (r?["error"]?["message"]?.GetValue<string>() is { } faute) throw new ErreurCalcul(faute);
        if (r?["result"]?["isError"]?.GetValue<bool>() == true) throw new ErreurCalcul(r["result"]!["content"]?[0]?["text"]?.GetValue<string>() is not { } raison ? "Calcul refusé."
            : raison.Contains("not logged in") || raison.Contains("not signed in") ? "Pas connecté à votre compte Path of Exile : page Réglages, « Se connecter »." : raison);
        return r?["result"]?["structuredContent"] ?? throw new ErreurCalcul("Réponse vide.");
    }

    // Ouvre la page de connexion de Path of Exile dans le navigateur ; le moteur attend la réponse.
    public static void Connecter()
    {
        using var e = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CompagnonConnexion" + Environment.ProcessId);
        e.Set();
        Thread.Sleep(300); // que le moteur l'ait vu avant de le rendre
    }

    public async Task FermerAsync()
    {
        if (moteur is null || moteur.HasExited) return;
        try
        {
            if (!enEssai && (await AppelerAsync("app_status", null, 3))["build"]?["unsaved"]?.GetValue<bool>() == true) await AppelerAsync("build_save", null, 5);
        }
        catch (Exception e) when (e is HttpRequestException or ErreurCalcul or OperationCanceledException) { Journal.Noter("fermeture du moteur : " + e.Message); }
        fin.Set(); // il enregistre ses réglages (connexion au compte) puis s'arrête
        using var delai = new CancellationTokenSource(6000);
        try { await moteur.WaitForExitAsync(delai.Token); } catch (OperationCanceledException) { }
    }

    public void Dispose() => fin.Dispose();

    // ---- Première fois : reprendre les builds et la connexion de l'ancien Path of Building. ----

    private const string Programme = "Path of Building-PoE2";

    private async Task<string?> ReprendreAncienAsync()
    {
        string? ancien = null;
        if (Compte) try
        {
            ancien = Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\', '/'))?.GetDirectories().Select(d => d.FullName)
                .FirstOrDefault(d => File.Exists(Path.Combine(d, Programme + ".exe")) && File.Exists(Path.Combine(d, "Settings.xml")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (ancien is null)
        {
            // Rien à reprendre : réglages neufs.
            Directory.CreateDirectory(Path.Combine(Dossier, "Builds"));
            File.WriteAllText(Fichier, $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<PathOfBuilding2>\n\t<Mode mode=\"LIST\"/>\n\t<Accounts lastRealm=\"PoE2\"/>\n\t<SharedItems/>\n\t<McpServer enabled=\"true\" port=\"{(Compte ? 49291 : 49293)}\" token=\"{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))}\"/>\n</PathOfBuilding2>\n");
            return null;
        }
        // Il doit être fermé : la connexion au compte ne sert qu'à un programme à la fois.
        Dire("Reprise de vos builds...", false);
        if (AncienOuvert && Environment.GetEnvironmentVariable("COMPAGNON_ESSAI") is null) return "L'ancien Path of Building est encore ouvert : fermez-le pour reprendre vos builds";
        foreach (var f in Directory.EnumerateFiles(Path.Combine(ancien, "Builds"), "*.xml", SearchOption.AllDirectories))
        {
            var vers = Path.Combine(Dossier, "Builds", Path.GetRelativePath(Path.Combine(ancien, "Builds"), f));
            Directory.CreateDirectory(Path.GetDirectoryName(vers)!);
            File.Copy(f, vers, true);
        }
        string s = await File.ReadAllTextAsync(Path.Combine(ancien, "Settings.xml"));
        s = s.Replace(ancien.Replace('\\', '/') + "/", Dossier.Replace('\\', '/').TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);
        await File.WriteAllTextAsync(Fichier, s);
        Journal.Noter("builds et connexion repris de l'ancien Path of Building");
        return null;
    }

    public static bool AncienOuvert
    {
        get { var l = Process.GetProcessesByName(Programme); foreach (var p in l) p.Dispose(); return l.Length > 0; }
    }

    // Sur clic seulement. Comme la croix de sa fenêtre, même si elle est cachée ; s'il a un build
    // non enregistré, sa fenêtre est montrée pour que la question se voie.
    public static async Task FermerAncienAsync()
    {
        foreach (var p in Process.GetProcessesByName(Programme))
            using (p)
            {
                uint pid = (uint)p.Id;
                nint fenetre = 0;
                EnumWindows((f, _) =>
                {
                    GetWindowThreadProcessId(f, out uint q);
                    var classe = new System.Text.StringBuilder(100);
                    if (q != pid || GetClassNameW(f, classe, 100) == 0 || classe.ToString() != "GLFW30") return true;
                    fenetre = f;
                    return false;
                }, 0);
                if (fenetre == 0) continue;
                PostMessageW(fenetre, 0x0010, 0, 0);
                using var delai = new CancellationTokenSource(6000);
                try { await p.WaitForExitAsync(delai.Token); } catch (OperationCanceledException) { ShowWindowAsync(fenetre, 9); }
            }
    }

    private delegate bool Parcours(nint f, nint l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Parcours p, nint l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint f, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint f, System.Text.StringBuilder t, int max);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint f, uint m, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint f, int comment);
}
