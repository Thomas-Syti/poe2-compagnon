using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Compagnon;

// L'habillage du programme : pierre sombre, bronze et or. Tout est dessiné ici, aucune image du jeu.
public static class Deco
{
    public static readonly FontFamily Police = new("Palatino Linotype, Constantia, Georgia");
    public static readonly Brush Or = B(214, 178, 106), OrVif = B(250, 222, 150), Bronze = B(122, 92, 52), BronzeSombre = B(66, 50, 30), Texte = B(226, 216, 196), Doux = B(188, 176, 152),
        Vert = B(120, 214, 120), Rouge = B(235, 96, 78), Ambre = B(245, 176, 66), Bleu = B(136, 136, 255), Encre = B(14, 11, 8),
        Rare = B(255, 240, 120), Unique = B(224, 118, 50), Magique = B(136, 136, 255);

    public static Brush B(byte r, byte g, byte b, byte a = 255) => Trait.B(r, g, b, a);
    private static Brush Degrade(Color haut, Color bas) { var d = new LinearGradientBrush(haut, bas, 90); d.Freeze(); return d; }
    private static Color C(byte r, byte g, byte b, byte a = 255) => Color.FromArgb(a, r, g, b);

    public static readonly Brush FondCarte = Degrade(C(30, 25, 20, 235), C(17, 14, 11, 235));
    public static readonly Brush FondBouton = Degrade(C(74, 52, 30), C(38, 26, 16)), FondBoutonVif = Degrade(C(108, 76, 42), C(58, 40, 24));
    public static readonly Brush Plaque = PlaqueDoree();

    private static Brush PlaqueDoree()
    {
        var d = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
        foreach (var (o, c) in new[] { (0.0, C(92, 66, 32)), (0.18, C(176, 138, 74)), (0.5, C(238, 212, 146)), (0.82, C(176, 138, 74)), (1.0, C(92, 66, 32)) }) d.GradientStops.Add(new(c, o));
        d.Freeze();
        return d;
    }

    // Fond de pierre : grain léger et vignette.
    public static readonly Brush Pierre = CreerPierre();
    private static Brush CreerPierre()
    {
        const int n = 220;
        var alea = new Random(7);
        var bruit = new double[n, n];
        for (int k = 1; k <= 32; k *= 2)
        {
            int m = Math.Max(2, n / k);
            var g = new double[m, m];
            for (int y = 0; y < m; y++) for (int x = 0; x < m; x++) g[y, x] = alea.NextDouble();
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double u = (double)x / n * m, v = (double)y / n * m;
                    int a = (int)u, b = (int)v;
                    double fx = u - a, fy = v - b;
                    bruit[y, x] += ((g[b % m, a % m] * (1 - fx) + g[b % m, (a + 1) % m] * fx) * (1 - fy) + (g[(b + 1) % m, a % m] * (1 - fx) + g[(b + 1) % m, (a + 1) % m] * fx) * fy - 0.5) / 6;
                }
        }
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double t = 1 + bruit[y, x] * 1.5;
                int i = (y * n + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)Math.Clamp(15 * t, 0, 255), (byte)Math.Clamp(19 * t, 0, 255), (byte)Math.Clamp(23 * t, 0, 255), 255);
            }
        var image = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
        image.Freeze();
        var p = new ImageBrush(image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new(0, 0, n, n) };
        p.Freeze();
        return p;
    }

    public static readonly Brush Vignette = CreerVignette();
    private static Brush CreerVignette()
    {
        var r = new RadialGradientBrush { RadiusX = 0.8, RadiusY = 0.9, Center = new(0.5, 0.35), GradientOrigin = new(0.5, 0.35) };
        r.GradientStops.Add(new(C(120, 78, 34, 34), 0));
        r.GradientStops.Add(new(C(0, 0, 0, 0), 0.5));
        r.GradientStops.Add(new(C(0, 0, 0, 190), 1));
        r.Freeze();
        return r;
    }

    // ---- Texte ----

    public static TextBlock T(string t, double taille = 15, Brush? c = null, bool gras = false) => new()
    {
        Text = t, FontSize = Math.Max(14, taille), LineHeight = double.NaN, FontFamily = Police, Foreground = c ?? Texte, FontWeight = gras ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Capitales(string t, double taille, Brush? c = null, bool gras = false)
    {
        var b = T("", taille, c ?? Or, gras);
        // Les chiffres en petites capitales sont minuscules et tombent sous la ligne : écrits normalement, à la hauteur des lettres.
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(t, @"[\d.,]*\d[\d.,]*|\D+|."))
        {
            var r = new Run(m.Value);
            if (char.IsDigit(m.Value[0])) { r.FontSize = Math.Max(12, taille * 0.86); Typography.SetNumeralStyle(r, FontNumeralStyle.Lining); }
            else Typography.SetCapitals(r, FontCapitals.SmallCaps);
            b.Inlines.Add(r);
        }
        return b;
    }

    public static UIElement TitrePage(string t, string? sous = null)
    {
        var p = new StackPanel { Margin = new(0, 0, 0, 14) };
        p.Children.Add(Capitales(t, 32, OrVif));
        if (sous is not null) p.Children.Add(T(sous, 14, Doux));
        p.Children.Add(Filet(new(0, 8, 0, 0)));
        return p;
    }

    // Filet doré qui s'efface sur les côtés, avec un losange au milieu.
    public static UIElement Filet(Thickness marge, double largeur = double.NaN)
    {
        Brush L(bool droite) { var d = new LinearGradientBrush(droite ? C(180, 140, 76) : C(180, 140, 76, 0), droite ? C(180, 140, 76, 0) : C(180, 140, 76), 0); d.Freeze(); return d; }
        var g = new Grid { Margin = marge, Width = largeur, Height = 9 };
        g.ColumnDefinitions.Add(new());
        g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new());
        void Ajouter(UIElement e, int c) { Grid.SetColumn(e, c); g.Children.Add(e); }
        Ajouter(new Rectangle { Height = 1, Fill = L(false) }, 0);
        Ajouter(Losange(8, Or), 1);
        Ajouter(new Rectangle { Height = 1, Fill = L(true) }, 2);
        return g;
    }

    public static FrameworkElement Losange(double t, Brush c) => new Polygon { Points = [new(t / 2, 0), new(t, t / 2), new(t / 2, t), new(0, t / 2)], Fill = c, Margin = new(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };

    // ---- Cadres ----

    // Double trait et coins ouvragés, dessinés à la taille du contenu.
    private sealed class Ornement : FrameworkElement
    {
        public Brush Couleur = Bronze;
        public bool Grand;
        protected override void OnRender(DrawingContext dc)
        {
            double l = ActualWidth, h = ActualHeight;
            if (l < 20 || h < 20) return;
            var p = new Pen(Couleur, 1);
            dc.DrawRectangle(null, p, new Rect(0.5, 0.5, l - 1, h - 1));
            dc.DrawRectangle(null, new Pen(BronzeSombre, 1), new Rect(3.5, 3.5, l - 7, h - 7));
            double c = Grand ? 22 : 11;
            foreach (var (x, y, sx, sy) in new[] { (0.0, 0.0, 1, 1), (l, 0.0, -1, 1), (0.0, h, 1, -1), (l, h, -1, -1) })
            {
                var trait = new Pen(Or, Grand ? 2 : 1.4);
                dc.DrawLine(trait, new(x + sx * 1, y + sy * c), new(x + sx * c, y + sy * 1));
                dc.DrawLine(trait, new(x + sx * 1, y + sy * 1), new(x + sx * c * 1.6, y + sy * 1));
                dc.DrawLine(trait, new(x + sx * 1, y + sy * 1), new(x + sx * 1, y + sy * c * 1.6));
                var g = new StreamGeometry();
                using (var s = g.Open())
                {
                    double r = Grand ? 5 : 2.6, cx = x + sx * c * 0.42, cy = y + sy * c * 0.42;
                    s.BeginFigure(new(cx, cy - r), true, true);
                    s.PolyLineTo([new(cx + r, cy), new(cx, cy + r), new(cx - r, cy)], false, false);
                }
                dc.DrawGeometry(OrVif, null, g);
            }
        }
    }

    public static Grid Cadre(UIElement contenu, Thickness marge, Brush? fond = null, Brush? bord = null, bool grand = false)
    {
        var dedans = new Border { Padding = marge, Background = fond, Child = contenu };
        return new Grid { Children = { dedans, new Ornement { Couleur = bord ?? Bronze, Grand = grand, IsHitTestVisible = false } } };
    }

    public static FrameworkElement Carte(string titre, params UIElement[] contenu)
    {
        var p = new StackPanel();
        if (titre != "")
        {
            var t = Capitales(titre, 17, Or);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            p.Children.Add(t);
            p.Children.Add(Filet(new(0, 2, 0, 6), 260));
        }
        foreach (var c in contenu) p.Children.Add(c);
        var g = Cadre(p, new(18, 10, 18, 14), FondCarte);
        g.Margin = new(0, 0, 0, 14);
        return g;
    }

    // Comme une infobulle du jeu : barre de titre à la couleur de la rareté, texte centré.
    public static FrameworkElement CarteObjet(string place, string nom, string rarete, IEnumerable<string> lignes, double largeur = 330)
    {
        var (c, sombre) = rarete.ToUpperInvariant() switch
        {
            "UNIQUE" => (Unique, C(66, 30, 12)), "RARE" => (Rare, C(62, 54, 20)), "MAGIC" => (Magique, C(30, 30, 72)), _ => (Texte, C(48, 44, 38)),
        };
        var noms = nom.Split(", ", 2);
        var tete = new StackPanel { Margin = new(8, 5, 8, 6) };
        foreach (var n in noms) { var t = Capitales(n, 18, c); t.TextAlignment = TextAlignment.Center; tete.Children.Add(t); }
        var corps = new StackPanel { Margin = new(12, 8, 12, 12) };
        var p = Capitales(place, 13, Doux);
        p.HorizontalAlignment = HorizontalAlignment.Center;
        corps.Children.Add(p);
        corps.Children.Add(Filet(new(0, 1, 0, 4), 170));
        foreach (var l in lignes) { var t = T(l, 13.5, Bleu); t.TextAlignment = TextAlignment.Center; corps.Children.Add(t); }
        var barre = new LinearGradientBrush(C(12, 10, 8), sombre, 90);
        var g = Cadre(new StackPanel { Children = { new Border { Background = barre, BorderBrush = c, BorderThickness = new(0, 0, 0, 1), Child = tete }, corps } }, new(4), B(8, 7, 6, 225), Bronze);
        (g.Width, g.Margin, g.VerticalAlignment) = (largeur, new(0, 0, 14, 14), VerticalAlignment.Top);
        return g;
    }

    // ---- Commandes ----

    public static FrameworkElement Bouton(string nom, Action action, bool petit = false)
    {
        var t = Capitales(nom, petit ? 14 : 16, OrVif);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        var fond = new Border { Background = FondBouton, Padding = petit ? new(12, 3, 12, 5) : new(20, 6, 20, 8), Child = t };
        var g = new Grid { Children = { fond, new Ornement { IsHitTestVisible = false } }, Margin = new(0, 8, 10, 4), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand };
        g.MouseEnter += (_, _) => { fond.Background = FondBoutonVif; t.Foreground = Brushes.White; };
        g.MouseLeave += (_, _) => { fond.Background = FondBouton; t.Foreground = OrVif; };
        g.MouseLeftButtonUp += (_, _) => action();
        return g;
    }

    public static FrameworkElement Case(string nom, string aide, bool coche, Action<bool> change)
    {
        var marque = new Polygon { Points = [new(7, 1), new(13, 7), new(7, 13), new(1, 7)], Fill = OrVif, Stroke = Ambre, StrokeThickness = 1, Visibility = coche ? Visibility.Visible : Visibility.Hidden };
        var boite = new Border { Width = 22, Height = 22, Background = Encre, BorderBrush = Bronze, BorderThickness = new(1.5), Child = new Viewbox { Margin = new(2), Child = marque }, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 2, 10, 0) };
        var textes = new StackPanel { Children = { T(nom, 15) } };
        if (aide != "") textes.Children.Add(T(aide, 12.5, Doux));
        DockPanel.SetDock(boite, Dock.Left);
        var d = new DockPanel { Margin = new(0, 6, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand, Children = { boite, textes } };
        d.MouseLeftButtonUp += (_, _) =>
        {
            coche = !coche;
            marque.Visibility = coche ? Visibility.Visible : Visibility.Hidden;
            change(coche);
        };
        d.MouseEnter += (_, _) => boite.BorderBrush = OrVif;
        d.MouseLeave += (_, _) => boite.BorderBrush = Bronze;
        return d;
    }

    // Choix en ligne : un seul allumé.
    // Un interrupteur : la bille à droite, vert : allumé.
    public static Border Pastille(bool oui)
    {
        var c = oui ? Trait.Vert : Trait.Gris;
        return new() { Width = 40, Height = 21, CornerRadius = new(10.5), BorderThickness = new(1.5), BorderBrush = c, Background = Trait.B(0, 0, 0, 90), VerticalAlignment = VerticalAlignment.Center,
            Child = new Border { Width = 14, Height = 14, CornerRadius = new(7), Margin = new(2, 0, 2, 0), Background = c, HorizontalAlignment = oui ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center } };
    }

    public static FrameworkElement Choix(string[] noms, string actuel, Action<string> change)
    {
        var w = new WrapPanel { Margin = new(0, 6, 0, 0) };
        foreach (var n in noms)
        {
            var t = Capitales(n, 15, n == actuel ? Brushes.White : Doux);
            var b = new Border { Tag = n, Padding = new(12, 3, 12, 5), Margin = new(0, 0, 6, 6), BorderThickness = new(1), BorderBrush = n == actuel ? Or : BronzeSombre, Background = n == actuel ? FondBoutonVif : Encre, Cursor = Cursors.Hand, Child = t };
            b.MouseLeftButtonUp += (_, _) =>
            {
                foreach (Border x in w.Children)
                {
                    bool ici = ReferenceEquals(x, b);
                    (x.BorderBrush, x.Background, ((TextBlock)x.Child).Foreground) = (ici ? Or : BronzeSombre, ici ? FondBoutonVif : Encre, ici ? Brushes.White : Doux);
                }
                change(n);
            };
            b.MouseEnter += (_, _) => { if (!ReferenceEquals(((TextBlock)b.Child).Foreground, Brushes.White)) b.BorderBrush = Or; };
            b.MouseLeave += (_, _) => { if (!ReferenceEquals(((TextBlock)b.Child).Foreground, Brushes.White)) b.BorderBrush = BronzeSombre; };
            w.Children.Add(b);
        }
        return w;
    }

    public static TextBox Saisie(string t, double largeur = double.NaN) => new()
    {
        Text = t, Width = largeur, FontFamily = Police, FontSize = 15, Background = Encre, Foreground = Texte, CaretBrush = OrVif, BorderBrush = Bronze, BorderThickness = new(1), Padding = new(6, 3, 6, 3),
    };

    public static FrameworkElement Champ(string nom, decimal valeur, Action<decimal> change)
    {
        var boite = Saisie(valeur.ToString("0.##"), 74);
        boite.TextAlignment = TextAlignment.Right;
        boite.TextChanged += (_, _) => { if (decimal.TryParse(boite.Text.Replace('.', ','), CultureInfo.GetCultureInfo("fr-FR"), out var v) && v >= 0) change(v); };
        DockPanel.SetDock(boite, Dock.Right);
        return new DockPanel { Margin = new(0, 6, 0, 0), Children = { boite, T(nom, 15) } };
    }

    // ---- Globes de vie et de mana ----

    public static FrameworkElement Globe(string valeur, string nom, bool mana, double taille = 150)
    {
        var fond = new RadialGradientBrush { GradientOrigin = new(0.42, 0.3), Center = new(0.5, 0.45), RadiusX = 0.58, RadiusY = 0.58 };
        foreach (var (o, c) in mana ? new[] { (0.0, C(120, 176, 255)), (0.35, C(38, 88, 214)), (0.75, C(12, 30, 104)), (1.0, C(3, 8, 32)) } : [(0.0, C(255, 140, 116)), (0.35, C(196, 32, 26)), (0.75, C(92, 8, 8)), (1.0, C(30, 2, 2))])
            fond.GradientStops.Add(new(c, o));
        var reflet = new RadialGradientBrush(C(255, 255, 255, 120), C(255, 255, 255, 0));
        var chiffre = T(valeur, taille * 0.2, Brushes.White, true);
        var mot = Capitales(nom, taille * 0.115, B(255, 255, 255, 215));
        chiffre.HorizontalAlignment = mot.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var t in new[] { chiffre, mot }) t.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 0, Color = Colors.Black, Opacity = 1 };
        var g = new Grid { Width = taille + 26, Height = taille + 26 };
        g.Children.Add(new Ellipse { Fill = Plaque, Margin = new(4) });
        g.Children.Add(new Ellipse { Fill = B(26, 18, 10), Margin = new(8) });
        g.Children.Add(new Ellipse { Stroke = Bronze, StrokeThickness = 1.5, Margin = new(11) });
        g.Children.Add(new Ellipse { Fill = fond, Margin = new(14) });
        g.Children.Add(new Ellipse { Fill = reflet, Width = taille * 0.5, Height = taille * 0.26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, taille * 0.17, taille * 0.12, 0) });
        g.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { chiffre, mot } });
        foreach (var (h, v) in new[] { (HorizontalAlignment.Center, VerticalAlignment.Top), (HorizontalAlignment.Center, VerticalAlignment.Bottom), (HorizontalAlignment.Left, VerticalAlignment.Center), (HorizontalAlignment.Right, VerticalAlignment.Center) })
        {
            var l = Losange(16, OrVif);
            (l.HorizontalAlignment, l.VerticalAlignment, l.Margin) = (h, v, new(0));
            g.Children.Add(l);
        }
        return g;
    }

    // La plaque de titre dorée, comme en haut des fenêtres du jeu.
    public static FrameworkElement PlaqueTitre(string t)
    {
        var texte = Capitales(t, 21, B(30, 20, 8), true);
        texte.Margin = new(54, 2, 54, 5);
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Children = { new Border { Background = Plaque, BorderBrush = B(70, 48, 22), BorderThickness = new(1), Child = texte } } };
        foreach (var h in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
        {
            var l = Losange(15, B(90, 62, 28));
            (l.HorizontalAlignment, l.Margin) = (h, new(18, 0, 18, 0));
            g.Children.Add(l);
        }
        return g;
    }

    // Ascenseurs fins et bronze.
    public static Style Ascenseur()
    {
        var poignee = new FrameworkElementFactory(typeof(Border));
        poignee.SetValue(Border.BackgroundProperty, Bronze);
        poignee.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        poignee.SetValue(FrameworkElement.MarginProperty, new Thickness(2));
        var modele = new ControlTemplate(typeof(System.Windows.Controls.Primitives.Thumb)) { VisualTree = poignee };
        var piste = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Track), "PART_Track");
        piste.SetValue(System.Windows.Controls.Primitives.Track.IsDirectionReversedProperty, true);
        var gabarit = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ScrollBar));
        var fond = new FrameworkElementFactory(typeof(Border));
        fond.SetValue(Border.BackgroundProperty, B(0, 0, 0, 90));
        fond.AppendChild(piste);
        gabarit.VisualTree = fond;
        var s = new Style(typeof(System.Windows.Controls.Primitives.ScrollBar));
        s.Setters.Add(new Setter(FrameworkElement.WidthProperty, 10.0));
        s.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 10.0));
        s.Setters.Add(new Setter(Control.TemplateProperty, gabarit));
        s.Setters.Add(new EventSetter(FrameworkElement.LoadedEvent, new RoutedEventHandler((o, _) =>
        {
            if (o is System.Windows.Controls.Primitives.ScrollBar b && b.Template.FindName("PART_Track", b) is System.Windows.Controls.Primitives.Track { Thumb: null } t)
                t.Thumb = new System.Windows.Controls.Primitives.Thumb { Template = modele };
        })));
        return s;
    }
}
