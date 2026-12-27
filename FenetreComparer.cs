using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Compagnon.Modules;
using static Compagnon.Deco;

namespace Compagnon;

public sealed partial class Fenetre
{
    private string objetColle = "";

    // L'objet que le joueur vient de copier dans le jeu, s'il y en a un.
    private static string? ObjetCopie()
    {
        try { return Clipboard.ContainsText() && Clipboard.GetText() is var t && Personnage.EstObjet(t) ? t : null; }
        catch (ExternalException) { return null; }
    }

    private UIElement PageComparer()
    {
        var pile = new StackPanel { Children = { TitrePage("Comparer un objet", "Est-ce mieux que ce que vous portez ?") } };
        if (!perso.Connu) { pile.Children.Add(CarteSansPerso("Pour comparer, l'outil doit savoir ce que vous portez.")); return pile; }
        pile.Children.Add(Carte("Dans le jeu, sans venir ici", Point("Souris sur une pièce, Ctrl+C : le résultat s'affiche à côté de l'objet.", Texte), Point($"Marché du jeu ouvert{(ToucheDe("marche-lire") is { Length: > 0 } t ? ", " + t : "")} : gains et pertes de chaque annonce affichée.", Texte)));
        var zone = Saisie(objetColle);
        (zone.AcceptsReturn, zone.Height, zone.FontSize, zone.VerticalScrollBarVisibility) = (true, 130, 13.5, ScrollBarVisibility.Auto);
        zone.TextChanged += (_, _) => objetColle = zone.Text;
        async Task Comparer(string texte)
        {
            if (!Personnage.EstObjet(texte)) { Dire("Ce n'est pas un objet copié du jeu. Dans le jeu : souris sur l'objet, Ctrl+C, puis revenez ici."); return; }
            try
            {
                Dire("Calcul...");
                if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
                comparaison = await Task.Run(() => perso.ComparerAsync(texte));
                Dire(comparaison is null ? "Ce genre d'objet ne s'équipe pas." : "");
                if (courante == "Comparer") Aller("Comparer");
            }
            catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        }
        pile.Children.Add(Carte("Ou ici", Bouton("Comparer l'objet copié", () => { objetColle = ObjetCopie() ?? objetColle; _ = Comparer(objetColle); }),
            Repli("coller", "Coller le texte moi-même", "", objetColle.Length > 0 && comparaison is null, () => [zone, Bouton("Comparer ce texte", () => _ = Comparer(zone.Text), true)])));
        if (comparaison is { } c)
        {
            var (titre, couleur, lignes) = ModuleComparer.Presenter(c);
            pile.Children.Add(Carte(c.Objet, [Capitales(titre, 28, couleur), T($"À la place de {c.Remplace}, {c.Place}", 14, Doux), .. lignes.Select(l => (UIElement)T(l.Texte, 15, l.Couleur))]));
        }
        return pile;
    }
}
