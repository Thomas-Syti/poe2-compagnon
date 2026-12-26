using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

// Une ligne possible sur un type de pièce, avec son identifiant sur le site de vente (lignes/equipement.json).
public sealed record LigneStuff(string Stat, string Texte, double Min, double Max, bool Plus, bool Courante)
{
    private string Propre => Texte.Replace(" (Local)", "").Replace(" (Jewel)", "");
    // « # to maximum Life » -> « Maximum Life », « #% to Fire Resistance » -> « Fire Resistance (%) ».
    public string Nom
    {
        get
        {
            bool pourcent = Propre.StartsWith("#% ");
            if (!pourcent && !(Propre.StartsWith("# to ") && !Propre.StartsWith("# to #"))) return Propre.Replace("#", "X");
            string t = pourcent ? Propre[3..] : Propre[5..];
            if (t.StartsWith("to ")) t = t[3..];
            return char.ToUpper(t[0]) + t[1..].Replace("#", "X") + (pourcent ? " (%)" : "");
        }
    }

    // La valeur d'une ligne correcte : un peu plus de la moitié du possible.
    public double Bonne => Max < 5 ? Math.Max(Min, Math.Floor(Max * 0.7 + 0.001)) : Rond(Min + (Max - Min) * 0.55);
    private static double Rond(double v) => v >= 20 ? Math.Round(v / 5) * 5 : Math.Round(v);

    // La ligne écrite comme sur un objet, avec cette valeur.
    public string Ecrire(double v) => Propre.Replace("#", v.ToString("0.##", CultureInfo.InvariantCulture)).Insert(0, Plus && !Propre.StartsWith("Adds") ? "+" : "");
}

public sealed record TypeStuff(string Groupe, string Nom, string Site, LigneStuff[] Lignes)
{
    // Les chiffres de la pièce entière : le site les compte à part des lignes.
    public (string Nom, string Cle)[] Proprietes => Groupe switch
    {
        "Armes" => Nom is "Wand" or "Staff" or "Sceptre" ? [] : [("Physical DPS", "pdps"), ("Elemental DPS", "edps"), ("Total DPS", "dps"), ("Attacks per Second", "aps"), ("Critical Hit Chance (%)", "crit")],
        "Armures" when Nom == "Quiver" => [],
        "Armures" when Nom == "Focus" => [("Energy Shield, au total", "es")],
        "Armures" => [("Armour, au total", "ar"), ("Evasion, au total", "ev"), ("Energy Shield, au total", "es"), .. Nom == "Shield" ? new[] { ("Block Chance (%)", "block") } : []],
        _ => [],
    };
}

public sealed record OffreStuff(string Nom, string Base, string Rarete, (string Texte, bool Voulue)[] Lignes, string Chiffres, string Prix, double Exalts, string Vendeur, string Age, int Niveau, string Adresse);

// L'équipement en général : on coche des lignes, on donne un budget, le moins cher d'abord. Aucun personnage.
public sealed partial class Stuff(Calculs calculs)
{
    public static readonly TypeStuff[] Types = Charger();
    public static TypeStuff Type(string nom) => Types.FirstOrDefault(t => t.Nom == nom) ?? Types[0];

    private static TypeStuff[] Charger()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Equipement.lignes.json")!;
        return JsonSerializer.Deserialize<TypeStuff[]>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    public int Vues { get; private set; }
    public string? Lien { get; private set; }

    // choix : identifiant de la ligne ou du chiffre -> minimum. manque : combien de lignes peuvent manquer.
    public async Task<OffreStuff[]> ChercherAsync(TypeStuff type, IReadOnlyDictionary<string, double> choix, int manque, int niveau, double budget, Action<string> etat)
    {
        etat($"Recherche : {type.Nom}, les moins chers d'abord...");
        Lien = null;
        string ligue = "";
        var annonces = new Dictionary<string, JsonNode>();
        for (int depart = 0; depart < 50;)
        {
            var r = await calculs.AppelerAsync("trade_search", new() { ["slot"] = "Belt", ["raw"] = true, ["pages"] = 5, ["limit"] = 17, ["offset"] = depart, ["query"] = Requete(type, choix, manque, niveau, budget) }, 240);
            ligue = r["league"]?.GetValue<string>() ?? ligue;
            Lien ??= Site.Adresse(r["link"]);
            var l = r["listings"]?.AsArray() ?? [];
            foreach (var a in l) if (a?["item"] is not null) annonces.TryAdd(a["seller"] + "|" + a["item"], a);
            depart += l.Count;
            if (l.Count == 0 || r["next_offset"] is null) break;
        }
        Vues = annonces.Count;
        var cles = type.Lignes.Where(l => choix.ContainsKey(l.Stat)).Select(l => Cle(l.Ecrire(1))).ToHashSet();
        bool resistances = choix.Keys.Any(k => k == "pseudo.pseudo_total_elemental_resistance");
        var offres = new List<OffreStuff>();
        foreach (var a in annonces.Values)
        {
            string[] t = [.. a["item"]!.GetValue<string>().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => Balise().Replace(x, ""))];
            double ex = a["exalted"]?.GetValue<double>() ?? 0;
            if (ex <= 0 || ex > budget * 1.02) continue;
            string rarete = t[0].Replace("Rarity:", "").Trim();
            bool deuxNoms = rarete.Equals("Rare", StringComparison.OrdinalIgnoreCase) || rarete.Equals("Unique", StringComparison.OrdinalIgnoreCase);
            int debut = Array.FindIndex(t, x => x.StartsWith("Implicits:"));
            var lignes = t.Skip(debut + 1).Where(x => !x.StartsWith("Rune:") && !x.StartsWith("Bonded")).Select(x => (Texte: x, Voulue: cles.Contains(Cle(x)) || resistances && ResistanceElement().IsMatch(x))).ToArray();
            string vendeur = a["seller"]?.GetValue<string>() ?? "?", monnaie = a["price"]?["currency"]?.GetValue<string>() ?? "";
            double montant = a["price"]?["amount"]?.GetValue<double>() ?? 0;
            offres.Add(new(t.ElementAtOrDefault(1) ?? "", deuxNoms ? t.ElementAtOrDefault(2) ?? "" : "", rarete, lignes, string.Join("   ", t.Take(Math.Max(debut, 0)).Where(x => Chiffre().IsMatch(x))),
                $"{montant:0.##} {monnaie}", ex, vendeur, Site.Duree(a["age"]?.GetValue<string>() ?? ""), t.FirstOrDefault(x => x.StartsWith("LevelReq:")) is { } n && int.TryParse(n[9..], out int niv) ? niv : 0, Annonce(ligue, type, vendeur, montant, monnaie)));
        }
        return [.. offres.OrderBy(o => o.Exalts).Take(40)];
    }

    // La même recherche sur le site officiel. L'outil ne contacte rien lui-même.
    public static string Page(string ligue, TypeStuff type, IReadOnlyDictionary<string, double> choix, int manque, int niveau, double budget) => Site.Recherche(ligue, Requete(type, choix, manque, niveau, budget));

    public static JsonObject Requete(TypeStuff type, IReadOnlyDictionary<string, double> choix, int manque, int niveau, double budget)
    {
        var lignes = type.Lignes.Where(l => choix.ContainsKey(l.Stat)).Select(l => (JsonNode)(choix[l.Stat] > 0 ? new JsonObject { ["id"] = l.Stat, ["value"] = new JsonObject { ["min"] = choix[l.Stat] } } : new JsonObject { ["id"] = l.Stat })).ToArray();
        int exigees = Math.Max(1, lignes.Length - manque);
        var groupe = new JsonObject { ["type"] = exigees < lignes.Length ? "count" : "and", ["filters"] = new JsonArray(lignes) };
        if (exigees < lignes.Length) groupe["value"] = new JsonObject { ["min"] = exigees };
        var filtres = Filtres(type.Site, budget, niveau);
        var chiffres = new JsonObject();
        foreach (var (_, cle) in type.Proprietes) if (choix.GetValueOrDefault(cle) is > 0 and var v) chiffres[cle] = new JsonObject { ["min"] = v };
        if (chiffres.Count > 0) filtres["equipment_filters"] = new JsonObject { ["filters"] = chiffres };
        return Demande(new JsonArray(groupe), filtres, "price", "asc");
    }

    public static JsonObject Filtres(string categorie, double budget, int niveau)
    {
        var f = new JsonObject
        {
            ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = categorie } } },
            ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["price"] = new JsonObject { ["max"] = Math.Max(1, Math.Round(budget)) } } },
        };
        if (niveau > 0) f["req_filters"] = new JsonObject { ["filters"] = new JsonObject { ["lvl"] = new JsonObject { ["max"] = niveau } } };
        return f;
    }

    public static JsonObject Demande(JsonArray stats, JsonObject filtres, string tri, string sens) => new()
    {
        ["query"] = new JsonObject { ["status"] = new JsonObject { ["option"] = "securable" }, ["stats"] = stats, ["filters"] = filtres }, // achat immédiat
        ["sort"] = new JsonObject { [tri] = sens },
    };

    // La page officielle sur ce vendeur, à ce prix, pour ce type de pièce.
    private static string Annonce(string ligue, TypeStuff type, string vendeur, double montant, string monnaie)
    {
        var f = Filtres(type.Site, 1, 0);
        f["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["account"] = new JsonObject { ["input"] = vendeur }, ["price"] = new JsonObject { ["min"] = montant, ["max"] = montant, ["option"] = monnaie } } };
        return Site.Recherche(ligue, Demande(new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray() }), f, "price", "asc"));
    }

    private static string Cle(string t) => new([.. Nombre().Replace(t.ToLowerInvariant(), "").Where(char.IsAsciiLetter)]);

    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Balise();
    [GeneratedRegex(@"\d+(\.\d+)?")] private static partial Regex Nombre();
    [GeneratedRegex(@"to (all Elemental|Fire|Cold|Lightning).*Resistance")] private static partial Regex ResistanceElement();
    [GeneratedRegex(@"^(Armour|Evasion|Energy Shield|Block|Physical DPS|Elemental DPS|Total DPS|Quality|Runic Ward|Spirit): ")] private static partial Regex Chiffre();
}
