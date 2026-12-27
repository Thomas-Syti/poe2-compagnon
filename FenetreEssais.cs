namespace Compagnon;

// Essais des nouveautés, sans jeu ni affichage.
public sealed partial class Fenetre
{
    public Poe2Pricer.Core.Market.PriceBook? EssaiLivre => prix?.Livre;
    public void EssaiOuvrirRapide(string q) => OuvrirRapide(q);

    public string[] EssaiRapide()
    {
        var dits = new List<string>();
        void V(string nom, bool ok) => dits.Add((ok ? "bon  " : "FAUX ") + nom);
        string[] Q(string q) { question!.Text = q; Proposer(); return [.. proposees.Select(p => p.Nom)]; }
        V("rapide : sans accent", !Calculs.Present || Q("equip").Any(n => n == "Équipement"));
        V("rapide : le prix d'un objet, au début de son nom", Q("dominus").FirstOrDefault() == "Dominus' Grasp");
        V("rapide : type de tablette", Q("ritual tab").Contains("Chercher : Ritual Tablet"));
        V("rapide : interrupteur", Q("affichage waystones").Any(n => n.StartsWith("Affichage : Waystones")));
        V("rapide : rien trouvé", Q("zzzzzz").Length == 0);
        V("rapide : vide, les gestes courants", Q("") is { Length: >= 5 });
        // Chaque page proposée existe et s'ouvre.
        FermerRapide();
        foreach (var t in Choses().Where(t => t.Allume is null && !t.Nom.StartsWith("Copier") && !t.Nom.StartsWith("Refaire") && !t.Nom.StartsWith("Relire") && !t.Nom.StartsWith("Mettre")).ToArray())
            try { t.Faire(); } catch (Exception e) { V($"ouvrir « {t.Nom} » : {e.Message}", false); }
        V("toutes les destinations s'ouvrent", true);

        var cles = Affiches.Select(a => a.Cle).ToArray();
        foreach (var (nom, _, _) in Reglages.Profils) V($"profil {nom}", reglages.AvecProfil(nom, cles).ProfilActuel(cles) == nom && (reglages with { ToutMasque = true }).AvecProfil(nom, cles) is { ToutMasque: false });
        V("profil Combat puis Conseillé : tout revient", reglages.AvecProfil("Combat", cles).AvecProfil("Conseillé", cles).ProfilActuel(cles) == "Conseillé");
        V("profil : un changement à la main n'est plus un profil", reglages.AvecProfil("Conseillé", cles).Allumer("cases", true).ProfilActuel(cles) is null);

        V("prix suivis : 20 % et plus seulement", Bouges(new Dictionary<string, decimal> { ["a"] = 1, ["b"] = 1, ["c"] = 1, ["d"] = 1 }, n => n switch { "a" => 1.19m, "b" => 1.21m, "c" => 0.79m, _ => null }) is [{ Nom: "b" }, { Nom: "c" }]);
        var d0 = new DateTime(2026, 1, 1, 12, 0, 0);
        Veille W(string id, int ilYA, bool active = true) => new(id, id, "Tablettes", "x", new(1, "chaos"), active, d0.AddMinutes(-ilYA));
        V("veille : la plus ancienne d'abord", AFaire([W("a", 40), W("b", 90), W("c", 200, false)], d0, d0.AddHours(-1))?.Id == "b");
        V("veille : pas deux en moins de 10 minutes", AFaire([W("a", 90)], d0, d0.AddMinutes(-5)) is null);
        V("veille : pas la même en moins de 30 minutes", AFaire([W("a", 20)], d0, d0.AddHours(-1)) is null);
        return [.. dits];
    }

    // Une veille qui trouve mieux, une pause demandée par le site, des titres mal lus, le point faible : sans site ni jeu.
    public async Task<string[]> EssaiSimulationsAsync()
    {
        var dits = new List<string>();
        void V(string nom, bool ok) => dits.Add((ok ? "bon  " : "FAUX ") + nom);
        foreach (var t in new[] { "WAYSTONE (TIER 15)", "WAYSTONEÅTIER 15)", "WAYSTONE _(TIER 15)", "WAYSTONE (IER 15)" }) V($"titre de waystone lu : {t}", Poe2Pricer.Core.Waystones.WaystoneTooltip.IsTitle(t));
        V("titre : une autre pierre n'est pas une waystone", !Poe2Pricer.Core.Waystones.WaystoneTooltip.IsTitle("BLACKSMITH'S WHETSTONE") && !Poe2Pricer.Core.Waystones.WaystoneTooltip.IsTitle("GREATER STONE RUNE"));
        var avant = Modules.ModuleWaystones.Faible;
        const string crit = "map_monsters_critical_strike_chance_+%", feu = "map_monsters_%_all_damage_to_gain_as_fire";
        Modules.ModuleWaystones.Faible = null;
        V("danger sans personnage : comme avant", Modules.ModuleWaystones.Avis(crit, 150).Risque == 1 && Modules.ModuleWaystones.Avis(crit, 220).Risque == 2);
        Modules.ModuleWaystones.Faible = ("Physical", 3988);
        V("point faible Physical : les critiques montent, pas le Fire", Modules.ModuleWaystones.Avis(crit, 150) is { Risque: 2, Texte: var d } && d.Contains("point faible") && Modules.ModuleWaystones.Avis(feu, 25).Risque == 1);
        Modules.ModuleWaystones.Faible = ("Fire", 3000);
        V("point faible Fire : le Fire monte", Modules.ModuleWaystones.Avis(feu, 25).Risque == 2);
        Modules.ModuleWaystones.Faible = avant;
        Session.EssaiLigne("2026/12/27 12:00:00 1 abc [INFO Client 1] : Essai (Master at Arms) is now level 94");
        Session.EssaiLigne("2026/12/27 12:00:01 1 abc [INFO Client 1] @From Ami: Essai (x) is now level 99 haha");
        V("niveau annoncé par le jeu, pas par un message", Session.NiveauDe("Essai") == 94);

        if (!Calculs.Compte) return [.. dits];
        string ou = Directory.CreateTempSubdirectory("veille").FullName, ancien = Environment.GetEnvironmentVariable("COMPAGNON_ANNONCES") ?? "";
        Environment.SetEnvironmentVariable("COMPAGNON_ANNONCES", ou);
        try
        {
            void Stock(params (int Chaos, string[] Lignes)[] l) => File.WriteAllText(Path.Combine(ou, "st-Belt.json"), new System.Text.Json.Nodes.JsonObject { ["league"] = "Essai", ["listings"] = new System.Text.Json.Nodes.JsonArray([.. l.Select((x, i) => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["seller"] = "v" + i, ["price"] = new System.Text.Json.Nodes.JsonObject { ["amount"] = (double)x.Chaos, ["currency"] = "chaos" }, ["item"] = "Rarity: Rare\nEssai\nRitual Tablet\nImplicits: 1\nAdds\n10 uses remaining\n" + string.Join("\n", x.Lignes) })]) }.ToJsonString());
            string[] moyenne = ["Rerolling Favours at Ritual Altars in Map costs 20% reduced Tribute", "8% increased Rarity of Items found in Map"], forte = ["Ritual Favours in Map have 68% increased chance to be Omens", "Map has 20% increased Monster Rarity", "12% increased Rarity of Items found in Map"];
            courante = "Sessions";
            async Task Tour() { Changer(reglages with { Veilles = [.. reglages.Veilles.Select(v => v with { Derniere = default })] }); await FaireAsync(reglages.Veilles[0]); }
            Stock((4, moyenne));
            Changer(reglages with { Veilles = [new("e", "Ritual Tablet", "Tablettes", "Ritual Tablet", new(5, "chaos"))] });
            await Tour();
            V("veille : première annonce signalée", prevenus.Count == 1 && reglages.Veilles[0].Trouvee is not null);
            await Tour();
            V("veille : la même n'est pas signalée deux fois", prevenus.Count == 1);
            Stock((4, moyenne), (3, forte));
            await Tour();
            V("veille : une meilleure est signalée", prevenus.Count == 2 && reglages.Veilles[0].Trouvee!.Contains("3 chaos"));
            Changer(reglages with { Notifications = false });
            Stock((4, moyenne), (1, forte));
            await Tour();
            V("notifications éteintes : trouvée, mais en silence", prevenus.Count == 2 && reglages.Veilles[0].Trouvee!.Contains("1 chaos"));

            var dit = new List<string>();
            var lignes = Tablettes.Lignes("Ritual Tablet").Where(l => l.Bonne).ToArray();
            File.WriteAllText(Path.Combine(ou, "attente.txt"), "1");
            var r = await tablettes.ChercherAsync("Ritual Tablet", lignes, 2, 80, dit.Add);
            V("pause courte du site : comptée, puis la recherche reprend", dit.Any(x => x.Contains("attendre encore 3 s")) && r.Length == 2);
            File.WriteAllText(Path.Combine(ou, "attente.txt"), "600");
            string faute = "";
            try { await new Stuff(calculs).ChercherAsync(Stuff.Type("Ring"), new Dictionary<string, double>(), 0, 0, 80, new(new()), dit.Add); } catch (ErreurCalcul e) { faute = e.Message; }
            V("pause longue : dite en clair, en minutes", faute.Contains("pause de 11 minutes"));
            using var stop = new CancellationTokenSource();
            File.WriteAllText(Path.Combine(ou, "attente.txt"), "200");
            stop.CancelAfter(1500);
            faute = "";
            var chrono = System.Diagnostics.Stopwatch.StartNew();
            try { await new Waystones(calculs) { Arret = stop.Token }.ChercherAsync(15, new Dictionary<string, int>(), 0, [], 80, dit.Add); } catch (ErreurCalcul e) { faute = e.Message; }
            V("arrêter pendant la pause : tout de suite", faute.Contains("arrêtée") && chrono.Elapsed.TotalSeconds < 6);
        }
        finally { Environment.SetEnvironmentVariable("COMPAGNON_ANNONCES", ancien.Length > 0 ? ancien : null); Directory.Delete(ou, true); }
        return [.. dits];
    }

    // Import, redémarrage, nouvel import, import raté, deux personnages, retour en arrière. modele : un vrai build.
    public static async Task<string[]> EssaiPersonnagesAsync(string modele)
    {
        var dits = new List<string>();
        void V(string nom, bool ok) => dits.Add((ok ? "bon  " : "FAUX ") + "personnage : " + nom);
        string xml = await File.ReadAllTextAsync(modele), autre = xml.Replace("level=\"92\"", "level=\"91\"");
        string Nom(string n) => n + ".xml";
        foreach (var n in new[] { "Essai A", "Essai B", "Essai C" }) Personnages.Remettre(Nom(n), null);
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "personnages"))) Directory.Delete(Path.Combine(AppContext.BaseDirectory, "personnages"), true);
        var calculs = new Calculs();
        async Task Importer(string texte, string nom)
        {
            string? avant = null;
            var p = await Import.PersonnageAsync(texte, nom, x => { avant = Personnages.Texte(x); Personnages.Garder(x); });
            await OuvrirVerifieAsync(calculs, new Personnage(calculs), p.Fichier, avant, Personnages.Dernier());
            Personnages.Retenir(p.Fichier, true);
        }
        await Importer(xml, "Essai A");
        V("importé, et rouvert au prochain lancement", Personnages.Dernier() == Nom("Essai A") && (DateTime.Now - Personnages.Date(Nom("Essai A"))).TotalMinutes < 1);
        string bon = Personnages.Texte(Nom("Essai A"))!;
        await Importer(autre, "Essai A");
        V("nouvel import : l'ancienne version est gardée", Personnages.Versions(Nom("Essai A")) is [var v, ..] && File.ReadAllText(v.Fichier) == bon && Personnages.Texte(Nom("Essai A")) != bon);
        string actuel = Personnages.Texte(Nom("Essai A"))!;
        foreach (var (quoi, mauvais) in new[] { ("code coupé", "eNrtXVt32ziSfs"), ("texte au hasard", "bonjour"), ("build sans rien dedans", "<PathOfBuilding2><Build level=\"5\" className=\"Rien\"/></PathOfBuilding2>") })
        {
            string? faute = null;
            try { await Importer(mauvais, "Essai A"); } catch (ErreurCalcul e) { faute = e.Message; }
            V($"import raté ({quoi}) : le bon reste", faute is not null && Personnages.Texte(Nom("Essai A")) == actuel && Personnages.Dernier() == Nom("Essai A"));
        }
        var p2 = new Personnage(calculs);
        await p2.LireAsync();
        V("après l'échec, le bon est de nouveau ouvert", p2.Niveau == 91 && p2.V("Life") > 1000);
        await Importer(xml, "Essai B");
        V("deux personnages", Personnages.Tous().Contains(Nom("Essai A")) && Personnages.Dernier() == Nom("Essai B"));
        Personnages.Retenir(Nom("Essai A"), false);
        V("celui qu'on choisit revient au lancement suivant", Personnages.Dernier() == Nom("Essai A"));
        for (int i = 0; i < 16; i++) { Personnages.Remettre(Nom("Essai C"), "version " + i); Personnages.Garder(Nom("Essai C")); }
        V("douze versions au plus, les plus récentes", Personnages.Versions(Nom("Essai C")) is { Length: 12 } l && File.ReadAllText(l[0].Fichier) == "version 15");
        foreach (var n in new[] { "Essai A", "Essai B", "Essai C" }) Personnages.Remettre(Nom(n), null);
        V("fichier disparu : on prend le plus récent, ou aucun", Personnages.Dernier() is not { } d || !d.StartsWith("Essai"));
        if (Personnages.Dernier() is { } reste) await calculs.AppelerAsync("build_open", new() { ["path"] = reste, ["discard_unsaved"] = true });
        File.Delete(Path.Combine(AppContext.BaseDirectory, "personnages.json"));
        return [.. dits];
    }
}
