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
    public static Module[] Creer(Services s) => [.. Tous(s).Where(m => (Calculs.Compte || m.Cle != "bases") && (Calculs.Present || m.Cle is not ("talents" or "marche")))];
    private static Module[] Tous(Services s) => [new Modules.ModuleRituel(s), new Modules.ModuleUniques(s), new Modules.ModuleMonnaies(s), new Modules.ModuleBases(s), new Modules.ModuleCoffre(s), new Modules.ModuleWaystones(s), new Modules.ModuleTablettes(s), new Modules.ModuleComparer(s), new Modules.ModuleMarche(s), new Modules.ModuleAtlas(s), new Modules.ModuleTalents(s), new Modules.ModuleInventaire(s)];

    public void Demarrer()
    {
        _ = Task.Run(VeilleAsync);
        foreach (var m in Modules)
            _ = Task.Run(() => BoucleAsync(m));
    }

    // Un réglage vient de changer : chaque module le voit tout de suite, sans finir son attente.
    public void Reveiller() => Interlocked.Exchange(ref reveil, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    private TaskCompletionSource reveil = new(TaskCreationOptions.RunContinuationsAsynchronously);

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
        DateTime depuis = default;
        while (!fin.IsCancellationRequested)
        {
            int pause;
            var signal = Volatile.Read(ref reveil).Task; // pris avant le regard : un changement pendant celui-ci compte aussi
            try
            {
                if (Jeu.Ouvert && services.Reglages.Tourne(m.Cle) && services.Affichage.Exclue)
                {
                    actif = true;
                    pause = await m.TourAsync(Jeu);
                    // De retour : on ne le montre qu'après ce premier regard, l'écran a pu changer entre-temps.
                    if (suspendus.TryRemove(m.Cle, out _)) services.Affichage.Actualiser();
                    if (global::Compagnon.Jeu.Seul is { } seul && seul != m.Cle) pause = Math.Max(pause, 900);
                }
                else
                {
                    // Éteint : il ne regarde plus rien, mais garde une minute ce qu'il a lu, pour revenir tout de suite.
                    if (actif && Jeu.Ouvert && suspendus.TryAdd(m.Cle, true))
                    {
                        depuis = DateTime.UtcNow;
                        if (global::Compagnon.Jeu.Seul == m.Cle) global::Compagnon.Jeu.Seul = null;
                        services.Affichage.Actualiser();
                    }
                    else if (actif && (!Jeu.Ouvert || DateTime.UtcNow - depuis > TimeSpan.FromMinutes(1))) { m.Effacer(); m.Liberer(); suspendus.TryRemove(m.Cle, out _); actif = false; }
                    pause = 1000;
                }
            }
            catch (Exception e)
            {
                Journal.Noter($"{m.Cle} : {e}");
                m.Effacer();
                pause = 3000;
            }
            await Task.WhenAny(signal, Task.Delay(pause, fin.Token));
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> suspendus = new();
    public bool Suspendu(string cle) => suspendus.ContainsKey(cle);

    private async Task<bool> Pause(int ms)
    {
        try { await Task.Delay(ms, fin.Token); return true; }
        catch (OperationCanceledException) { return false; }
    }

    public void Dispose() => fin.Cancel();
}
