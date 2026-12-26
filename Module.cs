using System.Windows.Media;
using Poe2Pricer.Core;

namespace Compagnon;

// Une fonction du Compagnon. Pour en ajouter une : écrire une classe comme celle-ci, puis
// l'inscrire dans Moteur.Creer. Elle reçoit aussitôt sa case à cocher et sa place à l'écran.
public abstract class Module(Services services)
{
    protected Services S { get; } = services;
    public abstract string Cle { get; }
    public abstract string Nom { get; }
    public abstract string Aide { get; }

    // Un regard sur le jeu ; rend l'attente avant le suivant, en millisecondes.
    public abstract Task<int> TourAsync(Jeu jeu);

    // Le jeu est fermé ou le module décoché : rendre la mémoire.
    public virtual void Liberer() { }
    public virtual void Relire() { }

    protected void Dessiner(GameCapture.Frame vue, Action<DrawingContext> dessin) => Dessiner(vue.ScreenBounds, vue.Scale, dessin);
    protected void Dessiner(Box ecran, double echelle, Action<DrawingContext> dessin) => S.Affichage.Poser(Cle, ecran, echelle, dessin);
    // Le petit bouton allumé/éteint de cet affichage. x, y : dans l'image de référence, 1440 de haut.
    protected void PoserBouton(GameCapture.Frame vue, double x, double y, string nom, string? cle = null)
    {
        string quoi = cle ?? Cle;
        var e = vue.ScreenBounds;
        S.Affichage.PoserBouton(Cle, new((int)(e.X + x * vue.Scale), (int)(e.Y + y * vue.Scale), (int)(260 * vue.Scale), (int)(29 * vue.Scale)), nom, S.Reglages.Montre(quoi), () => S.Changer?.Invoke(r => r.Basculer(quoi)));
    }

    public void Effacer() => S.Affichage.Retirer(Cle);
}

public sealed class Services(Affichage affichage, Prix prix, Func<Reglages> reglages, Personnage? personnage = null, Arbre? talents = null)
{
    public Affichage Affichage { get; } = affichage;
    public Prix Prix { get; } = prix;
    public Personnage? Personnage { get; } = personnage;
    public Arbre? Talents { get; } = talents;
    public Infobulles Infobulles { get; } = new();
    public Reglages Reglages => reglages();
    public Action<Func<Reglages, Reglages>>? Changer { get; init; } // pour un réglage changé depuis le jeu
    public static string Donnees => Path.Combine(AppContext.BaseDirectory, "data");
    public static string Images => Path.Combine(Donnees, "ui");
}
