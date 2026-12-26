using System.Text.Json;
using OpenCvSharp;
using Poe2Pricer.Core;

namespace Compagnon;

public sealed record PointAtlas(int Id, string Nom, double X, double Y, int Taille, string Texte); // Taille : 0 petit, 1 grand, 2 à choix
public sealed record ArbreAtlas(string Cle, string Nom, int Depart, PointAtlas[] Noeuds, int[][] Liens, double[]? Courbes = null); // Courbes : l'arrondi de chaque lien, mesuré sur le jeu (0 : droit)
public sealed record PlanAtlas(string Cle, string Arbre, string Nom, int[] Ordre, Dictionary<string, string> Choix);
public sealed record DonneesAtlas(string Source, ArbreAtlas[] Arbres, PlanAtlas[] Plans, Dictionary<string, int[]> Boss);

// Un grand point et les petits qui y mènent, dans l'ordre du plan.
public sealed record PasAtlas(int Numero, PointAtlas But, PointAtlas[] Chemin, string? Choix, bool Boss, int Depuis = 0) // Depuis : le point déjà pris d'où part le chemin
{
    public int Points => Chemin.Length;
}

// Les arbres d'Atlas : où est chaque point, dans quel ordre les prendre, et ceux déjà vus pris.
public static class Atlas
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly Lazy<DonneesAtlas> donnees = new(() => JsonSerializer.Deserialize<DonneesAtlas>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "data", "atlas.json")), Options)!);
    public static DonneesAtlas Donnees => donnees.Value;
    private static string Fichier => Path.Combine(AppContext.BaseDirectory, "atlas-pris.json");
    private static readonly Lock verrou = new();
    private static Dictionary<string, int[]>? pris;
    public static event Action? Change;

    public static PlanAtlas Plan(string arbre, Reglages r) =>
        Donnees.Plans.FirstOrDefault(p => p.Arbre == arbre && p.Cle == r.PlansAtlas.GetValueOrDefault(arbre)) ?? Donnees.Plans.First(p => p.Arbre == arbre);

    public static HashSet<int> Vus(string arbre) => Pris(arbre + " vus");

    public static HashSet<int> Pris(string arbre)
    {
        lock (verrou)
        {
            try { pris ??= File.Exists(Fichier) ? JsonFiles.Read<Dictionary<string, int[]>>(Fichier) : []; }
            catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { pris = []; }
            return [.. pris.GetValueOrDefault(arbre) ?? []];
        }
    }

    public static bool Vu(string arbre) { Pris(arbre); lock (verrou) return pris!.ContainsKey(arbre); }

    public static void Noter(string arbre, HashSet<int> vus)
    {
        if (Vu(arbre) && Pris(arbre).SetEquals(vus)) return;
        lock (verrou)
        {
            pris![arbre] = [.. vus.Order()];
            try { JsonFiles.Write(Fichier, pris); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("atlas : " + e.Message); }
        }
        Change?.Invoke();
    }

    // Les prochains points, dans l'ordre du plan, mais toujours prenables : chacun touche ce qui est déjà
    // pris ou pris juste avant. connus : les points dont l'état a été lu ; les autres attendent.
    public static PasAtlas[] Pas(PlanAtlas plan, HashSet<int> dejaPris, HashSet<int>? connus = null)
    {
        var a = Donnees.Arbres.First(x => x.Cle == plan.Arbre);
        var par = a.Noeuds.ToDictionary(n => n.Id);
        int[] boss = Donnees.Boss.GetValueOrDefault(plan.Arbre) ?? [];
        var voisins = a.Liens.SelectMany(l => new[] { (l[0], l[1]), (l[1], l[0]) }).ToLookup(l => l.Item1, l => l.Item2);
        var reste = new List<PointAtlas[]>();
        var chemin = new List<PointAtlas>();
        foreach (int id in plan.Ordre.Where(i => !dejaPris.Contains(i)))
        {
            chemin.Add(par[id]);
            if (par[id].Taille == 0) continue;
            if (connus is null || connus.Contains(id)) reste.Add([.. chemin]);
            chemin = [];
        }
        var pris = new HashSet<int>(dejaPris) { a.Depart };
        var l = new List<PasAtlas>();
        while (reste.Count > 0)
        {
            // Un boss à battre d'abord : après tout le reste.
            var p = reste.OrderBy(c => boss.Contains(c[^1].Id)).FirstOrDefault(c => voisins[c[0].Id].Any(pris.Contains));
            if (p is null) break;
            reste.Remove(p);
            int depuis = voisins[p[0].Id].First(pris.Contains);
            foreach (var n in p) pris.Add(n.Id);
            l.Add(new(l.Count + 1, p[^1], p, plan.Choix.GetValueOrDefault(p[^1].Id.ToString()), boss.Contains(p[^1].Id), depuis));
        }
        return [.. l];
    }

    public static int Inconnus(PlanAtlas plan, HashSet<int> dejaPris, HashSet<int> connus) =>
        Donnees.Arbres.First(x => x.Cle == plan.Arbre).Noeuds.Count(n => n.Taille > 0 && plan.Ordre.Contains(n.Id) && !dejaPris.Contains(n.Id) && !connus.Contains(n.Id));
}

// Où est l'arbre sur l'image : point d'écran = point de l'arbre * Echelle + (X, Y).
public sealed record Reperage(ArbreAtlas Arbre, double Echelle, double X, double Y, int Accord, int Visibles, HashSet<int> Reperes)
{
    public (double X, double Y) Ecran(PointAtlas p) => (p.X * Echelle + X, p.Y * Echelle + Y);
    public static double Rayon(PointAtlas p) => p.Taille switch { 2 => 84, 1 => 60, _ => 37 };

    public bool Proche(Reperage b) => Arbre.Cle == b.Arbre.Cle && Math.Abs(Echelle - b.Echelle) < 0.004 && Arbre.Noeuds.All(n => { var (x, y) = Ecran(n); var (u, v) = b.Ecran(n); return Math.Abs(x - u) < 5 && Math.Abs(y - v) < 5; });

    // Ce que l'interface du jeu couvre, en 2560 × 1440 : globes, barres, titre, choix de l'arbre.
    private static bool Interface(double x, double y) => y < 66 || y > 1130 && (x < 790 || x > 1840) || x > 2430 && y < 950 || y > 1400;

    // Les ronds de l'image sont comparés à la forme de chaque arbre : un seul arbre, à une seule
    // place et à un seul zoom, en explique beaucoup à la fois.
    // sur : le titre de la fenêtre est lu, il y a donc forcément un arbre. Une infobulle peut en cacher
    // la moitié : moins de points suffisent alors.
    public static Reperage? Chercher(Mat image, IEnumerable<ArbreAtlas> arbres, bool sur = false)
    {
        using var gris = new Mat();
        Cv2.CvtColor(image, gris, ColorConversionCodes.BGR2GRAY);
        Cv2.GaussianBlur(gris, gris, new Size(0, 0), 1);
        var ronds = Cv2.HoughCircles(gris, HoughModes.Gradient, 1.5, 18, 200, 28, 8, 92).Select(c => (X: (double)c.Center.X, Y: (double)c.Center.Y, R: (double)c.Radius)).Where(c => !Interface(c.X, c.Y)).Take(1800).ToArray();
        if (ronds.Length < 8) return null;
        if (sur && Onglet(image) is { } onglet)
        {
            // L'Atlas principal s'ouvre toujours au même zoom et centré ; seul le défilement change.
            if (onglet == 0 && arbres.FirstOrDefault(a => a.Cle == "core") is { } coeur && Defiler(coeur, ronds, image) is { } d) return d;
            arbres = arbres.Where(a => a.Cle == "core" == (onglet == 0));
        }
        ronds = [.. ronds.Take(400)]; // les plus nets
        Reperage? un = null, deux = null;
        foreach (var a in arbres)
        {
            if (Accorder(a, ronds, image.Width, image.Height) is not { } r) continue;
            if (un is null || r.Accord > un.Accord) (deux, un) = (un, r);
            else if (deux is null || r.Accord > deux.Accord) deux = r;
        }
        double autre = deux?.Accord ?? 0;
        // Mieux vaut ne rien montrer que montrer au mauvais endroit : des liens allumés doivent aussi tomber juste.
        if (sur) return un is { } s && s.Accord >= 9 && s.Accord >= 0.35 * s.Visibles && s.Accord >= 1.3 * autre && (s.Accord >= 0.6 * s.Visibles || s.Liens(image).Count(l => l.Etat != 0) >= 3) ? s : null;
        return un is { } u && (u.Accord >= 9 && u.Accord >= 0.45 * u.Visibles && u.Accord >= 1.5 * autre || u.Accord >= 12 && u.Accord >= 0.33 * u.Visibles && u.Accord >= 2 * autre) ? u : null;
    }

    private static int Angle(double x, double y) => (int)((Math.Atan2(y, x) + Math.PI) * 180 / Math.PI) % 360;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<(int I, int J, double D)>[]> couples = new();

    // Les couples de points de l'arbre, rangés par direction (au degré près, voisins compris).
    private static List<(int I, int J, double D)>[] Couples(ArbreAtlas a) => couples.GetOrAdd(a.Cle, _ =>
    {
        var l = new List<(int, int, double)>[360];
        for (int k = 0; k < 360; k++) l[k] = [];
        for (int i = 0; i < a.Noeuds.Length; i++)
            for (int j = 0; j < a.Noeuds.Length; j++)
            {
                double x = a.Noeuds[j].X - a.Noeuds[i].X, y = a.Noeuds[j].Y - a.Noeuds[i].Y;
                if (i == j || x * x + y * y < 1) continue;
                int g = Angle(x, y);
                foreach (int k in new[] { g + 359, g, g + 1 }) l[k % 360].Add((i, j, Math.Sqrt(x * x + y * y)));
            }
        return l;
    });

    private static Reperage? Accorder(ArbreAtlas a, (double X, double Y, double R)[] ronds, int largeur, int hauteur)
    {
        const double tolerance = 6;
        // Une grille des ronds, pour savoir vite s'il y en a un à un endroit.
        const int maille = 12;
        int gl = largeur / maille + 3, gh = hauteur / maille + 3;
        var grille = new int[gl * gh];
        for (int i = 0; i < ronds.Length; i++)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = (int)(ronds[i].X / maille) + 1 + dx, y = (int)(ronds[i].Y / maille) + 1 + dy;
                    if (x >= 0 && y >= 0 && x < gl && y < gh && grille[y * gl + x] == 0) grille[y * gl + x] = i + 1;
                }
        int Trouver(double x, double y)
        {
            if (x < 0 || y < 0 || x >= largeur || y >= hauteur) return -1;
            int i = grille[((int)(y / maille) + 1) * gl + (int)(x / maille) + 1] - 1;
            return i >= 0 && Math.Abs(ronds[i].X - x) < tolerance && Math.Abs(ronds[i].Y - y) < tolerance ? i : -1;
        }
        var n = a.Noeuds;
        var hasard = new Random(7);
        (int Accord, double S, double X, double Y) mieux = default;
        // Deux ronds éloignés donnent une direction : seuls les couples de points de même direction
        // peuvent leur correspondre, et la taille des ronds doit aller avec ce zoom.
        var parAngle = Couples(a);
        for (int essai = 0; essai < 7000; essai++)
        {
            int p = hasard.Next(ronds.Length), q = hasard.Next(ronds.Length);
            double wx = ronds[q].X - ronds[p].X, wy = ronds[q].Y - ronds[p].Y, w = Math.Sqrt(wx * wx + wy * wy);
            if (w < 110) continue;
            foreach (var (i, j, d) in parAngle[Angle(wx, wy)])
            {
                double s = w / d;
                if (s is < 0.12 or > 1.1 || Math.Abs(ronds[p].R / (Rayon(n[i]) * s) - 1) > 0.35 || Math.Abs(ronds[q].R / (Rayon(n[j]) * s) - 1) > 0.35) continue;
                double x = ronds[p].X - s * n[i].X, y = ronds[p].Y - s * n[i].Y;
                if (Math.Abs(s * n[j].X + x - ronds[q].X) > tolerance || Math.Abs(s * n[j].Y + y - ronds[q].Y) > tolerance) continue;
                int accord = 0;
                foreach (var m in n) if (Trouver(m.X * s + x, m.Y * s + y) >= 0) accord++;
                if (accord > mieux.Accord) mieux = (accord, s, x, y);
            }
            if (mieux.Accord > 0.8 * n.Length) break;
        }
        if (mieux.Accord < 5) return null;
        // Ajustement sur tous les points trouvés.
        var (_, e, tx, ty) = mieux;
        var trouves = new List<(PointAtlas N, int R)>();
        for (int tour = 0; tour < 4; tour++)
        {
            trouves = [.. n.Select(m => (m, Trouver(m.X * e + tx, m.Y * e + ty))).Where(t => t.Item2 >= 0)];
            if (trouves.Count < 5) return null;
            double ax = trouves.Average(t => t.N.X), ay = trouves.Average(t => t.N.Y), bx = trouves.Average(t => ronds[t.R].X), by = trouves.Average(t => ronds[t.R].Y);
            e = trouves.Sum(t => (t.N.X - ax) * (ronds[t.R].X - bx) + (t.N.Y - ay) * (ronds[t.R].Y - by)) / trouves.Sum(t => (t.N.X - ax) * (t.N.X - ax) + (t.N.Y - ay) * (t.N.Y - ay));
            (tx, ty) = (bx - e * ax, by - e * ay);
        }
        int visibles = n.Count(m => m.X * e + tx is var x && m.Y * e + ty is var y && x > 20 && y > 20 && x < largeur - 20 && y < hauteur - 20);
        return new(a, e, tx, ty, trouves.Count, visibles, [.. trouves.Select(t => t.N.Id)]);
    }

    private static Reperage? Defiler(ArbreAtlas a, (double X, double Y, double R)[] ronds, Mat image)
    {
        const double echelle = 0.4411, centre = 1279;
        // Les ronds à la bonne abscisse d'une colonne votent pour un défilement.
        var votes = new Dictionary<int, int>();
        var noeuds = a.Noeuds.Select(n => (X: n.X * echelle + centre, Y: n.Y * echelle)).ToArray();
        foreach (var c in ronds)
            foreach (var n in noeuds)
                if (Math.Abs(c.X - n.X) < 5) { int v = (int)Math.Round((c.Y - n.Y) / 3); votes[v] = votes.GetValueOrDefault(v) + 1; }
        Reperage? mieux = null;
        int force = 0;
        foreach (int v in votes.OrderByDescending(x => x.Value + votes.GetValueOrDefault(x.Key - 1) + votes.GetValueOrDefault(x.Key + 1)).Take(12).Select(x => x.Key))
        {
            var reperes = new HashSet<int>();
            var ecarts = new List<double>();
            int visibles = 0;
            for (int i = 0; i < noeuds.Length; i++)
            {
                double y = noeuds[i].Y + 3 * v;
                if (y < 80 || y > 1390 || Interface(noeuds[i].X, y)) continue;
                visibles++;
                var pres = ronds.Where(c => Math.Abs(c.X - noeuds[i].X) < 6 && Math.Abs(c.Y - y) < 7).ToArray();
                if (pres.Length == 0) continue;
                reperes.Add(a.Noeuds[i].Id);
                ecarts.Add(pres[0].Y - noeuds[i].Y);
            }
            if (reperes.Count < 6) continue;
            // Deuxième passe : seulement les ronds d'accord entre eux, pour une hauteur juste au pixel.
            double milieu = ecarts.Order().ElementAt(ecarts.Count / 2);
            var proches = ecarts.Where(e => Math.Abs(e - milieu) < 2.5).ToArray();
            var r = new Reperage(a, echelle, centre, proches.Average(), proches.Length, visibles, reperes);
            int allumes = r.Liens(image).Count(l => l.Etat != 0), f = proches.Length + 2 * allumes;
            if ((allumes >= 4 || proches.Length >= 14 && proches.Length >= 0.6 * visibles) && f > force) (mieux, force) = (r, f);
        }
        return mieux;
    }

    // La flèche claire à côté du choix de l'arbre, à droite : 0 est l'Atlas principal.
    public static int? Onglet(Mat image)
    {
        if (image.Width < 2460 || image.Height < 900) return null;
        int[] ys = [386, 467, 548, 630, 712, 793, 875];
        var clartes = ys.Select(y => { using var c = new Mat(image, new Rect(2438, y - 8, 20, 17)); return Cv2.Mean(c).Val1; }).ToArray();
        int i = Array.IndexOf(clartes, clartes.Max());
        return clartes[i] > 35 && clartes.Where((_, k) => k != i).All(c => c < 25) ? i : null;
    }

    // Les points d'un lien à l'écran, d'un bout à l'autre, en suivant son arrondi.
    public (double X, double Y)[] Trace(int lien, int n)
    {
        var l = Arbre.Liens[lien];
        var (a, b) = (Arbre.Noeuds.FirstOrDefault(x => x.Id == l[0]), Arbre.Noeuds.FirstOrDefault(x => x.Id == l[1]));
        if (a is null || b is null) return [];
        var (ax, ay) = Ecran(a);
        var (bx, by) = Ecran(b);
        double dx = bx - ax, dy = by - ay, d = Math.Sqrt(dx * dx + dy * dy), k = Arbre.Courbes?.ElementAtOrDefault(lien) ?? 0;
        if (d < 30) return [];
        if (Math.Abs(k) < 0.004) return [.. Enumerable.Range(0, n + 1).Select(i => (ax + dx * i / n, ay + dy * i / n))];
        // Un arc de cercle dont la flèche vaut k fois la longueur du lien.
        double h = k * d, r = (d * d / 4 + h * h) / (2 * Math.Abs(h)), nx = -dy / d, ny = dx / d, e = h - Math.Sign(h) * r, cx = (ax + bx) / 2 + nx * e, cy = (ay + by) / 2 + ny * e;
        double a1 = Math.Atan2(ay - cy, ax - cx), da = Math.IEEERemainder(Math.Atan2(by - cy, bx - cx) - a1, 2 * Math.PI);
        return [.. Enumerable.Range(0, n + 1).Select(i => (cx + r * Math.Cos(a1 + da * i / n), cy + r * Math.Sin(a1 + da * i / n)))];
    }

    // Chaque lien visible : 1, rose, ses deux bouts sont pris ; -1, bleu, un seul l'est ; 0, éteint ou illisible.
    public IEnumerable<(int A, int B, int Etat)> Liens(Mat image)
    {
        for (int i = 0; i < Arbre.Liens.Length; i++)
        {
            var points = Trace(i, 40);
            if (points.Length == 0) continue;
            var l = Arbre.Liens[i];
            int roses = 0, bleus = 0, lus = 0;
            for (int k = 0; k < 11; k++)
            {
                int m = 13 + (int)Math.Round(1.4 * k);
                var (cx, cy) = points[m];
                double dx = points[m + 1].X - points[m - 1].X, dy = points[m + 1].Y - points[m - 1].Y, d = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
                Vec3b vif = default;
                int fort = -1;
                for (int e = -5; e <= 5; e++)
                {
                    int x = (int)Math.Round(cx - e * dy / d), y = (int)Math.Round(cy + e * dx / d);
                    if (x < 0 || y < 66 || x >= image.Width || y >= image.Height) continue;
                    var c = image.At<Vec3b>(y, x);
                    if (c.Item0 + c.Item1 + c.Item2 > fort) (fort, vif) = (c.Item0 + c.Item1 + c.Item2, c);
                }
                if (fort < 0) continue;
                lus++;
                if (vif.Item2 > 170 && vif.Item2 > vif.Item0 + 28) roses++;
                else if (vif.Item0 > 105 && vif.Item0 > vif.Item2 + 45) bleus++;
            }
            if (lus >= 8) yield return (l[0], l[1], roses >= 9 ? 1 : bleus >= 9 ? -1 : 0);
        }
    }

    // Les points pris d'après l'image, à partir de ce qu'on savait. Un point caché par une infobulle
    // n'est pas lu (le module attend que la souris s'écarte). Le chemin vers un point pris est forcément pris aussi.
    // vus : les points dont l'état a pu être lu.
    public HashSet<int> LirePris(Mat image, IEnumerable<int> avant, HashSet<int>? vus = null)
    {
        return Completer(Appliquer(Etats(image), avant, vus));
    }

    // Ce que l'image dit de chaque point : pris, pas pris, ou rien si c'est douteux. Près du haut et du
    // bas de l'écran le jeu assombrit l'arbre : un anneau éteint n'y prouve rien.
    public Dictionary<int, bool> Etats(Mat image)
    {
        var l = new Dictionary<int, bool>();
        foreach (var n in Arbre.Noeuds.Where(n => n.Id != Arbre.Depart))
        {
            var (x, y) = Ecran(n);
            double h = Rayon(n) * Echelle * 1.35;
            // La barre dorée du titre ressemble à un anneau : rien n'est lu à côté.
            if (y - h < 125 || y + h > 1290 || Interface(x - h, y + h) || Interface(x + h, y + h) || Interface(x + h, y)) continue;
            bool? anneau = EstPris(image, n);
            if (anneau is { } sur) l[n.Id] = sur;
        }
        return l;
    }

    private static HashSet<int> Appliquer(Dictionary<int, bool> etats, IEnumerable<int> avant, HashSet<int>? vus)
    {
        var l = avant.ToHashSet();
        foreach (var (id, oui) in etats) { if (oui) l.Add(id); else l.Remove(id); vus?.Add(id); }
        return l;
    }

    // Le chemin vers un point pris est forcément pris aussi.
    public HashSet<int> Completer(HashSet<int> l)
    {
        if (Arbre.Liens.Length > Arbre.Noeuds.Length) return l; // plusieurs chemins possibles : on ne devine pas
        var parent = new Dictionary<int, int> { [Arbre.Depart] = Arbre.Depart };
        var file = new Queue<int>([Arbre.Depart]);
        while (file.TryDequeue(out int x))
            foreach (var k in Arbre.Liens.Where(k => k[0] == x || k[1] == x))
                if (parent.TryAdd(k[0] == x ? k[1] : k[0], x)) file.Enqueue(k[0] == x ? k[1] : k[0]);
        foreach (int id in l.ToArray())
            for (int x = id; parent.TryGetValue(x, out int haut) && haut != Arbre.Depart; x = haut) l.Add(haut);
        return l;
    }

    // La clarté d'un anneau éteint, de 0,6 à 1,5 rayon, pour chaque taille : moyenne de 254 vrais points.
    private static readonly double[][] Pierre =
    [
        [22.1, 22.2, 20.0, 20.9, 22.8, 9.2, -8.8, -19.5, -22.2, -22.2, -22.2, -22.3],
        [0.9, 2.3, 25.2, 27.3, 24.6, 11.2, -5.2, -12.9, -17.6, -17.5, -18.2, -20.0],
        [0.1, -4.3, 16.2, 27.2, 32.2, 23.8, 4.4, -5.8, -20.5, -26.1, -24.5, -22.7],
    ];

    // Voit-on vraiment un anneau de pierre éteint ? « Je ne vois pas d'or » ne suffit pas : un panneau ou
    // une infobulle peut couvrir le point.
    private static bool Eteint(Mat image, double x, double y, double r, int taille)
    {
        int h = (int)(r * 1.5) + 2, cx = (int)Math.Round(x), cy = (int)Math.Round(y);
        if (cx - h < 0 || cy - h < 0 || cx + h >= image.Width || cy + h >= image.Height) return false;
        var somme = new double[12];
        var n = new int[12];
        double clarte = 0, couleur = 0;
        int na = 0;
        for (int v = cy - h; v <= cy + h; v++)
            for (int u = cx - h; u <= cx + h; u++)
            {
                double d = Math.Sqrt((u - x) * (u - x) + (v - y) * (v - y)) / r;
                int k = (int)Math.Floor((d - 0.6) / 0.075);
                if (d < 0.6 || k > 11) continue;
                var c = image.At<Vec3b>(v, u);
                double g = (c.Item0 + c.Item1 + c.Item2) / 3.0;
                somme[k] += g;
                n[k]++;
                if (d is > 0.78 and < 1.12) { clarte += g; couleur += Math.Max(c.Item0, Math.Max(c.Item1, c.Item2)) - Math.Min(c.Item0, Math.Min(c.Item1, c.Item2)); na++; }
            }
        if (na == 0 || clarte / na is < 40 or > 75 || couleur / na > 22) return false;
        var p = somme.Select((s, k) => s / Math.Max(1, n[k])).ToArray();
        double moyenne = p.Average(), ab = 0, aa = 0, bb = 0;
        for (int k = 0; k < 12; k++) { double a = p[k] - moyenne, b = Pierre[taille][k]; ab += a * b; aa += a * a; bb += b * b; }
        return aa > 0 && ab / Math.Sqrt(aa * bb) > 0.8;
    }

    // Un point pris a un anneau d'or presque blanc ; un point disponible, un anneau orange uni.
    public bool? EstPris(Mat image, PointAtlas p)
    {
        var (x, y) = Ecran(p);
        double r = Rayon(p) * Echelle, dehors = r * 1.3, dedans = r * 0.75;
        int total = 0, clairs = 0, oranges = 0;
        for (int v = (int)(y - dehors); v <= y + dehors; v++)
            for (int u = (int)(x - dehors); u <= x + dehors; u++)
            {
                if (u < 0 || v < 0 || u >= image.Width || v >= image.Height) return null;
                double d = Math.Sqrt((u - x) * (u - x) + (v - y) * (v - y));
                if (d > dehors || d < dedans) continue;
                total++;
                var c = image.At<Vec3b>(v, u); // bleu, vert, rouge
                if (c.Item2 > 235 && c.Item1 > 150 && c.Item2 > c.Item0 + 25 && c.Item1 >= c.Item0) clairs++;
                if (c.Item2 > 150 && c.Item2 > c.Item0 + 60) oranges++;
            }
        // Mesuré sur le jeu : un point pris a 28 à 44 % d'orange et 2 à 13 % de presque blanc.
        if (total == 0) return null;
        if (clairs > 0.01 * total && oranges > 0.2 * total) return true;
        return Eteint(image, x, y, r, p.Taille) ? false : null;
    }
}
