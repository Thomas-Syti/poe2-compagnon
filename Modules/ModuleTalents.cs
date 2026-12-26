using System.Windows;
using System.Windows.Media;
using Poe2Pricer.Core;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;

namespace Compagnon.Modules;

// Arbre des talents ouvert : les prochains points du build, numérotés sur l'arbre du jeu.
public sealed class ModuleTalents(Services s) : Module(s)
{
    public override string Cle => "talents";
    public override string Nom => "Prochains talents sur l'arbre";
    public override string Aide => "Dans l'arbre des talents du jeu : quoi prendre et quoi retirer, dans l'ordre, avec une flèche si c'est hors de l'écran.";

    private readonly TitreFenetre titre = new("titre-talents.png");
    private ReperageTalents? reperage;
    private ReperageTalents.Place? place;
    private int perdus, lecture = -1;
    private readonly Dictionary<int, double> clartes = []; // au premier regard
    private readonly HashSet<int> faits = []; // pris ou retirés depuis, d'après l'image
    private string signature = "";

    public override void Liberer() { Fermer(); titre.Dispose(); reperage = null; }
    public override void Relire() { faits.Clear(); clartes.Clear(); signature = ""; }

    private int Fermer()
    {
        if (place is not null) Effacer();
        S.Affichage.RetirerBouton(Cle);
        (place, perdus, signature) = (null, 0, "");
        return 200;
    }

    public override Task<int> TourAsync(Jeu jeu) => Task.FromResult(Tour(jeu));

    private int Tour(Jeu jeu)
    {
        if (!jeu.Devant || S.Talents is not { Connu: true } arbre || arbre.Suivi(S.Reglages.GuideALaLettre) is not { Gestes.Length: > 0 } plan) return Fermer();
        if (place is null && !titre.Ouverte(jeu)) { S.Affichage.RetirerBouton(Cle); return 200; }
        using var vue = jeu.Image();
        if (vue is null || !titre.Lue(vue.Image)) return Fermer();
        PoserBouton(vue, 1660, 16, "Conseils");
        if (!S.Reglages.Montre(Cle))
        {
            if (place is not null) { Effacer(); (place, signature) = (null, ""); }
            return 250;
        }
        reperage ??= new ReperageTalents(arbre.Carte.Values);
        var p = reperage.Chercher(vue.Image, place);
        if (p is null)
        {
            return place is null ? 400 : ++perdus > 10 ? Fermer() : 200;
        }
        if (place is null) Journal.Noter($"talents : arbre repéré, {p.Accord} points sur {p.Visibles}, zoom {p.Echelle:0.000}");
        if (lecture != arbre.Lecture) { lecture = arbre.Lecture; faits.Clear(); clartes.Clear(); }
        bool bouge = place is null || !place.Proche(p);
        if (bouge) place = p;
        perdus = 0;
        // Un talent s'allume quand on le prend et s'éteint quand on le retire.
        foreach (var g in plan.Gestes)
        {
            double c = ReperageTalents.Clarte(vue.Image, p, g.N);
            if (c < 0) continue;
            if (!clartes.TryGetValue(g.N.Id, out double d)) clartes[g.N.Id] = c;
            else if (!g.Retirer && c > d * 1.3 && c > d + 22 || g.Retirer && c < d / 1.3 && c < d - 22) faits.Add(g.N.Id);
            else if (Math.Abs(c - d) < 10) faits.Remove(g.N.Id);
        }
        string s = $"{S.Reglages.GuideALaLettre}{lecture}{string.Join(',', faits.Order())}";
        if (bouge || s != signature)
        {
            signature = s;
            var ici = place!;
            var reste = Reste(plan, faits);
            var (l, h) = (vue.Image.Width, vue.Image.Height); // l'image n'existe plus au moment du dessin
            Dessiner(vue, dc => Peindre(dc, ici, reste, l, h));
        }
        return bouge ? 60 : 220;
    }

    // Les gestes encore à faire, avec leur numéro dans la page Arbre. Un même talent à retirer puis à
    // reprendre ailleurs compte deux fois : seul le premier est effacé.
    public static (Geste G, int Numero)[] Reste(PlanBuild plan, HashSet<int> faits)
    {
        var vus = new HashSet<int>();
        return [.. plan.Gestes.Select((g, i) => (g, i + 1)).Where(x => !(faits.Contains(x.g.N.Id) && vus.Add(x.g.N.Id)))];
    }

    private static Brush Couleur(Geste g) => g.Retirer ? CarteArbre.Retrait : g.Niveau == 0 ? CarteArbre.Ajout : CarteArbre.Suite;

    public static void Peindre(DrawingContext dc, ReperageTalents.Place p, (Geste G, int Numero)[] reste, int largeur, int hauteur)
    {
        var cadre = new Rect(70, 150, largeur - 140, hauteur - 420); // ce que l'interface du jeu ne couvre pas
        bool Vu(Geste g) { var (x, y) = p.Ecran(g.N); return x > 20 && y > 20 && x < largeur - 20 && y < hauteur - 20; }
        foreach (var (g, numero) in reste.Where(r => Vu(r.G)).Reverse())
        {
            var (x, y) = p.Ecran(g.N);
            var c = Couleur(g);
            double r = ReperageTalents.Rayon(g.N) * p.Echelle + 6;
            dc.DrawEllipse(null, new Pen(Brushes.Black, 7), new(x, y), r, r);
            dc.DrawEllipse(null, new Pen(c, 4), new(x, y), r, r);
            if (g.Retirer)
            {
                double k = r * 0.65;
                dc.DrawLine(new Pen(c, 4), new(x - k, y - k), new(x + k, y + k));
                dc.DrawLine(new Pen(c, 4), new(x - k, y + k), new(x + k, y - k));
            }
            Badge(dc, new(x + r * 0.8 + 6, y - r * 0.8 - 6), numero.ToString(), c, 20);
            if (g.Jeu > 0)
            {
                var t = Trait.Texte("Set " + g.Jeu, 15, CarteArbre.Teintes[g.Jeu]);
                Trait.Plaque(dc, t, x - t.Width / 2 - 4, y + r + 4);
            }
        }
        // Le premier geste n'est pas à l'écran : une flèche au bord montre où aller.
        if (reste.Length > 0 && !Vu(reste[0].G))
        {
            var (g, numero) = reste[0];
            var (x, y) = p.Ecran(g.N);
            var centre = new Point(largeur / 2.0, hauteur / 2.0);
            var v = new Vector(x - centre.X, y - centre.Y);
            double k = Math.Min(Math.Abs(v.X) < 1 ? 1e9 : (v.X > 0 ? cadre.Right - centre.X : centre.X - cadre.Left) / Math.Abs(v.X), Math.Abs(v.Y) < 1 ? 1e9 : (v.Y > 0 ? cadre.Bottom - centre.Y : centre.Y - cadre.Top) / Math.Abs(v.Y));
            var bout = centre + v * k;
            v.Normalize();
            var cote = new Vector(-v.Y, v.X);
            var f = new StreamGeometry();
            using (var s = f.Open()) { s.BeginFigure(bout, true, true); s.PolyLineTo([bout - v * 46 + cote * 24, bout - v * 34, bout - v * 46 - cote * 24], true, true); }
            dc.DrawGeometry(Couleur(g), new Pen(Brushes.Black, 2), f);
            Badge(dc, bout - v * 66, numero.ToString(), Couleur(g), 22);
        }

        var lignes = new List<(FormattedText T, Brush? Pastille, string Numero, double Avant)>();
        void L(string t, double taille, Brush c, Brush? pastille = null, string numero = "", double avant = 0) { var f = Trait.Texte(t, taille, c); f.MaxTextWidth = 330; lignes.Add((f, pastille, numero, avant)); }
        var maintenant = reste.Where(r => r.G.Niveau == 0).ToArray();
        if (maintenant.Length > 0) L("À faire maintenant", 19, Trait.Or);
        foreach (var (g, n) in maintenant.Take(6)) L($"{(g.Retirer ? "Retirer " : "")}{g.N.Nom.Trim()}{(g.Jeu > 0 ? $", Weapon Set {g.Jeu}" : "")}", 16, Brushes.White, Couleur(g), n.ToString(), 6);
        if (maintenant.Length > 6) L($"puis {maintenant.Length - 6} autres", 14, Trait.Gris);
        var suite = reste.Where(r => r.G.Niveau > 0).Take(4).ToArray();
        if (suite.Length > 0) L(maintenant.Length == 0 ? "Aux prochains niveaux" : "Ensuite", 19, Trait.Or, avant: maintenant.Length > 0 ? 10 : 0);
        foreach (var (g, n) in suite) L($"Niveau {g.Niveau} : {g.N.Nom.Trim()}{(g.Jeu > 0 ? $", Weapon Set {g.Jeu}" : "")}", 16, Brushes.White, Couleur(g), n.ToString(), 6);
        if (reste.Length == 0) L("Tout est fait. Changez de zone, puis « Mettre à jour » dans le Compagnon.", 16, Trait.Vert);
        double haut = lignes.Sum(l => l.T.Height + l.Avant) + 22, x0 = 22, y0 = 110;
        dc.DrawRoundedRectangle(Trait.Fond, new Pen(Trait.Bronze, 1), new Rect(x0, y0, 392, haut), 4, 4);
        double yy = y0 + 10;
        foreach (var (t, pastille, numero, avant) in lignes)
        {
            yy += avant;
            if (pastille is not null) Badge(dc, new(x0 + 26, yy + 11), numero, pastille, 14);
            dc.DrawText(t, new(x0 + (pastille is null ? 14 : 46), yy));
            yy += t.Height;
        }
    }

    private static void Badge(DrawingContext dc, Point ou, string numero, Brush c, double taille)
    {
        var t = Trait.Texte(numero, taille, Brushes.Black);
        double r = Math.Max(t.Width, t.Height) / 2 + 2;
        dc.DrawEllipse(c, new Pen(Brushes.Black, 1.5), ou, r, r);
        dc.DrawText(t, new(ou.X - t.Width / 2, ou.Y - t.Height / 2));
    }
}
