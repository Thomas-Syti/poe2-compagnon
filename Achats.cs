using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

// Une annonce, essayée sur le personnage telle quelle, puis avec les runes de la pièce actuelle.
public sealed record Offre(string Nom, string Rarete, string[] Lignes, string Prix, double Exalts, string Vendeur, string Age, string? Lien, int Niveau, Comparaison Essai, Comparaison? AvecRunes, double Rarity, double RarityActuelle, double Note, string[] Sans, string[] Perdus);

public sealed record Envie(string Nom, string Stat, int Mini, string Places, string Texte);

// Cherche sur le site de vente (achat immédiat seulement) et essaie chaque annonce sur le
// personnage. N'achète rien et n'écrit à personne.
public sealed partial class Achats(Calculs calculs, Personnage perso)
{
    public static readonly string[] Places = ["Weapon 1", "Weapon 2", "Helmet", "Body Armour", "Gloves", "Boots", "Belt", "Amulet", "Ring 1", "Ring 2"];
    public static readonly Envie[] Envies =
    [
        new("Life", "explicit.stat_3299347043", 60, "Helmet Body Armour Gloves Boots Belt Amulet Ring", "to maximum Life"),
        new("Item Rarity", "explicit.stat_3917489142", 8, "Helmet Gloves Boots Amulet Ring", "Rarity of Items"),
        new("Chaos Resistance", "explicit.stat_2923486259", 8, "Helmet Body Armour Gloves Boots Belt Amulet Ring", "Chaos Resistance"),
        new("Mana", "explicit.stat_1050105434", 30, "Helmet Gloves Boots Belt Amulet Ring", "to maximum Mana"),
        new("+2 Level of all Melee Skills", "explicit.stat_9187492", 2, "Gloves Amulet", "Level of all Melee Skills"),
        new("+3 Level of all Attack Skills", "explicit.stat_3035140377", 3, "Weapon", "Level of all Attack Skills"),
    ];
    public static IEnumerable<Envie> Pour(string place) => Envies.Where(e => e.Places.Contains(Genre(place)));
    private static string Genre(string place) => place.StartsWith("Weapon") ? "Weapon" : place.TrimEnd('1', '2', ' ');

    // Ce qui classe les annonces sur le site : un peu de tout, le personnage tranche ensuite.
    private static readonly (string Stat, double Poids)[] Mesure =
    [
        ("explicit.stat_3299347043", 1), ("pseudo.pseudo_total_elemental_resistance", 0.5), ("explicit.stat_2923486259", 1), ("explicit.stat_3917489142", 1.5), ("explicit.stat_1050105434", 0.2), ("explicit.stat_4080418644", 0.5), ("explicit.stat_9187492", 60), ("explicit.stat_3032590688", 3), ("explicit.stat_681332047", 3),
    ];

    // Lignes que les chiffres du tableau ne montrent pas, mais dont la perte se sent en jeu.
    private static readonly (string Nom, Regex Motif)[] Importantes =
    [
        ("Mana Leech", new(@"leech.*damage as mana", RegexOptions.IgnoreCase)), ("Life Leech", new(@"leech.*damage as life", RegexOptions.IgnoreCase)), ("Movement Speed", new(@"increased movement speed", RegexOptions.IgnoreCase)),
        ("Spirit", new(@"to spirit", RegexOptions.IgnoreCase)), ("Skill de la pièce", new(@"^grants skill", RegexOptions.IgnoreCase)), ("Charm Slot", new(@"charm slot", RegexOptions.IgnoreCase)),
    ];

    public string? Lien { get; private set; }
    public int Essayees { get; private set; }
    public int Exactes { get; private set; } // annonces ayant toutes les lignes voulues

    public async Task<Offre[]> ChercherAsync(string place, double budget, string[] envies, string priorite, Personnage.Piece? actuelle, Action<string> etat, bool bref = false)
    {
        string categorie = Genre(place) switch
        {
            "Helmet" => "armour.helmet", "Body Armour" => "armour.chest", "Gloves" => "armour.gloves", "Boots" => "armour.boots", "Belt" => "accessory.belt", "Amulet" => "accessory.amulet", "Ring" => "accessory.ring",
            _ => Arme(actuelle?.Nom.Split(", ").Last() ?? "") ?? throw new ErreurCalcul("Type d'arme non reconnu : équipez une arme à cette place, puis mettez le personnage à jour."),
        };
        var voulues = Pour(place).Where(e => envies.Contains(e.Nom)).ToArray();
        var annonces = new Dictionary<string, JsonNode>();
        int max = Math.Max(1, (int)Math.Round(budget));
        string ligue = "";
        async Task<int> Regarder(int haut, int exigees, string mot)
        {
            etat($"Recherche sur le site de vente, {mot}...");
            int vues = 0;
            for (int depart = 0; depart < 50;)
            {
                var r = await calculs.AppelerAsync("trade_search", new() { ["slot"] = place, ["query"] = Requete(categorie, haut, voulues, exigees), ["pages"] = 5, ["limit"] = 20, ["offset"] = depart }, 240);
                Lien ??= Site.Adresse(r["link"]);
                ligue = r["league"]?.GetValue<string>() ?? ligue;
                var l = r["listings"]?.AsArray() ?? [];
                foreach (var a in l) if (a?["item"] is not null) annonces.TryAdd(a["seller"] + "|" + a["item"], a);
                depart += l.Count;
                vues += l.Count;
                if (l.Count == 0 || r["next_offset"] is null) break;
            }
            return vues;
        }
        Lien = null;
        Exactes = await Regarder(max, voulues.Length, "jusqu'à votre budget");
        // Liste pleine : le bas de l'échelle est resté caché, et les bonnes affaires avec.
        if (!bref && Exactes >= 50 && max >= 6) await Regarder(max / 6, voulues.Length, "les moins chères");
        // Trop peu d'annonces ont toutes les lignes voulues : une ou deux peuvent manquer.
        for (int n = voulues.Length - 1; n >= Math.Max(1, voulues.Length - 2) && annonces.Count < 30; n--) await Regarder(max, n, $"avec {n} des {voulues.Length} lignes voulues");
        Essayees = annonces.Count;
        double avant = Rarity(actuelle?.Lignes ?? []);
        await perso.ReperesAsync();
        var offres = new List<Offre>();
        int fait = 0;
        foreach (var a in annonces.Values)
        {
            if (++fait % 10 == 1) etat($"Essai sur votre personnage : {fait} sur {annonces.Count}...");
            string texte = a["item"]!.GetValue<string>();
            Comparaison c;
            Comparaison? runes = null;
            try
            {
                // L'onction de l'amulette se refait : on compte avec. Les runes, à part.
                c = await perso.EssayerAsync(place, texte, place == "Amulet");
                if (place is not ("Belt" or "Amulet") && !place.StartsWith("Ring")) runes = await perso.EssayerAsync(place, texte, true);
            }
            catch (ErreurCalcul e) { Journal.Noter("achats : " + e.Message); continue; }
            var lignes = texte.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            int debut = Array.FindIndex(lignes, l => l.StartsWith("Implicits:"));
            string[] mods = [.. lignes.Skip(debut + 1).Where(l => !l.StartsWith("Rune:") && !l.Contains("Bonded")).Select(l => Balise().Replace(l, ""))];
            double rarity = Rarity(mods);
            var p = a["price"];
            offres.Add(new($"{lignes.ElementAtOrDefault(1)}, {lignes.ElementAtOrDefault(2)}", lignes[0].Replace("Rarity:", "").Trim(), mods,
                $"{p?["amount"]?.GetValue<double>():0.##} {p?["currency"]?.GetValue<string>()}", a["exalted"]?.GetValue<double>() ?? 0, a["seller"]?.GetValue<string>() ?? "?", Site.Duree(a["age"]?.GetValue<string>() ?? ""), Site.Annonce(ligue, lignes.ElementAtOrDefault(lignes[0].EndsWith("MAGIC") || lignes[0].EndsWith("NORMAL") ? 1 : 2) ?? "", a["seller"]?.GetValue<string>() ?? "", p?["amount"]?.GetValue<double>() ?? 0, p?["currency"]?.GetValue<string>() ?? "", lignes[0].EndsWith("UNIQUE") ? lignes.ElementAtOrDefault(1) : null),
                lignes.FirstOrDefault(l => l.StartsWith("LevelReq:")) is { } n && int.TryParse(n[9..], out int niveau) ? niveau : 0, c, runes, rarity, avant, Noter(runes ?? c, rarity - avant, priorite) - (Perd(actuelle, mods, "Mana Leech") ? 8 : 0) - (Perd(actuelle, mods, "Movement Speed") ? 15 : 0), [.. voulues.Where(e => !mods.Any(m => m.Contains(e.Texte))).Select(e => e.Nom)], [.. Importantes.Where(i => (actuelle?.Lignes ?? []).Any(l => i.Motif.IsMatch(l)) && !mods.Any(l => i.Motif.IsMatch(l))).Select(i => i.Nom)]));
        }
        // Le site convertit les prix à sa façon : on revérifie le budget. D'un même unique, on garde
        // le meilleur et le plus avantageux.
        var bons = offres.Where(o => o.Exalts <= budget * 1.02).ToArray();
        return [.. bons.GroupBy(o => o.Rarete == "UNIQUE" ? o.Nom : o.Nom + o.Vendeur).SelectMany(g => new[] { g.MaxBy(o => o.Note)!, g.MaxBy(Avantage)! }.Distinct()).OrderByDescending(o => o.Note).Take(30)];
    }

    // Dégâts et solidité d'abord, puis vie, mana, chaos et Item Rarity : une pièce équilibrée passe
    // devant une pièce qui ne monte qu'un chiffre. Une perte compte double.
    // Toutes les pièces, l'une après l'autre : pour chacune, la plus avantageuse et la meilleure ; s'il
    // n'y a pas mieux, le compromis le plus proche. Rend null quand le site n'a pas répondu.
    public async Task InvestirAsync(double budget, string priorite, IReadOnlyList<Personnage.Piece> pieces, Action<string> etat, Action<string, Offre[]?> trouve, CancellationToken arret)
    {
        for (int n = 0; n < Places.Length && !arret.IsCancellationRequested; n++)
        {
            string place = Places[n];
            var piece = pieces.FirstOrDefault(p => p.Place == place);
            void Dire(string t) => etat($"{place} ({n + 1} sur {Places.Length}) : {char.ToLower(t[0]) + t[1..]}");
            var tout = new List<Offre>();
            // Les armes au plus gros DPS n'ont pas toujours les niveaux de compétence, qui comptent autant.
            string[][] regards = place.StartsWith("Weapon") ? [[], ["+3 Level of all Attack Skills"]] : [[]];
            bool repondu = false;
            foreach (var voulu in regards)
                for (int essai = 0; essai < 3 && !arret.IsCancellationRequested; essai++)
                    try { tout.AddRange(await ChercherAsync(place, budget, voulu, priorite, piece, Dire, true)); repondu = true; break; }
                    catch (ErreurCalcul e)
                    {
                        Journal.Noter($"investir, {place} : {e.Message}");
                        if (e.Message.Contains("connecté")) throw;
                        // Le site limite les recherches et dit combien de temps attendre.
                        int attente = Attente().Match(e.Message) is { Success: true } m ? Math.Min(300, int.Parse(m.Groups[1].Value) + 2) : e.Message.Contains("build changed") ? 1 : 0;
                        if (attente == 0) break;
                        for (; attente > 0 && !arret.IsCancellationRequested; attente--)
                        {
                            if (attente > 1) Dire($"le site de vente demande d'attendre encore {attente} secondes...");
                            await Task.Delay(1000, CancellationToken.None);
                        }
                    }
            var bons = tout.Where(o => o.Essai.Manques.Length == 0 && o.Niveau <= perso.Niveau).ToArray();
            trouve(place, !repondu ? null : bons.Length == 0 ? [] : bons.Any(o => o.Note > 0) ? [.. new[] { bons.MaxBy(Avantage)!, bons.MaxBy(o => o.Note)! }.Distinct()] : [bons.MaxBy(o => o.Note)!]);
        }
    }

    // Le gain rapporté au prix, sans écraser les objets chers.
    public static double Avantage(Offre o) => o.Essai.Manques.Length > 0 || o.Note <= 0 ? 0 : o.Note / Math.Log(o.Exalts + 20);

    private static double Noter(Comparaison c, double rarity, string priorite)
    {
        double P(string cle) => c.Changements.FirstOrDefault(x => x.Quoi.Cle == cle)?.Pourcent is { } v ? v < 0 ? 2 * v : v : 0;
        double E(string cle) => c.Changements.FirstOrDefault(x => x.Quoi.Cle == cle)?.Ecart ?? 0;
        var (d, s) = priorite switch { "Dégâts" => (1.6, 0.5), "Solidité" => (0.5, 1.6), _ => (1.0, 1.0) };
        return d * P("TotalDPS") + s * P("TotalEHP") + 0.6 * P("Life") + 0.15 * P("Mana") + 0.25 * E("ChaosResist") + 0.35 * rarity - 40 * c.Manques.Length;
    }

    private static JsonObject Requete(string categorie, int max, Envie[] voulues, int exigees)
    {
        bool arme = categorie.StartsWith("weapon");
        var stats = new JsonArray();
        if (!arme) stats.Add(new JsonObject { ["type"] = "weight", ["filters"] = new JsonArray([.. Mesure.Select(m => (JsonNode)new JsonObject { ["id"] = m.Stat, ["value"] = new JsonObject { ["weight"] = m.Poids } })]), ["value"] = new JsonObject { ["min"] = 1 } });
        if (voulues.Length > 0) stats.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = exigees }, ["filters"] = new JsonArray([.. voulues.Select(e => (JsonNode)new JsonObject { ["id"] = e.Stat, ["value"] = new JsonObject { ["min"] = e.Mini } })]) });
        return new()
        {
            ["query"] = new JsonObject
            {
                ["status"] = new JsonObject { ["option"] = "securable" }, // achat immédiat
                ["stats"] = stats,
                ["filters"] = new JsonObject
                {
                    ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = categorie } } },
                    ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject { ["price"] = new JsonObject { ["max"] = max } } },
                },
            },
            ["sort"] = new JsonObject { [arme ? "pdps" : "statgroup.0"] = "desc" },
        };
    }

    // Le type de l'arme portée, d'après les données du moteur.
    private static string? Arme(string nom)
    {
        nom = nom.Replace("Runeforged ", "");
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Calculs.Dossier, "Data", "Bases"), "*.lua"))
        {
            string t = File.ReadAllText(f);
            int i = t.IndexOf($"name = \"{nom}\"", StringComparison.Ordinal);
            if (i < 0) continue;
            string bloc = t.Substring(i, Math.Min(400, t.Length - i));
            return TypeArme().Match(bloc).Groups[1].Value switch
            {
                "One Hand Sword" => "weapon.onesword", "Two Hand Sword" => "weapon.twosword", "One Hand Axe" => "weapon.oneaxe", "Two Hand Axe" => "weapon.twoaxe", "One Hand Mace" => "weapon.onemace", "Two Hand Mace" => "weapon.twomace",
                "Bow" => "weapon.bow", "Crossbow" => "weapon.crossbow", "Spear" => "weapon.spear", "Flail" => "weapon.flail", "Dagger" => "weapon.dagger", "Claw" => "weapon.claw", "Wand" => "weapon.wand", "Sceptre" => "weapon.sceptre",
                "Staff" => bloc.Contains("Warstaff") ? "weapon.warstaff" : "weapon.staff", "Shield" => "armour.shield", "Focus" => "armour.focus", "Quiver" => "armour.quiver", _ => null,
            };
        }
        return null;
    }

    private static bool Perd(Personnage.Piece? actuelle, string[] mods, string nom) => Importantes.First(i => i.Nom == nom).Motif is var m && (actuelle?.Lignes ?? []).Any(l => m.IsMatch(l)) && !mods.Any(l => m.IsMatch(l));
    public static double Rarity(IEnumerable<string> lignes) => lignes.Select(l => LigneRarity().Match(l)).Where(m => m.Success).Sum(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));


    [GeneratedRegex(@"wait (\d+) more seconds")] private static partial Regex Attente();
    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Balise();
    [GeneratedRegex(@"type = ""([^""]+)""")] private static partial Regex TypeArme();
    [GeneratedRegex(@"([\d.]+)% increased Rarity of Items found", RegexOptions.IgnoreCase)] private static partial Regex LigneRarity();
}
