using System.Numerics;
using OpenCvSharp;
using Poe2Pricer.Core;

namespace Compagnon;

public sealed record CaseLue(string Nom, Box Ou, int? Nombre, double Score);

// Inventaire, onglets normaux (12 × 12) et grands onglets (24 × 24) : chaque objet reconnu à son
// image. Le nombre écrit dessus est ignoré pour la comparaison, puis lu à part. Dans le doute, rien.
public sealed class Grilles
{
    // En 2560 × 1440.
    public static readonly Rect Inventaire = new(1697, 788, 841, 350), Coffre = new(22, 168, 841, 841);
    private const int T = 32, D = T * T * 3;
    private const double Sur = 0.74;

    private readonly Recognizer yeux;
    private readonly Quantites nombres = new();
    private readonly string[] noms;
    private readonly float[][][] fonds; // par couleur de case (bleu nuit, rouge, vert, noir), par objet
    private readonly bool[] utile = new bool[T * T];

    public static Grilles Creer() { string c = Path.Combine(Services.Donnees, "catalog"); return new(new Recognizer(c, useLearnedReferences: true), c); }

    public Grilles(Recognizer yeux, string catalogue)
    {
        this.yeux = yeux;
        for (int y = 2; y < T - 2; y++)
            for (int x = 2; x < T - 2; x++) utile[y * T + x] = !(y < T * 0.42 && x < T * 0.54) && !(y > T * 0.70 && x > T * 0.55);
        var objets = yeux.Catalog.Items.Where(i => i.Width == 1 && i.Height == 1).ToArray();
        var images = new Mat?[objets.Length];
        Parallel.For(0, objets.Length, i =>
        {
            using var m = Images.Lire(Path.Combine(catalogue, objets[i].Image), ImreadModes.Unchanged);
            if (m.Empty()) return;
            images[i] = new Mat();
            Cv2.Resize(m, images[i]!, new Size(T, T), 0, 0, InterpolationFlags.Area);
        });
        // Les tablettes ordinaires, absentes du catalogue du Rituel.
        var tablettes = Directory.Exists(Path.Combine(Services.Images, "tablettes")) ? Directory.GetFiles(Path.Combine(Services.Images, "tablettes"), "*.png") : [];
        images = [.. images, .. tablettes.Select(f => { using var m = Images.Lire(f, ImreadModes.Unchanged); var p = new Mat(); Cv2.Resize(m, p, new Size(T, T), 0, 0, InterpolationFlags.Area); return (Mat?)p; })];
        var bons = Enumerable.Range(0, images.Length).Where(i => images[i] is not null).ToArray();
        noms = [.. bons.Select(i => i < objets.Length ? objets[i].NameEn : Path.GetFileNameWithoutExtension(tablettes[i - objets.Length]))];
        fonds = [.. new[] { (38, 8, 8), (8, 8, 50), (8, 40, 8), (12, 12, 12) }.Select(f => bons.Select(i => Vecteur(images[i]!, f)).ToArray())];
        foreach (var m in images) m?.Dispose();
    }

    // L'image posée sur un fond, ramenée à une moyenne nulle et une longueur 1.
    private float[] Vecteur(Mat m, (int B, int V, int R)? fond)
    {
        var v = new float[D];
        for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                int k = (y * T + x) * 3;
                if (!utile[y * T + x]) continue;
                if (m.Channels() == 4)
                {
                    var c = m.At<Vec4b>(y, x);
                    float a = c.Item3 / 255f;
                    var f = fond!.Value;
                    (v[k], v[k + 1], v[k + 2]) = (c.Item0 * a + f.B * (1 - a), c.Item1 * a + f.V * (1 - a), c.Item2 * a + f.R * (1 - a));
                }
                else { var c = m.At<Vec3b>(y, x); (v[k], v[k + 1], v[k + 2]) = (c.Item0, c.Item1, c.Item2); }
            }
        return Centrer(v, null);
    }

    private float[] Centrer(float[] v, float[]? poids)
    {
        double somme = 0, masse = 0;
        for (int p = 0; p < T * T; p++)
            if (utile[p]) { double w = poids?[p] ?? 1; masse += 3 * w; somme += w * (v[3 * p] + v[3 * p + 1] + v[3 * p + 2]); }
        float moyenne = (float)(somme / Math.Max(1e-9, masse));
        double carre = 0;
        var r = new float[D];
        for (int p = 0; p < T * T; p++)
            if (utile[p])
            {
                float w = poids is null ? 1 : MathF.Sqrt(poids[p]);
                for (int c = 0; c < 3; c++) { float z = (v[3 * p + c] - moyenne) * w; r[3 * p + c] = z; carre += z * z; }
            }
        float n = (float)(1 / Math.Max(1e-6, Math.Sqrt(carre)));
        for (int i = 0; i < D; i++) r[i] *= n;
        return r;
    }

    private static float Produit(float[] a, float[] b)
    {
        var s = Vector<float>.Zero;
        int i = 0;
        for (; i <= D - Vector<float>.Count; i += Vector<float>.Count) s += new Vector<float>(a, i) * new Vector<float>(b, i);
        float r = Vector.Sum(s);
        for (; i < D; i++) r += a[i] * b[i];
        return r;
    }

    public CaseLue[] Lire(Mat image, Rect zone, int colonnes, int lignes)
    {
        double cx = (zone.Width - 1.0) / colonnes, cy = (zone.Height - 1.0 + (zone.Height < 400 ? 0.5 : 0)) / lignes;
        Rect Bord(int x, int y, int l, int h) { int g = (int)Math.Round(zone.X + x * cx), t = (int)Math.Round(zone.Y + y * cy); return new(g, t, (int)Math.Round(zone.X + (x + l) * cx) - g, (int)Math.Round(zone.Y + (y + h) * cy) - t); }
        var trouves = new CaseLue?[colonnes * lignes];
        Parallel.For(0, colonnes * lignes, i =>
        {
            var b = Bord(i % colonnes, i / colonnes, 1, 1);
            if (Reconnaitre(image, b) is { } r) trouves[i] = new(r.Nom, new Box(b.X, b.Y, b.Width, b.Height), r.Nom.EndsWith(" Tablet") ? 1 : Nombre(image, b), r.Score);
        });
        var l = trouves.OfType<CaseLue>().ToList();
        // Les objets de plusieurs cases (uniques) : la reconnaissance du Rituel, hors des cases déjà lues.
        if (colonnes == 12)
        {
            using var toile = new Mat(image.Height + 800, image.Width + 200, MatType.CV_8UC3, Scalar.All(0));
            using (var place = new Mat(toile, new Rect(0, 0, image.Width, image.Height))) image.CopyTo(place);
            foreach (int y0 in lignes > 10 ? new[] { 0, lignes - 10 } : [0])
                foreach (var o in yeux.Recognize(toile, new FavoursGrid(UiMode.KeyboardMouse, new Box(zone.X, (int)(zone.Y + y0 * cy), (int)(12 * cx), (int)(10 * cy)), cx, 1)).Items)
                {
                    if (o.Columns * o.Rows == 1 || o.CatalogId is null || o.Uncertain || o.Score < 0.62 || o.Row + y0 + o.Rows > lignes) continue;
                    var b = Bord(o.Column, o.Row + y0, o.Columns, o.Rows);
                    var ou = new Box(b.X, b.Y, b.Width, b.Height);
                    if (l.Any(k => k.Ou.Overlaps(ou, 4))) continue;
                    l.Add(new(o.Name, ou, 1, o.Score));
                }
        }
        return [.. l.OrderBy(k => k.Ou.Y).ThenBy(k => k.Ou.X)];
    }

    // Dans un grand onglet, les chiffres sont plus petits : on les ramène à leur taille habituelle, à
    // deux grossissements voisins qui doivent être d'accord.
    private int? Nombre(Mat image, Rect b)
    {
        if (b.Width > 50) return nombres.Lire(image, new Box(b.X, b.Y, b.Width, b.Height));
        var lus = new List<int>();
        foreach (double k in new[] { 1.36, 1.45, 1.54 })
        {
            using var c = new Mat(image, b);
            using var g = new Mat();
            Cv2.Resize(c, g, new Size(), k, k, InterpolationFlags.Cubic);
            if (nombres.Lire(g, new Box(0, 0, g.Width, g.Height)) is { } n) lus.Add(n);
        }
        var mieux = lus.GroupBy(n => n).OrderByDescending(x => x.Count()).FirstOrDefault();
        return mieux is not null && mieux.Count() >= 2 ? mieux.Key : null;
    }

    private (string Nom, double Score)? Reconnaitre(Mat image, Rect b)
    {
        if (b.X < 2 || b.Y < 2 || b.Right + 2 > image.Width || b.Bottom + 2 > image.Height) return null;
        // Case vide : presque noire.
        using (var c = new Mat(image, new Rect(b.X + b.Width / 4, b.Y + b.Height / 4, b.Width / 2, b.Height / 2)))
        {
            Cv2.MeanStdDev(c, out var moyenne, out var ecart);
            if (Math.Max(moyenne.Val0, Math.Max(moyenne.Val1, moyenne.Val2)) < 26 && Math.Max(ecart.Val0, Math.Max(ecart.Val1, ecart.Val2)) < 22) return null;
        }
        // La couleur de la case, dans son coin en bas à gauche.
        using var coin = new Mat(image, new Rect(b.X + 2, b.Bottom - 5, 4, 3));
        var f = Cv2.Mean(coin);
        var refs = fonds[f.Val2 > f.Val0 + 12 && f.Val2 > f.Val1 + 12 ? 1 : f.Val1 > f.Val0 + 8 && f.Val1 > f.Val2 + 8 ? 2 : f.Val0 > f.Val2 + 8 ? 0 : 3];
        float[]? vue = null;
        float mieux = -1;
        float[] scores = [];
        foreach (var (dx, dy) in new[] { (0, 0), (-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, 1), (-1, 1), (1, -1) })
        {
            using var c = new Mat(image, new Rect(b.X + 1 + dx, b.Y + 1 + dy, b.Width - 2, b.Height - 2));
            using var p = new Mat();
            Cv2.Resize(c, p, new Size(T, T), 0, 0, c.Width > T ? InterpolationFlags.Area : InterpolationFlags.Cubic);
            var v = Vecteur(p, null);
            var s = new float[refs.Length];
            for (int i = 0; i < s.Length; i++) s[i] = Produit(refs[i], v);
            if (s.Max() is var m && m > mieux) (mieux, scores, vue) = (m, s, v);
            if (mieux < 0.45) break; // rien qui ressemble : inutile de décaler
        }
        if (mieux < Sur) return null;
        var proches = Enumerable.Range(0, scores.Length).Where(i => scores[i] > mieux - 0.09).OrderByDescending(i => scores[i]).Take(14).ToArray();
        if (proches.Length == 1) return (noms[proches[0]], mieux);
        // Des frères presque pareils : on ne regarde plus que là où ils diffèrent entre eux.
        var poids = new float[T * T];
        for (int p = 0; p < T * T; p++)
            if (utile[p])
                for (int c = 0; c < 3; c++)
                {
                    float moy = proches.Average(i => refs[i][3 * p + c]);
                    poids[p] += proches.Sum(i => (refs[i][3 * p + c] - moy) * (refs[i][3 * p + c] - moy));
                }
        var q = Centrer(vue!, poids);
        var note = proches.Select(i => (I: i, S: Produit(Centrer(refs[i], poids), q))).OrderByDescending(x => x.S).ToArray();
        // Même dessin (Regal, Greater Regal, Perfect Regal) : le chiffre romain en bas à droite les sépare.
        var pareils = note.Where(x => Produit(refs[x.I], refs[note[0].I]) > 0.985f).Select(x => noms[x.I]).ToArray();
        if (pareils.Length > 1)
        {
            // Une gemme brute : même dessin pour tous les niveaux, écrits en chiffres romains.
            int fin = pareils[0].IndexOf(" (Level ", StringComparison.Ordinal);
            if (fin > 0)
            {
                string debut = pareils[0][..(fin + 8)];
                return pareils.All(x => x.StartsWith(debut)) && Niveau(image, b) is { } niveau && noms.Contains($"{debut}{niveau})") ? ($"{debut}{niveau})", mieux) : null;
            }
            int traits = Romain(image, b);
            string? n = traits == 0 ? pareils.FirstOrDefault(x => !x.StartsWith("Greater ") && !x.StartsWith("Perfect ")) : traits == 2 ? pareils.FirstOrDefault(x => x.StartsWith("Greater ")) : traits == 3 ? pareils.FirstOrDefault(x => x.StartsWith("Perfect ")) : null;
            bool famille = n is not null && pareils.All(x => x.Replace("Greater ", "").Replace("Perfect ", "") == n.Replace("Greater ", "").Replace("Perfect ", ""));
            return famille ? (n!, mieux) : null;
        }
        return note[0].S - note[1].S >= 0.08f ? (noms[note[0].I], mieux) : null;
    }

    // Le niveau écrit en bas à droite, de I à XX ; deux seuils doivent donner le même.
    private static int? Niveau(Mat image, Rect b)
    {
        double k = 70.0 / b.Width;
        using var c = new Mat(image, new Rect(b.X + (int)(b.Width * 0.24), b.Y + (int)(b.Height * 0.62), (int)(b.Width * 0.75), (int)(b.Height * 0.36)));
        using var g = new Mat();
        Cv2.Resize(c, g, new Size(), k, k, InterpolationFlags.Cubic);
        using var gris = new Mat(g.Rows, g.Cols, MatType.CV_8UC1);
        for (int y = 0; y < g.Rows; y++)
            for (int x = 0; x < g.Cols; x++) { var p = g.At<Vec3b>(y, x); gris.Set(y, x, Math.Min(p.Item0, Math.Min(p.Item1, p.Item2))); }
        var lus = new[] { 200, 185, 170, 155 }.Select(s => Romains(gris, s)).OfType<int>().GroupBy(n => n).OrderByDescending(x => x.Count()).FirstOrDefault();
        return lus is not null && lus.Count() >= 2 ? lus.Key : null;
    }

    private static readonly string[] Nombres = ["", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI", "XVII", "XVIII", "XIX", "XX"];

    private static int? Romains(Mat gris, int seuil)
    {
        using var clair = new Mat();
        Cv2.Threshold(gris, clair, seuil, 255, ThresholdTypes.Binary);
        using var taches = new Mat();
        using var mesures = new Mat();
        using var centres = new Mat();
        int n = Cv2.ConnectedComponentsWithStats(clair, taches, mesures, centres, PixelConnectivity.Connectivity8);
        string lu = "";
        foreach (int i in Enumerable.Range(1, Math.Max(0, n - 1)).OrderBy(i => mesures.At<int>(i, 0)))
        {
            int x0 = mesures.At<int>(i, 0), y0 = mesures.At<int>(i, 1), l = mesures.At<int>(i, 2), h = mesures.At<int>(i, 3);
            if (h is < 11 or > 18 || l > 18) continue;
            int Largeur(int de, int a)
            {
                int g = 99, d = -1;
                for (int y = y0 + de; y < y0 + a; y++) for (int x = x0; x < x0 + l; x++) if (taches.At<int>(y, x) == i) (g, d) = (Math.Min(g, x), Math.Max(d, x));
                return Math.Max(0, d - g + 1);
            }
            int haut = Largeur(0, h / 4), milieu = Largeur(h / 2 - 1, h / 2 + 2), bas = Largeur(h - h / 4, h);
            lu += l <= 5 ? 'I' : haut >= 8 && bas <= 6 && milieu < haut ? 'V' : haut >= 7 && bas >= 7 && milieu <= 6 ? 'X' : '?';
        }
        int v = Array.IndexOf(Nombres, lu);
        return v > 0 ? v : null;
    }

    // Combien de barres blanches dans le coin en bas à droite ; -1 : illisible.
    private static int Romain(Mat image, Rect b)
    {
        int l = Math.Min(30, b.Width - 2), h = Math.Min(22, b.Height / 2);
        using var c = new Mat(image, new Rect(b.Right - l - 1, b.Bottom - h - 2, l, h));
        var colonnes = new int[l];
        for (int x = 0; x < l; x++)
            for (int y = 0; y < h; y++) { var p = c.At<Vec3b>(y, x); if (Math.Min(p.Item0, Math.Min(p.Item1, p.Item2)) > 185) colonnes[x]++; }
        int barres = 0;
        bool dedans = false;
        foreach (int n in colonnes) { bool plein = n >= h * 0.45; if (plein && !dedans) barres++; dedans = plein; }
        return barres is 0 or 2 or 3 ? barres : -1;
    }
}
