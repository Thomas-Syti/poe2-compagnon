using System.Text.RegularExpressions;
using System.Windows.Media;
using OpenCvSharp;
using Poe2Pricer.Core;

namespace Compagnon.Modules;

// Le coût d'un objet du Rituel, écrit en bas de son infobulle, et le Tribute qui reste, écrit en
// bas de l'écran. De quoi dire quoi prendre avec ce qu'on a.
public static partial class Tribut
{
    // Trois lectures du même texte : deux d'accord, sinon la première.
    public static int? Cout(string[][] corps)
    {
        var lus = corps.Select(l => l.Where(t => t.Contains("tribute", StringComparison.OrdinalIgnoreCase)).Select(Nombre).FirstOrDefault(n => n is not null)).OfType<int>().ToArray();
        return lus.Length == 0 ? null : lus.GroupBy(n => n).OrderByDescending(g => g.Count()).First().Key;
    }

    public static async Task<int?> ReserveAsync(Mat image, TitleReader lecteur)
    {
        var zone = new Rect(1190, 1366, 180, 50);
        if (zone.Bottom > image.Height || zone.Right > image.Width) return null;
        var lus = new List<int>();
        foreach (var facon in new[] { TextPrep.Plain, TextPrep.Binarised })
            if (Nombre(string.Join(" ", (await lecteur.ReadLinesAsync(image, zone, 3, facon)).OrderBy(l => l.Left).Select(l => l.Text))) is { } n) lus.Add(n);
        return lus.Count == 0 || lus.Distinct().Count() > 1 ? null : lus[0];
    }

    private static int? Nombre(string t) =>
        Chiffres().Match(t.Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1')) is { Success: true } m && int.TryParse(string.Concat(m.Value.Where(char.IsDigit)), out int n) && n is > 0 and < 200_000 ? n : null;

    [GeneratedRegex(@"\d[\d ., ]*")] private static partial Regex Chiffres();

    // Ce que le Tribute permet de mieux, en exalts. Seuls comptent les objets dont le coût est lu.
    public static (string Texte, Brush Couleur)[] Conseils(Ligne[] lignes, int? reserve, decimal exaltsParDivine, Reglages r)
    {
        var l = new List<(string, Brush)>();
        decimal Ex(Ligne x) => x.Divine * exaltsParDivine;
        var bons = lignes.Where(x => x.Divine > 0 && Ex(x) >= r.AVoirDes).ToArray();
        if (reserve is { } t) l.Add(($"Tribute : {t:#,0}", Brushes.White));
        // De vrais bons objets : les moyens ne comptent plus.
        bool chers = bons.Any(x => Ex(x) >= r.PrendreDes);
        if (chers) bons = [.. bons.Where(x => Ex(x) >= r.PrendreDes)];
        else
        {
            if (lignes.Any(x => x.Avis == Avis.Survoler && x.Peut is null) && !lignes.Any(x => x.Peut is not null)) l.Add(("Survolez l'objet « ! » avant un reroll", Trait.Jaune));
            else l.Add(lignes.Any(x => x.Peut is not null) ? ("Pas de reroll avant d'avoir survolé l'Omen grisé : il peut valoir cher", Trait.Or) : ("Rien de cher : gardez le Tribute, ou faites un reroll", Trait.Jaune));
            return [.. l];
        }
        var lus = bons.Where(x => x.Cout is not null).Take(14).ToArray();
        if (reserve is { } total && lus.Length > 0)
        {
            (decimal Valeur, int Cout, int Choix) mieux = default;
            for (int choix = 1; choix < 1 << lus.Length; choix++)
            {
                int cout = 0;
                decimal valeur = 0;
                for (int i = 0; i < lus.Length; i++) if ((choix >> i & 1) == 1) { cout += lus[i].Cout!.Value; valeur += Ex(lus[i]); }
                if (cout <= total && (valeur > mieux.Valeur || valeur == mieux.Valeur && cout < mieux.Cout)) mieux = (valeur, cout, choix);
            }
            var pris = lus.Where((_, i) => (mieux.Choix >> i & 1) == 1).ToArray();
            if (pris.Length > 0) l.Add(($"Meilleur choix : {string.Join(" + ", pris.Select(x => x.Nom))}   ({mieux.Cout:#,0} Tribute)", Trait.Vert));
            foreach (var x in lus.Except(pris).Where(x => x.Cout > total)) l.Add(($"À reporter : {x.Nom}, il manque {x.Cout - total:#,0} Tribute", Trait.Or));
        }
        int inconnus = bons.Count(x => x.Cout is null);
        if (inconnus > 0) l.Add(($"Survolez {(inconnus > 1 ? "les objets encadrés" : bons.First(x => x.Cout is null).Nom)} pour lire {(inconnus > 1 ? "leur" : "son")} coût", Trait.Gris));
        return [.. l];
    }
}
