using System.Windows;
using System.Windows.Controls;
using static Compagnon.Deco;

namespace Compagnon;

// Tout ce qui se voit en jeu, au même endroit : profils, un interrupteur et une touche par affichage, seuils.
public sealed partial class Fenetre
{
    private void Profil(string nom)
    {
        Changer(reglages.AvecProfil(nom, Affiches.Select(a => a.Cle)));
        Dire($"Profil {nom}. Chaque affichage se change ensuite un par un.");
        if (courante == "Affichages") Aller("Affichages");
    }

    private UIElement PageAffichages()
    {
        var pile = new StackPanel { Children = { TitrePage("Affichages", "Ce que l'outil montre par-dessus le jeu. Rien ne prend la souris ni le clavier.") } };
        if (reglages.ToutMasque) pile.Children.Add(Carte("Tout est masqué", T("Vos choix sont gardés : ils reviendront tels quels.", 15, Ambre), Bouton("Tout réafficher", () => { Commander("tout"); Aller("Affichages"); })));
        string? actuel = reglages.ProfilActuel(Affiches.Select(a => a.Cle));
        var profils = Grille(4, Reglages.Profils.Select(p =>
        {
            var g = (Grid)Geste(p.Nom, p.Dit, () => Profil(p.Nom));
            if (p.Nom == actuel) ((StackPanel)((Border)g.Children[0]).Child).Children.Insert(1, T("● En place", 13, Vert, true));
            return (FrameworkElement)g;
        }));
        pile.Children.Add(Carte("En un clic", profils, T(actuel is null ? "Vous avez votre propre mélange : il est gardé tant que vous ne cliquez pas un profil." : "Changez ce que vous voulez en dessous : votre mélange est gardé.", 13, Doux),
            reglages.ToutMasque ? new StackPanel() : Bouton("Tout masquer", () => { Commander("tout"); Aller("Affichages"); }, true)));
        pile.Children.Add(Carte("Un par un", [T("L'interrupteur allume ou éteint. À droite, sa touche, si vous en voulez une.", 13.5, Doux), .. Affiches.Select(a => Rang(a, reglages.Allume(a.Cle)))]));
        pile.Children.Add(Carte("Vos touches", [T("Cliquez une case, puis appuyez sur votre combinaison. Échap annule, Suppr enlève la touche. Elles marchent quand le jeu ou l'outil est devant.", 13.5, Doux),
            .. Raccourcis.Actions.Select(a => Rang(a, a.Cle == "tout" ? !reglages.ToutMasque : null)),
            Bouton("Remettre les touches d'origine", () => { Changer(reglages with { Touches = [] }); Aller("Affichages"); Dire("Touches d'origine remises. Vos affichages n'ont pas changé."); }, true)]));
        pile.Children.Add(Repli("seuils", "À partir de quel prix vous prévenir", $"Objet à vendre dès {reglages.UniqueDes:0} exalted, Rituel dès {reglages.PrendreDes:0}", false, () =>
            [T("En exalted.", 13, Doux), Champ("Objet à vendre à partir de", reglages.UniqueDes, v => Changer(reglages with { UniqueDes = v })),
            Champ("Rituel : prendre à partir de", reglages.PrendreDes, v => Changer(reglages with { PrendreDes = v })),
            Champ("Rituel : si Tribute en trop, à partir de", reglages.AVoirDes, v => Changer(reglages with { AVoirDes = v }))]));
        pile.Children.Add(Bouton("Relire l'écran du jeu", () => Commander("relire"), true));
        return pile;
    }
}
