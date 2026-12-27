using Poe2Pricer.Core.Market;

namespace Compagnon;

// Les prix de poe.ninja, relus toutes les 10 minutes. En cas de panne, les anciens restent.
public sealed class Prix(Func<Reglages> reglages, Func<bool> jeuOuvert, Action<string> etat) : IDisposable
{
    private readonly NinjaClient ninja = new();
    private readonly CancellationTokenSource fin = new();
    public volatile PriceBook? Livre;

    public async Task BoucleAsync()
    {
        while (!fin.IsCancellationRequested)
        {
            var pause = TimeSpan.FromMinutes(10);
            try
            {
                // Jeu fermé : rien à demander, sauf les prix du démarrage.
                while (Livre is not null && !jeuOuvert())
                    await Task.Delay(5000, fin.Token);
                if (Livre is null)
                    etat("Chargement des prix (environ 30 secondes)...");
                var ligue = reglages().Ligue ?? NinjaClient.DefaultLeague(await ninja.LeaguesAsync(fin.Token));
                Livre = Taux.Livre = await ninja.PricesAsync(ligue, fin.Token);
                etat($"Prix de {DateTime.Now:HH:mm}, ligue {ligue}.");
            }
            catch (OperationCanceledException) when (fin.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                Journal.Noter("prix : " + e.Message);
                etat(Livre is null ? "Pas de prix : poe.ninja ne répond pas, ou pas d'internet. Nouvel essai chaque minute, tout le reste marche." : "Prix non mis à jour, les anciens restent affichés.");
                pause = TimeSpan.FromMinutes(1);
            }
            try { await Task.Delay(pause, fin.Token); } catch (OperationCanceledException) { return; }
        }
    }

    public void Dispose() { fin.Cancel(); ninja.Dispose(); }
}

// Le prix d'une annonce en exalts. Le moteur le donne d'habitude ; quand le site lui refuse la table des
// monnaies, il ne donne rien, et toute la recherche semblerait vide : on compte alors avec les prix du jour.
public static class Taux
{
    public static volatile PriceBook? Livre;
    private static readonly Dictionary<string, string> noms = new() { ["annul"] = "Orb of Annulment", ["vaal"] = "Vaal Orb", ["regal"] = "Regal Orb", ["alch"] = "Orb of Alchemy", ["aug"] = "Orb of Augmentation", ["transmute"] = "Orb of Transmutation", ["mirror"] = "Mirror of Kalandra", ["gcp"] = "Gemcutter's Prism" };

    public static double Exalts(System.Text.Json.Nodes.JsonNode a)
    {
        if (a["exalted"]?.GetValue<double>() is > 0 and var ex) return ex;
        double montant = a["price"]?["amount"]?.GetValue<double>() ?? 0;
        return a["price"]?["currency"]?.GetValue<string>() is { } m ? montant * Un(m) : 0;
    }

    private static double Un(string monnaie)
    {
        if (monnaie == "exalted") return 1;
        if (Livre is not { ExaltedPerDivine: > 0 } l) return 0;
        if (monnaie == "divine") return (double)l.ExaltedPerDivine;
        if (monnaie == "chaos") return l.ChaosPerDivine > 0 ? (double)(l.ExaltedPerDivine / l.ChaosPerDivine) : 0;
        string nom = noms.GetValueOrDefault(monnaie) ?? l.Names.FirstOrDefault(n => string.Equals(new string([.. n.Replace("'", "").Select(c => char.IsLetterOrDigit(c) ? c : '-')]), monnaie, StringComparison.OrdinalIgnoreCase)) ?? "";
        return l.Find(nom) is { } p ? (double)(p.Divine * l.ExaltedPerDivine) : 0;
    }

    // Des annonces, mais aucun prix lisible : le dire, au lieu de « rien trouvé ».
    public static void Verifier(IReadOnlyCollection<System.Text.Json.Nodes.JsonNode> annonces)
    {
        if (annonces.Count > 0 && annonces.All(a => Exalts(a) <= 0)) throw new ErreurCalcul("Les annonces sont lues, mais les prix du jour manquent pour les comparer. Attendez que les prix soient chargés (en bas à gauche), puis relancez.");
    }
}

public static class Journal
{
    private static readonly Lock verrou = new();
    private static string Fichier => Path.Combine(AppContext.BaseDirectory, "journal.txt");

    public static void Noter(string ligne)
    {
        lock (verrou)
            try
            {
                if (File.Exists(Fichier) && new FileInfo(Fichier).Length > 1_000_000)
                    File.Delete(Fichier);
                File.AppendAllText(Fichier, $"{DateTime.Now:dd/MM HH:mm:ss}  {ligne}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
