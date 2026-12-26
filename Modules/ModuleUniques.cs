using System.Windows.Media;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

namespace Compagnon.Modules;

// Prix d'un unique dès que son infobulle est à l'écran (sol, inventaire, coffre, marchand).
public sealed class ModuleUniques(Services s) : ModuleInfobulle(s)
{
    public override string Cle => "uniques";
    public override string Nom => "Prix des uniques";
    public override string Aide => "Passez la souris sur un unique : à vendre aux joueurs, ou au marchand.";

    protected override Task<Action<DrawingContext>?> VoirAsync(Infobulle i, PriceBook livre)
    {
        if (i.Genre != "unique" || Estimateur.Estimer(i.Titre, livre, S.Reglages) is not { } quoi)
            return Rien;
        Dire(quoi.Texte);
        return Task.FromResult<Action<DrawingContext>?>(dc => Peindre(dc, [(i.Barre, quoi)]));
    }

    // Au-dessus de la barre de titre, ou dans son coin droit quand elle touche le haut de l'écran.
    public static void Peindre(DrawingContext dc, (Box Ou, Estimation Quoi)[] lus)
    {
        foreach (var (ou, quoi) in lus)
        {
            var c = ModuleRituel.Couleur(quoi.Avis);
            var t = Trait.Texte(quoi.Texte, 22, c);
            double haut = t.Height + 10;
            double x = Math.Max(4, ou.X + (ou.Width - t.Width) / 2 - 10), y = ou.Y - haut - 4;
            if (y < 2)
                (x, y) = (ou.X + 45, ou.Bottom + 2);
            Trait.Plaque(dc, t, x, y, 10, c);
        }
    }
}

public sealed record Estimation(string Texte, Avis Avis, decimal Divine);

// Du titre lu au prix. Le prix est celui de l'annonce courante : de bonnes lignes valent plus.
public static class Estimateur
{
    public static Estimation? Estimer(string[] lignes, PriceBook livre, Reglages r)
    {
        var lues = lignes.Select(l => TitleReader.Key(Sans(l))).Where(k => k.Length >= 4).Take(3).ToArray();
        if (lues.Length == 0) return null;

        // Nom reconnu.
        var nom = livre.Uniques.Where(u => u.Genre != "PrecursorTablets").Select(u => u.Nom).Distinct()
            .Select(n => (Nom: n, Ecart: Ecart(lues[0], TitleReader.Key(n)))).Where(n => n.Ecart >= 0).OrderBy(n => n.Ecart).FirstOrDefault().Nom;
        if (nom is not null)
        {
            var tous = livre.Uniques.Where(u => u.Nom == nom).ToArray();
            var type = lues.Length > 1 ? tous.Where(u => TitleReader.Key(u.Base) == lues[1]).ToArray() : [];
            var choix = type.Length > 0 ? type : tous;
            if (choix.Any(u => !u.Corrompu)) choix = [.. choix.Where(u => !u.Corrompu)];
            var u = choix.MaxBy(u => u.Annonces)!;
            var p = Prix(u, livre);
            // Prix qui bouge vite : l'annonce courante est déjà en retard.
            string sens = AvisDe(p, r) == Avis.Laisser ? "" : u.Tendance <= -20 ? $"   ▼ {-u.Tendance:0} % en 7 jours" : u.Tendance >= 100 ? "   ▲ forte hausse en 7 jours" : u.Tendance >= 30 ? $"   ▲ {u.Tendance:0} % en 7 jours" : "";
            return new($"{Verdict(p, r)} : {nom}  {Conseil.Ecrire(p)}{sens}", AvisDe(p, r), u.Divine);
        }

        // Titre d'une seule ligne, le type de base : non identifié.
        var types = livre.Uniques.Where(u => u.Genre != "PrecursorTablets").Select(u => u.Base).Distinct()
            .Select(b => (Base: b, Ecart: Ecart(lues[0], TitleReader.Key(b)))).Where(b => b.Ecart >= 0).OrderBy(b => b.Ecart).FirstOrDefault().Base;
        if (types is not null)
        {
            var possibles = livre.Uniques.Where(u => u.Base == types && !u.Corrompu).GroupBy(u => u.Nom).Select(g => g.MaxBy(u => u.Annonces)!).OrderByDescending(u => u.Divine).ToArray();
            if (possibles.Length == 0) return null;
            var meilleur = Prix(possibles[0], livre);
            string liste = string.Join("  ou  ", possibles.Take(3).Select(u => $"{u.Nom} {Conseil.Ecrire(Prix(u, livre))}")) + (possibles.Length > 3 ? "..." : "");
            bool utile = meilleur.Exalted >= r.UniqueDes;
            return new((utile ? "À IDENTIFIER : " : "MARCHAND : ") + liste, utile ? AvisDe(meilleur, r) : Avis.Laisser, meilleur.Divine);
        }
        return new("PRIX INCONNU, à vérifier sur le marché", Avis.SansPrix, -1);
    }

    private static string Sans(string l) => l.StartsWith("Superior ", StringComparison.OrdinalIgnoreCase) ? l[9..] : l;

    // Écart toléré : une lettre sur huit ; -1 : autre nom.
    private static int Ecart(string lu, string nom)
    {
        int permis = Math.Max(1, nom.Length / 8);
        if (Math.Abs(lu.Length - nom.Length) > permis) return -1;
        int d = TitleReader.Distance(lu, nom);
        return d <= permis ? d : -1;
    }

    private static Price Prix(UniquePrix u, PriceBook livre) => new(u.Divine, livre.ExaltedPerDivine, u.Annonces, "") { ChaosPerDivine = livre.ChaosPerDivine };
    private static Avis AvisDe(Price p, Reglages r) =>
        p.Exalted < r.UniqueDes ? Avis.Laisser : p.Thin ? Avis.PeuSur : p.Divine >= 1 ? Avis.Top : Avis.Prendre;
    private static string Verdict(Price p, Reglages r) =>
        AvisDe(p, r) switch { Avis.Laisser => "MARCHAND", Avis.PeuSur => "PRIX PEU SÛR", _ => "À VENDRE" };
}
