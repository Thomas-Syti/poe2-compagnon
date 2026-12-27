using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

// Un chiffre du personnage. Important : compte dans le verdict d'une comparaison.
public sealed record Chiffre(string Cle, string Nom, string Suffixe = "", bool MoinsEstMieux = false);

public sealed record Changement(Chiffre Quoi, double Avant, double Apres)
{
    public double Ecart => Apres - Avant;
    public double Pourcent => Avant == 0 ? 0 : Ecart / Math.Abs(Avant) * 100;
    public bool Bon => Quoi.MoinsEstMieux ? Ecart < 0 : Ecart > 0;
    public string Texte => Quoi.Suffixe != "" ? $"{Quoi.Nom} {Avant:0} → {Apres:0} {Quoi.Suffixe}" : $"{Quoi.Nom} {Ecart:+#,0;−#,0} ({Pourcent:+0.0;−0.0} %)";
}

public sealed record Comparaison(string Objet, string Place, string Remplace, Changement[] Changements, string[] Manques)
{
    // Tous les chiffres demandés, avant et après.
    public Dictionary<string, (double Avant, double Apres)> Valeurs { get; init; } = [];

    private double P(string cle) => Changements.FirstOrDefault(c => c.Quoi.Cle == cle)?.Pourcent ?? 0;
    public double Note => P("TotalDPS") + P("TotalEHP") - 50 * Manques.Length;
    public bool Identique => Changements.Length == 0 && Manques.Length == 0;

    // Mieux ou moins bon seulement quand les dégâts et la solidité vont dans le même sens.
    public (string Texte, Avis Avis) Verdict()
    {
        double d = P("TotalDPS"), s = P("TotalEHP");
        return Manques.Length > 0 ? ("IMPOSSIBLE TEL QUEL", Avis.PeuSur)
            : Identique ? ("AUCUN CHANGEMENT", Avis.Laisser)
            : d >= -0.5 && s >= -0.5 && d + s >= 2 ? ("MIEUX", d + s >= 10 ? Avis.Top : Avis.Prendre)
            : d <= 0.5 && s <= 0.5 && d + s <= -2 ? ("MOINS BON", Avis.Laisser)
            : ("À PESER", Avis.AVoir);
    }
}

// Ce que le Compagnon sait du personnage, d'après le moteur de calcul.
public sealed partial class Personnage(Calculs calculs)
{
    public static readonly Chiffre[] Suivis =
    [
        new("TotalDPS", "DPS"), new("Life", "Life"), new("TotalEHP", "Effective HP"), new("Mana", "Mana"), new("Armour", "Armour"),
        new("PhysicalMaximumHitTaken", "Physical Max Hit"), new("FireResist", "Fire", "%"), new("ColdResist", "Cold", "%"), new("LightningResist", "Lightning", "%"), new("ChaosResist", "Chaos", "%"),
        new("ManaCost", "Mana Cost", MoinsEstMieux: true), new("Str", "Strength"), new("Dex", "Dexterity"), new("Int", "Intelligence"), new("EffectiveMovementSpeedMod", "Movement Speed"),
    ];
    private static readonly string[] Autres =
    [
        "Speed", "AverageBurstDamage", "AverageBurstHits", "CritChance", "FireMaximumHitTaken", "ColdMaximumHitTaken", "LightningMaximumHitTaken", "ChaosMaximumHitTaken", "FireResistTotal", "ColdResistTotal", "LightningResistTotal", "ChaosResistTotal",
        "MissingFireResist", "MissingColdResist", "MissingLightningResist", "MissingChaosResist", "Evasion", "Spirit", "SpiritUnreserved", "EnergyShield", "Ward", "ManaRegenRecovery", "MaximumRage",
        "SheetPhysicalReduction", "SheetElementalReduction", "SheetChaosReduction", "RestElementalArmour", "RestChaosArmour", "ColdDamageReduction", "EvadeChance", "BlockChance", "RestDeflectionRating", "RestDeflectChance", "DeflectionRating", "DeflectChance",
    ];

    public Calculs Calculs => calculs;
    public string Nom { get; private set; } = "";
    public int Niveau { get; private set; }
    public string Classe { get; private set; } = "";
    public string Base { get; private set; } = ""; // classe de départ (Duelist...)
    public string Competence { get; private set; } = "";
    public Dictionary<string, double> Valeurs { get; private set; } = [];
    public bool Connu => Valeurs.Count > 0;
    public double ResistMax(string e) => V(e + "Resist") + V($"Missing{e}Resist");
    public double V(string cle) => Valeurs.GetValueOrDefault(cle);

    // En combat : Frenzy Charges et Rage au plus haut. Eviscerate ne part pas sans Frenzy Charge : les
    // chiffres au repos ne décrivent rien de réel. Ne change rien au build.
    // Un personnage importé par son code garde ses propres réglages : le joueur les a choisis dans Path of Building.
    public static JsonObject Combat => Calculs.Compte ? new() { ["useFrenzyCharges"] = true, ["multiplierRage"] = 100 } : [];
    private static readonly string[] Essayes = [.. Suivis.Select(s => s.Cle), "Evasion", "FireResistTotal", "ColdResistTotal", "LightningResistTotal", "ChaosResistTotal", "ReqStr", "ReqDex", "ReqInt",
        "FireMaximumHitTaken", "ColdMaximumHitTaken", "LightningMaximumHitTaken", "ChaosMaximumHitTaken", "EnergyShield", "SpiritUnreserved", "ManaRegenRecovery", "ManaLeechGainRate"];
    private Dictionary<string, double> reperes = [];
    public bool EnCombat { get; private set; }
    public double AuRepos { get; private set; } // DPS sans Charges ni Rage

    private async Task<Dictionary<string, double>> EnCombatAsync(IEnumerable<string> champs)
    {
        if (!Calculs.Compte) return [];
        try
        {
            var v = (await calculs.AppelerAsync("simulate", new() { ["config"] = Combat, ["fields"] = new JsonArray([.. champs.Select(c => (JsonNode)c)]) }))["values"]!.AsObject();
            EnCombat = true;
            return v.Where(x => x.Value?["after"] is JsonValue j && j.TryGetValue<double>(out _)).ToDictionary(x => x.Key, x => x.Value!["after"]!.GetValue<double>());
        }
        catch (ErreurCalcul) { EnCombat = false; return []; } // build sans ces options, ou qui les a déjà
    }

    // Un essai sans rien à essayer : les chiffres actuels, sous la même forme.
    public static async Task<JsonNode> SimulerAsync(Calculs calculs, JsonObject demande)
    {
        if (demande.ContainsKey("config") || demande.ContainsKey("allocate") || demande.ContainsKey("remove") || demande.ContainsKey("equip")) return await calculs.AppelerAsync("simulate", demande);
        var r = await calculs.AppelerAsync("build_stats", new() { ["sidebar"] = false, ["fields"] = demande["fields"]!.DeepClone() });
        var v = new JsonObject();
        foreach (var (cle, x) in r["values"]!.AsObject()) v[cle] = new JsonObject { ["before"] = x?.DeepClone(), ["after"] = x?.DeepClone() };
        return new JsonObject { ["values"] = v };
    }

    // Les compétences du personnage qui peuvent frapper : le code importé en désigne parfois une qui ne fait pas de dégâts.
    public async Task<(int Groupe, string Nom, bool Choisie)[]> CompetencesAsync() =>
        [.. (await calculs.AppelerAsync("skills_get"))["groups"]!.AsArray().Where(g => g!["enabled"]?.GetValue<bool>() == true || g["main"]?.GetValue<bool>() == true)
            .Select(g => (Groupe: g!["index"]!.GetValue<int>(), Nom: g["gems"]!.AsArray().FirstOrDefault(x => x!["support"]?.GetValue<bool>() != true)?["name"]?.GetValue<string>() ?? "", Choisie: g["main"]?.GetValue<bool>() == true)).Where(g => g.Nom != "")];

    public async Task ChoisirAsync(int groupe) => await calculs.AppelerAsync("skills_set", new() { ["mainSkill"] = new JsonObject { ["group"] = groupe } });

    // Garde la compétence du code si elle frappe ; sinon, celle qui frappe le plus fort.
    public async Task TrouverPrincipaleAsync()
    {
        async Task<double> Dps() => (await calculs.AppelerAsync("build_stats", new() { ["sidebar"] = false, ["fields"] = new JsonArray("TotalDPS") }))["values"]?["TotalDPS"] is JsonValue j && j.TryGetValue<double>(out var d) ? d : 0;
        if (await Dps() > 1) return;
        var l = await CompetencesAsync();
        int depart = l.FirstOrDefault(c => c.Choisie).Groupe;
        (int Groupe, double Dps) mieux = (depart, 1);
        foreach (var c in l.Where(c => c.Groupe != depart).Take(14))
            try { await ChoisirAsync(c.Groupe); if (await Dps() is var d && d > mieux.Dps) mieux = (c.Groupe, d); }
            catch (ErreurCalcul) { }
        if (mieux.Groupe > 0) await ChoisirAsync(mieux.Groupe);
        await calculs.AppelerAsync("build_save");
    }

    // À appeler avant une série d'essais : les chiffres actuels, dans les mêmes conditions.
    public async Task ReperesAsync() => reperes = await EnCombatAsync(Essayes);

    public async Task LireAsync()
    {
        var r = await calculs.AppelerAsync("build_stats", new() { ["sidebar"] = false, ["fields"] = new JsonArray([.. Suivis.Select(s => s.Cle).Concat(Autres).Select(c => (JsonNode)c)]) });
        var b = r["build"];
        (Nom, Niveau) = (b?["name"]?.GetValue<string>() ?? "?", b?["level"]?.GetValue<int>() ?? 0);
        Base = b?["class"]?.GetValue<string>() ?? "";
        (Classe, Competence) = (b?["ascendancy"]?.GetValue<string>() ?? "", b?["mainSkill"]?.GetValue<string>() ?? "");
        Valeurs = r["values"]?.AsObject().Where(v => v.Value is JsonValue j && j.TryGetValue<double>(out _)).ToDictionary(v => v.Key, v => v.Value!.GetValue<double>()) ?? [];
        AuRepos = V("TotalDPS");
        foreach (var (cle, valeur) in await EnCombatAsync(Suivis.Select(s => s.Cle).Concat(Autres))) Valeurs[cle] = valeur;
    }

    // Reprend le personnage tel qu'il est dans le jeu, puis enregistre. Refuse d'écraser un build
    // modifié à la main et pas encore enregistré.
    public async Task<Changement[]> MettreAJourAsync()
    {
        var etat = await calculs.AppelerAsync("app_status");
        if (etat["build"]?["unsaved"]?.GetValue<bool>() == true) throw new ErreurCalcul("Le build a des changements non enregistrés : rien n'a été touché.");
        if (etat["pathOfExileLogin"]?.GetValue<bool>() != true) throw new ErreurCalcul("Pas connecté à votre compte Path of Exile : page Réglages, « Se connecter ».");
        await LireAsync();
        var avant = Valeurs;
        await calculs.AppelerAsync("import_character", new() { ["action"] = "import", ["name"] = Nom, ["parts"] = "both" });
        await LireAsync();
        await calculs.AppelerAsync("build_save");
        Progression.Ajouter(this);
        Journal.Noter($"personnage {Nom} mis à jour et enregistré");
        return Ecarts(c => avant.GetValueOrDefault(c), V);
    }

    private static Changement[] Ecarts(Func<string, double> avant, Func<string, double> apres) =>
        [.. Suivis.Select(s => new Changement(s, avant(s.Cle), apres(s.Cle))).Where(c => Math.Abs(c.Ecart) >= (c.Quoi.Cle == "EffectiveMovementSpeedMod" ? 0.005 : 0.5))];

    public sealed record Piece(string Place, string Nom, string Rarete, string[] Lignes, int Id = 0, string Base = "");

    public async Task<Piece[]> EquipementAsync()
    {
        var r = await calculs.AppelerAsync("items_get", new() { ["limit"] = 1 });
        string[] L(JsonNode? n, string cle) => n?[cle] is JsonArray a ? [.. a.Select(x => x!.GetValue<string>().Replace(" (not supported by Path of Building)", ""))] : [];
        Piece[] pieces = [.. r["equipped"]?.AsArray().Select(i => new Piece(
            i!["slot"]!.GetValue<string>(), i["name"]!.GetValue<string>(), i["rarity"]?.GetValue<string>() ?? "",
            [.. L(i, "enchantMods"), .. L(i, "implicitMods"), .. L(i, "runeMods").Where(l => !l.StartsWith("Bonded")), .. L(i, "explicitMods")], i["id"]?.GetValue<int>() ?? 0, i["base"]?.GetValue<string>() ?? "")) ?? []];
        // Le jeu baisse le niveau d'un pouvoir donné par une pièce quand les attributs manquent.
        var niveaux = new Dictionary<string, int>();
        foreach (var g in (await calculs.AppelerAsync("skills_get"))["groups"]?.AsArray() ?? [])
            if (g?["grantedBy"]?["kind"]?.GetValue<string>() == "item" && g["gems"]?[0] is { } gemme) niveaux[gemme["name"]!.GetValue<string>()] = gemme["level"]!.GetValue<int>();
        Reduits = [.. pieces.SelectMany(p => p.Lignes).Select(l => Pouvoir().Match(l)).Where(m => m.Success).Select(m => (Nom: m.Groups[2].Value, Prevu: int.Parse(m.Groups[1].Value)))
            .Where(p => niveaux.TryGetValue(p.Nom, out int n) && n < p.Prevu).Select(p => (p.Nom, niveaux[p.Nom], p.Prevu)).Distinct()];
        return pieces;
    }

    public (string Nom, int Niveau, int Prevu)[] Reduits { get; private set; } = [];

    // Le texte copié dans le jeu (Ctrl+C sur un objet), essayé à chaque place possible.
    public static bool EstObjet(string? t) => t is not null && t.TrimStart().StartsWith("Item Class:", StringComparison.Ordinal);

    public async Task<Comparaison?> ComparerAsync(string texte)
    {
        string classe = ClasseObjet().Match(texte).Groups[1].Value.Trim();
        string[] places = classe switch
        {
            "Rings" => ["Ring 1", "Ring 2"], "Amulets" => ["Amulet"], "Belts" => ["Belt"], "Helmets" => ["Helmet"], "Body Armours" => ["Body Armour"], "Gloves" => ["Gloves"], "Boots" => ["Boots"],
            "Jewels" => ["Socket #1"], "Charms" => ["Charm 1", "Charm 2"], "Shields" or "Foci" or "Quivers" or "Bucklers" => ["Weapon 2"],
            _ when classe.EndsWith("Swords") || classe.EndsWith("Axes") || classe.EndsWith("Maces") || classe is "Daggers" or "Claws" or "Spears" or "Flails" or "Quarterstaves" or "Bows" or "Crossbows" or "Staves" or "Wands" or "Sceptres" => ["Weapon 1", "Weapon 2"],
            _ => [],
        };
        if (places.Length == 0) return null;
        await ReperesAsync();
        var essais = new List<Comparaison>();
        ErreurCalcul? refus = null;
        foreach (var place in places)
            // L'onction de l'amulette actuelle est reprise (elle se refait) ; les runes, non.
            try { essais.Add(await EssayerAsync(place, texte, place == "Amulet")); }
            catch (ErreurCalcul e) { refus = e; }
        return essais.Count > 0 ? essais.MaxBy(e => e.Note) : throw refus!;
    }

    // Un objet à une place précise, sans rien changer au build.
    public async Task<Comparaison> EssayerAsync(string place, string texte, bool reprendre)
    {
        var demande = new JsonObject
        {
            ["equip"] = new JsonObject { ["slot"] = place, ["text"] = texte, ["copyAugments"] = reprendre },
            ["fields"] = new JsonArray([.. Essayes.Select(c => (JsonNode)c)]),
        };
        if (reperes.Count > 0) demande["config"] = Combat;
        var r = await calculs.AppelerAsync("simulate", demande);
        var v = r["values"];
        double D(string cle, string quand) => quand == "before" && reperes.TryGetValue(cle, out var fixe) ? fixe : v?[cle]?[quand] is JsonValue j && j.TryGetValue<double>(out var d) ? d : 0;
        return new(r["simulated"]?["equip"]?["name"]?.GetValue<string>() ?? "", place, r["simulated"]?["equip"]?["replaced"]?["name"]?.GetValue<string>() ?? "place vide",
            Ecarts(c => D(c, "before"), c => D(c, "after")), [.. r["unmetRequirements"]?.AsArray().Select(m => Manque(m!.GetValue<string>(), a => D("Req" + a, "after") - D(a, "after"))) ?? []]) { Valeurs = Essayes.ToDictionary(c => c, c => (D(c, "before"), D(c, "after"))) };
    }

    // Le gain de DPS face à un ennemi qui a cette Chaos Resistance, en % : le moteur la suppose à 0.
    public async Task<double> DpsFaceAuChaosAsync(string place, string texte, bool reprendre, int resistance)
    {
        async Task<double> Dps(JsonObject? equip)
        {
            JsonObject config = Combat;
            config["enemyChaosResist"] = resistance;
            var d = new JsonObject { ["config"] = config, ["fields"] = new JsonArray("TotalDPS") };
            if (equip is not null) d["equip"] = equip;
            return (await calculs.AppelerAsync("simulate", d))["values"]!["TotalDPS"]!["after"]!.GetValue<double>();
        }
        double avant = await Dps(null);
        return avant > 0 ? (await Dps(new JsonObject { ["slot"] = place, ["text"] = texte, ["copyAugments"] = reprendre }) / avant - 1) * 100 : 0;
    }

    // Plusieurs pièces ensemble : posées pour de bon dans le moteur, mesurées, puis le build est rouvert tel
    // qu'il était sur le disque. Rien n'est enregistré.
    public Task<Dictionary<string, (double Avant, double Apres)>[]> EssayerEnsembleAsync(IReadOnlyList<(string Place, string Texte)[]> ensembles) => calculs.SeulAsync(async () =>
    {
        var etat = (await calculs.AppelerAsync("app_status"))["build"];
        string fichier = etat?["file"]?.GetValue<string>() ?? throw new ErreurCalcul("Le build n'a pas de fichier : enregistrez-le d'abord.");
        if (etat["unsaved"]?.GetValue<bool>() == true) await calculs.AppelerAsync("build_save");
        async Task<Dictionary<string, double>> Mesurer()
        {
            var d = new JsonObject { ["fields"] = new JsonArray([.. Essayes.Select(c => (JsonNode)c)]) };
            if (Combat.Count > 0) d["config"] = Combat;
            return (await SimulerAsync(calculs, d))["values"]!.AsObject().Where(x => x.Value?["after"] is JsonValue j && j.TryGetValue<double>(out _)).ToDictionary(x => x.Key, x => x.Value!["after"]!.GetValue<double>());
        }
        Task Rouvrir() => calculs.AppelerAsync("build_open", new() { ["path"] = fichier, ["discard_unsaved"] = true });
        var avant = await Mesurer();
        var l = new List<Dictionary<string, (double Avant, double Apres)>>();
        try
        {
            foreach (var e in ensembles)
            {
                await calculs.AppelerAsync("items_set", new() { ["changes"] = new JsonArray([.. e.Select(p => (JsonNode)new JsonObject { ["action"] = "equip", ["slot"] = p.Place, ["text"] = p.Texte, ["copyAugments"] = p.Place == "Amulet" })]) });
                var apres = await Mesurer();
                l.Add(avant.Keys.Union(apres.Keys).ToDictionary(k => k, k => (avant.GetValueOrDefault(k), apres.GetValueOrDefault(k))));
                await Rouvrir();
            }
        }
        catch { await Rouvrir(); throw; }
        return l.ToArray();
    });

    private static string Manque(string anglais, Func<string, double> ecart) =>
        Exigence().Match(anglais) is { Success: true } m ? $"Il vous manquerait {(ecart(m.Groups[1].Value[..3]) is >= 1 and var n ? $"{Math.Ceiling(n):0} de" : "de la")} {m.Groups[1].Value} pour {m.Groups[2].Value.Split(',')[0]}" : anglais;

    // Le type de coup qui le tue bien avant les autres, s'il y en a un.
    public (string Type, double Coup)? PointFaible()
    {
        var c = new[] { "Physical", "Fire", "Cold", "Lightning", "Chaos" }.Select(t => (Type: t, Coup: V(t + "MaximumHitTaken"))).Where(x => x.Coup > 0).OrderBy(x => x.Coup).ToArray();
        return c.Length >= 3 && c[0].Coup < 0.65 * c[c.Length / 2].Coup ? c[0] : null;
    }

    // Ce qui saute aux yeux dans les chiffres, du plus au moins gênant.
    public (string Texte, bool Alerte)[] Conseils()
    {
        if (!Connu) return [];
        var l = new List<(string, bool)>();
        foreach (var e in new[] { "Fire", "Cold", "Lightning" })
            if (V($"Missing{e}Resist") is > 0 and var manque) l.Add(($"{e} Resistance à {V(e + "Resist"):0} % : il manque {manque:0} % pour atteindre {ResistMax(e):0}.", manque > 5));
        l.AddRange(Reduits.Select(r => ($"{r.Nom} marche au niveau {r.Niveau} au lieu de {r.Prevu} : il vous manque des attributs (Strength, Dexterity ou Intelligence).", true)));
        if (V("ChaosResist") < 40) l.Add(($"Chaos Resistance à {V("ChaosResist"):0} % : à monter.", true));
        var coups = new[] { ("Physical", "PhysicalMaximumHitTaken"), ("Fire", "FireMaximumHitTaken"), ("Cold", "ColdMaximumHitTaken"), ("Lightning", "LightningMaximumHitTaken"), ("Chaos", "ChaosMaximumHitTaken") }.Select(c => (Nom: c.Item1, Valeur: V(c.Item2))).Where(c => c.Valeur > 0).OrderBy(c => c.Valeur).ToArray();
        if (coups.Length > 0) l.Add(($"Point faible : les gros coups {coups[0].Nom}. Un seul de {coups[0].Valeur:#,0} vous tue.", coups[0].Valeur < 1.3 * V("Life")));
        if (V("ManaCost") > 0)
        {
            int fois = (int)(V("Mana") / V("ManaCost"));
            l.Add(($"Réserve de mana : {fois} {Competence} avant d'être à sec, sans compter le Leech.", fois < 3));
        }
        foreach (var e in new[] { "Fire", "Cold", "Lightning" })
            if (V(e + "ResistTotal") - ResistMax(e) >= 15) l.Add(($"{e} : {V(e + "ResistTotal") - ResistMax(e):0} % en trop, de la marge pour changer une pièce.", false));
        return [.. l];
    }

    [GeneratedRegex(@"^Grants Skill: Level (\d+) (.+)$")] private static partial Regex Pouvoir();
    [GeneratedRegex(@"Item Class:\s*(.+)")] private static partial Regex ClasseObjet();
    [GeneratedRegex(@"meet the (\w+) requirement of (.+)")] private static partial Regex Exigence();
}
