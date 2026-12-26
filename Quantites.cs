using OpenCvSharp;
using Poe2Pricer.Core;

namespace Compagnon;

// Le nombre écrit en haut à gauche d'une case du coffre. Chaque chiffre est comparé à ceux du jeu
// (data/ui/glyphs) ; au moindre doute, rien n'est rendu : mieux vaut un trou qu'un faux total.
public sealed class Quantites
{
    private const int Large = 12, Haut = 18;
    // Chaque chiffre a deux dessins : celui d'origine, et la moyenne de vrais nombres d'un onglet du joueur.
    private readonly List<(int Chiffre, float[] Forme)> chiffres = [];

    public Quantites()
    {
        for (int c = 0; c < 10; c++)
        {
            using var g = Images.Lire(Path.Combine(Services.Images, "glyphs", c + ".png"), ImreadModes.Grayscale);
            Cv2.MinMaxLoc(g, out _, out double fort);
            using var plein = new Mat();
            Cv2.Threshold(g, plein, fort * 0.55, 255, ThresholdTypes.Binary);
            chiffres.Add((c, Forme(g, Cv2.BoundingRect(plein))));
            using var vrai = Images.Lire(Path.Combine(Services.Images, "glyphs2", c + ".png"), ImreadModes.Grayscale);
            if (!vrai.Empty()) chiffres.Add((c, Forme(vrai, new Rect(0, 0, vrai.Width, vrai.Height))));
        }
    }

    // image à la taille de référence (1440 de haut) ; caseObjet : les bords de la case.
    public int? Lire(Mat image, Box caseObjet)
    {
        var zone = new Rect(caseObjet.X + 2, caseObjet.Y + 2, Math.Min(62, caseObjet.Width - 4), 30).Intersect(new Rect(0, 0, image.Width, image.Height));
        if (zone.Width < 20 || zone.Height < 20) return null;
        using var coupe = new Mat(image, zone);
        var canaux = Cv2.Split(coupe);
        using var gris = new Mat(); // blanc seulement : la plus faible des trois couleurs
        Cv2.Min(canaux[0], canaux[1], gris);
        Cv2.Min(gris, canaux[2], gris);
        foreach (var c in canaux) c.Dispose();
        // Le dessin de l'objet touche parfois un chiffre : plusieurs seuils, et deux lectures d'accord
        // l'emportent sur une seule.
        var lus = new[] { 175, 160, 145, 130, 115 }.Select(s => AuSeuil(gris, s)).Where(n => n is not null).GroupBy(n => n!.Value).OrderByDescending(g => g.Count()).ToArray();
        return lus.Length == 0 || lus.Length > 1 && lus[0].Count() == lus[1].Count() || lus[0].Count() < 2 ? null : lus[0].Key;
    }

    private int? AuSeuil(Mat gris, int seuil)
    {
        using var clair = new Mat();
        Cv2.Threshold(gris, clair, seuil, 255, ThresholdTypes.Binary);
        using var etiquettes = new Mat();
        using var mesures = new Mat();
        using var centres = new Mat();
        int n = Cv2.ConnectedComponentsWithStats(clair, etiquettes, mesures, centres, PixelConnectivity.Connectivity8);
        var taches = Enumerable.Range(1, Math.Max(0, n - 1)).Select(i => new Rect(mesures.At<int>(i, 0), mesures.At<int>(i, 1), mesures.At<int>(i, 2), mesures.At<int>(i, 3)))
            .Where(r => r.Height is >= 11 and <= 18 && r.Width is >= 3 and <= 14).OrderBy(r => r.X).ToArray();
        int valeur = 0, fin = -1;
        foreach (var r in taches)
        {
            // Le premier chiffre est au bord ; les suivants le touchent presque. Plus loin, c'est l'objet.
            if (fin < 0 ? r.X > 13 : r.X - fin > 6) break;
            var (chiffre, sur) = Reconnaitre(Forme(gris, r));
            if (!sur)
            {
                return null; // un signe collé au nombre mais illisible : mieux vaut un trou qu'un nombre tronqué
            }
            valeur = valeur * 10 + chiffre;
            fin = r.Right;
        }
        // Un bout blanc collé à la suite du nombre : il manque peut-être un chiffre.
        if (fin < 0 || valeur == 0) return null;
        return Suite(clair, fin) ? null : valeur;
    }

    // Y a-t-il encore, juste après le nombre, une colonne de blanc haute comme un chiffre ?
    private static bool Suite(Mat clair, int fin)
    {
        for (int x = fin + 1; x <= fin + 4 && x < clair.Width; x++)
        {
            int blancs = 0;
            for (int y = 5; y < 24 && y < clair.Height; y++) if (clair.At<byte>(y, x) > 0) blancs++;
            if (blancs >= 9) return true;
        }
        return false;
    }

    private (int, bool) Reconnaitre(float[] f)
    {
        var notes = chiffres.GroupBy(c => c.Chiffre).Select(g => (g.Key, Note: g.Max(c => c.Forme.Zip(f, (a, b) => a * b).Sum()))).OrderByDescending(x => x.Note).ToArray();
        return (notes[0].Key, notes[0].Note >= 0.68 && notes[0].Note - notes[1].Note >= 0.12);
    }

    private static float[] Forme(Mat gris, Rect r)
    {
        using var coupe = new Mat(gris, r);
        using var petit = new Mat();
        Cv2.Resize(coupe, petit, new Size(Large, Haut), 0, 0, InterpolationFlags.Area);
        var v = new float[Large * Haut];
        for (int y = 0; y < Haut; y++) for (int x = 0; x < Large; x++) v[y * Large + x] = petit.At<byte>(y, x);
        float m = v.Average();
        for (int i = 0; i < v.Length; i++) v[i] -= m;
        float n = MathF.Sqrt(v.Sum(x => x * x)) + 1e-6f;
        for (int i = 0; i < v.Length; i++) v[i] /= n;
        return v;
    }
}
