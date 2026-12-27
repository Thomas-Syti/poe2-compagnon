using System.Runtime.InteropServices;
using System.Windows.Input;

namespace Compagnon;

// Une combinaison de touches, écrite « Ctrl+Alt+S » dans les réglages.
public readonly record struct Combinaison(bool Ctrl, bool Alt, bool Maj, uint Touche)
{
    // Code de Windows, nom enregistré, nom affiché.
    private static readonly (uint Vk, string Code, string Nom)[] Noms = [.. Lister()];
    private static IEnumerable<(uint, string, string)> Lister()
    {
        for (uint c = 'A'; c <= 'Z'; c++) yield return (c, ((char)c).ToString(), ((char)c).ToString());
        for (uint c = '0'; c <= '9'; c++) yield return (c, ((char)c).ToString(), ((char)c).ToString());
        for (uint i = 1; i <= 24; i++) yield return (0x6F + i, "F" + i, "F" + i);
        for (uint i = 0; i <= 9; i++) yield return (0x60 + i, "Pave" + i, "Pavé " + i);
        foreach (var x in new (uint, string, string)[] { (0x6A, "PaveFois", "Pavé *"), (0x6B, "PavePlus", "Pavé +"), (0x6D, "PaveMoins", "Pavé -"), (0x6E, "PavePoint", "Pavé ."), (0x6F, "PaveDivise", "Pavé /"),
            (0x20, "Espace", "Espace"), (0x2D, "Inser", "Inser"), (0x24, "Debut", "Début"), (0x23, "Fin", "Fin"), (0x21, "PageHaut", "Page haut"), (0x22, "PageBas", "Page bas"), (0x25, "Gauche", "Gauche"), (0x26, "Haut", "Haut"), (0x27, "Droite", "Droite"), (0x28, "Bas", "Bas"), (0x13, "Pause", "Pause") }) yield return x;
        // Ponctuation : son dessin dépend du clavier.
        foreach (uint v in new uint[] { 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE, 0xDF, 0xE2 }) yield return (v, "x" + v.ToString("X2"), (MapVirtualKeyW(v, 2) & 0x7FFF) is > 32 and var c ? char.ToUpper((char)c).ToString() : "touche " + v.ToString("X2"));
    }

    private string Avant => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Maj ? "Maj+" : "");
    private string Chercher(bool code) { uint t = Touche; var n = Noms.FirstOrDefault(x => x.Vk == t); return Avant + (code ? n.Code : n.Nom); }
    public string Ecrire() => Chercher(true);
    public string Nom => Chercher(false);
    public uint Modificateurs => 0x4000 | (Alt ? 1u : 0) | (Ctrl ? 2u : 0) | (Maj ? 4u : 0); // 0x4000 : pas de répétition si on garde appuyé
    public bool Fonction => Touche is >= 0x70 and <= 0x87;
    private bool Lettre => Touche is >= 'A' and <= 'Z' or >= '0' and <= '9' or >= 0xBA and <= 0xE2;

    public static Combinaison? Lire(string? t)
    {
        if (string.IsNullOrWhiteSpace(t)) return null;
        var m = t.Split('+', StringSplitOptions.TrimEntries);
        var avant = m[..^1];
        if (avant.Any(x => x is not ("Ctrl" or "Alt" or "Maj")) || avant.Distinct().Count() != avant.Length) return null;
        var n = Noms.FirstOrDefault(x => x.Code == m[^1]);
        if (n.Code is null) return null;
        var c = new Combinaison(avant.Contains("Ctrl"), avant.Contains("Alt"), avant.Contains("Maj"), n.Vk);
        return c.Refus() is null ? c : null;
    }

    // Ce que le joueur vient de taper dans la case ; null tant qu'il n'appuie que sur Ctrl, Alt ou Maj.
    public static Combinaison? Depuis(Key k, ModifierKeys m)
    {
        if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None or Key.DeadCharProcessed or Key.ImeProcessed) return null;
        return new(m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Alt), m.HasFlag(ModifierKeys.Shift), (uint)KeyInterop.VirtualKeyFromKey(k));
    }

    // Pourquoi cette combinaison ne peut pas servir ; null : elle convient.
    public string? Refus()
    {
        uint t = Touche;
        if (!Noms.Any(n => n.Vk == t)) return "Cette touche ne peut pas servir de raccourci.";
        if (Ctrl && !Alt && !Maj && Touche is ('C' or 'V' or 'X' or 'A' or 'F')) return $"{Nom} sert déjà à copier, coller ou chercher, dans le jeu comme ailleurs.";
        if (Alt && !Ctrl && Touche == 0x73) return "Alt+F4 ferme les fenêtres.";
        if (!Ctrl && !Alt && !Maj && !Fonction) return $"« {Nom} » tout seul ne marcherait plus dans le jeu. Ajoutez Ctrl, Alt ou Maj.";
        return null;
    }

    // Elle convient, mais il faut le savoir.
    public string? Avertissement()
    {
        if (Fonction && !Ctrl && !Alt && !Maj) return $"Attention : le jeu ne recevra plus {Nom} tant que le Compagnon est ouvert." + (Touche == 0x7B ? " Steam s'en sert aussi pour ses captures." : "");
        if (Maj && !Ctrl && !Alt && Lettre) return $"Attention : vous ne pourrez plus taper {Nom} dans le chat du jeu.";
        return null;
    }

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint genre);
}

public sealed record Commande(string Cle, string Nom, string Aide, string Origine = "");

public static class Raccourcis
{
    // Une touche d'origine seulement pour les plus utiles.
    public static readonly Commande[] Actions =
    [
        new("marche-lire", "Comparer dans le marché", "Marché du jeu ouvert : compare les annonces affichées avec ce que vous portez. Une deuxième fois : efface.", "Ctrl+Alt+C"),
        new("tout", "Tout masquer, tout réafficher", "Cache tout ce que le Compagnon montre en jeu, puis le remet comme vous l'aviez choisi.", "Ctrl+Alt+H"),
        new("menu", "Menu en jeu", "Un petit panneau posé sur le jeu, avec un interrupteur par affichage.", "Ctrl+Alt+M"),
        new("fenetre", "Fenêtre du Compagnon", "La montrer ou la ranger.", "Ctrl+Alt+F"),
        new("chercher", "Recherche rapide", "Ouvre l'outil sur sa recherche : prix d'un objet, page, réglage. Dans l'outil : Ctrl+K.", "Ctrl+Alt+K"),
        new("relire", "Relire l'écran", "Si un prix ou un conseil vous paraît faux.", "Ctrl+Alt+R"),
        new("capture", "Capture avec les étiquettes", "Copie l'écran du jeu avec les affichages du Compagnon. Collez ensuite avec Ctrl+V.", "Ctrl+Alt+S"),
    ];

    private static readonly Dictionary<string, string> Courts = new()
    {
        ["rituel"] = "Rituel", ["uniques"] = "Uniques", ["monnaies"] = "Omens, monnaies, gemmes", ["bases"] = "Ceintures normales", ["coffre"] = "Coffre, onglets spéciaux", ["waystones"] = "Waystones", ["tablettes"] = "Tablettes",
        ["comparer"] = "Comparer (Ctrl+C)", ["marche"] = "Gains et pertes dans le marché", ["atlas"] = "Points d'Atlas", ["talents"] = "Arbre des talents", ["inventaire"] = "Inventaire et totaux",
    };

    // Tous les affichages de cette version, d'après la vraie liste des modules.
    public static Commande[] Affichages(IEnumerable<Module> modules) =>
        [.. modules.Select(m => new Commande(m.Cle, Courts.GetValueOrDefault(m.Cle, m.Nom), m.Aide)),
            new("cases", "Prix écrits sur les objets", "Dans le coffre et l'inventaire, sur chaque case. Éteint, le total reste affiché dessous."),
            new("boutons", "Petits boutons en jeu", "Les boutons allumé/éteint posés sur le Rituel, l'Atlas, les talents et le coffre.")];

    // La touche de chaque commande. Un choix du joueur passe avant une touche d'origine.
    public static Dictionary<string, Combinaison> Effectives(Reglages r, IEnumerable<Commande> commandes)
    {
        var l = new Dictionary<string, Combinaison>();
        var toutes = commandes.ToArray();
        foreach (var c in toutes) if (r.Touches.TryGetValue(c.Cle, out var t) && Combinaison.Lire(t) is { } k && !l.ContainsValue(k)) l[c.Cle] = k;
        foreach (var c in toutes) if (!r.Touches.ContainsKey(c.Cle) && Combinaison.Lire(c.Origine) is { } k && !l.ContainsValue(k)) l[c.Cle] = k;
        return l;
    }
}

// Les raccourcis demandés à Windows. Rien n'est surveillé : Windows prévient, et seulement pour ces
// combinaisons. Rendues dès que ni le jeu ni le Compagnon ne sont devant.
public sealed class Ecoute(Func<int, Combinaison, bool> prendre, Action<int> rendre)
{
    private const int Premier = 100, Essai = 99;
    private readonly Dictionary<int, string> tenues = [];
    private Dictionary<string, Combinaison> voulues = [];
    public HashSet<string> Refusees { get; } = []; // prises par un autre programme
    public bool Active { get; private set; }

    public static Ecoute Windows(nint h) => new((id, c) => RegisterHotKey(h, id, c.Modificateurs, c.Touche), id => UnregisterHotKey(h, id));

    public void Vouloir(Dictionary<string, Combinaison> v) { bool a = Active; Activer(false); voulues = v; Activer(a); }

    public void Activer(bool oui)
    {
        if (oui == Active) return;
        Active = oui;
        foreach (int id in tenues.Keys) rendre(id);
        tenues.Clear();
        if (!oui) return;
        var avant = Refusees.ToArray();
        Refusees.Clear();
        int n = Premier;
        foreach (var (cle, c) in voulues)
            if (prendre(n, c)) tenues[n++] = cle;
            else if (Refusees.Add(cle) && !avant.Contains(cle)) Journal.Noter($"raccourci {c.Nom} ({cle}) : déjà pris par un autre programme");
    }

    // La combinaison est-elle libre ? Prise puis rendue aussitôt.
    public bool Libre(Combinaison c)
    {
        if (tenues.Any(t => voulues[t.Value] == c)) return true;
        if (!prendre(Essai, c)) return false;
        rendre(Essai);
        return true;
    }

    public string? Commande(int id) => tenues.GetValueOrDefault(id);

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint h, int id);
}
