using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Poe2Pricer.Core;

namespace Compagnon;

public sealed record MapFaite(DateTime Debut, string Nom, int Niveau, TimeSpan Duree, int Morts, decimal? Butin);

// Les maps faites, d'après le journal que le jeu écrit lui-même (logs\Client.txt). Seules les lignes
// de changement de zone, de mort et de niveau sont lues ; les messages ne le sont jamais.
public static partial class Session
{
    private static readonly Lock verrou = new();
    private static readonly List<(DateTime Debut, string Cle, string Nom, int Niveau, TimeSpan Duree, int Morts)> maps = [];
    private static string? journal;
    private static long lu;
    private static (DateTime Depuis, int Map)? dedans; // en ce moment dans une map
    private static string? enAttente; // zone créée dont le nom affiché arrive à la ligne suivante
    private static Dictionary<string, decimal>? butins;
    private static decimal avant;
    private static string FichierButins => Path.Combine(AppContext.BaseDirectory, "butins.json");
    public static event Action? Change;
    private static readonly Dictionary<string, int> niveaux = []; // nom -> dernier niveau annoncé par le jeu, gardé en mémoire seulement
    public static int NiveauDe(string nom) { lock (verrou) return niveaux.GetValueOrDefault(nom); }
    public static string? Personnage; // seules ses morts comptent, pas celles du groupe

    // Le jeu est cherché là où Steam et le lanceur du jeu l'installent ; le programme du jeu n'est pas touché.
    private static string? Trouver()
    {
        string steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        var racines = new List<string> { steam };
        try
        {
            string l = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(l)) racines.AddRange(Bibliotheque().Matches(File.ReadAllText(l)).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return racines.Select(r => Path.Combine(r, "steamapps", "common", "Path of Exile 2")).Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Grinding Gear Games", "Path of Exile 2"))
            .Select(d => Path.Combine(d, "logs", "Client.txt")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    // Les lignes arrivées depuis la dernière fois.
    public static void Lire()
    {
        bool neuf = false;
        lock (verrou)
        {
            if (journal is null && (journal = Trouver()) is not null) lu = Math.Max(0, new FileInfo(journal).Length - 40_000_000);
            if (journal is null) return;
            try
            {
                using var s = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (s.Length < lu) lu = 0; // journal recommencé
                if (s.Length == lu) return;
                s.Position = lu;
                using var r = new StreamReader(s, Encoding.UTF8, false, 1 << 16);
                string tout = r.ReadToEnd();
                int fin = tout.LastIndexOf('\n');
                if (fin < 0) return;
                lu += Encoding.UTF8.GetByteCount(tout.AsSpan(0, fin + 1));
                foreach (var l in tout.AsSpan(0, fin).EnumerateLines()) neuf |= Ligne(l);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        }
        if (neuf) Change?.Invoke();
    }

    public static void EssaiLigne(string l) { lock (verrou) Ligne(l); }
    private static bool Ligne(ReadOnlySpan<char> l)
    {
        bool zone = l.Contains("] Generating level ", StringComparison.Ordinal), nom = l.Contains("[SCENE] Set Source [", StringComparison.Ordinal), mort = l.EndsWith(" has been slain."), niveau = l.Contains(" is now level ", StringComparison.Ordinal);
        if (!zone && !nom && !mort && !niveau) return false;
        string t = l.ToString();
        if (niveau) { if (Montee().Match(t) is { Success: true } g) niveaux[g.Groups[1].Value] = int.Parse(g.Groups[2].Value); return false; }
        if (!DateTime.TryParseExact(t.AsSpan(0, Math.Min(19, t.Length)), "yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var quand)) return false;
        if (zone && Zone().Match(t) is { Success: true } z)
        {
            string id = z.Groups[2].Value;
            Sortir(quand);
            enAttente = null;
            if (!id.StartsWith("Map") || id.StartsWith("MapUberBoss_") && z.Groups[3].Value == "1") return true;
            // Même map et même tirage : on y retourne après une mort ou un passage au refuge.
            string cle = id + z.Groups[3].Value;
            int i = maps.FindLastIndex(m => m.Cle == cle && quand - m.Debut < TimeSpan.FromHours(3));
            if (i < 0) { maps.Add((quand, cle, Mots().Replace(id[3..].Replace("_", " "), " $1").Trim(), int.Parse(z.Groups[1].Value), default, 0)); i = maps.Count - 1; enAttente = cle; }
            dedans = (quand, i);
            return true;
        }
        if (nom && enAttente is not null && Source().Match(t) is { Success: true } s && s.Groups[1].Value is not ("(null)" or "Atlas"))
        {
            int i = maps.FindLastIndex(m => m.Cle == enAttente);
            if (i >= 0) maps[i] = maps[i] with { Nom = s.Groups[1].Value };
            enAttente = null;
            return true;
        }
        // Une vraie mort : « : Nom has been slain. », sans auteur devant les deux points.
        if (mort && dedans is { } d && Mort().Match(t) is { Success: true } m && (Personnage is null || m.Groups[1].Value == Personnage)) { maps[d.Map] = maps[d.Map] with { Morts = maps[d.Map].Morts + 1 }; return true; }
        return false;
    }

    private static void Sortir(DateTime quand)
    {
        if (dedans is not { } d) return;
        dedans = null;
        var passe = quand - d.Depuis;
        // Jeu fermé en pleine map : la nuit ne compte pas.
        if (passe > TimeSpan.FromMinutes(45)) passe = TimeSpan.FromMinutes(10);
        maps[d.Map] = maps[d.Map] with { Duree = maps[d.Map].Duree + passe };
    }

    // La valeur de l'inventaire vient d'être lue : ce qui s'ajoute appartient à la dernière map.
    public static void Butin(decimal valeur)
    {
        lock (verrou)
        {
            decimal gagne = valeur - avant;
            avant = valeur;
            if (gagne <= 0 || maps.Count == 0 || DateTime.Now - (maps[^1].Debut + maps[^1].Duree) > TimeSpan.FromMinutes(30) && dedans is null) return;
            var b = Butins();
            string cle = $"{maps[^1].Debut:s}";
            b[cle] = b.GetValueOrDefault(cle) + gagne;
            try { JsonFiles.Write(FichierButins, b); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("butins : " + e.Message); }
        }
        Change?.Invoke();
    }

    private static Dictionary<string, decimal> Butins()
    {
        try { return butins ??= File.Exists(FichierButins) ? JsonFiles.Read<Dictionary<string, decimal>>(FichierButins) : []; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { return butins = []; }
    }

    public static MapFaite[] Maps()
    {
        lock (verrou)
        {
            var b = Butins();
            var l = maps.Select((m, i) => new MapFaite(m.Debut, m.Nom, m.Niveau, dedans is { } d && d.Map == i && DateTime.Now - d.Depuis < TimeSpan.FromMinutes(45) ? m.Duree + (DateTime.Now - d.Depuis) : m.Duree, m.Morts, b.TryGetValue($"{m.Debut:s}", out var v) ? v : null));
            return [.. l];
        }
    }

    [GeneratedRegex(@"""path""\s+""([^""]+)""")] private static partial Regex Bibliotheque();
    [GeneratedRegex(@"Generating level (\d+) area ""([^""]+)"" with seed (\d+)")] private static partial Regex Zone();
    [GeneratedRegex(@"Set Source \[([^\]]+)\]")] private static partial Regex Source();
    [GeneratedRegex(@"\] : ([^:]{2,30}) has been slain\.$")] private static partial Regex Mort();
    [GeneratedRegex(@"\] : ([^:(]{2,30}) \([^)]+\) is now level (\d+)$")] private static partial Regex Montee();
    [GeneratedRegex("(?<=[a-z])([A-Z])")] private static partial Regex Mots();
}
