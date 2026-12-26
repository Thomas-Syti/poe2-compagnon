using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using Poe2Pricer.Core;

namespace Compagnon;

// Les images de l'équipement. Leur adresse vient de la fiche du personnage déjà reçue du site
// officiel ; elles sont prises une fois sur le serveur d'images du créateur du jeu, puis gardées.
public static class Icones
{
    private static readonly HttpClient web = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static string Dossier => Path.Combine(AppContext.BaseDirectory, "icones");
    private static string Index => Path.Combine(Dossier, "index.json");

    private static string Place(string id, int x) => id switch
    {
        "Weapon" => "Weapon 1", "Weapon2" => "Weapon 1 Swap", "Weapon3" => "Weapon 1 Set 3",
        "Offhand" => "Weapon 2", "Offhand2" => "Weapon 2 Swap", "Offhand3" => "Weapon 2 Set 3",
        "Helm" => "Helmet", "BodyArmour" => "Body Armour", "Ring" => "Ring 1", "Ring2" => "Ring 2",
        "Flask" => x < 2 ? $"Flask {x + 1}" : $"Charm {x - 1}", _ => id,
    };

    // Place de l'objet (ou nom, pour un joyau) -> fichier de l'image.
    public static async Task<Dictionary<string, string>> LireAsync(string personnage)
    {
        Dictionary<string, string> l = [];
        try { if (File.Exists(Index)) l = JsonFiles.Read<Dictionary<string, string>>(Index); }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException) { }
        try
        {
            string fiche = Path.Combine(Calculs.Dossier, "poe_api_response.json");
            if (!File.Exists(fiche) || JsonNode.Parse(await File.ReadAllTextAsync(fiche)) is not JsonObject r || r["character"] is not JsonObject c || c["name"]?.GetValue<string>() != personnage) return l;
            var neuf = new Dictionary<string, string>();
            foreach (var o in (c["equipment"]?.AsArray() ?? []).Concat(c["jewels"]?.AsArray() ?? []))
            {
                if (o?["icon"]?.GetValue<string>() is not { } adresse || !Uri.TryCreate(adresse, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != "web.poecdn.com") continue;
                string id = o["inventoryId"]?.GetValue<string>() ?? "", cle = id is "" or "PassiveJewels" ? o["name"]?.GetValue<string>() ?? "" : Place(id, o["x"]?.GetValue<int>() ?? 0);
                string fichier = Path.Combine(Dossier, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(u.AbsolutePath)))[..24] + ".png");
                if (!File.Exists(fichier))
                {
                    var octets = await web.GetByteArrayAsync(u);
                    if (octets.Length is < 100 or > 3_000_000) continue;
                    Directory.CreateDirectory(Dossier);
                    await File.WriteAllBytesAsync(fichier, octets);
                }
                neuf[cle] = Path.GetFileName(fichier);
            }
            if (neuf.Count == 0) return l;
            JsonFiles.Write(Index, neuf);
            return neuf;
        }
        catch (Exception e) when (e is IOException or JsonException or HttpRequestException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException) { Journal.Noter("icônes : " + e.Message); return l; }
    }

    public static BitmapSource? Image(string? fichier)
    {
        if (fichier is null) return null;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.UriSource = new Uri(Path.Combine(Dossier, fichier));
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException or ArgumentException) { return null; }
    }
}
