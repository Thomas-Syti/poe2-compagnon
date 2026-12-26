using System.Windows.Media;
using Poe2Pricer.Core;

namespace Compagnon.Modules;

// Ctrl+C sur un objet dans le jeu : ce qu'il changerait pour le personnage, calculé en vrai.
public sealed partial class ModuleComparer(Services s) : Module(s)
{
    public override string Cle => "comparer";
    public override string Nom => Calculs.Present ? "Comparer un objet (Ctrl+C)" : "Prix d'un objet copié (Ctrl+C)";
    public override string Aide => !Calculs.Present ? "Souris sur une monnaie, un Omen, une rune ou une gemme, Ctrl+C : son prix, et celui de la pile." : "Souris sur une pièce d'équipement, Ctrl+C : gains et pertes face à la vôtre, et prix de vente si elle est rare.";

    private string? demande;
    private DateTime fin;
    private (int X, int Y)? ou;
    private static readonly Brush Rouge = Trait.B(255, 110, 96);

    // Appelé quand le jeu, au premier plan, vient de copier un objet.
    public void Demander(string texte) => demande = texte;

    public override void Liberer() => (demande, ou) = (null, null);

    public override async Task<int> TourAsync(Jeu jeu)
    {
        if (Interlocked.Exchange(ref demande, null) is { } texte && S.Personnage is { } perso)
        {
            using var vue = jeu.Image(new Box(0, 0, 40, 40)); // position et échelle seulement
            if (vue is null) return 100;
            ou = vue.Pointer;
            var bulle = (await S.Infobulles.LireAsync(jeu)).FirstOrDefault();
            // Tout ce que poe.ninja connaît par son nom : pas besoin de calcul.
            if (Tarif(texte, S.Prix.Livre) is { } tarif)
            {
                Journal.Noter("prix : " + tarif.Texte);
                Montrer(vue, bulle, tarif.Texte, ModuleRituel.Couleur(tarif.Avis), []);
                fin = DateTime.UtcNow.AddSeconds(12);
                return 80;
            }
            if (!Calculs.Present) { Effacer(); ou = null; return 100; }
            Montrer(vue, bulle, "Calcul...", Trait.Gris, []);
            try
            {
                if (!await perso.Calculs.OuvrirAsync()) throw new ErreurCalcul(perso.Calculs.Etat);
                bool rare = Calculs.Compte && Vente.Convient(texte);
                var c = await perso.ComparerAsync(texte);
                if (c is null && !rare) { Effacer(); ou = null; return 100; }
                var (titre, couleur, lignes) = c is null ? ("NE S'ÉQUIPE PAS", Trait.Gris, []) : Presenter(c);
                if (c is not null) Journal.Noter($"comparer : {c.Objet} à la place de {c.Remplace} : {titre} ; {string.Join(" ; ", lignes.Select(l => l.Texte))}");
                Montrer(vue, bulle, titre, couleur, rare ? [.. lignes, ("Prix de vente : recherche...", Trait.Gris)] : lignes);
                if (rare)
                {
                    var prix = await Vente.EstimerAsync(perso.Calculs, texte, S.Prix.Livre);
                    Journal.Noter("vente : " + string.Join(" ; ", prix.Select(l => l.Texte)));
                    Montrer(vue, bulle, titre, couleur, [.. lignes, .. prix]);
                }
            }
            catch (Exception e) when (e is ErreurCalcul or HttpRequestException or OperationCanceledException)
            {
                Journal.Noter("comparer : " + e.Message);
                Montrer(vue, bulle, "Comparaison impossible", Trait.Mauve, [(e.Message.Length > 90 ? e.Message[..90] + "..." : e.Message, Trait.Gris)]);
            }
            fin = DateTime.UtcNow.AddSeconds(12);
        }
        else if (ou is { } depart)
        {
            // S'efface quand la souris part ailleurs, ou au bout d'un moment.
            using var vue = jeu.Devant ? jeu.Image(new Box(0, 0, 40, 40)) : null;
            if (vue?.Pointer is not { } p || Math.Abs(p.X - depart.X) + Math.Abs(p.Y - depart.Y) > 60 || DateTime.UtcNow > fin)
            {
                Effacer();
                ou = null;
            }
        }
        return 80;
    }

    // Monnaie, Omen, rune, Lineage Support... copié par Ctrl+C. Les équipements suivent l'autre chemin.
    public static Estimation? Tarif(string texte, Poe2Pricer.Core.Market.PriceBook? livre)
    {
        var l = texte.Split('\n').Select(x => x.Trim()).ToArray();
        int i = Array.FindIndex(l, x => x.StartsWith("Rarity: "));
        if (livre is null || i < 0 || i + 1 >= l.Length || l[i] is "Rarity: Rare" or "Rarity: Magic" or "Rarity: Unique" or "Rarity: Normal" || livre.Match(l[i + 1]) is not { } t) return null;
        var p = t.Price;
        int pile = l.Select(x => Pile().Match(x)).Where(m => m.Success).Select(m => int.Parse(string.Concat(m.Groups[1].Value.Where(char.IsDigit)))).FirstOrDefault();
        string s = $"{t.Name}  {Conseil.Ecrire(p)}{(pile > 1 ? $"   (les {pile} : {Conseil.Ecrire(p with { Divine = p.Divine * pile })})" : "")}";
        return new(s, p.Thin ? Avis.PeuSur : p.Divine * Math.Max(1, pile) >= 1 ? Avis.Top : p.Exalted * Math.Max(1, pile) >= 14 ? Avis.Prendre : Avis.Laisser, p.Divine);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^Stack Size: ([\d., \u00A0\u202F]+)/")] private static partial System.Text.RegularExpressions.Regex Pile();

    public static (string Titre, Brush Couleur, (string Texte, Brush Couleur)[] Lignes) Presenter(Comparaison c)
    {
        var (texte, avis) = c.Verdict();
        var lignes = new List<(string, Brush)> { ($"à la place de {c.Remplace.Split(',')[0]} ({c.Place})", Trait.Gris) };
        lignes.AddRange(c.Manques.Distinct().Select(m => ("✖ " + m, Rouge)));
        // Les caractéristiques seules n'intéressent que si elles manquent.
        lignes.AddRange(c.Changements.Where(x => x.Quoi.Cle is not ("Str" or "Dex" or "Int")).Select(x => ((x.Bon ? "▲ " : "▼ ") + x.Texte, x.Bon ? Trait.Vert : Rouge)));
        if (c.Place == "Amulet") lignes.Add(("Avec votre onction actuelle, à refaire", Trait.Gris));
        return (texte, texte == "MOINS BON" ? Rouge : ModuleRituel.Couleur(avis), [.. lignes]);
    }

    private void Montrer(GameCapture.Frame vue, Infobulle? bulle, string titre, Brush couleur, (string, Brush)[] lignes)
    {
        var p = ou ?? (400, 400);
        var i = bulle ?? new Infobulle("", new Box(Math.Max(0, p.X - 20), Math.Max(60, p.Y - 60), 60, 40), [], vue.ScreenBounds, vue.Scale, 0) { Corps = () => Task.FromResult(Array.Empty<string[]>()) };
        Dessiner(vue, dc => ModuleInfobulle.Panneau(dc, i, titre, couleur, lignes));
    }
}
