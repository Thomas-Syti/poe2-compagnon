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
    public CancellationToken Arret { get; set; }
    public string? Lien { get; private set; }

    // choix : identifiant de la ligne ou du chiffre -> minimum. manque : combien de lignes peuvent manquer.
    public async Task<OffreStuff[]> ChercherAsync(TypeStuff type, IReadOnlyDictionary<string, double> choix, int manque, int niveau, double budget, Plus plus, Action<string> etat)
    {
        etat($"Recherche : {type.Nom}, les moins chers d'abord...");
        Lien = null;
        string ligue = "";
        var annonces = new Dictionary<string, JsonNode>();
        for (int depart = 0; depart < 50;)
        {
            var r = await calculs.SiteAsync(new() { ["slot"] = "Belt", ["raw"] = true, ["pages"] = 5, ["limit"] = 17, ["offset"] = depart, ["query"] = Requete(type, choix, manque, niveau, budget, plus) }, etat, Arret);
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
        Taux.Verifier(annonces.Values);
        foreach (var a in annonces.Values)
        {
            string[] t = [.. a["item"]!.GetValue<string>().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => Balise().Replace(x, ""))];
            double ex = Taux.Exalts(a);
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
    public static string Page(string ligue, TypeStuff type, IReadOnlyDictionary<string, double> choix, int manque, int niveau, double budget, Plus plus) => Site.Recherche(ligue, Requete(type, choix, manque, niveau, budget, plus));

    public static JsonObject Requete(TypeStuff type, IReadOnlyDictionary<string, double> choix, int manque, int niveau, double budget, Plus? plus = null)
    {
        var lignes = type.Lignes.Where(l => choix.ContainsKey(l.Stat)).Select(l => (JsonNode)(choix[l.Stat] > 0 ? new JsonObject { ["id"] = l.Stat, ["value"] = new JsonObject { ["min"] = choix[l.Stat] } } : new JsonObject { ["id"] = l.Stat })).ToArray();
        int exigees = Math.Max(1, lignes.Length - manque);
        var groupe = new JsonObject { ["type"] = exigees < lignes.Length ? "count" : "and", ["filters"] = new JsonArray(lignes) };
        if (exigees < lignes.Length) groupe["value"] = new JsonObject { ["min"] = exigees };
        var filtres = Filtres(type.Site, budget, niveau, plus);
        var chiffres = new JsonObject();
        foreach (var (_, cle) in type.Proprietes) if (choix.GetValueOrDefault(cle) is > 0 and var v) chiffres[cle] = new JsonObject { ["min"] = v };
        Chiffrer(filtres, chiffres);
        return Demande(new JsonArray(groupe), filtres, "price", "asc", plus?.Nom is { Length: > 0 } n ? n : plus?.Filtres.Nom);
    }

    // Les filtres du joueur, avec le budget minimum en exalts, et le budget tel qu'il l'a écrit.
    public sealed record Plus(FiltresAchat Filtres, double Mini = 0, string Nom = "", double Brut = 0, string Devise = "");

    // Tous les filtres du site qui ont un sens pour une pièce d'équipement. Choix : nom affiché -> valeur du site.
    public sealed record FiltreSite(string Titre, string Cle, string Groupe, string Nom, (string Nom, string Valeur)[]? Choix = null);
    private static readonly (string, string)[] OuiNon = [("Oui", "true"), ("Non", "false")];
    public static FiltreSite[] FiltresPour(TypeStuff type)
    {
        bool arme = type.Groupe == "Armes", armure = type.Groupe == "Armures" && type.Nom != "Quiver";
        const string piece = "La pièce entière", objet = "L'objet", port = "Demandé pour la porter", vente = "L'annonce";
        List<FiltreSite> l = [];
        void E(string cle, string nom) => l.Add(new(piece, cle, "equipment_filters", nom));
        if (arme && type.Nom is not ("Wand" or "Staff" or "Sceptre")) { E("dps", "Total DPS"); E("pdps", "Physical DPS"); E("edps", "Elemental DPS"); E("damage", "Damage"); E("aps", "Attacks per Second"); E("crit", "Critical Hit Chance (%)"); }
        if (type.Nom == "Crossbow") E("reload_time", "Reload Time");
        if (armure) { E("ar", "Armour"); E("ev", "Evasion"); E("es", "Energy Shield"); E("ward", "Runic Ward"); }
        if (type.Nom == "Shield") E("block", "Block Chance (%)");
        if (type.Nom is "Sceptre" or "Body Armour") E("spirit", "Spirit");
        if (armure || arme) { E("rune_sockets", "Sockets pour runes"); E("total_augment_sockets", "Sockets, toutes"); }
        l.AddRange([new(objet, "ilvl", "type_filters", "Item Level"), new(objet, "quality", "type_filters", "Quality (%)"),
            new(objet, "rarity", "type_filters", "Rareté", [("Sans les uniques", "nonunique"), ("Uniques", "unique"), ("Rares", "rare"), ("Magiques", "magic"), ("Normales", "normal")]),
            new(objet, "corrupted", "misc_filters", "Corrupted", OuiNon), new(objet, "twice_corrupted", "misc_filters", "Twice Corrupted", OuiNon), new(objet, "fractured_item", "misc_filters", "Fractured", OuiNon), new(objet, "crafted", "misc_filters", "Crafted", OuiNon),
            new(objet, "desecrated", "misc_filters", "Desecrated", OuiNon), new(objet, "veiled", "misc_filters", "Unrevealed", OuiNon), new(objet, "sanctified", "misc_filters", "Sanctified", OuiNon), new(objet, "mirrored", "misc_filters", "Mirrored", OuiNon),
            new(objet, "identified", "misc_filters", "Identified", OuiNon), new(objet, "mutated", "misc_filters", "Vaal Unique", OuiNon), new(objet, "foreseeing", "misc_filters", "Foreseeing", OuiNon),
            new(port, "lvl", "req_filters", "Level"), new(port, "str", "req_filters", "Strength"), new(port, "dex", "req_filters", "Dexterity"), new(port, "int", "req_filters", "Intelligence"),
            new(vente, "indexed", "trade_filters", "Mise en vente depuis moins de", [("1 heure", "1hour"), ("3 heures", "3hours"), ("12 heures", "12hours"), ("1 jour", "1day"), ("3 jours", "3days"), ("1 semaine", "1week"), ("2 semaines", "2weeks"), ("1 mois", "1month")]),
            new(vente, "collapse", "trade_filters", "Une seule annonce par vendeur", [("Oui", "true")])]);
        return [.. l];
    }
    private static readonly Dictionary<string, FiltreSite> TousFiltres = Types.SelectMany(FiltresPour).DistinctBy(f => f.Cle).ToDictionary(f => f.Cle);

    // Une borne pour le site ; null si rien n'est demandé.
    public static JsonObject? Borne(double? mini, double? maxi)
    {
        var b = new JsonObject();
        if (mini is { } a) b["min"] = a;
        if (maxi is { } z) b["max"] = z;
        return b.Count > 0 ? b : null;
    }

    private static JsonObject Groupe(JsonObject f, string groupe)
    {
        if (f[groupe]?["filters"] is not JsonObject g) f[groupe] = new JsonObject { ["filters"] = g = [] };
        return g;
    }

    // Ajoute des chiffres de pièce à ceux déjà demandés ; ceux du joueur passent avant.
    public static void Chiffrer(JsonObject filtres, JsonObject chiffres)
    {
        if (chiffres.Count == 0) return;
        var g = Groupe(filtres, "equipment_filters");
        foreach (var (k, v) in chiffres) if (!g.ContainsKey(k)) g[k] = v?.DeepClone();
    }

    public static JsonObject Filtres(string categorie, double budget, int niveau, Plus? plus = null)
    {
        var f = Filtres(categorie, budget, niveau);
        if (plus is null) return f;
        var x = plus.Filtres;
        // Seulement ceux qui existent pour cette pièce : un Block Chance gardé d'un bouclier viderait les bottes.
        var permis = Types.Where(t => t.Site == categorie).SelectMany(FiltresPour).Select(p => p.Cle).ToHashSet();
        foreach (var (cle, b) in x.Bornes) if (permis.Contains(cle) && TousFiltres.TryGetValue(cle, out var q) && Borne(b.ElementAtOrDefault(0), b.ElementAtOrDefault(1)) is { } borne) Groupe(f, q.Groupe)[cle] = borne;
        foreach (var (cle, v) in x.Options) if (permis.Contains(cle) && TousFiltres.TryGetValue(cle, out var q) && q.Choix?.FirstOrDefault(c => c.Nom == v).Valeur is { } valeur) Groupe(f, q.Groupe)[cle] = new JsonObject { ["option"] = valeur };
        var vente = f["trade_filters"]!["filters"]!.AsObject();
        if (x.Vendeur != "") vente["account"] = new JsonObject { ["input"] = x.Vendeur };
        if (x.MemeMonnaie && plus.Brut > 0) vente["price"] = new JsonObject { ["max"] = plus.Brut, ["option"] = plus.Devise };
        if (x.BudgetMini > 0) vente["price"]!["min"] = x.MemeMonnaie ? (double)x.BudgetMini : Math.Round(plus.Mini);
        return f;
    }

    // ---- Toutes les lignes que le site connaît, par famille : 9 500. ----

    public static readonly (string Cle, string Nom)[] Familles = [("explicit", ""), ("pseudo", "au total"), ("implicit", "Implicit"), ("rune", "rune"), ("fractured", "Fractured"), ("desecrated", "Desecrated"), ("crafted", "Crafted"), ("enchant", "Enchant"), ("skill", "Skill")];
    private static readonly Lazy<Dictionary<string, LigneStuff>> site = new(() =>
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Site.lignes.json")!;
        var l = new Dictionary<string, LigneStuff>();
        foreach (var (famille, lignes) in JsonNode.Parse(s)!.AsObject()) foreach (var x in lignes!.AsArray()) l.TryAdd($"{famille}.{x![0]}", new($"{famille}.{x[0]}", x[1]!.GetValue<string>().TrimStart('+'), 0, 0, false, false));
        return l;
    });
    public static string Famille(string stat) => Familles.FirstOrDefault(f => stat.StartsWith(f.Cle + ".")).Nom ?? "";
    public static LigneStuff? Ligne(TypeStuff type, string stat) => type.Lignes.FirstOrDefault(l => l.Stat == stat) ?? site.Value.GetValueOrDefault(stat);

    // Celles qui contiennent tous les mots cherchés : d'abord celles de cette pièce, puis les autres familles.
    public static LigneStuff[] Trouver(TypeStuff type, string mots, IReadOnlySet<string> deja, int combien)
    {
        var m = mots.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Va(LigneStuff l) => !deja.Contains(l.Stat) && m.All(x => (l.Nom + " " + l.Texte + " " + Famille(l.Stat)).Contains(x, StringComparison.OrdinalIgnoreCase));
        var siennes = type.Lignes.Where(Va).ToArray();
        var connues = type.Lignes.Select(l => l.Stat).ToHashSet();
        return [.. siennes.Concat(site.Value.Values.Where(l => !connues.Contains(l.Stat) && Va(l)).OrderBy(l => Array.FindIndex(Familles, f => l.Stat.StartsWith(f.Cle + ".")) is 0 ? 99 : Array.FindIndex(Familles, f => l.Stat.StartsWith(f.Cle + "."))).ThenBy(l => l.Texte.Length)).Take(combien)];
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

    public static JsonObject Demande(JsonArray stats, JsonObject filtres, string tri, string sens, string? nom = null)
    {
        var q = new JsonObject { ["status"] = new JsonObject { ["option"] = "securable" }, ["stats"] = stats, ["filters"] = filtres }; // achat immédiat
        if (nom?.Trim() is { Length: > 0 } n) q["term"] = n;
        return new() { ["query"] = q, ["sort"] = new JsonObject { [tri] = sens } };
    }

    // Des choix tout faits : une première ligne qui fait le modèle, puis celles qui vont avec, si la pièce peut les avoir.
    private static readonly (string Nom, string[] Coeur, string[] Avec)[] Modeles =
    [
        ("Life et résistances", ["# to maximum Life"], ["#% increased Movement Speed", "#% total Elemental Resistance", "#% to Chaos Resistance"]),
        ("Energy Shield", ["# to maximum Energy Shield", "#% increased maximum Energy Shield", "#% increased Energy Shield"], ["#% increased Movement Speed", "#% total Elemental Resistance"]),
        ("Attaques", ["Adds # to # Physical Damage to Attacks", "#% increased Attack Speed", "# to Level of all Melee Skills", "# to Level of all Attack Skills", "#% increased Physical Damage"], ["#% increased Critical Hit Chance", "#% increased Critical Damage Bonus", "# to maximum Life"]),
        ("Sorts", ["# to Level of all Spell Skills", "#% increased Spell Damage", "#% increased Cast Speed"], ["#% increased Critical Hit Chance for Spells", "# to maximum Mana"]),
        ("Minions", ["# to Level of all Minion Skills", "Minions deal #% increased Damage"], ["# to Spirit", "# to maximum Life"]),
        ("Item Rarity", ["#% increased Rarity of Items found"], ["# to maximum Life", "#% total Elemental Resistance"]),
    ];

    public static (string Nom, Dictionary<string, double> Lignes)[] ModelesPour(TypeStuff type)
    {
        LigneStuff? L(string t) => type.Lignes.FirstOrDefault(l => l.Texte.Replace(" (Local)", "") == t);
        return [.. Modeles.Select(m => (m.Nom, Coeur: m.Coeur.Select(L).OfType<LigneStuff>().Take(3).ToArray(), Avec: m.Avec.Select(L).OfType<LigneStuff>().Take(3)))
            .Where(m => m.Coeur.Length > 0).Select(m => (m.Nom, m.Coeur.Concat(m.Avec).DistinctBy(l => l.Stat).Take(4).ToDictionary(l => l.Stat, l => l.Bonne)))];
    }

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
