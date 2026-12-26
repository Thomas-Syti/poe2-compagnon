using Poe2Pricer.Core;

namespace Compagnon;

// Surveille l'ouverture du jeu et fait tourner chaque module dans sa propre boucle : un module
// lent ou en erreur ne gêne pas les autres.
public sealed class Moteur(Services services) : IDisposable
{
    private readonly CancellationTokenSource fin = new();
    public Jeu Jeu { get; } = new();
    public Module[] Modules { get; } = Creer(services);
    public event Action? JeuOuvert, JeuFerme;

    // La liste des modules : c'est ici qu'on en ajoute.
    // Trois demandent le moteur de calcul : absents de l'édition légère.
    public static Module[] Creer(Services s) => [.. Tous(s).Where(m => (Calculs.Compte || m.Cle != "bases") && (Calculs.Present || m.Cle != "talents"))];
    private static Module[] Tous(Services s) => [new Modules.ModuleRituel(s), new Modules.ModuleUniques(s), new Modules.ModuleMonnaies(s), new Modules.ModuleBases(s), new Modules.ModuleCoffre(s), new Modules.ModuleWaystones(s), new Modules.ModuleTablettes(s), new Modules.ModuleComparer(s), new Modules.ModuleAtlas(s), new Modules.ModuleTalents(s), new Modules.ModuleInventaire(s)];

    public void Demarrer()
    {
        _ = Task.Run(VeilleAsync);
        foreach (var m in Modules)
            _ = Task.Run(() => BoucleAsync(m));
    }

    public void Relire() { foreach (var m in Modules) m.Relire(); }

    private async Task VeilleAsync()
    {
        bool avant = false;
        while (!fin.IsCancellationRequested)
        {
            bool ouvert = Jeu.Chercher();
            if (ouvert != avant)
            {
                Journal.Noter(ouvert ? "jeu ouvert" : "jeu fermé");
                (ouvert ? JeuOuvert : JeuFerme)?.Invoke();
                if (!ouvert) services.Infobulles.Liberer();
                avant = ouvert;
            }
            if (ouvert) Session.Lire();
            if (GameCapture.Bilan(TimeSpan.FromMinutes(2)) is { } bilan && ouvert) Journal.Noter("charge : " + bilan);
            if (!await Pause(3000)) return;
        }
    }

    private async Task BoucleAsync(Module m)
    {
        bool actif = false;
        while (!fin.IsCancellationRequested)
        {
            int pause;
            try
            {
                if (Jeu.Ouvert && services.Reglages.Actif(m.Cle) && services.Affichage.Exclue)
                {
                    actif = true;
                    pause = await m.TourAsync(Jeu);
                    if (global::Compagnon.Jeu.Seul is { } seul && seul != m.Cle) pause = Math.Max(pause, 900);
                }
                else
                {
                    if (actif) { m.Effacer(); m.Liberer(); actif = false; }
                    pause = 1000;
                }
            }
            catch (Exception e)
            {
                Journal.Noter($"{m.Cle} : {e}");
                m.Effacer();
                pause = 3000;
            }
            if (!await Pause(pause)) return;
        }
    }

    private async Task<bool> Pause(int ms)
    {
        try { await Task.Delay(ms, fin.Token); return true; }
        catch (OperationCanceledException) { return false; }
    }

    public void Dispose() => fin.Cancel();
}
