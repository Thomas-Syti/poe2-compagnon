using System.Text.Json.Nodes;
using System.Windows.Media;
using Poe2Pricer.Core.Market;

namespace Compagnon.Modules;

// Combien se vendrait un objet rare : les annonces du site officiel qui ont les mêmes lignes.
public static class Vente
{
    public static bool Convient(string texte) =>
        texte.Contains("Rarity: Rare") && !texte.StartsWith("Item Class: Waystone") && !texte.StartsWith("Item Class: Tablet") && !texte.Contains("Unidentified");

    public static async Task<(string Texte, Brush Couleur)[]> EstimerAsync(Calculs calculs, string texte, PriceBook? livre)
    {
        try { return Lire(await calculs.AppelerAsync("trade_price", new() { ["item"] = texte, ["maxSearches"] = 2, ["listings"] = 0 }, 70), livre); }
        catch (ErreurCalcul e)
        {
            return [(e.Message.Contains("logged in") ? "Prix de vente : connectez-vous dans le Compagnon" : e.Message.Contains("limit", StringComparison.OrdinalIgnoreCase) ? "Prix de vente : le site demande d'attendre un peu" : "Prix de vente : pas de réponse du site", Trait.Gris)];
        }
    }

    public static (string Texte, Brush Couleur)[] Lire(JsonNode r, PriceBook? livre)
    {
        decimal D(string quoi) => r["price"]?[quoi]?["divine"] is JsonValue v && v.TryGetValue<decimal>(out var d) ? d : 0;
        decimal X(string quoi) => r["price"]?[quoi]?["exalted"] is JsonValue v && v.TryGetValue<decimal>(out var d) ? d : 0;
        decimal taux = r["divineInExalted"] is JsonValue t && t.TryGetValue<decimal>(out var e) && e > 0 ? e : livre?.ExaltedPerDivine ?? 0;
        if (X("fair") <= 0 || taux <= 0) return [("Prix de vente : aucune annonce assez proche", Trait.Gris)];
        string P(string quoi) => Conseil.Ecrire(new Price(Math.Max(D(quoi), X(quoi) / taux), taux, null, "") { ChaosPerDivine = livre?.ChaosPerDivine ?? 0 });
        int annonces = r["searches"]?.AsArray().LastOrDefault()?["total"]?.GetValue<int>() ?? 0;
        bool sur = r["confidence"]?.GetValue<string>() == "high";
        decimal juste = X("fair");
        var l = new List<(string, Brush)> { ($"Se vend environ {P("fair")}{(P("quickSale") != P("fair") ? $" (vite : {P("quickSale")})" : "")}, {annonces:#,0} annonces proches{(sur ? "" : ", prix peu sûr")}", juste >= taux ? Trait.Or : juste >= 14 ? Trait.Vert : Trait.Gris) };
        // Lignes que la recherche a dû laisser de côté : l'objet peut valoir plus.
        var ignorees = (r["notes"]?.AsArray() ?? []).Select(n => n!.GetValue<string>()).FirstOrDefault(n => n.StartsWith("Loosened: left out "));
        if (ignorees is not null)
        {
            string s = ignorees["Loosened: left out ".Length..].TrimEnd('.').Replace("#% ", "").Replace("# to # ", "").Replace("# to ", "").Replace("# ", "");
            foreach (var bout in Couper("Peut valoir plus, sans compter : " + s, 62)) l.Add((bout, Trait.Jaune));
        }
        return [.. l];
    }

    private static IEnumerable<string> Couper(string s, int large)
    {
        while (s.Length > large)
        {
            int i = s.LastIndexOf(' ', large);
            if (i <= 0) break;
            yield return s[..i];
            s = "   " + s[(i + 1)..];
        }
        yield return s;
    }
}
