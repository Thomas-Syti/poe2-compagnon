using OpenCvSharp;

namespace Compagnon;

// L'arbre des talents ouvert dans le jeu : où est chaque talent à l'écran. Même principe que pour
// l'Atlas, mais l'arbre a des milliers de points : on part de deux ronds voisins, et les talents
// autour confirment ou écartent aussitôt.
public sealed class ReperageTalents
{
    private readonly Noeud[] n;
    private readonly List<(int I, int J, double D)>[] couples = new List<(int, int, double)>[360];
    private readonly int[][] autour;
    private readonly Dictionary<(int, int), List<int>> secteurs = [];
    private const double Portee = 1300, Secteur = 1000;

    public sealed record Place(double Echelle, double X, double Y, int Accord, int Visibles)
    {
        public (double X, double Y) Ecran(Noeud p) => (p.X * Echelle + X, p.Y * Echelle + Y);
        public bool Proche(Place b) => Math.Abs(Echelle / b.Echelle - 1) < 0.004 && Math.Abs(X - b.X) < 5 && Math.Abs(Y - b.Y) < 5;
    }

    public static double Rayon(Noeud p) => p.Keystone ? 95 : p.Notable || p.Bijou ? 70 : 46;
    // Le rond trouvé est l'image du talent, ou l'anneau autour s'il est pris.
    private static bool Taille(Noeud p, double r) => p.Keystone ? r is > 60 and < 125 : p.Notable || p.Bijou ? r is > 50 and < 90 : r is > 21 and < 68;

    public ReperageTalents(IEnumerable<Noeud> carte)
    {
        n = [.. carte.Where(x => !x.Quete)];
        for (int i = 0; i < 360; i++) couples[i] = [];
        for (int i = 0; i < n.Length; i++)
        {
            var c = Case(n[i].X, n[i].Y);
            if (!secteurs.TryGetValue(c, out var l)) secteurs[c] = l = [];
            l.Add(i);
        }
        autour = new int[n.Length][];
        for (int i = 0; i < n.Length; i++)
        {
            var voisins = Pres(n[i].X, n[i].Y, Portee).Where(j => j != i).Select(j => (J: j, X: n[j].X - n[i].X, Y: n[j].Y - n[i].Y)).Select(v => (v.J, v.X, v.Y, D: Math.Sqrt(v.X * v.X + v.Y * v.Y))).Where(v => v.D is > 60 and < Portee).OrderBy(v => v.D).ToArray();
            autour[i] = [.. voisins.Take(14).Select(v => v.J)];
            foreach (var v in voisins)
            {
                int g = Angle(v.X, v.Y);
                for (int k = g + 359; k <= g + 361; k++) couples[k % 360].Add((i, v.J, v.D));
            }
        }
    }

    private static (int, int) Case(double x, double y) => ((int)Math.Floor(x / Secteur), (int)Math.Floor(y / Secteur));
    private static int Angle(double x, double y) => (int)((Math.Atan2(y, x) + Math.PI) * 180 / Math.PI) % 360;

    private IEnumerable<int> Pres(double x, double y, double r)
    {
        var (a, b) = (Case(x - r, y - r), Case(x + r, y + r));
        for (int i = a.Item1; i <= b.Item1; i++)
            for (int j = a.Item2; j <= b.Item2; j++)
                if (secteurs.TryGetValue((i, j), out var l)) foreach (int k in l) yield return k;
    }

    public Place? Chercher(Mat image, Place? avant = null)
    {
        if (Regarder(image, avant) is { } p) return p;
        // Vue très large : les talents sont minuscules. Le milieu de l'écran, agrandi, suffit.
        const double loupe = 1.6;
        var milieu = new Rect((int)(image.Width * (1 - 1 / loupe) / 2), (int)(image.Height * (1 - 1 / loupe) / 2), (int)(image.Width / loupe), (int)(image.Height / loupe));
        using var coupe = new Mat(image, milieu);
        using var grand = new Mat();
        Cv2.Resize(coupe, grand, new Size(image.Width, image.Height), 0, 0, InterpolationFlags.Cubic);
        var a = avant is null ? null : avant with { Echelle = avant.Echelle * loupe, X = (avant.X - milieu.X) * loupe, Y = (avant.Y - milieu.Y) * loupe };
        return Regarder(grand, a) is { } q ? q with { Echelle = q.Echelle / loupe, X = q.X / loupe + milieu.X, Y = q.Y / loupe + milieu.Y } : null;
    }

    private Place? Regarder(Mat image, Place? avant)
    {
        const double tolerance = 6;
        using var gris = new Mat();
        Cv2.CvtColor(image, gris, ColorConversionCodes.BGR2GRAY);
        Cv2.GaussianBlur(gris, gris, new Size(0, 0), 1);
        var ronds = Cv2.HoughCircles(gris, HoughModes.Gradient, 1, 18, 200, 18, 8, 70).Select(c => (X: (double)c.Center.X, Y: (double)c.Center.Y, R: (double)c.Radius)).Take(1600).ToArray();
        Ronds = ronds.Length;
        if (ronds.Length < 20) return null;
        // Les plus nets servent de départ ; tous servent à confirmer, car un talent éteint se voit mal.
        int nets = Math.Min(300, ronds.Length);
        const int maille = 12;
        int large = image.Width, haut = image.Height, gl = large / maille + 3, gh = haut / maille + 3;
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
            if (x < 0 || y < 0 || x >= large || y >= haut) return -1;
            int i = grille[((int)(y / maille) + 1) * gl + (int)(x / maille) + 1] - 1;
            return i >= 0 && Math.Abs(ronds[i].X - x) < tolerance && Math.Abs(ronds[i].Y - y) < tolerance ? i : -1;
        }
        int[] EnVue(double s, double x, double y) => [.. Pres((large / 2.0 - x) / s, (haut / 2.0 - y) / s, large / 2.0 / s).Where(k => n[k].X * s + x is var u && n[k].Y * s + y is var v && u > 15 && v > 15 && u < large - 15 && v < haut - 15)];
        Place? Ajuster(double s, double x, double y)
        {
            int accord = 0, vus = 0;
            for (int tour = 0; tour < 4; tour++)
            {
                var vue = EnVue(s, x, y);
                var t = vue.Select(k => (n[k].X, n[k].Y, R: Trouver(n[k].X * s + x, n[k].Y * s + y))).Where(t => t.R >= 0).ToArray();
                (accord, vus) = (t.Length, vue.Length);
                if (t.Length < 12) return null;
                double ax = t.Average(q => q.X), ay = t.Average(q => q.Y), bx = t.Average(q => ronds[q.R].X), by = t.Average(q => ronds[q.R].Y);
                s = t.Sum(q => (q.X - ax) * (ronds[q.R].X - bx) + (q.Y - ay) * (ronds[q.R].Y - by)) / t.Sum(q => (q.X - ax) * (q.X - ax) + (q.Y - ay) * (q.Y - ay));
                (x, y) = (bx - s * ax, by - s * ay);
            }
            return accord >= 18 && accord >= 0.4 * vus ? new(s, x, y, accord, vus) : null;
        }
        // Rien n'a bougé, ou presque : la dernière place d'abord.
        if (avant is { } a0 && Ajuster(a0.Echelle, a0.X, a0.Y) is { } reste) return reste;

        var hasard = new Random(11);
        Place? mieux = null;
        int cherches = 0;
        for (int essai = 0; essai < 60000 && cherches < 1500; essai++)
        {
            int p = hasard.Next(nets), q = hasard.Next(nets);
            double wx = ronds[q].X - ronds[p].X, wy = ronds[q].Y - ronds[p].Y, w = Math.Sqrt(wx * wx + wy * wy);
            if (w is < 70 or > 330) continue;
            cherches++;
            foreach (var (i, j, d) in couples[Angle(wx, wy)])
            {
                double s = w / d;
                if (s is < 0.13 or > 0.75 || !Taille(n[i], ronds[p].R / s) || !Taille(n[j], ronds[q].R / s)) continue;
                double x = ronds[p].X - s * n[i].X, y = ronds[p].Y - s * n[i].Y;
                if (Math.Abs(s * n[j].X + x - ronds[q].X) > tolerance || Math.Abs(s * n[j].Y + y - ronds[q].Y) > tolerance) continue;
                // Les voisins doivent être là aussi : trois absents parmi les premiers, on passe.
                int bons = 0, rates = 0;
                foreach (int k in autour[i])
                {
                    double u = n[k].X * s + x, v = n[k].Y * s + y;
                    if (u < 10 || v < 10 || u > large - 10 || v > haut - 10) continue;
                    if (Trouver(u, v) >= 0) bons++; else if (++rates > 6) break;
                }
                if (rates > 6 || bons < 6) continue;
                if (Ajuster(s, x, y) is { } r && (mieux is null || r.Accord > mieux.Accord)) mieux = r;
            }
            if (mieux is { } m && m.Accord > 0.6 * m.Visibles) break;
        }
        return mieux;
    }

    public int Ronds { get; private set; }

    // Clarté de l'image d'un talent : vive s'il est pris, éteinte sinon.
    public static double Clarte(Mat image, Place p, Noeud noeud)
    {
        var (x, y) = p.Ecran(noeud);
        int r = Math.Max(4, (int)(Rayon(noeud) * p.Echelle * 0.55));
        var zone = new Rect((int)x - r, (int)y - r, 2 * r, 2 * r);
        if (zone.X < 0 || zone.Y < 0 || zone.Right > image.Width || zone.Bottom > image.Height) return -1;
        using var coupe = new Mat(image, zone);
        using var hsv = new Mat();
        Cv2.CvtColor(coupe, hsv, ColorConversionCodes.BGR2HSV);
        return Cv2.Mean(hsv).Val2;
    }
}
