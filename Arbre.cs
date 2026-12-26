using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

public sealed record Noeud(int Id, string Cle, string Nom, string[] Lignes, bool Notable, bool Keystone, bool Bijou, bool Attribut, bool Quete, double X, double Y, double CentreX, double CentreY, int Orbite, int Groupe, (int Id, int Orbite)[] Liens);

// Un geste dans l'arbre. Jeu 0 : arbre commun. Niveau 0 : tout de suite, sinon au passage de ce niveau.
public sealed record Geste(bool Retirer, Noeud N, int Jeu, int Niveau, string? Attribut, Changement[] Gains);
// Ce qui reste à faire pour rejoindre le guide, dans l'ordre. Bilan : effet de l'ensemble.
public sealed record PlanBuild(Geste[] Gestes, Changement[] Bilan, int Libres, string[] Notes)
{
    public Geste[] Maintenant => [.. Gestes.Where(g => g.Niveau == 0)];
    public Geste[] PlusTard => [.. Gestes.Where(g => g.Niveau > 0)];
}
public sealed record PasGuide(int Id, int Jeu, int Numero, string? Attribut);
// Une compétence du guide : ce qu'il y met et que vous n'avez pas, et l'inverse. Absente : pas chez vous.
public sealed record EcartGemmes(string Competence, bool Absente, string[] Manque, string[] EnPlus);
public sealed record Resultat(PlanBuild? SansPerte, PlanBuild? ALaLettre, EtatJeu[] Jeux);
public sealed record EtatJeu(int Jeu, int Pris, int Total, int Libres);
public sealed record Piste(int Id, string Nom, string[] Lignes, int Points, int Repris, double Dps, double Ehp);

// L'arbre des talents : la carte, ce qui est pris, ce que le guide prend ensuite et ce que les
// formules trouvent de rentable à côté.
public sealed partial class Arbre(Calculs calculs)
{
    public Dictionary<int, Noeud> Carte { get; private set; } = [];
    public Dictionary<int, int> Pris { get; private set; } = []; // talent -> jeu d'armes (0 : tous)
    public PlanBuild? SansPerte { get; private set; } // le guide, sans ce qui ferait baisser vos chiffres
    public PlanBuild? ALaLettre { get; private set; } // le guide exact ; null si c'est le même chemin
    public EtatJeu[] Jeux { get; private set; } = []; // où en est chaque partie de l'arbre face au guide
    public string? Auteur { get; private set; }
    public int Lecture { get; private set; }
    public EcartGemmes[] Gemmes { get; private set; } = [];
    private string? fichierGuide, classeCarte;
    public string? Choisi { get; set; } // le guide que le joueur a désigné
    public PlanBuild? Suivi(bool lettre) => lettre ? ALaLettre ?? SansPerte : SansPerte;
    public Piste[] Pistes { get; private set; } = [];
    public string? Guide { get; private set; }
    public double[] Rayons { get; private set; } = [];
    // Récompenses de campagne ou de quête absentes du personnage.
    public Noeud[] Quetes => [.. Carte.Values.Where(n => n.Quete && !Pris.ContainsKey(n.Id))];
    public bool Connu { get; private set; }
    private int oublis;
    public void Oublier() => (oublis, Connu, Pris, SansPerte, ALaLettre, Jeux, Pistes) = (oublis + 1, false, [], null, null, [], []); // le personnage a changé

    private static JsonObject AvecCombat(JsonObject demande) { if (Personnage.Combat is { Count: > 0 } c) demande["config"] = c; return demande; }
    private static readonly Chiffre[] Utiles = [.. Personnage.Suivis.Where(s => s.Cle is "TotalDPS" or "TotalEHP" or "Life" or "Mana" or "Armour" or "ManaCost" or "PhysicalMaximumHitTaken")];

    public async Task LireAsync(string classe, int niveau)
    {
        int moment = oublis;
        if (Carte.Count == 0 || classe != classeCarte) (Carte, Rayons, classeCarte) = LireCarte(Path.Combine(Calculs.Dossier, "TreeData", "1_0", "tree.json"), classe) is var (c0, r0) ? (c0, r0, classe) : default;
        var pris = new Dictionary<int, int>();
        for (int depart = 0; ;)
        {
            var r = await calculs.AppelerAsync("tree_get", new() { ["detail"] = "nodes", ["limit"] = 200, ["offset"] = depart });
            var l = r["nodes"]!.AsArray();
            foreach (var n in l) pris[n!["id"]!.GetValue<int>()] = n["weaponSet"]?.GetValue<int>() ?? 0;
            depart += l.Count;
            if (l.Count == 0 || depart >= r["page"]!["total"]!.GetValue<int>()) break;
        }
        var resume = await calculs.AppelerAsync("tree_get");
        var plan = await PlanifierAsync(pris, niveau, resume["points"]!);
        if (moment != oublis) return; // le personnage a changé pendant le calcul
        (Pris, SansPerte, ALaLettre, Jeux, Pistes) = (pris, plan.SansPerte, plan.ALaLettre, plan.Jeux, []);
        Lecture++;
        Connu = true;
    }

    // Lent (environ 10 secondes) : le moteur repère les talents à portée au repos, puis chacun est
    // essayé en combat, chemin compris.
    public async Task ChercherPistesAsync()
    {
        async Task<IEnumerable<(int, int)>> Puissance(string stat)
        {
            // Sur un build très lourd, le moteur met trop longtemps et coupe : on s'en passe.
            try { return (await calculs.AppelerAsync("tree_node_power", new() { ["stat"] = stat, ["sort"] = "perPoint", ["maxDepth"] = 4, ["limit"] = 40, ["types"] = new JsonArray("notable", "normal") }, 120))["nodes"]!.AsArray()
                .Select(n => (n!["id"]!.GetValue<int>(), n["points"]!.GetValue<int>())); }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or ErreurCalcul) { Journal.Noter("talents à côté : " + e.Message); return []; }
        }
        // Ce qui ne vaut qu'en combat n'apparaît pas au repos : on l'ajoute par son texte.
        async Task<IEnumerable<(int, int)>> Mot(string mot) => (await calculs.AppelerAsync("tree_search", new() { ["query"] = mot }))["nodes"]!.AsArray()
            .Where(n => n!["allocated"]?.GetValue<bool>() != true && n["type"]?.GetValue<string>() == "Notable" && n["pointsNeeded"]?.GetValue<int>() is <= 4 and > 0).Select(n => (n!["id"]!.GetValue<int>(), n["pointsNeeded"]!.GetValue<int>()));
        var candidats = (await Puissance("TotalDPS")).Concat(await Puissance("TotalEHP")).Concat(await Mot("Rage")).Concat(await Mot("Frenzy")).DistinctBy(c => c.Item1).Where(c => Carte.TryGetValue(c.Item1, out var n) && !n.Quete).ToArray();
        JsonArray Champs() => new("TotalDPS", "TotalEHP");
        double V(JsonNode v, string c) => v[c]?["after"] is JsonValue j && j.TryGetValue<double>(out var d) ? d : 0;
        var repos = (await Personnage.SimulerAsync(calculs, AvecCombat(new() { ["fields"] = Champs() })))["values"]!;
        double dps = Math.Max(1, V(repos, "TotalDPS")), ehp = Math.Max(1, V(repos, "TotalEHP"));
        var l = new List<Piste>();
        foreach (var (id, points) in candidats)
            try
            {
                var o = new JsonObject { ["node"] = id };
                if (Carte[id].Attribut) o["attribute"] = "Strength";
                var r = await calculs.AppelerAsync("simulate", AvecCombat(new() { ["allocate"] = new JsonArray(o), ["fields"] = Champs() }));
                // Le chemin passe parfois par des talents pris dans un seul Weapon Set : il faut alors les
                // payer en points normaux, sans quoi le gain paraît presque gratuit.
                var p = r["simulated"]?["passives"];
                int repris = p?["moved"]?.AsArray().Count ?? 0, prix = (p?["added"]?.AsArray().Count ?? points) + repris;
                if (prix > 5) continue;
                var v = r["values"]!;
                l.Add(new(id, Carte[id].Nom, Carte[id].Lignes, prix, repris, (V(v, "TotalDPS") / dps - 1) * 100, (V(v, "TotalEHP") / ehp - 1) * 100));
            }
            catch (ErreurCalcul) { } // talent soumis à une condition
        // Le même talent en plusieurs exemplaires voisins n'apprend rien : un seul par nom.
        Pistes = [.. l.Where(p => p.Dps + p.Ehp > 0.2).OrderByDescending(p => (p.Dps + p.Ehp) / p.Points).DistinctBy(p => p.Nom).Take(8)];
    }

    private static double Lire(JsonNode v, string c) => v[c]?["after"] is JsonValue j && j.TryGetValue<double>(out var d) ? d : 0;

    // Les chiffres en combat après avoir retiré puis pris ces points.
    private async Task<JsonNode> EssayerAsync(IEnumerable<int> retires, IEnumerable<(int Id, int Jeu, string? Attribut)> pris)
    {
        var a = AvecCombat(new() { ["fields"] = new JsonArray([.. Utiles.Select(u => (JsonNode)u.Cle)]) });
        if (retires.Any()) a["remove"] = new JsonArray([.. retires.Select(i => (JsonNode)i)]);
        if (pris.Any())
            a["allocate"] = new JsonArray([.. pris.Select(p =>
            {
                var o = new JsonObject { ["node"] = p.Id };
                if (p.Jeu > 0) o["weaponSet"] = p.Jeu;
                if (Carte[p.Id].Attribut) o["attribute"] = p.Attribut ?? "Strength";
                return (JsonNode)o;
            })]);
        return await Personnage.SimulerAsync(calculs, a);
    }

    private async Task<Resultat> PlanifierAsync(Dictionary<int, int> pris, int niveau, JsonNode points)
    {
        if (ChoisirGuide(pris) is not { } guide) return new(null, null, []);
        var voulu = guide.Pas.Where(p => Carte.ContainsKey(p.Id)).ToDictionary(p => p.Id);
        int P(string quoi, string champ) => points[quoi]?[champ]?.GetValue<int>() ?? 0;
        // Un point de Weapon Set coûte un point de talent, une seule fois pour les trois Sets : seul le
        // Set le plus rempli compte. Les talents d'Ascendancy et de quête ont leurs propres points (le
        // compteur du moteur se trompe là-dessus, d'où ce calcul).
        int[] utilises = [.. Enumerable.Range(0, 4).Select(j => pris.Count(p => p.Value == j && Carte.TryGetValue(p.Key, out var n) && !n.Quete))];
        int plein = utilises.Skip(1).Max(), libres = Math.Max(0, niveau - 1 + P("passives", "max") - 99 - utilises[0] - pris.Keys.Count(conditionnels.Contains) - plein);
        EtatJeu[] jeux = [.. Enumerable.Range(0, 4).Select(j => (Jeu: j, Du: voulu.Values.Where(p => p.Jeu == j).ToArray())).Where(x => x.Du.Length > 0)
            .Select(x => new EtatJeu(x.Jeu, x.Du.Count(p => pris.TryGetValue(p.Id, out int j) && (j == x.Jeu || j == 0)), x.Du.Length, x.Jeu == 0 ? libres : plein - utilises[x.Jeu]))];

        // Pris au mauvais endroit, ou absents du guide.
        int[] ecarts = [.. pris.Where(p => Carte.TryGetValue(p.Key, out var n) && !n.Quete && (!voulu.TryGetValue(p.Key, out var v) || v.Jeu != p.Value)).Select(p => p.Key)];
        var repos = (await EssayerAsync([], []))["values"]!;
        var notes = new List<string>();
        PlanBuild? lettre = null;
        if (ecarts.Length > 0)
        {
            // Les retirer fait-il perdre quelque chose ? Si oui, le chemin conseillé les garde.
            var strict = await SuivreAsync(pris, voulu, ecarts, repos, niveau, libres, plein, true);
            double perte = Math.Min(Pct(strict.Corrige, repos, "TotalDPS"), Pct(strict.Corrige, repos, "TotalEHP"));
            if (perte > -0.5) return new(strict.Plan, null, jeux);
            lettre = strict.Plan;
            var deplaces = ecarts.Where(voulu.ContainsKey).ToArray();
            if (deplaces.Length > 0) notes.Add($"{deplaces.Length} points de votre arbre commun sont en Weapon Set {string.Join(" et ", deplaces.Select(i => voulu[i].Jeu).Distinct().Order())} dans le guide ({string.Join(", ", deplaces.Select(i => Carte[i].Nom).Distinct())}). Les déplacer ferait passer votre DPS à {Pct(strict.Corrige, repos, "TotalDPS"):+0.0;−0.0} % : gardez-les.");
            var trop = ecarts.Except(deplaces).ToArray();
            if (trop.Length > 0) notes.Add($"Hors guide, sans gêner la suite : {string.Join(", ", trop.Select(i => Carte[i].Nom + (pris[i] > 0 ? $" (Weapon Set {pris[i]})" : "")))}.");
        }
        var doux = (await SuivreAsync(pris, voulu, [], repos, niveau, libres, plein, false)).Plan;
        return new(doux with { Notes = [.. notes] }, lettre, jeux);
    }

    // Talents ouverts par d'autres (Path of the Renegade) : absents de la carte, mais ils coûtent un point.
    private static readonly HashSet<int> conditionnels = [];

    private static double Pct(JsonNode v, JsonNode repos, string c) => (Lire(v, c) / Math.Max(1, Lire(repos, c)) - 1) * 100;

    // strict : dans l'ordre du guide, écarts retirés. Sinon : rien n'est retiré, et les groupes de
    // points qui rapportent le plus passent devant.
    private async Task<(PlanBuild Plan, JsonNode Corrige)> SuivreAsync(Dictionary<int, int> pris, Dictionary<int, PasGuide> voulu, int[] ecarts, JsonNode repos, int niveau, int libres, int plein, bool strict)
    {
        var arbre = new Dictionary<int, int>(pris);
        var retires = new List<int>();
        if (ecarts.Length > 0)
        {
            // Le moteur dit aussi ce qui tombe avec : les points qui en dépendaient.
            var r = await EssayerAsync(ecarts, []);
            retires = [.. r["simulated"]!["passives"]!["removed"]!.AsArray().Select(n => n!["id"]!.GetValue<int>()).Where(Carte.ContainsKey)];
            foreach (int i in retires) arbre.Remove(i);
            retires = [.. DuBoutVersLeTronc(pris, retires, arbre)]; // le moteur aussi veut cet ordre
            libres += retires.Count(i => pris[i] == 0);
        }
        var gestes = retires.Select(i => new Geste(true, Carte[i], pris[i], 0, null, [])).ToList();

        // D'abord les Weapon Sets : leurs points sont à part.
        var ordre = new List<PasGuide>();
        bool Relie(PasGuide p) => Voisins(p.Id).Any(v => arbre.TryGetValue(v, out int j) && (j == 0 || j == p.Jeu));
        void Prendre(PasGuide p) { ordre.Add(p); arbre[p.Id] = p.Jeu; }
        void Enfiler(IEnumerable<PasGuide> l)
        {
            var reste = l.OrderBy(p => p.Numero).ToList();
            while (reste.Count > 0) { var p = reste.FirstOrDefault(Relie) ?? reste[0]; Prendre(p); reste.Remove(p); }
        }
        var manque = voulu.Values.Where(p => !arbre.ContainsKey(p.Id)).ToArray();
        foreach (var jeu in manque.Where(p => p.Jeu > 0).GroupBy(p => p.Jeu)) Enfiler(jeu.OrderBy(p => p.Numero).Take(Math.Max(0, plein - arbre.Values.Count(v => v == jeu.Key))));
        int horsNiveau = ordre.Count;
        var corrige = ordre.Count + retires.Count == 0 ? repos : (await EssayerAsync(retires, ordre.Select(Triplet)))["values"]!;

        var commun = manque.Where(p => p.Jeu == 0).OrderBy(p => p.Numero).ToList();
        // Loin du guide (petit niveau) : son ordre tel quel, et seuls les premiers points sont chiffrés.
        bool loin = commun.Count > 35;
        if (strict || loin) Enfiler(commun);
        else
        {
            var groupes = new List<List<PasGuide>>();
            foreach (var p in commun)
            {
                if (groupes.Count == 0 || Carte[groupes[^1][^1].Id] is { Notable: true } or { Keystone: true }) groupes.Add([]);
                groupes[^1].Add(p);
            }
            var valeur = new Dictionary<List<PasGuide>, double>();
            foreach (var g in groupes)
                try { var v = (await EssayerAsync([], ordre.Take(horsNiveau).Concat(g).Select(Triplet)))["values"]!; valeur[g] = (Pct(v, corrige, "TotalDPS") + Pct(v, corrige, "TotalEHP")) / g.Count; }
                catch (ErreurCalcul) { valeur[g] = 0; } // passe par un autre groupe : plus tard
            while (groupes.Count > 0)
            {
                var g = groupes.Where(g => g.Any(Relie)).OrderByDescending(g => Math.Round(valeur[g], 1)).FirstOrDefault() ?? groupes[0];
                Enfiler(g);
                groupes.Remove(g);
            }
        }

        // Point par point : ce que chacun ajoute à ce qui précède.
        var avant = corrige;
        for (int i = 0; i < ordre.Count; i++)
        {
            var p = ordre[i];
            int quand = i < horsNiveau || i - horsNiveau < libres ? 0 : niveau + 1 + i - horsNiveau - libres;
            if (quand > 100) break;
            Changement[] gains = [];
            if (i >= horsNiveau && (!loin || i < horsNiveau + 10))
                try
                {
                    var v = (await EssayerAsync(retires, ordre.Take(i + 1).Select(Triplet)))["values"]!;
                    (gains, avant) = (Ecarts(avant, v), v);
                }
                catch (ErreurCalcul e) { Journal.Noter("arbre : " + e.Message); }
            gestes.Add(new(false, Carte[p.Id], p.Jeu, quand, Carte[p.Id].Attribut ? p.Attribut ?? "Strength" : null, gains));
        }
        return (new(ParNiveau(gestes), Ecarts(repos, avant), libres, []), corrige);
    }

    private static Geste[] ParNiveau(List<Geste> l) => [.. l.OrderBy(g => g.Niveau)];
    private static (int, int, string?) Triplet(PasGuide p) => (p.Id, p.Jeu, p.Attribut);
    private static Changement[] Ecarts(JsonNode a, JsonNode b) => [.. Utiles.Select(u => new Changement(u, Lire(a, u.Cle), Lire(b, u.Cle))).Where(c => Math.Abs(c.Pourcent) >= 0.05)];

    private Dictionary<int, HashSet<int>>? voisins;
    private HashSet<int> Voisins(int id)
    {
        if (voisins is null)
        {
            voisins = Carte.Keys.ToDictionary(k => k, _ => new HashSet<int>());
            foreach (var n in Carte.Values)
                foreach (var (b, _) in n.Liens)
                    if (voisins.TryGetValue(b, out var v)) { v.Add(n.Id); voisins[n.Id].Add(b); }
        }
        return voisins[id];
    }

    // Le jeu refuse de retirer un point dont d'autres dépendent : les plus éloignés d'abord.
    private int[] DuBoutVersLeTronc(Dictionary<int, int> pris, List<int> retires, Dictionary<int, int> garde)
    {
        var distance = retires.Where(i => Voisins(i).Any(garde.ContainsKey)).ToDictionary(i => i, _ => 1);
        for (int d = 1; distance.ContainsValue(d); d++)
            foreach (int i in distance.Where(x => x.Value == d).Select(x => x.Key).ToArray())
                foreach (int v in Voisins(i).Where(v => retires.Contains(v))) distance.TryAdd(v, d + 1);
        return [.. retires.OrderByDescending(i => distance.GetValueOrDefault(i, 999)).ThenBy(i => pris[i])];
    }

    // Le guide installé dans le jeu (Build Planner) qui ressemble le plus à l'arbre actuel.
    private (string Nom, PasGuide[] Pas)? ChoisirGuide(Dictionary<int, int> pris)
    {
        string dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2", "BuildPlanner");
        if (!Directory.Exists(dossier)) return null;
        var parCle = Carte.Values.ToDictionary(n => n.Cle, n => n.Id);
        (string Nom, PasGuide[] Pas)? meilleur = null;
        int commun = 20; // en dessous, ce n'est pas un guide de ce personnage
        bool impose = Choisi is { } voulu && File.Exists(voulu);
        if (impose) commun = -1;
        fichierGuide = null;
        foreach (var f in impose ? [Choisi!] : Directory.EnumerateFiles(dossier, "*.build"))
            try
            {
                var g = JsonNode.Parse(File.ReadAllText(f))!;
                var pas = g["passives"]!.AsArray().Where(p => parCle.ContainsKey(p!["id"]!.GetValue<string>())).Select((p, rang) =>
                {
                    string t = p!["additional_text"]?.GetValue<string>() ?? "";
                    return new PasGuide(parCle[p["id"]!.GetValue<string>()], p["weapon_set"]?.GetValue<int>() ?? 0, Numero().Match(t) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 1000 + rang, Teinte().Match(t) is { Success: true } c ? Attribut(c) : null);
                }).ToArray();
                int n = pas.Count(p => pris.ContainsKey(p.Id));
                if (n > commun) (commun, fichierGuide, Auteur, meilleur) = (n, f, g["author"]?.GetValue<string>(), (g["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(f), pas));
            }
            catch (Exception e) when (e is IOException or JsonException or NullReferenceException or InvalidOperationException) { Journal.Noter("guide illisible : " + Path.GetFileName(f)); }
        Guide = meilleur?.Nom;
        return meilleur;
    }

    // Les gemmes du guide face aux vôtres, compétence par compétence.
    public async Task LireGemmesAsync()
    {
        Gemmes = [];
        if (fichierGuide is null) return;
        var noms = NomGemme().Matches(File.ReadAllText(Path.Combine(Calculs.Dossier, "Data", "Gems.lua"))).GroupBy(m => m.Groups[2].Value).ToDictionary(g => g.Key, g => g.First().Groups[1].Value);
        string? Nom(JsonNode? n) => n?["id"]?.GetValue<string>() is { } id ? noms.GetValueOrDefault(id) : null;
        var moi = new Dictionary<string, string[]>();
        foreach (var g in (await calculs.AppelerAsync("skills_get"))["groups"]!.AsArray())
        {
            var gemmes = g!["gems"]!.AsArray();
            foreach (var c in gemmes.Where(x => x!["support"]?.GetValue<bool>() != true))
                moi[c!["name"]!.GetValue<string>()] = [.. gemmes.Where(x => x!["support"]?.GetValue<bool>() == true).Select(x => x!["name"]!.GetValue<string>())];
        }
        var l = new List<EcartGemmes>();
        foreach (var s in JsonNode.Parse(File.ReadAllText(fichierGuide))!["skills"]?.AsArray() ?? [])
        {
            if (Nom(s) is not { } nom) continue;
            string[] voulus = [.. (s!["support_skills"]?.AsArray() ?? []).Select(Nom).OfType<string>()];
            if (!moi.TryGetValue(nom, out var miens)) { l.Add(new(nom, true, voulus, [])); continue; }
            if (voulus.Except(miens).Any() || miens.Except(voulus).Any() && voulus.Length > 0) l.Add(new(nom, false, [.. voulus.Except(miens)], [.. miens.Except(voulus)]));
        }
        Gemmes = [.. l];
    }

    // Le guide n'écrit que « Attribute » : la couleur dit lequel, rouge, vert ou bleu.
    private static string Attribut(Match c)
    {
        int[] v = [.. Enumerable.Range(1, 3).Select(i => int.Parse(c.Groups[i].Value))];
        return v[0] == v.Max() ? "Strength" : v[1] == v.Max() ? "Dexterity" : "Intelligence";
    }

    public static (Dictionary<int, Noeud>, double[]) LireCarte(string fichier, string classe)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(fichier));
        var r = doc.RootElement;
        var c = r.GetProperty("constants");
        double[] rayons = [.. c.GetProperty("orbitRadii").EnumerateArray().Select(e => e.GetDouble())];
        double[][] angles = [.. c.GetProperty("orbitAnglesByOrbit").EnumerateArray().Select(o => o.EnumerateArray().Select(e => e.GetDouble()).ToArray())];
        var groupes = r.GetProperty("groups").EnumerateArray().Select(g => g.ValueKind == JsonValueKind.Object ? (X: g.GetProperty("x").GetDouble(), Y: g.GetProperty("y").GetDouble()) : default).ToArray();
        var carte = new Dictionary<int, Noeud>();
        foreach (var p in r.GetProperty("nodes").EnumerateObject())
        {
            var n = p.Value;
            if (n.TryGetProperty("unlockConstraint", out _) && !n.TryGetProperty("ascendancyName", out _)) lock (conditionnels) conditionnels.Add(int.Parse(p.Name));
            bool A(string cle) => n.TryGetProperty(cle, out var v) && v.ValueKind == JsonValueKind.True;
            if (n.TryGetProperty("ascendancyName", out _) || A("isOnlyImage") || n.TryGetProperty("unlockConstraint", out _) || n.TryGetProperty("classesStart", out _)) continue;
            int g = n.GetProperty("group").GetInt32() - 1, orbite = n.GetProperty("orbit").GetInt32();
            if (g < 0 || g >= groupes.Length) continue;
            double a = angles[orbite][n.GetProperty("orbitIndex").GetInt32()];
            var source = n;
            // Certains talents changent selon la classe.
            if (n.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty(classe, out var version)) source = version;
            int id = int.Parse(p.Name);
            carte[id] = new(id, n.GetProperty("stringId").GetString()!, source.GetProperty("name").GetString()!, [.. source.GetProperty("stats").EnumerateArray().Select(s => s.GetString()!)],
                A("isNotable"), A("isKeystone"), A("isJewelSocket"), A("isAttribute"), A("isQuestReward"), groupes[g].X + Math.Sin(a) * rayons[orbite], groupes[g].Y - Math.Cos(a) * rayons[orbite], groupes[g].X, groupes[g].Y, orbite, g,
                [.. n.GetProperty("connections").EnumerateArray().Select(l => (l.GetProperty("id").GetInt32(), l.GetProperty("orbit").GetInt32()))]);
        }
        return (carte, rayons);
    }

    [GeneratedRegex(@"rgb\((\d+), (\d+), (\d+)\)>\{Attribute\} is recommended")] private static partial Regex Teinte();
    [GeneratedRegex("\\bname = \"([^\"]+)\",[^{}]*?gameId = \"([^\"]+)\"")] private static partial Regex NomGemme();
    [GeneratedRegex(@"Step #(\d+)")] private static partial Regex Numero();
}
