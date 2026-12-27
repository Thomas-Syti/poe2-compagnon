using Poe2Pricer.Core;

namespace Compagnon;

// Les personnages gardés sur ce PC : celui qui est ouvert, la date de chaque import, et ses versions d'avant.
// Un import raté ne remplace jamais le bon. Une mise à jour de l'outil n'y touche pas.
public static class Personnages
{
    public sealed record Index(string Ouvert, Dictionary<string, DateTime> Imports);
    public sealed record Version(string Fichier, DateTime Quand);

    private const int Gardees = 12;
    private static string FichierIndex => Path.Combine(AppContext.BaseDirectory, "personnages.json");
    private static string Historique(string fichier) => Path.Combine(AppContext.BaseDirectory, "personnages", Path.GetFileNameWithoutExtension(fichier));
    public static string Dossier => Path.Combine(Calculs.Dossier, "Builds");
    private static string Chemin(string fichier) => Path.Combine(Dossier, fichier);

    private static Index Lire()
    {
        try { return File.Exists(FichierIndex) ? JsonFiles.Read<Index>(FichierIndex) : new("", []); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { return new("", []); }
    }
    private static void Ecrire(Index i)
    {
        try { JsonFiles.Write(FichierIndex, i); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("personnages : " + e.Message); }
    }

    public static string[] Tous() => Directory.Exists(Dossier) ? [.. Directory.EnumerateFiles(Dossier, "*.xml").Select(f => Path.GetFileName(f)!).Order()] : [];

    // Celui à rouvrir : le dernier choisi, sinon le plus récent.
    public static string? Dernier()
    {
        var tous = Tous();
        return Lire().Ouvert is { Length: > 0 } o && tous.Contains(o) ? o : tous.MaxBy(f => File.GetLastWriteTime(Chemin(f)));
    }
    public static void Retenir(string fichier, bool import)
    {
        var i = Lire();
        Ecrire(new(fichier, import ? new(i.Imports) { [fichier] = DateTime.Now } : i.Imports));
    }
    public static DateTime Date(string fichier) => Lire().Imports.TryGetValue(fichier, out var d) ? d : File.Exists(Chemin(fichier)) ? File.GetLastWriteTime(Chemin(fichier)) : DateTime.Now;

    // Met de côté la version actuelle, sauf si la dernière gardée est la même. Rend son fichier.
    public static string? Garder(string fichier)
    {
        try
        {
            if (!File.Exists(Chemin(fichier))) return null;
            string ou = Historique(fichier), texte = File.ReadAllText(Chemin(fichier));
            Directory.CreateDirectory(ou);
            var avant = Versions(fichier);
            if (avant.Length > 0 && File.ReadAllText(avant[0].Fichier) == texte) return avant[0].Fichier;
            // La date de l'import, puis l'ordre où elles ont été gardées.
            string vers;
            for (int n = 0; File.Exists(vers = Path.Combine(ou, $"{Date(fichier):yyyyMMdd-HHmmss}-{DateTime.Now:yyyyMMddHHmmssfff}-{n:00}.xml")); n++) { }
            File.WriteAllText(vers, texte);
            foreach (var v in Versions(fichier).Skip(Gardees)) File.Delete(v.Fichier);
            return vers;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("version du personnage non gardée : " + e.Message); return null; }
    }

    // Les versions d'avant, la plus récente d'abord.
    public static Version[] Versions(string fichier) => !Directory.Exists(Historique(fichier)) ? []
        : [.. Directory.EnumerateFiles(Historique(fichier), "*.xml").Select(f => new Version(f, DateTime.TryParseExact(Path.GetFileName(f)[..Math.Min(15, Path.GetFileName(f).Length)], "yyyyMMdd-HHmmss", null, System.Globalization.DateTimeStyles.None, out var d) ? d : File.GetLastWriteTime(f))).OrderByDescending(v => v.Quand).ThenByDescending(v => v.Fichier)];

    // Remet un texte à la place du personnage ; null : il n'existait pas avant.
    public static void Remettre(string fichier, string? texte) { if (texte is not null) { Directory.CreateDirectory(Dossier); File.WriteAllText(Chemin(fichier), texte); } else if (File.Exists(Chemin(fichier))) File.Delete(Chemin(fichier)); }
    public static string? Texte(string fichier) => File.Exists(Chemin(fichier)) ? File.ReadAllText(Chemin(fichier)) : null;
}
