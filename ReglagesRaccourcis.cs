using System.Text.Json.Serialization;

namespace Compagnon;

// Ce qui s'affiche en jeu : la fenêtre, le menu en jeu, les petits boutons et les raccourcis lisent
// et changent les mêmes réglages, donc ils sont toujours d'accord.
public sealed partial record Reglages
{
    public Dictionary<string, string> Touches { get; init; } = []; // choix du joueur ; "" : aucune touche ; absent : la touche d'origine
    public bool BoutonsEnJeu { get; init; } = true; // les petits boutons allumé/éteint posés sur le jeu
    public double[]? MenuEnJeu { get; init; } // place du menu, en pixels de l'écran

    // Tout cacher d'un coup. Pas enregistré : au lancement suivant, tout revient comme choisi.
    [JsonIgnore] public bool ToutMasque { get; init; }

    // Ces affichages gardent leur petit bouton en jeu quand ils sont éteints, pour les rallumer d'un clic.
    public static bool AvecBouton(string cle) => cle is "rituel" or "atlas" or "talents";

    public bool Allume(string cle) => cle == "boutons" ? BoutonsEnJeu : cle == "cases" ? PrixSurCases : Actif(cle) && Montre(cle);

    public Reglages Allumer(string cle, bool oui)
    {
        if (cle == "boutons") return this with { BoutonsEnJeu = oui };
        if (Allume(cle) == oui) return this;
        if (cle == "cases") return this with { PrixSurCases = oui };
        if (!oui) return AvecBouton(cle) ? Basculer(cle) : Avec(cle, false);
        var r = Avec(cle, true);
        return r.Montre(cle) ? r : r.Basculer(cle);
    }

    // Le module doit-il regarder l'écran ? Éteint et sans petit bouton : plus aucune lecture.
    public bool Tourne(string cle) => !ToutMasque && Actif(cle) && (Montre(cle) || BoutonsEnJeu && AvecBouton(cle));
    // Ce qu'il a dessiné peut-il se voir ? Tout de suite, sans attendre son prochain regard.
    public bool Visible(string cle) => !ToutMasque && Actif(cle) && Montre(cle);
}
