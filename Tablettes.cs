using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

public sealed record LigneTablette(string Texte, string Stat, double Mini, double Maxi, bool Bonne, bool Propre);
public sealed record OffreTablette(string Nom, string Rarete, (string Texte, bool Bonne)[] Lignes, string Prix, double Exalts, string Vendeur, string Age, int Utilisations, double Note, string Adresse);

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
                Modules.ModuleTablettes.EstRecherchee(x.L["text"]!.GetValue<string>()), x.Propre)).DistinctBy(l => l.Stat).OrderByDescending(l => l.Propre).ThenByDescending(l => l.Bonne)];

    public int Vues { get; private set; }
    public string? Lien { get; private set; }

    public async Task<OffreTablette[]> ChercherAsync(string type, LigneTablette[] voulues, int auMoins, double budget, Action<string> etat)
    {
        var annonces = new Dictionary<string, JsonNode>();
        string ligue = "";
        Lien = null;
        auMoins = Math.Clamp(auMoins, 1, Math.Max(1, voulues.Length));
        // D'abord ce qui est demandé, puis une ligne de plus : souvent à peine plus cher.
        foreach (int n in new[] { auMoins, Math.Min(auMoins + 1, voulues.Length) }.Distinct())
        {
            etat($"Recherche de {type} avec {n} bonne{(n > 1 ? "s" : "")} ligne{(n > 1 ? "s" : "")}...");
            for (int depart = 0; depart < 50;)
            {
                var r = await calculs.AppelerAsync("trade_search", new() { ["slot"] = "Belt", ["raw"] = true, ["pages"] = 5, ["limit"] = 25, ["offset"] = depart, ["query"] = Requete(type, voulues, n, budget) }, 240);
                ligue = r["league"]?.GetValue<string>() ?? ligue;
                Lien ??= Site.Adresse(r["link"]);
                var l = r["listings"]?.AsArray() ?? [];
                foreach (var a in l) if (a?["item"] is not null) annonces.TryAdd(a["seller"] + "|" + a["item"], a);
                depart += l.Count;
                if (l.Count == 0 || r["next_offset"] is null) break;
            }
        }
        Vues = annonces.Count;
        var offres = new List<OffreTablette>();
        var connues = Lignes(type);
        foreach (var a in annonces.Values)
        {
            string[] t = [.. a["item"]!.GetValue<string>().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => Balise().Replace(x, ""))];
            int reste = t.Select(x => Reste().Match(x)).FirstOrDefault(m => m.Success) is { } u ? int.Parse(u.Groups[1].Value) : 0;
            double ex = a["exalted"]?.GetValue<double>() ?? 0;
            if (reste < 5 || ex <= 0 || ex > budget * 1.02) continue;
            int debut = Array.FindIndex(t, x => x.StartsWith("Implicits:"));
            var lignes = t.Skip(debut + 1).Where(x => !Reste().IsMatch(x) && !x.StartsWith("Adds ")).Select(x => (Texte: x, Note: Valoir(x, voulues))).ToArray();
            double note = lignes.Sum(x => x.Note);
            if (note <= 0) continue;
            string vendeur = a["seller"]?.GetValue<string>() ?? "?";
            double montant = a["price"]?["amount"]?.GetValue<double>() ?? 0;
            string monnaie = a["price"]?["currency"]?.GetValue<string>() ?? "";
            offres.Add(new(t.ElementAtOrDefault(1) == type ? type : $"{t.ElementAtOrDefault(1)}", t[0].Replace("Rarity:", "").Trim(), [.. lignes.OrderByDescending(x => x.Note).Select(x => (x.Texte, x.Note > 0))],
                $"{montant:0.##} {monnaie}", ex, vendeur, Site.Duree(a["age"]?.GetValue<string>() ?? ""), reste, note * Math.Min(1, reste / 10.0), Site.Annonce(ligue, type, vendeur, montant, monnaie, null, Precis(lignes.Select(x => x.Texte), connues))));
        }
        // Le nombre de bonnes lignes pour le prix : à qualité égale, la moins chère d'abord.
        return [.. offres.OrderByDescending(o => o.Note / Math.Log(o.Exalts + 25)).ThenBy(o => o.Exalts).Take(25)];
    }

    // Les lignes de cette tablette, avec leurs valeurs exactes : un vendeur en a souvent plusieurs au même prix.
    private static JsonArray Precis(IEnumerable<string> lignes, LigneTablette[] connues)
    {
        var l = new JsonArray();
        foreach (var ligne in lignes)
        {
            string cle = Cle(ligne);
            if (connues.Select(c => (c, D: Poe2Pricer.Core.TitleReader.Distance(cle, Cle(c.Texte)))).MinBy(x => x.D) is not ({ } c, <= 4)) continue;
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

    // Une bonne ligne compte 1, plus une part selon sa valeur entre le minimum et le maximum possibles.
    private static double Valoir(string ligne, LigneTablette[] voulues)
    {
        string cle = Cle(ligne);
        foreach (var v in voulues)
            if (Poe2Pricer.Core.TitleReader.Distance(cle, Cle(v.Texte)) <= 4)
                return 1 + (Nombre().Match(ligne) is { Success: true } m && v.Maxi > v.Mini ? 0.6 * Math.Clamp((double.Parse(m.Value, CultureInfo.InvariantCulture) - v.Mini) / (v.Maxi - v.Mini), 0, 1) : 0.3);
        return 0;
    }

    private static string Cle(string t) => new([.. Nombre().Replace(t.ToLowerInvariant().Replace("#", ""), "").Replace(" an ", " ").Where(char.IsAsciiLetter)]);

    public static string Page(string ligue, string type, LigneTablette[] voulues, int auMoins, double budget) => Site.Recherche(ligue, Requete(type, voulues, Math.Clamp(auMoins, 1, Math.Max(1, voulues.Length)), budget));

    private static JsonObject Requete(string type, LigneTablette[] voulues, int auMoins, double budget) => new()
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
