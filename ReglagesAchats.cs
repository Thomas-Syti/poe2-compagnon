namespace Compagnon;

public sealed partial record Reglages
{
    // Page Achats : les derniers choix.
    public string AchatsOnglet { get; init; } = "Équipement";
    public bool AchatsPerso { get; init; } = true; // l'outil calcule les lignes ; faux : cases à cocher
    public decimal Budget { get; init; } = 2; // point de départ d'une page qui n'a pas encore le sien
    public string Devise { get; init; } = "divine";
    public Dictionary<string, BudgetGarde> Budgets { get; init; } = []; // Équipement, Investir, Waystones, ou un type de tablette ; « Tablettes » : le dernier écrit pour une tablette
    public BudgetGarde BudgetPour(string cle) => Budgets.TryGetValue(cle, out var b) || cle.EndsWith(" Tablet") && Budgets.TryGetValue("Tablettes", out b) ? b! : new(Budget, Devise);
    public Reglages AvecBudget(string cle, BudgetGarde b)
    {
        var d = new Dictionary<string, BudgetGarde>(Budgets) { [cle] = b };
        if (cle.EndsWith(" Tablet")) d["Tablettes"] = b;
        return this with { Budgets = d };
    }
    public string TabletteType { get; init; } = "Abyss Tablet";
    public Dictionary<string, int> TabletteMinimum { get; init; } = []; // par type : bonnes lignes au moins
    public string PlaceAchat { get; init; } = "Amulet";
    public string QualiteAchat { get; init; } = "Bonnes"; // sans compte : à quel point les pièces doivent convenir
    public string StuffPiece { get; init; } = "Helmet";
    public Dictionary<string, Dictionary<string, double>> StuffLignes { get; init; } = []; // par type de pièce : ligne -> minimum
    public int StuffManque { get; init; }
    public int StuffNiveau { get; init; }
    public string StuffNom { get; init; } = ""; // nom de l'objet ou de sa base, facultatif
    public FiltresAchat AchatFiltres { get; init; } = new(); // les deux recherches d'équipement
    public Dictionary<string, ChoixPerso> PersoChoix { get; init; } = []; // par place : ce que le joueur a changé au calcul
    public string PersoPriorite { get; init; } = "Équilibre";
    public string[] InvestirSans { get; init; } = []; // places laissées de côté par la page Investir
    public RechercheGardee[] RecherchesGardees { get; init; } = [];
}

public sealed record BudgetGarde(decimal Somme, string Devise);

// Les filtres du site qui valent pour toute la pièce : identifiant du site -> minimum et maximum, ou choix.
public sealed record FiltresAchat
{
    public Dictionary<string, double?[]> Bornes { get; init; } = [];
    public Dictionary<string, string> Options { get; init; } = [];
    public string Vendeur { get; init; } = "";
    public string Nom { get; init; } = ""; // nom de l'objet ou de sa base
    public decimal BudgetMini { get; init; } // dans la monnaie du budget
    public bool MemeMonnaie { get; init; } // seulement les prix écrits dans la monnaie du budget
    [System.Text.Json.Serialization.JsonIgnore] public int Nombre => Bornes.Count + Options.Count + (Vendeur != "" ? 1 : 0) + (Nom != "" ? 1 : 0) + (BudgetMini > 0 ? 1 : 0) + (MemeMonnaie ? 1 : 0);
}

// Ce que le joueur change au calcul de l'outil, pour une place.
public sealed record ChoixPerso
{
    public string[] Non { get; init; } = []; // lignes décochées
    public Dictionary<string, double> Minis { get; init; } = []; // lignes exigées : identifiant -> minimum
    public Dictionary<string, double> Maxis { get; init; } = [];
    public string[] Ajouts { get; init; } = []; // lignes ajoutées par le joueur, de toutes les familles du site
    public string[] Refus { get; init; } = []; // lignes que la pièce ne doit pas avoir
    public int Manque { get; init; } // combien de lignes exigées peuvent manquer
    public Dictionary<string, double> Garder { get; init; } = []; // Fire, Dexterity, Defense... -> minimum, 0 : décoché
}

public sealed record RechercheGardee(string Nom, string Piece, Dictionary<string, double> Lignes, int Manque, int Niveau, string Objet, FiltresAchat Filtres, decimal Budget, string Devise);
