using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

public sealed record OffreWaystone(string Nom, string Rarete, int Tier, Dictionary<string, int> Chiffres, int? Retours, (string Texte, int Risque)[] Dangers, string Prix, double Exalts, string Vendeur, string Age, double Note, string Adresse);

// Les meilleures waystones au meilleur prix, d'après les annonces à achat immédiat.
public sealed partial class Waystones(Calculs calculs)
{
    // Le nom de chaque chiffre sur le site, et une bonne valeur courante : elle vaut 1 point.
    private static readonly Dictionary<string, (string Site, double Bon, double Poids)> Champs = new()
    {
        ["Monster Effectiveness"] = ("map_magic_monsters", 40, 1), ["Monster Rarity"] = ("map_rare_monsters", 60, 1), ["Pack Size"] = ("map_packsize", 20, 1), ["Item Rarity"] = ("map_iir", 40, 1), ["Waystone Drop Chance"] = ("map_bonus", 100, 0.4),
    };

    public int Vues { get; private set; }
    public CancellationToken Arret { get; set; }
    public string? Lien { get; private set; }

    public async Task<OffreWaystone[]> ChercherAsync(int tier, IReadOnlyDictionary<string, int> minis, int retours, string[] sauf, double budget, Action<string> etat)
    {
        etat($"Recherche de waystones T{tier}...");
        Lien = null;
        string ligue = "";
        var annonces = new Dictionary<string, JsonNode>();
        // D'abord ce qui est demandé, puis un cran au-dessus : le site rend les moins chères, et une bien
        // meilleure ne coûte souvent que quelques exalts de plus.
        var hauts = minis.Where(m => m.Value > 0).ToDictionary(m => m.Key, m => (int)Math.Ceiling(m.Value * 1.35));
        foreach (var vise in hauts.Count > 0 ? new[] { minis, hauts } : [minis])
            for (int depart = 0; depart < 50;)
            {
                var r = await calculs.SiteAsync(new() { ["slot"] = "Belt", ["raw"] = true, ["pages"] = 5, ["limit"] = 25, ["offset"] = depart, ["query"] = Requete(tier, vise, retours, sauf, budget) }, etat, Arret);
                ligue = r["league"]?.GetValue<string>() ?? ligue;
                Lien ??= Site.Adresse(r["link"]);
                var l = r["listings"]?.AsArray() ?? [];
                foreach (var a in l) if (a?["item"] is not null) annonces.TryAdd(a["seller"] + "|" + a["item"], a);
                depart += l.Count;
                if (l.Count == 0 || r["next_offset"] is null) break;
            }
        Vues = annonces.Count;
        var offres = new List<OffreWaystone>();
        Taux.Verifier(annonces.Values);
        foreach (var a in annonces.Values)
        {
            string[] t = [.. a["item"]!.GetValue<string>().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => Balise().Replace(x, ""))];
            double ex = Taux.Exalts(a);
            if (ex <= 0 || ex > budget * 1.02) continue;
            var chiffres = Recherche.Chiffres.ToDictionary(c => c, c => Valeur(t, c) ?? 0);
            double note = Champs.Sum(c => c.Value.Poids * chiffres[c.Key] / c.Value.Bon * (minis.GetValueOrDefault(c.Key) > 0 ? 1.5 : 1));
            var dangers = t.Skip(Array.FindIndex(t, x => x.StartsWith("Implicits:")) + 1).Select(Danger).Where(d => d.Risque > 0).OrderByDescending(d => d.Risque).ToArray();
            string vendeur = a["seller"]?.GetValue<string>() ?? "?", monnaie = a["price"]?["currency"]?.GetValue<string>() ?? "";
            double montant = a["price"]?["amount"]?.GetValue<double>() ?? 0;
            offres.Add(new(t.ElementAtOrDefault(1) ?? "", t[0].Replace("Rarity:", "").Trim(), tier, chiffres, Valeur(t, "Revives Available"), dangers, $"{montant:0.##} {monnaie}", ex, vendeur, Site.Duree(a["age"]?.GetValue<string>() ?? ""),
                note, Adresse(ligue, tier, vendeur, montant, monnaie, chiffres)));
        }
        // Ce que la map rapporte pour son prix ; chaque gros danger la fait reculer un peu.
        return [.. offres.OrderByDescending(o => (o.Note - 0.25 * o.Dangers.Count(d => d.Risque == 2)) / Math.Log(o.Exalts + 12)).ThenBy(o => o.Exalts).Take(25)];
    }

    // La même recherche, ouverte sur le site officiel : le moins cher d'abord. L'outil ne contacte rien lui-même.
    public static string Page(string ligue, int tier, IReadOnlyDictionary<string, int> minis, int retours, string[] sauf, double budget) => Site.Recherche(ligue, Requete(tier, minis, retours, sauf, budget));

    private static int? Valeur(string[] t, string nom) => t.FirstOrDefault(x => x.StartsWith(nom + ":", StringComparison.OrdinalIgnoreCase)) is { } l && Nombre().Match(l) is { Success: true } m ? int.Parse(m.Value) : null;

    // 2 : à craindre, 1 : à savoir, 0 : sans danger particulier.
    public static (string Texte, int Risque) Danger(string ligne)
    {
        string cle = Cle(ligne);
        if (cle.Length < 8 || Recherche.Lignes.Select(l => (l, D: Poe2Pricer.Core.TitleReader.Distance(cle, Cle(l.Texte)))).MinBy(x => x.D) is not ({ } l, <= 3)) return ("", 0);
        return Modules.ModuleWaystones.Avis(l.Stat, Nombre().Match(ligne) is { Success: true } m ? int.Parse(m.Value) : null);
    }

    private static string Cle(string t) => new([.. Nombre().Replace(t.ToLowerInvariant().Replace("#", ""), "").Where(char.IsAsciiLetter)]);

    private static JsonObject Filtres(int tier, IEnumerable<(string Site, int Mini, int? Maxi)> chiffres, int retours)
    {
        var f = new JsonObject { ["map_tier"] = new JsonObject { ["min"] = tier, ["max"] = tier } };
        foreach (var (site, mini, maxi) in chiffres) f[site] = maxi is { } x ? new JsonObject { ["min"] = mini, ["max"] = x } : new JsonObject { ["min"] = mini };
        if (retours > 0) f["map_revives"] = new JsonObject { ["min"] = retours };
        return new() { ["filters"] = f };
    }

    private static JsonObject Requete(int tier, IReadOnlyDictionary<string, int> minis, int retours, string[] sauf, double budget)
    {
        var stats = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray() });
        string[] non = [.. sauf.Select(s => Recherche.Lignes.FirstOrDefault(l => l.Stat == s)?.Site).OfType<string>().Distinct()];
        if (non.Length > 0) stats.Add(new JsonObject { ["type"] = "not", ["filters"] = new JsonArray([.. non.Select(i => (JsonNode)new JsonObject { ["id"] = i })]) });
        return new()
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = "securable" },
                ["stats"] = stats,
                ["filters"] = new JsonObject
                {
                    ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = "map.waystone" } } },
                    ["map_filters"] = Filtres(tier, Champs.Where(c => minis.GetValueOrDefault(c.Key) > 0).Select(c => (c.Value.Site, minis[c.Key], (int?)null)), retours),
                    ["misc_filters"] = new JsonObject { ["filters"] = new JsonObject { ["identified"] = new JsonObject { ["option"] = "true" } } },
                    ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["price"] = new JsonObject { ["max"] = Math.Max(1, Math.Round(budget)) } } },
                },
            },
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
    }

    // La page officielle qui ne montre que cette waystone : même vendeur, même prix, mêmes chiffres.
    private static string Adresse(string ligue, int tier, string vendeur, double montant, string monnaie, Dictionary<string, int> chiffres)
    {
        var q = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = "securable" }, ["stats"] = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray() }),
                ["filters"] = new JsonObject
                {
                    ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = "map.waystone" } } },
                    ["map_filters"] = Filtres(tier, Champs.Where(c => chiffres[c.Key] > 0).Select(c => (c.Value.Site, chiffres[c.Key], (int?)chiffres[c.Key])), 0),
                    ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["account"] = new JsonObject { ["input"] = vendeur }, ["price"] = new JsonObject { ["min"] = montant, ["max"] = montant, ["option"] = monnaie } } },
                },
            },
            ["sort"] = new JsonObject { ["price"] = "asc" },
        };
        return $"https://www.pathofexile.com/trade2/search/poe2/{Uri.EscapeDataString(ligue)}?q={Uri.EscapeDataString(q.ToJsonString())}";
    }

    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Balise();
    [GeneratedRegex(@"\d+")] private static partial Regex Nombre();
}
