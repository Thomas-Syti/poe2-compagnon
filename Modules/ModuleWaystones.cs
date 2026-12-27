using System.Windows.Media;
using Poe2Pricer.Core.Market;
using Poe2Pricer.Core.Waystones;

namespace Compagnon.Modules;

// Avant de lancer une map : les lignes qui font mal à un personnage de mêlée qui vit du vol de vie
// et de mana.
public sealed class ModuleWaystones(Services s) : ModuleInfobulle(s)
{
    public override string Cle => "waystones";
    public override string Nom => "Dangers des waystones";
    public override string Aide => "Passez la souris sur une waystone : ses lignes dangereuses, en français.";

    private enum Risque { Faible, Moyen, Fort }

    protected override Action<DrawingContext>? Rapide(Infobulle i, PriceBook livre) =>
        i.Titre.Append(string.Join(" ", i.Titre)).Any(WaystoneTooltip.IsTitle) ? dc => Panneau(dc, i, "Lecture...", Trait.Gris, []) : null;

    protected override async Task<Action<DrawingContext>?> VoirAsync(Infobulle i, PriceBook livre)
    {
        if (!i.Titre.Append(string.Join(" ", i.Titre)).Any(WaystoneTooltip.IsTitle))
        {
            // Titre abîmé : on le note, pour comprendre pourquoi rien ne s'affiche.
            if (i.Titre.Length == 0 || i.Titre.Any(t => t.Contains("TIER", StringComparison.OrdinalIgnoreCase) || t.Contains("STONE", StringComparison.OrdinalIgnoreCase))) Dire($"titre non reconnu : {string.Join(" / ", i.Titre)}");
            return null;
        }
        WaystoneReading? lue = null;
        foreach (var lignes in await i.Corps())
            if (WaystoneTooltip.Parse(lignes) is { } r)
                lue = lue is null ? r : r.Tier == lue.Tier ? lue.Merge(r) : lue;
        if (lue is null) { Dire("waystone vue, texte illisible"); return null; }
        lue = lue with { Revives = lue.Revives ?? Retours((await i.Corps()).SelectMany(l => l)) };
        var (titre, couleur, details) = Juger(lue, i.Genre);
        Dire($"{titre} ; " + string.Join(" ; ", details.Select(d => d.Texte)));
        return dc => Panneau(dc, i, titre, couleur, details);
    }

    private static (string Titre, Brush Couleur, List<(string Texte, Brush Couleur)> Details) Juger(WaystoneReading w, string genre)
    {
        var details = new List<(string, Brush)>();
        if (w.Unidentified) return ($"T{w.Tier} NON IDENTIFIÉE", Trait.Bleu, details);
        var risques = w.Mods.Select(m => (Avis: Lire(m), m)).Where(x => x.Avis.Risque != Risque.Faible).OrderByDescending(x => x.Avis.Risque).ToArray();
        int forts = risques.Count(r => r.Avis.Risque == Risque.Fort), moyens = risques.Length - forts;
        details.AddRange(risques.Select(r => ((r.Avis.Risque == Risque.Fort ? "✖ " : "▲ ") + r.Avis.Texte, r.Avis.Risque == Risque.Fort ? Rouge : (Brush)Trait.Or)));
        if (Faible is { } f && w.Mods.Any(m => Lire(m).Texte.Contains("votre point faible"))) details.Add(($"Un coup {f.Type} de {f.Coup:#,0} vous tue", Rouge));
        if (w.Revives is { } essais && w.Mods.Count > 0)
            details.Add((essais == 0 ? "Une seule vie : pas de retour après une mort" : $"{essais} retour{(essais > 1 ? "s" : "")} possible{(essais > 1 ? "s" : "")}", essais == 0 ? Trait.Or : Trait.Gris));
        var gains = new[] { ("Item Rarity", w.ItemRarity), ("Pack Size", w.PackSize), ("Monster Rarity", w.MonsterRarity), ("Monster Effectiveness", w.Effectiveness), ("Waystone Drop", w.DropChance) }.Where(g => g.Item2 is not null).Select(g => $"{g.Item1} +{g.Item2} %").ToArray();
        details.AddRange(gains.Select(g => (g, (Brush)Trait.Vert)));
        // Le reste est surtout du décor vu à travers l'infobulle : ne compte que ce qui ressemble à
        // une ligne de waystone. Dans le doute, le dire plutôt que rassurer.
        int doutes = w.Unread.Select(WaystoneMods.KeyOf).Count(c => c.Length >= 14 && new[] { "monster", "player", "areahas", "cursed" }.Any(c.Contains));
        bool vide = w.Mods.Count == 0 && genre != "white";
        if (doutes > 0) details.Add(($"{doutes} ligne{(doutes > 1 ? "s" : "")} mal lue{(doutes > 1 ? "s" : "")}, à vérifier vous-même", Trait.Bleu));
        if (vide || doutes > 0 && forts == 0) return ($"T{w.Tier} LECTURE INCOMPLÈTE", Trait.Bleu, details);
        return forts >= 2 || forts == 1 && moyens >= 3 ? ($"T{w.Tier} DANGEREUSE", Rouge, details)
            : forts == 1 || moyens >= 3 ? ($"T{w.Tier} ATTENTION", Trait.Or, details)
            : ($"T{w.Tier} TRANQUILLE", Trait.Vert, details);
    }

    // « Revives Available: 0 » est souvent mal lu : on accepte plus de fautes que pour le reste.
    private static int? Retours(IEnumerable<string> lignes)
    {
        foreach (var l in lignes.Select(l => l.Trim()))
        {
            string cle = WaystoneMods.KeyOf(l);
            char fin = l.Length > 0 ? l[^1] : ' ';
            if (cle.Length is >= 13 and <= 20 && Poe2Pricer.Core.TitleReader.Distance(cle, "revivesavailable") <= 5 && (fin is 'O' or 'o' || char.IsAsciiDigit(fin)))
                return fin is 'O' or 'o' ? 0 : fin - '0';
        }
        return null;
    }

    private static readonly Brush Rouge = Trait.B(255, 92, 80);

    public static (string Texte, int Risque) Avis(string stat, int? valeur) { var (r, t) = Lire(stat, valeur); return (t, (int)r); }
    // Le point faible du joueur (Physical, Fire...) et le coup qui le tue : les lignes qui tapent dedans montent d'un
    // cran. Vide sans personnage, ou s'il n'a pas de faiblesse nette.
    public static (string Type, double Coup)? Faible { get; set; }
    private static readonly string[] Coups = ["map_monsters_damage_+%", "map_monsters_critical_strike_chance_+%", "map_monsters_critical_strike_multiplier_+"];
    private static string[] Aggrave(string type) => type switch
    {
        "Physical" => [.. Coups, "map_monsters_armour_break_physical_damage_%_dealt_as_armour_break"],
        "Chaos" => [.. Coups, "map_monsters_%_all_damage_to_gain_as_chaos"],
        _ => [.. Coups, $"map_monsters_%_all_damage_to_gain_as_{type.ToLowerInvariant()}", "map_monsters_penetrate_elemental_resistances_%", "map_additional_player_maximum_resistances_%", "map_elemental_weakness_curse_zones"],
    };

    private static (Risque Risque, string Texte) Lire(string stat, int? lue)
    {
        var (r, t) = Seule(stat, lue);
        return r != Risque.Faible && Faible is { } f && Aggrave(f.Type).Contains(stat) ? (Risque.Fort, $"{t} : votre point faible, {f.Type}") : (r, t);
    }

    private static (Risque Risque, string Texte) Lire(WaystoneModReading m) => Lire(m.Mod.Stat, m.Value);

    // Ce que vaut une ligne toute seule, pour n'importe quel personnage de mêlée.
    private static (Risque Risque, string Texte) Seule(string stat, int? lue)
    {
        string v = lue is { } n ? n + " %" : "? %";
        int valeur = lue ?? 0;
        Risque Si(int seuil) => valeur >= seuil ? Risque.Moyen : Risque.Faible;
        return stat switch
        {
            "map_additional_player_maximum_resistances_%" => (Risque.Fort, $"Max Resistances −{v}"),
            "map_player_life_and_es_recovery_speed_+%_final" => (Risque.Fort, $"Life Recovery −{v} : Leech et Life Regeneration en souffrent"),
            "map_elemental_weakness_curse_zones" => (Risque.Fort, "Elemental Weakness : résistances en baisse"),
            "map_monsters_penetrate_elemental_resistances_%" => (valeur >= 12 ? Risque.Fort : Risque.Moyen, $"Penetrate {v} Elemental Resistances"),
            "map_monsters_critical_strike_chance_+%" => (valeur >= 200 ? Risque.Fort : Risque.Moyen, $"Critical Hit Chance +{v}"),
            "map_monsters_critical_strike_multiplier_+" => (Risque.Moyen, $"Critical Damage +{v}"),
            "map_monsters_damage_+%" => (Si(15), $"Monster Damage +{v}"),
            "map_monsters_%_all_damage_to_gain_as_chaos" => (Si(15), $"Extra Chaos Damage +{v}"),
            "map_monsters_%_all_damage_to_gain_as_cold" => (Si(20), $"Extra Cold Damage +{v}"),
            "map_monsters_%_all_damage_to_gain_as_fire" => (Si(20), $"Extra Fire Damage +{v}"),
            "map_monsters_%_all_damage_to_gain_as_lightning" => (Si(20), $"Extra Lightning Damage +{v}"),
            "map_monster_attack_cast_and_movement_speed_+%" => (Risque.Moyen, $"Attack, Cast, Movement Speed +{v}"),
            "map_monsters_armour_break_physical_damage_%_dealt_as_armour_break" => (Risque.Moyen, "Armour Break : votre armure baisse"),
            "map_temporal_chains_curse_zones" => (Risque.Moyen, "Temporal Chains : vous êtes ralenti"),
            "map_enfeeble_curse_zones" => (Risque.Moyen, "Enfeeble : vos dégâts baissent"),
            "map_player_charges_gained_+%" => (Risque.Moyen, $"Flask Charges −{v}"),
            _ => (Risque.Faible, ""),
        };
    }
}
