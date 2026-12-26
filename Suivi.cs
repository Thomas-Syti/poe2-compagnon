using OpenCvSharp;
using Poe2Pricer.Core;

namespace Compagnon;

// De combien l'arbre a défilé depuis le repère, en comparant une bande étroite de l'écran à la
// précédente : quelques millisecondes, là où retrouver tout l'arbre en demande deux cents.
public sealed class Suivi : IDisposable
{
    // Le milieu de l'arbre, entre le titre et les barres du jeu. En 2560 × 1440.
    public static readonly Box Bande = new(1000, 100, 560, 1030);
    private const int Colonnes = 56, Marge = 270;

    private Mat? repere;
    private double base0;
    public double Decalage { get; private set; }
    public double Accord { get; private set; }

    public void Poser(Mat image) { repere?.Dispose(); repere = Reduire(image); base0 = Decalage = 0; }

    // Seule la hauteur compte : la largeur est tassée. Le décor sombre est retiré, il ne reste que l'arbre.
    private static Mat Reduire(Mat image)
    {
        using var c = new Mat(image, new Rect(Bande.X, Bande.Y, Bande.Width, Bande.Height));
        using var g = new Mat();
        Cv2.CvtColor(c, g, ColorConversionCodes.BGR2GRAY);
        Cv2.Subtract(g, Scalar.All(28), g);
        var r = new Mat();
        Cv2.Resize(g, r, new Size(Colonnes, Bande.Height), 0, 0, InterpolationFlags.Area);
        return r;
    }

    // false : perdu (autre page, grande infobulle, saut trop grand) ; il faut retrouver l'arbre en entier.
    public bool Avancer(Mat image)
    {
        if (repere is null) return false;
        var vue = Reduire(image);
        using var modele = new Mat(repere, new Rect(0, Marge, Colonnes, Bande.Height - 2 * Marge));
        using var notes = new Mat();
        Cv2.MatchTemplate(vue, modele, notes, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(notes, out _, out double fort, out _, out var ou);
        Accord = fort;
        if (fort < 0.7) { vue.Dispose(); return false; }
        double y = ou.Y;
        if (ou.Y > 0 && ou.Y < notes.Rows - 1)
        {
            // Entre deux pixels : le sommet de la bosse.
            double a = notes.At<float>(ou.Y - 1, 0), b = notes.At<float>(ou.Y, 0), c = notes.At<float>(ou.Y + 1, 0), d = a - 2 * b + c;
            if (d < -1e-6) y += Math.Clamp(0.5 * (a - c) / d, -0.5, 0.5);
        }
        double saut = y - Marge;
        Decalage = base0 + saut;
        if (Math.Abs(saut) > 60) { repere.Dispose(); (repere, base0) = (vue, Decalage); }
        else vue.Dispose();
        return true;
    }

    public void Dispose() { repere?.Dispose(); repere = null; }
}
