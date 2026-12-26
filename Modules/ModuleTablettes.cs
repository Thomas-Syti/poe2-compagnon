using System.Windows.Media;
using Poe2Pricer.Core.Market;
using Poe2Pricer.Core.Tablets;

namespace Compagnon.Modules;

// Prix courant d'une tablette de ce type et de cette rareté, et les lignes que les joueurs
// recherchent : poe.ninja ne connaît pas le prix d'une ligne précise.
public sealed class ModuleTablettes(Services s) : ModuleInfobulle(s)
{
    public override string Cle => "tablettes";
    public override string Nom => "Prix des tablettes";
    public override string Aide => "Passez la souris sur une tablette : prix courant et lignes recherchées.";

    // Début du texte de la ligne dans la liste du jeu, et sa traduction.
    private static readonly (string Debut, string Texte)[] Recherchees =
    [
        ("Ritual Altars in Map allow rerolling Favours", "Reroll Favours en plus"),
        ("Ritual Favours in Map have", "plus de chances d'Omens"),
        ("Unstable Breaches in Map spawn", "Rare Monsters en plus (Breach)"),
        ("#% increased Effectiveness of Rare Breach", "Rare Breach Monsters Effectiveness"),
        ("Map has # additional random Modifier", "Map Modifier en plus"),
        ("Map has #% increased number of Rare Monsters", "Rare Monsters"),
        ("#% increased Rarity of Items found in Map", "Item Rarity"),
        ("#% increased Quantity of Waystones found", "Waystone Quantity"),
        ("Monsters have #% increased Effectiveness", "Monster Effectiveness"),
        ("Map contains an additional Abyss", "Additional Abyss"),
        ("Map has #% chance to contain four additional Abysses", "chance de 4 Abysses en plus"),
        ("#% increased chance for Abyssal monsters", "Abyssal Modifiers"),
        ("Abyss Pits in Map are twice", "Abyss Pits : récompenses doublées"),
        ("Abysses in Map have #% increased chance to lead", "Abyssal Depths"),
        ("Delirium Encounters in Map are", "Unique Bosses (Delirium)"),
        ("#% increased Stack size of Simulacrum", "Simulacrum Splinters"),
        ("Expeditions have +#% Surpassing chance to contain an additional Verisium", "Verisium Remnant en plus"),
    ];

    public static bool EstRecherchee(string texte) => Recherchees.Any(r => texte.StartsWith(r.Debut, StringComparison.OrdinalIgnoreCase));

    private static TabletKind? Genre(Infobulle i) => i.Titre.Append(string.Join(" ", i.Titre)).Select(TabletMods.KindOf).FirstOrDefault(k => k is not null);

    protected override Action<DrawingContext>? Rapide(Infobulle i, PriceBook livre)
    {
        if (Genre(i) is not { } genre) return null;
        var (titre, couleur, _) = Courant(genre, i, livre);
        return dc => Panneau(dc, i, titre, couleur, []);
    }

    private (string Titre, Brush Couleur, string Variante) Courant(TabletKind genre, Infobulle i, PriceBook livre)
    {
        string variante = i.Genre switch { "rare" => "Rare", "magic" => "Magic", "unique" => "Unique", _ => "Normal" };
        string titre = genre.Name.ToUpperInvariant() + " : ";
        if (livre.Uniques.FirstOrDefault(u => u.Genre == "PrecursorTablets" && u.Nom == genre.Name && u.Variante == variante) is not { } prix)
            return (titre + "prix inconnu", Trait.Bleu, variante);
        var p = new Price(prix.Divine, livre.ExaltedPerDivine, prix.Annonces, "") { ChaosPerDivine = livre.ChaosPerDivine };
        return (titre + "environ " + Conseil.Ecrire(p), p.Thin ? Trait.Mauve : p.Exalted >= S.Reglages.UniqueDes ? Trait.Vert : Trait.Gris, variante);
    }

    protected override async Task<Action<DrawingContext>?> VoirAsync(Infobulle i, PriceBook livre)
    {
        if (Genre(i) is null) return null;
        TabletReading? lue = null;
        foreach (var lignes in await i.Corps())
            if (TabletTooltip.Parse(lignes) is { } r)
                lue = lue is null ? r : r.Kind == lue.Kind ? lue.Merge(r) : lue;
        if (lue is null) return null;

        var details = new List<(string, Brush)>();
        var bonnes = lue.Mods.Select(m => (m, Quoi: Recherchees.FirstOrDefault(r => m.Mod.Text.StartsWith(r.Debut, StringComparison.OrdinalIgnoreCase)).Texte)).Where(x => x.Quoi is not null).ToArray();
        details.AddRange(bonnes.Select(b => ($"★ {b.Quoi}{(b.m.Value is { } v ? $" ({v}{(b.m.Mod.Text.Contains("#%") ? " %" : "")})" : "")}", (Brush)Trait.Vert)));
        if (lue.Uses is { } u && u < 10) details.Add(($"{u} utilisation{(u > 1 ? "s" : "")} restante{(u > 1 ? "s" : "")} : elle vaut moins", Trait.Or));
        if (bonnes.Length >= 2) details.Add(("Peut valoir plus : comparez sur le marché", Trait.Or));
        if (lue.Unidentified) details.Add(("Non identifiée", Trait.Bleu));
        var (titre, couleur, variante) = Courant(lue.Kind, i, livre);
        Dire($"{titre} ({variante}) ; " + string.Join(" ; ", details.Select(d => d.Item1)));
        return dc => Panneau(dc, i, titre, couleur, details);
    }
}
