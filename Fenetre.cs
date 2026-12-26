using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Compagnon.Modules;
using static Compagnon.Deco;

namespace Compagnon;

// La fenêtre du programme. La fermer la range près de l'horloge ; « Quitter » arrête tout.
public sealed class Fenetre : Window
{
    private readonly TextBlock etatJeu = T("○ Jeu fermé", 13, Doux), etatPrix = T("", 12.5, Doux), etatCalcul = T("", 12.5, Doux), message = T("", 15, OrVif);
    private readonly ContentControl page = new();
    private readonly ScrollViewer defile;
    private readonly StackPanel menu = new();
    private readonly Dictionary<string, Func<UIElement>> pages;
    private readonly Affichage affichage = new();
    private readonly Calculs calculs = new();
    private readonly Personnage perso;
    private readonly Arbre arbre;
    private readonly Achats achats;
    private System.Windows.Forms.NotifyIcon? icone;
    private Reglages reglages = Reglages.Lire();
    private Prix? prix;
    private Moteur? moteur;
    private ModuleComparer? comparateur;
    private Personnage.Piece[] pieces = [];
    private Changement[]? derniers;
    private Comparaison? comparaison;
    private string courante = "Personnage";
    private bool quitter, importe, bourseRemplie, arbreEnCours, achatsEnCours;
    private string? soucisArbre;
    // Page Achats : les choix restent d'une visite à l'autre.
    private string place { get => reglages.PlaceAchat; set => Changer(reglages with { PlaceAchat = value }); }
    private string devise { get => reglages.Devise; set => Changer(reglages with { Devise = value }); }
    private decimal budget { get => reglages.Budget; set => Changer(reglages with { Budget = value }); }
    private string priorite = "Équilibre";
    private readonly Stuff stuff;
    private OffreStuff[]? stuffVus;
    private string stuffCherche = "", ligneCherchee = "";
    private bool toutesStuff;
    private Besoins? besoins;
    private Offre[]? offres;
    private string placeCherchee = "", tri = "";
    private bool avecRunes = true;
    private Offre? ouverte;

    public Personnage Perso => perso;

    public Fenetre()
    {
        Title = "PoE2 Compagnon";
        (Width, Height, MinWidth, MinHeight) = (1180, 820, 900, 560);
        Background = Pierre;
        Foreground = Texte;
        FontSize = 15;
        FontFamily = Police;
        Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), Ascenseur());
        perso = new Personnage(calculs);
        arbre = new Arbre(calculs) { Choisi = reglages.GuideChoisi };
        achats = new Achats(calculs, perso);
        tablettes = new Tablettes(calculs);
        stuff = new Stuff(calculs);
        waystones = new Waystones(calculs);
        pages = new() { ["Accueil"] = PageAccueil, ["Sessions"] = PageSessions, ["Personnage"] = PagePersonnage, ["Équipement"] = PageEquipement, ["Arbre"] = PageArbre, ["Atlas"] = PageAtlas, ["Builds"] = PageBuilds, ["Recherche"] = PageRecherche, ["Achats"] = PageAchats, ["Investir"] = PageInvestir, ["Comparer"] = PageComparer, ["Bourse"] = PageBourse, ["Filtre"] = PageFiltre, ["Modules"] = PageModules, ["Réglages"] = PageReglages };
        calculs.Change += () => Dispatcher.BeginInvoke(() => { etatCalcul.Text = (calculs.Pret ? "● " : "○ ") + calculs.Etat; etatCalcul.Foreground = calculs.Pret ? Vert : Doux; });

        foreach (var (groupe, noms) in new[] { ("", new[] { "Accueil" }), ("Personnage", ["Personnage", "Équipement", "Arbre", "Builds"]), ("Jeu", ["Atlas", "Recherche", "Sessions", "Filtre"]), ("Monnaie", ["Bourse", "Achats", "Investir", "Comparer"]), ("Outil", ["Modules", "Réglages"]) })
        {
            var ici = noms.Where(n => (Calculs.Compte || n != "Investir") && (Calculs.Present || n is not ("Personnage" or "Équipement" or "Arbre" or "Comparer" or "Builds" or "Investir"))).ToArray();
            if (ici.Length == 0) continue;
            if (groupe != "") menu.Children.Add(new Border { Margin = new(18, 8, 0, 0), Child = Capitales(groupe, 14, Bronze) });
            foreach (var nom in ici) menu.Children.Add(Onglet(nom));
        }
        var etats = new StackPanel { Margin = new(18, 0, 14, 16), Children = { Filet(new(0, 0, 0, 8)), etatJeu, etatCalcul, etatPrix, Bouton("Quitter", Quitter, true) } };
        if (!Calculs.Present) etatCalcul.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(etats, Dock.Bottom);
        var titre = new StackPanel { Margin = new(10, 20, 10, 14), Children = { Capitales("Path of Exile 2", 14, Doux), Capitales("Compagnon", 31, OrVif), Filet(new(0, 6, 0, 0)) } };
        foreach (var t in titre.Children.OfType<TextBlock>()) t.HorizontalAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(titre, Dock.Top);
        var gauche = new Border { Width = 214, Background = B(0, 0, 0, 120), BorderBrush = Bronze, BorderThickness = new(0, 0, 1, 0), Child = new DockPanel { Children = { titre, etats, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = menu } } } };
        DockPanel.SetDock(gauche, Dock.Left);
        message.Margin = new(28, 4, 28, 14);
        DockPanel.SetDock(message, Dock.Bottom);
        defile = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(28, 20, 22, 10), Content = page };
        Content = new Grid { Children = { new Border { Background = Pierre }, new Border { Background = Vignette }, new DockPanel { Children = { gauche, message, defile } } } };
        // Page Arbre : une ou deux colonnes selon la largeur.
        defile.SizeChanged += (_, _) => { if (courante == "Arbre" && arbre.Connu && defile.ViewportWidth > 1240 != arbreLarge) Dispatcher.BeginInvoke(() => Aller("Arbre")); };
        Aller("Accueil");
    }

    // Rempli quand on se ferme pour se rouvrir : « --discret » si la fenêtre était rangée.
    public string? Rouvrir { get; private set; }
    private readonly EventWaitHandle relance = new(false, EventResetMode.AutoReset, Program.Relance);

    public void Demarrer()
    {
        ThreadPool.RegisterWaitForSingleObject(relance, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (quitter) return;
            Rouvrir = IsVisible && WindowState != WindowState.Minimized ? "--discret --montrer" : "--discret --rangee";
            Journal.Noter("nouvelle version : le Compagnon se relance");
            Quitter();
        }), null, -1, true);
        Steam.Preparer();
        affichage.Show(); // crée la fenêtre, hors de l'écran, pour poser l'exclusion des captures
        affichage.Hide();
        var choix = new System.Windows.Forms.ContextMenuStrip();
        choix.Items.Add("Ouvrir le Compagnon", null, (_, _) => Montrer());
        choix.Items.Add("Quitter", null, (_, _) => Quitter());
        icone = new() { Text = "PoE2 Compagnon", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!), ContextMenuStrip = choix, Visible = true };
        icone.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Montrer(); };
        if (!affichage.Exclue) Dire("Windows refuse de cacher l'affichage aux captures : les modules ne peuvent pas fonctionner.");

        prix = new Prix(() => reglages, () => moteur?.Jeu.Ouvert == true, t => Dispatcher.BeginInvoke(() => { etatPrix.Text = t; if (reglages.FiltreAuto && bilanFiltre is null && prix?.Livre is not null && moteur?.Jeu.Ouvert == true) CreerFiltre(); if (courante == "Bourse" && !bourseRemplie) Aller("Bourse"); SurveillerFiltre(); }));
        moteur = new Moteur(new Services(affichage, prix, () => reglages, perso, arbre) { Changer = f => Dispatcher.BeginInvoke(() => { Changer(f(reglages)); if (courante is "Modules" or "Arbre" or "Atlas") Aller(courante); }) });
        comparateur = moteur.Modules.OfType<ModuleComparer>().First();
        moteur.JeuOuvert += () => Dispatcher.BeginInvoke(() =>
        {
            (etatJeu.Text, etatJeu.Foreground) = ("● Jeu ouvert", Vert);
            icone.ShowBalloonTip(3000, "PoE2 Compagnon", "Prêt : le jeu est détecté.", System.Windows.Forms.ToolTipIcon.None);
            _ = ReprendreAsync();
        });
        moteur.JeuFerme += () => Dispatcher.BeginInvoke(async () =>
        {
            (etatJeu.Text, etatJeu.Foreground) = ("○ Jeu fermé", Doux);
            // Le jeu peut recréer sa fenêtre (changement d'affichage) : on laisse un délai.
            await Task.Delay(15000);
            if (reglages.FermerAvecJeu && !Demarrage.Actif && moteur?.Jeu.Ouvert == false && !quitter)
            {
                Journal.Noter("jeu fermé, le Compagnon se ferme");
                Quitter();
            }
        });
        Fortune.Change += () => Dispatcher.BeginInvoke(() => { if (courante == "Bourse" && !IsKeyboardFocusWithin) Aller("Bourse"); });
        Session.Change += () => Dispatcher.BeginInvoke(() => { if (courante is "Accueil" or "Sessions" && !IsKeyboardFocusWithin) Aller(courante); });
        _ = Task.Run(Session.Lire); // les maps passées, même jeu fermé
        moteur.Demarrer();
        _ = Task.Run(prix.BoucleAsync);
        _ = ReprendreAsync();

        // Raccourci et presse-papiers demandés à Windows : pas de surveillance du clavier.
        var h = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(h)!.AddHook((nint _, int m, nint quoi, nint _, ref bool _) =>
        {
            if (m == 0x0312 && quoi == 1) moteur?.Relire();
            if (m == 0x0312 && quoi == 2) Photographier();
            if (m == 0x031D) Copie();
            return 0;
        });
        if (!RegisterHotKey(h, 2, 0x4000 | 0x1 | 0x2, 0x53)) Journal.Noter("Ctrl+Alt+S est déjà pris par un autre programme");
        if (!RegisterHotKey(h, 1, 0x4000 | 0x1 | 0x2, 0x52)) Journal.Noter("Ctrl+Alt+R est déjà pris par un autre programme");
        AddClipboardFormatListener(h);
    }

    // Ctrl+Alt+S : l'écran du jeu avec les étiquettes, dans le presse-papiers.
    private async void Photographier()
    {
        if (moteur?.Jeu is not { Devant: true } jeu) return;
        try
        {
            using var vue = jeu.Image();
            if (vue is null) return;
            Clipboard.SetImage(affichage.Photo(vue));
            affichage.Poser("photo", vue.ScreenBounds, vue.Scale, dc => Trait.Plaque(dc, Trait.Texte("Capture copiée, avec les étiquettes", 24, Trait.Vert), 1060, 90, 12, Trait.Vert));
            await Task.Delay(1500);
            affichage.Retirer("photo");
        }
        catch (Exception e) when (e is ExternalException or InvalidOperationException or IOException) { Journal.Noter("capture : " + e.Message); }
    }

    // Ctrl+C dans le jeu. Rien n'est lu quand le jeu n'est pas au premier plan.
    private void Copie()
    {
        if (moteur?.Jeu.Devant != true || !reglages.Actif("comparer")) return;
        try { if (Clipboard.ContainsText() && Clipboard.GetText() is var t && Personnage.EstObjet(t)) comparateur?.Demander(t); }
        catch (ExternalException) { } // presse-papiers occupé par un autre programme
    }

    // Moteur de calcul, puis personnage ; l'import n'a lieu qu'une fois, jeu ouvert.
    private async Task ReprendreAsync()
    {
        if (!Calculs.Present) return;
        try
        {
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); if (courante is "Personnage" or "Accueil") Aller(courante); return; }
            if (Calculs.Compte && reglages.ImportAuto && !importe && moteur?.Jeu.Ouvert == true) { importe = true; await MettreAJourAsync(); return; }
            if (!Calculs.Compte && !Import_Existe()) { if (courante is "Personnage" or "Accueil") Aller(courante); return; }
            await ChargerAsync();
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
    }

    private static bool Import_Existe() => Directory.Exists(Path.Combine(Calculs.Dossier, "Builds")) && Directory.EnumerateFiles(Path.Combine(Calculs.Dossier, "Builds"), "*.xml").Any();

    private async Task ChargerAsync()
    {
        await Task.Run(perso.LireAsync);
        pieces = await Task.Run(perso.EquipementAsync);
        icones = await Task.Run(() => Icones.LireAsync(perso.Nom));
        if (!Calculs.Compte) competences = await Task.Run(perso.CompetencesAsync);
        arbre.Oublier();
        if (courante is "Accueil" or "Personnage" or "Équipement" or "Arbre") Aller(courante);
        Session.Personnage = perso.Nom;
        _ = ChargerArbreAsync(); // le plan est prêt quand on ouvre la page
    }

    private async Task MettreAJourAsync()
    {
        try
        {
            Dire("Lecture de votre personnage...");
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            derniers = await Task.Run(perso.MettreAJourAsync);
            await ChargerAsync();
            Dire(derniers.Length == 0 ? "À jour, rien n'a changé. (Changez de zone dans le jeu après un achat.)" : "Personnage mis à jour et enregistré.");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
    }

    private bool connexionEnCours;

    private async Task ConnecterAsync()
    {
        if (connexionEnCours) { Dire("La page de connexion est déjà ouverte dans votre navigateur."); return; }
        connexionEnCours = true;
        try
        {
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            async Task<bool> Connecte() => (await Task.Run(() => calculs.AppelerAsync("app_status", null, 20)))["pathOfExileLogin"]?.GetValue<bool>() == true;
            if (await Connecte()) { Dire("Vous êtes déjà connecté : rien à faire."); return; }
            await Task.Run(Calculs.Connecter);
            Dire("Une page s'ouvre dans votre navigateur : acceptez-la dans les 5 minutes.");
            for (int i = 0; i < 150; i++)
            {
                await Task.Delay(2000);
                if (!await Connecte()) continue;
                Dire("Connecté à votre compte.");
                await MettreAJourAsync();
                return;
            }
            Dire("Pas de réponse de la page de connexion. Recliquez sur « Se connecter » quand vous êtes prêt.");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { connexionEnCours = false; }
    }

    private static bool Prevu(Exception e)
    {
        if (e is not (ErreurCalcul or HttpRequestException or OperationCanceledException or IOException or System.Xml.XmlException or System.Text.Json.JsonException)) return false;
        Journal.Noter("calculs : " + e.Message);
        return true;
    }

    // ---- Pages ----

    private UIElement PagePersonnage()
    {
        var pile = new StackPanel();
        if (!perso.Connu)
        {
            pile.Children.Add(TitrePage("Personnage", !Calculs.Compte ? "Pas encore de personnage : importez le vôtre, sans compte ni mot de passe." : calculs.Etat));
            if (!Calculs.Compte) { pile.Children.Add(Bouton("Importer mon personnage", () => Aller("Builds"))); return pile; }
            if (Calculs.AncienOuvert) pile.Children.Add(Bouton("Fermer l'ancien Path of Building", async () => { await Task.Run(Calculs.FermerAncienAsync); await ReprendreAsync(); Aller(courante); }));
            else pile.Children.Add(Bouton("Réessayer", () => _ = ReprendreAsync()));
            return pile;
        }
        double V(string c) => perso.V(c);
        // En tête : les deux globes, comme en bas de l'écran du jeu, et le nom entre les deux.
        var nom = Capitales(perso.Nom, 42, OrVif);
        var sous = T($"{perso.Classe}, niveau {perso.Niveau}", 17, Texte);
        var comp = T($"{perso.Competence}, {V("TotalDPS"):#,0} DPS{(perso.EnCombat ? " en combat" : "")}", 16, Doux);
        var maj = BoutonMaj();
        maj.Margin = new(0, 10, 0, 0);
        var centre = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { nom, Filet(new(0, 2, 0, 6), 280), sous, comp, maj } };
        foreach (FrameworkElement e in centre.Children) e.HorizontalAlignment = HorizontalAlignment.Center;
        var tete = new Grid { Margin = new(0, 0, 0, 16) };
        foreach (var l in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) tete.ColumnDefinitions.Add(new() { Width = l });
        var vie = Globe($"{V("Life"):#,0}", "Life", false);
        var mana = Globe($"{V("Mana"):#,0}", "Mana", true);
        Grid.SetColumn(centre, 1);
        Grid.SetColumn(mana, 2);
        tete.Children.Add(vie);
        tete.Children.Add(centre);
        tete.Children.Add(mana);
        pile.Children.Add(tete);
        if (!Calculs.Compte && competences.Select(c => c.Nom).Distinct().ToArray() is { Length: > 1 } noms)
            pile.Children.Add(Carte("Compétence calculée", Choix(noms, competences.FirstOrDefault(c => c.Choisie).Nom ?? noms[0], v => _ = ChoisirCompetenceAsync(v))));

        // Mêmes chiffres que la feuille de personnage du jeu, au repos.
        Brush Res(string e) => V($"Missing{e}Resist") switch { <= 0 => Vert, <= 5 => Ambre, _ => e == "Chaos" && V("ChaosResist") >= 60 ? Vert : Rouge };
        (string, string, Brush?, string?) R(string e) => (e, $"{V(e + "Resist"):0} %", Res(e), $"{V(e + "ResistTotal"):0} % / max {perso.ResistMax(e):0}");
        pile.Children.Add(DeuxColonnes(
            Carte("Dégâts", Tuiles(("DPS", $"{V("TotalDPS"):#,0}", null, perso.EnCombat ? "en combat" : null),
                V("AverageBurstHits") > 1 ? ($"Par {perso.Competence}", $"{V("AverageBurstDamage"):#,0}", null, $"{V("AverageBurstHits"):0} coups") : ("Attacks per second", $"{V("Speed"):0.00}", null, null), ("Crit Chance", $"{V("CritChance"):0.0} %", null, null), ("Mana Cost", $"{V("ManaCost"):0}", null, null))),
            Carte("Résistances", Tuiles(R("Fire"), R("Cold"), R("Lightning"), R("Chaos")))));
        pile.Children.Add(DeuxColonnes(
            Carte("Défense", Tuiles(("Armour", $"{V("SheetPhysicalReduction"):0} %", null, $"{V("Armour"):#,0}"), ("Evasion", $"{V("EvadeChance"):0} %", null, $"{V("Evasion"):#,0}"), ("Deflection", $"{V("RestDeflectChance"):0} %", null, $"{V("RestDeflectionRating"):#,0}"), ("Block", $"{V("BlockChance"):0} %", null, null))),
            Carte("Dégâts réduits par l'Armour", Tuiles(("Physical", $"{V("SheetPhysicalReduction"):0} %", null, $"{V("Armour"):#,0}"), ("Elemental", $"{V("SheetElementalReduction"):0} %", null, $"{V("RestElementalArmour"):#,0}"), ("Chaos", $"{V("SheetChaosReduction"):0} %", null, $"{V("RestChaosArmour"):#,0}")),
                T("Estimation du jeu, au repos. S'ajoute aux résistances.", 13, Doux))));
        pile.Children.Add(DeuxColonnes(
            Carte("Plus gros coup encaissé", Tuiles([.. new[] { "Physical", "Fire", "Cold", "Lightning", "Chaos" }.Select(e => (e, $"{V(e + "MaximumHitTaken"):#,0}", (Brush?)null, (string?)null))])),
            Carte("Réserves", Tuiles(("Effective HP", $"{V("TotalEHP"):#,0}", null, null), ("Runic Ward", $"{V("Ward"):#,0}", null, null), ("Spirit", $"{V("Spirit"):0}", null, $"{V("SpiritUnreserved"):0} libres"), ("Mana per second", $"{V("ManaRegenRecovery"):0.0}", null, null), ("Movement Speed", $"+{(V("EffectiveMovementSpeedMod") - 1) * 100:0} %", null, null)))));
        if (perso.EnCombat && perso.V("TotalDPS") > perso.AuRepos * 1.005)
            pile.Children.Add(new Border { Margin = new(4, -6, 0, 10), Child = T("Dégâts avec Frenzy Charges et Rage au maximum, si votre personnage en a. La moyenne sur un long combat est plus basse.", 13, Doux) });
        if (V("DeflectionRating") - V("RestDeflectionRating") >= 1)
            pile.Children.Add(new Border { Margin = new(4, -6, 0, 12), Child = T($"En combat, Refraction ajoute : Deflection {V("DeflectionRating"):#,0} ({V("DeflectChance"):0} %) et plus d'Armour contre les dégâts élémentaires. Effective HP et plus gros coup en tiennent compte.", 13, Doux) });
        pile.Children.Add(Carte("À retenir", [.. perso.Conseils().Select(c => (UIElement)Point(c.Texte, c.Alerte ? Ambre : Texte))]));
        if (derniers is { Length: > 0 }) pile.Children.Add(Carte("Dernier changement", [.. derniers.Select(c => (UIElement)T((c.Bon ? "▲ " : "▼ ") + c.Texte, 15, c.Bon ? Vert : Rouge))]));
        if (Progression.Lire().Where(e => e.Nom == perso.Nom && e.Combat == perso.EnCombat).ToArray() is { Length: >= 2 } h)
            pile.Children.Add(Carte($"Progression depuis le {h[0].Quand:dd/MM}", Colonnes(new Courbe([.. h.Select(e => e.Dps)], "DPS"), new Courbe([.. h.Select(e => e.Life)], "Life"), new Courbe([.. h.Select(e => e.Ehp)], "Effective HP"))));
        return pile;
    }

    private FrameworkElement BoutonMaj(bool petit = false) => Calculs.Compte ? Bouton("Mettre à jour depuis le jeu", () => _ = MettreAJourAsync(), petit) : Bouton("Importer de nouveau", () => Aller("Builds"), petit);

    // ---- Builds : apporter son personnage et le guide à suivre, à la main ----

    private string nomImport = "";
    private (int Groupe, string Nom, bool Choisie)[] competences = [];

    private async Task ChoisirCompetenceAsync(string nom)
    {
        try
        {
            if (competences.FirstOrDefault(c => c.Nom == nom) is not { Groupe: > 0 } c || c.Choisie) return;
            await Task.Run(async () => { await perso.ChoisirAsync(c.Groupe); await calculs.AppelerAsync("build_save"); });
            await ChargerAsync();
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
    }

    private UIElement PageBuilds()
    {
        var pile = new StackPanel { Children = { TitrePage("Builds", Calculs.Compte ? "Le guide à suivre, depuis Maxroll ou Mobalytics." : "Votre personnage et le guide à suivre, sans compte ni mot de passe.") } };
        if (!Calculs.Compte)
        {
            var code = Saisie("");
            (code.AcceptsReturn, code.Height, code.FontSize, code.TextWrapping, code.VerticalScrollBarVisibility) = (false, 74, 12.5, TextWrapping.Wrap, ScrollBarVisibility.Auto);
            var nom = Saisie(nomImport.Length > 0 ? nomImport : perso.Connu ? perso.Nom : "Mon personnage");
            nom.TextChanged += (_, _) => nomImport = nom.Text;
            pile.Children.Add(Carte(perso.Connu ? $"Votre personnage : {perso.Nom}, {perso.Classe} niveau {perso.Niveau}" : "Votre personnage",
                T("Collez le code de votre personnage, ou un lien de partage :", 15), Cadre(code, new(5)),
                T("Nom, pour vous y retrouver (le même nom remplace l'ancien) :", 14, Doux), Cadre(nom, new(5)),
                Bouton("Importer", () => _ = ImporterPersoAsync(code.Text, nom.Text)),
                Point("poe.ninja : cherchez votre personnage dans Builds, ouvrez-le, puis copiez son code Path of Building. Il doit être public et assez haut niveau.", Doux),
                Point("Path of Building (gratuit) : Import/Export, importez votre personnage, puis Generate et Copy.", Doux),
                Point("Liens acceptés : pobb.in, maxroll.gg/poe2/pob, poe.ninja/poe2/pob, poe2db.tw/pob, pob.codes.", Doux),
                T("À refaire quand vous changez d'équipement ou placez des points.", 13, Doux)));
        }
        var guides = Compagnon.Import.Guides();
        var l = new List<UIElement> { T("Glissez ici un fichier .build (ou le zip de Mobalytics), ou choisissez-le :", 15), Bouton("Choisir un fichier .build", ChoisirGuides) };
        foreach (var g in guides)
        {
            bool suivi = arbre.Choisi == g.Fichier || arbre.Choisi is null && arbre.Guide == g.Nom;
            l.Add(Case(g.Nom, $"{(g.Auteur is { Length: > 0 } a ? $"par {a}, " : "")}{g.Points} talents", suivi, v => Suivre(v ? g.Fichier : null)));
        }
        if (guides.Length == 0) l.Add(T("Aucun guide pour l'instant.", 14, Doux));
        l.Add(Point("Maxroll : ouvrez le planner du guide, puis « Export Build Planner (GGG) ».", Doux));
        l.Add(Point("Mobalytics : en bas du guide, « Build Planner Export ».", Doux));
        l.Add(T("Les fichiers sont rangés dans le Build Planner du jeu : vous les y retrouverez aussi.", 13, Doux));
        var carte = Carte("Build à suivre", [.. l]);
        carte.AllowDrop = true;
        carte.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        carte.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) AjouterGuides(f); e.Handled = true; };
        pile.Children.Add(carte);
        return pile;
    }

    private void ChoisirGuides()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "Fichier de build", Filter = "Builds (*.build, *.zip)|*.build;*.zip", Multiselect = true };
        if (d.ShowDialog(this) == true) AjouterGuides(d.FileNames);
    }

    private void AjouterGuides(string[] fichiers)
    {
        try
        {
            var l = Compagnon.Import.AjouterGuides(fichiers);
            Suivre(l[0].Fichier);
            bool autre = perso.Connu && perso.Base.Length > 0 && l[0].Classe.Length > 0 && !l[0].Classe.StartsWith(perso.Base, StringComparison.OrdinalIgnoreCase);
            Dire(autre ? $"« {l[0].Nom} » ajouté, mais il est pour une autre classe ({l[0].Classe.TrimEnd('1', '2', '3')}) : votre personnage est {perso.Base}." : l.Length == 1 ? $"« {l[0].Nom} » ajouté : c'est le build à suivre." : $"{l.Length} builds ajoutés. Cochez celui à suivre.");
        }
        catch (Exception e) when (e is ErreurCalcul or IOException or UnauthorizedAccessException) { Dire(e.Message); }
    }

    private void Suivre(string? fichier)
    {
        Changer(reglages with { GuideChoisi = fichier });
        arbre.Choisi = fichier;
        arbre.Oublier();
        if (perso.Connu) _ = ChargerArbreAsync();
        if (courante == "Builds") Aller("Builds");
    }

    private async Task ImporterPersoAsync(string texte, string nom)
    {
        try
        {
            Dire("Lecture du build...");
            var p = await Task.Run(() => Compagnon.Import.PersonnageAsync(texte, nom));
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            await Task.Run(() => calculs.AppelerAsync("build_open", new() { ["path"] = p.Fichier, ["discard_unsaved"] = true }));
            await Task.Run(perso.TrouverPrincipaleAsync);
            await ChargerAsync();
            Progression.Ajouter(perso);
            Dire($"{perso.Nom} importé : {perso.Classe} niveau {perso.Niveau}.");
            Aller("Personnage");
        }
        catch (Exception e) when (Prevu(e) || e is IOException or UnauthorizedAccessException) { Dire(e.Message); }
    }

    // ---- Recherche : le texte à coller dans le coffre du jeu ----

    private bool rechercheTablettes;

    private UIElement PageRecherche()
    {
        var pile = new StackPanel { Children = { TitrePage("Recherche", "Retrouvez d'un coup les bonnes waystones ou tablettes dans vos onglets."), Choix(["Waystones", "Tablettes"], rechercheTablettes ? "Tablettes" : "Waystones", v => { rechercheTablettes = v == "Tablettes"; Aller("Recherche"); }) } };
        var sortie = Saisie("");
        (sortie.IsReadOnly, sortie.TextWrapping, sortie.FontSize) = (true, TextWrapping.Wrap, 14);
        var bilan = T("", 13.5, Doux);
        void Montrer()
        {
            string t = rechercheTablettes ? Recherche.TabletteQui(typeTablette, Tablettes.Lignes(typeTablette).Where(l => Voulues(typeTablette).Contains(l.Stat)).Select(l => l.Texte))
                : Recherche.Waystones(reglages.WaystoneMinis, reglages.WaystoneToutes, reglages.WaystoneTier, reglages.WaystoneRetours, reglages.WaystoneSauf);
            sortie.Text = t;
            (bilan.Text, bilan.Foreground) = t.Length > Recherche.Limite ? ($"{t.Length} signes : le jeu en accepte {Recherche.Limite}. Décochez une ligne ou deux.", Rouge) : ($"{t.Length} signes sur {Recherche.Limite}.", Doux);
        }
        if (rechercheTablettes)
        {
            var voulues = Voulues(typeTablette);
            var l = new StackPanel();
            foreach (var x in Tablettes.Lignes(typeTablette))
                l.Children.Add(Case(x.Texte.Replace("#", "X"), "", voulues.Contains(x.Stat), v =>
                {
                    if (v) voulues.Add(x.Stat); else voulues.Remove(x.Stat);
                    Changer(reglages with { LignesTablettes = new(reglages.LignesTablettes) { [typeTablette] = [.. voulues] } });
                    Montrer();
                }));
            pile.Children.Add(Carte("Avec au moins une de ces lignes", Choix(Tablettes.Types, typeTablette, v => { typeTablette = v; Aller("Recherche"); }), l));
        }
        else foreach (var c in CriteresWaystones(Montrer, true)) pile.Children.Add(c);
        Montrer();
        pile.Children.Insert(2, Carte("À coller dans le jeu", Cadre(sortie, new(6)), bilan, Bouton("Copier", () => { if (sortie.Text.Length > 0) Copier(sortie.Text, "Copié. Dans le jeu : ouvrez le coffre, Ctrl+F, puis Ctrl+V."); }),
            T("Dans le jeu : ouvrez le coffre, Ctrl+F, puis Ctrl+V. Les objets trouvés restent éclairés. Le jeu doit être en anglais.", 13, Doux)));
        return pile;
    }

    // Les mêmes critères servent au coffre et aux achats.
    private IEnumerable<UIElement> CriteresWaystones(Action change, bool coffre)
    {
        void Garder(Reglages r) { Changer(r); change(); }
        var chiffres = new StackPanel();
        foreach (var c in Recherche.Chiffres)
            chiffres.Children.Add(Champ(c + " d'au moins (%)", reglages.WaystoneMinis.GetValueOrDefault(c), v => Garder(reglages with { WaystoneMinis = new(reglages.WaystoneMinis) { [c] = (int)Math.Clamp(v, 0, 999) } })));
        TextBlock Mot(string t) { var x = Capitales(t, 15, Or); x.Margin = new(0, 8, 0, 0); return x; }
        var l = new List<UIElement> { T("0 : peu importe.", 13, Doux), chiffres };
        if (coffre) { l.Add(Mot("Ces chiffres")); l.Add(Choix(["Tous à la fois", "Au moins un"], reglages.WaystoneToutes ? "Tous à la fois" : "Au moins un", v => Garder(reglages with { WaystoneToutes = v == "Tous à la fois" }))); }
        l.Add(Mot("Tier"));
        l.Add(coffre ? Choix(["Tous", "15 et plus", "16"], reglages.WaystoneTier switch { 16 => "16", 15 => "15 et plus", _ => "Tous" }, v => Garder(reglages with { WaystoneTier = v switch { "16" => 16, "Tous" => 0, _ => 15 } }))
            : Choix(["15", "16"], reglages.WaystoneTier == 16 ? "16" : "15", v => Garder(reglages with { WaystoneTier = int.Parse(v) })));
        l.Add(Mot("Retours possibles après une mort"));
        l.Add(Choix(["Peu importe", "1 et plus", "2 et plus", "3 et plus"], reglages.WaystoneRetours == 0 ? "Peu importe" : $"{reglages.WaystoneRetours} et plus", v => Garder(reglages with { WaystoneRetours = v[0] == 'P' ? 0 : v[0] - '0' })));
        yield return Carte("Ce que vous cherchez", [.. l]);
        var sauf = reglages.WaystoneSauf.ToHashSet();
        var liste = new StackPanel();
        foreach (var x in Recherche.Lignes.Where(x => Modules.ModuleWaystones.Avis(x.Stat, 999).Risque > 0).OrderByDescending(x => Modules.ModuleWaystones.Avis(x.Stat, 999).Risque))
            liste.Children.Add(Case(x.Texte.Replace("#", "X"), "", sauf.Contains(x.Stat), v => { if (v) sauf.Add(x.Stat); else sauf.Remove(x.Stat); Garder(reglages with { WaystoneSauf = [.. sauf] }); }));
        yield return Carte("Sans ces lignes dangereuses", liste);
    }

    // ---- Accueil : ce qu'il y a à faire, et où en est la journée ----

    private UIElement PageAccueil()
    {
        var pile = new StackPanel { Children = { TitrePage(perso.Connu ? $"Bonjour {perso.Nom}" : "Accueil", perso.Connu ? $"{perso.Classe}, niveau {perso.Niveau}" : Calculs.Present ? calculs.Etat : "Les prix et les conseils s'affichent par-dessus le jeu.") } };
        UIElement Lien(string t, Brush c, string ou)
        {
            var b = new Border { Background = Brushes.Transparent, Padding = new(6, 2, 6, 2), Cursor = System.Windows.Input.Cursors.Hand, Child = Point(t, c) };
            b.MouseEnter += (_, _) => b.Background = B(255, 200, 110, 22);
            b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (_, _) => Aller(ou);
            return b;
        }
        var faire = new List<UIElement>();
        if (arbre.Connu && arbre.Suivi(reglages.GuideALaLettre) is { } plan)
        {
            if (plan.Maintenant.Length > 0) faire.Add(Lien($"Arbre : {plan.Maintenant.Length} {(plan.Maintenant.Length > 1 ? "changements" : "changement")} à faire maintenant ({plan.Maintenant[0].N.Nom.Trim()}{(plan.Maintenant[0].Jeu > 0 ? $", Weapon Set {plan.Maintenant[0].Jeu}" : "")}).", Vert, "Arbre"));
            if (plan.PlusTard.FirstOrDefault() is { } p) faire.Add(Lien($"Au niveau {p.Niveau} : prenez {p.N.Nom.Trim()}.", Texte, "Arbre"));
        }
        if (arbre.Connu && arbre.Quetes.Length > 0) faire.Add(Lien($"{arbre.Quetes.Length} récompenses définitives à aller chercher : {string.Join(", ", arbre.Quetes.Take(3).Select(q => q.Nom))}.", Ambre, "Arbre"));
        foreach (var c in perso.Conseils().Where(c => c.Alerte).Take(3)) faire.Add(Lien(c.Texte, Ambre, "Personnage"));
        foreach (var a in Atlas.Donnees.Arbres.Where(a => Atlas.Vus(a.Cle).Count > 0))
            if (Atlas.Pas(Atlas.Plan(a.Cle, reglages), Atlas.Pris(a.Cle)).FirstOrDefault() is { } s) faire.Add(Lien($"{a.Nom} : prochain point, {s.But.Nom}.", Texte, "Atlas"));
        if (caches is { Length: > 0 }) faire.Add(Lien($"Votre filtre cache {caches.Length} objets chers : {string.Join(", ", caches.Take(2).Select(c => c.Nom))}.", Ambre, "Filtre"));
        if (faire.Count == 0) faire.Add(T(!Calculs.Compte && !perso.Connu ? "Première fois ? Réglages, « Copier la ligne pour Steam » : le Compagnon s'ouvrira avec le jeu. Puis importez votre personnage dans la page Builds, et ouvrez vos arbres d'Atlas et vos onglets de coffre dans le jeu, une fois chacun." : perso.Connu ? "Rien à signaler : tout est à jour." : "Lecture de votre personnage...", 15, Doux));
        pile.Children.Add(Carte("À faire", [.. faire]));

        var jour = Session.Maps().Where(m => m.Debut.Date == DateTime.Today).ToArray();
        var gauche = Carte("Aujourd'hui", jour.Length == 0 ? T("Pas encore de map aujourd'hui.", 15, Doux) : TuilesSession(jour), Bouton("Voir mes sessions", () => Aller("Sessions"), true));
        FrameworkElement droite;
        if (prix?.Livre is { } livre && Fortune.Lire() is { Count: > 0 } coffre)
        {
            string E(decimal v) => Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(Math.Abs(v), livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine });
            var g = Fortune.Bilan(livre);
            droite = Carte("Votre coffre", T(E(coffre.Values.Sum(o => Fortune.Valeur(o, livre))), 30, OrVif, true), T($"{coffre.Count} onglets lus" + (g is { Lignes.Length: > 0 } b ? $", {(b.Gain < 0 ? "−" : "+")}{E(b.Gain)} aujourd'hui" : ""), 15, Doux), Bouton("Voir la Bourse", () => Aller("Bourse"), true));
        }
        else droite = Carte("Votre coffre", T("Ouvrez vos onglets dans le jeu, un par un : le Compagnon les lit à l'écran et fait le total. Le jeu ne donne pas d'autre accès au coffre.", 15, Doux));
        pile.Children.Add(DeuxColonnes(gauche, droite));
        if (perso.Connu)
        {
            double V(string c) => perso.V(c);
            pile.Children.Add(Carte("Votre personnage", Tuiles(("DPS", $"{V("TotalDPS"):#,0}", null, perso.EnCombat ? "en combat" : null), ("Life", $"{V("Life"):#,0}", null, null), ("Effective HP", $"{V("TotalEHP"):#,0}", null, null), ("Armour", $"{V("Armour"):#,0}", null, null)), BoutonMaj(true)));
        }
        pile.Children.Add(Carte("Dans le jeu", Point("Survolez un objet : son prix s'affiche. Ouvrez un onglet du coffre : il est compté en silence, le total est dans la Bourse.", Texte), Point(Calculs.Present ? "Ctrl+C sur une pièce : gains et pertes face à la vôtre." + (Calculs.Compte ? " Et son prix de vente, si elle est rare." : "") : "Ctrl+C sur une monnaie, un Omen, une rune ou une gemme : son prix.", Texte), Point("Ctrl+Alt+S : capture avec les étiquettes. Ctrl+Alt+R : relire l'écran.", Texte)));
        return pile;
    }

    private static string Duree(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00}" : $"{(int)t.TotalMinutes} min {t.Seconds:00}";

    private UIElement TuilesSession(MapFaite[] maps)
    {
        var finies = maps.Where(m => m.Duree > TimeSpan.FromSeconds(45)).ToArray();
        var moyenne = finies.Length == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(finies.Average(m => m.Duree.TotalSeconds));
        decimal butin = maps.Sum(m => m.Butin ?? 0);
        var l = new List<(string, string, Brush?, string?)> { ("Maps", maps.Length.ToString(), null, null), ("Par map", Duree(moyenne), null, "en moyenne"), ("Temps en map", Duree(TimeSpan.FromSeconds(maps.Sum(m => m.Duree.TotalSeconds))), null, null), ("Morts", maps.Sum(m => m.Morts).ToString(), maps.Sum(m => m.Morts) == 0 ? Vert : Ambre, null) };
        if (butin > 0 && prix?.Livre is { } livre) l.Add(("Butin vu", Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(butin, livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine }), OrVif, "inventaire"));
        return Tuiles([.. l]);
    }

    private UIElement PageSessions()
    {
        var maps = Session.Maps();
        var pile = new StackPanel { Children = { TitrePage("Sessions", "Vos maps, d'après le journal que le jeu écrit lui-même. Vos messages ne sont jamais lus.") } };
        if (maps.Length == 0) { pile.Children.Add(T("Aucune map trouvée pour l'instant.", 16, Doux)); return pile; }
        var jours = maps.GroupBy(m => m.Debut.Date).OrderByDescending(g => g.Key).ToArray();
        pile.Children.Add(Carte(jours[0].Key == DateTime.Today ? "Aujourd'hui" : $"Dernière session, le {jours[0].Key:dd/MM}", TuilesSession([.. jours[0]])));
        string E(decimal? v) => v is { } d && prix?.Livre is { } livre ? Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(d, livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine }) : "";
        Grid Table(double[] largeurs, IEnumerable<(string[] Cases, Brush? C)> lignes)
        {
            var g = new Grid();
            foreach (double x in largeurs) g.ColumnDefinitions.Add(new() { Width = x == 0 ? new(1, GridUnitType.Star) : new(x) });
            int n = 0;
            foreach (var (cases, c) in lignes)
            {
                g.RowDefinitions.Add(new() { Height = GridLength.Auto });
                for (int i = 0; i < cases.Length; i++)
                {
                    var t = T(cases[i], 14.5, n == 0 ? Or : c ?? Texte);
                    (t.TextAlignment, t.Margin, t.TextWrapping) = (i == 0 ? TextAlignment.Left : TextAlignment.Right, new(4, 3, 8, 3), TextWrapping.NoWrap);
                    Grid.SetRow(t, n);
                    Grid.SetColumn(t, i);
                    g.Children.Add(t);
                }
                n++;
            }
            return g;
        }
        var parJour = Table([0, 60, 110, 80], jours.Take(8).Select(j => (new[] { j.Key == DateTime.Today ? "Aujourd'hui" : $"{j.Key:dddd dd/MM}", j.Count().ToString(), Duree(TimeSpan.FromSeconds(j.Average(m => m.Duree.TotalSeconds))), j.Sum(m => m.Morts).ToString() }, (Brush?)null)).Prepend((["Jour", "Maps", "Par map", "Morts"], null)));
        var parMap = Table([0, 60, 110, 80], maps.Where(m => m.Duree > TimeSpan.FromSeconds(45)).GroupBy(m => m.Nom).Where(g => g.Count() >= 2).OrderBy(g => g.Average(m => m.Duree.TotalSeconds)).Take(8).Select(g => (new[] { g.Key, g.Count().ToString(), Duree(TimeSpan.FromSeconds(g.Average(m => m.Duree.TotalSeconds))), g.Sum(m => m.Morts).ToString() }, (Brush?)null)).Prepend((["Map", "Faites", "En moyenne", "Morts"], null)));
        pile.Children.Add(DeuxColonnes(Carte("Par jour", parJour), Carte("Vos maps les plus rapides", parMap)));
        bool butins = maps.Any(m => m.Butin > 0);
        pile.Children.Add(Carte("Les dernières maps", Table(butins ? [0, 80, 80, 110, 70, 100] : [0, 80, 80, 110, 70], maps.Reverse().Take(20).Select(m => (new[] { m.Nom, m.Niveau.ToString(), $"{m.Debut:HH:mm}", Duree(m.Duree), m.Morts.ToString(), E(m.Butin) }[..(butins ? 6 : 5)], m.Morts > 0 ? Ambre : null)).Prepend((new[] { "Map", "Niveau", "Heure", "Durée", "Morts", "Butin vu" }[..(butins ? 6 : 5)], null))),
            T("Butin vu : ce que la valeur de votre inventaire a gagné, chaque fois que vous l'ouvrez. Les rares ne sont pas comptés.", 14, Doux)));
        return pile;
    }

    private Dictionary<string, string> icones = [];
    private string objetMontre = "Weapon 1";

    // Les emplacements de l'inventaire du jeu, à la même place (mesurés sur une capture en 1440).
    private static readonly (string Place, double X, double Y, double L, double H)[] Emplacements =
    [
        ("Weapon 1 Swap", 6, 34, 64, 138), ("Weapon 1 Set 3", 6, 178, 64, 138), ("Weapon 1", 80, 34, 138, 282),
        ("Helmet", 356, 16, 144, 142), ("Body Armour", 356, 172, 144, 214), ("Belt", 356, 400, 144, 72),
        ("Amulet", 526, 154, 74, 72), ("Ring 1", 250, 240, 74, 74), ("Ring 2", 526, 240, 74, 74),
        ("Gloves", 180, 328, 144, 142), ("Boots", 526, 328, 144, 142),
        ("Weapon 2", 634, 34, 138, 282), ("Weapon 2 Swap", 782, 34, 64, 138), ("Weapon 2 Set 3", 782, 178, 64, 138),
        ("Flask 1", 214, 486, 74, 142), ("Charm 1", 318, 520, 70, 70), ("Charm 2", 392, 520, 70, 70), ("Charm 3", 466, 520, 70, 70), ("Flask 2", 562, 486, 74, 142),
    ];

    private UIElement PageEquipement()
    {
        var pile = new StackPanel { Children = { TitrePage("Équipement", "Comme dans le jeu : passez la souris sur une pièce pour la lire.") } };
        var fiche = new ContentControl { VerticalAlignment = VerticalAlignment.Top, Margin = new(18, 0, 0, 0) };
        void Montrer(string place)
        {
            if (pieces.FirstOrDefault(p => p.Place == place && p.Nom != "") is not { } p) return;
            objetMontre = place;
            fiche.Content = CarteObjet(p.Place, p.Nom, p.Rarete, p.Lignes, 360);
        }
        UIElement Case(string place, string? nom, string rarete, double l, double h, string? image)
        {
            Brush bord = nom is null ? BronzeSombre : rarete.ToUpperInvariant() switch { "UNIQUE" => Unique, "RARE" => Rare, "MAGIC" => Magique, _ => Bronze };
            var fond = new RadialGradientBrush(nom is null ? Color.FromRgb(20, 18, 15) : Color.FromRgb(46, 40, 32), Color.FromRgb(9, 8, 7));
            fond.Freeze();
            var g = new Grid { Width = l, Height = h, Background = fond };
            if (Icones.Image(image) is { } i) g.Children.Add(new Image { Source = i, Stretch = Stretch.Uniform, Margin = new(5) });
            else if (nom is not null) { var t = T(nom.Split(", ")[0], 12, bord); (t.TextAlignment, t.VerticalAlignment, t.Margin) = (TextAlignment.Center, VerticalAlignment.Center, new(3)); g.Children.Add(t); }
            var cadre = new Border { BorderBrush = bord, BorderThickness = new(nom is null ? 1 : 1.5), Opacity = nom is null ? 0.6 : 0.85 };
            g.Children.Add(cadre);
            if (nom is null) return g;
            g.Cursor = System.Windows.Input.Cursors.Hand;
            g.MouseEnter += (_, _) => { (cadre.BorderThickness, cadre.Opacity) = (new(3), 1); Montrer(place); };
            g.MouseLeave += (_, _) => (cadre.BorderThickness, cadre.Opacity) = (new(1.5), 0.85);
            return g;
        }
        var toile = new Canvas { Width = 852, Height = 640 };
        foreach (var (place, x, y, l, h) in Emplacements)
        {
            var p = pieces.FirstOrDefault(q => q.Place == place && q.Nom != "");
            var c = Case(place, p?.Nom, p?.Rarete ?? "", l, h, icones.GetValueOrDefault(place));
            Canvas.SetLeft(c, x);
            Canvas.SetTop(c, y);
            toile.Children.Add(c);
        }
        foreach (var (texte, x, y, l) in new[] { ("Set 1", 80.0, 10.0, 138.0), ("Set 1", 634, 10, 138), ("Set 2", 6, 10, 64), ("Set 2", 782, 10, 64), ("Set 3", 6, 318, 64), ("Set 3", 782, 318, 64) })
        {
            var t = Capitales(texte, 14, Doux);
            (t.Width, t.TextAlignment) = (l, TextAlignment.Center);
            Canvas.SetLeft(t, x);
            Canvas.SetTop(t, y);
            toile.Children.Add(t);
        }
        // Les joyaux de l'arbre, sous l'inventaire.
        var joyaux = new WrapPanel { Margin = new(6, 10, 0, 0) };
        foreach (var p in pieces.Where(p => p.Nom != "" && !Emplacements.Any(e => e.Place == p.Place)))
        {
            var c = (FrameworkElement)Case(p.Place, p.Nom, p.Rarete, 66, 66, icones.GetValueOrDefault(p.Nom.Split(", ")[0]));
            c.Margin = new(0, 0, 8, 8);
            joyaux.Children.Add(c);
        }
        var inventaire = new StackPanel { Children = { toile } };
        if (joyaux.Children.Count > 0) { inventaire.Children.Add(Capitales("Joyaux de l'arbre", 15, Or)); inventaire.Children.Add(joyaux); }
        var boite = Cadre(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = inventaire }, new(16, 12, 16, 12), FondCarte, Bronze, true);
        boite.VerticalAlignment = VerticalAlignment.Top;
        var deux = new Grid();
        deux.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star), MaxWidth = 890 });
        deux.ColumnDefinitions.Add(new() { Width = new(392) });
        Grid.SetColumn(fiche, 1);
        deux.Children.Add(boite);
        deux.Children.Add(fiche);
        pile.Children.Add(deux);
        Montrer(objetMontre);
        if (fiche.Content is null) Montrer("Weapon 1");
        return pile;
    }

    private int pistesPour = -1; // la lecture de l'arbre pour laquelle le hors-guide a été cherché
    private bool arbreLarge;
    private int jeuMontre; // page Arbre : le Weapon Set affiché, 0 pour tous

    private UIElement PageArbre()
    {
        var pile = new StackPanel();
        if (!arbre.Connu)
        {
            pile.Children.Add(TitrePage("Arbre des talents", "Où mettre vos prochains points."));
            pile.Children.Add(T(soucisArbre ?? "Lecture de l'arbre...", 16, Doux));
            if (soucisArbre is null && calculs.Pret && perso.Connu) _ = ChargerArbreAsync();
            return pile;
        }
        if (pistesPour != arbre.Lecture && !arbreEnCours && calculs.Pret) _ = ChargerArbreAsync();
        var plan = arbre.Suivi(reglages.GuideALaLettre);

        // En haut : à gauche ce qu'il faut faire tout de suite, à droite le build chargé.
        var build = new StackPanel { MinWidth = 300 };
        if (arbre.Guide is { } nomGuide)
        {
            build.Children.Add(Capitales("Build chargé", 13, Doux));
            build.Children.Add(Capitales(nomGuide, 18, OrVif));
            build.Children.Add(T($"{(arbre.Auteur is { } a ? $"par {a}, " : "")}{perso.Classe} niveau {perso.Niveau}", 13.5, Doux));
            foreach (var e in arbre.Jeux)
            {
                var d = new DockPanel { Margin = new(0, 3, 0, 0) };
                var v = T($"{e.Pris} / {e.Total}", 14, e.Pris == e.Total ? Vert : Ambre);
                DockPanel.SetDock(v, Dock.Right);
                d.Children.Add(v);
                d.Children.Add(Losange(10, CarteArbre.Teintes[e.Jeu]));
                d.Children.Add(T(e.Jeu == 0 ? "Arbre commun" : $"Weapon Set {e.Jeu}", 14));
                build.Children.Add(d);
            }
        }
        else build.Children.Add(T("Aucun build à suivre. Ajoutez-en un dans la page Builds : un fichier .build de Maxroll ou de Mobalytics.", 14, Ambre));
        var coin = Cadre(build, new(16, 8, 16, 12), FondCarte);
        (coin.Margin, coin.MaxWidth, coin.VerticalAlignment) = (new(20, 0, 0, 10), 420, VerticalAlignment.Top);
        var haut = new DockPanel();
        DockPanel.SetDock(coin, Dock.Right);
        haut.Children.Add(coin);
        var gauche = new StackPanel { Children = { TitrePage("Arbre des talents") } };
        if (plan is not null)
        {
            var maintenant = plan.Maintenant;
            var prochain = plan.PlusTard.FirstOrDefault();
            gauche.Children.Add(T(maintenant.Length > 0 ? $"À faire maintenant : {maintenant.Length} {(maintenant.Length > 1 ? "changements" : "changement")}." : "Rien à placer : tous vos points sont utilisés.", 18, maintenant.Length > 0 ? Vert : Texte));
            if (prochain is not null) gauche.Children.Add(T($"Au niveau {prochain.Niveau} : prenez {prochain.N.Nom.Trim()}.", 18, CarteArbre.Suite));
        }
        gauche.Children.Add(BoutonMaj(true));
        gauche.Children.Add(T(Calculs.Compte ? "Après avoir placé un point : changez de zone dans le jeu, puis cliquez." : "Après avoir placé des points : importez de nouveau votre personnage.", 13, Doux));
        gauche.Children.Add(Case("Afficher aussi les points sur l'arbre du jeu", "", reglages.Montre("talents"), v => Changer(reglages with { TalentsEnJeu = v })));
        haut.Children.Add(gauche);
        pile.Children.Add(haut);

        // Fenêtre large : la carte et la liste côte à côte.
        double largeur = Math.Max(defile.ViewportWidth, page.ActualWidth);
        bool cote = arbreLarge = largeur > 1240;
        double hauteCarte = cote ? Math.Max(520, defile.ViewportHeight - 240) : 480;
        var carte = new CarteArbre(arbre, hauteCarte, plan, jeuMontre);
        var cadre = Cadre(carte, new(5), B(0, 0, 0), Bronze, true);
        cadre.Margin = new(0, 0, 0, 6);
        var legende = new WrapPanel { Margin = new(4, 0, 0, 10) };
        foreach (var (c, t) in new[] { (CarteArbre.Ajout, "à prendre maintenant"), (CarteArbre.Suite, "plus tard"), (CarteArbre.Retrait, "à retirer"), (CarteArbre.Teintes[0], "déjà pris") })
        {
            legende.Children.Add(Losange(11, c));
            legende.Children.Add(new Border { Margin = new(0, 0, 12, 0), Child = T(t, 13.5, Doux) });
        }
        legende.Children.Add(T("Molette : zoom. Glisser : déplacer.", 13.5, Doux));
        var choix = new WrapPanel { Children = { Choix(["Tous", "Set 1", "Set 2", "Set 3"], jeuMontre == 0 ? "Tous" : $"Set {jeuMontre}", v => { jeuMontre = v == "Tous" ? 0 : v[^1] - '0'; Aller("Arbre"); }) } };
        if (arbre.ALaLettre is not null)
            choix.Children.Add(new Border { Margin = new(24, 0, 0, 0), Child = Choix(["Sans rien perdre", "Guide à la lettre"], reglages.GuideALaLettre ? "Guide à la lettre" : "Sans rien perdre", v => { Changer(reglages with { GuideALaLettre = v == "Guide à la lettre" }); Aller("Arbre"); }) });
        var coteCarte = new StackPanel { Children = { choix, cadre, legende } };
        var listes = new StackPanel();
        if (cote)
        {
            var deux = new Grid();
            deux.ColumnDefinitions.Add(new() { Width = new(1.35, GridUnitType.Star) });
            deux.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            var colonne = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = hauteCarte + 90, Margin = new(16, 6, 0, 0), Content = listes };
            Grid.SetColumn(colonne, 1);
            deux.Children.Add(coteCarte);
            deux.Children.Add(colonne);
            pile.Children.Add(deux);
        }
        else { pile.Children.Add(coteCarte); pile.Children.Add(listes); }

        UIElement Clic(UIElement s, int but)
        {
            var b = new Border { Padding = new(10, 5, 10, 6), BorderBrush = BronzeSombre, BorderThickness = new(0, 0, 0, 1), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, Child = s };
            b.MouseEnter += (_, _) => b.Background = B(255, 200, 110, 18);
            b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (_, _) => { defile.ScrollToTop(); carte.Montrer(but); };
            return b;
        }
        UIElement Gain(string t, bool bon) => new Border { Margin = new(0, 0, 16, 0), Child = T((bon ? "▲ " : "▼ ") + t, 14, bon ? Vert : Rouge) };
        WrapPanel Gains(IEnumerable<Changement> l) { var w = new WrapPanel { Margin = new(0, 2, 0, 0) }; foreach (var g in l) w.Children.Add(Gain(g.Texte, g.Bon)); return w; }

        UIElement Ligne(Geste g, int numero)
        {
            var c = g.Retirer ? CarteArbre.Retrait : g.Niveau == 0 ? CarteArbre.Ajout : CarteArbre.Suite;
            var rond = new Border { Width = 26, Height = 26, CornerRadius = new(13), Background = c, Margin = new(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = numero.ToString(), FontSize = 13, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var quand = T((g.Niveau > 0 ? $"niveau {g.Niveau}" : "") + (g.Jeu > 0 ? $"{(g.Niveau > 0 ? ", " : "")}Weapon Set {g.Jeu}" : ""), 14, g.Jeu > 0 ? CarteArbre.Teintes[g.Jeu] : Doux);
            var s = new StackPanel { Children = { Capitales($"{(g.Retirer ? "Retirer" : "Prendre")} {g.N.Nom.Trim()}{(g.Attribut is { } a ? $" ({a})" : "")}", 17, g.Retirer ? Rouge : g.N.Notable || g.N.Keystone ? OrVif : Texte) } };
            if (!g.Retirer) s.Children.Add(T(string.Join("   ", g.N.Lignes), 13, Bleu));
            if (g.Gains.Length > 0) s.Children.Add(Gains(g.Gains));
            var d = new DockPanel();
            DockPanel.SetDock(rond, Dock.Left);
            DockPanel.SetDock(quand, Dock.Right);
            d.Children.Add(rond);
            d.Children.Add(quand);
            d.Children.Add(s);
            return Clic(d, g.N.Id);
        }

        if (plan is not null)
        {
            var lignes = plan.Gestes.Select((g, i) => (G: g, Vue: Ligne(g, i + 1))).ToArray();
            UIElement[] De(Func<Geste, bool> q) => [.. lignes.Where(l => q(l.G)).Select(l => l.Vue)];
            var retraits = De(g => g.Retirer);
            var ajouts = De(g => !g.Retirer && g.Niveau == 0);
            var suite = De(g => g.Niveau > 0);
            if (plan.Gestes.Length == 0) listes.Children.Add(Carte("Votre arbre", [T("Il suit tout le guide.", 15, Vert)]));
            if (retraits.Length > 0) listes.Children.Add(Carte("1. À retirer d'abord", [T("Dans cet ordre : le jeu refuse de retirer un point dont d'autres dépendent.", 13, Doux), .. retraits]));
            if (ajouts.Length > 0) listes.Children.Add(Carte(retraits.Length > 0 ? "2. Puis à prendre" : "À prendre maintenant", [.. plan.Gestes.Any(g => !g.Retirer && g.Niveau == 0 && g.Jeu > 0) ? new UIElement[] { T("Point de Weapon Set : cliquez d'abord ce Set en haut à droite de l'arbre, dans le jeu.", 13, Doux) } : [], .. ajouts]));
            if (suite.Length > 0) listes.Children.Add(Carte("Aux prochains niveaux", [T("Un point par niveau. Gains en combat.", 13, Doux), .. suite]));
            var bilan = new List<UIElement>();
            if (plan.Bilan.Length > 0) { bilan.Add(T("Une fois tout fait, face à aujourd'hui :", 14, Doux)); bilan.Add(Gains(plan.Bilan)); }
            foreach (var n in plan.Notes) bilan.Add(Point(n, Texte));
            foreach (var e in arbre.Jeux.Where(e => e.Jeu > 0 && e.Libres - plan.Maintenant.Count(g => !g.Retirer && g.Jeu == e.Jeu) > 0))
                bilan.Add(Point($"Weapon Set {e.Jeu} : encore {e.Libres - plan.Maintenant.Count(g => !g.Retirer && g.Jeu == e.Jeu)} points gratuits. Le guide n'en dit rien : à vous de voir.", Doux));
            if (plan.Gestes.Any(g => !g.Retirer && g.Gains.Length == 0)) bilan.Add(Point("Une ligne sans gain : les formules ne comptent pas son effet, ou il ne sert que de passage.", Doux));
            if (bilan.Count > 0) listes.Children.Add(Carte("À savoir", [.. bilan]));
        }

        if (arbre.Quetes.Length > 0)
            pile.Children.Add(Carte("Récompenses de quête absentes", [T("Votre compte ne les montre pas sur ce personnage. À vérifier dans le jeu : ce sont des bonus gratuits et définitifs.", 13.5, Doux),
                .. arbre.Quetes.Select(q => (UIElement)Point($"{q.Nom} : {(q.Lignes.Length == 0 ? "bonus au choix" : string.Join(", ", q.Lignes))}", Ambre)),
                .. arbre.Quetes.Any(q => q.Nom.EndsWith("'s Boon")) ? new UIElement[] { T("Les « Boon » viennent des boss d'Expedition, par leur Logbook. Ils se ramassent, puis s'utilisent depuis l'inventaire.", 13.5, Doux) } : []]));

        if (arbre.Gemmes.Length > 0)
            pile.Children.Add(Carte("Gemmes : différences avec le guide", [T("Une différence n'est pas une erreur : le guide vise un équipement complet.", 13.5, Doux),
                .. arbre.Gemmes.Select(g => (UIElement)Point(g.Absente ? $"{g.Competence} : pas dans vos gemmes{(g.Manque.Length > 0 ? $" (guide : {string.Join(", ", g.Manque)})" : "")}"
                    : $"{g.Competence} : {string.Join(" ; ", new[] { g.Manque.Length > 0 ? "le guide met " + string.Join(", ", g.Manque) : "", g.EnPlus.Length > 0 ? "vous avez " + string.Join(", ", g.EnPlus) : "" }.Where(x => x != ""))}", g.Absente ? Ambre : Texte))]));

        pile.Children.Add(Carte("Hors guide : rentable à côté", arbre.Pistes.Length == 0 ? [T(arbreEnCours ? "Le moteur essaie les talents à portée..." : "Rien trouvé à moins de 5 points.", 15, Doux)]
            : [T("À 5 points ou moins, une fois le guide fini. Gains en combat, chemin compris.", 13.5, Doux), .. arbre.Pistes.Select(p =>
            {
                var s = new StackPanel { Children = { Capitales($"{p.Nom}   {(p.Points > 1 ? $"{p.Points} points" : "1 point")}{(p.Repris > 0 ? $", dont {p.Repris} repris d'un Weapon Set" : "")}", 17, OrVif), T(string.Join("   ", p.Lignes), 13, Bleu) } };
                var w = new WrapPanel();
                foreach (var (v, n) in new[] { (p.Dps, "DPS"), (p.Ehp, "Effective HP") }) if (Math.Abs(v) >= 0.05) w.Children.Add(Gain($"{n} {v:+0.0;−0.0} %", v > 0));
                s.Children.Add(w);
                return Clic(s, p.Id);
            })]));
        return pile;
    }

    private UIElement PageAtlas()
    {
        var pile = new StackPanel { Children = { TitrePage("Atlas", "Ouvrez un arbre d'Atlas dans le jeu : les numéros s'affichent dessus. Ici, choisissez ce que vous visez.") } };
        pile.Children.Add(Case("Afficher les points sur les arbres d'Atlas du jeu", "", reglages.Montre("atlas"), v => { if (v != reglages.Montre("atlas")) Changer(reglages.Basculer("atlas")); }));
        foreach (var a in Atlas.Donnees.Arbres)
        {
            var plans = Atlas.Donnees.Plans.Where(p => p.Arbre == a.Cle).ToArray();
            var plan = Atlas.Plan(a.Cle, reglages);
            var pris = Atlas.Pris(a.Cle);
            var vusIci = Atlas.Vus(a.Cle);
            bool connu = vusIci.Count > 0;
            var pas = Atlas.Pas(plan, pris);
            int cachesIci = connu ? Atlas.Inconnus(plan, pris, vusIci) : 0;
            var l = new List<UIElement>();
            if (plans.Length > 1) l.Add(Choix([.. plans.Select(p => p.Nom)], plan.Nom, v => { Changer(reglages with { PlansAtlas = new(reglages.PlansAtlas) { [a.Cle] = plans.First(p => p.Nom == v).Cle } }); moteur?.Relire(); Aller("Atlas"); }));
            l.Add(T(Atlas.Vu(a.Cle) ? $"{pris.Count} points pris, lus dans le jeu. Il en reste {plan.Ordre.Count(i => !pris.Contains(i))}.{(cachesIci > 0 ? $" {cachesIci} pas encore vus : faites défiler cet arbre une fois dans le jeu." : "")}" : "Pas encore vu dans le jeu : la liste part de zéro.", 13.5, Doux));
            var suite = pas;
            for (int i = 0; i < Math.Min(8, suite.Length); i++)
            {
                var p = suite[i];
                l.Add(new Border { Margin = new(0, 6, 0, 0), Child = Capitales($"{i + 1}. {p.But.Nom}{(p.Points > 1 ? $"   {p.Points} points" : "")}", 17, p.Boss ? Doux : i < 3 ? Vert : OrVif) });
                l.Add(T(p.But.Texte + (p.Boss ? " (après le boss)" : ""), 13.5));
                if (p.Choix is { } c) l.Add(T("Choisir : " + c, 13.5, Ambre));
            }
            if (suite.Length > 8) l.Add(T($"Puis {suite.Length - 8} autres : {string.Join(", ", suite.Skip(8).Select(p => p.But.Nom))}.", 13, Doux));
            pile.Children.Add(Carte(a.Nom, [.. l]));
        }
        pile.Children.Add(T(Atlas.Donnees.Source, 12.5, Doux));
        return pile;
    }

    private async Task ChargerArbreAsync()
    {
        if (arbreEnCours) return;
        arbreEnCours = true;
        soucisArbre = null;
        try
        {
            // Le personnage peut changer pendant la lecture : on relit alors.
            for (int essai = 0; essai < 3 && !arbre.Connu; essai++)
            {
                await Task.Run(() => arbre.LireAsync(perso.Base, perso.Niveau));
                await Task.Run(arbre.LireGemmesAsync);
                if (courante is "Arbre" or "Accueil") Aller(courante);
            }
            // Le hors-guide occupe le moteur une vingtaine de secondes : seulement si la page est ouverte.
            if (courante != "Arbre" || pistesPour == arbre.Lecture) return;
            pistesPour = arbre.Lecture;
            await Task.Run(arbre.ChercherPistesAsync);
        }
        catch (Exception e) when (Prevu(e)) { soucisArbre = e.Message; }
        finally { arbreEnCours = false; }
        if (courante == "Arbre") Aller("Arbre");
    }

    private WrapPanel ChampBudget()
    {
        var somme = Saisie(budget.ToString("0.##"), 70);
        somme.TextAlignment = TextAlignment.Right;
        somme.Margin = new(0, 6, 10, 6);
        somme.TextChanged += (_, _) => { if (decimal.TryParse(somme.Text.Replace('.', ','), System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), out var v) && v > 0) budget = v; };
        return new WrapPanel { Children = { somme, Choix(["divine", "chaos", "exalted"], devise, v => devise = v) } };
    }

    // Le budget en exalts ; null si les taux du jour ne sont pas encore là.
    private double? BudgetExalts()
    {
        double taux = devise == "exalted" ? 1 : prix?.Livre is { ExaltedPerDivine: > 0, ChaosPerDivine: > 0 } l ? (double)(devise == "divine" ? l.ExaltedPerDivine : l.ExaltedPerDivine / l.ChaosPerDivine) : 0;
        if (taux > 0) return (double)budget * taux;
        Dire("Les prix du jour ne sont pas encore chargés : attendez un instant, ou donnez le budget en exalted.");
        return null;
    }

    private Offre[] trouvailles = [];
    private readonly List<string> rienDeMieux = [], sansReponse = [];
    private CancellationTokenSource? investir;

    private UIElement PageInvestir()
    {
        var pile = new StackPanel { Children = { TitrePage("Où investir ?", "Tout votre équipement d'un coup : quelle pièce remplacer en premier pour votre budget.") } };
        TextBlock Mot(string t) { var x = Capitales(t, 15, Or); x.Margin = new(0, 8, 0, 0); return x; }
        pile.Children.Add(Carte("Votre budget",
            DeuxColonnes(new StackPanel { Children = { Mot("Au plus, par pièce"), ChampBudget() } }, new StackPanel { Children = { Mot("Priorité"), Choix(["Équilibre", "Dégâts", "Solidité"], priorite, v => priorite = v) } }),
            investir is null ? Bouton("Chercher sur tout l'équipement", () => _ = InvestirAsync()) : Bouton("Arrêter", () => investir?.Cancel()),
            T("Deux à trois minutes : le site de vente limite le nombre de recherches. Vous pouvez jouer pendant ce temps.", 13, Doux)));
        if (trouvailles.Length > 0) pile.Children.Add(Tableau(trouvailles, true));
        if (rienDeMieux.Count > 0) pile.Children.Add(Carte("Aucune annonce portable à ce budget", T(string.Join(", ", rienDeMieux), 15)));
        if (sansReponse.Count > 0) pile.Children.Add(Carte("Pas vérifié", T(string.Join(", ", sansReponse) + " : le site de vente n'a pas répondu. Relancez plus tard.", 15, Ambre)));
        return pile;
    }

    private async Task InvestirAsync()
    {
        if (investir is not null || achatsEnCours) { Dire("Une recherche est déjà en cours."); return; }
        if (!perso.Connu) { Dire("Votre personnage n'est pas encore lu."); return; }
        if (BudgetExalts() is not { } max) return;
        investir = new();
        achatsEnCours = true;
        (trouvailles, tri, ouverte) = ([], "", null);
        rienDeMieux.Clear();
        sansReponse.Clear();
        Aller("Investir");
        string prio = priorite;
        var portees = pieces;
        try
        {
            await Task.Run(() => achats.InvestirAsync(max, prio, portees, t => Dispatcher.BeginInvoke(() => Dire(t)), (ou, l) => Dispatcher.BeginInvoke(() =>
            {
                if (l is null) sansReponse.Add(ou);
                else if (l.Length == 0) rienDeMieux.Add(ou);
                else trouvailles = [.. trouvailles, .. l];
                if (courante == "Investir") Aller("Investir");
            }), investir.Token));
            await Dispatcher.InvokeAsync(() => { });
            Dire(investir.IsCancellationRequested ? "Recherche arrêtée." : trouvailles.Any(o => o.Note > 0) ? "Recherche finie." : "Recherche finie : rien ne bat votre équipement à ce budget.");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { achatsEnCours = false; investir = null; }
        if (courante == "Investir") Aller("Investir");
    }

    // Le site officiel sur cette seule annonce ; le voyage est le clic du joueur.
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
    private int auMoins { get => reglages.TabletteLignes; set => Changer(reglages with { TabletteLignes = value }); }
    private readonly Dictionary<string, HashSet<string>> lignesVoulues = [];
    private OffreTablette[]? tablettesVues;
    private string typeCherche = "";
    private readonly Tablettes tablettes;

    private HashSet<string> Voulues(string type) => lignesVoulues.TryGetValue(type, out var v) ? v : lignesVoulues[type] =
        // Vos derniers choix ; sinon les lignes recherchées, sauf les waystones, que le joueur a en trop.
        reglages.LignesTablettes.TryGetValue(type, out var gardees) ? [.. gardees] : [.. Tablettes.Lignes(type).Where(l => l.Bonne && !l.Texte.Contains("Waystones")).Select(l => l.Stat)];

    private void RemplirTablettes(StackPanel pile)
    {
        TextBlock Mot(string t) { var x = Capitales(t, 15, Or); x.Margin = new(0, 8, 0, 0); return x; }
        var voulues = Voulues(typeTablette);
        var propres = new WrapPanel();
        var communes = new WrapPanel();
        // Les recherchées et celles cochées ; les autres sur demande, la liste est longue.
        foreach (var l in Tablettes.Lignes(typeTablette).Where(l => toutesLignes || l.Bonne || voulues.Contains(l.Stat)))
        {
            var c = Case(l.Texte, "", voulues.Contains(l.Stat), v =>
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
            DeuxColonnes(new StackPanel { Children = { Mot("Budget au plus"), ChampBudget() } }, new StackPanel { Children = { Mot("Bonnes lignes au moins"), Choix(["1", "2", "3"], auMoins.ToString(), v => auMoins = int.Parse(v)) } }),
            Mot($"Lignes propres à {typeTablette}"), propres, Mot("Lignes communes à toutes"), communes,
            Case("Montrer toutes les lignes possibles", "Cochées d'office : celles que les joueurs recherchent.", toutesLignes, v => { toutesLignes = v; Aller("Achats"); }),
            BoutonsChercher(() => _ = ChercherTablettesAsync(), PageTablettes)));
        if (tablettesVues is not { } vues) return;
        if (vues.Length == 0) { pile.Children.Add(Carte("Résultat", T("Aucune tablette pleine avec ces lignes à ce prix. Montez le budget, ou baissez le nombre de bonnes lignes.", 16))); return; }
        var liste = new StackPanel { Children = { T($"{tablettes.Vues} annonces lues, {typeCherche}, toutes avec leurs 10 utilisations. En haut, le meilleur rapport entre bonnes lignes et prix.", 14) } };
        foreach (var o in vues)
        {
            var g = new Grid { Margin = new(8, 7, 4, 8) };
            foreach (var l in new[] { new GridLength(170), new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new() { Width = l });
            var nom = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(o.Prix, 18, OrVif, true), T(o.Nom, 13.5, o.Rarete == "MAGIC" ? Magique : Rare), T($"{o.Vendeur}, {o.Age}", 12, Doux) } };
            var mods = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 10, 0) };
            foreach (var (texte, bonne) in o.Lignes) mods.Children.Add(T((bonne ? "★ " : "    ") + texte, 13.5, bonne ? Vert : Doux));
            var aller = Bouton("Aller chez le vendeur", () => ChezVendeur(o.Adresse), true);
            (aller.VerticalAlignment, aller.Margin) = (VerticalAlignment.Center, new(0));
            Grid.SetColumn(mods, 1);
            Grid.SetColumn(aller, 2);
            foreach (var e in new UIElement[] { nom, mods, aller }) g.Children.Add(e);
            liste.Children.Add(new Border { BorderBrush = BronzeSombre, BorderThickness = new(0, 0, 0, 1), Child = g });
        }
        pile.Children.Add(Carte("Bonnes tablettes", liste));
        if (tablettes.Lien is { } lien) pile.Children.Add(Bouton("Ouvrir cette recherche sur le site", () => Ouvrir(lien)));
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

    private string? PageTablettes()
    {
        var lignes = Tablettes.Lignes(typeTablette).Where(l => Voulues(typeTablette).Contains(l.Stat)).ToArray();
        if (lignes.Length == 0) { Dire("Cochez au moins une ligne."); return null; }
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
        foreach (var c in CriteresWaystones(() => { }, false)) pile.Children.Add(c);
        pile.Children.Add(Carte("Votre budget, par waystone", ChampBudget(), BoutonsChercher(() => _ = ChercherWaystonesAsync(), PageWaystones)));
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
        if (lignes.Length == 0) { Dire("Cochez au moins une ligne."); return; }
        achatsEnCours = true;
        Aller("Achats");
        try
        {
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            int n = auMoins;
            tablettesVues = await Task.Run(() => tablettes.ChercherAsync(type, lignes, n, max, t => Dispatcher.BeginInvoke(() => Dire(t))));
            typeCherche = type;
            await Dispatcher.InvokeAsync(() => { });
            Dire("");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { achatsEnCours = false; if (courante == "Achats") Aller("Achats"); }
    }

    public async Task EssaiTablettesAsync(string type, int n, double max, Action<string> dit)
    {
        (enTablettes, typeTablette, typeCherche, auMoins) = (true, type, type, n);
        tablettesVues = await tablettes.ChercherAsync(type, [.. Tablettes.Lignes(type).Where(l => l.Bonne)], n, max, dit);
        foreach (var o in tablettesVues) dit($"{o.Prix} {o.Vendeur} note {o.Note:0.0} {string.Join(" | ", o.Lignes.Select(l => (l.Bonne ? "*" : "") + l.Texte))}");
        foreach (var o in tablettesVues.Take(4)) dit(o.Adresse);
    }

    private UIElement PageAchats()
    {
        var pile = new StackPanel { Children = { TitrePage("Achats", Calculs.Compte ? "Le Compagnon cherche les bonnes annonces. C'est toujours vous qui achetez." : "Dites ce que vous voulez et votre budget : le site officiel s'ouvre, déjà rempli. C'est toujours vous qui achetez."),
            Choix(["Équipement", "Tablettes", "Waystones"], enWaystones ? "Waystones" : enTablettes ? "Tablettes" : "Équipement", v => { Changer(reglages with { AchatsOnglet = v }); Aller("Achats"); }) } };
        if (enWaystones) RemplirWaystones(pile);
        else if (enTablettes) RemplirTablettes(pile);
        else
        {
            // Un personnage connu : l'outil peut calculer ce qu'il lui faut. Sinon, seulement les cases.
            if (perso.Connu) pile.Children.Add(Choix(["D'après mon personnage", "Recherche générale"], reglages.AchatsPerso ? "D'après mon personnage" : "Recherche générale", v => { Changer(reglages with { AchatsPerso = v[0] == 'D' }); Aller("Achats"); }));
            if (perso.Connu && reglages.AchatsPerso) RemplirPerso(pile); else RemplirStuff(pile);
        }
        return pile;
    }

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
        if (type.Proprietes.Length > 0) { contenu.Add(SousTitre("La pièce entière")); contenu.Add(chiffres); }
        contenu.AddRange([SousTitre("Ses lignes"), lignes,
            Case($"Montrer les {type.Lignes.Length} lignes possibles", "Sinon, seulement les plus recherchées.", toutesStuff, v => { toutesStuff = v; Lister(); }),
            SousTitre("Chercher une ligne (en anglais, comme dans le jeu)"), filtre,
            Bouton("Tout décocher", () => { Changer(reglages with { StuffLignes = new(reglages.StuffLignes) { [type.Nom] = [] } }); Aller("Achats"); }, true)]);
        pile.Children.Add(Carte($"Ce que vous voulez : {type.Nom}", [.. contenu]));
        string[] manques = ["Toutes", "Une peut manquer", "Deux peuvent manquer"];
        pile.Children.Add(Carte("Votre budget",
            DeuxColonnes(new StackPanel { Children = { SousTitre("Au plus"), ChampBudget() } }, new StackPanel { Children = { SousTitre("Lignes cochées exigées"), Choix(manques, manques[Math.Clamp(reglages.StuffManque, 0, 2)], v => Changer(reglages with { StuffManque = Array.IndexOf(manques, v) })) } }),
            Champ("Niveau demandé au plus (0 : peu importe)", reglages.StuffNiveau, v => Changer(reglages with { StuffNiveau = (int)Math.Clamp(v, 0, 100) })),
            BoutonsChercher(() => _ = ChercherStuffAsync(), PageStuff)));
        if (!perso.Connu && Calculs.Present) pile.Children.Add(Carte("Vous ne savez pas quoi cocher ?", T(Calculs.Compte ? "Votre personnage se charge : l'outil pourra calculer ce qu'il vous faut." : "Importez votre personnage dans la page Builds : l'outil calculera lui-même ce qu'il vous faut sur chaque pièce.", 15), Bouton("Ouvrir la page Builds", () => Aller("Builds"), true)));
        if (stuffVus is not { } vus || stuffCherche != type.Nom) return;
        if (vus.Length == 0) { pile.Children.Add(Carte("Résultat", T("Aucune annonce comme ça à ce prix. Baissez un minimum, laissez manquer une ligne, ou montez le budget.", 15, Doux))); return; }
        var liste = new StackPanel { Children = { T($"{stuff.Vues} annonces lues, la moins chère en haut. ★ : vos lignes.", 13.5, Doux) } };
        foreach (var o in vus)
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
        if (c.Count > 0) return c;
        Dire("Cochez au moins une ligne.");
        return null;
    }

    private string? PageStuff() => ChoixPrets() is { } c && BudgetExalts() is { } max && LigueSite() is { } l ? Stuff.Page(l, Stuff.Type(reglages.StuffPiece), c, reglages.StuffManque, reglages.StuffNiveau, max) : null;

    private async Task ChercherStuffAsync()
    {
        if (achatsEnCours) { Dire("Une recherche est déjà en cours."); return; }
        if (ChoixPrets() is not { } choix || BudgetExalts() is not { } max) return;
        var type = Stuff.Type(reglages.StuffPiece);
        (int manque, int niveau) = (reglages.StuffManque, reglages.StuffNiveau);
        achatsEnCours = true;
        Aller("Achats");
        try
        {
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            stuffVus = await Task.Run(() => stuff.ChercherAsync(type, choix, manque, niveau, max, t => Dispatcher.BeginInvoke(() => Dire(t))));
            stuffCherche = type.Nom;
            await Dispatcher.InvokeAsync(() => { });
            Dire("");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { achatsEnCours = false; if (courante == "Achats") Aller("Achats"); }
    }

    // ---- Équipement, d'après le personnage : une pièce, un budget, l'outil trouve le reste. ----

    private void RemplirPerso(StackPanel pile)
    {
        var actuelle = pieces.FirstOrDefault(p => p.Place == place);
        pile.Children.Add(Carte("Votre demande",
            SousTitre("Pièce à remplacer"), Choix([.. Achats.Places, .. pieces.Select(p => p.Place).Where(p => p.StartsWith("Weapon")).Except(Achats.Places)], place, v => { place = v; Aller("Achats"); }),
            T(actuelle is null ? "Place vide ou pas encore lue." : $"Vous portez : {actuelle.Nom}", 14, Doux),
            SousTitre("Budget au plus"), ChampBudget(),
            Calculs.Compte ? new StackPanel() : new StackPanel { Children = { SousTitre("Pièces à montrer"), Choix(["Correctes", "Bonnes", "Très bonnes"], reglages.QualiteAchat, v => Changer(reglages with { QualiteAchat = v })) } },
            Bouton(achatsEnCours ? "Calcul en cours..." : "Trouver ce qu'il me faut", () => _ = AcheterAsync()),
            T("Rien à cocher : l'outil essaie chaque ligne possible sur votre personnage, puis cherche les pièces qui ont les meilleures." + (Calculs.Compte ? "" : " Le site officiel s'ouvre avec la recherche déjà remplie, la moins chère en premier. Rien ne sort ? Montez le budget ou choisissez « Correctes »."), 13, Doux)));
        if (besoins is { } b && b.Place == place) pile.Children.Add(CarteBesoins(b));
        if (!Calculs.Compte || offres is null || placeCherchee != place) return;
        if (offres.Length == 0) { pile.Children.Add(Carte("Résultat", T($"Aucune annonce pour {placeCherchee} à ce prix. Montez le budget.", 16))); return; }
        pile.Children.Add(Tableau(offres, false));
        if (achats.Lien is { } lien) pile.Children.Add(Bouton("Ouvrir cette recherche sur le site", () => Ouvrir(lien)));
    }

    private FrameworkElement CarteBesoins(Besoins b)
    {
        var l = new StackPanel();
        foreach (var (nom, mini, actuelle, max) in b.Resistances)
            l.Children.Add(T($"▲ {nom} Resistance : au moins {mini:0} % sur cette pièce pour {(actuelle >= max ? "rester" : "arriver")} à {max:0} %. Vous êtes à {actuelle:0} %.", 15, Ambre));
        foreach (var m in b.Attributs) l.Children.Add(T($"✖ Sans cette pièce : {char.ToLower(m[0]) + m[1..]}. Gardez l'attribut ici ou sur une autre pièce.", 15, Rouge));
        if (b.Defense is { } d) l.Children.Add(T($"◆ Une base avec {d.Mini:0} {d.Nom} et plus : c'est ce qui vous protège le mieux ici.", 15, Vert));
        l.Children.Add(SousTitre("Les lignes qui vous rapportent le plus"));
        double haut = b.Lignes.Max(x => x.Gain);
        // Les variantes « % increased Armour... » disent la même chose : la meilleure suffit ici.
        static bool Defense(Besoin x) => x.Ligne.Texte.StartsWith("#% increased Armour") || x.Ligne.Texte.StartsWith("#% increased Evasion") || x.Ligne.Texte.StartsWith("#% increased Energy Shield");
        foreach (var x in b.Lignes.Where(x => !Defense(x) || ReferenceEquals(x, b.Lignes.First(Defense))).Take(9))
        {
            var barre = new Border { Height = 5, Width = Math.Max(4, 150 * x.Gain / haut), Background = Or, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            var g = new Grid { Margin = new(0, 4, 0, 0) };
            foreach (var w in new[] { new GridLength(330), new GridLength(165), new GridLength(1, GridUnitType.Star) }) g.ColumnDefinitions.Add(new() { Width = w });
            var effets = T(x.Effets, 13.5, Doux);
            Grid.SetColumn(barre, 1);
            Grid.SetColumn(effets, 2);
            foreach (var e in new UIElement[] { T(x.Ligne.Ecrire(x.Valeur), 15, Texte), barre, effets }) g.Children.Add(e);
            l.Children.Add(g);
        }
        l.Children.Add(T("Calculé sur votre personnage, avec une valeur courante de chaque ligne. Une ligne que le moteur ne sait pas chiffrer n'apparaît pas.", 12.5, Doux));
        return Carte($"Ce qu'il vous faut : {b.Place}", l);
    }

    // Sans compte : la recherche pondérée, ouverte sur le site.
    private string? PageBesoins(Besoins b) => BudgetExalts() is { } max && LigueSite() is { } l ? Site.Recherche(l, b.Requete(max, perso.Niveau + 5, true, null, reglages.QualiteAchat switch { "Correctes" => 0.5, "Très bonnes" => 0.95, _ => 0.75 })) : null;

    // Une ligne par annonce, une colonne par chiffre : l'écart en grand, le résultat en petit.
    // toutes : une annonce par pièce de l'équipement (page Investir).
    private FrameworkElement Tableau(Offre[] offres, bool toutes)
    {
        Personnage.Piece? Portee(Offre o) => pieces.FirstOrDefault(p => p.Place == o.Essai.Place);
        bool runes = offres.Any(o => o.AvecRunes is not null);
        Comparaison C(Offre o) => avecRunes && o.AvecRunes is { } r ? r : o.Essai;
        (double Avant, double Apres) Val(Offre o, string cle) => cle == "Rarity" ? (o.RarityActuelle, o.Rarity) : C(o).Valeurs.GetValueOrDefault(cle);
        (string Titre, string Cle, bool Pourcent)[] colonnes =
        [
            ("DPS", "TotalDPS", true), ("Effective HP", "TotalEHP", true), ("Life", "Life", false), ("Mana", "Mana", false), ("Armour", "Armour", false), ("Evasion", "Evasion", false), ("Physical Max Hit", "PhysicalMaximumHitTaken", true),
            ("Fire", "FireResistTotal", false), ("Cold", "ColdResistTotal", false), ("Light- ning", "LightningResistTotal", false), ("Chaos", "ChaosResistTotal", false), ("Item Rarity", "Rarity", false),
        ];
        double Ecart(Offre o, string cle) { var (a, b) = Val(o, cle); return b - a; }
        IEnumerable<Offre> liste = tri switch { "" => toutes ? offres.OrderByDescending(o => o.Note > 0 ? Achats.Avantage(o) : o.Note - 1000) : offres, "Prix" => offres.OrderBy(o => o.Exalts), _ => offres.OrderByDescending(o => Ecart(o, tri)) };
        var tout = new StackPanel();

        Grid Rang(UIElement premier, IEnumerable<UIElement> cases)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new());
            g.Children.Add(premier);
            int i = 1;
            foreach (var c in cases)
            {
                g.ColumnDefinitions.Add(new() { Width = new(56) });
                Grid.SetColumn(c, i++);
                g.Children.Add(c);
            }
            return g;
        }
        StackPanel Double(string haut, Brush c, string bas)
        {
            var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { T(haut, 14, c, true), T(bas, 12, Doux) } };
            foreach (TextBlock t in p.Children) (t.HorizontalAlignment, t.TextAlignment) = (HorizontalAlignment.Center, TextAlignment.Center);
            return p;
        }
        FrameworkElement Titre(string nom, string cle)
        {
            var t = T(nom, 13, tri == cle ? OrVif : Or, tri == cle);
            (t.TextAlignment, t.VerticalAlignment) = (cle is "" or "Prix" ? TextAlignment.Left : TextAlignment.Center, VerticalAlignment.Bottom);
            var b = new Border { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, Child = t, ToolTip = "Trier" };
            b.MouseLeftButtonUp += (_, _) => { tri = cle; Aller(courante); };
            return b;
        }

        // En-têtes : un clic trie.
        var tris = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Children = { Titre("Note", ""), T("   ·   ", 13, Doux), Titre("Prix", "Prix") } };
        var tete = Rang(tris, colonnes.Select(c => (UIElement)Titre(c.Titre, c.Cle)));
        tete.Margin = new(10, 0, 4, 6);
        tout.Children.Add(tete);

        // Première ligne : ce que vous avez aujourd'hui.
        var modele = offres[0];
        string Total(string cle, double v) => cle is "Rarity" || cle.EndsWith("ResistTotal") ? $"{v:0} %" : $"{v:#,0}";
        var vous = Rang(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Capitales(toutes ? "Vous aujourd'hui" : "Votre pièce", 15, Or), T(toutes ? "avec votre équipement" : Portee(modele)?.Nom ?? "place vide", 13, Texte) } },
            colonnes.Select(c => { var t = T(toutes && c.Cle == "Rarity" ? "" : Total(c.Cle, Val(modele, c.Cle).Avant), 13.5, Texte, true); t.HorizontalAlignment = HorizontalAlignment.Center; return (UIElement)t; }));
        tout.Children.Add(new Border { Background = B(214, 178, 106, 26), BorderBrush = Bronze, BorderThickness = new(0, 1, 0, 1), Padding = new(10, 7, 4, 7), Child = vous });

        var affaire = offres.MaxBy(Achats.Avantage) is { } m && Achats.Avantage(m) > 0 ? m : null;
        foreach (var o in liste)
        {
            double Pct(string cle) { var (x, y) = Val(o, cle); return x == 0 ? 0 : (y - x) / x * 100; }
            int Sens(double p) => p > 1 ? 1 : p < -1 ? -1 : 0;
            var (verdict, couleurVerdict) = o.Essai.Manques.Length > 0 ? ("Pas équipable : attributs", Rouge) : (Sens(Pct("TotalDPS")), Sens(Pct("TotalEHP"))) switch
            {
                (1, 1) => ("Mieux partout", Vert), (1, 0) => ("Plus de dégâts", Vert), (0, 1) => ("Plus solide", Vert), (1, -1) => ("Plus de dégâts, moins solide", Ambre), (-1, 1) => ("Plus solide, moins de dégâts", Ambre),
                (-1, 0) => ("Moins de dégâts", Rouge), (0, -1) => ("Moins solide", Rouge), (-1, -1) => ("Moins bon", Rouge), _ => ("Équivalent", Doux),
            };
            var nom = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 6, 0) };
            if (toutes) nom.Children.Add(Capitales(o.Essai.Place, 16, Or));
            nom.Children.Add(T(o.Nom.Split(", ")[0], 14.5, o.Rarete == "UNIQUE" ? Unique : Rare));
            nom.Children.Add(T(o.Prix, 15.5, OrVif, true));
            nom.Children.Add(T(verdict, 12.5, couleurVerdict));
            if (ReferenceEquals(o, affaire)) nom.Children.Add(T("★ Meilleur gain pour son prix", 12.5, OrVif));
            if (o.Perdus.Length > 0) nom.Children.Add(T("▼ Perd : " + string.Join(", ", o.Perdus), 12.5, Rouge));
            if (o.Niveau > perso.Niveau) nom.Children.Add(T($"Niveau {o.Niveau} demandé", 12, Rouge));
            var cases = colonnes.Select(c =>
            {
                var (avant, apres) = Val(o, c.Cle);
                double e = apres - avant, p = avant == 0 ? 0 : e / Math.Abs(avant) * 100;
                bool rien = c.Pourcent ? Math.Abs(p) < 0.05 : Math.Abs(e) < 0.5;
                // Une résistance qui reste au-dessus du maximum n'est pas une perte.
                bool sansGravite = c.Cle.EndsWith("ResistTotal") && e < 0 && apres >= perso.ResistMax(c.Cle.Replace("ResistTotal", ""));
                return (UIElement)Double(rien ? "=" : c.Pourcent ? $"{p:+0.0;−0.0} %" : $"{e:+#,0;−#,0}", rien || sansGravite ? Doux : e > 0 ? Vert : Rouge, Total(c.Cle, apres));
            });
            var rang = new Border { Background = Brushes.Transparent, BorderBrush = BronzeSombre, BorderThickness = new(0, 0, 0, 1), Padding = new(10, 6, 4, 7), Cursor = System.Windows.Input.Cursors.Hand, Child = Rang(nom, cases) };
            bool ouvert = ReferenceEquals(o, ouverte);
            if (ouvert) rang.Background = B(255, 200, 110, 26);
            rang.MouseEnter += (_, _) => rang.Background = B(255, 200, 110, 26);
            rang.MouseLeave += (_, _) => rang.Background = ouvert ? B(255, 200, 110, 26) : Brushes.Transparent;
            rang.MouseLeftButtonUp += (_, _) => { ouverte = ouvert ? null : o; Aller(courante); };
            tout.Children.Add(rang);
            if (ouvert) tout.Children.Add(Detail(o, Portee(o)));
        }

        string dit = toutes ? (offres.Any(o => o.Note > 0) ? "En haut, le meilleur gain pour son prix. Plus bas, les pièces où rien ne bat la vôtre : le compromis le plus proche." : "À ce budget, rien ne bat votre équipement. Voici le compromis le plus proche pour chaque pièce.")
                + " Remplacez une pièce à la fois, le gain des autres change ensuite un peu."
            : $"{achats.Essayees} annonces essayées, {offres.Length} affichées."
            + (offres.Any(o => o.Note > 0) ? "" : " Aucune ne bat votre pièce sur l'ensemble : regardez ce que vous acceptez de perdre.");
        var intro = new StackPanel { Margin = new(0, 0, 0, 8), Children = { T(dit, 14, Texte), T("En grand : le gain ou la perte. En petit : ce que vous auriez. Cliquez un titre pour trier, une annonce pour la voir à côté de la vôtre."
            + (offres.Any(o => o.Essai.Place == "Amulet") ? " Amulette comptée avec votre onction actuelle, à refaire." : ""), 13, Doux) } };
        if (runes) intro.Children.Add(Choix(["Avec mes runes", "Tel que vendu"], avecRunes ? "Avec mes runes" : "Tel que vendu", v => { avecRunes = v == "Avec mes runes"; Aller(courante); }));
        return Carte(toutes ? "Vos meilleurs achats" : $"Résultats : {placeCherchee}", intro, tout);
    }

    // L'annonce et la pièce portée côte à côte, avec de quoi la retrouver.
    private UIElement Detail(Offre o, Personnage.Piece? reference)
    {
        var w = new WrapPanel { Margin = new(6, 12, 0, 4) };
        w.Children.Add(CarteObjet($"annonce de {(o.Age == "" ? "date inconnue" : o.Age)}", o.Nom, o.Rarete, o.Lignes, 290));
        if (reference is not null) w.Children.Add(CarteObjet("votre pièce", reference.Nom, reference.Rarete, reference.Lignes, 290));
        var d = new StackPanel { Width = 230, Children = { T(o.Prix, 22, OrVif, true), T($"environ {o.Exalts:#,0} ex", 13, Doux), T($"Vendeur : {o.Vendeur}", 14.5) } };
        foreach (var m in o.Essai.Manques.Distinct()) d.Children.Add(T("✖ " + m, 14, Rouge));
        d.Children.Add(Bouton("Copier le vendeur", () => Copier(o.Vendeur, "Nom du vendeur copié."), true));
        if (o.Lien is { } lien) d.Children.Add(Bouton("Aller chez le vendeur", () => ChezVendeur(lien), true));
        w.Children.Add(d);
        return w;
    }

    private async Task AcheterAsync()
    {
        if (achatsEnCours) return;
        if (!perso.Connu) { Dire("Votre personnage n'est pas encore lu."); return; }
        if (BudgetExalts() is not { } max) return;
        achatsEnCours = true;
        (string ou, string prio) = (place, "Équilibre");
        Aller("Achats");
        try
        {
            var piece = pieces.FirstOrDefault(p => p.Place == ou);
            void Etat(string t) => Dispatcher.BeginInvoke(() => Dire(t));
            var b = await Task.Run(() => achats.BesoinsAsync(ou, piece, Etat));
            besoins = b;
            if (!Calculs.Compte)
            {
                await Dispatcher.InvokeAsync(() => { });
                Dire("");
                if (PageBesoins(b) is { } page) { Ouvrir(page); Dire("Ouvert dans votre navigateur : les moins chères parmi celles qui vous conviennent. Connectez-vous sur le site s'il le demande."); }
                return;
            }
            if (courante == "Achats") Aller("Achats");
            var r = await Task.Run(() => achats.ChercherAsync(ou, max, b, prio, piece, Etat));
            await Dispatcher.InvokeAsync(() => { });
            (offres, placeCherchee, tri, ouverte) = (r, ou, "", null);
            Dire("");
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        finally { achatsEnCours = false; if (courante == "Achats") Aller("Achats"); }
    }

    private UIElement PageComparer()
    {
        var pile = new StackPanel { Children = { TitrePage("Comparer un objet", "Dans le jeu : souris sur une pièce d'équipement, puis Ctrl+C. Le résultat s'affiche à côté. Ici, vous pouvez coller un objet.") } };
        var zone = Saisie("");
        (zone.AcceptsReturn, zone.Height, zone.FontSize, zone.VerticalScrollBarVisibility) = (true, 180, 13.5, ScrollBarVisibility.Auto);
        pile.Children.Add(Cadre(zone, new(5)));
        pile.Children.Add(Bouton("Comparer", async () =>
        {
            if (!Personnage.EstObjet(zone.Text)) { Dire("Ce texte n'est pas un objet copié du jeu : il doit commencer par « Item Class: »."); return; }
            try
            {
                Dire("Calcul...");
                if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
                string t = zone.Text;
                comparaison = await Task.Run(() => perso.ComparerAsync(t));
                Dire(comparaison is null ? "Ce genre d'objet ne s'équipe pas." : "");
                if (courante == "Comparer") Aller("Comparer");
            }
            catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
        }));
        if (comparaison is { } c)
        {
            var (titre, couleur, lignes) = ModuleComparer.Presenter(c);
            var carte = Carte(c.Objet, [Capitales(titre, 28, couleur), .. lignes.Select(l => (UIElement)T(l.Texte, 15, l.Couleur))]);
            carte.Margin = new(0, 14, 0, 0);
            pile.Children.Add(carte);
        }
        return pile;
    }

    // Conversion des monnaies, prix d'un objet par son nom, et un carnet.
    private string rayon = "Currency";

    // Toutes les catégories de poe.ninja, de la plus chère à la moins chère.
    private UIElement TousLesPrix(Poe2Pricer.Core.Market.PriceBook livre)
    {
        (string Nom, string[] Types)[] rayons =
        [
            ("Currency", ["Currency"]), ("Omens", ["Ritual"]), ("Lineage Supports", ["LineageSupportGems"]), ("Uncut Gems", ["UncutGems"]), ("Essences", ["Essences"]), ("Runes", ["Runes"]), ("Soul Cores", ["SoulCores"]), ("Idols", ["Idols"]),
            ("Fragments", ["Fragments"]), ("Abyss", ["Abyss"]), ("Breach", ["Breach"]), ("Delirium", ["Delirium"]), ("Expedition", ["Expedition"]), ("Verisium", ["Verisium"]), ("Forgemarks", ["Forgemarks"]), ("Tablettes", ["UniqueTablets", "PrecursorTablets"]),
            ("Uniques : armures", ["UniqueArmours"]), ("Uniques : armes", ["UniqueWeapons"]), ("Uniques : bijoux", ["UniqueAccessories", "UniqueJewels"]), ("Uniques : autres", ["UniqueFlasks", "UniqueCharms", "UniqueSanctumRelics"]),
        ];
        var liste = new StackPanel();
        void Remplir()
        {
            liste.Children.Clear();
            var types = rayons.First(r => r.Nom == rayon).Types;
            var l = livre.Names.Select(n => (Nom: n, Prix: livre.Find(n)!)).Where(x => types.Contains(x.Prix.Category)).OrderByDescending(x => x.Prix.Divine).ToArray();
            liste.Children.Add(T(l.Length == 0 ? "poe.ninja n'a pas encore de prix dans cette catégorie." : $"{l.Length} prix, du plus cher au moins cher. ▲▼ : variation sur 7 jours.", 13, Doux));
            foreach (var (nom, p) in l)
            {
                double t = livre.Tendances.TryGetValue(nom, out var x) ? x : livre.Uniques.Where(u => u.Nom == nom).OrderByDescending(u => u.Annonces).Select(u => u.Tendance).FirstOrDefault();
                var d = new DockPanel { Margin = new(0, 2, 12, 2) };
                var v = T(Conseil.Ecrire(p), 14.5, p.Divine >= 1 ? OrVif : p.Exalted >= 14 ? Vert : Texte);
                (v.Width, v.TextAlignment) = (110, TextAlignment.Right);
                var e = T(Math.Abs(t) < 3 ? "" : $"{(t > 0 ? "▲" : "▼")} {Math.Min(999, Math.Abs(t)):0} %", 13, t > 0 ? Vert : Rouge);
                (e.Width, e.TextAlignment) = (80, TextAlignment.Right);
                DockPanel.SetDock(e, Dock.Right);
                DockPanel.SetDock(v, Dock.Right);
                d.Children.Add(e);
                d.Children.Add(v);
                d.Children.Add(T(nom, 14.5));
                liste.Children.Add(d);
            }
        }
        Remplir();
        return Carte("Tous les prix", Choix([.. rayons.Select(r => r.Nom)], rayon, v => { rayon = v; Remplir(); }), new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 420, Content = liste });
    }

    private UIElement PageBourse()
    {
        var pile = new StackPanel { Children = { TitrePage("Bourse", "Taux et prix de poe.ninja.") } };
        if (prix?.Livre is { ExaltedPerDivine: > 0, ChaosPerDivine: > 0 } livre)
        {
            bourseRemplie = true;
            decimal ex = livre.ExaltedPerDivine, ch = livre.ChaosPerDivine;
            var resultat = T("", 22, OrVif, true);
            decimal quantite = 1;
            string de = "divine";
            void Convertir()
            {
                decimal enEx = quantite * (de == "divine" ? ex : de == "chaos" ? ex / ch : 1);
                resultat.Text = string.Join("  =  ", new[] { ("divine", enEx / ex), ("chaos", enEx * ch / ex), ("exalted", enEx) }.Where(x => x.Item1 != de).Select(x => $"{x.Item2:#,0.##} {x.Item1}"));
            }
            var saisie = Saisie("1", 90);
            saisie.Margin = new(0, 6, 10, 6);
            saisie.TextChanged += (_, _) => { if (decimal.TryParse(saisie.Text.Replace('.', ','), System.Globalization.CultureInfo.GetCultureInfo("fr-FR"), out var v)) { quantite = v; Convertir(); } };
            Convertir();
            var trouve = new StackPanel();
            var cherche = Saisie("", 320);
            cherche.HorizontalAlignment = HorizontalAlignment.Left;
            cherche.TextChanged += (_, _) =>
            {
                trouve.Children.Clear();
                if (cherche.Text.Trim().Length < 3) return;
                foreach (var n in livre.Names.Where(n => n.Contains(cherche.Text.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(n => n.Length).Take(8))
                    if (livre.Find(n) is { } p) trouve.Children.Add(T($"{n} : {Conseil.Ecrire(p)}", 15));
            };
            pile.Children.Add(DeuxColonnes(
                Carte("Convertir", new WrapPanel { Children = { saisie, Choix(["divine", "chaos", "exalted"], de, v => { de = v; Convertir(); }) } }, resultat),
                Carte("Prix d'un objet", T("Monnaie, Omen, essence, rune... en anglais, 3 lettres au moins.", 13.5, Doux), cherche, trouve)));
        }
        else pile.Children.Add(Carte("Taux", T("Les prix se chargent...", 15, Doux)));
        if (prix?.Livre is { } tarifs) pile.Children.Add(TousLesPrix(tarifs));
        if (prix?.Livre is { } cours && Fortune.Lire() is { Count: > 0 } coffre)
        {
            decimal total = coffre.Values.Sum(o => Fortune.Valeur(o, cours));
            string E(decimal div) => Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(div, cours.ExaltedPerDivine, null, "") { ChaosPerDivine = cours.ChaosPerDivine });
            var gros = coffre.Values.SelectMany(o => o.Tas).GroupBy(t => t.Nom).Select(g => (Nom: g.Key, Nombre: g.Sum(t => t.Nombre), Sur: g.All(t => t.Sur), Valeur: g.Sum(t => t.Nombre) * (cours.Find(g.Key)?.Divine ?? 0))).OrderByDescending(t => t.Valeur).ToArray();
            var gauche = new StackPanel { Children = { T(E(total), 30, OrVif, true), T($"{Fortune.Compte("Divine Orb")} divine, {Fortune.Compte("Chaos Orb")} chaos, {Fortune.Compte("Exalted Orb")} exalted", 15) } };
            foreach (var (nom, o) in coffre.OrderByDescending(x => Fortune.Valeur(x.Value, cours))) gauche.Children.Add(T($"{nom} : {E(Fortune.Valeur(o, cours))}, vu le {o.Vu:dd/MM à HH:mm}", 13.5, Doux));
            var droite = new StackPanel { Children = { Capitales("Ce qui vaut le plus", 15, Or) } };
            foreach (var t in gros.Take(8)) droite.Children.Add(T($"{t.Nombre} × {t.Nom} : {E(t.Valeur)}{(t.Sur ? "" : "  (nombre à revoir)")}", 14.5));
            pile.Children.Add(Carte("Votre fortune", DeuxColonnes(gauche, droite), T("Lue à l'écran quand vous ouvrez un onglet, spécial, normal ou grand. Rouvrez-le pour le mettre à jour. Les rares ne sont pas comptés, et une pile illisible compte pour un.", 13, Doux)));
        }
        else pile.Children.Add(Carte("Votre fortune", T("Ouvrez vos onglets du coffre dans le jeu, un par un : le Compagnon lit ce qu'il y a dedans et fait le total ici.", 14.5, Doux)));
        if (prix?.Livre is { } taux && Fortune.Bilan(taux) is { } b)
        {
            string E(decimal div) => (div < 0 ? "−" : "+") + Conseil.Ecrire(new Poe2Pricer.Core.Market.Price(Math.Abs(div), taux.ExaltedPerDivine, null, "") { ChaosPerDivine = taux.ChaosPerDivine });
            var l = new List<UIElement> { T(b.Lignes.Length == 0 ? "Pas encore de changement" : E(b.Gain), 26, b.Gain >= 0 ? Vert : Rouge, true) };
            foreach (var (nom, ecart, valeur) in b.Lignes.Take(8)) l.Add(T($"{ecart:+0;−0} {nom} : {E(valeur)}", 14.5, ecart > 0 ? Texte : Doux));
            l.Add(T("Rouvrez vos onglets en fin de session : l'écart se calcule tout seul. Un achat compte comme une dépense.", 13, Doux));
            pile.Children.Add(Carte("Bilan du jour", [.. l]));
        }
        var notes = Saisie(reglages.Notes);
        (notes.AcceptsReturn, notes.TextWrapping, notes.MinHeight) = (true, TextWrapping.Wrap, 180);
        notes.LostKeyboardFocus += (_, _) => { if (notes.Text != reglages.Notes) Changer(reglages with { Notes = notes.Text }); };
        pile.Children.Add(Carte("Carnet", T("Vos objectifs, objets à vendre, idées. Enregistré quand vous cliquez ailleurs.", 13.5, Doux), notes));
        return pile;
    }

    private readonly HashSet<string> signales = [];
    private Filtre.Cache[]? caches; // d'après les derniers prix

    // Après chaque lecture des prix : un objet caché devient cher, on le dit une fois.
    private void SurveillerFiltre()
    {
        if (prix?.Livre is not { } livre) return;
        caches = Filtre.Surveiller(livre, reglages.UniqueDes);
        if (courante == "Accueil") Aller(courante);
        if (moteur?.Jeu.Ouvert != true) return;
        var neufs = caches.Where(c => signales.Add(c.Nom)).ToArray();
        if (neufs.Length == 0) return;
        Journal.Noter("filtre : caché et cher : " + string.Join(", ", neufs.Select(c => $"{c.Nom} {Conseil.Ecrire(c.Prix)}")));
        icone?.ShowBalloonTip(6000, "Votre filtre cache un objet cher", string.Join("\n", neufs.Take(3).Select(c => $"{c.Nom} : {Conseil.Ecrire(c.Prix)}")), System.Windows.Forms.ToolTipIcon.Info);
    }

    private Filtre.Bilan? bilanFiltre;

    private UIElement PageFiltre()
    {
        var source = Filtre.Source();
        var pile = new StackPanel { Children = { TitrePage("Filtre de butin", "Votre filtre NeverSink, plus strict, avec les prix du jour par-dessus.") } };
        pile.Children.Add(Carte("Votre filtre",
            T(source is { } s ? $"Base trouvée : « {s.Nom} », niveau {Filtre.Niveaux[Math.Clamp(s.Niveau - 2, 0, 3)]}." : "Aucun filtre NeverSink trouvé. Créez-en un sur FilterBlade, choisissez-le une fois dans le jeu, puis revenez.", 15),
            Capitales("Sévérité", 15, Or), Choix(Filtre.Niveaux, Filtre.Niveaux[Math.Clamp(reglages.FiltreNiveau - 2, 0, 3)], v => Changer(reglages with { FiltreNiveau = Array.IndexOf(Filtre.Niveaux, v) + 2 })),
            T("Very Strict : conseillé pour enchaîner les T15. Uber Strict : cache aussi les uniques sans valeur et les runes Greater. Strict : plus d'objets, pour ramasser et recycler.", 13, Doux),
            Champ("Mettre en valeur à partir de, en exalts", reglages.UniqueDes, v => Changer(reglages with { UniqueDes = v })),
            Case("Refaire le filtre à chaque lancement du jeu", "Avec les prix du moment. Le jeu le reprend au lancement suivant, ou quand vous le rechargez.", reglages.FiltreAuto, v => Changer(reglages with { FiltreAuto = v })),
            Bouton("Créer le filtre", CreerFiltre)));
        if (prix?.Livre is { } cours)
        {
            var caches = Filtre.Surveiller(cours, reglages.UniqueDes);
            pile.Children.Add(Carte("Surveillance", source is null ? [T("Aucun filtre à surveiller.", 15, Doux)]
                : caches.Length == 0 ? [T($"Rien de caché ne vaut {reglages.UniqueDes:0} exalts ou plus aujourd'hui.", 15, Vert), T("Vérifié avec les prix du jour, à chaque ouverture du jeu.", 13, Doux)]
                : [T("Votre filtre cache ces objets, qui valent cher aujourd'hui :", 15, Ambre), .. caches.Take(15).Select(c => (UIElement)Point($"{c.Nom} : {Conseil.Ecrire(c.Prix)}", Ambre)), T("Sur FilterBlade, remettez-les visibles, puis rechargez le filtre dans le jeu.", 13, Doux)]));
        }
        if (bilanFiltre is { } b)
            pile.Children.Add(Carte("Filtre créé", T($"{b.Tops} objets à 1 divine ou plus : étoile rouge et son fort. {b.Bons} objets de {reglages.UniqueDes:0} exalts ou plus : fond orange. {b.Uniques} bases d'uniques qui peuvent valoir cher. {b.Cachees} règles cachent en plus ce qui ne vaut pas le détour.", 15)));
        if (File.Exists(Filtre.Fichier))
            pile.Children.Add(Carte("Dans le jeu", T($"Options, onglet Game, Item Filter : cliquez l'icône de rechargement, puis choisissez « {Filtre.Nom} ».", 15), T($"Fait le {File.GetLastWriteTime(Filtre.Fichier):dd/MM à HH:mm}. Vos autres filtres ne changent pas.", 13, Doux)));
        return pile;
    }

    private void CreerFiltre()
    {
        if (prix?.Livre is not { } livre) { Dire("Les prix du jour se chargent encore : réessayez dans un instant."); return; }
        try { bilanFiltre = Filtre.Creer(livre, reglages.FiltreNiveau, reglages.UniqueDes); Dire("Filtre créé."); }
        catch (Exception e) when (e is ErreurCalcul or IOException or UnauthorizedAccessException) { Dire(e.Message); }
        if (courante == "Filtre") Aller("Filtre");
    }

    private UIElement PageModules()
    {
        var pile = new StackPanel { Children = { TitrePage("Modules", "Ce que le Compagnon affiche par-dessus le jeu.") } };
        pile.Children.Add(Carte("Affichage en jeu", [.. Moteur.Creer(new Services(affichage, null!, () => reglages)).Select(m => (UIElement)Case(m.Nom, m.Aide, reglages.Actif(m.Cle), v => Changer(reglages.Avec(m.Cle, v)))), Case("Écrire aussi les prix sur les cases", "Inventaire et onglets normaux. Le même bouton est sous le coffre, dans le jeu.", reglages.PrixSurCases, v => Changer(reglages with { PrixSurCases = v })), Bouton("Relire l'écran (Ctrl+Alt+R)", () => moteur?.Relire()),
            T("Ctrl+Alt+S dans le jeu : copie l'écran avec les étiquettes du Compagnon. Collez ensuite avec Ctrl+V.", 13.5, Doux)]));
        pile.Children.Add(Carte("Seuils, en exalts",
            Champ("Objet à vendre à partir de", reglages.UniqueDes, v => Changer(reglages with { UniqueDes = v })),
            Champ("Rituel : prendre à partir de", reglages.PrendreDes, v => Changer(reglages with { PrendreDes = v })),
            Champ("Rituel : si Tribute en trop, à partir de", reglages.AVoirDes, v => Changer(reglages with { AVoirDes = v }))));
        return pile;
    }

    private UIElement PageReglages()
    {
        var pile = new StackPanel { Children = { TitrePage("Réglages") } };
        pile.Children.Add(Carte("Lancement",
            Bouton("Copier la ligne pour Steam", () => Copier(Steam.Ligne, "Ligne copiée. Steam : clic droit sur le jeu, Propriétés, Options de lancement, coller.")),
            Case("Ouvrir la fenêtre au lancement du jeu", "Sans prendre la main au jeu. Elle se rouvre là où vous l'aviez laissée.", reglages.FenetreAuLancement, v => Changer(reglages with { FenetreAuLancement = v })),
            Case("Fermer le Compagnon avec le jeu", Calculs.Present ? "Le moteur de calcul se ferme aussi." : "", reglages.FermerAvecJeu, v => Changer(reglages with { FermerAvecJeu = v })),
            Case("Démarrer avec Windows", "Inutile si vous passez par Steam.", Demarrage.Actif, v => { try { Demarrage.Actif = v; } catch (Exception e) when (e is UnauthorizedAccessException or IOException) { Dire("Windows refuse : " + e.Message); } })));
        if (Calculs.Compte) pile.Children.Add(Carte("Personnage",
            Case("Mettre à jour au lancement du jeu", "Reprend l'équipement et l'arbre du jeu, puis enregistre le build.", reglages.ImportAuto, v => Changer(reglages with { ImportAuto = v })),
            Bouton("Se connecter à Path of Exile", () => _ = ConnecterAsync()),
            T("À faire seulement si le Compagnon dit que la connexion est perdue.", 13, Doux)));
        pile.Children.Add(T("Le Compagnon regarde l'écran et lit l'objet que vous copiez, sans toucher au jeu. Outil de joueur, sans lien avec Grinding Gear Games, qui n'approuve aucun outil externe." + (Calculs.Present ? " Formules de calcul : Path of Building Community, licence MIT." : ""), 13, Doux));
        return pile;
    }

    // ---- Outils ----

    public void Aller(string nom)
    {
        bool change = courante != nom;
        if (change) defile.ScrollToTop();
        courante = nom;
        page.Content = pages[nom]();
        // Un fondu très court, seulement en changeant de page : une mise à jour ne doit pas clignoter.
        if (change && IsVisible) page.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(130)));
        foreach (var b in menu.Children.OfType<Border>().Where(b => b.Tag is not null))
        {
            bool ici = (string)b.Tag == nom;
            b.Background = ici ? Choisi : Brushes.Transparent;
            var s = (StackPanel)b.Child;
            s.Children[0].Visibility = ici ? Visibility.Visible : Visibility.Hidden;
            ((TextBlock)s.Children[1]).Foreground = ici ? OrVif : Texte;
        }
    }

    public void Montrer() { ShowActivated = true; Placer(); Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }

    // Au lancement du jeu : visible, mais sans prendre la main au jeu.
    public void MontrerSansGener() { ShowActivated = false; WindowState = WindowState.Normal; Placer(); Show(); }

    private bool placee;

    // Où elle était la dernière fois ; sinon sur le second écran, le jeu étant sur le principal.
    private void Placer()
    {
        if (placee) return;
        placee = true;
        var bureau = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (reglages.Fenetre is [var x, var y, var l, var h] && l >= MinWidth && h >= MinHeight && bureau.Contains(new Point(x + l / 2, y + 20)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top, Width, Height) = (x, y, l, h);
        }
        else if (System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => !s.Primary)?.WorkingArea is { } autre)
        {
            double echelle = System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Width / SystemParameters.PrimaryScreenWidth;
            WindowStartupLocation = WindowStartupLocation.Manual;
            (Left, Top) = (autre.X / echelle + Math.Max(0, (autre.Width / echelle - Width) / 2), autre.Y / echelle + Math.Max(0, (autre.Height / echelle - Height) / 2));
        }
    }

    private void RetenirPlace()
    {
        if (placee && RestoreBounds is { IsEmpty: false } b && b.Width >= MinWidth) Changer(reglages with { Fenetre = [b.X, b.Y, b.Width, b.Height] });
    }
    private void Quitter() { quitter = true; Close(); }
    private void Dire(string? t) => message.Text = t ?? "";
    private void Changer(Reglages r) { reglages = r; r.Ecrire(); }

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (icone is not null) RetenirPlace();
        if (icone is null) return;
        e.Cancel = true;
        Hide();
        if (!quitter) return;
        moteur?.Dispose();
        prix?.Dispose();
        icone.Dispose();
        affichage.Close();
        await Task.WhenAny(calculs.FermerAsync(), Task.Delay(5000));
        Application.Current?.Shutdown();
    }

    // Pour les essais, sans jeu ni affichage.
    public async Task EssaiAsync(string? objet)
    {
        await perso.LireAsync();
        pieces = await perso.EquipementAsync();
        icones = await Icones.LireAsync(perso.Nom);
        if (objet is not null) comparaison = await perso.ComparerAsync(objet);
    }

    public async Task<string> EssaiImportAsync(string texte, string nom)
    {
        var p = await Compagnon.Import.PersonnageAsync(texte, nom);
        if (!await calculs.OuvrirAsync()) throw new ErreurCalcul(calculs.Etat);
        await calculs.AppelerAsync("build_open", new() { ["path"] = p.Fichier, ["discard_unsaved"] = true });
        await perso.TrouverPrincipaleAsync();
        await perso.LireAsync();
        competences = await perso.CompetencesAsync();
        pieces = await perso.EquipementAsync();
        arbre.Oublier();
        return $"{perso.Nom} : {perso.Base} {perso.Classe} {perso.Niveau}, {perso.Competence}, DPS {perso.V("TotalDPS"):0}, Life {perso.V("Life"):0}, EHP {perso.V("TotalEHP"):0}, {pieces.Length} pièces, au repos {perso.AuRepos:0}";
    }

    public void EssaiGuide(string f) { arbre.Choisi = f; arbre.Oublier(); }
    public string EssaiPlan() => $"arbre {arbre.Pris.Count} pris, guide {arbre.Guide ?? "aucun"}, à faire {arbre.Suivi(false)?.Maintenant.Length}, plus tard {arbre.Suivi(false)?.PlusTard.Length}, pistes {arbre.Pistes.Length}";
    public Task EssaiFermerAsync() => calculs.FermerAsync();

    public string[] EssaiPagesSite() { (budget, devise) = (2, "chaos"); return [PageWaystones() ?? "", PageTablettes() ?? "", PageStuff() ?? ""]; }
    public void EssaiOnglet(string onglet, bool perso) => Changer(reglages with { AchatsOnglet = onglet, AchatsPerso = perso });

    public void EssaiPrix()
    {
        prix = new Prix(() => reglages, () => true, _ => { });
        _ = Task.Run(prix.BoucleAsync);
        for (int i = 0; i < 240 && prix.Livre is null; i++) Thread.Sleep(250);
    }

    public async Task EssaiArbreAsync() { await arbre.LireAsync(perso.Base, perso.Niveau); await arbre.LireGemmesAsync(); await arbre.ChercherPistesAsync(); }
    public async Task EssaiInvestirAsync(double max, Action<string> dit)
    {
        await achats.InvestirAsync(max, "Équilibre", pieces, dit, (ou, l) => { dit($"-> {ou} : {l?.Length.ToString() ?? "sans réponse"} {string.Join(" / ", (l ?? []).Select(o => $"{o.Nom} {o.Prix} note {o.Note:0.0}"))}"); if (l is null) sansReponse.Add(ou); else if (l.Length == 0) rienDeMieux.Add(ou); else trouvailles = [.. trouvailles, .. l]; }, default);
    }

    public async Task EssaiAchatsAsync(string ou, double max, Action<string> dit)
    {
        Changer(reglages with { AchatsOnglet = "Équipement", AchatsPerso = true, PlaceAchat = ou });
        placeCherchee = ou;
        var piece = pieces.FirstOrDefault(p => p.Place == ou);
        besoins = await achats.BesoinsAsync(ou, piece, dit);
        foreach (var r in besoins.Resistances) dit($"garder {r.Nom} {r.Mini} (actuelle {r.Actuelle}, max {r.Max})");
        foreach (var a in besoins.Attributs) dit("attribut : " + a);
        dit($"défense : {besoins.Defense}");
        foreach (var x in besoins.Lignes) dit($"{x.Ligne.Ecrire(x.Valeur)} : gain {x.Gain:0.0}, poids {x.Poids} : {x.Effets}");
        dit(Site.Recherche("Conquerors of Wraeclast", besoins.Requete(max, perso.Niveau + 5, true, null, 0.75)));
        if (!Calculs.Compte) return;
        offres = await achats.ChercherAsync(ou, max, besoins, "Équilibre", piece, dit);
        ouverte = offres.ElementAtOrDefault(1);
        foreach (var o in offres) dit($"{o.Prix} {o.Vendeur} {o.Nom} note {o.Note:0.0} manques {o.Essai.Manques.Length}");
    }

    // Recherche générale sur des annonces enregistrées : COMPAGNON_ANNONCES.
    public async Task EssaiStuffAsync(string piece, double max, Action<string> dit, bool chercher = true)
    {
        var type = Stuff.Type(piece);
        Changer(reglages with { AchatsOnglet = "Équipement", AchatsPerso = false, StuffPiece = type.Nom, StuffLignes = new(reglages.StuffLignes) { [type.Nom] = type.Lignes.Where(l => l.Courante).Take(3).ToDictionary(l => l.Stat, l => l.Bonne) } });
        dit(Stuff.Page("Conquerors of Wraeclast", type, ChoixStuff(type.Nom), 1, 0, max));
        if (!Calculs.Compte || !chercher) return;
        stuffVus = await stuff.ChercherAsync(type, ChoixStuff(type.Nom), 0, 0, max, dit);
        stuffCherche = type.Nom;
        dit($"{stuff.Vues} annonces, {stuffVus.Length} gardées");
        foreach (var o in stuffVus.Take(12)) dit($"{o.Prix} = {o.Exalts} ex | {o.Vendeur} | {o.Nom}, {o.Base} | {o.Chiffres} | {string.Join(" ; ", o.Lignes.Select(l => (l.Voulue ? "*" : "") + l.Texte))}");
        if (stuffVus.Length > 0) dit(stuffVus[0].Adresse);
    }

    private Border Onglet(string nom)
    {
        var losange = Losange(9, OrVif);
        losange.Visibility = Visibility.Hidden;
        var b = new Border { Tag = nom, Padding = new(12, 4, 12, 6), Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { losange, Capitales(nom, 18, Texte) } } };
        b.MouseLeftButtonUp += (_, _) => { Dire(""); Aller(nom); };
        b.MouseEnter += (_, _) => { if (courante != nom) b.Background = B(255, 200, 110, 18); };
        b.MouseLeave += (_, _) => { if (courante != nom) b.Background = Brushes.Transparent; };
        return b;
    }

    private static readonly Brush Choisi = CreerChoisi();
    private static Brush CreerChoisi() { var d = new LinearGradientBrush(Color.FromArgb(120, 176, 120, 50), Color.FromArgb(0, 176, 120, 50), 0); d.Freeze(); return d; }

    private static UIElement Point(string t, Brush c)
    {
        var l = Losange(8, c);
        DockPanel.SetDock(l, Dock.Left);
        return new DockPanel { Margin = new(0, 2, 0, 2), Children = { l, T(t, 15.5, c) } };
    }

    private static Grid Colonnes(params FrameworkElement[] e)
    {
        var g = new Grid();
        for (int i = 0; i < e.Length; i++)
        {
            g.ColumnDefinitions.Add(new());
            Grid.SetColumn(e[i], i);
            g.Children.Add(e[i]);
        }
        return g;
    }

    private static Grid DeuxColonnes(FrameworkElement a, FrameworkElement b)
    {
        a.Margin = new(0, a.Margin.Top, 7, a.Margin.Bottom);
        b.Margin = new(7, b.Margin.Top, 0, b.Margin.Bottom);
        return Colonnes(a, b);
    }

    private static WrapPanel Tuiles(params (string Nom, string Valeur, Brush? Couleur, string? Detail)[] t)
    {
        var w = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (nom, valeur, c, detail) in t)
        {
            var pile = new StackPanel { Width = t.Length > 4 ? 80 : 100, Margin = new(0, 3, 0, 3), Children = { T(valeur, 21, c ?? Texte, true), T(nom, 13, Doux) } };
            if (detail is not null) pile.Children.Add(T(detail, 12.5, Texte));
            foreach (TextBlock x in pile.Children) (x.HorizontalAlignment, x.TextAlignment) = (HorizontalAlignment.Center, TextAlignment.Center);
            w.Children.Add(pile);
        }
        return w;
    }

    private void Copier(string t, string dit)
    {
        try { Clipboard.SetText(t); Dire(dit); }
        catch (ExternalException) { Dire("Copie impossible, réessayez."); }
    }

    private void Ouvrir(string adresse)
    {
        try { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(adresse) { UseShellExecute = true })) { } }
        catch (System.ComponentModel.Win32Exception e) { Dire("Le navigateur ne s'ouvre pas : " + e.Message); }
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint h);
}
