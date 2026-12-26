using System.Globalization;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

namespace Compagnon;

public enum Avis { Laisser, AVoir, Prendre, Top, PeuSur, Survoler, SansPrix }

public sealed record Ligne(Box Cadre, string Nom, Avis Avis, string Texte, decimal Divine)
{
    public int? Cout { get; init; } // en Tribute, une fois l'objet survolé
    public string? Peut { get; init; } // un Omen grisé : le plus cher de ceux qu'il peut être
    public bool Cachee { get; init; } // sous une infobulle en ce moment
}

// L'avis sur un objet ne dépend que de son prix ; le Tribute est compté à part (Tribut).
public static class Conseil
{
    public static Ligne[] Pour(IEnumerable<ItemMatch> objets, PriceBook prix, Reglages r, Func<string, string?>? nomDe = null)
    {
        var lignes = new List<Ligne>();
        var (connus, blocs) = Regrouper([.. objets]);
        // Un seul « ? » par objet inconnu : souvent un rare, un magique ou un unique trop récent.
        lignes.AddRange(blocs.Select(b => new Ligne(b, "Non reconnu", Avis.SansPrix, "?", -1)));
        foreach (var o in connus)
        {
            if (o.Uncertain)
            {
                // Objet grisé dont l'image existe en plusieurs versions : l'infobulle donne le nom.
                // S'il peut valoir cher, on le dit tout de suite.
                var cher = (o.Group ?? []).Select(g => nomDe?.Invoke(g)).OfType<string>().Select(n => (Nom: n, Prix: prix.Find(n))).Where(x => x.Prix is { Thin: false }).OrderByDescending(x => x.Prix!.Divine).FirstOrDefault();
                // Collé à un objet inconnu, c'est peut-être un morceau de son image : pas de prix.
                bool colle = blocs.Any(b => b.X <= o.Bounds.Right + 4 && o.Bounds.X <= b.Right + 4 && b.Y <= o.Bounds.Bottom + 4 && o.Bounds.Y <= b.Bottom + 4);
                bool vaut = !colle && cher.Prix is { } pc && AvisDe(pc, r) is (Avis.Top or Avis.Prendre);
                lignes.Add(new(o.Bounds, "Objet grisé", Avis.Survoler, vaut ? Ecrire(cher.Prix!) + " ?" : "!", -1) { Peut = vaut ? $"{cher.Nom}   {Ecrire(cher.Prix!)}" : null });
                continue;
            }
            if (prix.Find(o.Name) is not { } p)
            {
                lignes.Add(new(o.Bounds, o.Name, Avis.SansPrix, "?", -1));
                continue;
            }
            lignes.Add(new(o.Bounds, o.Name, AvisDe(p, r), Ecrire(p), p.Divine));
        }
        return [.. lignes.OrderBy(l => l.Avis == Avis.PeuSur).ThenByDescending(l => l.Divine)];
    }

    // Un grand objet inconnu est lu case par case. Les cases voisines sont réunies, et une case
    // « reconnue » coincée dans son coin (voisine inconnue à la fois sur le côté et au-dessus ou
    // en dessous) en fait partie : c'est un morceau d'image pris pour un petit objet.
    private static (ItemMatch[] Connus, Box[] Blocs) Regrouper(ItemMatch[] objets)
    {
        static bool Inconnu(ItemMatch o) => o.Uncertain && o.Group is null;
        var vides = objets.Where(Inconnu).SelectMany(Cases).ToHashSet();
        bool Morceau(ItemMatch o) =>
            o is { Columns: 1, Rows: 1 } && !Inconnu(o)
            && (vides.Contains((o.Column - 1, o.Row)) || vides.Contains((o.Column + 1, o.Row)))
            && (vides.Contains((o.Column, o.Row - 1)) || vides.Contains((o.Column, o.Row + 1)));
        var inconnus = objets.Where(o => Inconnu(o) || Morceau(o)).ToList();
        var connus = objets.Except(inconnus).ToArray();
        var blocs = new List<Box>();
        while (inconnus.Count > 0)
        {
            var bloc = new List<ItemMatch> { inconnus[0] };
            inconnus.RemoveAt(0);
            for (int i = 0; i < bloc.Count; i++)
            {
                var voisins = Cases(bloc[i]).SelectMany(c => new[] { (c.Item1 + 1, c.Item2), (c.Item1 - 1, c.Item2), (c.Item1, c.Item2 + 1), (c.Item1, c.Item2 - 1) }).ToHashSet();
                var touches = inconnus.Where(o => Cases(o).Any(voisins.Contains)).ToArray();
                bloc.AddRange(touches);
                inconnus.RemoveAll(touches.Contains);
            }
            blocs.Add(bloc.Select(o => o.Bounds).Aggregate((a, b) => a.Union(b)));
        }
        return (connus, [.. blocs]);
    }

    private static IEnumerable<(int, int)> Cases(ItemMatch o)
    {
        for (int x = o.Column; x < o.Column + o.Columns; x++)
        for (int y = o.Row; y < o.Row + o.Rows; y++)
            yield return (x, y);
    }

    public static Avis AvisDe(Price p, Reglages r) =>
        p.Thin && p.Exalted >= r.PrendreDes ? Avis.PeuSur
        : p.Divine >= 1 ? Avis.Top
        : p.Exalted >= r.PrendreDes ? Avis.Prendre
        : p.Exalted >= r.AVoirDes ? Avis.AVoir
        : Avis.Laisser;

    // « ~ » : moins de cinq annonces ou ventes, prix peu sûr.
    public static string Ecrire(Price p)
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        string t = p.Divine >= 1 ? p.Divine.ToString("0.0", fr) + " div"
            : p.Chaos >= 0.95m ? p.Chaos.ToString("0.#", fr) + " c"
            : p.Exalted < 0.1m ? "<0,1 ex"
            : p.Exalted.ToString(p.Exalted >= 10 ? "0" : "0.#", fr) + " ex";
        return (p.Thin ? "~" : "") + t;
    }
}
