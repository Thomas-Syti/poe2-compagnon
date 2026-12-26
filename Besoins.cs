using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

// Ce qu'une ligne apporterait au personnage sur cette pièce. Poids : son gain par point, pour classer les annonces.
public sealed record Besoin(LigneStuff Ligne, double Valeur, double Gain, double Poids, string Effets);

public sealed record Besoins(string Place, TypeStuff Type, Besoin[] Lignes, (string Nom, double Mini, double Actuelle, double Max)[] Resistances, string[] Attributs, (string Nom, string Cle, double Mini)? Defense, bool Attaque)
{
    private const string Portable = "garde votre équipement portable";
    public bool Arme => Type.Groupe == "Armes";

    // La recherche pondérée : les meilleures pour ce personnage en premier, dans son budget.
    public JsonObject Requete(double budget, int niveau, bool defense, string? tri = null, double exigence = 0)
    {
        // Ouvert par un lien, le site oublie le tri et range par prix : on lui demande donc une note minimum,
        // une part de ce que vaut une pièce avec les quatre meilleures lignes à leur valeur courante.
        // Un attribut qui manquerait écrase tout le reste : là, il compte comme une bonne ligne, pas plus.
        var lignes = Lignes;
        double note = 1;
        if (exigence > 0)
        {
            var autres = Lignes.Where(l => !l.Effets.Contains(Portable)).Select(l => l.Poids * l.Valeur).OrderDescending().ToArray();
            double haut = autres.FirstOrDefault(100);
            lignes = [.. Lignes.Select(l => l.Poids * l.Valeur > haut ? l with { Poids = Math.Round(haut / l.Valeur, 2) } : l)];
            note = Math.Round(exigence * (autres.Length > 0 ? autres.Take(4).Sum() : haut));
        }
        var f = Stuff.Filtres(Type.Site, budget, niveau);
        if (defense && Defense is { } d) f["equipment_filters"] = new JsonObject { ["filters"] = new JsonObject { [d.Cle] = new JsonObject { ["min"] = d.Mini } } };
        var poids = new JsonObject { ["type"] = "weight", ["value"] = new JsonObject { ["min"] = Math.Max(1, note) }, ["filters"] = new JsonArray([.. lignes.Select(l => (JsonNode)new JsonObject { ["id"] = l.Ligne.Stat, ["value"] = new JsonObject { ["weight"] = l.Poids } })]) };
        return Stuff.Demande(new JsonArray(poids), f, tri ?? (exigence > 0 ? "price" : "statgroup.0"), exigence > 0 ? "asc" : "desc");
    }

    // ---- Le calcul : la pièce est vidée de ses lignes, puis chaque ligne possible est essayée dessus. ----

    // Une valeur de défense courante pour cette place au niveau 90.
    private static readonly Dictionary<string, (double Armure, double Bouclier)> Courantes = new() { ["Helmet"] = (300, 100), ["Body Armour"] = (800, 250), ["Gloves"] = (200, 60), ["Boots"] = (200, 60), ["Shield"] = (450, 110), ["Focus"] = (0, 110) };
    private static readonly Dictionary<string, string> Bases = new() { ["Helmet"] = "Iron Crown", ["Body Armour"] = "Rusted Cuirass", ["Gloves"] = "Stocky Mitts", ["Boots"] = "Rough Greaves", ["Belt"] = "Rawhide Belt", ["Amulet"] = "Crimson Amulet", ["Ring"] = "Iron Ring" };

    public static async Task<Besoins> CalculerAsync(Calculs calculs, Personnage perso, string place, TypeStuff type, Personnage.Piece? piece, Action<string> etat)
    {
        etat($"Calcul de ce qu'il vous faut : {place}...");
        await perso.ReperesAsync();
        bool arme = type.Groupe == "Armes";
        string socle = await SocleAsync(calculs, type, piece, arme);
        var vide = await perso.EssayerAsync(place, socle, false);
        double V(Comparaison c, string cle) => c.Valeurs.GetValueOrDefault(cle).Apres;
        (double Gain, string Effets) Peser(Comparaison c)
        {
            double P(string cle) => V(vide, cle) is > 0 and var a ? (V(c, cle) - a) / a * 100 : 0;
            double E(string cle) => V(c, cle) - V(vide, cle);
            // Les mêmes poids que pour classer les annonces : dégâts et solidité d'abord.
            double g = P("TotalDPS") + P("TotalEHP") + 0.5 * P("PhysicalMaximumHitTaken") + 0.6 * P("Life") + 0.15 * P("Mana") + 0.25 * E("ChaosResist") + 50 * E("EffectiveMovementSpeedMod") + 25 * (vide.Manques.Length - c.Manques.Length);
            var dits = new[] { ("DPS", P("TotalDPS")), ("Effective HP", P("TotalEHP")), ("gros coup Physical", P("PhysicalMaximumHitTaken")), ("Mana", P("Mana")) }.Where(x => x.Item2 >= 0.3).OrderByDescending(x => x.Item2).Take(3).Select(x => $"{x.Item1} +{x.Item2:0.0} %").ToList();
            if (E("ChaosResist") >= 1) dits.Add($"Chaos Resistance +{E("ChaosResist"):0} %");
            if (E("EffectiveMovementSpeedMod") > 0.005) dits.Add($"vitesse +{E("EffectiveMovementSpeedMod") * 100:0} %");
            if (c.Manques.Length < vide.Manques.Length) dits.Add(Portable);
            return (g, string.Join(", ", dits));
        }
        var trouves = new List<Besoin>();
        int fait = 0;
        foreach (var l in type.Lignes.Where(l => l.Stat.StartsWith("explicit.") && l.Texte.Contains('#')))
        {
            if (++fait % 20 == 1) etat($"Calcul de ce qu'il vous faut : {place}, ligne {fait} sur {type.Lignes.Length}...");
            if (l.Texte.Contains("Rarity of Items found") && l.Texte.StartsWith("#%"))
            {
                // Aucun effet sur les chiffres du personnage, mais elle compte pour tout le monde.
                trouves.Add(new(l, l.Bonne, 0.35 * l.Bonne, 0, "plus de butin"));
                continue;
            }
            try
            {
                var (gain, effets) = Peser(await perso.EssayerAsync(place, socle + "\n" + l.Ecrire(l.Bonne), false));
                if (gain > 0.05) trouves.Add(new(l, l.Bonne, gain, 0, effets));
            }
            catch (ErreurCalcul e) { Journal.Noter($"besoins, {l.Texte} : {e.Message}"); }
        }
        if (trouves.Count == 0 || trouves.All(t => t.Gain <= 0)) throw new ErreurCalcul($"Aucune ligne ne change vos chiffres sur {place} : essayez la recherche générale.");
        double haut = trouves.Max(t => t.Gain);
        Besoin[] lignes = [.. trouves.Where(t => t.Gain >= haut * 0.04).OrderByDescending(t => t.Gain).Take(18).Select(t => t with { Poids = Math.Max(0.01, Math.Round(t.Gain / haut * 100 / t.Valeur, 2)) })];

        // Les résistances que cette pièce doit garder pour rester au maximum.
        var resistances = new List<(string, double, double, double)>();
        if (!arme) foreach (var e in new[] { "Fire", "Cold", "Lightning" })
            if (perso.ResistMax(e) is > 0 and var max && perso.V(e + "ResistTotal") is var actuelle && Math.Ceiling(max - V(vide, e + "ResistTotal")) is >= 1 and var manque) resistances.Add((e, manque, actuelle, max));

        // Armour, Evasion ou Energy Shield : ce qui protège le mieux ce personnage à cette place.
        (string, string, double)? defense = null;
        if (Courantes.TryGetValue(type.Nom, out var c0))
        {
            double k = Math.Clamp(perso.Niveau / 90.0, 0.15, 1), mieux = 1;
            foreach (var (nom, cle, ligne, v) in new[] { ("Armour", "ar", "# to Armour", c0.Armure), ("Evasion", "ev", "# to Evasion Rating", c0.Armure), ("Energy Shield", "es", "# to maximum Energy Shield", c0.Bouclier) })
            {
                double valeur = Math.Round(v * k / 10) * 10;
                if (valeur <= 0) continue;
                try
                {
                    var essai = await perso.EssayerAsync(place, socle + "\n+" + ligne[2..].Insert(0, $"{valeur:0} "), false);
                    if (Peser(essai).Gain is var g && g > mieux) (mieux, defense) = (g, (nom, cle, valeur));
                }
                catch (ErreurCalcul) { }
            }
        }
        return new(place, type, lignes, [.. resistances], [.. vide.Manques.Distinct()], defense, lignes.Any(l => l.Ligne.Texte.Contains("Physical Damage") && l.Gain > 0));
    }

    // Le texte de la pièce portée, sans ses lignes ; runes, qualité et implicites restent. Une arme garde
    // tout : ses lignes se multiplient entre elles. Place vide : une base simple.
    private static async Task<string> SocleAsync(Calculs calculs, TypeStuff type, Personnage.Piece? piece, bool arme)
    {
        if (piece is null || piece.Base.Length == 0) return $"Rarity: RARE\nEssai\n{(Bases.TryGetValue(type.Nom, out var b) ? b : throw new ErreurCalcul("Rien à cette place : équipez une pièce, puis mettez le personnage à jour."))}\nImplicits: 0";
        string texte = (await calculs.AppelerAsync("items_get", new() { ["limit"] = 1, ["text"] = piece.Id }))["text"]?["text"]?.GetValue<string>() ?? throw new ErreurCalcul("Pièce illisible.");
        string[] l = texte.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (arme) return texte.TrimEnd();
        int i = Array.FindIndex(l, x => x.StartsWith("Implicits:"));
        int n = i >= 0 && int.TryParse(l[i][10..], out int k) ? k : 0;
        return string.Join("\n", ["Rarity: RARE", "Essai", piece.Base, .. l.Take(Math.Max(i, 0)).Where(x => Entete().IsMatch(x)), $"Implicits: {n}", .. l.Skip(i + 1).Take(n)]);
    }

    private static Regex Entete() => new(@"^(Quality|Sockets|Rune|LevelReq|Charm Slots|Item Level): ?");
}
