using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenCvSharp;
using Poe2Pricer.Core;
using Compagnon.Modules;

namespace Compagnon;

public static class Program
{
    // Après une mise à jour : « --relancer » demande au Compagnon ouvert de se fermer proprement, puis
    // de se rouvrir. Les essais ont leur propre signal.
    public static readonly string Relance = @"Local\CompagnonRelance" + Environment.GetEnvironmentVariable("COMPAGNON_ESSAI");

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--moteur", var pere, .. var ou]) return MoteurLua.Tourner(int.Parse(pere), ou.FirstOrDefault());
        if (Environment.GetEnvironmentVariable("COMPAGNON_MOTEUR") is { Length: > 0 } autre) Calculs.Racine = autre;
        if (args is ["--test-vente", var bilanVente, .. var reponses]) return EssaiVente(bilanVente, reponses);
        if (args is ["--test-talents", var bilanTalents, .. var vues]) return EssaiTalents(bilanTalents, vues);
        if (args is ["--test-modules", var bilanModules, .. var ecrans]) return EssaiModules(bilanModules, ecrans);
        if (args is ["--test-reroll", var bilanReroll, .. var suite]) return EssaiReroll(bilanReroll, suite);
        if (args is ["--test-grilles", var bilanGrilles, .. var coffres]) return EssaiGrilles(bilanGrilles, coffres);
        if (args is ["--test-suivi", var bilanSuivi, var toile]) return EssaiSuivi(bilanSuivi, toile);
        if (args is ["--test-atlas", var bilanAtlas, .. var arbres]) return EssaiAtlas(bilanAtlas, arbres);
        if (args is ["--test-filtre", var ici]) return EssaiFiltre(ici);
        if (args is ["--test-achats", var bilanAchats, var piece, var max, .. var voulu]) return EssaiAchats(bilanAchats, piece, double.Parse(max), voulu);
        if (args is ["--relancer"]) return EventWaitHandle.TryOpenExisting(Relance, out var signal) && signal.Set() ? 0 : 1;
        if (args is ["--steam", .. var commande]) return Steam.Lancer(commande);
        if (args is ["--test-recherche", var rechercheOu]) return EssaiRecherche(rechercheOu);
        if (args is ["--test-import", var importOu, .. var codes]) return EssaiImport(importOu, codes);
        if (args is ["--test-pages", var pagesOu]) return EssaiPages(pagesOu);
        if (args is ["--test-moteur", var bilan]) return EssaiMoteur(bilan);
        if (args is ["--test-calculs", var racine, .. var objets]) return EssaiCalculs(racine, objets);
        if (args is ["--test", var sortie, .. var images]) return Essai(sortie, images);
        // Même verrou que RitualHelper, que ce programme remplace : jamais les deux à la fois.
        using var seul = new Mutex(true, @"Local\RitualHelper", out bool premier);
        if (!premier && Environment.GetEnvironmentVariable("COMPAGNON_ESSAI") is null)
        {
            if (!args.Contains("--discret"))
                MessageBox.Show("Le Compagnon (ou l'ancien RitualHelper) est déjà ouvert. Regardez près de l'horloge.", "PoE2 Compagnon");
            return 0;
        }
        // Le jeu passe toujours avant : priorité plus basse, et peu de fils pour l'analyse d'image.
        using (var moi = System.Diagnostics.Process.GetCurrentProcess()) moi.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
        Cv2.SetNumThreads(2);
        Fenetre? fenetre = null;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { Journal.Noter("erreur : " + e.Exception); e.Handled = true; };
        app.Startup += (_, _) =>
        {
            fenetre = new Fenetre();
            fenetre.Demarrer();
            if (!args.Contains("--discret")) fenetre.Montrer();
            else if (args.Contains("--montrer") || Reglages.Lire().FenetreAuLancement && !args.Contains("--rangee")) fenetre.MontrerSansGener();
        };
        void Marquer(bool ouvert) { try { if (ouvert) File.WriteAllText(Steam.Temoin, DateTime.Now.ToString()); else File.Delete(Steam.Temoin); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        Marquer(true);
        app.SessionEnding += (_, _) => Marquer(false);
        int code = app.Run();
        Marquer(false);
        if (fenetre?.Rouvrir is { } maniere)
        {
            // Le verrou est rendu d'abord, sinon le nouveau croirait l'ancien encore ouvert.
            if (premier) seul.ReleaseMutex();
            seul.Dispose();
            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "PoE2 Compagnon.exe"), maniere) { UseShellExecute = false })) { }
        }
        return code;
    }

    // Lit des images au lieu du jeu, sans rien afficher à l'écran. Une image : le Rituel et les
    // uniques vus dessus, écrits dans sortie.txt et dessinés dans sortie-N.png.
    private static int Essai(string sortie, string[] images)
    {
        var rapport = new List<string>();
        var livre = Task.Run(async () =>
        {
            using var ninja = new Poe2Pricer.Core.Market.NinjaClient();
            return await ninja.PricesAsync(Poe2Pricer.Core.Market.NinjaClient.DefaultLeague(await ninja.LeaguesAsync()));
        }).GetAwaiter().GetResult();
        rapport.Add($"{livre.Count} prix, {livre.Uniques.Count} variantes d'uniques");
        var services = new Services(null!, null!, () => new Reglages(), new Personnage(new Calculs()));
        ModuleInfobulle[] surInfobulle = [new ModuleUniques(services), new ModuleMonnaies(services), new ModuleBases(services), new ModuleWaystones(services), new ModuleTablettes(services)];
        var coffre = new ModuleCoffre(services);
        using var lecture = new Pipeline(Path.Combine(Services.Donnees, "catalog"), Services.Images);
        for (int i = 0; i < images.Length; i++)
        {
            using var brut = Images.Lire(images[i]);
            using var vue = GameCapture.Stored(brut);
            var dessin = new Dessin { Echelle = vue.Scale };
            rapport.Add("== " + Path.GetFileName(images[i]));
            var chrono = System.Diagnostics.Stopwatch.StartNew();
            var bulles = Task.Run(() => services.Infobulles.RegarderAsync(vue)).GetAwaiter().GetResult();
            long premier = chrono.ElapsedMilliseconds;
            Task.Run(() => services.Infobulles.RegarderAsync(vue)).GetAwaiter().GetResult();
            foreach (double seuil in new[] { 0.75, 0.5 })
                using (var o = new OccluderDetector(Services.Images) { CapThreshold = seuil }) rapport.Add($"barres à {seuil} : {string.Join(" | ", o.Marges(vue.Image, vue.Popup))}");
            rapport.Add($"Market : {services.Infobulles.DansMarket(vue.Image)} ({services.Infobulles.ScoreMarket:0.00})");
            rapport.Add($"infobulles : {bulles.Length} ({premier} ms, puis {services.Infobulles.Cout} ms)");
            foreach (var b in bulles)
            {
                rapport.Add($"  {b.Genre} [{string.Join(" / ", b.Titre)}]");
                foreach (var m in surInfobulle)
                {
                    chrono.Restart();
                    int avant = m.Journalier.Count;
                    if (Task.Run(() => m.EssaiAsync(b, livre)).GetAwaiter().GetResult() is { } d) dessin.Calques[$"{m.Cle}{b.Numero}"] = d;
                    foreach (var l in m.Journalier.Skip(avant)) rapport.Add($"  {m.Cle} ({chrono.ElapsedMilliseconds} ms) -> {l}");
                }
            }
            chrono.Restart();
            var (genre, prix) = coffre.Lire(vue, livre);
            rapport.Add($"coffre : {(genre == "" ? "non" : genre + ", " + prix.Length + " prix")} ({chrono.ElapsedMilliseconds} ms)");
            var tas = coffre.Compter(vue, livre);
            if (tas.Length > 0) rapport.Add("quantités : " + string.Join(", ", tas.Where(t => t.Nombre != 0).Select(t => $"{t.Nombre?.ToString() ?? "?"} {t.Nom}")));
            if (prix.Length > 0) dessin.Calques["coffre"] = dc => ModuleCoffre.Peindre(dc, prix);
            var contexte = new LookContext(_ => { });
            var rituel = Task.Run(async () => await new FavoursGameWindow(lecture).LookAsync(vue, contexte) is { } o ? await o.LabelAsync(vue, contexte) : null).GetAwaiter().GetResult();
            if (rituel is not null)
            {
                var lignes = Conseil.Pour(rituel.Items, livre, new Reglages(), id => lecture.Recognizer.Catalog.Items.FirstOrDefault(i => i.Id == id)?.NameEn);
                rapport.Add($"Rituel : {lignes.Length} objets : {string.Join(" | ", lignes.Select(l => $"{l.Nom} {l.Texte} [{l.Cadre.X},{l.Cadre.Y},{l.Cadre.Width},{l.Cadre.Height}]"))}");
                // La souris est sur l'objet dont l'infobulle est ouverte : ici, le premier « ? ».
                if (bulles.FirstOrDefault() is { } b && lignes.FirstOrDefault(l => l.Avis is Avis.Survoler or Avis.SansPrix) is { } inconnu && ModuleRituel.Apprendre(b, (inconnu.Cadre.X + 20, inconnu.Cadre.Y + 20), livre, new Reglages()) is { } su)
                {
                    lignes = ModuleRituel.Completer(lignes, [su], new Reglages());
                    rapport.Add("après survol : " + string.Join(" | ", lignes.Select(l => $"{l.Nom} {l.Texte}")));
                }
                int? reserve = Task.Run(() => Tribut.ReserveAsync(vue.Image, lecture.Titles)).GetAwaiter().GetResult();
                if (bulles.FirstOrDefault() is { } bc)
                {
                    var corps = Task.Run(bc.Corps).GetAwaiter().GetResult();
                    int? cout = Tribut.Cout(corps);
                    rapport.Add($"coût {cout} [{string.Join(" / ", corps.SelectMany(l => l).Where(l => l.Contains("ribute", StringComparison.OrdinalIgnoreCase)))}]");
                    if (cout is { } n && lignes.FirstOrDefault(l => l.Nom == "Spiteful Floret") is { } sf) lignes = ModuleRituel.AvecCouts(lignes, [(sf.Cadre.X + 20, sf.Cadre.Y + 20, n), .. lignes.Take(2).Select((l, k) => (l.Cadre.X + 20, l.Cadre.Y + 20, 4000 + 2500 * k))]);
                }
                else lignes = ModuleRituel.AvecCouts(lignes, [.. lignes.Take(3).Select((l, k) => (l.Cadre.X + 20, l.Cadre.Y + 20, 1500 + 2500 * k))]);
                var conseils = Tribut.Conseils(lignes, reserve, livre.ExaltedPerDivine, new Reglages());
                rapport.Add($"Tribute {reserve} : {string.Join(" | ", conseils.Select(c => c.Texte))}");
                dessin.Calques["a"] = dc => ModuleRituel.Peindre(dc, lecture.Locator.Locate(vue.Image)!.Bounds, lignes, conseils);
            }
            if (i == 0) rapport.Add($"photo : {new Affichage().Photo(vue) is var photo} {photo.PixelWidth}x{photo.PixelHeight}");
            Rendre(dessin, brut.Width, brut.Height, images[i], $"{sortie}-{i}.png");
        }
        rapport.Add("== waystones et tablettes écrites à la main");
        string[][] textes =
        [
            ["rare", "Doom Path", "Waystone (Tier 15)", "Revives Available: 2", "Item Rarity: +40%", "-8% maximum Player Resistances", "Players have 35% less Recovery Rate of Life and Energy Shield", "Monsters have 250% increased Critical Hit Chance", "Can be used in a Map Device, allowing you to enter a Map."],
            ["rare", "Calm Path", "Waystone (Tier 15)", "Revives Available: 1", "Monsters are Evasive", "Area has patches of Chilled Ground", "Can be used in a Map Device, allowing you to enter a Map."],
            ["rare", "Odd Path", "Waystone (Tier 15)", "Monsters qzx kjhg wvut plmo", "Can be used in a Map Device, allowing you to enter a Map."],
            ["rare", "Blank Path", "Waystone (Tier 14)"],
            ["rare", "Rite Hoard", "Ritual Tablet", "Adds Ritual Altars to a Map", "4 uses remaining", "Ritual Altars in Map allow rerolling Favours 2 additional times", "Ritual Favours in Map have 50% increased chance to be Omens"],
            ["white", "Heavy Belt", "Belt", "Item Level: 79"],
            ["white", "Superior Utility Belt", "Belt"],
            ["magic", "Heavy Belt of the Bear", "Belt"],
            ["magic", "Abyss Tablet", "Adds Abysses to a Map", "10 uses remaining", "Map contains an additional Abyss"],
        ];
        foreach (var t in textes)
        {
            var b = new Infobulle(t[0], new Box(0, 0, 900, 78), t[1..3], new Box(0, 0, 2560, 1440), 1, 0) { Corps = () => Task.FromResult(new[] { t[1..] }) };
            foreach (var m in surInfobulle)
            {
                int avant = m.Journalier.Count;
                m.EssaiAsync(b, livre).GetAwaiter().GetResult();
                foreach (var l in m.Journalier.Skip(avant)) rapport.Add($"  {m.Cle} -> {l}");
            }
        }
        rapport.Add("== copies");
        foreach (var t in new[] { "Item Class: Support Gems\r\nRarity: Gem\r\nTacati's Ire\r\n--------\r\nSupport, Lineage", "Item Class: Stackable Currency\r\nRarity: Currency\r\nChaos Orb\r\n--------\r\nStack Size: 20/20", "Item Class: Skill Gems\r\nRarity: Gem\r\nEviscerate\r\n", "Item Class: Rings\r\nRarity: Rare\r\nDusk Grasp\r\nAmethyst Ring" })
            rapport.Add($"  {t.Split("\r\n")[2]} -> {ModuleComparer.Tarif(t, livre)?.Texte ?? "rien"}");
        rapport.Add("  par catégorie : " + string.Join(", ", livre.Names.GroupBy(n => livre.Find(n)!.Category).Select(g => $"{g.Key} {g.Count()}")));
        rapport.Add("== titres");
        foreach (var t in new[] { "Ventor's Gamble|Gold Ring", "Defiance of Destiny|Jade Amulet", "Gold Ring|Ring", "Superior Leaden Greathammer|Two Hand Mace", "VENTORS GAMBIE|GOLD RING", "Blight Tread|Dragonscale Boots", "" })
            rapport.Add($"  {t} -> {Estimateur.Estimer(t.Split('|'), livre, new Reglages())?.Texte ?? "rien"}");
        File.WriteAllLines(sortie + ".txt", rapport);
        return 0;
    }

    // La recherche du coffre, comparée à un vrai calcul sur des waystones tirées au hasard.
    private static int EssaiRecherche(string sortie)
    {
        var l = new List<string>();
        int faux = 0, cas = 0;
        for (int n = 1; n <= 200; n++)
            for (int v = 0; v <= 320; v++)
            {
                cas++;
                if (System.Text.RegularExpressions.Regex.IsMatch($"Pack Size: +{v}%", $"pack size: .{Recherche.AuMoins(n)}%", System.Text.RegularExpressions.RegexOptions.IgnoreCase) != v >= n && faux++ < 5) l.Add($"FAUX : au moins {n}, valeur {v}, {Recherche.AuMoins(n)}");
            }
        l.Add($"nombres : {cas} cas, {faux} faux ; 40 = {Recherche.AuMoins(40)}, 45 = {Recherche.AuMoins(45)}, 7 = {Recherche.AuMoins(7)}, 120 = {Recherche.AuMoins(120)}");
        foreach (var x in Recherche.Lignes) l.Add($"  {Recherche.Morceau(x.Texte, Recherche.Lignes.Select(y => y.Texte)),-26} <- {x.Texte}");
        var h = new Random(5);
        string[] sauf = ["map_additional_player_maximum_resistances_%", "map_player_life_and_es_recovery_speed_+%_final", "map_monsters_critical_strike_chance_+%"];
        int erreurs = 0;
        for (int i = 0; i < 20000; i++)
        {
            var c = Recherche.Chiffres.ToDictionary(k => k, _ => h.Next(4) == 0 ? 0 : h.Next(5, 130));
            var mods = Recherche.Lignes.OrderBy(_ => h.Next()).Take(h.Next(0, 7)).ToArray();
            int tier = h.Next(13, 17), vies = h.Next(0, 6);
            string[] objet = ["Doom Span", $"Waystone (Tier {tier})", $"Revives Available: {vies}", .. c.Where(x => x.Value > 0).Select(x => $"{x.Key}: +{x.Value}%"), "Item Level: 79", .. mods.Select(m => m.Texte.Replace("#", h.Next(5, 99).ToString())), "Can be used in a Map Device, allowing you to enter a Map. Waystones can only be used once."];
            var minis = Recherche.Chiffres.Where(_ => h.Next(2) == 0).ToDictionary(k => k, _ => h.Next(10, 90));
            bool toutes = h.Next(2) == 0;
            int demande = h.Next(0, 3);
            string t = Recherche.Waystones(minis, toutes, 15, demande, sauf);
            bool vrai = tier >= 15 && vies >= demande && (minis.Count == 0 || (toutes ? minis.All(m => c[m.Key] >= m.Value) : minis.Any(m => c[m.Key] >= m.Value))) && !mods.Any(m => sauf.Contains(m.Stat));
            if (Recherche.Trouve(t, objet) != vrai && erreurs++ < 5) l.Add($"ÉCART {vrai} : {t}\n      {string.Join(" / ", objet)}");
        }
        l.Add($"waystones : 20000 essais, {erreurs} écarts");
        l.Add("exemple : " + Recherche.Waystones(new Dictionary<string, int> { ["Monster Effectiveness"] = 40 }, true, 15, 0, []));
        l.Add("exemple : " + Recherche.Waystones(new Dictionary<string, int> { ["Monster Effectiveness"] = 40, ["Pack Size"] = 15 }, true, 15, 1, sauf));
        foreach (var t in Tablettes.Types) { var b = Tablettes.Lignes(t).Where(x => x.Bonne).Select(x => x.Texte).ToArray(); var s = Recherche.TabletteQui(t, b); l.Add($"{s.Length} {s}"); }
        var f = new Fenetre();
        f.Aller("Recherche");
        Rendre((FrameworkElement)f.Content, 1180, 1500, null, sortie + ".png");
        File.WriteAllLines(sortie, l);
        return 0;
    }

    // Des personnages importés par leur code, comme le ferait un joueur ; un fichier .build ajoute un guide.
    private static int EssaiImport(string sortie, string[] codes)
    {
        var rapport = new List<string>();
        var f = new Fenetre();
        foreach (var c in codes)
        {
            var t = System.Diagnostics.Stopwatch.StartNew();
            string nom = Path.GetFileNameWithoutExtension(c);
            try
            {
                if (c.EndsWith(".build")) { f.EssaiGuide(c); rapport.Add($"guide {nom}"); }
                else rapport.Add(Task.Run(() => f.EssaiImportAsync(c.StartsWith("http") ? c : File.ReadAllText(c), nom.Length > 40 ? "lien" : nom)).GetAwaiter().GetResult() + $" ({t.ElapsedMilliseconds} ms)");
                try { Task.Run(f.EssaiArbreAsync).GetAwaiter().GetResult(); rapport.Add("   " + f.EssaiPlan()); } catch (Exception e) when (e is ErreurCalcul or InvalidOperationException) { rapport.Add("   arbre : " + e.Message); }
                foreach (var p in new[] { "Personnage", "Équipement", "Arbre", "Builds" })
                {
                    f.Aller(p);
                    Rendre((FrameworkElement)f.Content, 1180, p is "Builds" or "Arbre" ? 1300 : 900, null, $"{sortie}-{nom}-{p}.png");
                }
            }
            catch (Exception e) when (e is ErreurCalcul) { rapport.Add($"{nom} : REFUSÉ : {e.Message}"); }
        }
        Task.Run(f.EssaiFermerAsync).GetAwaiter().GetResult();
        File.WriteAllLines(sortie + ".txt", rapport);
        return 0;
    }

    // Les pages de l'édition légère, avec les prix du jour, sans jeu.
    private static int EssaiPages(string sortie)
    {
        var f = new Fenetre();
        var t = Task.Run(f.EssaiPrix);
        Session.Lire();
        t.GetAwaiter().GetResult();
        File.WriteAllLines(sortie + ".txt", f.EssaiPagesSite());
        foreach (var p in new[] { "Accueil", "Sessions", "Atlas", "Achats", "Bourse", "Filtre", "Modules", "Réglages" })
        {
            f.Aller(p);
            Rendre((FrameworkElement)f.Content, 1180, p == "Achats" ? 1500 : 900, null, $"{sortie}-{p}.png");
            if (p == "Achats") foreach (var o in new[] { "Équipement", "Tablettes", "Waystones" })
            {
                f.EssaiOnglet(o, false);
                if (o == "Équipement") foreach (var x in Stuff.Types) Task.Run(() => f.EssaiStuffAsync(x.Nom, 500, e => File.AppendAllText(sortie + "-types.txt", x.Nom + "\t" + e + "\n"), false)).GetAwaiter().GetResult();
                f.Aller(p);
                Rendre((FrameworkElement)f.Content, 1180, 1500, null, $"{sortie}-{p}-{o}.png");
            }
        }
        return 0;
    }

    // Ouvre le moteur, mesure, puis le ferme.
    private static int EssaiMoteur(string bilan)
    {
        var l = new List<string>();
        var c = new Calculs();
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        c.Change += () => l.Add($"{chrono.ElapsedMilliseconds} ms : {c.Etat}");
        bool ok = Task.Run(c.OuvrirAsync).GetAwaiter().GetResult();
        l.Add($"ouvert {ok}");
        if (ok) Task.Run(async () => { var p = new Personnage(c); await p.LireAsync(); l.Add($"{p.Nom} {p.V("TotalDPS"):0}"); }).GetAwaiter().GetResult();
        Thread.Sleep(2000);
        Task.Run(c.FermerAsync).GetAwaiter().GetResult();
        File.WriteAllLines(bilan, l);
        return 0;
    }

    // Pages de la fenêtre et comparaisons, avec le vrai moteur de calcul, sans rien afficher.
    private static int EssaiCalculs(string racine, string[] objets)
    {
        var rapport = new List<string>();
        var f = new Fenetre();
        foreach (var o in objets)
        {
            var chrono = System.Diagnostics.Stopwatch.StartNew();
            Task.Run(() => f.EssaiAsync(File.ReadAllText(o))).GetAwaiter().GetResult();
            var c = Task.Run(() => f.Perso.ComparerAsync(File.ReadAllText(o))).GetAwaiter().GetResult();
            rapport.Add($"{Path.GetFileName(o)} ({chrono.ElapsedMilliseconds} ms) : " + (c is null ? "ne s'équipe pas" : $"{c.Verdict().Texte} | {string.Join(" | ", ModuleComparer.Presenter(c).Lignes.Select(l => l.Texte))}"));
        }
        if (Environment.GetEnvironmentVariable("COMPAGNON_MAJ") is not null)
        {
            var maj = Task.Run(f.Perso.MettreAJourAsync).GetAwaiter().GetResult();
            rapport.Add("mise à jour : " + (maj.Length == 0 ? "rien de changé" : string.Join(" | ", maj.Select(c => c.Texte))));
            Task.Run(() => f.EssaiAsync(null)).GetAwaiter().GetResult();
        }
        if (objets.Length == 0) Task.Run(() => f.EssaiAsync(null)).GetAwaiter().GetResult();
        Session.Lire();
        var t = System.Diagnostics.Stopwatch.StartNew();
        var tarifs = Task.Run(f.EssaiPrix);
        Task.Run(f.EssaiArbreAsync).GetAwaiter().GetResult();
        tarifs.GetAwaiter().GetResult();
        rapport.Add($"arbre : {t.ElapsedMilliseconds} ms");
        foreach (var p in new[] { "Accueil", "Sessions", "Personnage", "Équipement", "Arbre", "Atlas", "Comparer", "Achats", "Bourse", "Filtre", "Modules", "Réglages" })
        {
            f.Aller(p);
            if (p is "Arbre" or "Équipement")
            {
                Rendre((FrameworkElement)f.Content, 1900, 1050, null, $"{racine}-{p}-large.png");
                f.Aller(p);
                Rendre((FrameworkElement)f.Content, 1900, 1050, null, $"{racine}-{p}-large.png");
                Rendre((FrameworkElement)f.Content, 1164, 820, null, $"{racine}-{p}.png");
                f.Aller(p);
            }
            Rendre((FrameworkElement)f.Content, 1164, p is "Arbre" ? 2600 : p is "Équipement" or "Atlas" ? 1700 : p == "Bourse" ? 1700 : 820, null, $"{racine}-{p}.png");
        }
        File.WriteAllLines(racine + ".txt", rapport);
        return 0;
    }

    private static int EssaiGrilles(string sortie, string[] images)
    {
        var rapport = new List<string>();
        var g = Grilles.Creer();
        foreach (var f in images)
        {
            // fichier:inventaire, fichier:normal ou fichier:grand
            var (nom, quoi) = (f[..f.LastIndexOf(':')], f[(f.LastIndexOf(':') + 1)..]);
            using var brut = Images.Lire(nom);
            var t = System.Diagnostics.Stopwatch.StartNew();
            var l = quoi == "inventaire" ? g.Lire(brut, Grilles.Inventaire, 12, 5) : quoi == "grand" ? g.Lire(brut, Grilles.Coffre, 24, 24) : g.Lire(brut, Grilles.Coffre, 12, 12);
            rapport.Add($"== {nom} {quoi} : {l.Length} objets en {t.ElapsedMilliseconds} ms");
            rapport.AddRange(l.Select(c => $"  {c.Nombre?.ToString() ?? "?"} {c.Nom} ({c.Ou.X},{c.Ou.Y}) {c.Score:0.00}"));
        }
        foreach (var f in images) using (var im = Images.Lire(f[..f.LastIndexOf(':')])) rapport.Add($"{f} : " + $"genre {ModuleInventaire.Genre(im)}, nom {Task.Run(() => ModuleInventaire.NomOngletAsync(im, new TitleReader())).GetAwaiter().GetResult()}");
        var c = System.Diagnostics.Stopwatch.StartNew();
        Session.Lire();
        var maps = Session.Maps();
        rapport.Add($"{maps.Length} maps en {c.ElapsedMilliseconds} ms, {maps.Sum(m => m.Morts)} morts");
        rapport.AddRange(maps.TakeLast(25).Select(m => $"  {m.Debut:dd/MM HH:mm} {m.Nom} {m.Niveau} {m.Duree:mm\\:ss} morts {m.Morts}"));
        File.WriteAllLines(sortie, rapport);
        return 0;
    }

    // Un défilement simulé sur le vrai arbre : le suivi doit donner la bonne hauteur à chaque image.
    private static int EssaiSuivi(string sortie, string toile)
    {
        var rapport = new List<string>();
        using var tout = Images.Lire(toile);
        using var suivi = new Suivi();
        var b = Suivi.Bande;
        foreach (int vitesse in new[] { 0, 3, 17, 60, 140, 220, -35, -200 })
        {
            int libre = tout.Height - b.Height, y = vitesse >= 0 ? libre : 0, depart = y;
            Mat Image(int haut) { var m = new Mat(1440, 2560, MatType.CV_8UC3, Scalar.All(0)); using var c = new Mat(tout, new OpenCvSharp.Rect(0, haut, b.Width, b.Height)); using var d = new Mat(m, new OpenCvSharp.Rect(b.X, b.Y, b.Width, b.Height)); c.CopyTo(d); return m; }
            using (var m = Image(y)) suivi.Poser(m);
            double pire = 0, faible = 1;
            int perdus = 0, n = 0;
            var t = new System.Diagnostics.Stopwatch();
            while (n < 40 && y - vitesse >= 0 && y - vitesse <= libre)
            {
                y -= vitesse;
                using var m = Image(y);
                t.Start();
                bool oui = suivi.Avancer(m);
                t.Stop();
                n++;
                if (!oui) { perdus++; continue; }
                pire = Math.Max(pire, Math.Abs(suivi.Decalage - (depart - y)));
                faible = Math.Min(faible, suivi.Accord);
            }
            rapport.Add($"{vitesse} px par image : {n} images, {perdus} perdues, pire écart {pire:0.0} px, accord mini {faible:0.00}, {t.Elapsed.TotalMilliseconds / Math.Max(1, n):0.0} ms");
        }
        File.WriteAllLines(sortie, rapport);
        return 0;
    }

    // L'arbre d'Atlas retrouvé sur des images.
    private static int EssaiAtlas(string sortie, string[] images)
    {
        var rapport = new List<string>();
        foreach (var f in images)
        {
            using var brut = Images.Lire(f);
            using var vue = GameCapture.Stored(brut);
            var t = System.Diagnostics.Stopwatch.StartNew();
            using var titre = new TitreFenetre("titre-atlas.png");
            var r = Reperage.Chercher(vue.Image, Atlas.Donnees.Arbres, titre.Lue(vue.Image));
            long ms = t.ElapsedMilliseconds;
            string nom = Path.GetFileNameWithoutExtension(f);
            if (r is null) { rapport.Add($"{nom} : rien ({ms} ms)"); continue; }
            t.Restart();
            var suivi = Reperage.Chercher(vue.Image, [r.Arbre]);
            var connus = new HashSet<int>();
            var lus = r.LirePris(vue.Image, [], connus);
            var pris = r.Arbre.Noeuds.Where(n => lus.Contains(n.Id)).ToArray();
            var plan = Atlas.Plan(r.Arbre.Cle, new Reglages());
            var pas = Atlas.Pas(plan, lus);
            rapport.Add($"{nom} : {r.Arbre.Nom} {r.Accord}/{r.Visibles} zoom {r.Echelle:0.0000} ({r.X:0.0} ; {r.Y:0.0}) en {ms} ms, suivi {t.ElapsedMilliseconds} ms {suivi?.Proche(r)} | pris {string.Join(", ", pris.Select(n => n.Nom))} | suite {string.Join(", ", pas.Take(5).Select(x => $"{x.But.Nom} {x.Points}"))}");
            var dessin = new Dessin();
            dessin.Calques["a"] = dc => ModuleAtlas.Peindre(dc, r, plan, pas, vue.Image.Width, vue.Image.Height, Atlas.Inconnus(plan, lus, connus));
            Rendre(dessin, brut.Width, brut.Height, f, $"{sortie}-{nom}.png");
        }
        File.WriteAllLines(sortie + ".txt", rapport);
        return 0;
    }

    // Les modules entiers, avec leur vraie fenêtre d'affichage placée hors de l'écran : regard, dessin
    // différé, suivi, fermeture. C'est ici qu'un dessin fait trop tard se verrait.
    private static int EssaiModules(string sortie, string[] images)
    {
        var rapport = new List<string>();
        var affichage = new Affichage();
        affichage.Show();
        var calculs = new Calculs();
        var perso = new Personnage(calculs);
        var arbre = new Arbre(calculs);
        if (Calculs.Dossier is { } d && File.Exists(Path.Combine(d, "Settings.xml")) && Environment.GetEnvironmentVariable("COMPAGNON_MOTEUR") is not null)
            Task.Run(async () => { await perso.LireAsync(); await arbre.LireAsync(perso.Base, perso.Niveau); }).GetAwaiter().GetResult();
        rapport.Add($"arbre connu : {arbre.Connu}");
        var tarifs = new Prix(() => new Reglages(), () => false, _ => { });
        tarifs.Livre = Task.Run(async () => { using var ninja = new Poe2Pricer.Core.Market.NinjaClient(); return await ninja.PricesAsync(Poe2Pricer.Core.Market.NinjaClient.DefaultLeague(await ninja.LeaguesAsync())); }).GetAwaiter().GetResult();
        var services = new Services(affichage, tarifs, () => new Reglages { TalentsEnJeu = true, PrixSurCases = Environment.GetEnvironmentVariable("COMPAGNON_CASES") is not null }, perso, arbre);
        int i = 0;
        (int X, int Y)? souris = Environment.GetEnvironmentVariable("COMPAGNON_SOURIS")?.Split(',') is [var sx, var sy] ? (int.Parse(sx), int.Parse(sy)) : null;
        var jeu = new Jeu { Faux = () => GameCapture.Stored(Images.Lire(images[Math.Min(Volatile.Read(ref i), images.Length - 1)]), souris) with { ScreenBounds = new Box(-30000, -30000, 2560, 1440) } };
        var fini = Task.Run(async () =>
        {
            Module[] modules = [new ModuleAtlas(services), new ModuleTalents(services), new ModuleInventaire(services), new ModuleCoffre(services), new ModuleRituel(services)];
            if (Environment.GetEnvironmentVariable("COMPAGNON_SEUL") is { } un) modules = [.. modules.Where(m => m.Cle == un)];
            for (int k = 0; k < images.Length; k++)
            {
                Volatile.Write(ref i, k);
                for (int tour = 0; tour < (int.TryParse(Environment.GetEnvironmentVariable("COMPAGNON_TOURS"), out int tours) ? tours : 7); tour++)
                {
                    foreach (var m in modules)
                    {
                        await m.TourAsync(jeu);
                        await affichage.Dispatcher.InvokeAsync(affichage.Redessiner);
                    }
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    await Task.Delay(int.TryParse(Environment.GetEnvironmentVariable("COMPAGNON_PAUSE"), out int pause) ? pause : 40);
                }
                string vus = await affichage.Dispatcher.InvokeAsync(() => string.Join(", ", affichage.Cles));
                lock (rapport) rapport.Add($"{Path.GetFileName(images[k])} : affiché [{vus}]{(affichage.BoutonMontre ? ", bouton" : "")}");
                await affichage.Dispatcher.InvokeAsync(() =>
                {
                    using var vue = GameCapture.Stored(Images.Lire(images[k]));
                    using var f = File.Create($"{sortie}-{k}.png");
                    new PngBitmapEncoder { Frames = { BitmapFrame.Create(affichage.Photo(vue)) } }.Save(f);
                });
            }
        });
        var boucle = new System.Windows.Threading.DispatcherFrame();
        fini.ContinueWith(_ => boucle.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(boucle);
        if (fini.Exception is { } e) rapport.Add(e.ToString());
        foreach (bool oui in new[] { false, true })
        {
            var b = new BoutonJeu();
            b.Poser(new Box(-20000, -20000, 300, 38), "Prix sur les objets", oui, () => { });
            Rendre((FrameworkElement)b.Content, 300, 38, null, $"{sortie}-bouton{(oui ? 1 : 0)}.png");
        }
        File.WriteAllLines(sortie, rapport);
        return 0;
    }

    // Une suite d'images de la fenêtre du Rituel : la deuxième est-elle vue comme un autre tirage ?
    private static int EssaiReroll(string sortie, string[] images)
    {
        var rapport = new List<string>();
        using var lecture = new Pipeline(Path.Combine(Services.Donnees, "catalog"), Services.Images);
        var contexte = new LookContext(l => rapport.Add("  " + l));
        var vues = images.Select(f => GameCapture.Stored(Images.Lire(f))).ToArray();
        for (int i = 0; i + 1 < vues.Length; i++)
        {
            var f = new FavoursGameWindow(lecture);
            var (a, b) = (vues[i], vues[i + 1]);
            var t = System.Diagnostics.Stopwatch.StartNew();
            bool[] r = Task.Run(async () => { var o = await f.LookAsync(a, contexte); return o is null ? [] : new[] { (await f.ComparerAsync(o, a)).Autres >= 1, (await f.ComparerAsync(o, b)).Autres >= 1, FavoursGameWindow.SurGrille(o, (o.GlanceArea!.X + 5, o.GlanceArea.Y + 5)) }; }).GetAwaiter().GetResult();
            rapport.Add($"{Path.GetFileName(images[i])} puis {Path.GetFileName(images[i + 1])} : même image {r.ElementAtOrDefault(0)}, suivante {r.ElementAtOrDefault(1)}, bouton sur la grille {r.ElementAtOrDefault(2)} ({t.ElapsedMilliseconds} ms)");
        }
        File.WriteAllLines(sortie, rapport);
        return 0;
    }

    // L'arbre des talents retrouvé sur des images ; « pris.txt » : les talents pris, pour comparer.
    private static int EssaiTalents(string sortie, string[] images)
    {
        var rapport = new List<string>();
        var t = System.Diagnostics.Stopwatch.StartNew();
        var carte = Arbre.LireCarte(Path.Combine(Calculs.Dossier, "TreeData", "1_0", "tree.json"), "Duelist").Item1;
        var ou = new ReperageTalents(carte.Values);
        rapport.Add($"{carte.Count} talents, préparés en {t.ElapsedMilliseconds} ms");
        foreach (var f in images)
        {
            using var brut = Images.Lire(f);
            using var vue = GameCapture.Stored(brut);
            t.Restart();
            var p = ou.Chercher(vue.Image);
            long ms = t.ElapsedMilliseconds;
            string nom = Path.GetFileNameWithoutExtension(f);
            if (p is null) { rapport.Add($"{nom} : rien, {ou.Ronds} ronds ({ms} ms)"); continue; }
            t.Restart();
            ou.Chercher(vue.Image, p);
            rapport.Add($"{nom} : {p.Accord}/{p.Visibles} zoom {p.Echelle:0.0000} ({p.X:0.0} ; {p.Y:0.0}), {ou.Ronds} ronds, {ms} ms, suivi {t.ElapsedMilliseconds} ms");
            // Un plan d'exemple : maintenant, plus tard, et à retirer.
            Geste G(int id, int niveau, int jeu = 0, bool retirer = false) => new(retirer, carte[id], jeu, niveau, null, []);
            var plan = new PlanBuild([G(97, 0, 0, true), G(47796, 0, 2), G(52556, 92), G(16347, 93), G(52373, 94), G(37276, 95), G(49285, 96)], [], 0, []);
            var dessin = new Dessin();
            dessin.Calques["a"] = dc => ModuleTalents.Peindre(dc, p, ModuleTalents.Reste(plan, []), vue.Image.Width, vue.Image.Height);
            Rendre(dessin, brut.Width, brut.Height, f, $"{sortie}-{nom}.png");
        }
        File.WriteAllLines(sortie + ".txt", rapport);
        return 0;
    }

    private static int EssaiFiltre(string ici)
    {
        var livre = Task.Run(async () =>
        {
            using var ninja = new Poe2Pricer.Core.Market.NinjaClient();
            return await ninja.PricesAsync(Poe2Pricer.Core.Market.NinjaClient.DefaultLeague(await ninja.LeaguesAsync()));
        }).GetAwaiter().GetResult();
        // « --test-filtre pour-de-vrai » écrit le filtre du joueur avec ses réglages.
        if (ici == "pour-de-vrai") { Filtre.Creer(livre, Reglages.Lire().FiltreNiveau, Reglages.Lire().UniqueDes); return 0; }
        var caches = Filtre.Surveiller(livre, 14);
        File.WriteAllLines(ici + ".surveille", [$"{caches.Length} cachés à 14 ex et plus", .. caches.Select(c => $"{c.Nom} {Conseil.Ecrire(c.Prix)} [{c.Regle}]"), $"à 2 ex : {string.Join(", ", Filtre.Surveiller(livre, 2).Select(c => $"{c.Nom} {Conseil.Ecrire(c.Prix)}"))}"]);
        File.WriteAllText(ici, string.Join("\n", new[] { 2, 3, 4, 5 }.Select(n => $"{n} {Filtre.Creer(livre, n, 14, $"{ici}.{n}")}")));
        return 0;
    }

    private static int EssaiAchats(string racine, string ou, double max, string[] voulu)
    {
        var rapport = new List<string>();
        var f = new Fenetre();
        var t = System.Diagnostics.Stopwatch.StartNew();
        if (ou == "waystones")
        {
            Task.Run(() => f.EssaiWaystonesAsync(max, rapport.Add)).GetAwaiter().GetResult();
            f.Aller("Achats");
            Rendre((FrameworkElement)f.Content, 1180, 1900, null, racine + "-waystones.png");
        }
        else if (ou.EndsWith("Tablet"))
        {
            try { Task.Run(async () => { await f.EssaiTablettesAsync(ou, voulu.Length > 0 ? int.Parse(voulu[0]) : 2, max, e => { lock (rapport) rapport.Add($"{t.ElapsedMilliseconds} ms {e}"); }); }).GetAwaiter().GetResult(); }
            catch (Exception e) { rapport.Add(e.ToString()); }
            File.WriteAllLines(racine + ".txt", rapport);
            f.Aller("Achats");
            Rendre((FrameworkElement)f.Content, 1164, 2100, null, racine + ".png");
            return 0;
        }
        if (ou == "tout")
        {
            try { Task.Run(async () => { await f.EssaiAsync(null); await f.EssaiInvestirAsync(max, e => { lock (rapport) rapport.Add($"{t.ElapsedMilliseconds} ms {e}"); File.WriteAllLines(racine + ".txt", rapport.ToArray()); }); }).GetAwaiter().GetResult(); }
            catch (Exception e) { rapport.Add(e.ToString()); }
            rapport.Add($"fini {t.ElapsedMilliseconds} ms");
            File.WriteAllLines(racine + ".txt", rapport);
            f.Aller("Investir");
            Rendre((FrameworkElement)f.Content, 1164, 1900, null, racine + ".png");
            return 0;
        }
        try { Task.Run(async () => { await f.EssaiAsync(null); if (ou.StartsWith("général ")) await f.EssaiStuffAsync(ou[8..], max, e => { lock (rapport) rapport.Add(e); }); else await f.EssaiAchatsAsync(ou, max, e => { lock (rapport) rapport.Add($"{t.ElapsedMilliseconds} ms {e}"); }); }).GetAwaiter().GetResult(); }
        catch (Exception e) { rapport.Add(e.ToString()); }
        rapport.Add($"fini {t.ElapsedMilliseconds} ms");
        File.WriteAllLines(racine + ".txt", rapport);
        f.Aller("Achats");
        Rendre((FrameworkElement)f.Content, 1164, 2100, null, racine + ".png");
        return 0;
    }

    // Une réponse du site gardée dans un fichier : ce que le jeu afficherait.
    private static int EssaiVente(string sortie, string[] reponses)
    {
        File.WriteAllLines(sortie, reponses.SelectMany(f => Vente.Lire(System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f))!, null).Select(l => l.Texte).Prepend("== " + Path.GetFileName(f))));
        return 0;
    }

    private static void Rendre(FrameworkElement quoi, int l, int h, string? fond, string fichier)
    {
        quoi.Measure(new System.Windows.Size(l, h));
        quoi.Arrange(new System.Windows.Rect(0, 0, l, h));
        quoi.UpdateLayout();
        var rendu = new RenderTargetBitmap(l, h, 96, 96, PixelFormats.Pbgra32);
        var d = new DrawingVisual();
        using (var dc = d.RenderOpen())
        {
            var cadre = new System.Windows.Rect(0, 0, l, h);
            if (fond is null) dc.DrawRectangle(Trait.B(24, 24, 28), null, cadre);
            else dc.DrawImage(new BitmapImage(new Uri(Path.GetFullPath(fond))), cadre);
        }
        rendu.Render(d);
        rendu.Render(quoi);
        using var s = File.Create(fichier);
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(rendu) } }.Save(s);
    }
}
