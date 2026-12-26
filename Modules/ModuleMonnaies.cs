using System.Text.RegularExpressions;
using System.Windows.Media;
using Poe2Pricer.Core.Market;

namespace Compagnon.Modules;

// Omens, monnaies, essences, runes : le prix au survol, partout (onglets normaux du coffre,
// inventaire, sol), et celui de la pile.
public sealed partial class ModuleMonnaies(Services s) : ModuleInfobulle(s)
{
    public override string Cle => "monnaies";
    public override string Nom => "Prix des Omens, monnaies et gemmes au survol";
    public override string Aide => "Omens, orbes, essences, runes, fragments, Lineage Supports : prix d'un exemplaire et de la pile.";

    protected override Task<Action<DrawingContext>?> VoirAsync(Infobulle i, PriceBook livre)
    {
        // Une gemme n'a un prix que si c'est un Lineage Support ou une gemme brute.
        var lu = i.Genre == "gem" ? i.Titre.Take(3).Select(l => livre.Match(l)).FirstOrDefault(t => t?.Price.Category is "LineageSupportGems" or "UncutGems") : i.Genre == "grey" && i.Titre.Length > 0 ? livre.Match(i.Titre[0]) : null;
        if (lu is not { } trouve)
            return Rien;
        var p = trouve.Price;
        int pile = i.Titre.Skip(1).Select(l => Pile().Match(l)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).FirstOrDefault();
        string texte = $"{trouve.Name}  {Conseil.Ecrire(p)}";
        if (pile > 1) texte += $"   (les {pile} : {Conseil.Ecrire(p with { Divine = p.Divine * pile })})";
        var total = p.Divine * Math.Max(1, pile);
        var avis = p.Thin ? Avis.PeuSur : total >= 1 ? Avis.Top : total * livre.ExaltedPerDivine >= S.Reglages.UniqueDes ? Avis.Prendre : Avis.Laisser;
        if (p.Thin) texte += "  prix peu sûr";
        Dire(texte);
        return Task.FromResult<Action<DrawingContext>?>(dc => ModuleUniques.Peindre(dc, [(i.Barre, new Estimation(texte, avis, total))]));
    }

    [GeneratedRegex(@"(?i)stack.{0,12}?(\d{1,5})\s*/\s*\d+")]
    private static partial Regex Pile();
}
