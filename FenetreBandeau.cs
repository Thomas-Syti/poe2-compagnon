using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static Compagnon.Deco;

namespace Compagnon;

// Le bandeau du bas : ce que l'outil fait ou répond, avec « Arrêter » pendant une recherche. Il s'efface seul.
public sealed partial class Fenetre
{
    private readonly Border bandeau = new() { Visibility = Visibility.Collapsed };
    private FrameworkElement? boutonArret;
    private readonly DispatcherTimer efface = new() { Interval = TimeSpan.FromSeconds(14) };
    private CancellationTokenSource? arret; // la recherche en cours, si elle peut s'arrêter

    private void CreerBandeau()
    {
        boutonArret = Bouton("Arrêter et montrer ce qui est trouvé", Arreter, true);
        (boutonArret.Margin, boutonArret.VerticalAlignment) = (new(16, 0, 0, 0), VerticalAlignment.Center);
        DockPanel.SetDock(boutonArret, Dock.Right);
        var croix = T("✕", 15, Doux);
        (croix.Margin, croix.Cursor, croix.ToolTip) = (new(16, 0, 0, 0), System.Windows.Input.Cursors.Hand, "Fermer ce message");
        croix.MouseLeftButtonUp += (_, _) => Dire("");
        DockPanel.SetDock(croix, Dock.Right);
        (bandeau.Background, bandeau.BorderBrush, bandeau.BorderThickness, bandeau.Padding) = (B(38, 28, 18, 250), Or, new(0, 1, 0, 0), new(28, 9, 22, 11));
        bandeau.Child = new DockPanel { Children = { croix, boutonArret, message } };
        efface.Tick += (_, _) => { if (!EnRecherche) Dire(""); };
    }

    private bool EnRecherche => achatsEnCours || calculEnCours || connexionEnCours;

    private void Dire(string? t)
    {
        message.Text = t ?? "";
        bandeau.Visibility = message.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (boutonArret is not null) boutonArret.Visibility = arret is { IsCancellationRequested: false } ? Visibility.Visible : Visibility.Collapsed;
        efface.Stop();
        efface.Start();
    }

    private void Arreter()
    {
        arret?.Cancel();
        Dire("Arrêt : je classe ce qui est déjà lu...");
    }
}
