using Microsoft.Win32;

namespace Compagnon;

// « Démarrer avec Windows » : une seule entrée, pour cet utilisateur, retirée en décochant.
public static class Demarrage
{
    private const string Cle = @"Software\Microsoft\Windows\CurrentVersion\Run", Nom = "PoE2 Compagnon";
    private static string Commande => $"\"{Environment.ProcessPath}\" --discret";

    public static bool Actif
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Cle); return k?.GetValue(Nom) as string == Commande; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Cle);
            if (value) k.SetValue(Nom, Commande);
            else k.DeleteValue(Nom, false);
        }
    }
}
