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

    // Les lignes recherchées, d'après les guides de la 1.0 (games.gg, aoeah, cfnboost, guides-factory, décembre 2026).
    // Type (null : toutes les tablettes), début du texte dans la liste du jeu, traduction, poids : 3 premier choix,
    // 2 bonne, 1 petit plus. Au Ritual, 5 et 4 : le marché du 27/12 vend les Rerolls des dizaines de fois plus cher,
    // et les Omens deux fois plus cher que « Reroll moins cher ». Pack Size n'y est pas : elle ne se paie nulle part plus. Cochées d'office, classées et étoilées d'après cette seule liste.
    private static readonly (string? Type, string Debut, string Texte, int Poids)[] Recherchees =
    [
        ("Ritual", "Ritual Altars in Map allow rerolling Favours", "Reroll Favours en plus", 5),
        ("Ritual", "Ritual Favours in Map have", "plus de chances d'Omens", 4),
        ("Ritual", "Rerolling Favours at Ritual Altars in Map costs", "Reroll moins cher", 2),
        ("Ritual", "Monsters Sacrificed at Ritual Altars in Map grant", "Tribute en plus", 2),
        ("Abyss", "#% increased chance for Abyssal monsters", "Abyssal Modifiers", 3),
        ("Abyss", "Map has #% chance to contain four additional Abysses", "chance de 4 Abysses en plus", 3),
        ("Abyss", "Map contains an additional Abyss", "Additional Abyss", 3),
        ("Abyss", "Abyss Pits in Map are twice", "Abyss Pits : récompenses doublées", 2),
        ("Abyss", "# additional Rare Monsters are spawned from Abysses", "Rare Monsters en plus (Abyss)", 2),
        ("Abyss", "Abysses in Map have #% increased chance to lead", "Abyssal Depths", 2),
        ("Breach", "#% increased Quantity of Hiveblood", "Hiveblood", 3),
        ("Breach", "Unstable Breaches in Map spawn", "Rare Monsters en plus (Breach)", 2),
        ("Breach", "#% increased Effectiveness of Rare Breach", "Rare Breach Monsters Effectiveness", 2),
        ("Breach", "Breaches in Map have #% increased Pack Size", "Breach Pack Size", 2),
        ("Delirium", "#% increased Stack size of Simulacrum", "Simulacrum Splinters", 3),
        ("Delirium", "Delirium Encounters in Map are", "Unique Bosses (Delirium)", 2),
        ("Delirium", "Delirium Fog in Map spawns #% increased Fracturing Mirrors", "Fracturing Mirrors", 2),
        ("Expedition", "Expeditions have +#% Surpassing chance to contain an additional Verisium", "Verisium Remnant en plus", 3),
        ("Expedition", "Verisium Remnants have +#% chance to add", "Runic Modifier en plus", 2),
        ("Expedition", "Monsters from Verisium Remnants drop", "Verisium", 2),
        ("Expedition", "#% increased Quantity of Expedition Logbooks", "Expedition Logbooks", 2),
        ("Overseer", "#% increased Quantity of Items dropped by Map Bosses", "Items des Map Bosses", 3),
        ("Overseer", "#% increased Rarity of Items dropped by Map Bosses", "Item Rarity des Map Bosses", 2),
        ("Overseer", "#% increased Quantity of Waystones dropped by Map Bosses", "Waystones des Map Bosses", 2),
        ("Temple", "#% chance to gain an additional Crystal", "Crystal en plus", 3),
        ("Temple", "#% chance to add a Vaal Beacon Unique Monster", "Unique Monster (Vaal Beacon)", 2),
        ("Irradiated", "#% increased Quantity of Waystones found", "Waystone Quantity", 3),
        ("Irradiated", "Monsters have #% increased Effectiveness", "Monster Effectiveness", 3),
        (null, "Monsters have #% increased Effectiveness", "Monster Effectiveness", 2),
        (null, "Map has #% increased number of Rare Monsters", "Rare Monsters", 2),
        (null, "Map has #% increased Monster Rarity", "Monster Rarity", 2),
        (null, "#% increased Rarity of Items found in Map", "Item Rarity", 2),
        (null, "Map has # additional random Modifier", "Map Modifier en plus", 1),
    ];

    private static (string Texte, int Poids)? Chercher(string type, string texte) =>
        Recherchees.FirstOrDefault(r => (r.Type is null || type.StartsWith(r.Type)) && texte.StartsWith(r.Debut, StringComparison.OrdinalIgnoreCase)) is { Texte: not null } r ? (r.Texte, r.Poids) : null;
    // 0 : pas recherchée sur ce type de tablette.
    public static int Poids(string type, string texte) => Chercher(type, texte)?.Poids ?? 0;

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
        var bonnes = lue.Mods.Select(m => (m, Trouve: Chercher(lue.Kind.Name, m.Mod.Text))).Where(x => x.Trouve is not null).Select(x => (x.m, Quoi: x.Trouve!.Value.Texte, x.Trouve.Value.Poids)).OrderByDescending(x => x.Poids).ToArray();
        details.AddRange(bonnes.Select(b => ($"★ {b.Quoi}{(b.m.Value is { } v ? $" ({v}{(b.m.Mod.Text.Contains("#%") ? " %" : "")})" : "")}", (Brush)Trait.Vert)));
        if (lue.Uses is { } u && u < 10) details.Add(($"{u} utilisation{(u > 1 ? "s" : "")} restante{(u > 1 ? "s" : "")} : elle vaut moins", Trait.Or));
        if (bonnes.Sum(b => b.Poids) >= 5) details.Add(("Peut valoir plus : comparez sur le marché", Trait.Or));
        if (lue.Unidentified) details.Add(("Non identifiée", Trait.Bleu));
        var (titre, couleur, variante) = Courant(lue.Kind, i, livre);
        Dire($"{titre} ({variante}) ; " + string.Join(" ; ", details.Select(d => d.Item1)));
        return dc => Panneau(dc, i, titre, couleur, details);
    }
}
