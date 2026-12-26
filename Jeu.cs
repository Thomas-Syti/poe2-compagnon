using System.Runtime.InteropServices;
using Poe2Pricer.Core;

namespace Compagnon;

// Le jeu vu de l'extérieur : sa fenêtre et son image. Rien n'est lu dans sa mémoire, rien ne lui
// est envoyé.
public sealed class Jeu
{
    private readonly GameConfig config = new();
    private nint fenetre;

    // Le module dont la fenêtre couvre tout l'écran : les autres ralentissent en attendant.
    public static volatile string? Seul;

    // Pour les essais : des images à la place du jeu.
    public Func<GameCapture.Frame>? Faux;
    public bool Ouvert => Faux is not null || fenetre != 0 && IsWindow(fenetre);
    public bool Devant => Faux is not null || Ouvert && GetForegroundWindow() == fenetre;

    public bool Chercher()
    {
        if (!Ouvert)
            fenetre = GameCapture.FindGame();
        return Ouvert;
    }

    public GameCapture.Frame? Image(Box? zone = null) => Faux is { } f ? f() :
        GameCapture.Capture(fenetre, zone, config.PopupSize, GameLanguage.English, config.TextSize);

    // La souris, dans les coordonnées de l'image ; null hors du jeu.
    public (int X, int Y)? Souris() => Faux is not null ? null : GameCapture.Souris(fenetre);

    // La fenêtre du dessus est-elle le jeu, au centre et aux coins de cette zone de l'écran ?
    // Notre affichage laisse passer la souris, Windows ne le compte donc pas.
    public bool Decouvert(Box? zone) =>
        zone is { } z && new (int X, int Y)[] { (z.X + z.Width / 2, z.Y + z.Height / 2), (z.X + 5, z.Y + 5), (z.Right - 5, z.Y + 5), (z.X + 5, z.Bottom - 5), (z.Right - 5, z.Bottom - 5) }
            .All(p => GetAncestor(WindowFromPoint(new POINT { X = p.X, Y = p.Y }), 2) == fenetre);

    private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint h, uint quoi);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindow(nint h);
}
