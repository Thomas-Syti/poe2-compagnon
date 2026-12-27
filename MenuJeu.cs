using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Poe2Pricer.Core;

namespace Compagnon;

// Le menu posé sur le jeu : un interrupteur par affichage. Comme les petits boutons, il prend les
// clics mais jamais la main, et n'apparaît pas sur les captures.
public sealed class MenuJeu : Window
{
    private readonly StackPanel lignes = new();
    private readonly Border cadre;
    private readonly TextBlock pied = new() { FontFamily = Deco.Police, FontSize = 13, Foreground = Trait.Gris, TextWrapping = TextWrapping.Wrap, Margin = new(12, 6, 12, 9), MaxWidth = 270, HorizontalAlignment = HorizontalAlignment.Left };
    private nint main;
    private (int X, int Y, int Gauche, int Haut)? prise;
    public event Action? Fermer;
    public event Action<int, int>? Deplace;

    public MenuJeu()
    {
        (WindowStyle, AllowsTransparency, Background, ShowInTaskbar, ShowActivated, Topmost, ResizeMode, Focusable) = (WindowStyle.None, true, Brushes.Transparent, false, false, true, ResizeMode.NoResize, false);
        (Left, Top, SizeToContent) = (-10000, -10000, SizeToContent.WidthAndHeight);
        var croix = new TextBlock { Text = "✕", FontSize = 17, Foreground = Trait.Gris, Padding = new(10, 2, 10, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        croix.MouseLeftButtonDown += (_, e) => { e.Handled = true; Fermer?.Invoke(); };
        croix.MouseEnter += (_, _) => croix.Foreground = Trait.Or;
        croix.MouseLeave += (_, _) => croix.Foreground = Trait.Gris;
        DockPanel.SetDock(croix, Dock.Right);
        var titre = new Border { Background = Deco.FondBouton, BorderBrush = Trait.Bronze, BorderThickness = new(0, 0, 0, 1), Cursor = Cursors.SizeAll, Child = new DockPanel { Children = { croix, Titre() } } };
        titre.MouseLeftButtonDown += (_, e) =>
        {
            if (!GetCursorPos(out var p) || !GetWindowRect(main, out var r)) return;
            prise = (p.X, p.Y, r.Gauche, r.Haut);
            titre.CaptureMouse();
            e.Handled = true;
        };
        titre.MouseMove += (_, _) =>
        {
            if (prise is { } d && GetCursorPos(out var p)) SetWindowPos(main, -1, d.Gauche + p.X - d.X, d.Haut + p.Y - d.Y, 0, 0, 0x10 | 0x1);
        };
        titre.MouseLeftButtonUp += (_, _) =>
        {
            if (prise is null) return;
            prise = null;
            titre.ReleaseMouseCapture();
            if (GetWindowRect(main, out var r)) Deplace?.Invoke(r.Gauche, r.Haut);
        };
        cadre = new Border { Background = Trait.Fond, BorderBrush = Trait.Bronze, BorderThickness = new(1.5), CornerRadius = new(3), Child = new StackPanel { Children = { titre, lignes, pied } } };
        Content = cadre;
        SourceInitialized += (_, _) =>
        {
            main = new WindowInteropHelper(this).Handle;
            SetWindowLongPtrW(main, -20, GetWindowLongPtrW(main, -20) | 0x08000000 | 0x80); // jamais active, absente d'Alt+Tab
            if (HwndSource.FromHwnd(main) is { } source)
            {
                source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
                source.AddHook((nint _, int m, nint _, nint _, ref bool fait) => { if (m != 0x21) return 0; fait = true; return 3; }); // un clic ne l'active pas
            }
            SetWindowDisplayAffinity(main, 0x11);
        };
    }

    private static TextBlock Titre()
    {
        var t = Deco.Capitales("Compagnon", 18, Deco.OrVif);
        t.Margin = new(12, 3, 0, 5);
        return t;
    }

    public void Remplir(IEnumerable<(string Cle, string Nom, string Touche)> choix, Reglages r, Action<string> basculer, string aide)
    {
        lignes.Children.Clear();
        foreach (var (cle, nom, touche) in choix)
        {
            bool tout = cle == "tout", oui = tout ? !r.ToutMasque : r.Allume(cle);
            var pastille = Deco.Pastille(oui);
            DockPanel.SetDock(pastille, Dock.Right);
            var texte = new TextBlock { Text = tout ? "Tout afficher" : nom, FontFamily = Deco.Police, FontSize = 16, FontWeight = tout ? FontWeights.Bold : FontWeights.Normal, Foreground = tout ? Trait.Or : oui ? Deco.Texte : Trait.Gris, VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Text = touche, FontFamily = Deco.Police, FontSize = 12, Foreground = Trait.Bronze, VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 12, 0) };
            DockPanel.SetDock(t, Dock.Right);
            var ligne = new Border { Background = Brushes.Transparent, Padding = new(12, 5, 12, 5), Cursor = Cursors.Hand, Opacity = r.ToutMasque && !tout ? 0.45 : 1, BorderBrush = Trait.Bronze, BorderThickness = new(0, 0, 0, tout ? 1 : 0), Child = new DockPanel { MinWidth = 270, Children = { pastille, t, texte } } };
            ligne.MouseEnter += (_, _) => ligne.Background = Trait.B(255, 200, 110, 22);
            ligne.MouseLeave += (_, _) => ligne.Background = Brushes.Transparent;
            ligne.MouseLeftButtonDown += (_, e) => { e.Handled = true; basculer(cle); };
            lignes.Children.Add(ligne);
        }
        // Les profils, en une rangée.
        var actuel = r.ProfilActuel(choix.Where(c => c.Cle != "tout").Select(c => c.Cle));
        var rangee = new WrapPanel { Margin = new(10, 6, 6, 0), MaxWidth = 300 };
        foreach (var (nom, dit, _) in Reglages.Profils)
        {
            var b = new Border { Padding = new(9, 2, 9, 4), Margin = new(0, 0, 5, 5), Background = nom == actuel ? Deco.FondBoutonVif : Deco.Encre, BorderBrush = nom == actuel ? Trait.Or : Trait.Bronze, BorderThickness = new(1), Cursor = Cursors.Hand, ToolTip = dit,
                Child = new TextBlock { Text = nom, FontFamily = Deco.Police, FontSize = 14, Foreground = nom == actuel ? Brushes.White : Deco.Texte } };
            b.MouseLeftButtonDown += (_, e) => { e.Handled = true; basculer("profil:" + nom); };
            rangee.Children.Add(b);
        }
        lignes.Children.Add(rangee);
        pied.Text = aide;
    }

    // jeu : la fenêtre du jeu à l'écran. place : là où le joueur l'avait mis.
    public void Ouvrir(Box jeu, double echelle, double[]? place)
    {
        double z = echelle / VisualTreeHelper.GetDpi(this).DpiScaleX;
        cadre.LayoutTransform = new ScaleTransform(z, z);
        if (!IsVisible) Show();
        UpdateLayout();
        GetWindowRect(main, out var r);
        (int l, int h) = (Math.Max(60, r.Droite - r.Gauche), Math.Max(60, r.Bas - r.Haut));
        var (x, y) = Placer(jeu, echelle, place, l, h);
        SetWindowPos(main, -1, x, y, 0, 0, 0x10 | 0x1);
    }

    // Toujours entier dans la fenêtre du jeu : une place d'un autre écran ne le perd pas.
    public static (int X, int Y) Placer(Box jeu, double echelle, double[]? place, int l, int h)
    {
        var (x, y) = place is [var a, var b] ? (a, b) : (jeu.X + 40 * echelle, jeu.Y + 200 * echelle);
        return ((int)Math.Clamp(x, jeu.X, Math.Max(jeu.X, jeu.Right - l)), (int)Math.Clamp(y, jeu.Y, Math.Max(jeu.Y, jeu.Bottom - h)));
    }

    private struct POINT { public int X, Y; }
    private struct RECT { public int Gauche, Haut, Droite, Bas; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int i);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int i, nint v);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint h, uint a);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint apres, int x, int y, int l, int ha, uint f);
}
