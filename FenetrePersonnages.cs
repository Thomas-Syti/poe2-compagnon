using System.Windows;
using System.Windows.Controls;
using static Compagnon.Deco;

namespace Compagnon;

// Les personnages gardés : en changer, revenir à une version d'avant, et un import raté qui n'efface jamais le bon.
public sealed partial class Fenetre
{
    private string? fichierOuvert; // celui que le moteur a ouvert
    private DateTime DateImport() => (fichierOuvert ?? Personnages.Dernier()) is { } f ? Personnages.Date(f) : DateTime.Now;

    // Ouvre un personnage et vérifie qu'il se calcule ; sinon remet ce qu'il y avait.
    private static async Task OuvrirVerifieAsync(Calculs calculs, Personnage perso, string fichier, string? avant, string? precedent)
    {
        try
        {
            await calculs.AppelerAsync("build_open", new() { ["path"] = fichier, ["discard_unsaved"] = true });
            await perso.TrouverPrincipaleAsync();
            await perso.LireAsync();
            if (perso.V("Life") < 1 || perso.Niveau < 1 || perso.Classe is "" or "None") throw new ErreurCalcul("Ce build est vide ou incomplet : recopiez-le en entier.");
        }
        catch (Exception e) when (e is ErreurCalcul or HttpRequestException or OperationCanceledException)
        {
            Personnages.Remettre(fichier, avant);
            if (precedent is not null && Personnages.Tous().Contains(precedent)) { await calculs.AppelerAsync("build_open", new() { ["path"] = precedent, ["discard_unsaved"] = true }); await perso.LireAsync(); }
            throw new ErreurCalcul(e.Message + (precedent is null ? " Rien n'a été gardé." : " Votre personnage d'avant est toujours là."));
        }
    }

    private async Task OuvrirImporteAsync(Import.Perso p, string? avant)
    {
        string? precedent = fichierOuvert ?? Personnages.Dernier();
        await Task.Run(() => OuvrirVerifieAsync(calculs, perso, p.Fichier, avant, precedent));
        Personnages.Retenir(p.Fichier, true);
        await ChargerAsync();
    }

    private async Task ChangerPersonnageAsync(string fichier)
    {
        try
        {
            Dire("Ouverture du personnage...");
            if (!await Task.Run(calculs.OuvrirAsync)) { Dire(calculs.Etat); return; }
            await LibererAsync();
            await Task.Run(() => calculs.AppelerAsync("build_open", new() { ["path"] = fichier, ["discard_unsaved"] = true }));
            Personnages.Retenir(fichier, false);
            (offres, besoins, comparaison, derniers) = (null, null, null, null);
            await ChargerAsync();
            Dire($"{perso.Nom} est ouvert : {perso.Classe} niveau {perso.Niveau}.");
            Aller(courante);
        }
        catch (Exception e) when (Prevu(e)) { Dire(e.Message); }
    }

    private async Task RevenirAsync(string fichier, Personnages.Version v)
    {
        try
        {
            string texte = await File.ReadAllTextAsync(v.Fichier);
            string? avant = Personnages.Texte(fichier);
            Personnages.Garder(fichier);
            Personnages.Remettre(fichier, texte);
            await OuvrirImporteAsync(new(fichier, "", 0), avant);
            Dire($"Version du {v.Quand:dd/MM à HH:mm} remise. L'autre est gardée dans la liste.");
            Aller(courante);
        }
        catch (Exception e) when (Prevu(e) || e is UnauthorizedAccessException) { Dire(e.Message); }
    }

    private FrameworkElement? CartePersonnages()
    {
        var tous = Personnages.Tous();
        if (tous.Length == 0) return null;
        string ici = fichierOuvert ?? Personnages.Dernier() ?? "";
        var l = new List<UIElement>();
        if (tous.Length > 1) l.Add(Choix([.. tous.Select(f => Path.GetFileNameWithoutExtension(f))], Path.GetFileNameWithoutExtension(ici), v => _ = ChangerPersonnageAsync(v + ".xml")));
        l.Add(T($"{Path.GetFileNameWithoutExtension(ici)}{(perso.Connu ? $", {perso.Classe} niveau {perso.Niveau}" : "")}, {(Calculs.Compte ? "mis à jour" : "importé")} {Il_y_a(Personnages.Date(ici))}. Rouvert tout seul au prochain lancement.", 15));
        var versions = Personnages.Versions(ici);
        if (versions.Length > 0) l.Add(Repli("versions", $"Versions d'avant ({versions.Length})", "Pour revenir en arrière après un mauvais import", false, () =>
        [
            .. versions.Select(v =>
            {
                var b = Bouton("Revenir à celle-ci", () => _ = RevenirAsync(ici, v), true);
                b.Margin = new(12, 2, 0, 2);
                DockPanel.SetDock(b, Dock.Right);
                return (UIElement)new DockPanel { Children = { b, T($"Du {v.Quand:dd/MM à HH:mm}", 15) } };
            }),
            T(Calculs.Compte ? "La prochaine mise à jour depuis le jeu reprendra l'état réel de votre personnage." : "La version actuelle est gardée elle aussi avant de changer.", 13, Doux),
        ]));
        return Carte(tous.Length > 1 ? "Vos personnages" : "Votre personnage gardé", [.. l]);
    }
}
