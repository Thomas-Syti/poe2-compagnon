using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Windows.Media;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

namespace Compagnon.Modules;

// Objets normaux (blancs) qui se vendent : leur prix vient des annonces du site de vente, car
// poe.ninja ne les suit pas. Une demande par objet, gardée deux heures.
public sealed class ModuleBases(Services s) : ModuleInfobulle(s)
{
    public override string Cle => "bases";
    public override string Nom => "Prix des ceintures normales";
    public override string Aide => "Utility Belt et Heavy Belt blanches : prix courant des annonces.";

    // D'autres objets normaux s'ajoutent ici, avec leur place.
    private static readonly (string Nom, string Place)[] Suivis = [("Utility Belt", "Belt"), ("Heavy Belt", "Belt")];
    private static readonly ConcurrentDictionary<string, (Task<Cours?> Prix, DateTime Quand)> connus = new();

    // En exalts : le prix du milieu, et l'écart entre les annonces bon marché.
    public sealed record Cours(decimal Milieu, decimal Bas, decimal Haut);

    // Le dernier prix connu, gardé sur le disque : le site refuse parfois de répondre tout de suite.
    private static string Fichier => Path.Combine(AppContext.BaseDirectory, "prix", "bases.json");
    private static readonly ConcurrentDictionary<string, Cours> anciens = Charger();
    private static ConcurrentDictionary<string, Cours> Charger()
    {
        try { return File.Exists(Fichier) ? new(JsonFiles.Read<Dictionary<string, Cours>>(Fichier)) : []; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { return []; }
    }

    private static (string Nom, string Place)? Trouver(Infobulle i)
    {
        if (i.Genre != "white") return null;
        // « Superior Heavy Belt » compte aussi ; une ou deux lettres mal lues sont tolérées.
        foreach (var t in i.Titre)
        {
            string lu = Lettres(t).Replace("superior", "").Replace("exceptional", "");
            foreach (var b in Suivis) if (TitleReader.Distance(lu, Lettres(b.Nom)) <= 1) return b;
        }
        return null;
    }

    private static string Lettres(string t) => new([.. t.ToLowerInvariant().Where(char.IsAsciiLetter)]);

    // Demandés d'avance, le jeu une fois lancé, pour ne pas attendre au premier survol.
    private readonly DateTime depuis = DateTime.UtcNow;
    private bool avance;
    public override Task<int> TourAsync(Jeu jeu)
    {
        if (!avance && DateTime.UtcNow - depuis > TimeSpan.FromSeconds(40) && S.Personnage?.Connu == true)
        {
            avance = true;
            _ = Task.Run(async () => { foreach (var b in Suivis) await PrixAsync(b); });
        }
        return base.TourAsync(jeu);
    }

    protected override Action<DrawingContext>? Rapide(Infobulle i, PriceBook livre) =>
        Trouver(i) is { } b ? dc => ModuleUniques.Peindre(dc, [(i.Barre, new Estimation($"{b.Nom} : prix en cours de lecture...", Avis.Laisser, 0))]) : null;

    protected override async Task<Action<DrawingContext>?> VoirAsync(Infobulle i, PriceBook livre)
    {
        if (Trouver(i) is not { } b || livre.ExaltedPerDivine <= 0) return null;
        if ((await PrixAsync(b) ?? anciens.GetValueOrDefault(b.Nom)) is not { } c)
        {
            Dire($"{b.Nom} : prix indisponible");
            return dc => ModuleUniques.Peindre(dc, [(i.Barre, new Estimation($"{b.Nom} : prix indisponible, réessayez plus tard", Avis.PeuSur, 0))]);
        }
        string E(decimal ex) => Conseil.Ecrire(new Price(ex / livre.ExaltedPerDivine, livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine });
        bool vendre = c.Milieu >= S.Reglages.UniqueDes;
        string texte = $"{(vendre ? "À VENDRE" : "MARCHAND")} : {b.Nom}  environ {E(c.Milieu)}   (annonces de {E(c.Bas)} à {E(c.Haut)})";
        Dire(texte);
        return dc => ModuleUniques.Peindre(dc, [(i.Barre, new Estimation(texte, vendre ? Avis.Prendre : Avis.Laisser, c.Milieu / livre.ExaltedPerDivine))]);
    }

    private Task<Cours?> PrixAsync((string Nom, string Place) b)
    {
        // Échec : nouvel essai au bout d'une minute seulement, pour ne pas insister auprès du site.
        if (connus.TryGetValue(b.Nom, out var k) && DateTime.UtcNow - k.Quand < (k.Prix is { IsCompletedSuccessfully: true, Result: null } ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(2))) return k.Prix;
        var demande = Task.Run(() => DemanderAsync(b));
        connus[b.Nom] = (demande, DateTime.UtcNow);
        return demande;
    }

    private async Task<Cours?> DemanderAsync((string Nom, string Place) b)
    {
        if (S.Personnage?.Calculs is not { } calculs) return null;
        try
        {
            if (!await calculs.OuvrirAsync()) return null;
            var r = await calculs.AppelerAsync("trade_search", new()
            {
                ["slot"] = b.Place, ["pages"] = 2, ["limit"] = 20,
                ["query"] = new JsonObject
                {
                    ["query"] = new JsonObject
                    {
                        ["status"] = new JsonObject { ["option"] = "securable" }, ["type"] = b.Nom, ["stats"] = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray() }),
                        ["filters"] = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["rarity"] = new JsonObject { ["option"] = "normal" } } } },
                    },
                    ["sort"] = new JsonObject { ["price"] = "asc" },
                },
            }, 120);
            decimal[] prix = [.. (r["listings"]?.AsArray() ?? []).Select(l => l is null ? 0 : (decimal)Taux.Exalts(l)).Where(p => p > 0).Order()];
            if (prix.Length < 3) return null;
            // Les deux ou trois premières annonces sont souvent des erreurs ou des appâts.
            var cours = new Cours(prix[prix.Length / 2], prix[prix.Length / 5], prix[^1]);
            anciens[b.Nom] = cours;
            try { Directory.CreateDirectory(Path.GetDirectoryName(Fichier)!); JsonFiles.Write(Fichier, anciens.ToDictionary()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("bases : " + e.Message); }
            return cours;
        }
        catch (Exception e) when (e is ErreurCalcul or HttpRequestException or OperationCanceledException or IOException) { Journal.Noter($"bases : {e.Message}"); return null; }
    }
}
