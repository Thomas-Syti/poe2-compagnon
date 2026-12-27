using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

public sealed record LigneTablette(string Texte, string Stat, double Mini, double Maxi, int Poids, bool Propre)
{
    public bool Bonne => Poids > 0;
    // La valeur du milieu : ce que vaut une ligne ordinaire.
    public double Milieu => Maxi > 0 ? (Mini + Maxi) / 2 : 1;
}
public sealed record OffreTablette(string Nom, string Rarete, (string Texte, bool Voulue, bool Conseillee)[] Lignes, string Prix, double Exalts, string Vendeur, string Age, int Utilisations, double Note, string Adresse);

// Les bonnes tablettes au meilleur prix, d'après les annonces à achat immédiat.
public sealed partial class Tablettes(Calculs calculs)
{
    public static readonly string[] Types = ["Abyss Tablet", "Breach Tablet", "Ritual Tablet", "Delirium Tablet", "Overseer Tablet", "Irradiated Tablet", "Expedition Tablet", "Temple Tablet"];
    private static readonly JsonArray mods = Charger();

    private static JsonArray Charger()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tablets.mods.json")!;
        return JsonNode.Parse(s)!["mods"]!.AsArray();
    }

    // Les lignes possibles d'un type : les siennes d'abord, puis celles communes à toutes.
    public static LigneTablette[] Lignes(string type) =>
        [.. mods.Where(m => m!["tablet"]?.GetValue<string>() is not { } t || t == type).SelectMany(m => m!["lines"]!.AsArray().Select(l => (Propre: m["tablet"] is not null, L: l!))).Where(x => x.L["trade"] is not null)
            .Select(x => new LigneTablette(x.L["text"]!.GetValue<string>(), x.L["trade"]!.GetValue<string>(), x.L["min"]?.GetValue<double>() ?? 0, x.L["max"]?.GetValue<double>() ?? 0,
                Modules.ModuleTablettes.Poids(type, x.L["text"]!.GetValue<string>()), x.Propre)).DistinctBy(l => l.Stat).OrderByDescending(l => l.Propre).ThenByDescending(l => l.Poids)];

    public int Vues { get; private set; }
    public CancellationToken Arret { get; set; }

    // La force des lignes pour le prix. Une tablette à 5 chaos doit être moitié plus forte qu'une à 1 chaos.
    public static double Avantage(OffreTablette o) => o.Note / Math.Pow(o.Exalts + 20, 0.35);
    public string? Lien { get; private set; }

    public async Task<OffreTablette[]> ChercherAsync(string type, LigneTablette[] voulues, int auMoins, double budget, Action<string> etat)
    {
        var annonces = new Dictionary<string, JsonNode>();
        string ligue = "";
        Lien = null;
        auMoins = Math.Clamp(auMoins, 1, Math.Max(1, voulues.Length));
        // Le site ne montre que 50 annonces par recherche : par tranches de prix, les plus fortes d'abord, puis
        // une fois les moins chères. Sans tranches, celles qui valent mieux pour à peine plus resteraient cachées.
        double[] parts = [1, 0.5, 0.2, 0];
        var questions = parts.Zip(parts.Skip(1), (haut, bas) => (Mini: Math.Round(budget * bas), Maxi: Math.Max(1, Math.Round(budget * haut)), Valeur: true)).Where(q => q.Maxi > q.Mini).Append((Mini: 0, Maxi: Math.Max(1, Math.Round(budget)), Valeur: false)).ToArray();
        for (int n = 0; n < questions.Length; n++)
        {
            if (Arret.IsCancellationRequested) break;
            var q = questions[n];
            etat($"{type}, recherche {n + 1} sur {questions.Length} : {(q.Valeur ? $"les meilleures lignes de {q.Mini:0} à {q.Maxi:0} ex" : "les moins chères")}...");
            try
            {
                for (int depart = 0; depart < 50;)
                {
                    var r = await calculs.AppelerAsync("trade_search", new() { ["slot"] = "Belt", ["raw"] = true, ["pages"] = 5, ["limit"] = 25, ["offset"] = depart, ["query"] = Requete(type, voulues, auMoins, q.Maxi, q.Mini, q.Valeur) }, 240);
                    ligue = r["league"]?.GetValue<string>() ?? ligue;
                    Lien ??= Site.Adresse(r["link"]);
                    var l = r["listings"]?.AsArray() ?? [];
                    foreach (var a in l) if (a?["item"] is not null) annonces.TryAdd(a["seller"] + "|" + a["item"], a);
                    depart += l.Count;
                    if (l.Count == 0 || r["next_offset"] is null) break;
                }
            }
            // Pause demandée par le site, ou recherche refusée : on fait avec ce qui est déjà lu.
            catch (ErreurCalcul e) when (annonces.Count > 0 || n < questions.Length - 1 && !e.Message.Contains("wait") && !e.Message.Contains("connecté")) { Journal.Noter($"tablettes, {type} : {e.Message}"); if (e.Message.Contains("wait")) break; }
        }
        Vues = annonces.Count;
        return Classer(type, voulues, auMoins, budget, annonces.Values, ligue);
    }

    // Les annonces lues, de la meilleure à la moins bonne pour son prix.
    public static OffreTablette[] Classer(string type, LigneTablette[] voulues, int auMoins, double budget, IReadOnlyCollection<JsonNode> annonces, string ligue)
    {
        var offres = new List<OffreTablette>();
        var connues = Lignes(type);
        Taux.Verifier(annonces);
        foreach (var a in annonces)
        {
            string[] t = [.. a["item"]!.GetValue<string>().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => Balise().Replace(x, ""))];
            int reste = t.Select(x => Reste().Match(x)).FirstOrDefault(m => m.Success) is { } u ? int.Parse(u.Groups[1].Value) : 0;
            double ex = Taux.Exalts(a);
            if (reste < 5 || ex <= 0 || ex > budget * 1.02) continue;
            int debut = Array.FindIndex(t, x => x.StartsWith("Implicits:"));
            var lignes = t.Skip(debut + 1).Where(x => !Reste().IsMatch(x) && !x.StartsWith("Adds ")).Select(x => (Texte: x, Note: Valoir(x, connues, voulues))).ToArray();
            double note = lignes.Sum(x => x.Note);
            if (lignes.Count(x => x.Note > 0) < auMoins) continue;
            string vendeur = a["seller"]?.GetValue<string>() ?? "?";
            double montant = a["price"]?["amount"]?.GetValue<double>() ?? 0;
            string monnaie = a["price"]?["currency"]?.GetValue<string>() ?? "";
            offres.Add(new(t.ElementAtOrDefault(1) == type ? type : $"{t.ElementAtOrDefault(1)}", t[0].Replace("Rarity:", "").Trim(), [.. lignes.OrderByDescending(x => x.Note).Select(x => (x.Texte, x.Note > 0, Reconnaitre(x.Texte, connues) is { Bonne: true }))],
                $"{montant:0.##} {monnaie}", ex, vendeur, Site.Duree(a["age"]?.GetValue<string>() ?? ""), reste, note * Math.Min(1, reste / 10.0), Site.Annonce(ligue, type, vendeur, montant, monnaie, null, Precis(lignes.Select(x => x.Texte), connues))));
        }
        // On en achète plusieurs à la fois : aucune n'est cachée, même battue par une autre.
        return [.. offres.OrderByDescending(Avantage).Take(25)];
    }

    // Les lignes de cette tablette, avec leurs valeurs exactes : un vendeur en a souvent plusieurs au même prix.
    private static JsonArray Precis(IEnumerable<string> lignes, LigneTablette[] connues)
    {
        var l = new JsonArray();
        foreach (var ligne in lignes)
        {
            if (Reconnaitre(ligne, connues) is not { } c) continue;
            var f = new JsonObject { ["id"] = c.Stat };
            // « slower », « reduced » : le site compte ces valeurs en négatif, on ne filtre que la présence.
            if (c.Texte.Contains('#') && !c.Texte.Contains("slower") && !c.Texte.Contains("reduced") && Nombre().Match(ligne) is { Success: true } m)
            {
                double v = double.Parse(m.Value, CultureInfo.InvariantCulture);
                f["value"] = new JsonObject { ["min"] = v, ["max"] = v };
            }
            l.Add(f);
        }
        return l;
    }

    // Quelle ligne connue est-ce ? Parmi toutes, sinon une ligne voisine passerait pour elle.
    private static LigneTablette? Reconnaitre(string ligne, LigneTablette[] connues)
    {
        string cle = Cle(ligne);
        return connues.Select(c => (C: c, D: Poe2Pricer.Core.TitleReader.Distance(cle, Cle(c.Texte)))).OrderBy(x => x.D).FirstOrDefault() is ({ } c, <= 4) ? c : null;
    }

    // Une ligne compte son poids, un peu moins au minimum possible et un peu plus au maximum. Cochée par le
    // joueur sans être de la liste : comme un petit plus.
    public static double Valoir(string ligne, LigneTablette[] connues, LigneTablette[] voulues)
    {
        if (Reconnaitre(ligne, connues) is not { } v || !voulues.Contains(v)) return 0;
        return Math.Max(1, v.Poids) * (Nombre().Match(ligne) is { Success: true } m && v.Maxi > v.Mini ? 0.7 + 0.6 * Math.Clamp((double.Parse(m.Value, CultureInfo.InvariantCulture) - v.Mini) / (v.Maxi - v.Mini), 0, 1) : 1);
    }

    private static string Cle(string t) => new([.. Nombre().Replace(t.ToLowerInvariant().Replace("#", ""), "").Replace(" an ", " ").Where(char.IsAsciiLetter)]);

    public static string Page(string ligue, string type, LigneTablette[] voulues, int auMoins, double budget) => Site.Recherche(ligue, Requete(type, voulues, Math.Clamp(auMoins, 1, Math.Max(1, voulues.Length)), budget));

    // valeur : les lignes les plus fortes d'abord, au lieu des moins chères.
    private static JsonObject Requete(string type, LigneTablette[] voulues, int auMoins, double budget, double mini = 0, bool valeur = false)
    {
        var q = new JsonObject
        {
        ["query"] = new JsonObject
        {
            ["status"] = new JsonObject { ["option"] = "securable" },
            ["type"] = type,
            ["stats"] = new JsonArray(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = auMoins }, ["filters"] = new JsonArray([.. voulues.Select(v => (JsonNode)new JsonObject { ["id"] = v.Stat })]) },
                // Une tablette presque finie se vend une misère : seulement celles qui ont toutes leurs utilisations.
                new JsonObject { ["type"] = "and", ["filters"] = new JsonArray(new JsonObject { ["id"] = "pseudo.pseudo_number_of_uses_remaining", ["value"] = new JsonObject { ["min"] = 10 } }) }),
            ["filters"] = new JsonObject { ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["price"] = new JsonObject { ["max"] = Math.Max(1, Math.Round(budget)) } } } },
        },
        ["sort"] = new JsonObject { ["price"] = "asc" },
        };
        if (mini > 0) q["query"]!["filters"]!["trade_filters"]!["filters"]!["price"]!["min"] = mini;
        if (!valeur) return q;
        // Le site compte « reduced » et « slower » en négatif : leur poids aussi.
        q["query"]!["stats"]!.AsArray().Insert(0, new JsonObject { ["type"] = "weight", ["value"] = new JsonObject { ["min"] = 0 }, ["filters"] = new JsonArray([.. voulues.Select(v => (JsonNode)new JsonObject { ["id"] = v.Stat, ["value"] = new JsonObject { ["weight"] = (v.Texte.Contains("reduced") || v.Texte.Contains("slower") ? -1 : 1) * Math.Max(0.01, Math.Round(10 * Math.Max(1, v.Poids) / v.Milieu, 2)) } })]) });
        q["sort"] = new JsonObject { ["statgroup.0"] = "desc" };
        return q;
    }

    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Balise();
    [GeneratedRegex(@"(\d+) uses? remaining")] private static partial Regex Reste();
    [GeneratedRegex(@"\d+(\.\d+)?")] private static partial Regex Nombre();
}

// Le site de vente officiel, ouvert dans le navigateur du joueur. Le voyage chez le vendeur reste son
// clic à lui, sur « Travel to Hideout » : les règles du jeu interdisent aux outils de le déclencher.
public static class Site
{
    public static string? Adresse(JsonNode? n) => n?.GetValue<string>() is { } t && t.StartsWith("https://www.pathofexile.com/trade2/", StringComparison.Ordinal) ? t : null;
    public static string Duree(string a) => a.Replace("under an hour", "moins d'une heure").Replace("days", "jours").Replace("day", "jour").Replace("hours", "heures").Replace("hour", "heure").Replace("weeks", "semaines").Replace("week", "semaine").Replace("months", "mois").Replace("month", "mois");

    public static string Recherche(string ligue, JsonObject demande) => $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(ligue)}?q={Uri.EscapeDataString(demande.ToJsonString())}";

    // La recherche qui ne montre que les annonces de ce vendeur, à ce prix, pour ce type d'objet.
    public static string Annonce(string ligue, string type, string vendeur, double montant, string monnaie, string? unique = null, JsonArray? lignes = null)
    {
        var q = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = "securable" }, ["type"] = type, ["stats"] = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = lignes ?? [] }),
                ["filters"] = new JsonObject { ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["account"] = new JsonObject { ["input"] = vendeur }, ["price"] = new JsonObject { ["min"] = montant, ["max"] = montant, ["option"] = monnaie } } } },
            },
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
        if (unique is not null) q["query"]!["name"] = unique;
        return $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(ligue)}?q={Uri.EscapeDataString(q.ToJsonString())}";
    }
}
