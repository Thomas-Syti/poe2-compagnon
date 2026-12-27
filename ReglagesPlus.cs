namespace Compagnon;

public sealed partial record Reglages
{
    // Prix suivis : nom de l'objet -> prix en divines à la dernière alerte.
    public Dictionary<string, decimal> Suivis { get; init; } = [];
    public Veille[] Veilles { get; init; } = [];
    public AnnonceGardee[] Gardees { get; init; } = [];
    public bool Notifications { get; init; } = true;
    public bool Animations { get; init; } = true;

    // Des affichages tout choisis. null : ses propres choix.
    public static readonly (string Nom, string Dit, string[] Cles)[] Profils =
    [
        ("Conseillé", "Tout ce qui aide, sans rien écrire sur les objets", ["rituel", "uniques", "monnaies", "bases", "coffre", "waystones", "tablettes", "comparer", "marche", "atlas", "inventaire", "boutons"]),
        ("Discret", "Seulement quand vous survolez ou copiez un objet", ["uniques", "monnaies", "bases", "waystones", "tablettes", "comparer", "marche"]),
        ("Combat", "Rien tout seul : seulement Ctrl+C et le marché", ["comparer", "marche"]),
        ("Complet", "Tout, même les prix écrits sur les objets et l'arbre des talents", ["rituel", "uniques", "monnaies", "bases", "coffre", "waystones", "tablettes", "comparer", "marche", "atlas", "talents", "inventaire", "cases", "boutons"]),
    ];
    public string? ProfilActuel(IEnumerable<string> cles) { var l = cles.ToArray(); return Profils.FirstOrDefault(p => l.All(c => Allume(c) == p.Cles.Contains(c))).Nom; }
    public Reglages AvecProfil(string nom, IEnumerable<string> cles) { var p = Profils.First(x => x.Nom == nom); return cles.Aggregate(this with { ToutMasque = false }, (r, c) => r.Allumer(c, p.Cles.Contains(c))); }
}

// Une recherche refaite doucement par l'outil. Quoi : la place, ou le type de tablette. NoteVue : la meilleure déjà signalée.
public sealed record Veille(string Id, string Nom, string Genre, string Quoi, BudgetGarde Budget, bool Active = true, DateTime Derniere = default, double NoteVue = 0, string? Trouvee = null);

public sealed record AnnonceGardee(string Nom, string Quoi, string Prix, string Vendeur, string? Lien, string Resume, DateTime Quand);
