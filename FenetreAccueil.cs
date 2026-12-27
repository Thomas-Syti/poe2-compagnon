using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Compagnon.Deco;

namespace Compagnon;

// L'accueil : les gestes courants d'abord, puis ce qui compte vraiment, et où en est la journée.
public sealed partial class Fenetre
{
    // Un gros bouton : ce qu'il fait, et une phrase courte.
    private static FrameworkElement Geste(string nom, string aide, Action action)
    {
        var t = Capitales(nom, 18, OrVif);
        var g = Cadre(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { t, T(aide, 13, Doux) } }, new(16, 9, 14, 11), FondBouton);
        (g.Margin, g.Cursor, g.MinHeight) = (new(0, 0, 12, 12), System.Windows.Input.Cursors.Hand, 74);
        var fond = (Border)g.Children[0];
        g.MouseEnter += (_, _) => (fond.Background, t.Foreground) = (FondBoutonVif, Brushes.White);
        g.MouseLeave += (_, _) => (fond.Background, t.Foreground) = (FondBouton, OrVif);
        g.MouseLeftButtonUp += (_, _) => action();
        return g;
    }

    private static Grid Grille(int colonnes, IEnumerable<FrameworkElement> e)
    {
        var g = new Grid { Margin = new(0, 0, -12, 2) };
        for (int i = 0; i < colonnes; i++) g.ColumnDefinitions.Add(new());
        int n = 0;
        foreach (var x in e)
        {
            if (n % colonnes == 0) g.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetRow(x, n / colonnes);
            Grid.SetColumn(x, n++ % colonnes);
            g.Children.Add(x);
        }
        return g;
    }

    // Une ligne et le bouton qui mène à la solution.
    private static FrameworkElement Tache(string texte, Brush c, string bouton, Action action)
    {
        var b = Bouton(bouton, action, true);
        (b.Margin, b.VerticalAlignment) = (new(12, 3, 0, 3), VerticalAlignment.Center);
        DockPanel.SetDock(b, Dock.Right);
        return new DockPanel { Children = { b, Point(texte, c) } };
    }

    private UIElement PageAccueil()
    {
        var pile = new StackPanel { Children = { TitrePage(perso.Connu ? $"Bonjour {perso.Nom}" : "Bonjour", perso.Connu ? $"{perso.Classe}, niveau {perso.Niveau}{(Calculs.Compte ? "" : $", importé {Il_y_a(DateImport())}")}" : "Que voulez-vous faire ?") } };

        void Acheter(string onglet) { Changer(reglages with { AchatsOnglet = onglet }); Aller("Achats"); }
        pile.Children.Add(Grille(3,
        [
            Geste("Combien ça vaut ?", "Tapez le nom d'un objet (Ctrl+K)", () => OuvrirRapide()),
            Geste("Améliorer une pièce", perso.Connu ? "L'outil cherche et l'essaie sur vous" : "Chercher par lignes et par budget", () => Acheter("Équipement")),
            Calculs.Present ? Geste("Comparer un objet", perso.Connu ? "Celui que vous venez de copier" : "Demande votre personnage", () => Aller("Comparer")) : Geste("Filtre de butin", "Avec les prix du jour", () => Aller("Filtre")),
            Geste("Tablettes", "Les meilleures pour votre budget", () => Acheter("Tablettes")),
            Geste("Waystones", "Riches, sans lignes dangereuses", () => Acheter("Waystones")),
            Geste("Affichages en jeu", reglages.ToutMasque ? "Tout est masqué en ce moment" : $"{Affiches.Count(a => reglages.Allume(a.Cle))} allumés sur {Affiches.Length}", () => Aller("Affichages")),
        ]));

        if (!perso.Connu && Calculs.Present) pile.Children.Add(CarteSansPerso("Avec votre personnage, l'outil dit si un objet est mieux que le vôtre, trouve quoi acheter et où mettre vos points. Tout le reste marche déjà sans lui."));

        // Le plus important d'abord, cinq lignes au plus.
        var faire = new List<UIElement>();
        if (!Calculs.Compte && perso.Connu && (DateTime.Now - DateImport()).TotalDays >= 7) faire.Add(Tache($"Votre personnage a été importé {Il_y_a(DateImport())} : ses chiffres ont pu changer.", Ambre, "Importer", () => Aller("Builds")));
        // Le jeu annonce chaque niveau dans son journal : un personnage gardé plus bas est dépassé.
        if (perso.Connu && Session.NiveauDe(perso.Nom) is var haut && haut > perso.Niveau) faire.Add(Tache($"Vous êtes niveau {haut} dans le jeu, mais votre personnage gardé est niveau {perso.Niveau} : les conseils sont en retard.", Ambre, Calculs.Compte ? "Mettre à jour" : "Importer", () => { if (Calculs.Compte) _ = MettreAJourAsync(); else Aller("Builds"); }));
        foreach (var v in reglages.Veilles.Where(v => v.Active && v.Trouvee is not null)) faire.Add(Tache($"Veille « {v.Nom} » : {v.Trouvee}", Vert, "Voir", () => OuvrirVeille(v)));
        if (arbre.Connu && arbre.Suivi(reglages.GuideALaLettre) is { } plan && plan.Maintenant.Length > 0) faire.Add(Tache($"{plan.Maintenant.Length} {(plan.Maintenant.Length > 1 ? "changements" : "changement")} à faire dans l'arbre, d'abord {plan.Maintenant[0].N.Nom.Trim()}.", Vert, "Voir l'arbre", () => Aller("Arbre")));
        if (arbre.Connu && arbre.Quetes.Length > 0) faire.Add(Tache($"{arbre.Quetes.Length} récompenses définitives à aller chercher : {string.Join(", ", arbre.Quetes.Take(3).Select(q => q.Nom))}.", Ambre, "Détails", () => Aller("Arbre")));
        foreach (var c in perso.Conseils().Where(c => c.Alerte).Take(3)) faire.Add(Tache(c.Texte, Ambre, "Détails", () => Aller("Personnage")));
        if (caches is { Length: > 0 }) faire.Add(Tache($"Votre filtre cache {caches.Length} objets chers : {string.Join(", ", caches.Take(2).Select(c => c.Nom))}.", Ambre, "Voir le filtre", () => Aller("Filtre")));
        if (faire.Count > 0) pile.Children.Add(Carte("Le plus important", [.. faire.Take(6)]));

        // Les prochains points, un par arbre, sur deux colonnes.
        var points = new List<FrameworkElement>();
        FrameworkElement Prochain(string ou, string quoi, string page)
        {
            var l = new DockPanel { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, Margin = new(0, 2, 24, 2) };
            var a = T(ou, 14, Doux);
            a.Width = 130;
            DockPanel.SetDock(a, Dock.Left);
            var q = T(quoi, 15);
            l.Children.Add(a);
            l.Children.Add(q);
            l.MouseEnter += (_, _) => q.Foreground = OrVif;
            l.MouseLeave += (_, _) => q.Foreground = Texte;
            l.MouseLeftButtonUp += (_, _) => Aller(page);
            return l;
        }
        if (arbre.Connu && arbre.Suivi(reglages.GuideALaLettre)?.PlusTard.FirstOrDefault() is { } p) points.Add(Prochain($"Niveau {p.Niveau}", p.N.Nom.Trim(), "Arbre"));
        foreach (var a in Atlas.Donnees.Arbres.Where(a => Atlas.Vus(a.Cle).Count > 0))
            if (Atlas.Pas(Atlas.Plan(a.Cle, reglages), Atlas.Pris(a.Cle)).FirstOrDefault() is { } s) points.Add(Prochain(a.Nom, s.But.Nom, "Atlas"));
        pile.Children.Add(Carte("Vos prochains points", points.Count > 0 ? Grille(2, points) : T("Ouvrez une fois chaque arbre d'Atlas dans le jeu : l'outil les lit à l'écran et vous dira ici le prochain point de chacun.", 15, Doux)));

        var jour = Session.Maps().Where(m => m.Debut.Date == DateTime.Today).ToArray();
        var gauche = Carte("Aujourd'hui", jour.Length == 0 ? T("Pas encore de map aujourd'hui.", 15, Doux) : TuilesSession(jour), Bouton("Voir mes sessions", () => Aller("Sessions"), true));
        FrameworkElement droite;
        if (prix?.Livre is { } livre && Fortune.Lire() is { Count: > 0 } coffre)
        {
            string E(decimal v) => Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(Math.Abs(v), livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine });
            var g = Fortune.Bilan(livre);
            var l = new List<UIElement> { T(E(coffre.Values.Sum(o => Fortune.Valeur(o, livre))), 30, OrVif, true), T($"{coffre.Count} onglets lus" + (g is { Lignes.Length: > 0 } b ? $", {(b.Gain < 0 ? "−" : "+")}{E(b.Gain)} aujourd'hui" : ""), 15, Doux) };
            foreach (var (nom, valeur, t) in AVendre(coffre, livre).Take(2)) l.Add(T($"▼ {nom} ({E(valeur)}) perd {Math.Abs(t):0} % en 7 jours : à vendre d'abord.", 13.5, Ambre));
            l.Add(Bouton("Voir la Bourse", () => Aller("Bourse"), true));
            droite = Carte("Votre coffre", [.. l]);
        }
        else droite = Carte("Votre coffre", T(prix?.Livre is null ? EtatPrix : "Ouvrez vos onglets dans le jeu, un par un : l'outil les lit à l'écran et fait le total.", 15, Doux));
        pile.Children.Add(DeuxColonnes(gauche, droite));
        if (CarteSuivis() is { } suivis) pile.Children.Add(suivis);
        pile.Children.Add(Repli("astuces", "Dans le jeu", "Ce que fait l'outil pendant que vous jouez", false, () => [Point("Survolez un objet : son prix s'affiche. Ouvrez un onglet du coffre : il est compté en silence.", Texte), Point(Calculs.Present ? "Ctrl+C sur une pièce : gains et pertes face à la vôtre." + (Calculs.Compte ? " Et son prix de vente, si elle est rare." : "") : "Ctrl+C sur une monnaie, un Omen, une rune ou une gemme : son prix.", Texte),
            .. new[] { ("tout", "tout masquer ou tout réafficher"), ("menu", "le menu posé sur le jeu"), ("chercher", "la recherche rapide"), ("marche-lire", "comparer dans le marché"), ("capture", "capture avec les étiquettes"), ("relire", "relire l'écran") }.Where(x => ToucheDe(x.Item1) != "").Select(x => (UIElement)Point($"{ToucheDe(x.Item1)} : {x.Item2}.", Texte))]));
        return pile;
    }

    // Ce qui perd de la valeur dans le coffre, du plus cher au moins cher.
    public static IEnumerable<(string Nom, decimal Valeur, double Tendance)> AVendre(IReadOnlyDictionary<string, Onglet> coffre, Poe2Pricer.Core.Market.PriceBook livre) =>
        coffre.Values.SelectMany(o => o.Tas).GroupBy(t => t.Nom).Where(g => g.Key is not ("Divine Orb" or "Chaos Orb" or "Exalted Orb")).Select(g => (g.Key, g.Sum(t => t.Nombre) * (livre.Find(g.Key)?.Divine ?? 0), Tendance(livre, g.Key)))
            .Where(x => x.Item3 <= -15 && x.Item2 * livre.ExaltedPerDivine >= 30).OrderByDescending(x => x.Item2);

    private FrameworkElement? CarteSuivis()
    {
        if (Taux.Livre is not { } livre || reglages.Suivis.Count == 0) return null;
        var l = new StackPanel();
        foreach (var n in reglages.Suivis.Keys.Order())
        {
            if (livre.Find(n) is not { } p) continue;
            double t = Tendance(livre, n);
            var d = new DockPanel { Margin = new(0, 2, 0, 2) };
            var croix = T("✕", 14, Doux);
            (croix.Cursor, croix.ToolTip, croix.Margin) = (System.Windows.Input.Cursors.Hand, "Ne plus suivre", new(14, 0, 4, 0));
            croix.MouseLeftButtonUp += (_, _) => Suivre(n, false);
            var e = T(Math.Abs(t) < 3 ? "stable" : $"{(t > 0 ? "▲" : "▼")} {Math.Min(999, Math.Abs(t)):0} % en 7 jours", 13.5, Math.Abs(t) < 3 ? Doux : t > 0 ? Vert : Rouge);
            (e.Width, e.TextAlignment) = (150, TextAlignment.Right);
            var v = T(Conseil.Ecrire(p), 15, OrVif);
            (v.Width, v.TextAlignment) = (110, TextAlignment.Right);
            foreach (var x in new[] { croix, e, v }) { DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); }
            d.Children.Add(T(n, 15));
            l.Children.Add(d);
        }
        return Carte("Prix suivis", l, T("Vous êtes prévenu quand un prix bouge de 20 %. Ajoutez-en avec la recherche rapide ou dans la Bourse, avec l'étoile.", 13, Doux));
    }

    // Une page qui a besoin du personnage : ce que l'import apporterait, et le bouton.
    private FrameworkElement CarteSansPerso(string apport) => Carte("Votre personnage",
        T(apport, 15), Calculs.Compte && !calculs.Pret ? T(calculs.Etat + ".", 13.5, Ambre) : new StackPanel(),
        Calculs.Compte ? new WrapPanel { Children = { Bouton("Lire mon personnage", () => _ = ReprendreAsync()), Bouton("Me connecter à Path of Exile", () => _ = ConnecterAsync(), true) } } : Bouton("Importer mon personnage", () => Aller("Builds")),
        T(Calculs.Compte ? "Il est lu depuis votre compte, puis gardé sur ce PC." : "Un code ou un lien Path of Building suffit, sans compte ni mot de passe. Il reste sur ce PC.", 13, Doux));

    // Un bloc qui s'ouvre et se ferme ; son état reste tant que la fenêtre est ouverte.
    private readonly Dictionary<string, bool> replis = [];
    private FrameworkElement Repli(string cle, string titre, string resume, bool ouvert, Func<UIElement[]> contenu)
    {
        bool oui = replis.GetValueOrDefault(cle, ouvert);
        var fleche = T(oui ? "▾" : "▸", 18, OrVif);
        fleche.Margin = new(0, 0, 10, 0);
        DockPanel.SetDock(fleche, Dock.Left);
        var textes = new StackPanel { Children = { Capitales(titre, 17, Or) } };
        if (!oui && resume != "") textes.Children.Add(T(resume, 13.5, Doux));
        var tete = new DockPanel { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, Children = { fleche, textes } };
        tete.MouseEnter += (_, _) => ((TextBlock)textes.Children[0]).Foreground = OrVif;
        tete.MouseLeave += (_, _) => ((TextBlock)textes.Children[0]).Foreground = Or;
        tete.MouseLeftButtonUp += (_, _) => { replis[cle] = !oui; Aller(courante); };
        var pile = new StackPanel { Children = { tete } };
        if (oui) foreach (var e in contenu()) pile.Children.Add(e);
        var g = Cadre(pile, new(18, 10, 18, 12), FondCarte);
        g.Margin = new(0, 0, 0, 14);
        return g;
    }

    private static string Il_y_a(DateTime d) => (DateTime.Now - d) switch { { TotalHours: < 1 } => "il y a moins d'une heure", { TotalHours: < 24 } t => $"il y a {(int)t.TotalHours} h", { TotalDays: < 2 } => "hier", var t => $"il y a {(int)t.TotalDays} jours" };
}
