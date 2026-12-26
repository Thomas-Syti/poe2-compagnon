using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Poe2Pricer.Core;
using static Compagnon.Deco;

namespace Compagnon;

// La page Raccourcis, les raccourcis eux-mêmes, le menu en jeu et le court message à chaque bascule.
public sealed partial class Fenetre
{
    private Commande[]? affiches;
    private Commande[] Affiches => affiches ??= Raccourcis.Affichages(Moteur.Creer(new Services(affichage, null!, () => reglages)));
    private IEnumerable<Commande> Commandes => [.. Raccourcis.Actions, .. Affiches];
    private Ecoute? ecoute;
    private MenuJeu? menuJeu;
    private bool menuOuvert;
    private Border? choisie; // la case où le joueur est en train de choisir une touche
    private bool saisie => choisie is not null;
    private int numeroMessage;

    private string ToucheDe(string cle) => Raccourcis.Effectives(reglages, Commandes).TryGetValue(cle, out var c) ? c.Nom : "";

    private void DemarrerRaccourcis(nint h)
    {
        affichage.Permis = cle => cle is "photo" or "message" || reglages.Visible(cle) && moteur?.Suspendu(cle) != true;
        affichage.BoutonPermis = cle => reglages.BoutonsEnJeu && reglages.Tourne(cle) && moteur?.Suspendu(cle) != true;
        ecoute = Ecoute.Windows(h);
        ecoute.Vouloir(Raccourcis.Effectives(reglages, Commandes));
        var regard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        regard.Tick += (_, _) => Regarder();
        regard.Start();
    }

    // Les touches ne sont tenues que devant le jeu ou le Compagnon : ailleurs, elles restent libres.
    private void Regarder()
    {
        if (quitter) return;
        bool devant = moteur?.Jeu.Devant == true || GetWindowThreadProcessId(GetForegroundWindow(), out uint pid) != 0 && pid == Environment.ProcessId;
        ecoute?.Activer(devant && !saisie);
        if (moteur?.Jeu.Ouvert != true) menuOuvert = false;
        if (menuJeu is null) return;
        bool montrer = menuOuvert && devant && moteur?.Jeu.Ouvert == true;
        if (!montrer && menuJeu.IsVisible) menuJeu.Hide();
        else if (montrer && !menuJeu.IsVisible) PoserMenu();
    }

    private void Commander(string cle)
    {
        switch (cle)
        {
            case "tout": Changer(reglages with { ToutMasque = !reglages.ToutMasque }); break;
            case "menu": OuvrirMenu(!menuOuvert); break;
            case "fenetre": MontrerOuRanger(); break;
            case "relire": moteur?.Relire(); moteur?.Reveiller(); Annoncer("Écran relu", true); break;
            case "capture": Photographier(); break;
            case "marche-lire":
                if (moteur?.Modules.OfType<Modules.ModuleMarche>().FirstOrDefault() is not { } marche) { Dire("Il faut le moteur de calcul pour comparer."); break; }
                if (reglages.ToutMasque) Changer(reglages with { ToutMasque = false });
                if (!reglages.Allume("marche")) Changer(reglages.Allumer("marche", true));
                marche.Demander();
                moteur.Reveiller();
                break;
            default: if (Affiches.Any(a => a.Cle == cle)) Changer(reglages.Allumer(cle, !reglages.Allume(cle))); break;
        }
    }

    // Visible mais derrière le jeu : on la ramène devant au lieu de la ranger.
    private void MontrerOuRanger()
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized;
        if (visible && !IsActive && moteur?.Jeu is { Devant: true } jeu)
        {
            using var vue = jeu.Image(new Box(0, 0, 8, 8));
            var ici = PointToScreen(new(ActualWidth / 2, ActualHeight / 2));
            if (vue?.ScreenBounds is { } b && ici.X > b.X && ici.X < b.Right && ici.Y > b.Y && ici.Y < b.Bottom) visible = false;
        }
        if (!visible) { Montrer(); return; }
        RetenirPlace();
        Hide();
    }

    // ---- Après chaque changement, d'où qu'il vienne : page, menu, petit bouton ou raccourci. ----

    private void SuivreAffichages(Reglages avant)
    {
        if (!avant.Touches.SequenceEqual(reglages.Touches)) ecoute?.Vouloir(Raccourcis.Effectives(reglages, Commandes));
        var bouge = Affiches.Where(a => avant.Allume(a.Cle) != reglages.Allume(a.Cle)).ToArray();
        if (bouge.Length == 0 && avant.ToutMasque == reglages.ToutMasque) return;
        affichage.Actualiser();
        moteur?.Reveiller();
        RemplirMenu();
        string retour = ToucheDe("tout") is { Length: > 0 } t ? $" ({t} pour revenir)" : "";
        if (avant.ToutMasque != reglages.ToutMasque) Annoncer(reglages.ToutMasque ? "Affichages masqués" + retour : "Affichages de retour", !reglages.ToutMasque);
        else if (bouge.Length == 1) Annoncer($"{bouge[0].Nom} : {(reglages.Allume(bouge[0].Cle) ? "allumé" : "éteint")}{(reglages.ToutMasque ? ", mais tout est masqué" : "")}", reglages.Allume(bouge[0].Cle));
        if (courante is "Raccourcis" or "Modules" or "Arbre" or "Atlas" && !saisie) Dispatcher.BeginInvoke(() => { if (courante is "Raccourcis" or "Modules" or "Arbre" or "Atlas" && !saisie) Aller(courante); });
    }

    // Une seconde en haut du jeu, sans rien prendre.
    private async void Annoncer(string texte, bool oui)
    {
        if (moteur?.Jeu is not { Devant: true } jeu) return;
        Box ecran;
        double echelle;
        using (var vue = jeu.Image(new Box(0, 0, 8, 8))) // position et échelle seulement
        {
            if (vue is null) return;
            (ecran, echelle) = (vue.ScreenBounds, vue.Scale);
        }
        int n = ++numeroMessage;
        double largeur = ecran.Width / echelle;
        var c = oui ? Trait.Vert : Trait.Gris;
        affichage.Poser("message", ecran, echelle, dc => { var t = Trait.Texte(texte, 22, c); Trait.Plaque(dc, t, (largeur - t.Width) / 2 - 12, 96, 12, c); });
        await Task.Delay(1100);
        if (n == numeroMessage) affichage.Retirer("message");
    }

    // ---- Le menu en jeu ----

    private void OuvrirMenu(bool oui)
    {
        menuOuvert = oui;
        if (!oui) { menuJeu?.Hide(); return; }
        if (moteur?.Jeu.Ouvert != true) { menuOuvert = false; Dire("Le menu s'ouvre sur le jeu : lancez-le d'abord."); return; }
        if (menuJeu is null)
        {
            menuJeu = new();
            menuJeu.Fermer += () => OuvrirMenu(false);
            menuJeu.Deplace += (x, y) => Changer(reglages with { MenuEnJeu = [x, y] });
        }
        RemplirMenu();
        PoserMenu();
    }

    private void PoserMenu()
    {
        using var vue = moteur?.Jeu.Image(new Box(0, 0, 8, 8));
        if (vue is not null) menuJeu!.Ouvrir(vue.ScreenBounds, vue.Scale, reglages.MenuEnJeu);
    }

    private void RemplirMenu()
    {
        if (menuJeu is null) return;
        var touches = Raccourcis.Effectives(reglages, Commandes);
        string Touche(string cle) => touches.TryGetValue(cle, out var c) ? c.Nom : "";
        menuJeu.Remplir([("tout", "", Touche("tout")), .. Affiches.Select(a => (a.Cle, a.Nom, Touche(a.Cle)))], reglages, Commander, Touche("menu") is { Length: > 0 } t ? $"Tirez le titre pour déplacer. {t} pour fermer." : "Tirez le titre pour déplacer.");
    }

    // ---- La page ----

    private UIElement PageRaccourcis()
    {
        var pile = new StackPanel { Children = { TitrePage("Raccourcis", "Allumez ou éteignez ce qui s'affiche en jeu, ici ou avec vos touches.") } };
        if (reglages.ToutMasque) pile.Children.Add(Carte("Tout est masqué", T("Vos choix sont gardés : ils reviendront tels quels.", 15, Ambre), Bouton("Tout réafficher", () => Commander("tout"))));
        pile.Children.Add(Carte("Vos touches", [T("Cliquez une case, puis appuyez sur votre combinaison. Échap annule, Suppr enlève la touche. Elles marchent quand le jeu ou le Compagnon est devant.", 13.5, Doux),
            .. Raccourcis.Actions.Select(a => Rang(a, a.Cle == "tout" ? !reglages.ToutMasque : null))]));
        pile.Children.Add(Carte("Affichages en jeu", [.. Affiches.Select(a => Rang(a, reglages.Allume(a.Cle)))]));
        pile.Children.Add(Bouton("Remettre les touches d'origine", () => { Changer(reglages with { Touches = [] }); Aller("Raccourcis"); Dire("Touches d'origine remises. Vos affichages n'ont pas changé."); }, true));
        return pile;
    }

    // Une ligne : nom et explication, interrupteur s'il y en a un, case de la touche, croix pour l'enlever.
    private FrameworkElement Rang(Commande a, bool? allume)
    {
        var g = new Grid { Margin = new(0, 9, 0, 0) };
        foreach (var l in new[] { new GridLength(1, GridUnitType.Star), new GridLength(70), new GridLength(172), new GridLength(34) }) g.ColumnDefinitions.Add(new() { Width = l });
        var texte = new StackPanel { Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Children = { T(a.Nom, 16, Texte), T(a.Aide, 13, Doux) } };
        g.Children.Add(texte);
        if (allume is { } oui)
        {
            var p = Pastille(oui);
            (p.Cursor, p.HorizontalAlignment, p.ToolTip) = (Cursors.Hand, HorizontalAlignment.Center, oui ? "Allumé" : "Éteint");
            p.MouseLeftButtonUp += (_, _) => Commander(a.Cle);
            Grid.SetColumn(p, 1);
            g.Children.Add(p);
        }
        string touche = ToucheDe(a.Cle);
        bool prise = touche != "" && ecoute?.Refusees.Contains(a.Cle) == true;
        var nom = T(prise ? touche + " (prise)" : touche == "" ? "aucune" : touche, 15, prise ? Ambre : touche == "" ? Doux : OrVif);
        (nom.HorizontalAlignment, nom.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        var boite = new Border { Focusable = true, FocusVisualStyle = null, Background = B(0, 0, 0, 110), BorderBrush = Bronze, BorderThickness = new(1), Padding = new(8, 5, 8, 6), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, Child = nom, ToolTip = prise ? "Un autre programme utilise cette combinaison : choisissez-en une autre." : "Cliquez, puis appuyez sur votre combinaison." };
        var (avant, teinte) = (nom.Text, nom.Foreground);
        void Finir(string? dit)
        {
            if (choisie != boite) { (nom.Text, nom.Foreground, boite.BorderBrush) = (avant, teinte, Bronze); return; } // une autre case a pris la suite
            choisie = null;
            if (courante == "Raccourcis") Aller("Raccourcis");
            if (dit is not null) Dire(dit);
        }
        boite.MouseLeftButtonUp += (_, _) =>
        {
            choisie = boite;
            ecoute?.Activer(false); // sinon Windows garderait pour lui une touche déjà choisie
            (nom.Text, nom.Foreground, boite.BorderBrush) = ("appuyez...", OrVif, OrVif);
            boite.Focus();
            Keyboard.Focus(boite);
        };
        boite.LostKeyboardFocus += (_, _) => Finir(null);
        boite.PreviewKeyDown += (_, e) =>
        {
            if (choisie != boite) return;
            e.Handled = true;
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k == Key.Escape) { Finir(null); return; }
            if (k is Key.Delete or Key.Back && Keyboard.Modifiers == ModifierKeys.None) { string d = Attribuer(a, null); Finir(d); return; }
            if (Combinaison.Depuis(k, Keyboard.Modifiers) is not { } c) return;
            string dit = Attribuer(a, c);
            Finir(dit);
        };
        Grid.SetColumn(boite, 2);
        g.Children.Add(boite);
        if (touche != "")
        {
            var croix = T("✕", 15, Doux);
            (croix.HorizontalAlignment, croix.VerticalAlignment, croix.Cursor, croix.ToolTip) = (HorizontalAlignment.Center, VerticalAlignment.Center, Cursors.Hand, "Enlever cette touche");
            croix.MouseLeftButtonUp += (_, _) => { string d = Attribuer(a, null); Aller("Raccourcis"); Dire(d); };
            Grid.SetColumn(croix, 3);
            g.Children.Add(croix);
        }
        return g;
    }

    // Enregistre la touche si elle convient ; rend ce qu'il faut dire au joueur.
    private string Attribuer(Commande a, Combinaison? c)
    {
        if (c is not { } k)
        {
            Changer(reglages with { Touches = new(reglages.Touches) { [a.Cle] = "" } });
            return $"« {a.Nom} » n'a plus de touche.";
        }
        if (k.Refus() is { } refus) return refus;
        if (Raccourcis.Effectives(reglages, Commandes).FirstOrDefault(x => x.Value == k && x.Key != a.Cle).Key is { } autre) return $"{k.Nom} sert déjà à « {Commandes.First(x => x.Cle == autre).Nom} ». Enlevez-la d'abord là-bas.";
        if (ecoute?.Libre(k) == false) return $"{k.Nom} est déjà prise par un autre programme : choisissez-en une autre.";
        Changer(reglages with { Touches = new(reglages.Touches) { [a.Cle] = k.Ecrire() } });
        return $"« {a.Nom} » : {k.Nom}. {k.Avertissement()}".TrimEnd();
    }

    // Pour les essais.
    public Commande[] EssaiAffiches => Affiches;
    public Reglages EssaiReglages { get => reglages; set => Changer(value); }
    public void EssaiCommande(string cle) => Commander(cle);
    public string EssaiTouche(string cle, Combinaison? c) => Attribuer(Commandes.First(a => a.Cle == cle), c);
    public void EssaiEcoute(Ecoute e) { ecoute = e; e.Vouloir(Raccourcis.Effectives(reglages, Commandes)); }
    public void EssaiMenu(MenuJeu m) { menuJeu = m; RemplirMenu(); }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
}
