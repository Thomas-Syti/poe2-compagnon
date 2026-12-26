using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Poe2Pricer.Core;

namespace Compagnon;

// Un petit bouton posé sur le jeu, le seul endroit de l'affichage qui prend les clics. Il ne vole
// jamais la main au jeu (fenêtre jamais active) et n'apparaît pas sur les captures.
public sealed class BoutonJeu : Window
{
    private readonly TextBlock texte = new() { FontFamily = Deco.Police, FontSize = 17, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border pastille = new() { Width = 34, Height = 18, CornerRadius = new(9), Margin = new(0, 0, 9, 0), BorderThickness = new(1.5) };
    private readonly Border bille = new() { Width = 12, Height = 12, CornerRadius = new(6), Margin = new(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Viewbox boite;
    private Action? clic;
    private nint main;

    public BoutonJeu()
    {
        (WindowStyle, AllowsTransparency, Background, ShowInTaskbar, ShowActivated, Topmost, ResizeMode, Focusable) = (WindowStyle.None, true, Brushes.Transparent, false, false, true, ResizeMode.NoResize, false);
        (Left, Top, Width, Height) = (-10000, -10000, 10, 10);
        pastille.Child = bille;
        var fond = new Border { Background = Trait.Fond, BorderBrush = Trait.Bronze, BorderThickness = new(1), CornerRadius = new(2), Padding = new(8, 4, 10, 4), Cursor = System.Windows.Input.Cursors.Hand, Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { pastille, texte } } };
        fond.MouseEnter += (_, _) => fond.BorderBrush = Trait.Or;
        fond.MouseLeave += (_, _) => fond.BorderBrush = Trait.Bronze;
        fond.MouseLeftButtonDown += (_, e) => { e.Handled = true; clic?.Invoke(); };
        Content = boite = new Viewbox { Child = fond, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
        SourceInitialized += (_, _) =>
        {
            main = new WindowInteropHelper(this).Handle;
            SetWindowLongPtrW(main, -20, GetWindowLongPtrW(main, -20) | 0x08000000 | 0x80); // jamais active, absente d'Alt+Tab
            if (HwndSource.FromHwnd(main)?.CompositionTarget is { } cible) cible.RenderMode = RenderMode.SoftwareOnly;
            SetWindowDisplayAffinity(main, 0x11);
        };
    }

    // ou : en pixels de l'écran.
    // montrer : non, il se tient prêt (petits boutons éteints dans les réglages).
    public void Poser(Box ou, string nom, bool allume, Action quand, bool montrer = true)
    {
        place = ou;
        clic = quand;
        texte.Text = nom;
        texte.Foreground = allume ? Trait.Vert : Trait.Gris;
        pastille.BorderBrush = bille.Background = allume ? Trait.Vert : Trait.Gris;
        bille.HorizontalAlignment = allume ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        Opacity = allume ? 0.95 : 0.55; // éteint, il se fait oublier
        if (montrer) Presenter(); else if (IsVisible) Hide();
    }

    private Box? place;

    public void Presenter()
    {
        if (place is not { } ou) return;
        if (!IsVisible) Show();
        SetWindowPos(main, -1, ou.X, ou.Y, ou.Width, ou.Height, 0x10);
    }

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int i);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int i, nint v);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint h, uint a);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint apres, int x, int y, int l, int ha, uint f);
}
