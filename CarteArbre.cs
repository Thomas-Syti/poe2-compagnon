using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Compagnon;

// La carte des talents : glisser pour bouger, molette pour zoomer, survol pour lire un talent.
public sealed class CarteArbre : Grid
{
    private readonly Arbre arbre;
    private readonly Dessinateur dessin = new();
    private readonly StackPanel texte = new() { Margin = new(14, 8, 14, 10) };
    private readonly FrameworkElement bulle;
    private double zoom, posX, posY; // écran = arbre * zoom + position
    private Point? prise;
    private int survol;
    private bool cadre;

    private sealed class Dessinateur : FrameworkElement
    {
        public Action<DrawingContext>? Peindre;
        protected override void OnRender(DrawingContext dc) => Peindre?.Invoke(dc);
    }

    // Tout est réuni en quelques grandes formes : le déplacement reste fluide.
    private readonly Geometry traits, petits, grands;
    // Par Weapon Set (0 : commun) : ce qui est pris.
    private readonly (int Jeu, Geometry Traits, Geometry Petits, Geometry Grands)[] pris;
    private readonly (Geste G, int Numero)[] gestes;
    private readonly Noeud[] pistes;
    private readonly int montre; // le Weapon Set choisi ; 0 : tous
    public static readonly Brush[] Teintes = [Deco.B(236, 196, 104), Deco.B(240, 120, 84), Deco.B(96, 206, 190), Deco.B(190, 140, 250)];
    public static readonly Brush Ajout = Deco.B(110, 235, 120), Suite = Deco.B(110, 190, 255), Retrait = Deco.B(255, 72, 60);
    private static readonly Brush Fond = Deco.B(9, 8, 8), Eteint = Deco.B(58, 52, 45), Coeur = Deco.B(24, 21, 18), Lueur = Deco.B(255, 186, 72, 46), Piste = Deco.B(200, 200, 120);

    public CarteArbre(Arbre a, double hauteur, PlanBuild? plan, int jeu)
    {
        (arbre, montre) = (a, jeu);
        (Height, ClipToBounds, Background, Cursor) = (hauteur, true, Fond, Cursors.SizeAll);
        bool P(int id) => a.Pris.ContainsKey(id);
        var liens = from n in a.Carte.Values from l in n.Liens where a.Carte.ContainsKey(l.Id) select (A: n, B: a.Carte[l.Id], l.Orbite);
        traits = Lignes(liens.Where(l => !(P(l.A.Id) && P(l.B.Id))));
        IEnumerable<Noeud> Ronds(bool grand) => a.Carte.Values.Where(n => !n.Quete && (n.Notable || n.Keystone || n.Bijou) == grand);
        (petits, grands) = (Cercles(Ronds(false).Where(n => !P(n.Id))), Cercles(Ronds(true).Where(n => !P(n.Id))));
        int J(int id) => a.Pris.GetValueOrDefault(id);
        pris = [.. Enumerable.Range(0, 4).Select(k => (k, Lignes(liens.Where(l => P(l.A.Id) && P(l.B.Id) && Math.Max(J(l.A.Id), J(l.B.Id)) == k)), Cercles(Ronds(false).Where(n => P(n.Id) && J(n.Id) == k)), Cercles(Ronds(true).Where(n => P(n.Id) && J(n.Id) == k))))];
        // Le même numéro que dans la liste, sous la carte.
        gestes = [.. (plan?.Gestes ?? []).Select((g, k) => (g, k + 1))];
        pistes = [.. a.Pistes.Where(p => a.Carte.ContainsKey(p.Id)).Select(p => a.Carte[p.Id])];

        bulle = Deco.Cadre(texte, new(0), Deco.B(8, 7, 6, 240));
        (bulle.HorizontalAlignment, bulle.VerticalAlignment, bulle.Visibility, bulle.IsHitTestVisible, bulle.MaxWidth) = (HorizontalAlignment.Left, VerticalAlignment.Top, Visibility.Collapsed, false, 340);
        dessin.Peindre = Peindre;
        Children.Add(dessin);
        Children.Add(bulle);
        SizeChanged += (_, _) => { if (!cadre) Cadrer(); dessin.InvalidateVisual(); };
        MouseLeftButtonDown += (_, e) => { prise = e.GetPosition(this); CaptureMouse(); };
        MouseLeftButtonUp += (_, _) => { prise = null; ReleaseMouseCapture(); };
        MouseLeave += (_, _) => Survoler(null);
        MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (prise is { } d) { posX += p.X - d.X; posY += p.Y - d.Y; prise = p; dessin.InvalidateVisual(); Survoler(null); }
            else Survoler(p);
        };
        PreviewMouseWheel += (_, e) =>
        {
            var p = e.GetPosition(this);
            double z = Math.Clamp(zoom * Math.Pow(1.0016, e.Delta), 0.012, 0.6), f = z / zoom;
            (posX, posY, zoom) = (p.X - (p.X - posX) * f, p.Y - (p.Y - posY) * f, z);
            dessin.InvalidateVisual();
            e.Handled = true;
        };
    }

    // Au départ : tout ce qui est pris ou conseillé tient dans le cadre.
    private void Cadrer()
    {
        var l = arbre.Pris.Keys.Where(arbre.Carte.ContainsKey).Select(i => arbre.Carte[i]).Where(n => !n.Quete).Concat(gestes.Select(g => g.G.N)).ToArray();
        if (l.Length == 0 || ActualWidth < 10) return;
        cadre = true;
        double x0 = l.Min(n => n.X), x1 = l.Max(n => n.X), y0 = l.Min(n => n.Y), y1 = l.Max(n => n.Y);
        zoom = Math.Min(ActualWidth / (x1 - x0 + 900), ActualHeight / (y1 - y0 + 900));
        (posX, posY) = (ActualWidth / 2 - (x0 + x1) / 2 * zoom, ActualHeight / 2 - (y0 + y1) / 2 * zoom);
    }

    public void Montrer(int id)
    {
        if (!arbre.Carte.TryGetValue(id, out var n)) return;
        zoom = Math.Max(zoom, 0.14);
        (posX, posY) = (ActualWidth / 2 - n.X * zoom, ActualHeight / 2 - n.Y * zoom);
        dessin.InvalidateVisual();
        Survoler(new(ActualWidth / 2, ActualHeight / 2));
    }

    private void Survoler(Point? p)
    {
        Noeud? n = null;
        if (p is { } q)
        {
            double x = (q.X - posX) / zoom, y = (q.Y - posY) / zoom, portee = Math.Max(70, 9 / zoom);
            n = arbre.Carte.Values.Where(m => !m.Quete && Math.Abs(m.X - x) < portee && Math.Abs(m.Y - y) < portee).MinBy(m => (m.X - x) * (m.X - x) + (m.Y - y) * (m.Y - y));
        }
        if ((n?.Id ?? 0) == survol) return;
        survol = n?.Id ?? 0;
        bulle.Visibility = n is null ? Visibility.Collapsed : Visibility.Visible;
        if (n is null) return;
        texte.Children.Clear();
        texte.Children.Add(Deco.Capitales(n.Nom, 17, n.Keystone ? Deco.Unique : n.Notable ? Deco.OrVif : Deco.Texte));
        foreach (var l in n.Lignes) texte.Children.Add(Deco.T(l, 13.5, Deco.Bleu));
        texte.Children.Add(Deco.T(arbre.Pris.TryGetValue(n.Id, out int jeu) ? jeu > 0 ? $"Pris, Weapon Set {jeu}" : "Pris" : "Pas pris", 12.5, Deco.Doux));
        foreach (var (g, k) in gestes.Where(g => g.G.N.Id == n.Id))
            texte.Children.Add(Deco.T($"{k}. {(g.Retirer ? "À retirer" : g.Niveau == 0 ? "À prendre maintenant" : $"À prendre au niveau {g.Niveau}")}{(g.Jeu > 0 ? $", Weapon Set {g.Jeu}" : "")}{(g.Attribut is { } t ? $", choisir {t}" : "")}", 13.5, g.Retirer ? Retrait : g.Niveau == 0 ? Ajout : Suite));
        bulle.Measure(new(340, 600));
        double ex = n.X * zoom + posX + 16, ey = n.Y * zoom + posY + 12;
        if (ex + bulle.DesiredSize.Width > ActualWidth) ex -= bulle.DesiredSize.Width + 32;
        if (ey + bulle.DesiredSize.Height > ActualHeight) ey -= bulle.DesiredSize.Height + 24;
        bulle.Margin = new(Math.Max(0, ex), Math.Max(0, ey), 0, 0);
    }

    private void Peindre(DrawingContext dc)
    {
        if (zoom == 0) return;
        dc.DrawRectangle(Fond, null, new Rect(0, 0, ActualWidth, ActualHeight));
        dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, posX, posY));
        double u = 1 / zoom; // un point d'écran
        Pen Trait(Brush c, double t, double mini) => new(c, Math.Max(t, mini * u));
        dc.DrawGeometry(null, Trait(Eteint, 9, 0.7), traits);
        dc.DrawGeometry(Coeur, Trait(Eteint, 9, 0.7), petits);
        dc.DrawGeometry(Coeur, Trait(Deco.Bronze, 12, 1), grands);
        foreach (var (jeu, t, p, g) in pris)
        {
            bool vif = montre == 0 || jeu == 0 || jeu == montre;
            if (!vif) dc.PushOpacity(0.22);
            dc.DrawGeometry(null, Trait(Lueur, 60, 7), t);
            dc.DrawGeometry(null, Trait(Teintes[jeu], 16, 2), t);
            dc.DrawGeometry(Teintes[jeu], Trait(Deco.BronzeSombre, 8, 0.8), p);
            dc.DrawGeometry(Teintes[jeu], Trait(Deco.OrVif, 14, 1.5), g);
            if (!vif) dc.Pop();
        }
        foreach (var n in pistes) dc.DrawEllipse(null, Trait(Piste, 10, 1.6), new(n.X, n.Y), Rayon(n) + 6 * u, Rayon(n) + 6 * u);
        foreach (var (g, _) in gestes.Where(Visible))
        {
            double r = Rayon(g.N) + 5 * u;
            var c = g.Retirer ? Retrait : g.Niveau == 0 ? Ajout : Suite;
            var ou = new Point(g.N.X, g.N.Y);
            dc.DrawEllipse(null, Trait(c, 14, 2.6), ou, r, r);
            if (!g.Retirer) continue;
            var x = Trait(c, 14, 3);
            double k = r * 0.7;
            dc.DrawLine(x, new(ou.X - k, ou.Y - k), new(ou.X + k, ou.Y + k));
            dc.DrawLine(x, new(ou.X - k, ou.Y + k), new(ou.X + k, ou.Y - k));
        }
        dc.Pop();
        // Les numéros, à taille fixe. Deux qui se touchent : le premier geste reste lisible.
        var places = new List<Rect>();
        foreach (var (g, numero) in gestes.Where(Visible))
        {
            var t = new FormattedText(numero.ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 12.5, Brushes.Black, 1);
            double r = (Rayon(g.N) + 5 * u) * zoom, d = Math.Max(t.Width, t.Height) / 2 + 2;
            Rect? libre = new[] { (0.75, -0.75), (-0.75, -0.75), (0.75, 0.75), (-0.75, 0.75), (1.6, 0), (-1.6, 0) }
                .Select(k => new Rect(g.N.X * zoom + posX + k.Item1 * (r + 5) - d, g.N.Y * zoom + posY + k.Item2 * (r + 5) - d, 2 * d, 2 * d)).Where(q => !places.Any(q.IntersectsWith)).Select(q => (Rect?)q).FirstOrDefault();
            if (libre is not { } b) continue;
            places.Add(b);
            var c = new Point(b.X + d, b.Y + d);
            dc.DrawEllipse(g.Retirer ? Retrait : g.Niveau == 0 ? Ajout : Suite, null, c, d, d);
            dc.DrawText(t, new(c.X - t.Width / 2, c.Y - t.Height / 2));
        }
    }

    private bool Visible((Geste G, int Numero) g) => montre == 0 || g.G.Jeu == 0 || g.G.Jeu == montre;

    private static double Rayon(Noeud n) => n.Keystone ? 78 : n.Notable || n.Bijou ? 54 : 32;

    private static Geometry Cercles(IEnumerable<Noeud> l)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var s = g.Open())
            foreach (var n in l)
            {
                double r = Rayon(n);
                s.BeginFigure(new(n.X - r, n.Y), true, true);
                s.ArcTo(new(n.X + r, n.Y), new(r, r), 0, false, SweepDirection.Clockwise, true, false);
                s.ArcTo(new(n.X - r, n.Y), new(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
        g.Freeze();
        return g;
    }

    private Geometry Lignes(IEnumerable<(Noeud A, Noeud B, int Orbite)> l)
    {
        var g = new StreamGeometry();
        using (var s = g.Open())
            foreach (var (a, b, orbite) in l)
            {
                double dx = b.X - a.X, dy = b.Y - a.Y, d = Math.Sqrt(dx * dx + dy * dy), r = 0, cx = 0, cy = 0;
                if (d is < 1 or > 5000) continue;
                if (orbite != 0 && Math.Abs(orbite) < arbre.Rayons.Length && d < 2 * arbre.Rayons[Math.Abs(orbite)])
                {
                    r = arbre.Rayons[Math.Abs(orbite)];
                    double h = Math.Sqrt(r * r - d * d / 4) * Math.Sign(orbite);
                    (cx, cy) = (a.X + dx / 2 + h * dy / d, a.Y + dy / 2 - h * dx / d);
                }
                else if (orbite == 0 && a.Groupe == b.Groupe && a.Orbite == b.Orbite && a.Orbite > 0) (r, cx, cy) = (arbre.Rayons[a.Orbite], a.CentreX, a.CentreY);
                s.BeginFigure(new(a.X, a.Y), false, false);
                if (r == 0) s.LineTo(new(b.X, b.Y), true, false);
                else s.ArcTo(new(b.X, b.Y), new(r, r), 0, false, (a.X - cx) * (b.Y - cy) - (a.Y - cy) * (b.X - cx) > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
            }
        g.Freeze();
        return g;
    }
}
