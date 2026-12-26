using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Compagnon;

public sealed record LigneWaystone(string Texte, string Stat, string? Site);

// Le texte à coller dans la recherche du coffre (Ctrl+F) pour retrouver d'un coup les bonnes waystones ou
// tablettes. Le jeu accepte des expressions entre guillemets : l'espace veut dire « et », | « ou », ! « sauf ».
public static partial class Recherche
{
    public const int Limite = 250;
    public static readonly string[] Chiffres = ["Monster Effectiveness", "Monster Rarity", "Pack Size", "Item Rarity", "Waystone Drop Chance"];

    private static readonly Lazy<LigneWaystone[]> lignes = new(() =>
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Waystones.mods.json")!;
        return [.. JsonNode.Parse(s)!["mods"]!.AsArray().SelectMany(m => m!["lines"]!.AsArray()).Select(l => new LigneWaystone(l!["text"]!.GetValue<string>(), l["stat"]!.GetValue<string>(), l["trade"]?.GetValue<string>()))];
    });
    public static LigneWaystone[] Lignes => lignes.Value;

    // Les textes qu'une waystone porte toujours : un morceau à exclure ne doit pas s'y trouver.
    private static readonly string[] Communs = ["waystone (tier 15)", "revives available: 0", "monster rarity: +59%", "monster effectiveness: +42%", "pack size: +21%", "item rarity: +27%", "waystone drop chance: +75%", "item level: 79", "rarity: rare", "stack size", "corrupted", "unidentified",
        "can be used in a map device, allowing you to enter a map. waystones can only be used once."];

    // Un nombre d'au moins n, de 1 à 999, chiffre par chiffre : le jeu ne sait pas comparer.
    public static string AuMoins(int n)
    {
        n = Math.Clamp(n, 1, 999);
        string s = n.ToString();
        var l = new List<string>();
        static string C(char de) => de == '0' ? @"\d" : de == '9' ? "9" : $"[{de}-9]";
        for (int i = s.Length - 1; i >= 0; i--)
        {
            // Même début, un chiffre plus grand ici, n'importe quoi après. Le dernier chiffre compte l'égalité.
            char d = i == s.Length - 1 ? s[i] : (char)(s[i] + 1);
            if (d > '9') continue;
            l.Add(s[..i] + C(d) + string.Concat(Enumerable.Repeat(@"\d", s.Length - 1 - i)));
        }
        // 40 : « 4\d » et « [5-9]\d » se disent « [4-9]\d ».
        if (s.Length == 2 && s[1] == '0') l = [C(s[0]) + @"\d"];
        if (s.Length < 2) l.Add(@"\d\d");
        if (s.Length < 3) l.Add(@"\d\d\d");
        return l.Count == 1 ? l[0] : "(" + string.Join("|", l) + ")";
    }

    // Le plus court morceau de cette ligne qui n'apparaît dans aucune autre.
    public static string Morceau(string ligne, IEnumerable<string> autres)
    {
        string[] contre = [.. autres.Where(a => a != ligne).Select(a => a.ToLowerInvariant()), .. Communs];
        string moi = ligne.ToLowerInvariant();
        string? mieux = null;
        foreach (var bout in moi.Split('#', '%', '+', '-').Select(b => b.Trim(' ', ',', '.')).Where(b => b.Length >= 4))
            for (int l = Math.Min(9, bout.Length); l <= Math.Min(bout.Length, 30) && (mieux is null || l < mieux.Length); l++)
                for (int d = 0; d + l <= bout.Length; d++)
                {
                    if (d > 0 && bout[d - 1] != ' ' || bout[d] == ' ') continue; // au début d'un mot : lisible, et moins de hasard
                    string m = bout.Substring(d, l);
                    if (m[^1] == ' ' || contre.Any(c => c.Contains(m))) continue;
                    mieux = m;
                    break;
                }
        return mieux ?? moi.Split('#').OrderByDescending(b => b.Length).First().Trim();
    }

    // minis : le minimum de chaque chiffre, 0 pour ne pas y regarder. toutes : tous à la fois, ou au moins un.
    public static string Waystones(IReadOnlyDictionary<string, int> minis, bool toutes, int tier, int retours, IEnumerable<string> sauf)
    {
        var l = new List<string>();
        if (tier is >= 1 and <= 16) l.Add(tier == 16 ? "\"tier 16\"" : tier == 15 ? "\"tier 1[56]\"" : $"\"tier {AuMoins(tier).Replace(@"|\d\d\d", "")}\"");
        // Le point remplace le « + », qui a un sens spécial.
        string[] chiffres = [.. Chiffres.Where(c => minis.GetValueOrDefault(c) > 0).Select(c => $"{Court(c)}: .{AuMoins(minis[c])}%")];
        if (chiffres.Length > 0) l.Add(toutes ? string.Join(" ", chiffres.Select(c => $"\"{c}\"")) : $"\"{string.Join("|", chiffres)}\"");
        if (retours > 0) l.Add($"\"available: [{retours}-9]\"");
        string[] exclus = [.. sauf.Select(s => Lignes.FirstOrDefault(x => x.Stat == s)).OfType<LigneWaystone>().Select(x => Morceau(x.Texte, Lignes.Select(y => y.Texte)))];
        if (exclus.Length > 0) l.Add($"\"!{string.Join("|", exclus)}\"");
        return string.Join(" ", l);
    }

    private static string Court(string c) => c switch { "Monster Effectiveness" => "effectiveness", "Monster Rarity" => "monster rarity", "Pack Size" => "pack size", "Item Rarity" => "item rarity", _ => "drop chance" };

    // Une tablette de ce type qui porte au moins une de ces lignes.
    public static string TabletteQui(string type, IEnumerable<string> voulues)
    {
        string[] toutes = [.. Tablettes.Lignes(type).Select(l => l.Texte)];
        string[] m = [.. voulues.Select(v => Morceau(v, toutes))];
        return $"\"{type.ToLowerInvariant()}\"" + (m.Length > 0 ? $" \"{string.Join("|", m)}\"" : "");
    }

    // Pour les essais : la recherche du jeu, imitée. Chaque ligne de l'objet est lue à part.
    public static bool Trouve(string recherche, string[] objet) =>
        Bloc().Matches(recherche).Select(m => m.Groups[1].Value).All(b => b.StartsWith('!') ? !objet.Any(l => Regex.IsMatch(l, b[1..], RegexOptions.IgnoreCase)) : objet.Any(l => Regex.IsMatch(l, b, RegexOptions.IgnoreCase)));

    [GeneratedRegex("\"([^\"]*)\"")] private static partial Regex Bloc();
}
