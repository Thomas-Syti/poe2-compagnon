using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Compagnon.Deco;

namespace Compagnon;

// La recherche rapide (Ctrl+K) : une page, une action, un affichage à allumer ou le prix d'un objet, en deux lettres.
public sealed partial class Fenetre
{
    // Rester : la liste reste ouverte après (interrupteur, objet suivi).
    private sealed record Trouvaille(string Nom, string Detail, string Mots, Action Faire, bool? Allume = null, bool Rester = false, Brush? Teinte = null);

    private readonly Grid voile = new() { Visibility = Visibility.Collapsed, Background = B(0, 0, 0, 150) };
    private readonly StackPanel trouvees = new();
    private TextBox? question;
    private Trouvaille[] proposees = [];
    private int vise;

    // Sans accents ni majuscules : « équip » et « EQUIP » trouvent la même chose.
    private static string Simple(string t) => new([.. t.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).Select(char.ToLowerInvariant).Select(c => c == '\u2019' ? '\'' : c)]);

    private void CreerRapide()
    {
        question = Saisie("");
        (question.FontSize, question.Padding, question.BorderThickness) = (20, new(12, 8, 12, 8), new(0, 0, 0, 1));
        question.TextChanged += (_, _) => { vise = 0; Proposer(); };
        var aide = T("↑ ↓ pour choisir, Entrée pour ouvrir, Échap pour fermer. Noms d'objets en anglais, comme dans le jeu.", 12.5, Doux);
        aide.Margin = new(14, 6, 14, 10);
        var boite = Cadre(new StackPanel { Children = { question, new ScrollViewer { MaxHeight = 430, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = trouvees }, aide } }, new(4), B(18, 14, 11, 252), Or, true);
        (boite.Width, boite.VerticalAlignment, boite.HorizontalAlignment, boite.Margin) = (640, VerticalAlignment.Top, HorizontalAlignment.Center, new(20, 90, 20, 20));
        voile.Children.Add(boite);
        voile.MouseLeftButtonDown += (_, e) => { if (ReferenceEquals(e.OriginalSource, voile)) FermerRapide(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control) { OuvrirRapide(); e.Handled = true; }
            if (voile.Visibility != Visibility.Visible) return;
            if (e.Key == Key.Escape) FermerRapide();
            else if (e.Key == Key.Down) { vise = Math.Min(vise + 1, proposees.Length - 1); Peindre(); }
            else if (e.Key == Key.Up) { vise = Math.Max(vise - 1, 0); Peindre(); }
            else if (e.Key == Key.Enter && proposees.ElementAtOrDefault(vise) is { } t) Lancer(t);
            else return;
            e.Handled = true;
        };
    }

    private void OuvrirRapide(string debut = "")
    {
        voile.Visibility = Visibility.Visible;
        question!.Text = debut;
        vise = 0;
        Proposer();
        question.Focus();
        question.SelectAll();
    }
    private void FermerRapide() => voile.Visibility = Visibility.Collapsed;

    private void Lancer(Trouvaille t)
    {
        if (!t.Rester) FermerRapide();
        t.Faire();
        if (t.Rester) Proposer();
    }

    private IEnumerable<Trouvaille> Choses()
    {
        Trouvaille Page(string nom, string detail, string mots = "", Action? avant = null) => new(nom, detail, mots, () => { avant?.Invoke(); Aller(mots.StartsWith('>') ? mots[1..].Split(' ')[0] : nom); });
        void Onglet(string o) => Changer(reglages with { AchatsOnglet = o });
        yield return Page("Accueil", "L'essentiel du moment", "debut");
        if (Calculs.Present)
        {
            yield return Page("Personnage", "Dégâts, résistances, points faibles", "stats dps life fiche");
            yield return Page("Équipement", "Ce que vous portez", "stuff inventaire");
            yield return Page("Arbre", "Vos prochains points de talents", "talents passives skill tree");
            yield return Page("Builds", Calculs.Compte ? "Guide à suivre, vos personnages" : "Importer un personnage, guide à suivre", "import importer pob path of building guide maxroll mobalytics personnages");
            yield return Page("Comparer un objet", "Ce qu'il change pour vous", ">Comparer coller");
        }
        yield return Page("Atlas", "Vos prochains points d'Atlas", "arbre maps");
        yield return Page("Recherche dans le coffre", "Le texte qui éclaire les bonnes waystones ou tablettes", ">Recherche coffre stash ctrl f");
        yield return Page("Sessions", "Vos maps, leur durée, vos morts", "temps statistiques");
        yield return Page("Filtre de butin", "Un filtre avec les prix du jour", ">Filtre loot neversink");
        yield return Page("Bourse", "Prix, conversion, votre fortune", "prix monnaie currency divine chaos convertir");
        yield return Page("Acheter des tablettes", "Les meilleures pour votre budget", ">Achats tablet precursor", () => Onglet("Tablettes"));
        yield return Page("Acheter des waystones", "Riches, sans lignes dangereuses", ">Achats map", () => Onglet("Waystones"));
        yield return Page("Acheter de l'équipement", perso.Connu ? "L'outil cherche et essaie sur vous" : "Par lignes et par budget", ">Achats stuff upgrade ameliorer", () => Onglet("Équipement"));
        if (Calculs.Compte) yield return Page("Investir : tout l'équipement", "Quoi acheter ensemble pour un budget", ">Investir budget combinaison");
        yield return Page("Affichages en jeu", "Allumer, éteindre, touches, profils", ">Affichages modules overlay raccourcis touches");
        yield return Page("Réglages", "Lancement, connexion, sauvegarde", "options steam compte connexion");
        if (perso.Connu) foreach (var p in Achats.Places) yield return new($"Améliorer : {p}", pieces.FirstOrDefault(x => x.Place == p)?.Nom ?? "place vide", "acheter upgrade arme anneau casque botte gant ceinture amulette torse", () => Ameliorer(p));
        foreach (var t in Tablettes.Types) yield return new($"Chercher : {t}", "Achats, tablettes", "tablette acheter", () => { typeTablette = t; Onglet("Tablettes"); Aller("Achats"); });
        yield return new(reglages.ToutMasque ? "Tout réafficher en jeu" : "Tout masquer en jeu", ToucheDe("tout"), "cacher overlay", () => Commander("tout"), !reglages.ToutMasque, true);
        foreach (var (nom, dit, _) in Reglages.Profils) yield return new($"Profil {nom}", dit, "affichage preset mode", () => Profil(nom), reglages.ProfilActuel(Affiches.Select(a => a.Cle)) == nom, true);
        foreach (var a in Affiches) yield return new($"Affichage : {a.Nom}", "En jeu, " + (reglages.Allume(a.Cle) ? "allumé" : "éteint"), "overlay module " + a.Aide, () => Commander(a.Cle), reglages.Allume(a.Cle), true);
        if (Calculs.Compte) yield return new("Mettre à jour mon personnage", "Reprend l'équipement et l'arbre du jeu", "importer actualiser refresh", () => _ = MettreAJourAsync());
        yield return new("Relire l'écran du jeu", "Si un prix ou un conseil paraît faux", "actualiser bug", () => Commander("relire"));
        yield return new("Refaire mon filtre", "Avec les prix du jour", "filtre loot", CreerFiltre);
        yield return new("Copier la ligne pour Steam", "Pour ouvrir l'outil avec le jeu", "lancement", () => Copier(Steam.Ligne, "Ligne copiée. Steam : clic droit sur le jeu, Propriétés, Options de lancement, coller."));
    }

    private void Ameliorer(string p) { place = p; Changer(reglages with { AchatsOnglet = "Équipement" }); Aller("Achats"); }

    private void Proposer()
    {
        string q = Simple(question!.Text.Trim());
        var mots = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int Rang(string nom, string reste)
        {
            string n = Simple(nom);
            if (n.StartsWith(q)) return 0;
            if (mots.All(m => n.Contains(' ' + m) || n.StartsWith(m))) return 1;
            if (mots.All(n.Contains)) return 2;
            string r = n + " " + Simple(reste);
            return mots.All(r.Contains) ? 3 : 9;
        }
        var choses = Choses();
        if (q.Length == 0) { proposees = [.. choses.Where(c => c.Nom is "Bourse" or "Acheter de l'équipement" or "Acheter des tablettes" or "Acheter des waystones" or "Comparer un objet" or "Affichages en jeu" or "Atlas" || c.Nom.StartsWith("Tout "))]; Peindre(); return; }
        var l = choses.Select(c => (C: c, R: Rang(c.Nom, c.Detail + " " + c.Mots))).Where(x => x.R < 9).ToList();
        if (q.Length >= 2 && Taux.Livre is { } livre)
            l.AddRange(livre.Names.Select(n => (N: n, R: Rang(n, ""))).Where(x => x.R < 9).OrderBy(x => x.R).ThenBy(x => x.N.Length).Take(9).Select(x =>
            {
                var p = livre.Find(x.N)!;
                double t = Tendance(livre, x.N);
                bool suivi = reglages.Suivis.ContainsKey(x.N);
                return (new Trouvaille(x.N, $"{Conseil.Ecrire(p)}{(Math.Abs(t) >= 3 ? $"   {(t > 0 ? "▲" : "▼")} {Math.Min(999, Math.Abs(t)):0} % en 7 jours" : "")}{(suivi ? "   ★ suivi" : "")}", "", () => Suivre(x.N, !suivi), null, true, p.Divine >= 1 ? OrVif : Vert), x.R + (x.R == 0 ? 0 : 1));
            }));
        proposees = [.. l.OrderBy(x => x.Item2).Select(x => x.Item1).Take(14)];
        vise = Math.Clamp(vise, 0, Math.Max(0, proposees.Length - 1));
        Peindre();
    }

    private void Peindre()
    {
        trouvees.Children.Clear();
        for (int i = 0; i < proposees.Length; i++)
        {
            var t = proposees[i];
            int k = i;
            var d = new DockPanel();
            if (t.Allume is { } oui) { var p = Pastille(oui); DockPanel.SetDock(p, Dock.Right); d.Children.Add(p); }
            d.Children.Add(new StackPanel { Children = { T(t.Nom, 16, i == vise ? OrVif : Texte), T(t.Teinte is null ? t.Detail : t.Detail + (t.Detail.Contains('★') ? "   Entrée : ne plus suivre" : "   Entrée : suivre ce prix"), 13, t.Teinte ?? Doux) } });
            var b = new Border { Padding = new(14, 5, 14, 6), Background = i == vise ? B(255, 200, 110, 30) : Brushes.Transparent, Cursor = Cursors.Hand, Child = d };
            b.MouseEnter += (_, _) => { if (vise != k) { ((Border)trouvees.Children[vise]).Background = Brushes.Transparent; vise = k; b.Background = B(255, 200, 110, 30); } };
            b.MouseLeftButtonUp += (_, _) => Lancer(t);
            trouvees.Children.Add(b);
        }
        if (proposees.Length == 0) { var t = T(Taux.Livre is null ? "Rien de ce nom. Les prix des objets se chargent encore." : "Rien de ce nom. Pour un objet, écrivez son nom en anglais.", 15, Doux); t.Margin = new(14, 10, 14, 4); trouvees.Children.Add(t); }
        (trouvees.Children.Count > vise ? trouvees.Children[vise] as FrameworkElement : null)?.BringIntoView();
    }

    private static double Tendance(Poe2Pricer.Core.Market.PriceBook livre, string nom) => livre.Tendances.TryGetValue(nom, out var x) ? x : livre.Uniques.Where(u => u.Nom == nom).OrderByDescending(u => u.Annonces).Select(u => u.Tendance).FirstOrDefault();

    // ---- Les prix suivis : prévenu quand l'un bouge de 20 % depuis la dernière fois. ----

    private const decimal Mouvement = 0.2m;

    private void Suivre(string nom, bool oui)
    {
        var s = new Dictionary<string, decimal>(reglages.Suivis);
        if (oui && Taux.Livre?.Find(nom) is { Divine: > 0 } p) s[nom] = p.Divine; else s.Remove(nom);
        Changer(reglages with { Suivis = s });
        if (courante is "Accueil" or "Bourse") Aller(courante);
    }

    // Les prix suivis qui ont bougé ; leur nouveau prix devient le point de départ.
    public static (string Nom, decimal Avant, decimal Apres)[] Bouges(IReadOnlyDictionary<string, decimal> suivis, Func<string, decimal?> prix) =>
        [.. suivis.Select(s => (s.Key, s.Value, prix(s.Key) ?? 0)).Where(x => x.Item3 > 0 && x.Value > 0 && Math.Abs(x.Item3 / x.Value - 1) >= Mouvement)];

    private void SurveillerSuivis()
    {
        if (Taux.Livre is not { } livre || reglages.Suivis.Count == 0) return;
        var bouges = Bouges(reglages.Suivis, n => livre.Find(n)?.Divine);
        if (bouges.Length == 0) return;
        var s = new Dictionary<string, decimal>(reglages.Suivis);
        foreach (var b in bouges) s[b.Nom] = b.Apres;
        Changer(reglages with { Suivis = s });
        string E(decimal d) => Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(d, livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine });
        string dit = string.Join("\n", bouges.Take(4).Select(b => $"{(b.Apres > b.Avant ? "▲" : "▼")} {b.Nom} : {E(b.Avant)} → {E(b.Apres)}"));
        Journal.Noter("prix suivis : " + dit.Replace("\n", " ; "));
        Prevenir("Un prix que vous suivez a bougé", dit);
    }

    // Une notification de Windows, si le joueur les veut.
    private readonly List<string> prevenus = []; // pour les essais : ce qui a été dit
    private void Prevenir(string titre, string texte) { if (reglages.Notifications) prevenus.Add(titre + " : " + texte); if (reglages.Notifications) icone?.ShowBalloonTip(6000, titre, texte, System.Windows.Forms.ToolTipIcon.None); }
}
