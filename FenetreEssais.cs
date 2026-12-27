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
