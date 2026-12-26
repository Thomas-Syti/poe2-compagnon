using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

namespace Compagnon;

public sealed record Tas(string Nom, int Nombre, bool Sur);
public sealed record Onglet(DateTime Vu, Tas[] Tas);

// Ce que contiennent les onglets spéciaux du coffre, lu à l'écran quand le joueur les ouvre : le
// créateur du jeu ne donne pas accès au coffre de Path of Exile 2 autrement (fortune.json).
public static class Fortune
{
    private static readonly Lock verrou = new();
    private static string Fichier => Path.Combine(AppContext.BaseDirectory, "fortune.json");
    private static Dictionary<string, Onglet>? onglets;
    public static event Action? Change;

    public static IReadOnlyDictionary<string, Onglet> Lire()
    {
        lock (verrou)
        {
            try { onglets ??= File.Exists(Fichier) ? JsonFiles.Read<Dictionary<string, Onglet>>(Fichier) : []; }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { onglets = []; }
            return new Dictionary<string, Onglet>(onglets);
        }
    }

    // defaut : le nombre retenu pour une pile illisible jamais vue avant.
    // Nombre null : case cachée ou illisible, l'ancien nombre reste, marqué « à revoir ».
    public static void Noter(string onglet, (string Nom, int? Nombre)[] vus, int defaut = 0)
    {
        var avant = Lire().GetValueOrDefault(onglet)?.Tas.ToDictionary(t => t.Nom) ?? [];
        Tas[] tas = [.. vus.GroupBy(v => v.Nom).Select(g =>
        {
            var lus = g.Select(v => v.Nombre).ToArray();
            return lus.All(n => n is not null) ? new Tas(g.Key, lus.Sum(n => n!.Value), true) : new Tas(g.Key, avant.GetValueOrDefault(g.Key)?.Nombre ?? defaut * lus.Length, false);
        }).Where(t => t.Nombre > 0 || !t.Sur)];
        if (avant.Count == tas.Length && tas.All(t => avant.GetValueOrDefault(t.Nom) is { } a && a.Nombre == t.Nombre)) return;
        lock (verrou)
        {
            // Le bilan du jour part de ce qu'on savait avant le premier changement de la journée.
            var jour = LireJour();
            if (jour.Date != DateTime.Today) jour = new(DateTime.Today, new(onglets!));
            jour.Onglets.TryAdd(onglet, new(DateTime.Now, tas));
            try { JsonFiles.Write(FichierJour, jour); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("bilan : " + e.Message); }
            onglets![onglet] = new(DateTime.Now, tas);
            try { JsonFiles.Write(Fichier, onglets); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Journal.Noter("fortune : " + e.Message); }
        }
        Change?.Invoke();
    }

    public sealed record Jour(DateTime Date, Dictionary<string, Onglet> Onglets);
    private static string FichierJour => Path.Combine(AppContext.BaseDirectory, "bilan-jour.json");

    private static Jour LireJour()
    {
        try { return File.Exists(FichierJour) ? JsonFiles.Read<Jour>(FichierJour) : new(default, []); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { return new(default, []); }
    }

    // Ce qui a changé aujourd'hui, objet par objet, au prix du moment.
    public static (DateTime Depuis, decimal Gain, (string Nom, int Ecart, decimal Valeur)[] Lignes)? Bilan(PriceBook livre)
    {
        var maintenant = Lire();
        Jour jour;
        lock (verrou) jour = LireJour();
        if (jour.Date != DateTime.Today || jour.Onglets.Count == 0) return null;
        var l = new Dictionary<string, int>();
        foreach (var (nom, avant) in jour.Onglets)
        {
            if (!maintenant.TryGetValue(nom, out var apres)) continue;
            // Un nombre mal lu d'un côté ou de l'autre ferait un faux gain.
            var flous = avant.Tas.Concat(apres.Tas).Where(t => !t.Sur).Select(t => t.Nom).ToHashSet();
            foreach (var t in apres.Tas.Where(t => !flous.Contains(t.Nom))) l[t.Nom] = l.GetValueOrDefault(t.Nom) + t.Nombre;
            foreach (var t in avant.Tas.Where(t => !flous.Contains(t.Nom))) l[t.Nom] = l.GetValueOrDefault(t.Nom) - t.Nombre;
        }
        var lignes = l.Where(x => x.Value != 0).Select(x => (x.Key, x.Value, x.Value * (livre.Find(x.Key)?.Divine ?? 0))).OrderByDescending(x => Math.Abs(x.Item3)).ToArray();
        return (jour.Onglets.Values.Min(o => o.Vu), lignes.Sum(x => x.Item3), lignes);
    }

    public static decimal Valeur(Onglet o, PriceBook livre) => o.Tas.Sum(t => t.Nombre * (livre.Find(t.Nom)?.Divine ?? 0));
    public static int Compte(string nom) => Lire().Values.SelectMany(o => o.Tas).Where(t => t.Nom == nom).Sum(t => t.Nombre);
}
