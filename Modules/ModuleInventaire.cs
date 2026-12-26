using System.Windows;
using System.Windows.Media;
using OpenCvSharp;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;
using Point = System.Windows.Point;
using Rect = OpenCvSharp.Rect;

namespace Compagnon.Modules;

// Inventaire et onglets normaux ouverts : le prix de ce qui vaut quelque chose, et le total.
public sealed class ModuleInventaire(Services s) : Module(s)
{
    public override string Cle => "inventaire";
    public override string Nom => "Compter l'inventaire et les onglets normaux";
    public override string Aide => "Lus en silence quand vous les ouvrez, pour le total de la Bourse. Le total s'affiche dessous, avec un bouton pour montrer ou cacher les prix sur les objets.";

    private sealed class Zone(string nom, Rect ou, Point total)
    {
        public readonly string Nom = nom;
        public readonly Rect Ou = ou;
        public readonly Point Total = total;
        public Mat? Vue; // la grille au dernier regard, en petit
        public bool Lue;
        public (CaseLue Case, Price Prix)[] Objets = [];
        public string Texte = "";
    }

    private readonly TitreFenetre titreInventaire = new("titre-inventaire.png", new(2020, 68, 192, 52)), titreCoffre = new("titre-coffre.png", new(388, 68, 112, 50));
    private readonly Zone inventaire = new("Inventaire", Grilles.Inventaire, new(1860, 1156)), coffre = new("Coffre", Grilles.Coffre, new(30, 1022));
    private Grilles? grilles;
    private TitleReader? lecteur;
    private string montre = "";
    private bool special; // un onglet spécial est ouvert

    public override void Liberer()
    {
        Oublier(inventaire);
        Oublier(coffre);
        S.Affichage.RetirerBouton(Cle);
        (grilles, lecteur, montre) = (null, null, "");
    }

    private static void Oublier(Zone z) { z.Vue?.Dispose(); (z.Vue, z.Lue, z.Objets, z.Texte) = (null, false, [], ""); }

    private int Rien(int pause)
    {
        if (montre != "") { Effacer(); S.Affichage.RetirerBouton(Cle); montre = ""; }
        return pause;
    }

    public override async Task<int> TourAsync(Jeu jeu)
    {
        if (!jeu.Devant || S.Prix.Livre is not { } livre) return Rien(400);
        using (var bande = jeu.Image(new Box(388, 68, 1824, 52)))
            if (bande is null || !titreInventaire.Lue(bande.Image)) { Oublier(inventaire); Oublier(coffre); return Rien(300); }
        using var vue = jeu.Image();
        if (vue is null) return Rien(300);
        // Une infobulle cache la grille : on la laisse lire, et on ne lit rien dessous.
        bool bulle = (await S.Infobulles.LireAsync(jeu)).Length > 0;
        if (!bulle)
        {
            await RegarderAsync(inventaire, vue.Image, livre);
            special = titreCoffre.Lue(vue.Image);
            if (special && Genre(vue.Image) is { } genre) { special = false; await RegarderAsync(coffre, vue.Image, livre, genre); }
            else Oublier(coffre);
        }
        Montrer(vue, bulle);
        return bulle ? 90 : 180;
    }

    private async Task RegarderAsync(Zone z, Mat image, PriceBook livre, int cases = 0)
    {
        var petit = new Mat();
        using (var c = new Mat(image, z.Ou)) Cv2.Resize(c, petit, new OpenCvSharp.Size(96, z == inventaire ? 40 : 96), 0, 0, InterpolationFlags.Area);
        double ecart = 99;
        if (z.Vue is not null) { using var d = new Mat(); Cv2.Absdiff(petit, z.Vue, d); var m = Cv2.Mean(d); ecart = (m.Val0 + m.Val1 + m.Val2) / 3; }
        z.Vue?.Dispose();
        z.Vue = petit;
        if (ecart > 0.35) { z.Lue = false; return; } // ça bouge encore : au prochain regard
        if (z.Lue) return;
        z.Lue = true;
        grilles ??= Grilles.Creer();
        var lus = z == inventaire ? grilles.Lire(image, z.Ou, 12, 5) : grilles.Lire(image, z.Ou, cases, cases);
        // Un objet très cher doit être reconnu sans hésitation : une erreur fausserait tout le total.
        z.Objets = [.. lus.Select(c => (c, Prix: livre.Find(c.Nom))).Where(x => x.Prix is { Thin: false } p && (p.Divine < 1 || x.c.Score >= 0.8)).Select(x => (x.c, x.Prix!))];
        decimal total = Total(z.Objets);
        z.Texte = $"{z.Nom} : {Conseil.Ecrire(new Price(total, livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine })}";
        if (z == inventaire) { Session.Butin(total); return; }
        lecteur ??= new TitleReader();
        string? nom = await NomOngletAsync(image, lecteur);
        z.Texte = z.Texte.Replace(z.Nom, nom is null ? "Cet onglet" : nom);
        if (nom is not null) Fortune.Noter(nom, [.. z.Objets.Select(x => (x.Case.Nom, x.Case.Nombre))], 1);
    }

    public static decimal Total((CaseLue Case, Price Prix)[] l) => l.Sum(x => x.Prix.Divine * (x.Case.Nombre ?? 1));

    private void Montrer(GameCapture.Frame vue, bool bulle)
    {
        bool prix = S.Reglages.PrixSurCases;
        var zones = new[] { inventaire, coffre }.Where(z => z.Texte != "").Select(z => (z.Total, z.Texte, Objets: bulle || !prix ? [] : z.Objets)).ToArray();
        string cle = $"{bulle && prix}|{prix}|{special}|{string.Join("|", zones.Select(z => z.Texte + z.Objets.Length + string.Join(",", z.Objets.Select(o => o.Case.Ou.X * 7 + o.Case.Ou.Y))))}";
        if (cle == montre) return;
        montre = cle;
        if (zones.Length == 0) { Effacer(); S.Affichage.RetirerBouton(Cle); return; }
        Dessiner(vue, dc => { foreach (var z in zones) Peindre(dc, z.Total, z.Texte, z.Objets); });
        // Un seul bouton : à côté du total du coffre, ou de l'inventaire. Un onglet spécial a déjà le sien.
        if (special) { S.Affichage.RetirerBouton(Cle); return; }
        var ici = zones[^1];
        PoserBouton(vue, ici.Total.X + Trait.Texte(ici.Texte, 21, Trait.Or).Width + 32, ici.Total.Y + 4, "Prix sur les objets", "cases");
    }

    public static void Peindre(DrawingContext dc, Point ou, string total, (CaseLue Case, Price Prix)[] objets)
    {
        Trait.Plaque(dc, Trait.Texte(total, 21, Trait.Or), ou.X, ou.Y, 10);
        foreach (var (c, p) in objets)
        {
            bool petit = c.Ou.Width < 50;
            var pile = p with { Divine = p.Divine * (c.Nombre ?? 1) };
            // Seulement ce qui vaut le coup d'œil ; dans un grand onglet, les cases sont trop petites pour tout écrire.
            if (pile.Chaos < (petit ? 1 : 0.35m)) continue;
            var t = Trait.Texte(Conseil.Ecrire(pile), petit ? 13 : 15, pile.Divine >= 1 ? Trait.Or : pile.Chaos >= 1 ? Trait.Vert : Trait.Gris);
            Trait.Plaque(dc, t, c.Ou.X + (c.Ou.Width - t.Width) / 2 - 3, c.Ou.Bottom - t.Height - 3, 3);
            if (pile.Divine >= 1) dc.DrawRectangle(null, new Pen(Trait.Or, 2), new System.Windows.Rect(c.Ou.X + 1, c.Ou.Y + 1, c.Ou.Width - 2, c.Ou.Height - 2));
        }
    }

    // 24 : grand onglet, 12 : onglet normal, null : onglet spécial. D'après les traits de la grille.
    public static int? Genre(Mat image)
    {
        var o = Grilles.Coffre;
        using var c = new Mat(image, new Rect(o.X, o.Y + 2, o.Width, o.Height - 6));
        using var g = new Mat();
        Cv2.CvtColor(c, g, ColorConversionCodes.BGR2GRAY);
        double Force(int pas, int debut)
        {
            var forces = new List<double>();
            for (int k = debut; k * 35 < g.Width - 4; k += pas)
            {
                double mieux = 0;
                for (int d = -2; d <= 1; d++)
                {
                    var sauts = new List<int>();
                    for (int y = 0; y < g.Height; y += 4) sauts.Add(Math.Abs(g.At<byte>(y, k * 35 + d + 1) - g.At<byte>(y, k * 35 + d)));
                    sauts.Sort();
                    mieux = Math.Max(mieux, sauts[sauts.Count / 2]);
                }
                forces.Add(mieux);
            }
            forces.Sort();
            return forces[forces.Count / 2];
        }
        // Un onglet normal rempli de gemmes a aussi des bords au milieu des cases, mais bien plus faibles.
        double pleins = Force(2, 2), milieux = Force(2, 1);
        return pleins < 7 ? null : milieux >= 7 && milieux > pleins * 0.6 ? 24 : 12;
    }

    // L'onglet ouvert a le nom le plus clair de la rangée.
    public static async Task<string?> NomOngletAsync(Mat image, TitleReader lecteur)
    {
        var rangee = new Rect(62, 130, 690, 34);
        using var c = new Mat(image, rangee);
        using var g = new Mat();
        Cv2.CvtColor(c, g, ColorConversionCodes.BGR2GRAY);
        Cv2.MinMaxLoc(g, out _, out double fort);
        if (fort < 120) return null;
        var colonnes = Enumerable.Range(0, g.Width).Where(x => { for (int y = 4; y < g.Height - 4; y++) if (g.At<byte>(y, x) > fort * 0.86) return true; return false; }).ToArray();
        if (colonnes.Length < 2) return null;
        // Le plus long groupe de colonnes claires, un mot ou plusieurs.
        int debut = colonnes[0], fin = colonnes[0], a = colonnes[0], b = colonnes[0];
        foreach (int x in colonnes) { if (x - b > 26) a = x; b = x; if (b - a > fin - debut) (debut, fin) = (a, b); }
        var mot = new Rect(rangee.X + Math.Max(0, debut - 6), rangee.Y, Math.Min(fin - debut + 14, rangee.Width - debut), rangee.Height);
        string t = string.Join(" ", (await lecteur.ReadLinesAsync(image, mot, 3)).OrderBy(l => l.Left).Select(l => l.Text)).Trim();
        if (t.Length == 0 && fin - debut < 34)
        {
            // Un seul signe (« 3 ») : trop peu pour la lecture. Répété cinq fois, il se lit.
            using var signe = new Mat(image, new Rect(rangee.X + Math.Max(0, debut - 3), rangee.Y, fin - debut + 7, rangee.Height));
            using var suite = new Mat();
            Cv2.Repeat(signe, 1, 5, suite);
            using var bande = new Mat();
            Cv2.CopyMakeBorder(suite, bande, 12, 12, 30, 30, BorderTypes.Replicate);
            string plusieurs = string.Concat((await lecteur.ReadLinesAsync(bande, new Rect(0, 0, bande.Width, bande.Height), 3)).OrderBy(l => l.Left).Select(l => l.Text)).Replace(" ", "");
            t = plusieurs.GroupBy(x => x).Where(x => char.IsLetterOrDigit(x.Key) && x.Count() >= 3).OrderByDescending(x => x.Count()).Select(x => x.Key.ToString()).FirstOrDefault() ?? "";
        }
        return t.Length is 0 or > 30 ? null : "Onglet « " + t + " »";
    }
}
