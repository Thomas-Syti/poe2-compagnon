using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

// Ce qu'une ligne apporterait au personnage sur cette pièce. Poids : son gain par point, pour classer les annonces.
public sealed record Besoin(LigneStuff Ligne, double Valeur, double Gain, double Poids, string Effets);

public sealed record Besoins(string Place, TypeStuff Type, Besoin[] Lignes, (string Nom, double Mini, double Actuelle, double Max)[] Resistances, string[] Attributs, (string Nom, string Cle, double Mini)? Defense, bool Attaque)
{
    private const string Portable = "garde votre équipement portable";
    public bool Arme => Type.Groupe == "Armes";
    // « +# to Level of all ... Skills », celles qui servent à ce personnage.
    public Besoin[] LignesNiveaux => [.. Lignes.Where(l => l.Ligne.Texte.StartsWith("# to Level of all"))];

    // Les choix du joueur : lignes exigées, base exigée, filtres du site, niveau.
    public (string Stat, double? Mini, double? Maxi)[] Exigences { get; init; } = []; // toutes obligatoires
    public (string Stat, double? Mini, double? Maxi)[] Voulues { get; init; } = []; // Manque d'entre elles peuvent manquer
    public int Manque { get; init; }
    public string[] Refus { get; init; } = [];
    public bool DefenseExigee { get; init; }
    public Stuff.Plus? Plus { get; init; }
    public int Niveau { get; init; }

    // Reconnaît une ligne sur un objet, avec ses nombres.
    private readonly Dictionary<string, Regex> motifs = [];
    public Regex Motif(LigneStuff l) => motifs.TryGetValue(l.Stat, out var m) ? m : motifs[l.Stat] = new(@"^\+?" + Regex.Escape(l.Texte.Replace(" (Local)", "").Replace(" (Jewel)", "")).Replace(@"\#", @"\+?(\d+(?:\.\d+)?)") + "$", RegexOptions.IgnoreCase);

    public (string Cle, double Max)[] Portables { get; init; } = []; // str, dex, int : au-delà, il ne pourrait pas la porter

    // Les attributs qui manqueraient sans cette pièce, en nombres.
    public (string Nom, double Mini)[] AttributsMini => [.. Attributs.Select(a => Regex.Match(a, @"(\d+) de (Strength|Dexterity|Intelligence)")).Where(m => m.Success).GroupBy(m => m.Groups[2].Value).Select(g => (g.Key, g.Max(m => double.Parse(m.Groups[1].Value))))];

    // Ce qu'il faut garder ici, et si c'est coché d'office : seulement quand perdre la pièce ferait vraiment mal.
    // Être à 74 % au lieu de 75 n'impose rien.
    public (string Cle, string Nom, double Mini, bool Office, string Aide)[] AGarder =>
    [
        .. Resistances.Select(r => (r.Nom, $"{r.Nom} Resistance", r.Mini, r.Mini - Math.Max(0, r.Max - r.Actuelle) >= 10, $"Au moins {r.Mini:0} % ici pour {(r.Actuelle >= r.Max ? "rester" : "arriver")} à {r.Max:0} %. Vous êtes à {r.Actuelle:0} %.")),
        .. AttributsMini.Select(a => (a.Nom, a.Nom, Math.Max(1, a.Mini - 5 * Points.PointsAcceptes), true, Attributs.First(x => x.Contains(a.Nom)) + $" sans elle. {Points.PointsAcceptes} points d'arbre au plus feraient le reste.")),
        .. Defense is { } d ? new[] { ("Defense", $"Base avec {d.Nom}", d.Mini, !Calculs.Compte, "Le total écrit sur la pièce. C'est ce qui vous protège le mieux à cette place.") } : [],
    ];

    public static double GardeActuelle(ChoixPerso c, (string Cle, string Nom, double Mini, bool Office, string Aide) g) => c.Garder.TryGetValue(g.Cle, out double v) ? v : g.Office ? g.Mini : 0;

    // Le calcul, corrigé par le joueur. office : avec ce que l'outil coche de lui-même dans « à garder ».
    public Besoins Regler(ChoixPerso c, Stuff.Plus plus, int niveau, bool office = true)
    {
        double? D(Dictionary<string, double> d, string cle) => d.TryGetValue(cle, out double v) ? v : null;
        double Garde((string Cle, string Nom, double Mini, bool Office, string Aide) g) => office ? GardeActuelle(c, g) : c.Garder.GetValueOrDefault(g.Cle);
        var voulues = c.Minis.Keys.Union(c.Maxis.Keys).Where(k => !c.Non.Contains(k)).Select(k => (k, D(c.Minis, k), D(c.Maxis, k))).ToList();
        var ajoutees = Ajoutees(c).Where(l => !c.Non.Contains(l.Stat)).ToArray();
        // Une ligne ajoutée que l'outil ne sait pas peser doit être là, quelle que soit sa valeur.
        foreach (var l in ajoutees) if (l.Max <= 0 && voulues.All(v => v.Item1 != l.Stat)) voulues.Add((l.Stat, null, null));
        var exigences = new List<(string, double?, double?)>();
        foreach (var g in AGarder.Where(g => g.Cle != "Defense"))
            if (Garde(g) is > 0 and var mini) exigences.Add(($"pseudo.pseudo_total_{g.Cle.ToLowerInvariant()}{(g.Aide.Contains('%') ? "_resistance" : "")}", mini, null));
        double haut = Lignes.Max(l => l.Poids * l.Valeur);
        var lignes = Lignes.Where(l => !c.Non.Contains(l.Ligne.Stat)).Concat(ajoutees.Where(l => l.Max > 0).Select(l => new Besoin(l, l.Bonne, 0, Math.Max(0.01, Math.Round(haut / 2 / l.Bonne, 2)), "ajoutée par vous"))).ToArray();
        var garde = AGarder.FirstOrDefault(g => g.Cle == "Defense");
        double mieux = garde.Cle is null ? 0 : Garde(garde);
        return this with { Lignes = lignes, Exigences = [.. exigences], Voulues = [.. voulues], Manque = Math.Clamp(c.Manque, 0, Math.Max(0, voulues.Count - 1)), Refus = c.Refus, Defense = Defense is { } d && !(mieux == 0 && c.Garder.ContainsKey("Defense")) ? (d.Nom, d.Cle, mieux > 0 ? mieux : d.Mini) : null, DefenseExigee = mieux > 0, Plus = plus, Niveau = niveau };
    }

    // Les lignes ajoutées par le joueur que le calcul ne montre pas déjà.
    public LigneStuff[] Ajoutees(ChoixPerso c) => [.. c.Ajouts.Where(a => Lignes.All(l => l.Ligne.Stat != a)).Select(a => Stuff.Ligne(Type, a)).OfType<LigneStuff>()];

    // La recherche pondérée : les meilleures pour ce personnage en premier, dans son budget.
    // mini : seulement au-dessus de ce prix. niveaux : seulement avec des niveaux de compétences en plus.
    public JsonObject Requete(double budget, int niveau, bool defense, string? tri = null, double exigence = 0, double mini = 0, bool niveaux = false)
    {
        // Ouvert par un lien, le site oublie le tri et range par prix : on lui demande donc une note minimum,
        // une part de ce que vaut une pièce avec les quatre meilleures lignes à leur valeur courante.
        // Un attribut qui manquerait écrase tout le reste : là, il compte comme une bonne ligne, pas plus.
        var autres = Lignes.Where(l => !l.Effets.Contains(Portable)).Select(l => l.Poids * l.Valeur).OrderDescending().ToArray();
        double haut = autres.FirstOrDefault(100);
        Besoin[] lignes = [.. Lignes.Select(l => l.Poids * l.Valeur > haut ? l with { Poids = Math.Round(haut / l.Valeur, 2) } : l)];
        double note = exigence > 0 ? Math.Round(exigence * (autres.Length > 0 ? autres.Take(4).Sum() : haut)) : 1;
        var f = Stuff.Filtres(Type.Site, budget, Niveau > 0 ? Niveau : niveau, Plus);
        if (mini > 0 && f["trade_filters"]!["filters"]!["price"] is JsonObject prix) prix["min"] = Math.Max(Math.Round(mini), prix["min"]?.GetValue<double>() ?? 0);
        if (Portables.Length > 0)
        {
            // Les bornes du joueur passent avant.
            if (f["req_filters"]?["filters"] is not JsonObject port) f["req_filters"] = new JsonObject { ["filters"] = port = [] };
            foreach (var (cle, max) in Portables) if (!port.ContainsKey(cle)) port[cle] = new JsonObject { ["max"] = max };
        }
        if ((defense || DefenseExigee) && Defense is { } d) Stuff.Chiffrer(f, new JsonObject { [d.Cle] = new JsonObject { ["min"] = d.Mini } });
        var poids = new JsonObject { ["type"] = "weight", ["value"] = new JsonObject { ["min"] = Math.Max(1, note) }, ["filters"] = new JsonArray([.. lignes.Select(l => (JsonNode)new JsonObject { ["id"] = l.Ligne.Stat, ["value"] = new JsonObject { ["weight"] = l.Poids } })]) };
        var groupes = new JsonArray();
        if (lignes.Length > 0) groupes.Add(poids);
        static JsonNode F((string Stat, double? Mini, double? Maxi) e) { var o = new JsonObject { ["id"] = e.Stat }; if (Stuff.Borne(e.Mini, e.Maxi) is { } b) o["value"] = b; return o; }
        var toutes = Manque > 0 ? Exigences : [.. Exigences, .. Voulues];
        if (toutes.Length > 0 || lignes.Length == 0) groupes.Add(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray([.. toutes.Select(F)]) });
        if (Manque > 0) groupes.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = Voulues.Length - Manque }, ["filters"] = new JsonArray([.. Voulues.Select(F)]) });
        if (Refus.Length > 0) groupes.Add(new JsonObject { ["type"] = "not", ["filters"] = new JsonArray([.. Refus.Select(x => (JsonNode)new JsonObject { ["id"] = x })]) });
        if (niveaux) groupes.Add(new JsonObject { ["type"] = "count", ["value"] = new JsonObject { ["min"] = 1 }, ["filters"] = new JsonArray([.. LignesNiveaux.Select(l => (JsonNode)new JsonObject { ["id"] = l.Ligne.Stat })]) });
        if (lignes.Length == 0) (tri, exigence) = ("price", 1);
        return Stuff.Demande(groupes, f, tri ?? (exigence > 0 ? "price" : "statgroup.0"), exigence > 0 ? "asc" : "desc", Plus?.Filtres.Nom);
    }

    // ---- Le calcul : la pièce est vidée de ses lignes, puis chaque ligne possible est essayée dessus. ----

    // Une valeur de défense courante pour cette place au niveau 90.
    private static readonly Dictionary<string, (double Armure, double Bouclier)> Courantes = new() { ["Helmet"] = (300, 100), ["Body Armour"] = (800, 250), ["Gloves"] = (200, 60), ["Boots"] = (200, 60), ["Shield"] = (450, 110), ["Focus"] = (0, 110) };
    private static readonly Dictionary<string, string> Bases = new() { ["Helmet"] = "Iron Crown", ["Body Armour"] = "Rusted Cuirass", ["Gloves"] = "Stocky Mitts", ["Boots"] = "Rough Greaves", ["Belt"] = "Rawhide Belt", ["Amulet"] = "Crimson Amulet", ["Ring"] = "Iron Ring" };

    public static async Task<Besoins> CalculerAsync(Calculs calculs, Personnage perso, string place, TypeStuff type, Personnage.Piece? piece, string priorite, Action<string> etat)
    {
        var (degats, solidite) = Achats.Priorites(priorite);
        etat($"Calcul de ce qu'il vous faut : {place}...");
        await perso.ReperesAsync();
        bool arme = type.Groupe == "Armes";
        string socle = await SocleAsync(calculs, type, piece, arme);
        var vide = await perso.EssayerAsync(place, socle, false);
        // Une arme garde ses lignes pour le calcul : ce que ses attributs permettent de porter se mesure sans eux.
        string[] sans = arme ? [.. socle.Split('\n').Where(l => !Attribut().IsMatch(l))] : [];
        var nu = arme && sans.Length < socle.Split('\n').Length ? await perso.EssayerAsync(place, string.Join("\n", sans), false) : vide;
        double V(Comparaison c, string cle) => c.Valeurs.GetValueOrDefault(cle).Apres;
        (double Gain, string Effets) Peser(Comparaison c)
        {
            double P(string cle) => V(vide, cle) is > 0 and var a ? (V(c, cle) - a) / a * 100 : 0;
            double E(string cle) => V(c, cle) - V(vide, cle);
            // Les mêmes poids que pour classer les annonces : dégâts et solidité d'abord.
            double g = degats * P("TotalDPS") + solidite * (P("TotalEHP") + 0.5 * P("PhysicalMaximumHitTaken")) + 0.6 * P("Life") + 0.15 * P("Mana") + 0.25 * E("ChaosResist") + 50 * E("EffectiveMovementSpeedMod") + 25 * (vide.Manques.Length - c.Manques.Length);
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
        return new(place, type, lignes, [.. resistances], [.. nu.Manques.Distinct()], defense, lignes.Any(l => l.Ligne.Texte.Contains("Physical Damage") && l.Gain > 0));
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

    private static Regex Attribut() => new(@"^(\{[^}]*\})*\+?\d+ to (.*(Strength|Dexterity|Intelligence)|all Attributes)");
    private static Regex Entete() => new(@"^(Quality|Sockets|Rune|LevelReq|Charm Slots|Item Level): ?");
}
