using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

// Une annonce, essayée sur le personnage telle quelle, puis avec les runes de la pièce actuelle.
public sealed record Offre(string Nom, string Rarete, string[] Lignes, string Prix, double Exalts, string Vendeur, string Age, string? Lien, int Niveau, Comparaison Essai, Comparaison? AvecRunes, double Rarity, double RarityActuelle, Points Points, string[] Perdus)
{
    public string Texte { get; init; } = ""; // l'objet entier, pour l'essayer avec d'autres
    public double Note => Points.Total; // 0 : aussi bien que la pièce portée
    public bool MesRunes { get; init; } // les points sont comptés avec les runes de la pièce actuelle
    public Comparaison Mesure => MesRunes ? AvecRunes! : Essai;
    // Ce qui l'empêche d'être portée, si deux points d'arbre au plus ne suffisent pas.
    public bool Bloquee => Points.PointsArbre(Essai) is null;
    // Gain de DPS si l'ennemi résiste au Chaos : seulement quand la pièce en fait dépendre une bonne part.
    public (double Sans, double Avec)? Chaos { get; init; }
}

// Cherche sur le site de vente (achat immédiat seulement) et essaie chaque annonce sur le
// personnage. N'achète rien et n'écrit à personne.
public sealed partial class Achats(Calculs calculs, Personnage perso)
{
    public static readonly string[] Places = ["Weapon 1", "Weapon 2", "Helmet", "Body Armour", "Gloves", "Boots", "Belt", "Amulet", "Ring 1", "Ring 2"];
    public static string Genre(string place) => place.StartsWith("Weapon") ? "Weapon" : place.TrimEnd('1', '2', ' ');

    // Lignes que les chiffres du tableau ne montrent pas, mais dont la perte se sent en jeu.
    private static readonly (string Nom, Regex Motif)[] Importantes =
    [
        ("Mana Leech", new(@"leech.*damage as mana", RegexOptions.IgnoreCase)), ("Life Leech", new(@"leech.*damage as life", RegexOptions.IgnoreCase)), ("Movement Speed", new(@"increased movement speed", RegexOptions.IgnoreCase)),
        ("Spirit", new(@"to spirit", RegexOptions.IgnoreCase)), ("Skill de la pièce", new(@"^grants skill", RegexOptions.IgnoreCase)), ("Charm Slot", new(@"charm slot", RegexOptions.IgnoreCase)),
    ];

    public const string Onction = "Onction à refaire";
    public string? Lien { get; private set; }
    public int Essayees { get; private set; }
    public Offre[] Mesurees { get; private set; } = []; // toutes celles de la dernière recherche, même les moins bonnes

    // Le type de pièce de cette place : celui de l'arme portée pour les armes.
    public static TypeStuff TypePour(string place, Personnage.Piece? actuelle) => !place.StartsWith("Weapon") ? Stuff.Type(Genre(place))
        : Stuff.Types.FirstOrDefault(t => t.Site == Arme(actuelle?.Base is { Length: > 0 } b ? b : actuelle?.Nom.Split(", ").Last() ?? "")) ?? throw new ErreurCalcul("Type d'arme non reconnu : équipez une arme à cette place, puis mettez le personnage à jour.");

    public Task<Besoins> BesoinsAsync(string place, Personnage.Piece? actuelle, string priorite, Action<string> etat) => Besoins.CalculerAsync(calculs, perso, place, TypePour(place, actuelle), actuelle, priorite, etat);

    // Une question au site : une tranche de prix et un ordre. Il ne montre que 50 annonces par question, les
    // premières de cet ordre : sans tranches, tout ce qui est un peu moins cher que le budget reste caché.
    // Pages : de 10 annonces. Le site compte chaque page lue, et fait attendre au-delà d'environ 75 en 5 minutes.
    private sealed record Question(double Min, double Max, int Pages, string? Tri = null, bool Defense = false, bool Niveaux = false, bool Libre = false);
    private static bool Attribut(string stat) => stat is "pseudo.pseudo_total_strength" or "pseudo.pseudo_total_dexterity" or "pseudo.pseudo_total_intelligence";
    public const int Resistance = 50; // Chaos Resistance d'un ennemi moins favorable que celui du moteur

    private static List<Question> Questions(Besoins b, double budget, bool bref)
    {
        double[] parts = bref ? [1, 0.35, 0.08, 0] : [1, 0.6, 0.32, 0.15, 0.05, 0];
        // Tout le budget d'abord : si le site coupe court, l'essentiel est vu.
        var tranches = parts.Zip(parts.Skip(1), (haut, bas) => (Min: Math.Floor(budget * bas), Max: Math.Max(1, Math.Round(budget * haut)))).Where(x => x.Max > x.Min && x.Max >= 1).DistinctBy(x => x.Max).ToArray();
        var l = new List<Question>();
        int grande = bref ? 3 : 5, petite = bref ? 2 : 3;
        foreach (var (min, max) in tranches)
        {
            l.Add(new(min, max, grande));
            if (b.Arme && b.Attaque)
            {
                // Physical DPS, avec et sans niveaux en plus : ces lignes se multiplient, les poids ne le voient pas.
                if (b.LignesNiveaux.Length > 0) l.Add(new(min, max, petite, "pdps", Niveaux: true));
                l.Add(new(min, max, petite, bref ? "dps" : "pdps"));
                if (!bref && max >= budget * 0.5) l.Add(new(min, max, petite, "dps"));
            }
            // Les lignes ne disent rien de l'armure de la pièce elle-même.
            else if (b.Defense is { } d && !b.DefenseExigee && (!bref || max >= budget * 0.3)) l.Add(new(min, max, petite, Defense: true));
        }
        // Les plus fortes même si un attribut manque : le joueur doit savoir qu'elles existent.
        if (!bref && b.Exigences.Any(e => Attribut(e.Stat))) l.Add(new(0, Math.Max(1, Math.Round(budget)), petite, b.Arme && b.Attaque ? "pdps" : null, Libre: true));
        // D'abord un tour de toutes les tranches par les points, puis les autres ordres.
        return [.. l.OrderBy(q => q.Tri is null && !q.Defense && !q.Libre ? 0 : 1)];
    }

    // Les attributs demandés qu'il pourrait avoir : les siens, moins ceux de la pièce remplacée, plus ce que la
    // nouvelle et deux points d'arbre peuvent donner. L'essai, ensuite, compte juste.
    private (string, double)[] Portables(TypeStuff type, Personnage.Piece? actuelle)
    {
        if (type.Groupe is not ("Armes" or "Armures")) return [];
        double Donne(string nom) => (actuelle?.Lignes ?? []).Where(l => !l.StartsWith("Bonded")).Select(l => LigneAttribut().Match(l)).Where(m => m.Success && (m.Groups[2].Value.Contains(nom) || m.Groups[2].Value.Contains("all Attributes"))).Sum(m => double.Parse(m.Groups[1].Value));
        double Plus(string nom) => type.Lignes.Where(l => l.Texte == $"# to {nom}").Select(l => l.Max).DefaultIfEmpty(0).Max() + 10;
        return [.. new[] { ("str", "Str", "Strength"), ("dex", "Dex", "Dexterity"), ("int", "Int", "Intelligence") }.Select(a => (a.Item1, Math.Max(0, Math.Floor(perso.V(a.Item2) - Donne(a.Item3) + Plus(a.Item3)))))];
    }

    // Lit beaucoup d'annonces, dans l'ordre du site. Rend aussi combien de questions sont restées sans réponse.
    private async Task<(List<JsonNode[]> Listes, int Restantes, string Ligue)> RecolterAsync(string place, double budget, Besoins besoins, bool bref, Action<string> etat)
    {
        var listes = new List<JsonNode[]>();
        var questions = Questions(besoins, budget, bref);
        var vides = new HashSet<double>(); // tranches vues en entier : inutile d'y demander un autre ordre
        string ligue = "";
        double attendu = 0;
        int lues = 0;
        for (int n = 0; n < questions.Count; n++)
        {
            if (Arret.IsCancellationRequested) return (listes, questions.Count - n, ligue);
            var q = questions[n];
            if (vides.Contains(q.Max) && !q.Libre) continue;
            etat($"Recherche {n + 1} sur {questions.Count} : de {q.Min:0} à {q.Max:0} ex, {(q.Niveaux ? "avec des niveaux de Skills" : q.Defense ? $"avec beaucoup de {besoins.Defense?.Nom}" : q.Tri is null ? "les plus utiles pour vous" : q.Tri == "dps" ? "le plus de DPS" : "le plus de Physical DPS")}. {lues} annonces lues...");
            var b = besoins.Plus is { Filtres.MemeMonnaie: true, Brut: > 0 } p ? besoins with { Plus = p with { Brut = p.Brut * q.Max / budget } } : besoins;
            double min = besoins.Plus is { Filtres.MemeMonnaie: true, Brut: > 0 } m ? m.Brut * q.Min / budget : q.Min;
            if (q.Libre) b = b with { Exigences = [.. b.Exigences.Where(e => !Attribut(e.Stat))] };
            var liste = new List<JsonNode>();
            try
            {
                while (true)
                {
                    var r = await calculs.AppelerAsync("trade_search", new() { ["slot"] = place, ["raw"] = true, ["query"] = b.Requete(q.Max, perso.Niveau + 5, q.Defense, q.Tri, 0, min, q.Niveaux), ["pages"] = q.Pages, ["limit"] = 20, ["offset"] = liste.Count }, 280);
                    Lien ??= Site.Adresse(r["link"]);
                    ligue = r["league"]?.GetValue<string>() ?? ligue;
                    var l = r["listings"]?.AsArray() ?? [];
                    liste.AddRange(l.Where(a => a?["item"] is not null)!);
                    if (l.Count == 0 || r["next_offset"] is null) break;
                }
            }
            catch (ErreurCalcul e) when (Attente().Match(e.Message) is { Success: true } w)
            {
                // Le site dit combien de temps attendre : on l'attend s'il est court, sinon on fait avec ce qu'on a.
                int secondes = int.Parse(w.Groups[1].Value) + 2;
                if (listes.Count == 0 && secondes > 300) throw;
                if (listes.Count > 0 && (attendu += secondes) > (bref ? 60 : 150)) { Journal.Noter($"achats, {place} : le site demande {secondes} s, arrêt à {n} recherches sur {questions.Count}"); return (listes, questions.Count - n, ligue); }
                for (; secondes > 0 && !Arret.IsCancellationRequested; secondes--) { etat($"Le site de vente demande d'attendre encore {secondes} s. {lues} annonces déjà lues."); await Task.Delay(1000); }
                n--;
                continue;
            }
            if (q.Tri is null && !q.Defense && !q.Libre && liste.Count < 10 * q.Pages) vides.Add(q.Max);
            lues += liste.Count;
            listes.Add([.. liste]);
        }
        return (listes, 0, ligue);
    }

    // Les points d'une annonce d'après ses seules lignes : une estimation rapide, pour choisir lesquelles essayer
    // en vrai. Une résistance au-delà de ce qu'il manque ne compte presque plus.
    public static double Estimer(Besoins b, string[] mods)
    {
        double total = 0;
        foreach (var l in b.Lignes)
        {
            double v = mods.Select(m => b.Motif(l.Ligne).Match(m)).Where(m => m.Success).Sum(m => Enumerable.Range(1, m.Groups.Count - 1).Average(i => double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture)));
            if (v == 0) continue;
            if (b.Resistances.FirstOrDefault(r => l.Ligne.Texte == $"#% to {r.Nom} Resistance") is { Nom: not null } r) { double utile = Math.Max(1, r.Mini); total += l.Gain * (Math.Min(v, utile) + 0.1 * Math.Max(0, v - utile)) / Math.Min(l.Valeur, utile); }
            else total += l.Gain * v / Math.Max(1e-6, l.Valeur);
        }
        return total;
    }

    // Trop d'annonces pour toutes les essayer : les plus prometteuses de chaque point de vue, à tous les prix.
    // Le tour de chaque liste assure qu'une pièce bonne d'une façon que les points ne voient pas soit essayée.
    private static List<JsonNode> Choisir(List<JsonNode[]> listes, Besoins b, int combien)
    {
        static string Clef(JsonNode a) => a["seller"] + "|" + a["item"];
        var toutes = listes.SelectMany(l => l).DistinctBy(Clef).ToList();
        if (toutes.Count <= combien) return toutes;
        var points = toutes.ToDictionary(Clef, a => Estimer(b, Mods(a["item"]!.GetValue<string>())));
        var ordres = listes.Append([.. toutes.OrderByDescending(a => points[Clef(a)])]).Concat(listes.Select(l => l.OrderByDescending(a => points[Clef(a)]).ToArray())).ToArray();
        var pris = new Dictionary<string, JsonNode>();
        for (int rang = 0; pris.Count < combien && rang < toutes.Count; rang++)
            foreach (var o in ordres) if (rang < o.Length && pris.Count < combien) pris.TryAdd(Clef(o[rang]), o[rang]);
        return [.. pris.Values];
    }

    private static string[] Mods(string texte)
    {
        var lignes = texte.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return [.. lignes.Skip(Array.FindIndex(lignes, l => l.StartsWith("Implicits:")) + 1).Select(l => Balise().Replace(l, "")).Where(l => !l.StartsWith("Rune:") && !l.Contains("Bonded"))];
    }

    public CancellationToken Arret { get; set; } // arrêt demandé : on classe ce qui est déjà lu
    public int Lues { get; private set; }
    public int Restantes { get; private set; } // recherches que le site n'a pas laissé faire
    public int Cachees { get; private set; } // battues par une annonce moins chère

    public async Task<Offre[]> ChercherAsync(string place, double budget, Besoins besoins, string priorite, Personnage.Piece? actuelle, Action<string> etat, bool bref = false)
    {
        Lien = null;
        besoins = besoins with { Portables = Portables(besoins.Type, actuelle) };
        (var listes, Restantes, string ligue) = await RecolterAsync(place, budget, besoins, bref, etat);
        Lues = listes.SelectMany(l => l).DistinctBy(a => a["seller"] + "|" + a["item"]).Count();
        Taux.Verifier([.. listes.SelectMany(l => l)]);
        var annonces = Choisir(listes, besoins, bref ? 140 : 400);
        Essayees = annonces.Count;
        await perso.ReperesAsync();
        var offres = new List<Offre>();
        int fait = 0;
        foreach (var a in annonces)
        {
            if (Arret.IsCancellationRequested && offres.Count >= 40) break;
            if (++fait % 10 == 1) etat($"Essai sur votre personnage : {fait} sur {annonces.Count} ({Lues} annonces lues)...");
            if (await EssayerAsync(a, place, ligue, priorite, actuelle) is { } o) offres.Add(o);
        }
        // Le site convertit les prix à sa façon : on revérifie le budget.
        offres = [.. offres.Where(o => o.Exalts <= budget * 1.02)];
        // Les runes se remettent : les meilleures sont comptées aussi avec celles de la pièce actuelle.
        if (place is not ("Belt" or "Amulet") && !place.StartsWith("Ring"))
        {
            etat("Essai avec vos runes...");
            Func<Offre, double>[] vues = [o => o.Note, Avantage, o => o.Points.Degats, o => o.Points.Solidite];
            foreach (var o in vues.SelectMany((v, i) => offres.OrderByDescending(v).Take(bref ? 15 : i == 0 ? 60 : 20)).Distinct().ToArray())
                try
                {
                    var c = await perso.EssayerAsync(place, o.Texte, true);
                    var p = Points.Compter(c, o.Rarity - o.RarityActuelle, priorite, o.Perdus);
                    offres[offres.IndexOf(o)] = p.Total > o.Note ? o with { AvecRunes = c, Points = p, MesRunes = true } : o with { AvecRunes = c };
                }
                catch (ErreurCalcul e) { Journal.Noter("achats : " + e.Message); }
        }
        Mesurees = [.. offres];
        // D'un même unique, on garde le meilleur et le plus avantageux.
        var bons = offres.GroupBy(o => o.Rarete == "UNIQUE" ? o.Nom : o.Nom + o.Vendeur).SelectMany(g => new[] { g.MaxBy(o => o.Note)!, g.MaxBy(Avantage)! }.Distinct()).ToArray();
        // Battue : une autre, pas plus chère, fait au moins aussi bien en tout.
        bool Bat(Offre x, Offre o) => x.Exalts <= o.Exalts && x.Note >= o.Note && (x.Exalts < o.Exalts || x.Note > o.Note) && x.Points.Degats >= o.Points.Degats - 0.5 && x.Points.Solidite >= o.Points.Solidite - 0.5 && (x.Niveau <= perso.Niveau || o.Niveau > perso.Niveau);
        var restent = bons.Where(o => !bons.Any(x => Bat(x, o))).OrderByDescending(o => o.Note).ToArray();
        Cachees = bons.Length - restent.Length;
        restent = [.. restent.Where(o => !o.Bloquee).Take(30), .. restent.Where(o => o.Bloquee).OrderByDescending(o => o.Note - o.Points.Port).Take(3)];
        if (!bref) for (int i = 0; i < restent.Length; i++) if (restent[i] is var o && o.Points.Degats > 1 && o.Lignes.Any(l => l.Contains("Chaos Damage", StringComparison.OrdinalIgnoreCase)))
            try
            {
                double sans = (o.Mesure.Valeurs["TotalDPS"].Apres / o.Mesure.Valeurs["TotalDPS"].Avant - 1) * 100, avec = await perso.DpsFaceAuChaosAsync(place, o.Texte, o.MesRunes || place == "Amulet", Resistance);
                if (sans - avec >= 1) restent[i] = o with { Chaos = (sans, avec) };
            }
            catch (ErreurCalcul e) { Journal.Noter("achats, chaos : " + e.Message); }
        return restent;
    }

    // Une annonce, essayée telle que vendue. L'onction de l'amulette se refait : on compte avec.
    private async Task<Offre?> EssayerAsync(JsonNode a, string place, string ligue, string priorite, Personnage.Piece? actuelle)
    {
        string texte = a["item"]!.GetValue<string>();
        Comparaison c;
        try { c = await perso.EssayerAsync(place, texte, place == "Amulet"); }
        catch (ErreurCalcul e) { Journal.Noter("achats : " + e.Message); return null; }
        var lignes = texte.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string[] mods = Mods(texte), portees = actuelle?.Lignes ?? [];
        double rarity = Rarity(mods), avant = Rarity(portees), montant = a["price"]?["amount"]?.GetValue<double>() ?? 0;
        string vendeur = a["seller"]?.GetValue<string>() ?? "", monnaie = a["price"]?["currency"]?.GetValue<string>() ?? "";
        string[] perdus = [.. Importantes.Where(i => portees.Any(l => i.Motif.IsMatch(l)) && !mods.Any(l => i.Motif.IsMatch(l))).Select(i => i.Nom)];
        if (portees.FirstOrDefault(l => l.StartsWith("Allocates ")) is { } onction && !mods.Contains(onction)) perdus = [.. perdus, Onction];
        return new($"{lignes.ElementAtOrDefault(1)}, {lignes.ElementAtOrDefault(2)}", lignes[0].Replace("Rarity:", "").Trim().ToUpperInvariant(), mods, $"{montant:0.##} {monnaie}", Taux.Exalts(a), vendeur == "" ? "?" : vendeur, Site.Duree(a["age"]?.GetValue<string>() ?? ""),
            Site.Annonce(ligue, lignes.ElementAtOrDefault(lignes[0].ToUpperInvariant() is var genre && (genre.EndsWith("MAGIC") || genre.EndsWith("NORMAL")) ? 1 : 2) ?? "", vendeur, montant, monnaie, lignes[0].ToUpperInvariant().EndsWith("UNIQUE") ? lignes.ElementAtOrDefault(1) : null),
            lignes.FirstOrDefault(l => l.StartsWith("LevelReq:")) is { } n && int.TryParse(n[9..], out int niveau) ? niveau : 0, c, null, rarity, avant, Points.Compter(c, rarity - avant, priorite, perdus), perdus) { Texte = texte };
    }

    // Toutes les pièces, l'une après l'autre : pour chacune, la plus avantageuse et la meilleure ; s'il
    // n'y a pas mieux, le compromis le plus proche. Rend null quand le site n'a pas répondu.
    public async Task InvestirAsync(double budget, string priorite, IReadOnlyList<Personnage.Piece> pieces, Action<string> etat, Action<string, Offre[]?> trouve, CancellationToken arret, IReadOnlyList<string>? places = null, Func<string, Besoins, Besoins>? regler = null, Action<string, Offre[]>? candidats = null)
    {
        places ??= Places;
        for (int n = 0; n < places.Count && !arret.IsCancellationRequested; n++)
        {
            string place = places[n];
            var piece = pieces.FirstOrDefault(p => p.Place == place);
            void Dire(string t) => etat($"{place} ({n + 1} sur {places.Count}) : {char.ToLower(t[0]) + t[1..]}");
            var tout = new List<Offre>();
            bool repondu = false;
                for (int essai = 0; essai < 3 && !arret.IsCancellationRequested; essai++)
                    try
                    {
                        var b = await BesoinsAsync(place, piece, priorite, Dire);
                        tout.AddRange(await ChercherAsync(place, budget, regler?.Invoke(place, b) ?? b, priorite, piece, Dire, true));
                        candidats?.Invoke(place, Mesurees);
                        repondu = true;
                        break;
                    }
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
            var bons = tout.Where(o => !o.Bloquee && o.Niveau <= perso.Niveau).ToArray();
            trouve(place, !repondu ? null : bons.Length == 0 ? [] : bons.Any(o => o.Note > 0) ? [.. new[] { bons.MaxBy(Avantage)!, bons.MaxBy(o => o.Note)! }.Distinct()] : [bons.MaxBy(o => o.Note)!]);
        }
    }

    // Le gain rapporté au prix, sans écraser les objets chers.
    public static double Avantage(Offre o) => o.Bloquee || o.Note <= 0 ? 0 : o.Note / Math.Log(o.Exalts + 20);

    public static (double Degats, double Solidite) Priorites(string p) => p switch { "Dégâts" => (1.6, 0.5), "Solidité" => (0.5, 1.6), _ => (1.0, 1.0) };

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
                "Staff" => bloc.Contains("Warstaff") ? "weapon.warstaff" : "weapon.staff", "Talisman" => "weapon.talisman", "Shield" => "armour.shield", "Focus" => "armour.focus", "Quiver" => "armour.quiver", _ => null,
            };
        }
        return null;
    }

    public static double Rarity(IEnumerable<string> lignes) => lignes.Select(l => LigneRarity().Match(l)).Where(m => m.Success).Sum(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));


    [GeneratedRegex(@"wait (\d+) more seconds")] private static partial Regex Attente();
    [GeneratedRegex(@"^\+?(\d+) to (.*(?:Strength|Dexterity|Intelligence|all Attributes).*)$")] private static partial Regex LigneAttribut();
    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Balise();
    [GeneratedRegex(@"type = ""([^""]+)""")] private static partial Regex TypeArme();
    [GeneratedRegex(@"([\d.]+)% increased Rarity of Items found", RegexOptions.IgnoreCase)] private static partial Regex LigneRarity();
}
