using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Compagnon;

// Options de lancement de Steam : "PoE2 Compagnon.exe" --steam %command%
// Steam nous donne la commande du jeu. Le jeu part en premier, quoi qu'il arrive ensuite au
// Compagnon ; ce petit lanceur attend sa fin pour que Steam sache que le jeu tourne.
public static class Steam
{
    // Ouvre le Compagnon sans fenêtre (--discret), par l'Explorateur : lancé directement, il
    // recevrait l'interface de Steam comme s'il était le jeu.
    public static string Raccourci => Path.Combine(AppContext.BaseDirectory, "Avec le jeu.lnk");
    public static string Ligne => $"\"{Environment.ProcessPath}\" --steam %command%";

    public static string Temoin => Path.Combine(AppContext.BaseDirectory, "en-cours");

    // Le raccourci contient l'adresse complète du programme : il se fait sur place, au premier lancement.
    public static void Preparer()
    {
        if (File.Exists(Raccourci) || Environment.ProcessPath is not { } moi) return;
        try
        {
            dynamic outil = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var l = outil.CreateShortcut(Raccourci);
            (l.TargetPath, l.Arguments, l.WorkingDirectory) = (moi, "--discret", AppContext.BaseDirectory);
            l.Save();
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { Journal.Noter("raccourci pour Steam : " + e.Message); }
    }

    private static bool Ouvrir()
    {
        if (!File.Exists(Raccourci)) return false;
        using (Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = false, ArgumentList = { Raccourci } })) { }
        return true;
    }

    public static int Lancer(string[] commande)
    {
        if (commande.Length == 0) return 1;
        Process? jeu;
        try
        {
            var depart = new ProcessStartInfo(commande[0]) { UseShellExecute = false, WorkingDirectory = Environment.CurrentDirectory };
            foreach (var a in commande.Skip(1)) depart.ArgumentList.Add(a);
            jeu = Process.Start(depart);
        }
        catch (Exception e)
        {
            Journal.Noter("Steam : le jeu ne démarre pas : " + e.Message);
            System.Windows.MessageBox.Show("Le jeu n'a pas pu démarrer :\n" + e.Message + "\n\nVous pouvez vider les options de lancement dans Steam.", "PoE2 Compagnon");
            return 1;
        }
        try
        {
            if (!Ouvrir())
                Journal.Noter("Steam : raccourci « Avec le jeu » absent");
        }
        catch (Exception e) { Journal.Noter("Steam : Compagnon non ouvert : " + e.Message); }
        // Un plantage laisse le témoin en place : on rouvre, trois fois au plus. Quitté normalement par le
        // joueur, le Compagnon l'efface et reste fermé.
        int secours = 0;
        while (jeu is not null && !jeu.WaitForExit(5000))
            try
            {
                if (secours >= 3 || !File.Exists(Temoin) || File.GetLastWriteTimeUtc(Temoin) > DateTime.UtcNow.AddSeconds(-15)) continue;
                if (Mutex.TryOpenExisting(@"Local\RitualHelper", out var ouvert)) { ouvert.Dispose(); continue; }
                secours++;
                File.Delete(Temoin);
                Journal.Noter("le Compagnon s'est arrêté tout seul : il est rouvert");
                Ouvrir();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { secours++; }
        return jeu?.ExitCode ?? 0;
    }
}
