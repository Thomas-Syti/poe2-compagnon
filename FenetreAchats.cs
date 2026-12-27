using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Compagnon.Modules;
using static Compagnon.Deco;

namespace Compagnon;

// La page Achats : équipement (général ou d'après le personnage), tablettes, waystones.
public sealed partial class Fenetre
{
    private void ChezVendeur(string adresse)
    {
        Ouvrir(adresse);
        Dire("Le site officiel s'ouvre sur l'annonce : cliquez « Travel to Hideout ». Elle n'y est plus ? Elle vient d'être vendue.");
    }

    // Page Achats, partie tablettes.
    private bool toutesLignes;
    private bool enTablettes { get => reglages.AchatsOnglet == "Tablettes"; set { if (value != enTablettes) Changer(reglages with { AchatsOnglet = value ? "Tablettes" : "Équipement" }); } }
    private bool enWaystones { get => reglages.AchatsOnglet == "Waystones"; set { if (value != enWaystones) Changer(reglages with { AchatsOnglet = value ? "Waystones" : "Équipement" }); } }
    private readonly Waystones waystones;
    private OffreWaystone[]? waystonesVues;
    private string typeTablette { get => reglages.TabletteType; set => Changer(reglages with { TabletteType = value }); }
    // Deux au départ : la rareté laisse quatre lignes, et le tri par valeur fait passer les plus fortes devant.
    private int auMoins { get => reglages.TabletteMinimum.GetValueOrDefault(typeTablette, 2); set => Changer(reglages with { TabletteMinimum = new(reglages.TabletteMinimum) { [typeTablette] = value } }); }
    private readonly Dictionary<string, HashSet<string>> lignesVoulues = [];
    private OffreTablette[]? tablettesVues;
    private string typeCherche = "";
    private readonly Tablettes tablettes;

    private HashSet<string> Voulues(string type) => lignesVoulues.TryGetValue(type, out var v) ? v : lignesVoulues[type] =
        // Vos derniers choix ; sinon les lignes conseillées.
        reglages.LignesTablettes.TryGetValue(type, out var gardees) ? [.. gardees] : [.. Tablettes.Lignes(type).Where(l => l.Bonne).Select(l => l.Stat)];

    // Une étoile devant les lignes recommandées, cochées ou non.
    private static FrameworkElement CaseTablette(LigneTablette l, bool cochee, Action<bool> change)
    {
        var etoile = T(l.Bonne ? "★" : "", 15, OrVif);
        (etoile.Width, etoile.VerticalAlignment, etoile.Margin) = (18, VerticalAlignment.Center, new(0, 5, 0, 0));
        DockPanel.SetDock(etoile, Dock.Left);
        return new DockPanel { Children = { etoile, Case(l.Texte, "", cochee, change) } };
    }
    private static TextBlock Legende() => T("★ = recommandé", 14, OrVif);

    private void RemplirTablettes(StackPanel pile)
    {
        TextBlock Mot(string t) { var x = Capitales(t, 15, Or); x.Margin = new(0, 8, 0, 0); return x; }
        var voulues = Voulues(typeTablette);
        var propres = new WrapPanel();
        var communes = new WrapPanel();
        // Les recherchées et celles cochées ; les autres sur demande, la liste est longue.
        foreach (var l in Tablettes.Lignes(typeTablette).Where(l => toutesLignes || l.Bonne || voulues.Contains(l.Stat)))
        {
            var c = CaseTablette(l, voulues.Contains(l.Stat), v =>
            {
                if (v) voulues.Add(l.Stat); else voulues.Remove(l.Stat);
                Changer(reglages with { LignesTablettes = new(reglages.LignesTablettes) { [typeTablette] = [.. voulues] } });
            });
            (c.Margin, c.Width) = (new(0, 4, 14, 0), 400);
            (l.Propre ? propres : communes).Children.Add(c);
        }
        string cours = prix?.Livre is { } livre && livre.Uniques.FirstOrDefault(u => u.Genre == "PrecursorTablets" && u.Nom == typeTablette && u.Variante == "Rare") is { } u
            ? $"Prix courant d'une {typeTablette} rare, toutes lignes confondues : {Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(u.Divine, livre.ExaltedPerDivine, u.Annonces, "") { ChaosPerDivine = livre.ChaosPerDivine })}." : "";
        pile.Children.Add(Carte("Votre demande",
            Mot("Type de tablette"), Choix(Tablettes.Types, typeTablette, v => { typeTablette = v; Aller("Achats"); }), T(cours, 13.5, Doux),
            DeuxColonnes(new StackPanel { Children = { Mot("Budget au plus"), ChampBudget() } }, new StackPanel { Children = { Mot("Bonnes lignes au moins"), Choix(["1", "2", "3", "4"], auMoins.ToString(), v => auMoins = int.Parse(v)) } }),
            Legende(), propres.Children.Count > 0 ? new StackPanel { Children = { Mot($"Lignes propres à {typeTablette}"), propres } } : new StackPanel(), Mot("Lignes communes à toutes"), communes,
            Bouton("Revenir aux recommandés", () => { lignesVoulues.Remove(typeTablette); Changer(reglages with { LignesTablettes = new(reglages.LignesTablettes.Where(x => x.Key != typeTablette)) }); Aller("Achats"); }, true),
            Case("Montrer toutes les lignes possibles", "Cochées d'office : celles que les guides de la 1.0 mettent en tête.", toutesLignes, v => { toutesLignes = v; Aller("Achats"); }),
            BoutonsChercher(() => _ = ChercherTablettesAsync(), PageTablettes)));
        if (CarteVeilles() is { } veilles) pile.Children.Add(veilles);
        if (tablettesVues is not { } vues || typeCherche != typeTablette) return;
        if (vues.Length == 0) { pile.Children.Add(Carte("Résultat", T("Aucune tablette pleine avec ces lignes à ce prix. Montez le budget, ou baissez le nombre de bonnes lignes.", 16))); return; }
        var liste = new StackPanel { Children = { T("★ = recommandé. En vert : les lignes que vous avez cochées.", 13, Doux), T($"{tablettes.Vues} annonces lues, {typeCherche}, toutes avec leurs 10 utilisations. En haut, les lignes les plus fortes pour leur prix.", 14) } };
        foreach (var o in vues)
        {
            var g = new Grid { Margin = new(8, 7, 4, 8) };
            foreach (var l in new[] { new GridLength(170), new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new() { Width = l });
            var nom = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(o.Prix, 18, OrVif, true), T(o.Nom, 13.5, o.Rarete == "MAGIC" ? Magique : Rare), T($"{o.Vendeur}, {o.Age}", 12, Doux) } };
            var mods = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 10, 0) };
            foreach (var (texte, voulue, conseillee) in o.Lignes)
            {
                var m = T("", 13.5, voulue ? Vert : Doux);
                m.Inlines.Add(new System.Windows.Documents.Run(conseillee ? "★ " : "    ") { Foreground = OrVif });
                m.Inlines.Add(texte);
                mods.Children.Add(m);
            }
            var aller = Bouton("Aller chez le vendeur", () => ChezVendeur(o.Adresse), true);
            (aller.VerticalAlignment, aller.Margin) = (VerticalAlignment.Center, new(0));
            Grid.SetColumn(mods, 1);
            Grid.SetColumn(aller, 2);
            foreach (var e in new UIElement[] { nom, mods, aller }) g.Children.Add(e);
            liste.Children.Add(new Border { BorderBrush = BronzeSombre, BorderThickness = new(0, 0, 0, 1), Child = g });
        }
        pile.Children.Add(Carte("Bonnes tablettes", liste));
        var suite = new WrapPanel { Margin = new(0, -6, 0, 12) };
        if (Calculs.Compte) suite.Children.Add(Bouton("Surveiller cette recherche", () => Surveiller("Tablettes", typeTablette), true));
        if (tablettes.Lien is { } lien) suite.Children.Add(Bouton("Ouvrir cette recherche sur le site", () => Ouvrir(lien), true));
        pile.Children.Add(suite);
    }

    // Avec un compte : l'outil lit les annonces et les classe. Sans : le site officiel, déjà rempli.
    private UIElement BoutonsChercher(Action chercher, Func<string?> page)
    {
        void Aller2() { if (page() is { } a) { Ouvrir(a); Dire("Ouvert dans votre navigateur : le moins cher est en haut. Connectez-vous sur le site s'il le demande."); } }
        var p = new StackPanel();
        foreach (var e in Calculs.Compte ? new UIElement[] { Bouton(achatsEnCours ? "Recherche en cours..." : "Chercher", chercher), Bouton("Voir les moins chères sur le site", Aller2, true) }
            : [Bouton("Voir les moins chères sur le site", Aller2), T("Sur le site : « Travel to Hideout » vous emmène chez le vendeur. Il faut y être connecté avec votre compte Path of Exile.", 13, Doux)]) p.Children.Add(e);
        return p;
    }

    private string? PageWaystones() => BudgetExalts() is { } max && LigueSite() is { } l ? Waystones.Page(l, reglages.WaystoneTier == 16 ? 16 : 15, reglages.WaystoneMinis, reglages.WaystoneRetours, reglages.WaystoneSauf, max) : null;

    // Autant de lignes cochées que de bonnes lignes demandées, au moins.
    private bool Assez(int cochees)
    {
        if (cochees >= auMoins) return true;
        Dire(cochees == 0 ? "Cochez au moins une ligne." : $"Vous demandez {auMoins} bonnes lignes, mais {cochees} {(cochees > 1 ? "sont cochées" : "est cochée")} : cochez-en d'autres, ou demandez-en moins.");
        return false;
    }

    private string? PageTablettes()
    {
        var lignes = Tablettes.Lignes(typeTablette).Where(l => Voulues(typeTablette).Contains(l.Stat)).ToArray();
        if (!Assez(lignes.Length)) return null;
        return BudgetExalts() is { } max && LigueSite() is { } l ? Tablettes.Page(l, typeTablette, lignes, auMoins, max) : null;
    }

    private string? LigueSite()
    {
        if (prix?.Livre?.League is { Length: > 0 } l) return l;
        Dire("Les prix du jour se chargent encore : réessayez dans un instant.");
        return null;
    }

    private void RemplirWaystones(StackPanel pile)
    {
        // La demande et ses résultats d'abord, les critères ensuite.
        pile.Children.Add(Carte("Votre budget, par waystone", ChampBudget(), T($"T{(reglages.WaystoneTier == 16 ? 16 : 15)}{string.Concat(reglages.WaystoneMinis.Where(m => m.Value > 0).Select(m => $", {m.Key} {m.Value} % et plus"))}{(reglages.WaystoneSauf.Length > 0 ? $", sans {reglages.WaystoneSauf.Length} lignes dangereuses" : "")}. Tout se change plus bas.", 14, Doux), BoutonsChercher(() => _ = ChercherWaystonesAsync(), PageWaystones)));
        ResultatsWaystones(pile);
        foreach (var c in CriteresWaystones(() => { }, false)) pile.Children.Add(c);
    }

    private void ResultatsWaystones(StackPanel pile)
    {
        if (waystonesVues is not { } vues) return;
        if (vues.Length == 0) { pile.Children.Add(Carte("Résultat", T("Aucune waystone comme ça à ce prix. Baissez un minimum, ou montez le budget.", 15, Doux))); return; }
        var liste = new StackPanel { Children = { T($"{waystones.Vues} annonces lues. En haut, ce qui rapporte le plus pour son prix.", 13.5, Doux) } };
        foreach (var o in vues)
        {
            var texte = new StackPanel { Children = { Capitales($"{o.Nom}   T{o.Tier}", 17, o.Rarete.Equals("Rare", StringComparison.OrdinalIgnoreCase) ? Rare : Magique) } };
            texte.Children.Add(T(string.Join("   ", o.Chiffres.Where(c => c.Value > 0).Select(c => $"{c.Key} {c.Value} %")), 14, Vert));
            foreach (var d in o.Dangers) texte.Children.Add(T((d.Risque == 2 ? "✖ " : "▲ ") + d.Texte, 13.5, d.Risque == 2 ? Rouge : Ambre));
            if (o.Retours is { } n) texte.Children.Add(T(n == 0 ? "Une seule vie" : $"{n} retour{(n > 1 ? "s" : "")} possible{(n > 1 ? "s" : "")}", 13, Doux));
            var droite = new StackPanel { Width = 230, Margin = new(12, 0, 0, 0), Children = { Capitales(o.Prix, 18, OrVif), T($"{o.Vendeur}, {o.Age}", 13, Doux), Bouton("Aller chez le vendeur", () => ChezVendeur(o.Adresse), true) } };
            var ligne = new DockPanel { Margin = new(0, 10, 0, 0) };
            DockPanel.SetDock(droite, Dock.Right);
            ligne.Children.Add(droite);
            ligne.Children.Add(texte);
            liste.Children.Add(ligne);
        }
        pile.Children.Add(Carte("Bonnes waystones", liste));
        if (waystones.Lien is { } lien) pile.Children.Add(Bouton("Ouvrir cette recherche sur le site", () => Ouvrir(lien)));
    }

    private async Task ChercherWaystonesAsync()
    {
        if (achatsEnCours) { Dire("Une recherche est déjà en cours."); return; }
        if (BudgetExalts() is not { } max) return;
        achatsEnCours = true;
        Aller("Achats");
        try
        {
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            var r = reglages;
            waystonesVues = await Task.Run(() => waystones.ChercherAsync(r.WaystoneTier == 16 ? 16 : 15, r.WaystoneMinis, r.WaystoneRetours, r.WaystoneSauf, max, t => Dispatcher.BeginInvoke(() => Dire(t))));
            await Dispatcher.InvokeAsync(() => { });
            Dire("");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { achatsEnCours = false; if (courante == "Achats") Aller("Achats"); }
    }

    public async Task EssaiWaystonesAsync(double max, Action<string> dit)
    {
        enWaystones = true;
        if (!await calculs.OuvrirAsync()) { dit(calculs.Etat); return; }
        waystonesVues = await waystones.ChercherAsync(15, reglages.WaystoneMinis, 0, reglages.WaystoneSauf, max, dit);
        dit($"{waystones.Vues} annonces");
        foreach (var o in waystonesVues) dit($"{o.Prix} | {o.Vendeur} | note {o.Note:0.0} | {string.Join(", ", o.Chiffres.Where(c => c.Value > 0).Select(c => c.Key + " " + c.Value))} | retours {o.Retours} | {string.Join(" ; ", o.Dangers.Select(d => d.Texte))}");
        foreach (var o in waystonesVues.Take(2)) dit(Uri.UnescapeDataString(o.Adresse));
    }

    private async Task ChercherTablettesAsync()
    {
        if (achatsEnCours) { Dire("Une recherche est déjà en cours."); return; }
        if (BudgetExalts() is not { } max) return;
        string type = typeTablette;
        var lignes = Tablettes.Lignes(type).Where(l => Voulues(type).Contains(l.Stat)).ToArray();
        if (!Assez(lignes.Length)) return;
        achatsEnCours = true;
        Aller("Achats");
        try
        {
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            int n = auMoins;
            await LibererAsync();
            tablettes.Arret = (arret = new()).Token;
            tablettesVues = await Task.Run(() => tablettes.ChercherAsync(type, lignes, n, max, t => Dispatcher.BeginInvoke(() => Dire(t))));
            typeCherche = type;
            await Dispatcher.InvokeAsync(() => { });
            arret = null;
            Dire(tablettesVues.Length == 0 ? "Aucune tablette comme ça à ce prix." : $"{tablettesVues.Length} tablettes trouvées, les meilleures pour leur prix en haut.");
        }
        catch (Exception e) when (Prevu(e)) { arret = null; Dire(e.Message); }
        finally { achatsEnCours = false; if (courante == "Achats") Aller("Achats"); }
    }

    public void EssaiPageTablettes(string type) { (enTablettes, typeTablette) = (true, type); Aller("Achats"); }

    // Essai : chaque type garde son budget, sa monnaie, ses lignes et son minimum, après avoir fermé et rouvert.
    public static string[] EssaiReglagesTablettes()
    {
        var avant = Reglages.Lire();
        var dits = new List<string>();
        void V(string nom, bool ok) => dits.Add((ok ? "bon  " : "FAUX ") + "réglages : " + nom);
        try
        {
            new Reglages { Budget = 5, Devise = "chaos", LignesTablettes = new() { ["Ritual Tablet"] = ["ancienne"] } }.Ecrire();
            var f = new Fenetre();
            V("premier lancement : ses valeurs, ses anciens choix gardés de côté", f.reglages.BudgetPour("Ritual Tablet") == new BudgetGarde(5, "chaos") && f.reglages.LignesTablettes.Count == 0 && f.reglages.LignesTablettesAvant.ContainsKey("Ritual Tablet"));
            string[] Conseillees(string t) => [.. Tablettes.Lignes(t).Where(l => l.Bonne).Select(l => l.Stat)];
            V("recommandées cochées d'office", Tablettes.Types.All(t => f.Voulues(t).SetEquals(Conseillees(t))));
            f.EssaiPageTablettes("Ritual Tablet");
            (f.budget, f.devise, f.auMoins) = (7, "exalted", 3);
            string otee = Conseillees("Ritual Tablet")[0], mise = Tablettes.Lignes("Ritual Tablet").First(l => !l.Bonne).Stat;
            f.Voulues("Ritual Tablet").Remove(otee);
            f.Voulues("Ritual Tablet").Add(mise);
            f.Changer(f.reglages with { LignesTablettes = new(f.reglages.LignesTablettes) { ["Ritual Tablet"] = [.. f.Voulues("Ritual Tablet")] } });
            f.EssaiPageTablettes("Overseer Tablet");
            V("un type nouveau reprend le dernier budget de tablette", (f.budget, f.devise) == (7m, "exalted"));
            (f.budget, f.devise, f.auMoins) = (2, "divine", 1);
            f.enWaystones = true;
            (f.budget, f.devise) = (9, "chaos");
            f.reglages.AvecBudget("Équipement", new(40, "divine")).Ecrire();
            var g = new Fenetre();
            var r = g.reglages;
            V("budgets par type et par page", r.BudgetPour("Ritual Tablet") == new BudgetGarde(7, "exalted") && r.BudgetPour("Overseer Tablet") == new BudgetGarde(2, "divine") && r.BudgetPour("Waystones") == new BudgetGarde(9, "chaos") && r.BudgetPour("Équipement") == new BudgetGarde(40, "divine") && r.BudgetPour("Investir") == new BudgetGarde(5, "chaos"));
            V("lignes changées par le joueur", !g.Voulues("Ritual Tablet").Contains(otee) && g.Voulues("Ritual Tablet").Contains(mise) && g.Voulues("Overseer Tablet").SetEquals(Conseillees("Overseer Tablet")));
            f.enTablettes = true;
            f.typeTablette = "Overseer Tablet";
            f.auMoins = 4;
            f.lignesVoulues["Overseer Tablet"] = [.. Conseillees("Overseer Tablet").Take(3)];
            V("4 demandées, 3 cochées : dit et refusé", !f.Assez(3) && f.message.Text.Contains("3 sont cochées") && f.Assez(4));
            V("lien du site : 4 lignes", Uri.UnescapeDataString(Tablettes.Page("L", "Overseer Tablet", [.. Tablettes.Lignes("Overseer Tablet").Where(l => l.Bonne)], 4, 100)).Contains("\"count\",\"value\":{\"min\":4}"));
            V("flèches du budget", new[] { ("chaos", 5m, 6m, 4m), ("chaos", 20m, 25m, 19m), ("chaos", 1m, 2m, 1m), ("exalted", 10m, 15m, 9m), ("exalted", 100m, 110m, 95m), ("divine", 0.5m, 1m, 0.5m), ("divine", 5m, 6m, 4.5m), ("chaos", 7.3m, 8m, 7m) }.All(x => PasBudget(x.Item1, x.Item2, 1) == x.Item3 && PasBudget(x.Item1, x.Item2, -1) == x.Item4));
            V("minimum par type", r.TabletteMinimum["Ritual Tablet"] == 3 && r.TabletteMinimum["Overseer Tablet"] == 1);
        }
        finally { avant.Ecrire(); }
        return [.. dits];
    }

    public async Task EssaiTablettesAsync(string type, int n, double max, Action<string> dit)
    {
        (enTablettes, typeTablette, typeCherche, auMoins) = (true, type, type, n);
        tablettesVues = await tablettes.ChercherAsync(type, [.. Tablettes.Lignes(type).Where(l => l.Bonne)], n, max, dit);
        foreach (var o in tablettesVues) dit($"{o.Prix} = {o.Exalts:0} ex {o.Vendeur} note {o.Note:0.0} {string.Join(" | ", o.Lignes.Select(l => (l.Voulue ? "*" : "") + l.Texte))}");
        foreach (var o in tablettesVues.Take(4)) dit(o.Adresse);
    }

    private UIElement PageAchats()
    {
        var pile = new StackPanel { Children = { TitrePage("Achats", Calculs.Compte ? "Le Compagnon cherche les bonnes annonces. C'est toujours vous qui achetez." : "Dites ce que vous voulez et votre budget : le site officiel s'ouvre, déjà rempli. C'est toujours vous qui achetez."),
            OngletsAchats(enWaystones ? "Waystones" : enTablettes ? "Tablettes" : "Équipement") } };
        if (enWaystones) RemplirWaystones(pile);
        else if (enTablettes) RemplirTablettes(pile);
        else
        {
            // Sans personnage, le marché du jeu fait déjà mieux : la recherche par cases reste là, mais en retrait.
            if (perso.Connu) RemplirPerso(pile);
            else
            {
                RemplirStuff(pile);
                if (Calculs.Present) pile.Children.Add(CarteSansPerso("Avec votre personnage, l'outil choisit les lignes lui-même, essaie chaque annonce sur vous et vous montre le gain."));
            }
        }
        return pile;
    }

    private FrameworkElement OngletsAchats(string actuel) => Choix(Calculs.Compte ? ["Équipement", "Tout l'équipement", "Tablettes", "Waystones"] : ["Équipement", "Tablettes", "Waystones"], actuel, v =>
    {
        if (v == "Tout l'équipement") { Aller("Investir"); return; }
        Changer(reglages with { AchatsOnglet = v });
        Aller("Achats");
    });

    private static TextBlock SousTitre(string t) { var x = Capitales(t, 15, Or); x.Margin = new(0, 8, 0, 0); return x; }

    // ---- Équipement, recherche générale : des cases, un budget, aucun personnage. ----

    private Dictionary<string, double> ChoixStuff(string piece) => reglages.StuffLignes.TryGetValue(piece, out var c) ? c : [];

    private void RemplirStuff(StackPanel pile)
    {
        var type = Stuff.Type(reglages.StuffPiece);
        var pieces2 = new StackPanel();
        foreach (var g in Stuff.Types.GroupBy(t => t.Groupe))
        {
            pieces2.Children.Add(SousTitre(g.Key));
            pieces2.Children.Add(Choix([.. g.Select(t => t.Nom)], type.Nom, v => { ligneCherchee = ""; Changer(reglages with { StuffPiece = v }); Aller("Achats"); }));
        }
        pile.Children.Add(Carte("Quelle pièce ?", pieces2));
        pile.Children.Add(Repli("mesrecherches", $"Mes recherches{(reglages.RecherchesGardees.Length > 0 ? $" ({reglages.RecherchesGardees.Length})" : "")}", reglages.RecherchesGardees.Length > 0 ? string.Join(", ", reglages.RecherchesGardees.Select(r => r.Nom)) : "Gardez une recherche pour la relancer en un clic", false, () => [CarteGardees()]));

        void Garder(string cle, double? mini)
        {
            var c = new Dictionary<string, double>(ChoixStuff(type.Nom));
            if (mini is { } m) c[cle] = m; else c.Remove(cle);
            Changer(reglages with { StuffLignes = new(reglages.StuffLignes) { [type.Nom] = c } });
        }
        // Une case, et son minimum à droite dès qu'elle est cochée.
        FrameworkElement Rang(string nom, string cle, double conseil, string aide)
        {
            bool la = ChoixStuff(type.Nom).TryGetValue(cle, out double mini);
            var boite = Saisie((la ? mini : conseil).ToString("0.##"), 62);
            (boite.TextAlignment, boite.VerticalAlignment, boite.Margin, boite.Visibility) = (TextAlignment.Right, VerticalAlignment.Top, new(8, 6, 0, 0), la ? Visibility.Visible : Visibility.Hidden);
            boite.ToolTip = "Au moins cette valeur. 0 : peu importe.";
            double? Lue() => double.TryParse(boite.Text.Replace('.', ','), System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), out var v) && v >= 0 ? v : null;
            boite.TextChanged += (_, _) => { if (boite.Visibility == Visibility.Visible && Lue() is { } v) Garder(cle, v); };
            var c = Case(nom, aide, la, v => { boite.Visibility = v ? Visibility.Visible : Visibility.Hidden; Garder(cle, v ? Lue() ?? conseil : null); });
            DockPanel.SetDock(boite, Dock.Right);
            return new DockPanel { Width = 408, Margin = new(0, 0, 14, 0), Children = { boite, c } };
        }
        var chiffres = new WrapPanel();
        foreach (var (nom, cle) in type.Proprietes) chiffres.Children.Add(Rang(nom, cle, cle switch { "ar" or "ev" => 300, "es" => 100, "block" => 25, "aps" => 1.5, "crit" => 8, _ => 300 }, ""));
        var lignes = new WrapPanel();
        void Lister()
        {
            lignes.Children.Clear();
            var coches = ChoixStuff(type.Nom);
            var l = type.Lignes.Where(l => ligneCherchee.Length > 1 ? l.Nom.Contains(ligneCherchee, StringComparison.OrdinalIgnoreCase) || coches.ContainsKey(l.Stat) : toutesStuff || l.Courante || coches.ContainsKey(l.Stat));
            foreach (var x in l) lignes.Children.Add(Rang(x.Nom, x.Stat, x.Bonne, x.Stat.StartsWith("pseudo") ? "Fire, Cold et Lightning additionnées" : $"jusqu'à {x.Max:0.##}"));
        }
        Lister();
        var filtre = Saisie(ligneCherchee, 260);
        filtre.Margin = new(0, 6, 0, 0);
        filtre.HorizontalAlignment = HorizontalAlignment.Left;
        filtre.TextChanged += (_, _) => { ligneCherchee = filtre.Text.Trim(); Lister(); };
        var contenu = new List<UIElement>();
        var modeles = Stuff.ModelesPour(type);
        if (modeles.Length > 0)
        {
            var m = new WrapPanel();
            foreach (var (nom, choix) in modeles) m.Children.Add(Bouton(nom, () => { Changer(reglages with { StuffLignes = new(reglages.StuffLignes) { [type.Nom] = choix }, StuffManque = choix.Count > 3 ? 1 : 0 }); Aller("Achats"); }, true));
            contenu.Add(SousTitre("En un clic"));
            contenu.Add(m);
        }
        var objet = Saisie(reglages.StuffNom, 300);
        (objet.Margin, objet.HorizontalAlignment) = (new(0, 6, 0, 0), HorizontalAlignment.Left);
        objet.TextChanged += (_, _) => Changer(reglages with { StuffNom = objet.Text.Trim() });
        contenu.AddRange([SousTitre("Nom de l'objet ou de sa base, en anglais (facultatif)"), objet]);
        if (type.Proprietes.Length > 0) { contenu.Add(SousTitre("La pièce entière")); contenu.Add(chiffres); }
        contenu.AddRange([SousTitre("Ses lignes"), lignes,
            Case($"Montrer les {type.Lignes.Length} lignes possibles", "Sinon, seulement les plus recherchées.", toutesStuff, v => { toutesStuff = v; Lister(); }),
            SousTitre("Chercher une ligne (en anglais, comme dans le jeu)"), filtre,
            Bouton("Tout décocher", () => { Changer(reglages with { StuffLignes = new(reglages.StuffLignes) { [type.Nom] = [] }, StuffNom = "" }); Aller("Achats"); }, true)]);
        pile.Children.Add(Carte($"Ce que vous voulez : {type.Nom}", [.. contenu]));
        string[] manques = ["Toutes", "Une peut manquer", "Deux peuvent manquer"];
        pile.Children.Add(Carte("Votre budget",
            DeuxColonnes(new StackPanel { Children = { SousTitre("Au plus"), ChampBudget() } }, new StackPanel { Children = { SousTitre("Lignes cochées exigées"), Choix(manques, manques[Math.Clamp(reglages.StuffManque, 0, 2)], v => Changer(reglages with { StuffManque = Array.IndexOf(manques, v) })) } }),
            Champ("Niveau demandé au plus (0 : peu importe)", reglages.StuffNiveau, v => Changer(reglages with { StuffNiveau = (int)Math.Clamp(v, 0, 100) })),
            BoutonsChercher(() => _ = ChercherStuffAsync(), PageStuff)));
        pile.Children.Add(CarteFiltres(false));
        if (!perso.Connu && Calculs.Present) pile.Children.Add(Carte("Vous ne savez pas quoi cocher ?", T(Calculs.Compte ? "Votre personnage se charge : l'outil pourra calculer ce qu'il vous faut." : "Importez votre personnage dans la page Builds : l'outil calculera lui-même ce qu'il vous faut sur chaque pièce.", 15), Bouton("Ouvrir la page Builds", () => Aller("Builds"), true)));
        if (stuffVus is not { } vus || stuffCherche != type.Nom) return;
        if (vus.Length == 0) { pile.Children.Add(Carte("Résultat", T("Aucune annonce comme ça à ce prix. Baissez un minimum, laissez manquer une ligne, ou montez le budget.", 15, Doux))); return; }
        string[] tris = ["Moins chères", "Plus de ★"];
        var liste = new StackPanel { Children = { T($"{stuff.Vues} annonces lues. ★ : vos lignes.", 13.5, Doux), Choix(tris, tris[triEtoiles ? 1 : 0], v => { triEtoiles = v == tris[1]; Aller("Achats"); }) } };
        foreach (var o in triEtoiles ? vus.OrderByDescending(o => o.Lignes.Count(l => l.Voulue)).ThenBy(o => o.Exalts) : vus.OrderBy(o => o.Exalts))
        {
            var g = new Grid { Margin = new(8, 7, 4, 8) };
            foreach (var l in new[] { new GridLength(190), new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new() { Width = l });
            var nom = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(o.Prix, 18, OrVif, true), T(o.Nom, 13.5, o.Rarete.ToUpperInvariant() switch { "MAGIC" => Magique, "UNIQUE" => Unique, "RARE" => Rare, _ => Texte }) } };
            if (o.Base != "") nom.Children.Add(T(o.Base, 13, Texte));
            if (o.Niveau > 0) nom.Children.Add(T($"Niveau {o.Niveau}", 12, Doux));
            nom.Children.Add(T($"{o.Vendeur}, {o.Age}", 12, Doux));
            var mods = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 10, 0) };
            if (o.Chiffres != "") mods.Children.Add(T(o.Chiffres, 13, Texte));
            foreach (var (texte, voulue) in o.Lignes.OrderByDescending(x => x.Voulue)) mods.Children.Add(T((voulue ? "★ " : "    ") + texte, 13.5, voulue ? Vert : Doux));
            var aller = Bouton("Aller chez le vendeur", () => ChezVendeur(o.Adresse), true);
            (aller.VerticalAlignment, aller.Margin) = (VerticalAlignment.Center, new(0));
            Grid.SetColumn(mods, 1);
            Grid.SetColumn(aller, 2);
            foreach (var e in new UIElement[] { nom, mods, aller }) g.Children.Add(e);
            liste.Children.Add(new Border { BorderBrush = BronzeSombre, BorderThickness = new(0, 0, 0, 1), Child = g });
        }
        pile.Children.Add(Carte($"Annonces : {stuffCherche}", liste));
        if (stuff.Lien is { } lien) pile.Children.Add(Bouton("Ouvrir cette recherche sur le site", () => Ouvrir(lien)));
    }

    // Les choix qui valent pour cette pièce ; null s'il n'y en a aucun.
    private Dictionary<string, double>? ChoixPrets()
    {
        var c = ChoixStuff(reglages.StuffPiece);
        if (c.Count > 0 || reglages.StuffNom.Length > 1) return c;
        Dire("Cochez au moins une ligne, ou écrivez un nom.");
        return null;
    }

    private string? PageStuff() => ChoixPrets() is { } c && BudgetExalts() is { } max && LigueSite() is { } l ? Stuff.Page(l, Stuff.Type(reglages.StuffPiece), c, reglages.StuffManque, reglages.StuffNiveau, max, EnPlus(reglages.StuffNom)) : null;

    private async Task ChercherStuffAsync()
    {
        if (achatsEnCours) { Dire("Une recherche est déjà en cours."); return; }
        if (ChoixPrets() is not { } choix || BudgetExalts() is not { } max) return;
        var type = Stuff.Type(reglages.StuffPiece);
        (int manque, int niveau) = (reglages.StuffManque, reglages.StuffNiveau);
        var plus = EnPlus(reglages.StuffNom);
        achatsEnCours = true;
        Aller("Achats");
        try
        {
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            stuffVus = await Task.Run(() => stuff.ChercherAsync(type, choix, manque, niveau, max, plus, t => Dispatcher.BeginInvoke(() => Dire(t))));
            stuffCherche = type.Nom;
            await Dispatcher.InvokeAsync(() => { });
            Dire("");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { achatsEnCours = false; if (courante == "Achats") Aller("Achats"); }
    }

    // ---- Équipement, d'après le personnage : une pièce, un budget, l'outil trouve le reste. ----

    // Le calcul ne demande rien au site : il se fait dès qu'on choisit une pièce, pour pouvoir le corriger avant de chercher.
    private string besoinsClef = "", besoinsEssai = "", ajoutCherche = "";
    private bool calculEnCours, triEtoiles, plusDeFiltres;
    private string ClefBesoins() => $"{place}|{pieces.FirstOrDefault(p => p.Place == place)?.Nom}|{perso.Nom}|{perso.Niveau}|{reglages.PersoPriorite}";
    private Besoins? BesoinsPrets => besoins is { } b && besoinsClef == ClefBesoins() ? b : null;

    private ChoixPerso ChoixIci => reglages.PersoChoix.TryGetValue(place, out var c) ? c : new();
    private void ChangerChoix(Func<ChoixPerso, ChoixPerso> f) => Changer(reglages with { PersoChoix = new(reglages.PersoChoix) { [place] = f(ChoixIci) } });
    private Besoins Regler(Besoins b) => b.Regler(ChoixIci, EnPlus(""), perso.Niveau + 5);

    // Les filtres du site en plus, avec le budget minimum converti comme l'autre.
    private Stuff.Plus EnPlus(string nom) => new(reglages.AchatFiltres, reglages.AchatFiltres.BudgetMini > 0 && budget > 0 && BudgetExalts() is { } ex ? ex / (double)budget * (double)reglages.AchatFiltres.BudgetMini : 0, nom, (double)budget, devise);

    private void RemplirPerso(StackPanel pile)
    {
        var actuelle = pieces.FirstOrDefault(p => p.Place == place);
        var b = BesoinsPrets;
        if (b is null && !achatsEnCours && !calculEnCours && besoinsEssai != ClefBesoins()) _ = CalculerBesoinsAsync();
        pile.Children.Add(Carte("Votre demande",
            SousTitre("Pièce à remplacer"), Choix([.. Achats.Places, .. pieces.Select(p => p.Place).Where(p => p.StartsWith("Weapon")).Except(Achats.Places)], place, v => { place = v; ajoutCherche = ""; if (reglages.AchatFiltres.Nom != "") Changer(reglages with { AchatFiltres = reglages.AchatFiltres with { Nom = "" } }); Aller("Achats"); }),
            T(actuelle is null ? "Place vide ou pas encore lue." : $"Vous portez : {actuelle.Nom}", 14, Doux),
            DeuxColonnes(new StackPanel { Children = { SousTitre("Budget au plus"), ChampBudget() } }, new StackPanel { Children = { SousTitre("Ce qui compte le plus"), Choix(["Équilibre", "Dégâts", "Solidité"], reglages.PersoPriorite, v => { Changer(reglages with { PersoPriorite = v }); Aller("Achats"); }) } }),
            Calculs.Compte ? new StackPanel() : new StackPanel { Children = { SousTitre("Pièces à montrer"), Choix(["Correctes", "Bonnes", "Très bonnes"], reglages.QualiteAchat, v => Changer(reglages with { QualiteAchat = v })) } },
            BoutonPerso(),
            T("L'outil choisit tout seul ce qui vous rapporte le plus. Vous pouvez le changer plus bas." + (Calculs.Compte ? "" : " Le site officiel s'ouvre avec la recherche déjà remplie, la moins chère en premier. Rien ne sort ? Montez le budget ou choisissez « Correctes »."), 13, Doux)));
        // Les résultats juste sous la demande : rien à chercher plus bas.
        if (Calculs.Compte && offres is not null && placeCherchee == place)
        {
            if (offres.Length == 0) pile.Children.Add(Carte("Résultat", T($"Aucune annonce pour {placeCherchee} avec ces choix. Décochez une ligne exigée ou un « à garder », ou montez le budget.", 16)));
            else
            {
                pile.Children.Add(Tableau(offres, false));
                var suite = new WrapPanel { Margin = new(0, -6, 0, 12), Children = { Bouton("Surveiller cette recherche", () => Surveiller("Équipement", place), true) } };
                if (achats.Lien is { } lien) suite.Children.Add(Bouton("Ouvrir cette recherche sur le site", () => Ouvrir(lien), true));
                pile.Children.Add(suite);
            }
        }
        if (CarteVeilles() is { } veilles) pile.Children.Add(veilles);
        if (CarteAnnoncesGardees() is { } gardees) pile.Children.Add(gardees);
        if (b is not null) pile.Children.Add(Repli("besoins", $"Ce que l'outil cherche pour {place}", string.Join(", ", b.Lignes.Where(l => !ChoixIci.Non.Contains(l.Ligne.Stat)).Take(4).Select(l => l.Ligne.Nom)) + "... Ouvrez pour changer.", false, () => [CarteBesoins(b)]));
        else pile.Children.Add(Carte($"Ce qu'il vous faut : {place}", T(calculEnCours || besoinsEssai != ClefBesoins() ? "Calcul en cours..." : "Le calcul n'a pas abouti pour cette pièce.", 15, Doux), Bouton("Calculer de nouveau", () => { besoinsEssai = ""; Aller("Achats"); }, true)));
        pile.Children.Add(CarteFiltres(true));
    }

    private FrameworkElement BoutonPerso() => Bouton(achatsEnCours ? "Recherche en cours..." : Calculs.Compte ? "Chercher" : "Voir les annonces sur le site", () => _ = AcheterAsync());

    // Un minimum ou un maximum. Vide : rien de demandé.
    private static TextBox Minimum(double? valeur, Action<double?> change, string aide = "Vide : pas obligatoire.")
    {
        var x = Saisie(valeur is { } v ? v.ToString("0.##") : "", 58);
        (x.TextAlignment, x.VerticalAlignment, x.ToolTip) = (TextAlignment.Right, VerticalAlignment.Center, aide);
        x.TextChanged += (_, _) =>
        {
            if (x.Text.Trim() == "") change(null);
            else if (double.TryParse(x.Text.Replace('.', ','), System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), out var n)) change(n);
        };
        return x;
    }

    private FrameworkElement CarteBesoins(Besoins b)
    {
        var l = new StackPanel();
        var choix = ChoixIci;
        var garder = b.AGarder;
        if (garder.Length > 0)
        {
            l.Children.Add(SousTitre("À garder sur cette pièce"));
            foreach (var g in garder)
            {
                double ici = Besoins.GardeActuelle(choix, g), valeur = ici > 0 ? ici : g.Mini;
                var boite = Saisie(valeur.ToString("0.##"), 62);
                (boite.TextAlignment, boite.VerticalAlignment, boite.Visibility) = (TextAlignment.Right, VerticalAlignment.Center, ici > 0 ? Visibility.Visible : Visibility.Hidden);
                void Noter(double v) => ChangerChoix(c => c with { Garder = new(c.Garder) { [g.Cle] = v } });
                boite.TextChanged += (_, _) => { if (boite.IsVisible && double.TryParse(boite.Text.Replace('.', ','), System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), out var v) && v > 0) Noter(valeur = v); };
                DockPanel.SetDock(boite, Dock.Right);
                l.Children.Add(new DockPanel { Children = { boite, Case(g.Nom, g.Aide, ici > 0, v => { boite.Visibility = v ? Visibility.Visible : Visibility.Hidden; Noter(v ? valeur : 0); }) } });
            }
        }
        var titres = new DockPanel { Margin = new(0, 6, 0, 0) };
        var exige = T("exigé : min          max", 12.5, Doux);
        (exige.VerticalAlignment, exige.Margin) = (VerticalAlignment.Bottom, new(0, 0, 14, 2));
        DockPanel.SetDock(exige, Dock.Right);
        titres.Children.Add(exige);
        titres.Children.Add(SousTitre("Les lignes à chercher, de la plus utile à la moins utile"));
        l.Children.Add(titres);
        double haut = b.Lignes.Max(x => x.Gain);
        void Rang(LigneStuff ligne, string nom, double gain, string effets)
        {
            var barre = new Border { Height = 5, Width = Math.Max(4, 80 * gain / haut), Background = Or, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Visibility = gain > 0 ? Visibility.Visible : Visibility.Hidden };
            var g = new Grid();
            foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(90), new GridLength(66), new GridLength(66) }) g.ColumnDefinitions.Add(new() { Width = w });
            static Dictionary<string, double> Avec(Dictionary<string, double> d, string cle, double? v) { var n = new Dictionary<string, double>(d); if (v is { } x) n[cle] = x; else n.Remove(cle); return n; }
            var mini = Minimum(choix.Minis.TryGetValue(ligne.Stat, out var m) ? m : null, v => ChangerChoix(c => c with { Minis = Avec(c.Minis, ligne.Stat, v) }));
            var maxi = Minimum(choix.Maxis.TryGetValue(ligne.Stat, out var x) ? x : null, v => ChangerChoix(c => c with { Maxis = Avec(c.Maxis, ligne.Stat, v) }), "Vide : pas de maximum.");
            int col = 1;
            foreach (var e in new UIElement[] { barre, mini, maxi }) { Grid.SetColumn(e, col++); g.Children.Add(e); }
            g.Children.Add(Case(nom, effets, !choix.Non.Contains(ligne.Stat), v => ChangerChoix(c => c with { Non = v ? [.. c.Non.Where(n => n != ligne.Stat)] : [.. c.Non, ligne.Stat] })));
            l.Children.Add(g);
        }
        foreach (var x in b.Lignes.Take(toutesBesoins ? 18 : 9)) Rang(x.Ligne, x.Ligne.Ecrire(x.Valeur), x.Gain, x.Effets);
        if (b.Lignes.Length > 9) l.Children.Add(Bouton(toutesBesoins ? "Montrer moins de lignes" : $"Montrer les {b.Lignes.Length} lignes utiles", () => { toutesBesoins = !toutesBesoins; Aller("Achats"); }, true));
        var ajoutees = b.Ajoutees(choix);
        if (ajoutees.Length > 0) l.Children.Add(SousTitre("Ajoutées par vous"));
        foreach (var x in ajoutees)
        {
            Rang(x, x.Max > 0 ? x.Ecrire(x.Bonne) : NomComplet(x), x.Max > 0 ? haut / 2 : 0, x.Max > 0 ? "" : "Doit être là. Donnez un minimum si la valeur compte.");
            l.Children.Add(Enlever("Enlever cette ligne", () => ChangerChoix(c => c with { Ajouts = [.. c.Ajouts.Where(a => a != x.Stat)], Minis = new(c.Minis.Where(p => p.Key != x.Stat)), Maxis = new(c.Maxis.Where(p => p.Key != x.Stat)) })));
        }
        string[] manques = ["Aucune", "Une", "Deux"];
        l.Children.Add(SousTitre("Lignes exigées qui peuvent manquer"));
        l.Children.Add(Choix(manques, manques[Math.Clamp(choix.Manque, 0, 2)], v => ChangerChoix(c => c with { Manque = Array.IndexOf(manques, v) })));
        if (choix.Refus.Length > 0)
        {
            l.Children.Add(SousTitre("Refusées"));
            foreach (var x in choix.Refus.Select(k => Stuff.Ligne(b.Type, k)).OfType<LigneStuff>()) { l.Children.Add(T("✖ " + NomComplet(x), 15, Rouge)); l.Children.Add(Enlever("Ne plus la refuser", () => ChangerChoix(c => c with { Refus = [.. c.Refus.Where(k => k != x.Stat)] }))); }
        }

        // Ajouter n'importe quelle autre ligne possible sur cette pièce.
        l.Children.Add(SousTitre("Ajouter ou refuser n'importe quelle ligne du site (en anglais : cold res, implicit, rune, allocates...)"));
        var saisie = Saisie(ajoutCherche, 300);
        (saisie.Margin, saisie.HorizontalAlignment) = (new(0, 6, 0, 0), HorizontalAlignment.Left);
        var trouvees = new StackPanel();
        void Proposer()
        {
            trouvees.Children.Clear();
            if (ajoutCherche.Length < 2) return;
            var deja = b.Lignes.Select(x => x.Ligne.Stat).Concat(ChoixIci.Ajouts).Concat(ChoixIci.Refus).ToHashSet();
            var l2 = Stuff.Trouver(b.Type, ajoutCherche, deja, 12);
            foreach (var x in l2)
            {
                var plus = Bouton("+ Vouloir", () => { ajoutCherche = ""; ChangerChoix(c => c with { Ajouts = [.. c.Ajouts, x.Stat], Non = [.. c.Non.Where(n => n != x.Stat)] }); Aller("Achats"); }, true);
                var non = Bouton("✖ Refuser", () => { ajoutCherche = ""; ChangerChoix(c => c with { Refus = [.. c.Refus, x.Stat] }); Aller("Achats"); }, true);
                var nom = T(NomComplet(x), 14, Texte);
                (nom.VerticalAlignment, nom.Margin) = (VerticalAlignment.Center, new(6, 8, 0, 0));
                DockPanel.SetDock(plus, Dock.Left);
                DockPanel.SetDock(non, Dock.Left);
                trouvees.Children.Add(new DockPanel { Children = { plus, non, nom } });
            }
            if (l2.Length == 0) trouvees.Children.Add(T("Aucune ligne du site avec ces mots.", 13, Doux));
        }
        saisie.TextChanged += (_, _) => { ajoutCherche = saisie.Text.Trim(); Proposer(); };
        Proposer();
        l.Children.Add(saisie);
        l.Children.Add(trouvees);
        l.Children.Add(new WrapPanel { Children = { BoutonPerso(), Bouton("Tout remettre comme calculé", () => { ajoutCherche = ""; Changer(reglages with { PersoChoix = new(reglages.PersoChoix.Where(p => p.Key != place)) }); Aller("Achats"); }, true) } });
        l.Children.Add(T("Cochée : la ligne compte dans le classement. Avec un minimum ou un maximum : obligatoire. Une ligne que le moteur ne sait pas chiffrer n'apparaît pas, mais vous pouvez l'ajouter.", 12.5, Doux));
        return l;
    }

    private bool toutesBesoins;

    private static string NomComplet(LigneStuff x) => x.Nom + (Stuff.Famille(x.Stat) is { Length: > 0 } f ? $"  ({f})" : "");

    private FrameworkElement Enlever(string nom, Action action) { var b = Bouton(nom, () => { action(); Aller("Achats"); }, true); b.Margin = new(32, 2, 0, 4); return b; }

    // Tous les filtres du site pour cette pièce, rangés comme sur le marché.
    private FrameworkElement CarteFiltres(bool personnage)
    {
        var type = personnage && BesoinsPrets is { } b ? b.Type : Stuff.Type(personnage ? place.TrimEnd('1', '2', ' ') : reglages.StuffPiece);
        void Poser(Func<FiltresAchat, FiltresAchat> x) => Changer(reglages with { AchatFiltres = x(reglages.AchatFiltres) });
        int n = reglages.AchatFiltres.Nombre;
        if (!plusDeFiltres) return Carte("Tous les filtres du marché", T(n > 0 ? $"{n} filtre{(n > 1 ? "s" : "")} en place." : "Armour, DPS, sockets, Item Level, corrompu, attributs demandés, vendeur, âge de l'annonce...", 14, n > 0 ? Ambre : Doux), Bouton("Les montrer", () => { plusDeFiltres = true; Aller("Achats"); }, true));
        var f = reglages.AchatFiltres;
        var l = new List<UIElement>();
        foreach (var g in Stuff.FiltresPour(type).GroupBy(x => x.Titre))
        {
            l.Add(SousTitre(g.Key));
            var w = new WrapPanel();
            foreach (var x in g)
            {
                FrameworkElement droite;
                if (x.Choix is { } choix)
                {
                    var liste = Liste(["Peu importe", .. choix.Select(c => c.Nom)], f.Options.GetValueOrDefault(x.Cle, "Peu importe"), v => Poser(a => { var o = new Dictionary<string, string>(a.Options); if (v == "Peu importe") o.Remove(x.Cle); else o[x.Cle] = v; return a with { Options = o }; }));
                    droite = liste;
                }
                else
                {
                    double?[] ici = f.Bornes.GetValueOrDefault(x.Cle) ?? [null, null];
                    void Borner(int k, double? v) => Poser(a => { var d = new Dictionary<string, double?[]>(a.Bornes); double?[] p = [.. d.GetValueOrDefault(x.Cle) ?? [null, null]]; p[k] = v; if (p.All(y => y is null)) d.Remove(x.Cle); else d[x.Cle] = p; return a with { Bornes = d }; });
                    var (bas, haut) = (Minimum(ici[0], v => Borner(0, v), "Minimum"), Minimum(ici[1], v => Borner(1, v), "Maximum"));
                    haut.Margin = new(6, 0, 0, 0);
                    droite = new StackPanel { Orientation = Orientation.Horizontal, Children = { bas, haut } };
                }
                DockPanel.SetDock(droite, Dock.Right);
                var nom = T(x.Nom, 14.5, Texte);
                nom.VerticalAlignment = VerticalAlignment.Center;
                w.Children.Add(new DockPanel { Width = 396, Margin = new(0, 5, 26, 0), Children = { droite, nom } });
            }
            if (g.Key == "Demandé pour la porter" && personnage) w.Children.Add(T($"Level : {perso.Niveau + 5} au plus si vous ne mettez rien.", 12.5, Doux));
            l.Add(w);
        }
        TextBox Texte2(string valeur, Action<string> change) { var t = Saisie(valeur, 230); t.TextChanged += (_, _) => change(t.Text.Trim()); return t; }
        DockPanel Ligne2(string nom, FrameworkElement e) { DockPanel.SetDock(e, Dock.Right); var t = T(nom, 14.5, Texte); t.VerticalAlignment = VerticalAlignment.Center; return new() { Width = 396, Margin = new(0, 5, 26, 0), Children = { e, t } }; }
        l.Add(new WrapPanel { Children = {
            Ligne2("Vendeur (nom#1234)", Texte2(f.Vendeur, v => Poser(a => a with { Vendeur = v }))),
            Ligne2("Nom ou base de l'objet", Texte2(f.Nom, v => Poser(a => a with { Nom = v }))),
            Ligne2($"Prix au moins, en {devise}", Minimum(f.BudgetMini > 0 ? (double)f.BudgetMini : null, v => Poser(a => a with { BudgetMini = (decimal)Math.Max(0, v ?? 0) }), "Minimum")),
            Ligne2("Prix écrits en", Liste(["Toutes les monnaies", "Ma monnaie seulement"], f.MemeMonnaie ? "Ma monnaie seulement" : "Toutes les monnaies", v => Poser(a => a with { MemeMonnaie = v[0] == 'M' }))) } });
        l.Add(new WrapPanel { Children = { Bouton("Cacher", () => { plusDeFiltres = false; Aller("Achats"); }, true), Bouton("Enlever tous ces filtres", () => { Changer(reglages with { AchatFiltres = new() }); Aller("Achats"); }, true) } });
        return Carte(n > 0 ? $"Tous les filtres du marché : {n} en place" : "Tous les filtres du marché", [.. l]);
    }

    // Un choix dans une petite liste qui s'ouvre au clic.
    private static FrameworkElement Liste(string[] noms, string actuel, Action<string> change)
    {
        var t = T(actuel, 14, actuel == noms[0] ? Doux : OrVif);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        var b = new Border { Width = 170, Background = B(0, 0, 0, 110), BorderBrush = Bronze, BorderThickness = new(1), Padding = new(6, 3, 6, 4), Cursor = System.Windows.Input.Cursors.Hand, Child = t, ToolTip = "Cliquez pour choisir" };
        var menu = new ContextMenu { Background = Encre, BorderBrush = Bronze, Foreground = Texte, FontFamily = Police, FontSize = 14 };
        foreach (var n in noms)
        {
            var m = new MenuItem { Header = n };
            m.Click += (_, _) => { (t.Text, t.Foreground) = (n, n == noms[0] ? Doux : OrVif); change(n); };
            menu.Items.Add(m);
        }
        b.MouseLeftButtonUp += (_, _) => { menu.PlacementTarget = b; menu.IsOpen = true; };
        return b;
    }

    // Les recherches générales gardées par le joueur : un clic remet tout.
    private FrameworkElement CarteGardees()
    {
        var w = new WrapPanel();
        foreach (var g in reglages.RecherchesGardees)
        {
            var ligne = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 0, 10, 0) };
            ligne.Children.Add(Bouton($"{g.Nom} ({g.Piece})", () =>
            {
                                Changer((reglages with { StuffPiece = g.Piece, StuffLignes = new(reglages.StuffLignes) { [g.Piece] = new(g.Lignes) }, StuffManque = g.Manque, StuffNiveau = g.Niveau, StuffNom = g.Objet, AchatFiltres = g.Filtres }).AvecBudget("Équipement", new(g.Budget, g.Devise)));
                Aller("Achats");
            }, true));
            ligne.Children.Add(Bouton("✕", () => { Changer(reglages with { RecherchesGardees = [.. reglages.RecherchesGardees.Where(x => x != g)] }); Aller("Achats"); }, true));
            w.Children.Add(ligne);
        }
        var nom = Saisie("", 220);
        nom.VerticalAlignment = VerticalAlignment.Bottom;
        var garder = Bouton("Garder la recherche ci-dessous", () =>
        {
            if (nom.Text.Trim() is not { Length: > 0 } n) { Dire("Donnez-lui un nom d'abord."); return; }
            var r = new RechercheGardee(n, reglages.StuffPiece, new(ChoixStuff(reglages.StuffPiece)), reglages.StuffManque, reglages.StuffNiveau, reglages.StuffNom, reglages.AchatFiltres, budget, devise);
            Changer(reglages with { RecherchesGardees = [.. reglages.RecherchesGardees.Where(x => x.Nom != n), r] });
            Aller("Achats");
            Dire($"« {n} » est gardée.");
        }, true);
        garder.Margin = new(10, 8, 0, 0);
        var bas = new StackPanel { Orientation = Orientation.Horizontal, Children = { nom, garder } };
        return Carte("Mes recherches", reglages.RecherchesGardees.Length > 0 ? w : T("Gardez vos recherches habituelles sous un nom, pour les relancer en un clic.", 14, Doux), SousTitre("Nom de la recherche"), bas);
    }

    // Sans compte : la recherche pondérée, ouverte sur le site.
    private string? PageBesoins(Besoins b) => BudgetExalts() is { } max && LigueSite() is { } l ? Site.Recherche(l, b.Requete(max, perso.Niveau + 5, false, null, reglages.QualiteAchat switch { "Correctes" => 0.5, "Très bonnes" => 0.95, _ => 0.75 })) : null;

    private async Task CalculerBesoinsAsync()
    {
        string clef = besoinsEssai = ClefBesoins(), ou = place, prio = reglages.PersoPriorite;
        calculEnCours = true;
        try
        {
            var piece = pieces.FirstOrDefault(p => p.Place == ou);
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            var b = await Task.Run(() => achats.BesoinsAsync(ou, piece, prio, t => Dispatcher.BeginInvoke(() => Dire(t))));
            (besoins, besoinsClef) = (b, clef);
            await Dispatcher.InvokeAsync(() => { });
            Dire("");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { calculEnCours = false; if (courante == "Achats") Aller("Achats"); }
    }

    private async Task AcheterAsync()
    {
        if (achatsEnCours) return;
        if (!perso.Connu) { Dire("Votre personnage n'est pas encore lu."); return; }
        if (calculEnCours) { Dire("Le calcul finit : réessayez dans un instant."); return; }
        if (BudgetExalts() is not { } max) return;
        (string ou, string prio) = (place, reglages.PersoPriorite);
        if (BesoinsPrets is null) { await CalculerBesoinsAsync(); if (BesoinsPrets is null) return; }
        var b = Regler(BesoinsPrets);
        if (!Calculs.Compte)
        {
            if (PageBesoins(b) is { } page) { Ouvrir(page); Dire("Ouvert dans votre navigateur : les moins chères parmi celles qui vous conviennent. Connectez-vous sur le site s'il le demande."); }
            return;
        }
        achatsEnCours = true;
        await LibererAsync();
        achats.Arret = (arret = new()).Token;
        Aller("Achats");
        try
        {
            var piece = pieces.FirstOrDefault(p => p.Place == ou);
            var r = await Task.Run(() => achats.ChercherAsync(ou, max, b, prio, piece, t => Dispatcher.BeginInvoke(() => Dire(t))));
            await Dispatcher.InvokeAsync(() => { });
            (offres, placeCherchee, tri, ouverte, toutesOffres) = (r, ou, "", null, false);
            arret = null;
            Dire(r.FirstOrDefault(o => !o.Bloquee && o.Note > 0) is { } m ? $"Meilleure trouvée : {m.Nom.Split(", ")[0]} à {m.Prix}, note {m.Points.Sur100:0} sur 100." : "Recherche finie : rien de mieux que votre pièce à ce budget.");
        }
        catch (Exception e) when (Prevu(e)) { arret = null; Dire(e.Message); }
        finally { achatsEnCours = false; if (courante == "Achats") { Aller("Achats"); defile.ScrollToVerticalOffset(300); } }
    }

    // Essai : chaque choix du joueur change bien la recherche, et rien d'autre.
    private string[] EssaiChoix(Besoins b)
    {
        var dits = new List<string>();
        void V(string nom, bool ok) => dits.Add((ok ? "bon   " : "FAUX  ") + nom);
        string Q(ChoixPerso c, FiltresAchat? f = null, int niveau = 97) => b.Regler(c, new(f ?? new()), niveau).Requete(1000, 97, false).ToJsonString();
        var l0 = b.Lignes[0].Ligne.Stat;
        var sansGarde = new ChoixPerso { Garder = b.AGarder.ToDictionary(g => g.Cle, _ => 0.0) };
        string origine = Q(new()), libre = Q(sansGarde);
        V("sans garde : aucune exigence", !libre.Contains("\"and\"") && !libre.Contains("pseudo_total") && !libre.Contains("equipment_filters"));
        foreach (var g in b.AGarder)
        {
            string avec = Q(sansGarde with { Garder = new(sansGarde.Garder) { [g.Cle] = 33 } });
            V($"garder {g.Cle} : exigé à 33", avec != libre && avec.Contains("\"min\":33") && (g.Cle == "Defense" ? avec.Contains("equipment_filters") : avec.Contains("pseudo.pseudo_total_" + g.Cle.ToLowerInvariant())));
            V($"garder {g.Cle} : d'office {g.Office}", g.Cle == "Defense" || origine.Contains("pseudo_total_" + g.Cle.ToLowerInvariant()) == g.Office);
        }
        V("ligne décochée absente", !Q(sansGarde with { Non = [l0] }).Contains(l0) && libre.Contains(l0));
        V("ligne exigée", Q(sansGarde with { Minis = new() { [l0] = 7 } }) is var q && q.Contains("\"and\"") && q.Contains("\"min\":7"));
        V("exigée puis décochée : absente", !Q(sansGarde with { Minis = new() { [l0] = 7 }, Non = [l0] }).Contains(l0));
        var autre = b.Type.Lignes.First(x => b.Lignes.All(y => y.Ligne.Stat != x.Stat)).Stat;
        V("ligne ajoutée", Q(sansGarde with { Ajouts = [autre] }).Contains(autre) && !libre.Contains(autre));
        V("toutes décochées : recherche valable", Q(sansGarde with { Non = [.. b.Lignes.Select(x => x.Ligne.Stat)] }) is var v && !v.Contains("weight") && v.Contains("\"price\":\"asc\""));
        V("niveau", Q(sansGarde, null, 80).Contains("\"lvl\":{\"max\":80}"));
        V("filtres du site", Q(sansGarde, new() { Options = new() { ["rarity"] = "Sans les uniques", ["corrupted"] = "Non", ["indexed"] = "3 jours" }, Bornes = new() { ["rune_sockets"] = [1, null], ["ilvl"] = [75, null] } }) is var f1 && new[] { "nonunique", "\"corrupted\":{\"option\":\"false\"}", "3days", "\"ilvl\":{\"min\":75}" }.All(f1.Contains) && f1.Contains("rune_sockets") == Stuff.FiltresPour(b.Type).Any(x => x.Cle == "rune_sockets"));
        V("maximum", Q(sansGarde with { Maxis = new() { [l0] = 9 } }) is var qm && qm.Contains("\"max\":9") && qm.Contains("\"and\""));
        V("minimum et maximum", Q(sansGarde with { Minis = new() { [l0] = 7 }, Maxis = new() { [l0] = 9 } }).Contains("\"min\":7,\"max\":9"));
        V("ligne refusée", Q(sansGarde with { Refus = ["rune.stat_2280525771"] }).Contains("{\"type\":\"not\",\"filters\":[{\"id\":\"rune.stat_2280525771\"}]}"));
        V("ligne d'une autre famille : présence exigée", Q(sansGarde with { Ajouts = ["implicit.stat_3917489142"] }).Contains("{\"type\":\"and\",\"filters\":[{\"id\":\"implicit.stat_3917489142\"}]}"));
        V("une exigée peut manquer", Q(sansGarde with { Minis = new() { [l0] = 7, [autre] = 5 }, Ajouts = [autre], Manque = 1 }) is var qc && qc.Contains("{\"type\":\"count\",\"value\":{\"min\":1}"));
        foreach (var x in Stuff.FiltresPour(b.Type))
            if (x.Choix is { } ch) V($"filtre {x.Cle}", ch.All(c => Q(sansGarde, new() { Options = new() { [x.Cle] = c.Nom } }).Contains($"\"{x.Cle}\":{{\"option\":\"{c.Valeur}\"}}")));
            else V($"filtre {x.Cle}", Q(sansGarde, new() { Bornes = new() { [x.Cle] = [3, 88] } }).Contains($"\"{x.Cle}\":{{\"min\":3,\"max\":88}}"));
        V("filtre d'une autre pièce ignoré", !Q(sansGarde, new() { Bornes = new() { [b.Arme ? "ar" : "pdps"] = [3, 88] } }).Contains("equipment_filters"));
        V("vendeur, nom, prix", Q(sansGarde, new() { Vendeur = "a#1", Nom = "Bold", BudgetMini = 1 }) is var qv && qv.Contains("\"account\":{\"input\":\"a#1\"}") && qv.Contains("\"term\":\"Bold\""));
        var garde = new ChoixPerso { Non = [l0], Garder = new() { ["Fire"] = 12 }, Refus = ["rune.stat_2280525771"], Maxis = new() { [l0] = 9 }, Manque = 1 };
        var relu = System.Text.Json.JsonSerializer.Deserialize<ChoixPerso>(System.Text.Json.JsonSerializer.Serialize(garde))!;
        V("choix gardés puis relus", Q(relu) == Q(garde));
        return [.. dits];
    }
}
