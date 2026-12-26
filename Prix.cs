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
                Livre = await ninja.PricesAsync(ligue, fin.Token);
                etat($"Prix de {DateTime.Now:HH:mm}, ligue {ligue}.");
            }
            catch (OperationCanceledException) when (fin.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                Journal.Noter("prix : " + e.Message);
                etat(Livre is null ? "poe.ninja ne répond pas, nouvel essai dans 1 minute." : "Prix non mis à jour, les anciens restent affichés.");
                pause = TimeSpan.FromMinutes(1);
            }
            try { await Task.Delay(pause, fin.Token); } catch (OperationCanceledException) { return; }
        }
    }

    public void Dispose() { fin.Cancel(); ninja.Dispose(); }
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
