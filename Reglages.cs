using Poe2Pricer.Core;

namespace Compagnon;

// Enregistré à côté du programme (reglages.json) : supprimer le dossier supprime tout.
public sealed partial record Reglages
{
    public decimal PrendreDes { get; init; } = 30; // Rituel, en exalts
    public decimal AVoirDes { get; init; } = 8;
    public decimal UniqueDes { get; init; } = 14; // uniques : à vendre à partir de, en exalts (environ 1 chaos)
    public bool ImportAuto { get; init; } = true; // reprendre le personnage au lancement du jeu
    public bool FenetreAuLancement { get; init; } = true;
    public double[]? Fenetre { get; init; } // place de la fenêtre : x, y, largeur, hauteur
    public bool FermerAvecJeu { get; init; } = true;
    public string Notes { get; init; } = "";
    public int FiltreNiveau { get; init; } = 4; // 2 : Semi-Strict ... 5 : Uber Strict
    public bool FiltreAuto { get; init; } // le refaire avec les prix à chaque lancement du jeu
    public string? Ligue { get; init; } // null : la ligue du moment
    public Dictionary<string, string[]> LignesTablettes { get; init; } = []; // par type de tablette ; absent : les lignes conseillées
    public Dictionary<string, string[]> LignesTablettesAvant { get; init; } = []; // ses choix d'avant, gardés de côté
    public bool TablettesConseillees { get; init; } // les lignes conseillées ont remplacé une fois ses anciens choix
    public Dictionary<string, string> PlansAtlas { get; init; } = []; // arbre -> ordre suivi
    public bool GuideALaLettre { get; init; } // page Build : suivre le guide même s'il fait perdre du DPS
    // Recherche de waystones : page Recherche et page Achats.
    public Dictionary<string, int> WaystoneMinis { get; init; } = new() { ["Monster Effectiveness"] = 40 };
    public string[] WaystoneSauf { get; init; } = [];
    public bool WaystoneToutes { get; init; } = true;
    public int WaystoneTier { get; init; } = 15;
    public int WaystoneRetours { get; init; }

    public string? GuideChoisi { get; init; } // le fichier .build à suivre ; null : celui qui ressemble le plus au personnage
    public string[] ModulesEteints { get; init; } = [];

    public bool PrixSurCases { get; init; } // écrire les prix sur les cases de l'inventaire et des onglets : cache les icônes, donc éteint
    public bool TalentsEnJeu { get; init; } // numéros posés sur l'arbre des talents du jeu : au choix du joueur

    public string[] Masques { get; init; } = []; // affichages éteints par leur bouton dans le jeu ; le module, lui, tourne

    // L'affichage est-il allumé ? Deux sont éteints au départ : les prix sur les cases et l'arbre des talents.
    public bool Montre(string cle) => cle == "cases" ? PrixSurCases : cle == "talents" ? TalentsEnJeu : !Masques.Contains(cle);
    public Reglages Basculer(string cle) => cle == "cases" ? this with { PrixSurCases = !PrixSurCases } : cle == "talents" ? this with { TalentsEnJeu = !TalentsEnJeu } : this with { Masques = Masques.Contains(cle) ? [.. Masques.Where(m => m != cle)] : [.. Masques, cle] };

    public bool Actif(string cle) => !ModulesEteints.Contains(cle);
    public Reglages Avec(string cle, bool actif) => this with { ModulesEteints = [.. ModulesEteints.Where(m => m != cle), .. actif ? [] : new[] { cle }] };

    private static string Fichier => Path.Combine(AppContext.BaseDirectory, "reglages.json");

    public static Reglages Lire()
    {
        try { return Conseiller(File.Exists(Fichier) ? JsonFiles.Read<Reglages>(Fichier) : new()); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { return new(); }
    }

    // Les lignes conseillées remplacent une seule fois celles déjà cochées ; ensuite, ses choix passent toujours avant.
    private static Reglages Conseiller(Reglages r) => r.TablettesConseillees ? r : r with { TablettesConseillees = true, LignesTablettesAvant = r.LignesTablettes.Count > 0 ? r.LignesTablettes : r.LignesTablettesAvant, LignesTablettes = [] };

    public void Ecrire()
    {
        try { JsonFiles.Write(Fichier, this); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("réglages non enregistrés : " + e.Message); }
    }
}
