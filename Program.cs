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
        if (args is ["--test-tri", var triOu, var triStock, var triMax]) return EssaiTri(triOu, triStock, double.Parse(triMax));
        if (args is ["--test-nouveau", var nouveauOu, .. var modele]) return EssaiNouveau(nouveauOu, modele);
        if (args is ["--test-pages", var pagesOu]) return EssaiPages(pagesOu);
        if (args is ["--test-marche", var marcheOu, .. var marcheVues]) return EssaiMarche(marcheOu, marcheVues);
        if (args is ["--test-raccourcis", var raccourcisOu, .. var fonds]) return EssaiRaccourcis(raccourcisOu, fonds);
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
        // Les deux barres de titre des gemmes, posées sur un fond sombre : la bonne place, et rien sur un fond vide.
        rapport.Add("== barres de gemmes");
        using (var barres = new OccluderDetector(Services.Images))
            foreach (var (gemme, echelle) in new[] { ("gem", 0.9), ("gem-lineage", 1.0) })
            {
                using var fond = new Mat(1440, 2560, MatType.CV_8UC3, new Scalar(12, 14, 18));
                Cv2.Randn(fond, new Scalar(14, 16, 20), new Scalar(5, 5, 5));
                int vide = barres.Titres(fond).Length;
                using var brute = Images.Lire(Path.Combine(Services.Images, $"tooltip-header-{gemme}-left.png"), ImreadModes.Color);
                using var piece = new Mat();
                Cv2.Resize(brute, piece, new OpenCvSharp.Size((int)Math.Round(brute.Width * echelle), (int)Math.Round(brute.Height * echelle)), 0, 0, InterpolationFlags.Area);
                using (var trou = fond.SubMat(300, 300 + piece.Height, 900, 900 + piece.Width)) piece.CopyTo(trou);
                var vues = barres.Titres(fond);
                rapport.Add($"  {gemme} : {(vide == 0 && vues is [("gem", var ici)] && Math.Abs(ici.X - 900) <= 12 && Math.Abs(ici.Y - 300) <= 12 ? "bon" : $"FAUX, {vide} à vide, {string.Join(" ", vues.Select(v => $"{v.Genre} {v.Barre.X},{v.Barre.Y}"))}")}");
            }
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
        // Les lignes conseillées : chacune de la liste existe dans les données du jeu, et deux fortes battent trois faibles.
        foreach (var (t, propres, communes) in new[] { ("Abyss Tablet", 6, 5), ("Breach Tablet", 4, 5), ("Ritual Tablet", 4, 5), ("Delirium Tablet", 3, 5), ("Overseer Tablet", 3, 5), ("Irradiated Tablet", 0, 6), ("Expedition Tablet", 4, 5), ("Temple Tablet", 2, 5) })
        {
            var b = Tablettes.Lignes(t).Where(x => x.Bonne).ToArray();
            l.Add($"{(b.Count(x => x.Propre) == propres && b.Count(x => !x.Propre) == communes ? "bon " : "FAUX")} lignes conseillées, {t} : {string.Join(" ; ", b.Select(x => $"{x.Poids} {x.Texte}"))}");
        }
        {
            var toutes = Tablettes.Lignes("Abyss Tablet");
            double V(params string[] x) => x.Sum(y => Tablettes.Valoir(y, toutes, toutes));
            double fortes = V("25% increased chance for Abyssal monsters in Map to have Abyssal Modifiers", "Map contains an additional Abyss"), faibles = V("15% increased Experience gain in Map", "30% increased Gold found in Map", "Map contains an additional Shrine");
            // Les choix faits à la main le 27/12, face à ce que l'outil mettait devant : même prix, lignes moins fortes.
            System.Text.Json.Nodes.JsonNode A(string type, int chaos, params string[] x) => new System.Text.Json.Nodes.JsonObject { ["seller"] = string.Join("", x).GetHashCode().ToString(), ["exalted"] = 15.0 * chaos, ["price"] = new System.Text.Json.Nodes.JsonObject { ["amount"] = (double)chaos, ["currency"] = "chaos" }, ["item"] = $"Rarity: Rare\nEssai\n{type}\nImplicits: 1\nAdds\n10 uses remaining\n{string.Join("\n", x)}" };
            string Premier(string type, params System.Text.Json.Nodes.JsonNode[] a) => Tablettes.Classer(type, [.. Tablettes.Lignes(type).Where(x => x.Bonne)], 2, 90, a, "")[0].Lignes[0].Texte;
            string omens = Premier("Ritual Tablet", A("Ritual Tablet", 4, "Ritual Favours in Map have 48% increased chance to be Omens", "Map has 20% increased Monster Rarity", "11% increased Rarity of Items found in Map"), A("Ritual Tablet", 4, "Rerolling Favours at Ritual Altars in Map costs 29% reduced Tribute", "Map has 20% increased Monster Rarity", "11% increased Rarity of Items found in Map"));
            l.Add($"{(omens.Contains("Omens") ? "bon " : "FAUX")} à prix égal, les Omens passent devant");
            l.Add($"{(Tablettes.Classer("Irradiated Tablet", [.. Tablettes.Lignes("Irradiated Tablet").Where(x => x.Bonne)], 2, 90, [A("Irradiated Tablet", 4, "38% increased Quantity of Waystones found in Map", "11% increased Rarity of Items found in Map"), A("Irradiated Tablet", 1, "38% increased Quantity of Waystones found in Map", "10% increased Rarity of Items found in Map")], "")[0].Exalts == 15 ? "bon " : "FAUX")} presque pareilles : celle à 1 chaos devant celle à 4 chaos");
            l.Add($"{(fortes > 1.5 * faibles ? "bon " : "FAUX")} deux lignes fortes {fortes:0.0}, trois faibles {faibles:0.0}");
        }
        l.AddRange(Fenetre.EssaiReglagesTablettes());
        foreach (var t in Tablettes.Types) { var b = Tablettes.Lignes(t).Where(x => x.Bonne).Select(x => x.Texte).ToArray(); var s = Recherche.TabletteQui(t, b); l.Add($"{s.Length} {s}"); }
        var f = new Fenetre();
        f.Aller("Recherche");
        Rendre((FrameworkElement)f.Content, 1180, 1500, null, sortie + ".png");
        foreach (var t in new[] { "Overseer Tablet", "Ritual Tablet" }) { f.EssaiPageTablettes(t); Rendre((FrameworkElement)f.Content, 1180, 1100, null, $"{sortie}-{t}.png"); }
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
        foreach (var p in new[] { "Accueil", "Sessions", "Atlas", "Achats", "Bourse", "Filtre", "Affichages", "Réglages" })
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

    // Le classement des tablettes sur un stock gardé (liste d'annonces) : rien n'est demandé au site.
    private static int EssaiTri(string sortie, string stock, double max)
    {
        var l = new List<string>();
        var tout = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(stock))!.AsArray();
        foreach (var type in Tablettes.Types)
        {
            var ici = tout.Where(a => a!["item"]!.GetValue<string>().Contains(type)).Select(a => a!).ToArray();
            if (ici.Length == 0) continue;
            var r = Tablettes.Classer(type, [.. Tablettes.Lignes(type).Where(x => x.Bonne)], 2, max, ici, "");
            l.Add($"== {type} : {ici.Length} annonces, {r.Length} classées");
            l.AddRange(r.Select((o, i) => $"{i + 1,3} {o.Prix,-12} {o.Exalts,4:0} ex note {o.Note:0.0} avantage {Tablettes.Avantage(o):0.00} {o.Vendeur} | {string.Join(" ; ", o.Lignes.Select(x => (x.Voulue ? "*" : "") + x.Texte))}"));
        }
        File.WriteAllLines(sortie, l);
        return 0;
    }

    // Les nouveautés : recherche rapide, profils, prix suivis, veilles, personnages gardés. modele : un personnage (.xml) pour l'import.
    private static int EssaiNouveau(string sortie, string[] modele)
    {
        var l = new List<string>();
        var avant = Reglages.Lire();
        try
        {
            new Reglages().Ecrire();
            var f = new Fenetre();
            Task.Run(f.EssaiPrix).GetAwaiter().GetResult();
            Taux.Livre = f.EssaiLivre;
            // Tous les affichages ont leur interrupteur.
            foreach (var a in f.EssaiAffiches) { var r0 = new Reglages(); l.Add($"{(r0.Allumer(a.Cle, true).Allume(a.Cle) && !r0.Allumer(a.Cle, false).Allume(a.Cle) ? "bon  " : "FAUX ")}interrupteur : {a.Nom}"); }
            l.Add($"{(Moteur.Creer(new Services(null!, null!, () => new())).All(m => f.EssaiAffiches.Any(a => a.Cle == m.Cle)) ? "bon  " : "FAUX ")}aucun affichage sans interrupteur");
            l.AddRange(f.EssaiRapide());
            l.AddRange(Task.Run(f.EssaiSimulationsAsync).GetAwaiter().GetResult());
            f.EssaiOuvrirRapide("dominus");
            Rendre((FrameworkElement)f.Content, 1180, 820, null, sortie + "-rapide.png");
            f.EssaiOnglet("Équipement", true);
            f.Aller("Sessions");
            f.Aller("Accueil");
            Rendre((FrameworkElement)f.Content, 1180, 1500, null, sortie + "-accueil-vide.png");
            foreach (var p in new[] { "Personnage", "Équipement", "Arbre", "Comparer", "Achats", "Investir", "Builds" }) { f.Aller(p); Rendre((FrameworkElement)f.Content, 1180, p == "Achats" ? 1500 : 700, null, $"{sortie}-vide-{p}.png"); }
            foreach (var p in new[] { "Accueil", "Affichages", "Achats" }) { f.Aller(p); Rendre((FrameworkElement)f.Content, 900, 560, null, $"{sortie}-petit-{p}.png"); }
            if (modele is [var m, ..]) l.AddRange(Task.Run(() => Fenetre.EssaiPersonnagesAsync(m)).GetAwaiter().GetResult());
        }
        catch (Exception e) { l.Add("FAUX " + e); }
        finally { avant.Ecrire(); }
        File.WriteAllLines(sortie + ".txt", l);
        return l.Any(x => x.StartsWith("FAUX")) ? 1 : 0;
    }

    // Raccourcis, interrupteurs et menu en jeu. fonds : une image du jeu, pour voir les modules s'arrêter et reprendre.
    private static int EssaiRaccourcis(string sortie, string[] fonds)
    {
        var l = new List<string>();
        int rates = 0;
        void Voir(string quoi, bool bon) { l.Add((bon ? "bon   " : "RATÉ  ") + quoi); if (!bon) rates++; }

        // Écriture et lecture : toutes les touches, avec tous les modificateurs.
        int essayees = 0, perdues = 0;
        foreach (System.Windows.Input.Key k in Enum.GetValues<System.Windows.Input.Key>().Distinct())
            for (int m = 0; m < 8; m++)
                if (Combinaison.Depuis(k, (System.Windows.Input.ModifierKeys)m) is { } c && c.Refus() is null) { essayees++; if (Combinaison.Lire(c.Ecrire()) != c || c.Nom.Length == 0) { perdues++; l.Add("   perdue : " + c.Ecrire()); } }
        Voir($"{essayees} combinaisons écrites puis relues, {perdues} perdues", essayees > 300 && perdues == 0);
        Combinaison C(string t) => Combinaison.Lire(t) ?? throw new InvalidOperationException(t);
        Voir("« Ctrl+Alt+S » lu", C("Ctrl+Alt+S") == new Combinaison(true, true, false, 'S') && C("Ctrl+Alt+S").Modificateurs == 0x4003);
        foreach (var t in new[] { "S", "7", "Espace", "Haut", "Pave5", "Ctrl+C", "Ctrl+V", "Alt+F4", "Ctrl+Ctrl+S", "Truc+S", "Ctrl+", "", "Ctrl+Bidule" }) Voir($"« {t} » refusé", Combinaison.Lire(t) is null);
        foreach (var t in new[] { "F5", "Maj+F2", "Alt+7", "Ctrl+PavePlus", "Maj+B", "Ctrl+xBA" }) Voir($"« {t} » accepté ({C(t).Nom}){(C(t).Avertissement() is { } av ? " : " + av : "")}", true);
        Voir("avertissement pour F5 et Maj+B, pas pour Alt+7", C("F5").Avertissement() is not null && C("Maj+B").Avertissement() is not null && C("Alt+7").Avertissement() is null);
        Voir("Ctrl, Alt ou Maj tout seuls : on attend la suite", Combinaison.Depuis(System.Windows.Input.Key.LeftCtrl, System.Windows.Input.ModifierKeys.Control) is null);

        // Un ancien reglages.json, sans rien de nouveau dedans : repris tel quel.
        var fichier = Path.Combine(AppContext.BaseDirectory, "reglages.json");
        File.WriteAllText(fichier, """{ "uniqueDes": 14, "modulesEteints": ["uniques"], "masques": ["rituel"], "prixSurCases": false, "talentsEnJeu": false, "notes": "garde" }""");
        var f = new Fenetre();
        var r = f.EssaiReglages;
        Voir("ancien fichier : choix repris", r.Notes == "garde" && !r.Allume("uniques") && !r.Allume("rituel") && !r.Allume("cases") && !r.Allume("talents") && r.Allume("atlas") && r.Allume("waystones") && r.BoutonsEnJeu && !r.ToutMasque && r.Touches.Count == 0);
        var avant = f.EssaiAffiches.ToDictionary(a => a.Cle, a => r.Allume(a.Cle));
        l.Add("   affichages : " + string.Join(", ", f.EssaiAffiches.Select(a => a.Cle + "=" + a.Nom)));
        Voir("chaque module a sa ligne", Moteur.Creer(new Services(new Affichage(), null!, () => r)).All(m => f.EssaiAffiches.Any(a => a.Cle == m.Cle && a.Nom != m.Nom)));

        // Chaque interrupteur, dans les deux sens, sans toucher aux autres ; et ce que le fichier en garde.
        foreach (var a in f.EssaiAffiches)
        {
            f.EssaiCommande(a.Cle);
            bool un = f.EssaiReglages.Allume(a.Cle) != avant[a.Cle] && f.EssaiAffiches.Where(x => x != a).All(x => f.EssaiReglages.Allume(x.Cle) == avant[x.Cle]) && Reglages.Lire().Allume(a.Cle) != avant[a.Cle];
            f.EssaiCommande(a.Cle);
            Voir($"{a.Cle} : bascule puis revient", un && f.EssaiAffiches.All(x => f.EssaiReglages.Allume(x.Cle) == avant[x.Cle]));
        }
        // Un petit bouton cliqué dans le jeu passe par Basculer : la page et le menu voient pareil.
        f.EssaiReglages = f.EssaiReglages.Basculer("atlas");
        Voir("petit bouton de l'Atlas : éteint partout, et son bouton reste", !f.EssaiReglages.Allume("atlas") && f.EssaiReglages.Tourne("atlas") && !f.EssaiReglages.Visible("atlas"));
        f.EssaiCommande("boutons");
        Voir("sans petits boutons, un affichage éteint ne regarde plus l'écran", !f.EssaiReglages.Tourne("atlas") && !f.EssaiReglages.Tourne("uniques") && f.EssaiReglages.Tourne("waystones"));
        f.EssaiCommande("boutons");
        f.EssaiCommande("atlas");
        f.EssaiReglages = f.EssaiReglages.Avec("rituel", false);
        f.EssaiCommande("rituel");
        Voir("rallumé même s'il était éteint des deux façons", f.EssaiReglages.Allume("rituel"));
        f.EssaiCommande("rituel");

        // Tout masquer, puis réafficher.
        string texte = File.ReadAllText(fichier);
        f.EssaiCommande("tout");
        Voir("tout masqué : rien ne se voit, rien ne regarde l'écran", f.EssaiAffiches.All(a => !f.EssaiReglages.Visible(a.Cle) && !f.EssaiReglages.Tourne(a.Cle)));
        Voir("masqué n'est pas enregistré : au lancement suivant, tout revient", !Reglages.Lire().ToutMasque && File.ReadAllText(fichier) == texte);
        f.Aller("Affichages");
        Rendre((FrameworkElement)f.Content, 1180, 1500, null, sortie + "-masque.png");
        f.EssaiCommande("tout");
        Voir("réaffiché à l'identique", f.EssaiAffiches.All(a => f.EssaiReglages.Allume(a.Cle) == avant[a.Cle]) && File.ReadAllText(fichier) == texte);

        // Les touches : Windows est remplacé par une liste, avec une combinaison déjà prise ailleurs.
        var prises = new Dictionary<int, Combinaison>();
        var ailleurs = new HashSet<Combinaison> { C("Ctrl+Alt+J"), C("Ctrl+Alt+F") };
        var ecoute = new Ecoute((id, c) => !ailleurs.Contains(c) && !prises.ContainsValue(c) && prises.TryAdd(id, c), id => prises.Remove(id));
        f.EssaiEcoute(ecoute);
        Voir("rien de tenu tant que ni le jeu ni le Compagnon n'est devant", prises.Count == 0);
        ecoute.Activer(true);
        Voir($"touches d'origine tenues : {string.Join(", ", prises.Select(p => p.Value.Nom + "=" + ecoute.Commande(p.Key)))}", prises.Count == 6 && ecoute.Refusees.SetEquals(["fenetre"]));
        void Dit(string cle, string? t, string attendu) { string d = f.EssaiTouche(cle, t is null ? null : C(t)); Voir($"{cle} <- {t ?? "aucune"} : {d}", d.Contains(attendu)); }
        Dit("rituel", "Ctrl+Alt+J", "autre programme");
        Dit("rituel", "Ctrl+Alt+R", "sert déjà");
        Dit("rituel", "Alt+1", "Rituel");
        Dit("atlas", "F6", "Attention");
        Dit("relire", null, "plus de touche");
        Voir("la touche enlevée n'est plus tenue", !prises.ContainsValue(C("Ctrl+Alt+R")) && prises.ContainsValue(C("Alt+1")));
        Dit("atlas", "Ctrl+Alt+R", "Atlas");
        Voir("gardées dans le fichier", Reglages.Lire().Touches is { Count: 3 } g && g["rituel"] == "Alt+1" && g["relire"] == "" && g["atlas"] == "Ctrl+Alt+R");
        Voir("une seule commande par touche", prises.Values.Distinct().Count() == prises.Count);
        Voir("la refuser ne change rien", f.EssaiTouche("menu", new(false, false, false, 'M')).Contains("tout seul") && Raccourcis.Effectives(f.EssaiReglages, Raccourcis.Actions)["menu"] == C("Ctrl+Alt+M"));
        f.Aller("Affichages");
        Rendre((FrameworkElement)f.Content, 1180, 1500, null, sortie + "-page.png");
        f.Aller("Affichages");
        Rendre((FrameworkElement)f.Content, 1180, 1100, null, sortie + "-modules.png");
        var menu = new MenuJeu();
        f.EssaiMenu(menu);
        Rendre((FrameworkElement)menu.Content, 330, 560, null, sortie + "-menu.png");
        f.EssaiCommande("tout");
        Rendre((FrameworkElement)menu.Content, 330, 560, null, sortie + "-menu-masque.png");
        f.EssaiCommande("tout");
        f.EssaiReglages = f.EssaiReglages with { Touches = [] };
        Voir("touches d'origine remises", prises.Count == 6 && prises.ContainsValue(C("Ctrl+Alt+R")) && !prises.ContainsValue(C("Alt+1")));
        ecoute.Activer(false);
        Voir("toutes rendues en quittant le jeu", prises.Count == 0);

        // La place du menu : retenue, et jamais hors du jeu.
        var ecran = new Box(0, 0, 2560, 1440);
        Voir("menu : place retenue, et ramené dans le jeu", MenuJeu.Placer(ecran, 1, [900, 300], 330, 500) == (900, 300) && MenuJeu.Placer(ecran, 1, [-1800, 5000], 330, 500) == (0, 940) && MenuJeu.Placer(ecran, 1, null, 330, 500) == (40, 200));

        // Le vrai Windows, avec une combinaison que personne n'utilise.
        using (var a = new System.Windows.Interop.HwndSource(0, 0, 0, 0, 0, "essai a", 0))
        using (var b = new System.Windows.Interop.HwndSource(0, 0, 0, 0, 0, "essai b", 0))
        {
            var rare = C("Ctrl+Alt+Maj+F23");
            var (e1, e2) = (Ecoute.Windows(a.Handle), Ecoute.Windows(b.Handle));
            bool libre = e2.Libre(rare);
            e1.Vouloir(new() { ["x"] = rare });
            e1.Activer(true);
            bool prise = !e2.Libre(rare);
            e1.Activer(false);
            Voir("Windows : libre, puis prise par une autre fenêtre, puis rendue", libre && prise && e2.Libre(rare));
        }

        // La vraie fenêtre du menu, hors de l'écran : jamais active, ni en s'ouvrant ni au clic.
        nint devant = GetForegroundWindow();
        menu.Ouvrir(new Box(-20000, -20000, 2560, 1440), 1, null);
        nint h = new System.Windows.Interop.WindowInteropHelper(menu).Handle;
        Voir($"menu ouvert ({menu.ActualWidth:0} x {menu.ActualHeight:0}) sans prendre la main, clic compris", GetForegroundWindow() == devant && !menu.IsActive && SendMessageW(h, 0x21, 0, 0) == 3);
        menu.Close();

        if (fonds.Length > 0) SuivreModules(fonds[0], sortie, Voir, l);
        l.Add(rates == 0 ? "TOUT EST BON" : $"{rates} RATÉS");
        File.WriteAllLines(sortie + ".txt", l);
        return rates;
    }

    // Les vrais modules sur une image fixe du jeu : combien de temps pour disparaître, puis revenir, et combien de regards entre les deux.
    private static void SuivreModules(string image, string sortie, Action<string, bool> voir, List<string> l)
    {
        var r = new Reglages();
        var affichage = new Affichage();
        affichage.Show();
        var tarifs = new Prix(() => r, () => false, _ => { });
        tarifs.Livre = Task.Run(async () => { using var ninja = new Poe2Pricer.Core.Market.NinjaClient(); return await ninja.PricesAsync(Poe2Pricer.Core.Market.NinjaClient.DefaultLeague(await ninja.LeaguesAsync())); }).GetAwaiter().GetResult();
        using var moteur = new Moteur(new Services(affichage, tarifs, () => r));
        affichage.Permis = c => r.Visible(c) && !moteur.Suspendu(c);
        affichage.BoutonPermis = c => r.BoutonsEnJeu && r.Tourne(c) && !moteur.Suspendu(c);
        int regards = 0;
        moteur.Jeu.Faux = () => { Interlocked.Increment(ref regards); return GameCapture.Stored(Images.Lire(image), null) with { ScreenBounds = new Box(-30000, -30000, 2560, 1440) }; };
        var fini = Task.Run(async () =>
        {
            async Task<int> Jusqua(Func<bool> c, int max = 9000) { var t = System.Diagnostics.Stopwatch.StartNew(); while (t.ElapsedMilliseconds < max) { if (await affichage.Dispatcher.InvokeAsync(c)) return (int)t.ElapsedMilliseconds; await Task.Delay(10); } return -1; }
            Task Changer(Reglages n) { r = n; return affichage.Dispatcher.InvokeAsync(() => { affichage.Actualiser(); moteur.Reveiller(); }).Task; }
            moteur.Demarrer();
            int vu = await Jusqua(() => affichage.Vus.Any(), 20000);
            string cle = await affichage.Dispatcher.InvokeAsync(() => affichage.Vus.FirstOrDefault() ?? "");
            await Jusqua(() => affichage.BoutonMontre, 4000);
            voir($"image du jeu : [{cle}] affiché après {vu} ms, petit bouton {affichage.Dispatcher.Invoke(() => affichage.BoutonMontre)}", vu >= 0);
            if (vu < 0) return;
            await Changer(r with { ToutMasque = true });
            bool bouton = await affichage.Dispatcher.InvokeAsync(() => affichage.BoutonMontre);
            int parti = await Jusqua(() => !affichage.Vus.Any());
            await Task.Delay(7000); // un module peut finir le regard commencé : le premier charge ses images
            int depart = regards;
            await Task.Delay(2500);
            voir($"tout masqué : petit bouton caché aussitôt, module arrêté en {parti} ms, puis {regards - depart} regard en 2,5 s", !bouton && parti >= 0 && regards == depart);
            await Changer(r with { ToutMasque = false });
            int retour = await Jusqua(() => affichage.Vus.Contains(cle));
            int bout = await Jusqua(() => affichage.BoutonMontre);
            voir($"réaffiché : revenu en {retour} ms, son petit bouton aussi ({bout} ms)", retour is >= 0 and < 1500 && bout >= 0);
            await Changer(r.Allumer(cle, false) with { BoutonsEnJeu = false });
            int eteint = await Jusqua(() => !affichage.Vus.Contains(cle) && !affichage.BoutonMontre);
            await Changer(r.Allumer(cle, true) with { BoutonsEnJeu = true });
            int rallume = await Jusqua(() => affichage.Vus.Contains(cle));
            bout = await Jusqua(() => affichage.BoutonMontre);
            voir($"[{cle}] seul : éteint en {eteint} ms, rallumé en {rallume} ms, petit bouton {bout} ms", eteint >= 0 && rallume is >= 0 and < 1500 && bout >= 0);
            await Changer(r with { BoutonsEnJeu = false });
            bool sans = await affichage.Dispatcher.InvokeAsync(() => !affichage.BoutonMontre && affichage.Vus.Contains(cle));
            await Changer(r with { BoutonsEnJeu = true });
            bout = await Jusqua(() => affichage.BoutonMontre);
            voir($"petits boutons éteints : l'affichage reste ({sans}), puis bouton de retour en {bout} ms", sans && bout >= 0);
        });
        var boucle = new System.Windows.Threading.DispatcherFrame();
        fini.ContinueWith(_ => boucle.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(boucle);
        if (fini.Exception is { } e) voir(e.ToString(), false);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint SendMessageW(nint h, uint m, nint a, nint b);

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
        foreach (var p in new[] { "Accueil", "Sessions", "Personnage", "Équipement", "Arbre", "Atlas", "Comparer", "Achats", "Bourse", "Filtre", "Builds", "Recherche", "Investir", "Affichages", "Réglages" })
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
    // Des images du jeu : les annonces du marché sont-elles bien lues, et essayées sur le personnage ?
    private static int EssaiMarche(string sortie, string[] images)
    {
        var rapport = new List<string>();
        // Des lignes d'objets, une par ligne du fichier : chacune, en capitales, doit revenir à l'identique.
        if (images is [var lignes0] && lignes0.EndsWith(".txt"))
        {
            var toutes = File.ReadAllLines(lignes0);
            int bon = 0, perdu = 0;
            foreach (var x in toutes)
            {
                string? lu = LecteurMarche.Relire(x.ToUpperInvariant());
                if (lu == x) bon++; else if (lu is null) { perdu++; rapport.Add("non lue : " + x); } else rapport.Add($"FAUX : {x} -> {lu}");
            }
            rapport.Insert(0, $"{toutes.Length} lignes : {bon} justes, {perdu} non lues, {toutes.Length - bon - perdu} fausses ; lexique {Lexique.Lire().Modeles.Length} modèles, {Lexique.Lire().Bases.Length} bases");
            File.WriteAllLines(sortie + ".txt", rapport);
            return 0;
        }
        var affichage = new Affichage();
        affichage.Show();
        var calculs = new Calculs();
        var perso = new Personnage(calculs);
        var services = new Services(affichage, new Prix(() => new Reglages(), () => false, _ => { }), () => new Reglages(), perso);
        int i = 0;
        var jeu = new Jeu { Faux = () => GameCapture.Stored(Images.Lire(images[Volatile.Read(ref i)])) with { ScreenBounds = new Box(-30000, -30000, 2560, 1440) } };
        var fini = Task.Run(async () =>
        {
            await perso.LireAsync();
            var module = new ModuleMarche(services);
            for (int k = 0; k < images.Length; k++)
            {
                Volatile.Write(ref i, k);
                module.Demander();
                await module.TourAsync(jeu);
                bool affiche = await affichage.Dispatcher.InvokeAsync(() => affichage.Cles.Contains("marche"));
                rapport.Add($"== {Path.GetFileName(images[k])} : {(module.Derniers.Length > 0 ? module.Derniers.Length + " annonces" : "rien")}, {module.Duree} ms, écart {module.Ecart(jeu.Image()!.Image):0.0}, affiché {affiche}");
                foreach (var r in module.Derniers)
                {
                    var a = r.Annonce;
                    rapport.Add($"[{a.Nom} | {a.Base} | {a.Type} | {a.Rarete}] niveau {a.Niveau} qualité {a.Qualite}{(a.Corrompu ? " corrompu" : "")} ; prix {a.Prix} ; vendeur {a.Vendeur} ; carte {a.Carte.Y}-{a.Carte.Bottom}");
                    foreach (var l in a.Lignes) rapport.Add($"    {l.Repere} {(l.Rune ? "rune " : l.Fixe ? "base " : "")}{l.Texte ?? "NON LUE : " + l.Brut}");
                    var (titre, _, lignes) = ModuleMarche.Presenter(r);
                    rapport.Add($"    -> {titre} : {string.Join(" ; ", lignes.Select(l => l.Texte))}");
                    if (r.Essai is { } c) rapport.Add("    " + string.Join(", ", new[] { "TotalDPS", "PhysicalMaximumHitTaken", "TotalEHP", "Life", "Armour", "Dex" }.Select(x => c.Valeurs.TryGetValue(x, out var v) ? $"{x} {v.Avant:0} -> {v.Apres:0} ({v.Apres - v.Avant:+0;-0;0})" : x + " ?")));
                }
                await affichage.Dispatcher.InvokeAsync(() =>
                {
                    affichage.Redessiner();
                    using var vue = GameCapture.Stored(Images.Lire(images[k]));
                    using var f = File.Create($"{sortie}-{k}.png");
                    new PngBitmapEncoder { Frames = { BitmapFrame.Create(affichage.Photo(vue)) } }.Save(f);
                });
                // La liste change (l'image suivante) : l'affichage doit s'effacer tout seul.
                if (module.Derniers.Length > 0 && k + 1 < images.Length)
                {
                    Volatile.Write(ref i, k + 1);
                    await module.TourAsync(jeu);
                    rapport.Add($"    écran suivant : {(await affichage.Dispatcher.InvokeAsync(() => affichage.Cles.Contains("marche")) ? "TOUJOURS AFFICHÉ" : "effacé")}");
                }
                module.Effacer();
                module = new(services);
            }
        });
        var boucle = new System.Windows.Threading.DispatcherFrame();
        fini.ContinueWith(_ => boucle.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(boucle);
        if (fini.Exception is { } e) rapport.Add(e.ToString());
        File.WriteAllLines(sortie + ".txt", rapport);
        return 0;
    }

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
        // COMPAGNON_VRAI : ouvrir le moteur soi-même, puis le refermer (essai avec la connexion du joueur, sur place).
        bool vrai = Environment.GetEnvironmentVariable("COMPAGNON_VRAI") is not null;
        if (vrai && !Task.Run(f.Perso.Calculs.OuvrirAsync).GetAwaiter().GetResult()) { File.WriteAllText(racine + ".txt", f.Perso.Calculs.Etat); return 1; }
        Task.Run(f.EssaiPrix).GetAwaiter().GetResult();
        try { return EssaiAchats(f, rapport, t, racine, ou, max, voulu); }
        finally { if (vrai) Task.Run(f.EssaiFermerAsync).GetAwaiter().GetResult(); }
    }

    private static int EssaiAchats(Fenetre f, List<string> rapport, System.Diagnostics.Stopwatch t, string racine, string ou, double max, string[] voulu)
    {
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
        // COMPAGNON_TAILLE : une autre taille de fenêtre, 1280x680 pour un écran 1080p à 150 %.
        if (fond is null && Environment.GetEnvironmentVariable("COMPAGNON_TAILLE")?.Split('x') is [var tl, var th]) (l, h) = (int.Parse(tl), int.Parse(th));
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
