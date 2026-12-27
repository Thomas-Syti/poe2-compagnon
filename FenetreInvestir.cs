using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Compagnon.Deco;

namespace Compagnon;

// La page Investir : tout l'équipement d'un coup, et les pièces à acheter ensemble pour un budget total.
public sealed partial class Fenetre
{
    private Offre[] trouvailles = [];
    private Ensemble[]? ensembles;
    private readonly List<string> rienDeMieux = [], sansReponse = [];
    private CancellationTokenSource? investir;

    private UIElement PageInvestir()
    {
        var pile = new StackPanel { Children = { TitrePage("Achats", "Un budget, tout votre équipement : quelles pièces acheter ensemble pour gagner le plus."), OngletsAchats("Tout l'équipement") } };
        if (!perso.Connu) { pile.Children.Add(CarteSansPerso("Pour chaque pièce, le meilleur achat, puis la meilleure combinaison pour votre budget.")); return pile; }
        var pieces2 = new WrapPanel();
        foreach (var p in Achats.Places)
        {
            var c = Case(p, "", !reglages.InvestirSans.Contains(p), v => Changer(reglages with { InvestirSans = v ? [.. reglages.InvestirSans.Where(x => x != p)] : [.. reglages.InvestirSans, p] }));
            c.Margin = new(0, 6, 24, 0);
            pieces2.Children.Add(c);
        }
        pile.Children.Add(Carte("Votre budget",
            DeuxColonnes(new StackPanel { Children = { SousTitre("Au total"), ChampBudget() } }, new StackPanel { Children = { SousTitre("Ce qui compte le plus"), Choix(["Équilibre", "Dégâts", "Solidité"], reglages.PersoPriorite, v => Changer(reglages with { PersoPriorite = v })) } }),
            SousTitre("Pièces que vous acceptez de changer"), pieces2,
            investir is null ? Bouton("Trouver la meilleure combinaison", () => _ = InvestirAsync()) : Bouton("Arrêter", () => investir?.Cancel()),
            T("Cinq à dix minutes pour tout l'équipement, moins avec peu de pièces : le site de vente limite le nombre d'annonces lues, et l'outil attend quand il le demande. Vous pouvez jouer pendant ce temps. Les lignes que vous exigez ou refusez dans Achats comptent ici aussi.", 13, Doux)));
        if (ensembles is { Length: > 0 } l) foreach (var e in l) pile.Children.Add(CarteEnsemble(e));
        else if (ensembles is not null) pile.Children.Add(Carte("Résultat", T("Aucune combinaison portable ne vous améliore à ce budget. Montez le budget, ou cochez plus de pièces.", 16)));
        if (trouvailles.Length > 0) pile.Children.Add(Tableau(trouvailles, true));
        if (rienDeMieux.Count > 0) pile.Children.Add(Carte("Aucune annonce portable à ce budget", T(string.Join(", ", rienDeMieux), 15)));
        if (sansReponse.Count > 0) pile.Children.Add(Carte("Pas vérifié", T(string.Join(", ", sansReponse) + " : le site de vente n'a pas répondu. Relancez plus tard.", 15, Ambre)));
        return pile;
    }

    // Une combinaison : les chiffres mesurés ensemble, puis chaque pièce dans l'ordre où l'équiper.
    private FrameworkElement CarteEnsemble(Ensemble e)
    {
        var l = new List<UIElement>();
        double taux = prix?.Livre is { ExaltedPerDivine: > 0 } x ? (double)x.ExaltedPerDivine : 0;
        l.Add(Capitales(taux > 0 && e.Exalts >= taux / 2 ? $"{e.Exalts / taux:0.##} divines, {e.Pieces.Length} pièce{(e.Pieces.Length > 1 ? "s" : "")}" : $"{e.Exalts:0} exalted, {e.Pieces.Length} pièce{(e.Pieces.Length > 1 ? "s" : "")}", 20, OrVif));
        var w = new WrapPanel { Margin = new(0, 6, 0, 6) };
        void Chiffre(string nom, string cle, bool pourcent, bool resistance = false)
        {
            var (a, b) = e.Valeurs.GetValueOrDefault(cle);
            double d = pourcent ? e.Pourcent(cle) : b - a;
            var c = Math.Abs(d) < (pourcent ? 0.1 : 0.5) ? Doux : resistance && b < Math.Min(75, a) ? Rouge : d > 0 ? Vert : resistance && b >= 75 ? Doux : Rouge;
            var p = new StackPanel { Width = 104, Margin = new(0, 4, 0, 4), Children = { T(nom, 12.5, Doux), T(Math.Abs(d) < (pourcent ? 0.1 : 0.5) ? "=" : pourcent ? $"{d:+0.0;−0.0} %" : $"{d:+#,0;−#,0}", 17, c, true), T($"{b:#,0}{(resistance ? " %" : "")}", 12.5, Doux) } };
            foreach (TextBlock t in p.Children) t.HorizontalAlignment = HorizontalAlignment.Center;
            w.Children.Add(p);
        }
        foreach (var (n, c, p, r) in new[] { ("DPS", "TotalDPS", true, false), ("Effective HP", "TotalEHP", true, false), ("Coup Physical", "PhysicalMaximumHitTaken", true, false), ("Life", "Life", false, false), ("Armour", "Armour", false, false), ("Mana", "Mana", false, false), ("Fire", "FireResistTotal", false, true), ("Cold", "ColdResistTotal", false, true), ("Lightning", "LightningResistTotal", false, true), ("Chaos", "ChaosResistTotal", false, true), ("Spirit libre", "SpiritUnreserved", false, false) }) Chiffre(n, c, p, r);
        l.Add(w);
        double rarity = e.Pieces.Sum(p => p.Rarity - p.RarityActuelle);
        string[] perdus = [.. e.Pieces.SelectMany(p => p.Perdus.Select(q => $"{q} ({p.Essai.Place})"))];
        if (rarity != 0) l.Add(T($"Item Rarity : {rarity:+0;−0} %", 14, rarity > 0 ? Vert : Rouge));
        if (perdus.Length > 0) l.Add(T("Perdu : " + string.Join(", ", perdus), 14, Rouge));
        l.Add(SousTitre(e.Pieces.Length > 1 ? "À équiper dans cet ordre" : "La pièce"));
        int k = 0;
        foreach (var o in Combinaisons.Ordonner(e, perso))
        {
            var g = new Grid { Margin = new(0, 6, 0, 6) };
            foreach (var c in new[] { new GridLength(210), new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new() { Width = c });
            var nom = new StackPanel { Children = { T($"{++k}. {o.Essai.Place}", 15, OrVif, true), T(o.Nom, 13.5, o.Rarete == "UNIQUE" ? Unique : Rare), T(o.Prix, 15, Texte, true), T($"{o.Vendeur}, {o.Age}", 12, Doux) } };
            var mods = new StackPanel { Margin = new(6, 0, 10, 0) };
            foreach (var m in o.Lignes) mods.Children.Add(T(m, 13, Magique));
            var aller = new StackPanel { Children = { Bouton("Copier le vendeur", () => Copier(o.Vendeur, "Nom du vendeur copié."), true) } };
            if (o.Lien is { } lien) aller.Children.Add(Bouton("Aller chez le vendeur", () => ChezVendeur(lien), true));
            Grid.SetColumn(mods, 1);
            Grid.SetColumn(aller, 2);
            foreach (var y in new UIElement[] { nom, mods, aller }) g.Children.Add(y);
            l.Add(new Border { BorderBrush = BronzeSombre, BorderThickness = new(0, 0, 0, 1), Child = g });
        }
        l.Add(T("Chiffres mesurés avec toutes ces pièces ensemble, telles que vendues : vos runes actuelles ne sont pas reprises. Vérifiez que toutes sont encore en vente avant d'acheter la première.", 12.5, Doux));
        return Carte(e.Titre, [.. l]);
    }

    private async Task InvestirAsync()
    {
        if (investir is not null || achatsEnCours) { Dire("Une recherche est déjà en cours."); return; }
        if (!perso.Connu) { Dire("Votre personnage n'est pas encore lu."); return; }
        if (BudgetExalts() is not { } max) return;
        string[] places = [.. Achats.Places.Where(p => !reglages.InvestirSans.Contains(p))];
        if (places.Length == 0) { Dire("Cochez au moins une pièce."); return; }
        investir = new();
        achatsEnCours = true;
        await LibererAsync();
        achats.Arret = investir.Token;
        (trouvailles, ensembles, tri, ouverte) = ([], null, "", null);
        rienDeMieux.Clear();
        sansReponse.Clear();
        Aller("Investir");
        string prio = reglages.PersoPriorite;
        var portees = pieces;
        var choix = reglages.PersoChoix;
        try
        {
            var candidats = new Dictionary<string, Offre[]>();
            void Etat(string t) => Dispatcher.BeginInvoke(() => Dire(t));
            var plus = EnPlus("") with { Filtres = reglages.AchatFiltres with { BudgetMini = 0, Nom = "" } };
            int niveau = perso.Niveau;
            await Task.Run(() => achats.InvestirAsync(max, prio, portees, Etat, (ou, l) => Dispatcher.BeginInvoke(() =>
            {
                if (l is null) sansReponse.Add(ou);
                else if (l.Length == 0) rienDeMieux.Add(ou);
                else trouvailles = [.. trouvailles, .. l];
                if (courante == "Investir") Aller("Investir");
            }), investir.Token, places, (ou, b) => b.Regler(choix.TryGetValue(ou, out var c) ? c : new(), plus, niveau, false), (ou, l) => candidats[ou] = l));
            if (candidats.Count > 0) ensembles = await Task.Run(() => Combinaisons.ChercherAsync(perso, candidats, max, prio, Etat));
            await Dispatcher.InvokeAsync(() => { });
            Dire(investir.IsCancellationRequested ? "Recherche arrêtée : combinaisons faites avec les pièces déjà vues." : "Recherche finie.");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { achatsEnCours = false; investir = null; }
        if (courante == "Investir") Aller("Investir");
    }

    public async Task EssaiInvestirAsync(double max, Action<string> dit)
    {
        var candidats = new Dictionary<string, Offre[]>();
        await achats.InvestirAsync(max, reglages.PersoPriorite, pieces, dit, (ou, l) => { dit($"-> {ou} : {l?.Length.ToString() ?? "sans réponse"} {string.Join(" / ", (l ?? []).Select(o => $"{o.Nom} {o.Prix} note {o.Note:0.0}"))}"); if (l is null) sansReponse.Add(ou); else if (l.Length == 0) rienDeMieux.Add(ou); else trouvailles = [.. trouvailles, .. l]; }, default, null, (_, b) => b.Regler(new(), EnPlus(""), perso.Niveau, false), (ou, l) => { candidats[ou] = l; dit($"   {ou} : {l.Length} candidats"); });
        ensembles = await Combinaisons.ChercherAsync(perso, candidats, max, reglages.PersoPriorite, dit);
        foreach (var e in ensembles) dit($"== {e.Titre} : {e.Exalts:0} ex, note {e.Note:0.0}, DPS {e.Pourcent("TotalDPS"):0.0} %, Phys {e.Ecart("PhysicalMaximumHitTaken"):0}, EHP {e.Ecart("TotalEHP"):0}, Life {e.Ecart("Life"):0}, Armour {e.Ecart("Armour"):0}, rés {string.Join('/', new[] { "Fire", "Cold", "Lightning", "Chaos" }.Select(x => e.Valeurs[x + "ResistTotal"].Apres))}, attr {string.Join('/', new[] { "Str", "Dex", "Int" }.Select(a => e.Valeurs[a].Apres - e.Valeurs["Req" + a].Apres))} : {string.Join(" + ", Combinaisons.Ordonner(e, perso).Select(p => $"{p.Essai.Place} {p.Vendeur} {p.Prix}"))}");
        await perso.LireAsync();
        dit($"build rendu : DPS {perso.V("TotalDPS"):0}, Life {perso.V("Life"):0}, enregistré {(await calculs.AppelerAsync("app_status"))["build"]?["unsaved"]?.GetValue<bool>() == false}");
    }
}
