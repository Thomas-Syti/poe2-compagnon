using System.Windows;
using System.Windows.Media;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

namespace Compagnon.Modules;

// Onglets spéciaux du coffre (monnaies, essences, Rituel, Breach, Delirium, Abyss...) : le prix
// d'un exemplaire sur chaque case remplie. La case suffit à connaître l'objet.
public sealed class ModuleCoffre(Services s) : Module(s)
{
    public override string Cle => "coffre";
    public override string Nom => "Prix dans le coffre";
    public override string Aide => "Monnaies, Omens, essences, runes : prix d'un exemplaire, dans les onglets spéciaux.";

    private StashTabReader? lecteur;
    private string montre = "";

    public override void Liberer() { (lecteur, montre, total) = (null, "", 0); S.Affichage.RetirerBouton(Cle); }

    public override Task<int> TourAsync(Jeu jeu)
    {
        if (!jeu.Devant || S.Prix.Livre is not { } livre)
            return Task.FromResult(Montrer(null, "", [], 400));
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        using var vue = jeu.Image();
        if (vue is null) return Task.FromResult(500);
        var (genre, lus) = Lire(vue, livre);
        if (genre != "" && DateTime.UtcNow - compte > TimeSpan.FromSeconds(1.5))
        {
            compte = DateTime.UtcNow;
            // Deux regards identiques avant d'enregistrer : un onglet qui s'ouvre se lit parfois à moitié.
            var tas = Compter(vue, livre);
            if (tas.Length > 0 && tas.SequenceEqual(dernier))
            {
                Fortune.Noter(genre, tas);
                total = tas.Sum(t => (t.Nombre ?? 1) * (livre.Find(t.Nom)?.Divine ?? 0));
                taux = livre;
            }
            dernier = tas;
        }
        return Task.FromResult(Montrer(vue, genre, lus, Math.Clamp((int)chrono.ElapsedMilliseconds * 5, genre == "" ? 800 : 300, 1200)));
    }

    private int Montrer(GameCapture.Frame? vue, string genre, (Box Ou, Price Prix)[] lus, int suite)
    {
        bool prix = S.Reglages.Montre("cases");
        string cle = genre + prix + total + string.Join("|", lus.Select(l => $"{l.Ou.X},{l.Ou.Y}"));
        if (cle == montre) return suite;
        if (genre != "" && !montre.StartsWith(genre)) Journal.Noter($"coffre : {genre}, {lus.Length} prix");
        montre = cle;
        if (vue is null || lus.Length == 0) { Effacer(); S.Affichage.RetirerBouton(Cle); total = 0; return suite; }
        string texte = total > 0 && taux is { } l0 ? "Cet onglet : " + Conseil.Ecrire(new Price(total, l0.ExaltedPerDivine, null, "") { ChaosPerDivine = l0.ChaosPerDivine }) : "Lecture...";
        Dessiner(vue, dc => { if (prix) Peindre(dc, lus); Trait.Plaque(dc, Trait.Texte(texte, 21, Trait.Or), 30, 1022, 10); });
        PoserBouton(vue, 30 + Trait.Texte(texte, 21, Trait.Or).Width + 32, 1026, "Prix sur les objets", "cases");
        return suite;
    }

    private decimal total;
    private PriceBook? taux;

    public (string Genre, (Box Ou, Price Prix)[] Lus) Lire(GameCapture.Frame vue, PriceBook livre)
    {
        lecteur ??= new StashTabReader(Services.Images);
        if (lecteur.Locate(vue.Image) is not { } onglet) return ("", []);
        return (onglet.Kind, [.. lecteur.Read(vue.Image, onglet).Where(c => c.Present && !c.Covered && c.Name is not null)
            .Select(c => (c.Bounds, Prix: livre.Find(c.Name!))).Where(c => c.Prix is not null).Select(c => (c.Bounds, c.Prix!))]);
    }

    private Quantites? nombres;
    private DateTime compte;
    private (string Nom, int? Nombre)[] dernier = [];

    // Chaque objet de l'onglet ouvert avec son nombre ; 0 : case vide, null : cachée ou illisible.
    public (string Nom, int? Nombre)[] Compter(GameCapture.Frame vue, PriceBook livre)
    {
        lecteur ??= new StashTabReader(Services.Images);
        if (lecteur.Locate(vue.Image) is not { } onglet) return [];
        nombres ??= new Quantites();
        return [.. lecteur.Read(vue.Image, onglet).Where(c => c.Name is not null && livre.Find(c.Name) is not null).Select(c => (c.Name!, c.Covered ? null : c.Present ? nombres.Lire(vue.Image, c.Bounds) : (int?)0))];
    }

    public static void Peindre(DrawingContext dc, (Box Ou, Price Prix)[] lus)
    {
        foreach (var (ou, p) in lus)
        {
            var t = Trait.Texte(Conseil.Ecrire(p), 15, p.Thin ? Trait.Mauve : p.Divine >= 1 ? Trait.Or : p.Chaos >= 0.95m ? Trait.Vert : Trait.Gris);
            Trait.Plaque(dc, t, ou.X + (ou.Width - t.Width) / 2 - 3, ou.Bottom - t.Height - 3, 3);
        }
    }
}
