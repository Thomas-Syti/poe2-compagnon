using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using OpenCvSharp;
using Poe2Pricer.Core;

namespace Compagnon;

// Une ligne d'une annonce. Texte null : elle n'a pas pu être lue avec certitude, elle n'est pas comptée.
public sealed record LigneMarche(string Brut, string? Texte, char Repere, bool Fixe, bool Rune);

// Une annonce de la fenêtre des résultats du marché du jeu.
public sealed record AnnonceMarche(Box Carte, string Nom, string Base, string Type, string Rarete, LigneMarche[] Lignes, int Niveau, int Qualite, bool Corrompu, string Prix, string Vendeur)
{
    public string[] NonLues => [.. Lignes.Where(l => l.Texte is null).Select(l => l.Brut)];

    // Les places où elle peut aller.
    public string[] Places => Type switch
    {
        "Helmet" or "Body Armour" or "Gloves" or "Boots" or "Belt" or "Amulet" => [Type],
        "Ring" => ["Ring 1", "Ring 2"],
        "Shield" or "Focus" or "Quiver" or "Buckler" => ["Weapon 2"],
        // Certains personnages portent une arme à deux mains dans chaque main : la deuxième place est essayée si une arme y est.
        "One Hand Sword" or "One Hand Axe" or "One Hand Mace" or "Dagger" or "Claw" or "Flail" or "Wand" or "Spear" or "Two Hand Sword" or "Two Hand Axe" or "Two Hand Mace" or "Bow" or "Crossbow" or "Staff" or "Talisman" or "Sceptre" => ["Weapon 1", "Weapon 2"],
        "Jewel" => ["Socket #1"], "Charm" => ["Charm 1", "Charm 2"],
        _ => [],
    };

    public bool Runes => Type is not ("Ring" or "Belt" or "Amulet" or "Jewel" or "Charm");

    // L'objet écrit comme le moteur de calcul le lit : d'abord les lignes de la base et des runes, puis les autres.
    public string Ecrire()
    {
        var hautes = Lignes.Where(l => l is { Texte: not null, Fixe: true }).ToArray();
        string sockets = Type is "Body Armour" or "Two Hand Sword" or "Two Hand Axe" or "Two Hand Mace" or "Staff" or "Bow" or "Crossbow" or "Talisman" or "One Hand Sword" or "One Hand Axe" or "One Hand Mace" ? "S S" : "S";
        return string.Join("\n", [$"Rarity: {Rarete}", Nom, Base, .. Runes ? new[] { $"Quality: {Math.Max(20, Qualite)}", $"Sockets: {sockets}" } : [], $"LevelReq: {Niveau}", $"Implicits: {hautes.Length}",
            .. hautes.OrderByDescending(l => l.Rune).Select(l => (l.Rune ? "{enchant}{rune}" : "") + l.Texte), .. Lignes.Where(l => l is { Texte: not null, Fixe: false }).Select(l => l.Texte!), .. Corrompu ? new[] { "Corrupted" } : []]);
    }
}

// Les lignes et les bases que le jeu connaît, d'après les données du moteur de calcul.
public sealed partial class Lexique
{
    // Modele : « #% increased Movement Speed ». Bornes : le plus petit et le plus grand possible pour chaque nombre.
    public sealed record Modele(string Texte, string Cle, (double Min, double Max)[] Bornes, bool Rune, bool Autre);
    public sealed record Base(string Nom, string Cle, string Type, string[] Implicites);

    private static readonly Lock verrou = new();
    private static Lexique? un;
    public static Lexique Lire() { lock (verrou) return un ??= new(); }

    public Modele[] Modeles { get; }
    public Base[] Bases { get; }
    private readonly ILookup<int, Modele> parLongueur;
    private readonly ConcurrentDictionary<string, (Modele? M, int D)> vus = new();

    private Lexique()
    {
        string d = Path.Combine(Calculs.Dossier, "Data");
        var tous = new Dictionary<string, (string Texte, (double, double)[] Bornes, bool Rune, bool Autre)>();
        void Ajouter(string ligne, bool rune)
        {
            ligne = Balise().Replace(ligne, "").Trim();
            if (ligne.Length < 8 || !ligne.Contains(' ') || ligne.Contains("\\n")) return;
            var bornes = new List<(double, double)>();
            string t = Nombre().Replace(ligne, m =>
            {
                double a = D(m.Groups[1].Success ? m.Groups[1].Value : m.Value), b = m.Groups[2].Success ? D(m.Groups[2].Value) : a;
                bornes.Add((Math.Min(a, b), Math.Max(a, b)));
                return "#";
            });
            if (tous.TryGetValue(t, out var x) && x.Bornes.Length == bornes.Count)
                tous[t] = (t, [.. x.Bornes.Zip(bornes, (p, q) => (Math.Min(p.Item1, q.Item1), Math.Max(p.Item2, q.Item2)))], x.Rune || rune, x.Autre || !rune);
            else if (!tous.ContainsKey(t)) tous[t] = (t, [.. bornes], rune, !rune);
        }
        foreach (var f in Directory.EnumerateFiles(d, "Mod*.lua"))
        {
            string nom = Path.GetFileName(f);
            if (nom is "ModMap.lua" or "ModCache.lua" or "ModScalability.lua") continue;
            foreach (Match m in Chaine().Matches(File.ReadAllText(f))) Ajouter(m.Groups[1].Value.Replace("\\\"", "\""), nom == "ModRunes.lua");
        }
        foreach (var f in Directory.EnumerateFiles(Path.Combine(d, "Uniques"), "*.lua"))
            foreach (var bloc in File.ReadAllText(f).Split("[[").Skip(1))
                foreach (var l in bloc.Split("]]")[0].Split('\n').Select(x => x.Trim()).Skip(3)) if (!Entete().IsMatch(l)) Ajouter(l, false);
        var bases = new List<Base>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(d, "Bases"), "*.lua"))
            foreach (Match m in UneBase().Matches(File.ReadAllText(f)))
            {
                string[] imp = UnImplicite().Match(m.Value) is { Success: true } i ? i.Groups[1].Value.Split("\\n") : [];
                foreach (var l in imp) Ajouter(l, false);
                bases.Add(new(m.Groups[1].Value, Cle(m.Groups[1].Value), m.Groups[2].Value, [.. imp.Select(Cle)]));
            }
        Modeles = [.. tous.Values.Select(x => new Modele(x.Texte, Cle(x.Texte), x.Bornes, x.Rune, x.Autre)).Where(m => m.Cle.Length >= 5)];
        Bases = [.. bases];
        parLongueur = Modeles.ToLookup(m => m.Cle.Length);
    }

    public static double D(string t) => double.Parse(t, CultureInfo.InvariantCulture);
    public static string Cle(string t) => new([.. t.ToLowerInvariant().Where(char.IsAsciiLetter)]);

    // Le modèle le plus proche ; null si aucun ne ressemble assez, ou si deux se valent.
    public (Modele? M, int D) Chercher(string cle) => vus.GetOrAdd(cle, c =>
    {
        int limite = Math.Max(1, c.Length / 9), mieux = limite + 1, second = 99;
        Modele? m = null;
        for (int l = c.Length - limite; l <= c.Length + limite; l++)
            foreach (var x in parLongueur[l])
            {
                int e = TitleReader.Distance(c, x.Cle);
                if (e < mieux) { if (m is not null && m.Cle != x.Cle) second = mieux; (m, mieux) = (x, e); }
                else if (m is not null && x.Cle != m.Cle && e < second) second = e;
            }
        return mieux > limite || mieux > 0 && second <= mieux ? (null, 99) : (m, mieux);
    });

    // Plusieurs textes peuvent avoir les mêmes lettres : celui qui a le bon nombre de nombres, et des bornes qui conviennent.
    // signe : le + ou le - lu devant la ligne ; un modèle au signe contraire n'est pas la même ligne.
    public Modele? Choisir(string cle, double[] n, char signe) => parLongueur[cle.Length].Where(m => m.Cle == cle && m.Bornes.Length == n.Length && !(signe == '-' && Signe(m.Texte) != '-' || signe == '+' && Signe(m.Texte) == '-'))
        .OrderByDescending(m => Signe(m.Texte) == signe).ThenByDescending(m => Convient(m, n)).ThenByDescending(m => m.Bornes.Length > 0 ? m.Bornes[0].Max : 0).FirstOrDefault();

    public static char Signe(string t) => Regex.Match(t, @"[+\-−–](?=[#\d])").Value is { Length: 1 } s ? s[0] == '+' ? '+' : '-' : ' ';

    // Le jeu augmente certaines lignes (qualité d'un bijou, plusieurs runes) : on laisse de la marge au-dessus, peu en dessous.
    public static bool Convient(Modele m, double[] n) => m.Bornes.Zip(n, (b, v) => b.Max <= 0 || v >= Math.Min(b.Min * 0.5, b.Min - 1) && v <= Math.Max(b.Max * (m.Rune ? 4 : 1.6), b.Max + 2)).All(x => x);

    [GeneratedRegex(@"\{[^}]*\}")] private static partial Regex Balise();
    [GeneratedRegex(@"\((-?[\d.]+)-(-?[\d.]+)\)|\d+(?:\.\d+)?")] private static partial Regex Nombre();
    [GeneratedRegex("(?<=(?:[,{]|^)\\s*)\"((?:[^\"\\\\]|\\\\.)*)\"(?=\\s*[,}])", RegexOptions.Multiline)] private static partial Regex Chaine();
    [GeneratedRegex(@"^(Source|League|Version|Variant|Implicits|Requires|LevelReq|Quality|Sockets|Selected|Has |Limited|Radius|Item Level|Corrupted|Upgrade|Crafted)\b.*:?")] private static partial Regex Entete();
    [GeneratedRegex(@"name = ""([^""]+)"",\s*type = ""([^""]+)"",(?:(?!\n\}).)*", RegexOptions.Singleline)] private static partial Regex UneBase();
    [GeneratedRegex(@"implicit = ""([^""]+)""")] private static partial Regex UnImplicite();
}

// Lit les annonces affichées par le marché du jeu. Regarde l'image, et rien d'autre.
public sealed partial class LecteurMarche
{
    // La colonne des annonces, dans l'image de référence (2560 x 1440) : elle ne bouge jamais.
    public static readonly Box Colonne = new(1312, 96, 790, 1330);
    private const int Prix = 2112, FinPrix = 2508, BasListe = 1400;
    private static readonly string[] Monnaies = ["divine", "chaos", "exalted", "regal", "annulment", "alchemy", "vaal", "augmentation", "transmutation", "mirror"];
    private readonly TitleReader[] yeux = [new(), new(), new()];
    private static readonly TextPrep[] Facons = [TextPrep.Plain, TextPrep.Binarised, TextPrep.Undimmed];

    // Les cartes entièrement visibles : un titre, puis un fond noir. Une carte coupée en bas est laissée.
    public static (Box Titre, Box Corps)[] Cartes(Mat image)
    {
        if (image.Width < 2540 || image.Height < 1400) return [];
        // Une bande assez à droite : les lignes surlignées en vert ne le sont que près des bords.
        using var bande = new Mat(image, new Rect(1428, 0, 44, image.Height));
        using var gris = new Mat();
        Cv2.CvtColor(bande, gris, ColorConversionCodes.BGR2GRAY);
        var noir = new bool[image.Height];
        for (int y = 0; y < image.Height; y++)
        {
            int n = 0;
            for (int x = 0; x < gris.Width; x++) if (gris.At<byte>(y, x) < 9) n++;
            noir[y] = n * 2 > gris.Width;
        }
        // Le dessous de la fenêtre est noir aussi : là, la bordure à gauche de la carte l'est également.
        double Dehors(int y) { using var r = new Mat(image, new Rect(1240, y, 40, 1)); var m = r.Mean(); return (m.Val0 + m.Val1 + m.Val2) / 3; }
        var cartes = new List<(Box, Box)>();
        for (int y = 100; y < image.Height;)
        {
            if (!noir[y] || Dehors(y) < 5) { y++; continue; }
            int haut = y, bas = y;
            for (int k = y; k < image.Height && k - bas <= 40; k++) if (noir[k] && Dehors(k) >= 5) bas = k;
            y = bas + 1;
            if (bas - haut < 90) continue;
            // Le titre, juste au-dessus : son ornement de gauche est plus clair que le fond de la liste.
            using var dessus = new Mat(image, new Rect(Colonne.X + 2, Math.Max(0, haut - 100), 30, haut - Math.Max(0, haut - 100)));
            using var g = new Mat();
            Cv2.CvtColor(dessus, g, ColorConversionCodes.BGR2GRAY);
            int t = g.Height - 1;
            while (t > 0 && g.Height - t < 8) t--;
            while (t > 0 && Cv2.Mean(new Mat(g, new Rect(0, t, g.Width, 1))).Val0 > 17) t--;
            int titre = g.Height - t;
            // Entière : elle finit avant le bas de la liste, sinon des lignes manquent.
            if (titre is < 40 or > 96 || bas > BasListe) continue;
            cartes.Add((new(Colonne.X, haut - titre, Colonne.Width, titre), new(Colonne.X, haut, Colonne.Width, bas - haut + 1)));
        }
        return [.. cartes];
    }

    private sealed record Rangee(double Y, string[] Lues, char Repere, bool Bleue);

    public async Task<AnnonceMarche[]> LireAsync(Mat image)
    {
        var lexique = await Task.Run(Lexique.Lire);
        var lues = new List<AnnonceMarche>();
        foreach (var (titre, corps) in Cartes(image)) if (await UneAsync(image, titre, corps, lexique) is { } a) lues.Add(a);
        return [.. lues];
    }

    private async Task<AnnonceMarche?> UneAsync(Mat image, Box titre, Box corps, Lexique lexique)
    {
        // Le titre : sans les ornements des bouts. Le corps : sans la colonne des repères P1, S2.
        var zoneTitre = new Rect(titre.X + 90, titre.Y, titre.Width - 180, titre.Height);
        var zoneCorps = new Rect(corps.X + 36, corps.Y, corps.Width - 40, corps.Height);
        var lectures = await Task.WhenAll(yeux.Select((o, n) => Task.Run(async () => (Titre: await o.ReadLinesAsync(image, zoneTitre, prep: Facons[n]), Corps: await o.ReadLinesAsync(image, zoneCorps, prep: Facons[n]), Vente: n == 0 ? await o.ReadLinesAsync(image, new Rect(Prix, titre.Y, FinPrix - Prix, titre.Height + corps.Height)) : []))));

        var noms = Rangees(lectures.Select(l => l.Titre), image, false);
        var rangees = Rangees(lectures.Select(l => l.Corps), image, true);
        if (Nommer(noms, lexique) is not { } id) { Journal.Noter("marché : titre non reconnu : " + string.Join(" / ", noms.Select(n => n.Lues.FirstOrDefault()))); return null; }

        int niveau = 0, qualite = 0;
        bool corrompu = false;
        int debut = 0;
        for (int i = 0; i < rangees.Length; i++)
        {
            string c = Lexique.Cle(rangees[i].Lues[0]);
            if (rangees[i].Repere != ' ') break;
            if (rangees[i].Lues.Any(l => Exige().IsMatch(l))) { debut = i + 1; niveau = Entier(rangees[i].Lues.Select(l => NiveauLu().Match(l))); }
            else if (c.StartsWith("itemlevel")) debut = Math.Max(debut, i + 1);
            else if (c.StartsWith("quality")) qualite = Entier(rangees[i].Lues.Select(l => Chiffres().Match(l)));
        }
        var lignes = new List<LigneMarche>();
        var bornes = rangees.Skip(debut).ToList();
        int premiere = bornes.FindIndex(r => r.Repere != ' ');
        var implicites = id.Base.Implicites;
        for (int i = 0; i < bornes.Count; i++)
        {
            var r = bornes[i];
            string cle = Lexique.Cle(r.Lues[0]);
            if (r.Lues.Any(l => Fin().IsMatch(l))) break; // le prix écrit par le vendeur : la suite n'est plus l'objet
            if (cle is "corrupted" or "twicecorrupted" or "sanctified") { corrompu = true; continue; }
            if (cle.Length < 4 || Total().IsMatch(r.Lues[0]) || cle.StartsWith("bonded") || cle is "mirrored" or "unidentified" or "fractureditem" or "desecrateditem") continue;
            var (texte, modele) = Lire(r.Lues, lexique);
            // L'onction d'une amulette : elle se refait, le calcul reprend la vôtre.
            if (cle.StartsWith("allocates")) { lignes.Add(new(r.Lues[0], "Allocates " + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(r.Lues[0][(r.Lues[0].IndexOf(' ') + 1)..].ToLowerInvariant()), ' ', true, true)); continue; }
            // Une ligne longue continue en dessous, sans repère.
            if (texte is null && i + 1 < bornes.Count && bornes[i + 1].Repere == ' ' && bornes[i + 1].Y - r.Y < 34)
            {
                var suite = bornes[i + 1].Lues;
                var (deux, m2) = Lire([.. r.Lues.Select((l, k) => l + " " + suite[Math.Min(k, suite.Length - 1)])], lexique);
                if (deux is not null) { (texte, modele) = (deux, m2); i++; }
            }
            if (texte is null && r.Repere == ' ' && !r.Bleue) continue; // légende d'un unique, note du vendeur
            bool fixe = r.Repere == ' ' && (premiere >= 0 ? i < premiere : modele is not null && (implicites.Contains(modele.Cle) || modele.Rune && !modele.Autre));
            bool deBase = modele is not null && implicites.Contains(modele.Cle);
            lignes.Add(new(r.Lues[0], texte, r.Repere, fixe, fixe && !deBase));
        }
        // Un repère sans ligne lue à sa hauteur : une ligne manque, il faut le dire.
        double bout = rangees.FirstOrDefault(r => r.Lues.Any(l => Fin().IsMatch(l)))?.Y ?? corps.Bottom - 30;
        foreach (double y in Reperes(image, corps)) if (y < bout && rangees.All(r => Math.Abs(r.Y - y) > 12)) lignes.Add(new("ligne illisible", null, 'P', false, false));
        var vente = lectures[0].Vente.Select(l => l.Text).ToArray();
        string prix = vente.Select(v => UnPrix().Match(v)).FirstOrDefault(m => m.Success) is { } p ? $"{p.Groups[1].Value} {Monnaies.FirstOrDefault(m => p.Groups[2].Value.Contains(m, StringComparison.OrdinalIgnoreCase)) ?? p.Groups[2].Value.Trim().ToLowerInvariant()}" : "";
        string vendeur = vente.Select(v => UnVendeur().Match(v)).FirstOrDefault(m => m.Success)?.Value.Replace(" ", "") ?? "";
        return new(new(titre.X, titre.Y, titre.Width, titre.Height + corps.Height), id.Nom, id.Base.Nom, id.Base.Type, Orange(image, titre) ? "UNIQUE" : "RARE", [.. lignes], niveau, qualite, corrompu, prix, vendeur);
    }

    // Les mots des trois lectures, remis en rangées à la même hauteur.
    private static Rangee[] Rangees(IEnumerable<OcrLine[]> lectures, Mat image, bool reperes)
    {
        var tas = new List<(double Y, List<string> Lues)>();
        foreach (var lecture in lectures)
        {
            var mots = lecture.SelectMany(l => l.Words).OrderBy(w => w.Box.Y + w.Box.Height / 2.0).ToArray();
            var ici = new List<List<OcrWord>>();
            foreach (var m in mots)
                if (ici.LastOrDefault() is { } l && Math.Abs(l.Average(Milieu) - Milieu(m)) < 9) l.Add(m); else ici.Add([m]);
            foreach (var l in ici)
            {
                double y = l.Average(Milieu);
                string t = string.Join(" ", l.OrderBy(w => w.Box.X).Select(w => w.Text));
                int k = tas.FindIndex(x => Math.Abs(x.Y - y) < 9);
                if (k < 0) tas.Add((y, [t])); else tas[k].Lues.Add(t);
            }
        }
        return [.. tas.OrderBy(t => t.Y).Select(t => new Rangee(t.Y, [.. t.Lues], reperes ? Repere(image, t.Y) : ' ', !reperes || Bleue(image, t.Y)))];
        static double Milieu(OcrWord w) => w.Box.Y + w.Box.Height / 2.0;
    }

    // Les hauteurs où un repère P ou S est écrit, dans la colonne de gauche.
    private static IEnumerable<double> Reperes(Mat image, Box corps)
    {
        int debut = -1;
        for (int y = corps.Y; y <= corps.Bottom; y++)
        {
            int n = 0;
            if (y < corps.Bottom) for (int x = Colonne.X + 6; x < Colonne.X + 34; x++) { var c = image.At<Vec3b>(y, x); if (Math.Max(c.Item0, c.Item2) > 150 && Math.Abs(c.Item0 - c.Item2) > 40) n++; }
            if (n >= 2) { if (debut < 0) debut = y; }
            else if (debut >= 0) { if (y - debut is >= 9 and < 24) yield return (debut + y) / 2.0; debut = -1; }
        }
    }

    // P en rouge, S en bleu, tout à gauche de la carte.
    private static char Repere(Mat image, double y)
    {
        int p = 0, s = 0;
        for (int j = Math.Max(0, (int)y - 9); j < Math.Min(image.Height, (int)y + 10); j++)
            for (int x = Colonne.X + 6; x < Colonne.X + 34; x++)
            {
                var c = image.At<Vec3b>(j, x);
                if (c.Item2 > 150 && c.Item2 > c.Item0 + 40) p++;
                else if (c.Item0 > 150 && c.Item0 > c.Item2 + 40) s++;
            }
        return Math.Max(p, s) < 12 ? ' ' : p > s ? 'P' : 'S';
    }

    // Le bleu des lignes d'objet, par rapport à l'orange des légendes et au beige du prix.
    private static bool Bleue(Mat image, double y)
    {
        long b = 0, r = 0;
        for (int j = Math.Max(0, (int)y - 9); j < Math.Min(image.Height, (int)y + 10); j++)
            for (int x = Colonne.X + 60; x < Colonne.X + Colonne.Width - 60; x += 2)
            {
                var c = image.At<Vec3b>(j, x);
                if (Math.Max(c.Item0, c.Item2) > 110) { b += c.Item0; r += c.Item2; }
            }
        return b > r * 1.12;
    }

    // Le titre d'un unique est écrit en orange sombre ; celui d'un rare en jaune, d'un magique en bleu.
    private static bool Orange(Mat image, Box titre)
    {
        long b = 0, v = 0, r = 0;
        for (int y = titre.Y + 8; y < titre.Bottom - 6; y++)
            for (int x = titre.X + 180; x < titre.Right - 180; x++)
            {
                var c = image.At<Vec3b>(y, x);
                if (Math.Max(c.Item0, c.Item2) > 130) { b += c.Item0; v += c.Item1; r += c.Item2; }
            }
        return r > 0 && b * 2 < r && v < r * 0.72;
    }

    private static (string Nom, Lexique.Base Base)? Nommer(Rangee[] noms, Lexique lexique)
    {
        if (noms.Length == 0) return null;
        (Lexique.Base B, int D)? Proche(IEnumerable<string> lues, bool dedans)
        {
            (Lexique.Base B, int D)? mieux = null;
            foreach (var t in lues)
            {
                var mots = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                foreach (var morceau in dedans ? Enumerable.Range(0, mots.Length).SelectMany(i => Enumerable.Range(1, Math.Min(4, mots.Length - i)).Select(n => string.Concat(mots.Skip(i).Take(n)))) : [t])
                {
                    string c = Lexique.Cle(morceau);
                    if (c.Length < 5) continue;
                    foreach (var b in lexique.Bases)
                        if (Math.Abs(b.Cle.Length - c.Length) <= 2 && TitleReader.Distance(b.Cle, c) is var d && d <= Math.Max(1, c.Length / 8) && (mieux is not { } m || d < m.D || d == m.D && b.Cle.Length > m.B.Cle.Length)) mieux = (b, d);
                }
            }
            return mieux;
        }
        static string Titrer(string t) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.Trim().ToLowerInvariant());
        if (noms.Length >= 2 && Proche(noms[^1].Lues, false) is { } deux) return (Titrer(noms[0].Lues[0]), deux.B);
        return Proche(noms.SelectMany(n => n.Lues), true) is { } un ? (Titrer(noms[0].Lues[0]), un.B) : null;
    }

    // Une ligne reconnue par ses lettres ; ses nombres doivent être les mêmes dans deux lectures au moins.
    private static (string? Texte, Lexique.Modele? Modele) Lire(string[] lues, Lexique lexique)
    {
        var vues = lues.Select(l => (L: l, C: lexique.Chercher(Lexique.Cle(Propre(l))))).Where(x => x.C.M is not null).ToArray();
        if (vues.Length == 0) return Pouvoir(lues, lexique);
        string cle = vues.GroupBy(v => v.C.M!.Cle).OrderByDescending(g => g.Count()).ThenBy(g => g.Min(v => v.C.D)).First().Key;
        // Les nombres : lus dans toutes les lectures, même celles dont les lettres étaient moins bonnes.
        var nombres = lues.Select(l => Nombres(l)).ToArray();
        char signe = lues.Select(l => Lexique.Signe(Propre(l))).GroupBy(c => c).OrderByDescending(g => g.Count()).First().Key;
        var votes = nombres.GroupBy(n => string.Join(";", n.Select(x => x.ToString(CultureInfo.InvariantCulture)))).Select(g => (N: g.First(), Votes: g.Count(), M: lexique.Choisir(cle, g.First(), signe))).Where(g => g.M is not null).OrderByDescending(g => g.Votes).ToArray();
        if (votes.Length == 0 || votes[0].Votes < 2 && nombres.Length > 1 && votes[0].N.Length > 0 || !Lexique.Convient(votes[0].M!, votes[0].N)) return (null, null);
        int i = 0;
        var v0 = votes[0];
        return (Regex.Replace(v0.M!.Texte, "#", _ => v0.N[i++].ToString("0.##", CultureInfo.InvariantCulture)), v0.M);
    }

    // Pour les essais : une ligne d'objet écrite en capitales, lue comme à l'écran.
    public static string? Relire(string ligne) => Lire([ligne, ligne, ligne], Lexique.Lire()).Texte;

    // « Grants Skill: Level 18 Purity of Ice »
    private static (string?, Lexique.Modele?) Pouvoir(string[] lues, Lexique lexique)
    {
        var m = lues.Select(l => UnPouvoir().Match(l)).Where(x => x.Success).ToArray();
        if (m.Length == 0) return (null, null);
        string c = "grantsskill" + Lexique.Cle(m[0].Groups[2].Value);
        var modele = lexique.Modeles.Where(x => x.Cle.StartsWith("grantsskill")).Select(x => (x, D: TitleReader.Distance(x.Cle.Replace("grantsskilllevel", "grantsskill"), c))).OrderBy(x => x.D).FirstOrDefault();
        return modele.x is null || modele.D > 2 ? (null, null) : ($"Grants Skill: Level {m[0].Groups[1].Value} {NomPouvoir().Match(modele.x.Texte).Groups[1].Value}", modele.x);
    }

    // Les confusions courantes de lecture, seulement à l'intérieur d'un nombre.
    private static string Propre(string l) => Collee().Replace(l, m => m.Value.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1').Replace('S', '5').Replace('B', '8'));
    private static double[] Nombres(string l) => [.. Chiffres().Matches(Propre(l)).Select(m => Lexique.D(m.Value))];
    private static int Entier(IEnumerable<Match> m) => m.Where(x => x.Success).Select(x => (int)Lexique.D(x.Groups.Count > 1 ? x.Groups[1].Value : x.Value)).GroupBy(x => x).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? 0;

    [GeneratedRegex(@"\d+(?:\.\d+)?")] private static partial Regex Chiffres();
    [GeneratedRegex(@"(?<![A-Za-z])[\dOolISB]*\d[\dOolISB.]*(?![A-Za-z])")] private static partial Regex Collee();
    // Les totaux écrits sous l'objet (« Armour: 198 »), et la note d'une recherche pondérée.
    [GeneratedRegex(@"^\W*(armou?r|evasion|evasion rating|energy shield|runic ward|block( chance)?|spirit|sum|total|(physical |elemental |total )?dps|physical damage|item level|quality)\s*:", RegexOptions.IgnoreCase)] private static partial Regex Total();
    [GeneratedRegex(@"^\W*requires", RegexOptions.IgnoreCase)] private static partial Regex Exige();
    [GeneratedRegex(@"level\W*(\d+)", RegexOptions.IgnoreCase)] private static partial Regex NiveauLu();
    [GeneratedRegex(@"^\W*(b\s*/\s*[o0]|price)\b|^\W*[~-]\s*\S*/", RegexOptions.IgnoreCase)] private static partial Regex Fin();
    [GeneratedRegex(@"grants skill\W*level\s*(\d+)\s*(.+)", RegexOptions.IgnoreCase)] private static partial Regex UnPouvoir();
    [GeneratedRegex(@"Grants Skill: (?:Level # )?(.+)")] private static partial Regex NomPouvoir();
    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*[xX×]\s*\W*([A-Za-z][A-Za-z' ]+)")] private static partial Regex UnPrix();
    [GeneratedRegex(@"\S+\s?#\s?\d{4}")] private static partial Regex UnVendeur();
}
