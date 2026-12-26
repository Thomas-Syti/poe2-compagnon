using OpenCvSharp;
using Poe2Pricer.Core;

namespace Compagnon;

// Le titre d'une grande fenêtre du jeu (« Atlas Skills », « Passive Skills »), toujours au même
// endroit : dit aussitôt si elle est ouverte, pour presque rien.
public sealed class TitreFenetre(string fichier, Rect? ou = null) : IDisposable
{
    private readonly Rect Ou = ou ?? new(1173, 8, 217, 70);
    private Mat? modele;

    public bool Ouverte(Jeu jeu)
    {
        using var vue = jeu.Image(new Box(Ou.X, Ou.Y, Ou.Width, Ou.Height));
        return vue is not null && Lue(vue.Image);
    }

    public bool Lue(Mat image)
    {
        modele ??= Images.Lire(Path.Combine(Services.Images, fichier), ImreadModes.Grayscale);
        if (modele.Empty() || Ou.Right > image.Width || Ou.Bottom > image.Height) return false;
        using var coupe = new Mat(image, Ou);
        using var gris = new Mat();
        Cv2.CvtColor(coupe, gris, ColorConversionCodes.BGR2GRAY);
        using var score = new Mat();
        Cv2.MatchTemplate(gris, modele, score, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(score, out _, out double mieux);
        return mieux >= 0.82;
    }

    public void Dispose() { modele?.Dispose(); modele = null; }
}
