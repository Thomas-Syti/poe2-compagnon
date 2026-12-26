using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Poe2Pricer.Core;

namespace Compagnon;

// Ce que chaque module veut montrer, dessiné ensemble. Séparé de la fenêtre pour les essais.
public sealed class Dessin : FrameworkElement
{
    public readonly SortedDictionary<string, Action<DrawingContext>> Calques = [];
    public double Echelle = 1;
    public Func<string, bool> Permis = _ => true; // un affichage éteint disparaît aussitôt, avant même que son module le retire

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(Echelle, Echelle));
        foreach (var (cle, calque) in Calques)
            if (Permis(cle)) calque(dc);
        dc.Pop();
    }
}

public static class Trait
{
    private static readonly Typeface Police = new(new FontFamily("Palatino Linotype, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    public static Brush B(byte r, byte g, byte b, byte a = 255) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    public static readonly Brush Or = B(255, 176, 32), Vert = B(70, 214, 106), Jaune = B(240, 220, 90), Gris = B(175, 175, 175), Bleu = B(120, 190, 255), Mauve = B(214, 150, 255), Fond = B(12, 10, 8, 232), Bronze = B(150, 114, 62);

    public static FormattedText Texte(string t, double taille, Brush c) =>
        new(t, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Police, taille, c, 1);

    public static void Plaque(DrawingContext dc, FormattedText t, double x, double y, double marge = 4, Brush? bord = null)
    {
        dc.DrawRoundedRectangle(Fond, new Pen(bord ?? Bronze, bord is null ? 1 : 2), new Rect(x, y, t.Width + 2 * marge, t.Height + marge), 1.5, 1.5);
        dc.DrawText(t, new Point(x + marge, y + marge / 2));
    }
}

// Transparente, au-dessus du jeu, traversée par la souris, jamais active : elle ne prend rien au
// jeu. Exclue des captures d'écran pour que l'outil ne lise pas ses propres étiquettes.
public sealed class Affichage : Window
{
    private readonly Dessin dessin = new();
    private nint main;
    public bool Exclue { get; private set; }

    public Affichage()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Left = Top = -10000;
        Width = Height = 10;
        Content = dessin;
        SourceInitialized += (_, _) =>
        {
            main = new WindowInteropHelper(this).Handle;
            // Dessiné par le processeur : la carte graphique reste entièrement au jeu.
            if (HwndSource.FromHwnd(main)?.CompositionTarget is { } cible) cible.RenderMode = RenderMode.SoftwareOnly;
            // Sans activation, traversée par les clics, absente d'Alt+Tab.
            SetWindowLongPtrW(main, -20, GetWindowLongPtrW(main, -20) | 0x08000000 | 0x20 | 0x80);
            Exclue = SetWindowDisplayAffinity(main, 0x11);
        };
    }

    public Func<string, bool> Permis { set => dessin.Permis = value; }
    public Func<string, bool> BoutonPermis { private get; set; } = _ => true; // par module

    // Les réglages ont changé : montrer ou cacher tout de suite ce qui est déjà dessiné.
    public void Actualiser() => Dispatcher.Invoke(() =>
    {
        dessin.InvalidateVisual();
        lock (boutons) foreach (var (cle, (b, etat)) in boutons)
        {
            bool oui = etat != "" && BoutonPermis(cle);
            if (oui && !b.IsVisible) b.Presenter(); else if (!oui && b.IsVisible) b.Hide();
        }
    });

    public IEnumerable<string> Cles => dessin.Calques.Keys;
    public IEnumerable<string> Vus => dessin.Calques.Keys.Where(c => dessin.Permis(c));
    // Pour les essais : redessine tout de suite, comme Windows peut le demander à tout moment.
    public void Redessiner() { dessin.InvalidateVisual(); dessin.UpdateLayout(); UpdateLayout(); }

    // Les modules appellent d'un autre fil.
    public void Poser(string cle, Box ecran, double echelle, Action<DrawingContext> calque) => Dispatcher.Invoke(() =>
    {
        if (!IsVisible) Show();
        SetWindowPos(main, -1, ecran.X, ecran.Y, ecran.Width, ecran.Height, 0x10);
        dessin.Echelle = echelle / VisualTreeHelper.GetDpi(this).DpiScaleX;
        dessin.Calques[cle] = calque;
        dessin.InvalidateVisual();
    });

    // L'image du jeu avec les étiquettes dessus : les captures ordinaires ne les montrent pas, car
    // l'outil se lirait lui-même.
    public System.Windows.Media.Imaging.BitmapSource Photo(GameCapture.Frame vue)
    {
        OpenCvSharp.Cv2.ImEncode(".png", vue.Image, out var octets);
        var fond = new System.Windows.Media.Imaging.BitmapImage();
        fond.BeginInit();
        fond.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        fond.StreamSource = new System.IO.MemoryStream(octets);
        fond.EndInit();
        var d = new DrawingVisual();
        using (var dc = d.RenderOpen())
        {
            dc.DrawImage(fond, new Rect(0, 0, vue.Image.Width, vue.Image.Height));
            foreach (var (cle, calque) in dessin.Calques) if (dessin.Permis(cle)) calque(dc);
        }
        var rendu = new System.Windows.Media.Imaging.RenderTargetBitmap(vue.Image.Width, vue.Image.Height, 96, 96, PixelFormats.Pbgra32);
        rendu.Render(d);
        rendu.Freeze();
        return rendu;
    }

    private readonly Dictionary<string, (BoutonJeu Bouton, string Etat)> boutons = [];
    public bool BoutonMontre => boutons.Values.Any(b => b.Bouton.IsVisible);

    public void PoserBouton(string cle, Box ecran, string nom, bool allume, Action quand)
    {
        string etat = $"{ecran}{nom}{allume}";
        lock (boutons) if (boutons.TryGetValue(cle, out var b) && b.Etat == etat) return;
        Dispatcher.Invoke(() =>
        {
            BoutonJeu b;
            lock (boutons) { b = boutons.TryGetValue(cle, out var x) ? x.Bouton : new(); boutons[cle] = (b, etat); }
            b.Poser(ecran, nom, allume, quand, BoutonPermis(cle));
        });
    }

    public void RetirerBouton(string cle)
    {
        lock (boutons)
        {
            if (!boutons.TryGetValue(cle, out var b) || b.Etat == "") return;
            boutons[cle] = (b.Bouton, "");
        }
        Dispatcher.Invoke(() => boutons[cle].Bouton.Hide());
    }

    public void Retirer(string cle) => Dispatcher.Invoke(() =>
    {
        if (!dessin.Calques.Remove(cle)) return;
        dessin.InvalidateVisual();
        // Cachée après avoir été redessinée vide, sinon l'ancien dessin réapparaîtrait un instant.
        Dispatcher.BeginInvoke(() => { if (dessin.Calques.Count == 0 && IsVisible) Hide(); }, DispatcherPriority.ContextIdle);
    });

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int i);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int i, nint v);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint h, uint a);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint apres, int x, int y, int l, int ha, uint f);
}
