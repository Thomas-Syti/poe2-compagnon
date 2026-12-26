using System.Text;
using System.Text.RegularExpressions;
using Poe2Pricer.Core.Market;

namespace Compagnon;

// Un filtre de butin : celui de NeverSink déjà installé par le joueur, rendu plus strict par ses
// propres étiquettes (%H3 : caché au-delà du niveau 3, %D3 : mise en valeur retirée au-delà), avec
// en tête des règles tirées des prix du jour. Écrit un nouveau fichier, ne touche à aucun autre.
public static partial class Filtre
{
    public static readonly string[] Niveaux = ["Semi-Strict", "Strict", "Very Strict", "Uber Strict"];
    public const string Nom = "Compagnon";
    private static string Dossier => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2");
    public static string Fichier => Path.Combine(Dossier, Nom + ".filter");

    public sealed record Bilan(string Base, int Cachees, int Tops, int Bons, int Uniques);

    // Le filtre NeverSink le plus récent du joueur, venu de FilterBlade ou posé à la main.
    public static (string Chemin, string Nom, int Niveau)? Source()
    {
        try
        {
            var candidats = new[] { Path.Combine(Dossier, "OnlineFilters"), Dossier }.Where(Directory.Exists).SelectMany(d => new DirectoryInfo(d).EnumerateFiles()).Where(f => f.FullName != Fichier && f.Length > 50_000 && f.Extension is "" or ".filter").OrderByDescending(f => f.LastWriteTime);
            foreach (var f in candidats)
            {
                string tete = string.Join('\n', File.ReadLines(f.FullName).Take(40));
                if (!tete.Contains("NeverSink") || !Type().Match(tete).Success) continue;
                return (f.FullName, NomEnLigne().Match(tete) is { Success: true } n ? n.Groups[1].Value.Trim() : f.Name, int.Parse(Type().Match(tete).Groups[1].Value));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("filtre : " + e.Message); }
        return null;
    }

    public static Bilan Creer(PriceBook livre, int niveau, decimal bonDes, string? ailleurs = null)
    {
        var source = Source() ?? throw new ErreurCalcul("Aucun filtre NeverSink trouvé. Créez-en un sur FilterBlade, choisissez-le une fois dans le jeu, puis revenez ici.");
        string[] lignes = [.. File.ReadAllLines(source.Chemin).SkipWhile(l => !l.StartsWith("#==="))]; // l'en-tête du site ne vaut que pour l'original
        // Seuls les noms déjà employés par NeverSink : un nom inconnu du jeu invaliderait tout le filtre.
        var connus = lignes.Where(l => l.Contains("BaseType")).SelectMany(l => Guillemets().Matches(l).Select(m => m.Groups[1].Value)).ToHashSet();
        var (corps, cachees) = Durcir(lignes, source.Niveau, niveau);

        var objets = livre.Names.Where(connus.Contains).Select(n => (Nom: n, Prix: livre.Find(n)!)).Where(x => !x.Prix.Thin).ToArray();
        string[] tops = [.. objets.Where(x => x.Prix.Divine >= 1).Select(x => x.Nom).Order()];
        string[] bons = [.. objets.Where(x => x.Prix.Divine < 1 && x.Prix.Exalted >= bonDes).Select(x => x.Nom).Order()];
        // Un unique non identifié ne montre que sa base : on retient le plus cher qu'elle peut cacher.
        var uniques = livre.Uniques.Where(u => connus.Contains(u.Base) && u.Annonces >= 5).GroupBy(u => u.Base).Select(g => (Base: g.Key, Prix: g.Max(u => u.Divine))).ToArray();
        string[] uniquesTop = [.. uniques.Where(u => u.Prix >= 1).Select(u => u.Base).Order()], uniquesBons = [.. uniques.Where(u => u.Prix < 1 && u.Prix * livre.ExaltedPerDivine >= bonDes).Select(u => u.Base).Order()];

        var t = new StringBuilder();
        t.AppendLine("#===============================================================================================================");
        t.AppendLine($"# FILTRE DU COMPAGNON, prix du {DateTime.Now:dd/MM/yyyy HH:mm}, niveau {Niveaux[niveau - 2]}");
        t.AppendLine($"# Base : NeverSink's Indepth Loot Filter (\"{source.Nom}\"), https://www.FilterBlade.xyz");
        t.AppendLine("#===============================================================================================================");
        t.AppendLine();
        void Regle(string quoi, string condition, string[] noms, params string[] style)
        {
            if (noms.Length == 0) return;
            t.AppendLine($"Show # Compagnon : {quoi}");
            if (condition != "") t.AppendLine("\t" + condition);
            t.AppendLine("\tBaseType == " + string.Join(" ", noms.Select(n => $"\"{n}\"")));
            foreach (var s in style) t.AppendLine("\t" + s);
            t.AppendLine();
        }
        string[] rouge = ["SetFontSize 45", "SetTextColor 255 0 0 255", "SetBorderColor 255 0 0 255", "SetBackgroundColor 255 255 255 255", "PlayAlertSound 6 300", "PlayEffect Red", "MinimapIcon 0 Red Star"];
        string[] or = ["SetFontSize 45", "SetTextColor 0 0 0 255", "SetBorderColor 0 0 0 255", "SetBackgroundColor 249 150 25 255", "PlayAlertSound 1 300", "PlayEffect Yellow", "MinimapIcon 1 Yellow Circle"];
        string[] unique = ["SetFontSize 45", "SetTextColor 255 255 255 255", "SetBorderColor 255 255 255 255", "SetBackgroundColor 188 96 37 255", "PlayAlertSound 3 300", "PlayEffect Brown", "MinimapIcon 1 Brown Star"];
        Regle("uniques possibles à 1 divine ou plus", "Rarity Unique", uniquesTop, rouge);
        Regle($"uniques possibles à {bonDes:0} exalts ou plus", "Rarity Unique", uniquesBons, unique);
        Regle("1 divine ou plus", "", [.. tops.Where(n => !uniques.Any(u => u.Base == n))], rouge);
        Regle($"{bonDes:0} exalts ou plus", "", [.. bons.Where(n => !uniques.Any(u => u.Base == n))], or);
        t.Append(corps);
        File.WriteAllText(ailleurs ?? Fichier, t.ToString().ReplaceLineEndings("\r\n"), new UTF8Encoding(false));
        Journal.Noter($"filtre : écrit depuis « {source.Nom} », niveau {Niveaux[niveau - 2]}, {tops.Length} objets à 1 div ou plus, {bons.Length} bons, {uniquesTop.Length + uniquesBons.Length} bases d'uniques");
        return new(source.Nom, cachees, tops.Length, bons.Length, uniquesTop.Length + uniquesBons.Length);
    }

    public sealed record Cache(string Nom, Price Prix, string Regle);

    // Ce que le filtre du joueur cache et qui vaut pourtant cher aujourd'hui. Comme dans le jeu, la
    // première règle qui nomme l'objet décide ; celles qui dépendent d'autre chose sont ignorées.
    public static Cache[] Surveiller(PriceBook livre, decimal des, string? fichier = null)
    {
        if ((fichier ?? Source()?.Chemin) is not { } chemin) return [];
        var regles = new List<(bool Montre, string Nom, HashSet<string> Bases, bool Exact, string? Rarete)>();
        List<string>? bloc = null;
        void Fermer()
        {
            if (bloc is null) return;
            var corps = bloc.Skip(1).Select(l => l.Trim()).ToArray();
            string tete = bloc[0];
            bloc = null;
            var bases = corps.Where(l => l.StartsWith("BaseType")).ToArray();
            if (bases.Length == 0 || corps.Any(l => l == "Continue" || SousCondition().IsMatch(l))) return;
            regles.Add((tete.StartsWith("Show"), Etiquettes().Match(tete) is { Success: true } m ? m.Groups[1].Value : tete, [.. bases.SelectMany(b => Guillemets().Matches(b).Select(g => g.Groups[1].Value))], bases.All(b => b.Contains("==")), corps.FirstOrDefault(l => l.StartsWith("Rarity"))));
        }
        try
        {
            foreach (var l in File.ReadLines(chemin))
            {
                if (l.StartsWith("Show") || l.StartsWith("Hide")) { Fermer(); bloc = [l]; }
                else if (l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')) bloc?.Add(l);
            }
            Fermer();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("filtre : " + e.Message); return []; }
        (bool Montre, string Nom)? Decision(string nom, bool unique)
        {
            foreach (var x in regles)
                if ((unique ? x.Rarete?.Contains("Unique") == true : x.Rarete is null) && (x.Exact ? x.Bases.Contains(nom) : x.Bases.Any(b => nom.Contains(b, StringComparison.OrdinalIgnoreCase)))) return (x.Montre, x.Nom);
            return null;
        }
        var l1 = livre.Names.Select(n => (Nom: n, Prix: livre.Find(n)!)).Where(x => !x.Prix.Thin && x.Prix.Exalted >= des)
            // Un éclat affiché plus cher que son orbe entière : prix faussé par quelques annonces.
            .Where(x => !(x.Nom.EndsWith(" Shard") && livre.Find("Orb of " + x.Nom[..^6]) is { } orbe && orbe.Divine < x.Prix.Divine)).Select(x => (x.Nom, x.Prix, D: Decision(x.Nom, false)));
        var l2 = livre.Uniques.Where(u => !u.Corrompu && u.Annonces >= 5 && u.Divine * livre.ExaltedPerDivine >= des).GroupBy(u => u.Base).Select(g => g.MaxBy(u => u.Divine)!)
            .Select(u => (Nom: $"{u.Base} ({u.Nom})", Prix: new Price(u.Divine, livre.ExaltedPerDivine, u.Annonces, "") { ChaosPerDivine = livre.ChaosPerDivine }, D: Decision(u.Base, true)));
        return [.. l1.Concat(l2).Where(x => x.D is { Montre: false }).OrderByDescending(x => x.Prix.Divine).Select(x => new Cache(x.Nom, x.Prix, x.D!.Value.Nom))];
    }

    [GeneratedRegex(@"^(AreaLevel\s*<|StackSize|Quality|Sockets|ItemLevel|HasVaal|TwiceCorr|UnidentifiedItemTier|Corrupted|Identified)")] private static partial Regex SousCondition();
    [GeneratedRegex(@"\$type->(.+)$")] private static partial Regex Etiquettes();

    // Applique les étiquettes entre le niveau d'origine et le niveau voulu.
    private static (string Texte, int Cachees) Durcir(string[] lignes, int avant, int apres)
    {
        var t = new StringBuilder();
        int cachees = 0;
        string mode = "";
        foreach (var l in lignes)
        {
            if (Bloc().Match(l) is { Success: true } b)
            {
                mode = "";
                bool inactif = b.Groups[1].Value != "";
                var e = Etiquette().Match(l);
                int n = e.Success ? int.Parse(e.Groups[2].Value) : 99;
                if (e.Success && n >= avant && n < apres)
                {
                    string genre = e.Groups[1].Value;
                    if (!inactif && genre is "H" or "HS") { t.AppendLine("Hide" + l[4..]); cachees++; mode = "cache"; continue; }
                    if (!inactif && genre is "D" or "DS") mode = "retire";
                    // Règle qui cache, en réserve pour ce niveau.
                    if (inactif && genre == "RH") { mode = "reveille"; cachees++; t.AppendLine(l.TrimStart('#', ' ')); continue; }
                }
            }
            else if (l.Trim() == "") mode = "";
            t.AppendLine(mode switch
            {
                "retire" => "#" + l,
                "reveille" when l.StartsWith('#') => "\t" + l.TrimStart('#', ' ', '\t'),
                // Un objet caché ne doit ni sonner ni marquer la carte.
                "cache" when Bruit().IsMatch(l) => "#" + l,
                _ => l,
            });
        }
        return (t.ToString(), cachees);
    }

    [GeneratedRegex(@"^(#?)\s*(Show|Hide)\b.*\$type")] private static partial Regex Bloc();
    [GeneratedRegex(@"%(RH|HS|DS|H|D)(\d)")] private static partial Regex Etiquette();
    [GeneratedRegex(@"^\s*(PlayAlertSound|PlayEffect|MinimapIcon|CustomAlertSound)")] private static partial Regex Bruit();
    [GeneratedRegex("\"([^\"]+)\"")] private static partial Regex Guillemets();
    [GeneratedRegex(@"# TYPE:\s+(\d)-")] private static partial Regex Type();
    [GeneratedRegex(@"#name:(.+)")] private static partial Regex NomEnLigne();
}
