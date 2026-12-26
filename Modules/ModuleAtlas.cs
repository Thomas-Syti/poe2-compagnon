using System.Windows;
using System.Windows.Media;
using Poe2Pricer.Core;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;

namespace Compagnon.Modules;

// Arbre d'Atlas ouvert : l'ordre des points à prendre, posé sur l'arbre du jeu.
public sealed class ModuleAtlas(Services s) : Module(s)
{
    public override string Cle => "atlas";
    public override string Nom => "Ordre des points d'Atlas";
    public override string Aide => "Sur chaque arbre d'Atlas : les prochains points à prendre, numérotés dans l'ordre.";

    // La place de l'arbre au dernier repère ; le suivi donne de combien il a défilé depuis.
    private Reperage? place;
    private bool ancre; // la place est sûre : on peut dessiner
    private readonly Suivi suivi = new();
    private readonly HashSet<int> pris = [], vus = [];
    private readonly Dictionary<int, (bool Oui, int Fois)> avis = [];
    private Task<(Reperage? Place, Dictionary<int, bool> Etats)>? lecture;
    private double lectureA, dessineA;
    private DateTime mouvement, derniere, verifie, perdu;
    private int vides, calmes; // calmes : lectures faites depuis que l'arbre ne bouge plus
    private string signature = "";
    private Drawing? arbre, fiche;
    private PasAtlas[] prochains = [];
    private readonly TitreFenetre titre = new("titre-atlas.png");

    public override void Liberer() { Fermer(); titre.Dispose(); suivi.Dispose(); }
    public override void Relire() { pris.Clear(); place = null; Cacher(); }

    private int Fermer()
    {
        Cacher();
        S.Affichage.RetirerBouton(Cle);
        (place, ancre, vides, lecture) = (null, false, 0, null);
        avis.Clear();
        if (Jeu.Seul == Cle) Jeu.Seul = null;
        return 200;
    }

    private void Cacher() { if (signature != "") { Effacer(); signature = ""; } }

    public override Task<int> TourAsync(Jeu jeu) => Task.FromResult(Tour(jeu));

    private int Tour(Jeu jeu)
    {
        if (!jeu.Devant) return Fermer();
        var ici = DateTime.UtcNow;
        if (ici - verifie > TimeSpan.FromMilliseconds(200))
        {
            verifie = ici;
            if (!Ouvert(jeu)) return Fermer();
        }
        else if (place is null && lecture is null) return 100;
        if (!S.Reglages.Montre(Cle))
        {
            // Éteint : seul le bouton reste.
            Cacher();
            using var bouton = jeu.Image(new Box(0, 0, 8, 8));
            if (bouton is not null) PoserBouton(bouton, 1660, 16, "Conseils");
            return 150;
        }

        // Arbre immobile : un simple coup d'œil, dix fois par seconde. La carte graphique est au jeu.
        using var bande = jeu.Image(Suivi.Bande);
        if (bande is null) return Fermer();
        double avant = suivi.Decalage;
        bool suit = suivi.Avancer(bande.Image);
        if (suit) { perdu = default; if (Math.Abs(suivi.Decalage - avant) > 0.7) (mouvement, calmes) = (ici, 0); }
        else if (perdu == default) (perdu, calmes) = (ici, 0);
        bool immobile = ici - mouvement > TimeSpan.FromMilliseconds(140);
        PoserBouton(bande, 1660, 16, "Conseils");

        if (lecture is { IsCompleted: true } finie)
        {
            lecture = null;
            derniere = ici;
            if (finie.IsFaulted) Journal.Noter("atlas : " + finie.Exception!.InnerException);
            Recevoir(finie.IsCompletedSuccessfully ? finie.Result : (null, []), immobile && suit && Math.Abs(suivi.Decalage - lectureA) < 1);
        }
        bool survole = ancre && place is { } la && immobile && Survole(la with { Y = la.Y + suivi.Decalage }, jeu);
        // Souris sur un point : le jeu montre son infobulle. On s'efface pour la laisser lire, et rien
        // n'est lu dessous.
        if (survole) { Cacher(); return 40; }
        if (!suit && ici - perdu > TimeSpan.FromMilliseconds(80)) Cacher(); // rien plutôt qu'au mauvais endroit
        if (lecture is null && (!suit || !ancre || immobile && ici - derniere > TimeSpan.FromMilliseconds(calmes < 5 ? 500 : 2500)))
        {
            var vue = jeu.Image();
            if (vue is null) return Fermer();
            if (!suit || !ancre) { suivi.Poser(vue.Image); ancre = false; perdu = default; }
            lectureA = suivi.Decalage;
            lecture = Task.Run(() =>
            {
                using (vue)
                {
                    var r = Reperage.Chercher(vue.Image, Atlas.Donnees.Arbres, true);
                    return (r, r?.Etats(vue.Image) ?? []);
                }
            });
        }
        if (ancre && suit) Montrer(bande);
        return immobile ? 90 : 25;
    }

    // Un regard sur l'arbre entier vient de finir : il recale la place, et dit quels points sont pris.
    private void Recevoir((Reperage? Place, Dictionary<int, bool> Etats) vu, bool sur)
    {
        if (vu.Place is not { } r)
        {
            // Une grande infobulle peut cacher l'arbre : on garde la place tant que le suivi tient.
            if (++vides > 20) { vides = 0; ancre = false; }
            return;
        }
        vides = 0;
        r = r with { Y = r.Y - lectureA };
        if (place?.Arbre.Cle != r.Arbre.Cle)
        {
            Journal.Noter($"atlas : {r.Arbre.Nom}, {r.Accord} points sur {r.Visibles} repérés, zoom {r.Echelle:0.000}");
            avis.Clear();
            pris.Clear();
        }
        if (pris.Count == 0)
        {
            pris.UnionWith(Atlas.Pris(r.Arbre.Cle));
            vus.Clear();
            vus.UnionWith(Atlas.Vus(r.Arbre.Cle));
        }
        // Un écart d'un pixel ne vaut pas un tremblement.
        if (!ancre || place is null || !place.Proche(r) || Math.Abs(place.Y - r.Y) > 1.5) place = r;
        ancre = true;
        Jeu.Seul = Cle;
        if (!sur) return;
        calmes++;
        // Un point pris le reste, sauf anneau éteint vu quatre fois de suite, l'arbre immobile.
        bool change = false;
        foreach (var (id, oui) in vu.Etats)
        {
            var a = avis.GetValueOrDefault(id);
            avis[id] = a = a.Oui == oui ? (oui, a.Fois + 1) : (oui, 1);
            if (a.Fois < (oui ? 2 : 4) || vus.Contains(id) && pris.Contains(id) == oui) continue;
            vus.Add(id);
            if (oui) pris.Add(id); else pris.Remove(id);
            change = true;
            calmes = 0;
            Journal.Noter($"atlas : {r.Arbre.Noeuds.First(n => n.Id == id).Nom} {(oui ? "pris" : "pas pris")}");
        }
        if (!change) return;
        pris.UnionWith(r.Completer([.. pris]));
        Atlas.Noter(r.Arbre.Cle, pris);
        Atlas.Noter(r.Arbre.Cle + " vus", vus);
    }

    private void Montrer(GameCapture.Frame vue)
    {
        var plan = Atlas.Plan(place!.Arbre.Cle, S.Reglages);
        string s = $"{plan.Cle}{place.X:0.0}|{place.Y:0.0}|{place.Echelle:0.0000}|{string.Join(',', pris.Order())}|{vus.Count}";
        double dy = suivi.Decalage;
        if (s == signature && Math.Abs(dy - dessineA) < 0.5) return;
        var (l, h) = (vue.Image.Width, vue.Image.Height);
        if (s != signature)
        {
            // L'arbre et la fiche sont dessinés une fois ; ensuite, défiler ne fait que glisser le dessin.
            prochains = Atlas.Pas(plan, pris);
            (arbre, fiche) = Preparer(place, plan, prochains, l, h, Atlas.Inconnus(plan, pris, vus));
        }
        (signature, dessineA) = (s, dy);
        var (a, f, p, pas) = (arbre!, fiche!, place, prochains);
        Dessiner(vue, dc => Poser(dc, a, f, p, pas, dy, l, h));
    }

    public static (Drawing Arbre, Drawing Fiche) Preparer(Reperage r, PlanAtlas plan, PasAtlas[] pas, int largeur, int hauteur, int inconnus)
    {
        Drawing D(Action<DrawingContext> quoi) { var g = new DrawingGroup(); using (var dc = g.Open()) quoi(dc); g.Freeze(); return g; }
        return (D(dc => PeindreArbre(dc, r, pas)), D(dc => PeindreFiche(dc, r, plan, pas, largeur, hauteur, inconnus)));
    }

    // dy : de combien l'arbre a défilé depuis que le dessin a été préparé.
    public static void Poser(DrawingContext dc, Drawing arbre, Drawing fiche, Reperage r, PasAtlas[] pas, double dy, int largeur, int hauteur)
    {
        const double haut = 72, bas = 1392;
        dc.PushClip(new RectangleGeometry(new Rect(0, haut, largeur, bas - haut)));
        dc.PushTransform(new TranslateTransform(0, dy));
        dc.DrawDrawing(arbre);
        dc.Pop();
        dc.Pop();
        // Un des trois prochains est hors de l'écran : une flèche dit de quel côté défiler.
        int dessus = 0, dessous = 0;
        foreach (var p in pas.Where(p => p.Numero <= 3 && !p.Boss))
        {
            var (x, y0) = r.Ecran(p.But);
            double y = y0 + dy;
            if (y > haut + 20 && y < bas - 40) continue;
            bool monte = y <= haut + 20;
            var t = Trait.Texte($"{(monte ? "▲" : "▼")}  {p.Numero}  {p.But.Nom}", 18, Trait.Vert);
            Trait.Plaque(dc, t, Math.Clamp(x - t.Width / 2, 830, 1730 - t.Width), monte ? haut + 14 + 34 * dessus++ : bas - 52 - 34 * dessous++, 8, Trait.Vert);
        }
        dc.DrawDrawing(fiche);
    }

    // Le titre de la fenêtre, ou la flèche du choix de l'arbre si le titre change d'une page à l'autre.
    private bool Ouvert(Jeu jeu)
    {
        if (titre.Ouverte(jeu)) return true;
        using var bord = jeu.Image(new Box(2438, 370, 22, 520));
        return bord is not null && Reperage.Onglet(bord.Image) is not null;
    }

    private static bool Survole(Reperage r, Jeu jeu) => jeu.Souris() is { } s && r.Arbre.Noeuds.Any(n =>
    {
        var (x, y) = r.Ecran(n);
        double rayon = Reperage.Rayon(n) * r.Echelle + 6;
        return (x - s.X) * (x - s.X) + (y - s.Y) * (y - s.Y) < rayon * rayon;
    });

    public static void Peindre(DrawingContext dc, Reperage r, PlanAtlas plan, PasAtlas[] pas, int largeur, int hauteur, int inconnus = 0)
    {
        var (a, f) = Preparer(r, plan, pas, largeur, hauteur, inconnus);
        Poser(dc, a, f, r, pas, 0, largeur, hauteur);
    }

    private static Brush C(PasAtlas p) => p.Boss ? Trait.Mauve : p.Numero <= 3 ? Trait.Vert : p.Numero <= 8 ? Trait.Jaune : Trait.Gris;

    // Tout l'arbre, même ce qui dépasse de l'écran : le défilement l'y amènera.
    private static void PeindreArbre(DrawingContext dc, Reperage r, PasAtlas[] suite)
    {
        // Les trois premiers en vert, les cinq suivants en jaune, le reste discret.
        Point E(PointAtlas n) { var (x, y) = r.Ecran(n); return new(x, y); }
        foreach (var p in suite.Reverse())
        {
            var c = C(p);
            bool pres = p.Numero <= 8 && !p.Boss;
            if (p.Numero <= 3 && !p.Boss)
            {
                var chemin = p.Chemin.Select(n => n.Id).Append(p.Depuis).ToHashSet();
                for (int i = 0; i < r.Arbre.Liens.Length; i++)
                {
                    var l = r.Arbre.Liens[i];
                    if (!chemin.Contains(l[0]) || !chemin.Contains(l[1])) continue;
                    var t0 = r.Trace(i, 24);
                    if (t0.Length == 0) continue;
                    var trait = new StreamGeometry();
                    using (var s = trait.Open()) { s.BeginFigure(new(t0[0].X, t0[0].Y), false, false); s.PolyLineTo([.. t0.Skip(1).Select(q => new Point(q.X, q.Y))], true, true); }
                    dc.DrawGeometry(null, new Pen(c, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, trait);
                }
                foreach (var n in p.Chemin.SkipLast(1)) dc.DrawEllipse(null, new Pen(c, 3), E(n), Reperage.Rayon(n) * r.Echelle + 4, Reperage.Rayon(n) * r.Echelle + 4);
            }
            var o = E(p.But);
            double R = Reperage.Rayon(p.But) * r.Echelle + 5;
            if (pres) dc.DrawEllipse(null, new Pen(c, p.Numero <= 3 ? 4 : 2.5), o, R, R);
            if (p.Numero == 1 && !p.Boss)
            {
                // Le prochain à prendre se voit de loin : double rond et étiquette.
                dc.DrawEllipse(null, new Pen(Brushes.White, 3), o, R + 6, R + 6);
                var ici = Trait.Texte("À PRENDRE : " + p.But.Nom, 19, Trait.Vert);
                Trait.Plaque(dc, ici, o.X - ici.Width / 2 - 8, o.Y + R + 14, 8, Trait.Vert);
            }
            var t = Trait.Texte(p.Numero.ToString(), p.Numero <= 3 && !p.Boss ? 22 : pres ? 18 : 14, pres ? Brushes.Black : c);
            double d = Math.Max(t.Width, t.Height) / 2 + 3;
            var badge = new Point(o.X + R * 0.72, o.Y - R * 0.72);
            dc.DrawEllipse(pres ? c : Trait.Fond, pres ? null : new Pen(c, 1.2), badge, d, d);
            dc.DrawText(t, new(badge.X - t.Width / 2, badge.Y - t.Height / 2));
        }

    }

    private static void PeindreFiche(DrawingContext dc, Reperage r, PlanAtlas plan, PasAtlas[] suite, int largeur, int hauteur, int inconnus)
    {
        // Le panneau : à droite de l'arbre s'il reste de la place, sinon contre le bord.
        var lignes = new List<(FormattedText T, double X, double Haut)>();
        void L(string texte, double taille, Brush c, double x = 0, double avant = 0) { var f = Trait.Texte(texte, taille, c); f.MaxTextWidth = 400 - x; lignes.Add((f, x, avant)); }
        L($"{r.Arbre.Nom} : {plan.Nom}", 22, Trait.Or);
        if (suite.Length == 0 && inconnus == 0) L("Tout est pris.", 18, Trait.Vert, 0, 6);
        foreach (var p in suite.Take(6))
        {
            L($"{p.Numero}   {p.But.Nom}{(p.Points > 1 ? $"   {p.Points} points" : "")}", 18, C(p), 0, 9);
            L(p.But.Texte, 15, Brushes.White, 24);
            if (p.Choix is { } x) L("Choisir : " + x, 15, Trait.Jaune, 24);
            if (p.Boss) L("Après le boss de ce contenu", 15, Trait.Mauve, 24);
        }
        if (inconnus > 0) L($"{inconnus} points pas encore vus : faites défiler l'arbre une fois", 15, Trait.Bleu, 0, 9);
        if (suite.Length > 6) L($"puis {suite.Length - 6} autres, numérotés sur l'arbre", 15, Trait.Gris, 0, 9);
        double h = lignes.Sum(l => l.T.Height + l.Haut) + 24, droite = r.Arbre.Noeuds.Max(n => r.Ecran(n).X) + 60;
        double px = Math.Clamp(droite, 20, largeur - 580), py = (hauteur - h) / 2;
        if (px > largeur - 500) py = Math.Clamp(py, 590, Math.Max(590, hauteur - h - 20)); // sous les compteurs du jeu
        dc.DrawRoundedRectangle(Trait.Fond, new Pen(Trait.Gris, 1), new Rect(px, py, 428, h), 6, 6);
        double y = py + 12;
        foreach (var (t, x, avant) in lignes) { y += avant; dc.DrawText(t, new(px + 14 + x, y)); y += t.Height; }
    }
}
