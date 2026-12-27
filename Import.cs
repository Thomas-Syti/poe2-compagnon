using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Compagnon;

// Un build apporté à la main : le code (ou le lien) d'un personnage, tel que le donnent poe.ninja,
// pobb.in, Maxroll ou Path of Building, et les fichiers .build des guides, au format officiel du jeu.
public static partial class Import
{
    public sealed record Perso(string Fichier, string Classe, int Niveau);
    public sealed record GuideFichier(string Fichier, string Nom, string? Auteur, string Classe, int Points);

    public static string DossierGuides => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2", "BuildPlanner");

    // Les sites de partage qui donnent un code brut : adresse lue, adresse à demander. Aucun autre n'est contacté.
    private static readonly (Regex Lien, string Brut)[] Sites =
    [
        (new(@"^https://maxroll\.gg/poe2/pob/([\w-]+)"), "https://maxroll.gg/poe2/api/pob/{0}"),
        (new(@"^https://pobb\.in/(?:pob/)?([\w-]+)"), "https://pobb.in/pob/{0}"),
        (new(@"^https://poe\.ninja/poe2/pob/(?:raw/)?([\w-]+)"), "https://poe.ninja/poe2/pob/raw/{0}"),
        (new(@"^https://poe2\.ninja/pob/([\w-]+)"), "https://poe.ninja/poe2/pob/raw/{0}"),
        (new(@"^https://poe2db\.tw/(?:\w+/)?pob/([\w-]+)"), "https://poe2db.tw/pob/{0}/raw"),
        (new(@"^https://pob\.codes/b/([\w-]+)"), "https://api.pob.codes/{0}/raw"),
        (new(@"^https://pastebin\.com/(?:raw/)?(\w+)"), "https://pastebin.com/raw/{0}"),
    ];
    private const int Max = 8_000_000;

    public static async Task<Perso> PersonnageAsync(string texte, string nom, Action<string>? avant = null)
    {
        texte = texte.Trim();
        if (texte.Length == 0) throw new ErreurCalcul("Collez d'abord un code ou un lien.");
        if (texte.StartsWith("http", StringComparison.OrdinalIgnoreCase)) texte = await TelechargerAsync(texte);
        string xml = texte.StartsWith('<') ? texte : Decoder(texte);
        var (classe, niveau) = Verifier(xml);
        nom = Propre(nom, classe);
        string dossier = Path.Combine(Calculs.Dossier, "Builds");
        Directory.CreateDirectory(dossier);
        avant?.Invoke(nom + ".xml");
        await File.WriteAllTextAsync(Path.Combine(dossier, nom + ".xml"), xml);
        return new(nom + ".xml", classe, niveau);
    }

    private static async Task<string> TelechargerAsync(string lien)
    {
        lien = lien.Split('\n', ' ')[0].Trim().Replace("http://", "https://").Replace("https://www.", "https://");
        foreach (var (motif, brut) in Sites)
            if (motif.Match(lien) is { Success: true } m)
                try
                {
                    using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = Max };
                    web.DefaultRequestHeaders.UserAgent.ParseAdd("PoE2Compagnon/1.1");
                    return (await web.GetStringAsync(string.Format(brut, m.Groups[1].Value))).Trim();
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { throw new ErreurCalcul("Ce site n'a pas donné le code. Ouvrez la page et copiez le code vous-même, puis collez-le ici."); }
        throw new ErreurCalcul(lien.Contains("poe.ninja") ? "C'est la page du personnage : cliquez dessus sur le bouton qui copie le code Path of Building, puis collez ce code ici."
            : lien.Contains("mobalytics") || lien.Contains("maxroll") ? "C'est un guide : téléchargez son fichier .build sur la page, puis ajoutez-le plus bas, dans « Build à suivre »."
            : "Je ne connais pas ce site. Copiez le code Path of Building de la page, puis collez-le ici.");
    }

    // Base64 « pour adresses », puis zlib.
    public static string Decoder(string code)
    {
        code = Blancs().Replace(code, "").Replace('-', '+').Replace('_', '/').TrimEnd('=');
        try
        {
            using var z = new ZLibStream(new MemoryStream(Convert.FromBase64String(code + new string('=', (4 - code.Length % 4) % 4))), CompressionMode.Decompress);
            using var sortie = new MemoryStream();
            var tampon = new byte[81920];
            for (int n; (n = z.Read(tampon)) > 0;)
            {
                sortie.Write(tampon, 0, n);
                if (sortie.Length > 4 * Max) throw new ErreurCalcul("Ce code est trop gros pour un build.");
            }
            return Encoding.UTF8.GetString(sortie.ToArray());
        }
        catch (Exception e) when (e is FormatException or InvalidDataException) { throw new ErreurCalcul("Ce texte n'est pas un code de build. Il manque peut-être un morceau : recopiez-le en entier."); }
    }

    private static (string Classe, int Niveau) Verifier(string xml)
    {
        try
        {
            using var r = XmlReader.Create(new StringReader(xml), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var x = XDocument.Load(r).Root!;
            if (x.Name.LocalName == "PathOfBuilding") throw new ErreurCalcul("C'est un build de Path of Exile 1. Il faut un build de Path of Exile 2.");
            if (x.Name.LocalName != "PathOfBuilding2" || x.Element("Build") is not { } b) throw new ErreurCalcul("Ce code ne contient pas de build de Path of Exile 2.");
            string sous = (string?)b.Attribute("ascendClassName") ?? "";
            return (sous is "" or "None" ? (string?)b.Attribute("className") ?? "" : sous, (int?)b.Attribute("level") ?? 1);
        }
        catch (Exception e) when (e is XmlException or FormatException) { throw new ErreurCalcul("Ce code de build est abîmé : recopiez-le en entier."); }
    }

    // ---- Guides (.build) ----

    public static GuideFichier LireGuide(string fichier)
    {
        try
        {
            if (new FileInfo(fichier).Length > Max) throw new ErreurCalcul("Ce fichier est trop gros pour un build.");
            var g = JsonNode.Parse(File.ReadAllText(fichier));
            if (g?["passives"] is not JsonArray p) throw new ErreurCalcul("Ce fichier .build ne contient pas d'arbre de talents.");
            return new(fichier, g["name"]?.GetValue<string>() is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(fichier), g["author"]?.GetValue<string>(), g["ascendancy"]?.GetValue<string>() ?? "", p.Count);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException) { throw new ErreurCalcul("Ce fichier n'est pas un build lisible."); }
    }

    public static GuideFichier[] Guides()
    {
        if (!Directory.Exists(DossierGuides)) return [];
        var l = new List<GuideFichier>();
        foreach (var f in Directory.EnumerateFiles(DossierGuides, "*.build").Order())
            try { l.Add(LireGuide(f)); } catch (ErreurCalcul) { }
        return [.. l];
    }

    // Range les guides là où le jeu les attend. Un zip (Mobalytics) peut en contenir plusieurs. Rien n'est écrasé.
    public static GuideFichier[] AjouterGuides(IEnumerable<string> fichiers)
    {
        Directory.CreateDirectory(DossierGuides);
        var l = new List<GuideFichier>();
        foreach (var f in fichiers)
            if (f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var tmp = Directory.CreateTempSubdirectory("compagnon");
                try
                {
                    using var z = ZipFile.OpenRead(f);
                    foreach (var e in z.Entries.Where(e => e.Name.EndsWith(".build", StringComparison.OrdinalIgnoreCase) && e.Length is > 0 and < Max).Take(20))
                    {
                        // Le nom seul, jamais le chemin écrit dans le zip.
                        string vers = Path.Combine(tmp.FullName, Propre(Path.GetFileNameWithoutExtension(e.Name), "guide") + ".build");
                        e.ExtractToFile(vers, true);
                        l.Add(Ranger(vers));
                    }
                }
                catch (InvalidDataException) { throw new ErreurCalcul("Ce fichier zip est abîmé."); }
                finally { tmp.Delete(true); }
            }
            else l.Add(Ranger(f));
        if (l.Count == 0) throw new ErreurCalcul("Aucun fichier .build là-dedans.");
        return [.. l];
    }

    private static GuideFichier Ranger(string fichier)
    {
        var g = LireGuide(fichier);
        byte[] contenu = File.ReadAllBytes(fichier);
        string nom = Propre(Path.GetFileNameWithoutExtension(fichier), g.Nom);
        for (int i = 1; ; i++)
        {
            string vers = Path.Combine(DossierGuides, i == 1 ? nom + ".build" : $"{nom} ({i}).build");
            if (!File.Exists(vers)) File.WriteAllBytes(vers, contenu);
            else if (!File.ReadAllBytes(vers).AsSpan().SequenceEqual(contenu)) continue;
            return g with { Fichier = vers };
        }
    }

    private static string Propre(string nom, string sinon)
    {
        nom = string.Concat(nom.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim(' ', '.');
        if (nom.Length == 0) nom = string.Concat(sinon.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim(' ', '.');
        return nom.Length > 60 ? nom[..60].Trim() : nom.Length == 0 ? "Build" : nom;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Blancs();
}
