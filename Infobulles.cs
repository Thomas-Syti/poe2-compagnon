using System.Windows.Media;
using OpenCvSharp;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

namespace Compagnon;

// Une infobulle d'objet à l'écran. Titre : ses lignes lues. Genre : white, magic, rare, unique...
public sealed record Infobulle(string Genre, Box Barre, string[] Titre, Box Ecran, double Echelle, int Numero)
{
    // Les lignes du corps, lues de trois façons (le fond transparent gêne chacune autrement), et
    // seulement si un module les demande.
    public required Func<Task<string[][]>> Corps { get; init; }
}

// Cherche et lit les infobulles une seule fois pour tous les modules. Une infobulle déjà lue,
// au même endroit avec la même image et la souris au même endroit, n'est pas relue.
public sealed class Infobulles
{
    // Relue : combien de fois elle a été relue, cinq au plus (décor animé derrière).
    private sealed record Connue(Infobulle Bulle, Mat Empreinte, (int X, int Y)? Souris, Mat Dessous, int Relue)
    {
        public void Rendre() { Empreinte.Dispose(); Dessous.Dispose(); }
    }

    private readonly SemaphoreSlim tour = new(1, 1);
    private readonly List<Connue> connues = [];
    private OccluderDetector? barres;
    private TitleReader? lecteur;
    private Mat? market; // le titre « The Market », toujours à la même place
    private DateTime vu;
    private int numero, regards;
    private DateTime arret; // depuis quand la souris ne bouge plus
    private (int X, int Y)? souris;
    public (int X, int Y)? Pointeur { get; private set; } // où était la souris au dernier regard, dans l'image
    public int Cout { get; private set; } // durée du dernier regard, en millisecondes

    public async Task<Infobulle[]> LireAsync(Jeu jeu)
    {
        await tour.WaitAsync();
        try
        {
            // Une infobulle apparaît quand la souris s'arrête : on regarde aussitôt, puis de moins en
            // moins. Souris en mouvement (combat) : presque pas, sauf pour effacer une étiquette.
            GetCursorPos(out var p);
            var maintenant = DateTime.UtcNow;
            if (souris is not { } avant || Math.Abs(avant.X - p.X) > 3 || Math.Abs(avant.Y - p.Y) > 3)
                (souris, arret, regards) = ((p.X, p.Y), maintenant, 0);
            bool pose = maintenant - arret >= TimeSpan.FromMilliseconds(40);
            int attente = !pose ? connues.Count > 0 ? 200 : 900 : regards < 6 ? 80 : 400;
            if (maintenant - vu >= TimeSpan.FromMilliseconds(attente))
            {
                if (pose) regards++;
                using var vue = jeu.Image();
                if (vue is null) return [];
                await RegarderAsync(vue);
            }
            return [.. connues.Select(c => c.Bulle)];
        }
        finally { tour.Release(); }
    }

    public async Task<Infobulle[]> RegarderAsync(GameCapture.Frame vue)
    {
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        barres ??= new OccluderDetector(Services.Images);
        lecteur ??= new TitleReader();
        var suite = new List<Connue>();
        // Dans le Market, chaque annonce ressemble à une infobulle et porte déjà son prix.
        bool dansMarket = DansMarket(vue.Image);
        foreach (var (genre, barre) in dansMarket ? [] : barres.Titres(vue.Image, vue.Popup).Take(3))
        {
            var empreinte = Empreinte(vue.Image, barre);
            var avant = connues.FirstOrDefault(c => c.Bulle.Barre == barre && Proche(c.Souris, vue.Pointer) && Cv2.Norm(c.Empreinte, empreinte, NormTypes.L1) / (empreinte.Width * empreinte.Height) < 4);
            // Lue pendant qu'elle apparaissait, elle pouvait être incomplète : au regard suivant, on
            // recommence si son corps a changé ou si le titre est resté illisible.
            int large = Math.Min(barre.Width, (int)(1100 * vue.Popup)), haut = (int)(720 * vue.Popup);
            var zone = new Rect(barre.X, barre.Y, large, haut).Intersect(new Rect(0, 0, vue.Image.Width, vue.Image.Height));
            var dessous = Reduite(vue.Image, zone);
            if (avant is not null)
            {
                bool changee = avant.Relue < 5 && (avant.Bulle.Titre.Length == 0 || Cv2.Norm(avant.Dessous, dessous, NormTypes.L1) / (dessous.Width * dessous.Height) > 3);
                if (!changee)
                {
                    empreinte.Dispose();
                    dessous.Dispose();
                    suite.Add(avant);
                    continue;
                }
            }
            // Monnaies : une ligne de titre, puis « Stack Size ».
            string[] titre = genre is "grey" or "gem"
                ? [.. (await lecteur.ReadLinesAsync(vue.Image, new Rect(barre.X, barre.Y, barre.Width, (int)(100 * vue.Popup)))).OrderBy(l => l.CenterY).ThenBy(l => l.Left).Select(l => l.Text)]
                : await lecteur.ReadAsync(vue.Image, new Occluder("tooltip-rare", barre, 1), vue.Popup);
            // Le corps est lu plus tard : une copie de sa zone suffit.
            var copie = new Mat(vue.Image, zone).Clone();
            var corps = new Lazy<Task<string[][]>>(() => CorpsAsync(copie));
            suite.Add(new(new(genre, barre, titre, vue.ScreenBounds, vue.Scale, ++numero) { Corps = () => corps.Value }, empreinte, vue.Pointer, dessous, avant is null ? 0 : avant.Relue + 1));
        }
        foreach (var c in connues.Where(c => !suite.Any(n => ReferenceEquals(n.Empreinte, c.Empreinte)))) c.Rendre();
        connues.Clear();
        connues.AddRange(suite);
        vu = DateTime.UtcNow;
        Pointeur = vue.Pointer;
        Cout = (int)chrono.ElapsedMilliseconds;
        return [.. connues.Select(c => c.Bulle)];
    }

    public bool DansMarket(Mat image)
    {
        market ??= Images.Lire(Path.Combine(Services.Images, "titre-market.png"), ImreadModes.Grayscale);
        var zone = new Rect(345 - 12, 78 - 12, market.Width + 24, market.Height + 24);
        if (market.Empty() || zone.Right > image.Width || zone.Bottom > image.Height) return false;
        using var coupe = new Mat(image, zone);
        using var gris = new Mat();
        Cv2.CvtColor(coupe, gris, ColorConversionCodes.BGR2GRAY);
        using var score = new Mat();
        Cv2.MatchTemplate(gris, market, score, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(score, out _, out double mieux);
        ScoreMarket = mieux;
        return mieux >= 0.8;
    }

    public double ScoreMarket { get; private set; }

    private static readonly TitleReader?[] trois = new TitleReader?[3];

    private static async Task<string[][]> CorpsAsync(Mat zone)
    {
        var facons = new[] { TextPrep.Binarised, TextPrep.Plain, TextPrep.Undimmed };
        return await Task.WhenAll(facons.Select((facon, n) => Task.Run(async () =>
        {
            var l = trois[n] ??= new TitleReader();
            return (await l.ReadLinesAsync(zone, new Rect(0, 0, zone.Width, zone.Height), prep: facon)).OrderBy(x => x.CenterY).ThenBy(x => x.Left).Select(x => x.Text).ToArray();
        })));
    }

    // Le milieu de la barre, là où est le texte.
    private static Mat Empreinte(Mat image, Box b) => Reduite(image, new Rect(b.X + b.Width / 4, b.Y, b.Width / 2, b.Height).Intersect(new Rect(0, 0, image.Width, image.Height)));

    private static Mat Reduite(Mat image, Rect zone)
    {
        using var coupe = new Mat(image, zone);
        using var gris = new Mat();
        Cv2.CvtColor(coupe, gris, ColorConversionCodes.BGR2GRAY);
        var petit = new Mat();
        Cv2.Resize(gris, petit, new Size(200, 32), 0, 0, InterpolationFlags.Area);
        return petit;
    }

    private static bool Proche((int X, int Y)? a, (int X, int Y)? b) =>
        a is { } p && b is { } q ? Math.Abs(p.X - q.X) < 25 && Math.Abs(p.Y - q.Y) < 25 : a is null && b is null;

    private struct POINT { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);

    public void Liberer()
    {
        tour.Wait();
        try
        {
            foreach (var c in connues) c.Rendre();
            connues.Clear();
            barres?.Dispose();
            (barres, lecteur) = (null, null);
        }
        finally { tour.Release(); }
    }
}

// Base des modules qui réagissent à une infobulle : il ne reste qu'à dire quoi dessiner.
public abstract class ModuleInfobulle(Services s) : Module(s)
{
    protected static readonly Task<Action<DrawingContext>?> Rien = Task.FromResult<Action<DrawingContext>?>(null);
    private string montre = "", dit = "", place = "";

    // null : cette infobulle ne concerne pas le module.
    protected abstract Task<Action<DrawingContext>?> VoirAsync(Infobulle i, PriceBook livre);

    // Ce que le titre suffit à dire, montré tout de suite, le temps de lire le reste.
    protected virtual Action<DrawingContext>? Rapide(Infobulle i, PriceBook livre) => null;

    // Appelé aussi par les essais, sur une image.
    public Task<Action<DrawingContext>?> EssaiAsync(Infobulle i, PriceBook livre) => VoirAsync(i, livre);
    public List<string> Journalier { get; } = [];

    protected void Dire(string t)
    {
        if (t + place == dit) return;
        dit = t + place;
        Journal.Noter($"{Cle} : {t}{place}");
        if (Journalier.Count < 50) Journalier.Add(t);
    }

    public override async Task<int> TourAsync(Jeu jeu)
    {
        if (!jeu.Devant || S.Prix.Livre is not { } livre)
        {
            Cacher();
            return 400;
        }
        var bulles = await S.Infobulles.LireAsync(jeu);
        string cle = string.Join(",", bulles.Select(b => b.Numero));
        if (cle != montre)
        {
            montre = cle;
            Peindre(bulles, [.. bulles.Select(b => Rapide(b, livre)).OfType<Action<DrawingContext>>()]);
            var dessins = new List<Action<DrawingContext>>();
            foreach (var b in bulles)
            {
                place = $"  [en {b.Barre.X},{b.Barre.Y}]";
                if (await VoirAsync(b, livre) is { } d) dessins.Add(d);
            }
            Peindre(bulles, dessins);
        }
        return 35; // LireAsync décide s'il faut vraiment regarder
    }

    private void Peindre(Infobulle[] bulles, List<Action<DrawingContext>> dessins)
    {
        if (dessins.Count == 0) Effacer();
        else Dessiner(bulles[0].Ecran, bulles[0].Echelle, dc => { foreach (var d in dessins) d(dc); });
    }

    private void Cacher() { if (montre != "") { montre = ""; Effacer(); } }
    public override void Liberer() => montre = "";

    // Un panneau à côté de l'infobulle : à gauche, sinon à droite, sinon sous son titre.
    public static void Panneau(DrawingContext dc, Infobulle i, string titre, Brush couleur, IEnumerable<(string Texte, Brush Couleur)> lignes)
    {
        var t = Trait.Texte(titre, 22, couleur);
        var textes = lignes.Select(l => Trait.Texte(l.Texte, 17, l.Couleur)).ToArray();
        double l = textes.Select(x => x.Width).Append(t.Width).Max() + 28, h = 44 + textes.Length * 26 + (textes.Length > 0 ? 8 : 0);
        double x = i.Barre.X - l - 8, y = Math.Max(4, i.Barre.Y);
        double ecran = i.Ecran.Width / i.Echelle;
        if (x < 4) x = i.Barre.Right + 8;
        if (x + l > ecran - 4) (x, y) = (Math.Max(4, i.Barre.X), i.Barre.Y - h - 6 > 2 ? i.Barre.Y - h - 6 : i.Barre.Bottom + 4);
        dc.DrawRectangle(Trait.Fond, new Pen(Trait.Bronze, 1.5), new System.Windows.Rect(x, y, l, h));
        dc.DrawRectangle(couleur, null, new System.Windows.Rect(x + 1, y + 1, 4, h - 2));
        // Coins dorés, comme les cadres du jeu.
        foreach (var (cx, cy, sx, sy) in new[] { (x, y, 1, 1), (x + l, y, -1, 1), (x, y + h, 1, -1), (x + l, y + h, -1, -1) })
        {
            dc.DrawRectangle(Deco.OrVif, null, new System.Windows.Rect(new System.Windows.Point(cx - sx * 2, cy - sy * 2), new System.Windows.Point(cx + sx * 12, cy + sy * 0.5)));
            dc.DrawRectangle(Deco.OrVif, null, new System.Windows.Rect(new System.Windows.Point(cx - sx * 2, cy - sy * 2), new System.Windows.Point(cx + sx * 0.5, cy + sy * 12)));
        }
        dc.DrawText(t, new System.Windows.Point(x + 14, y + 7));
        if (textes.Length > 0) dc.DrawLine(new Pen(Trait.Bronze, 1), new System.Windows.Point(x + 14, y + 40), new System.Windows.Point(x + l - 14, y + 40));
        for (int n = 0; n < textes.Length; n++)
            dc.DrawText(textes[n], new System.Windows.Point(x + 14, y + 44 + n * 26));
    }
}
