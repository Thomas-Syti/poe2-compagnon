using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using Poe2Pricer.Core;

namespace Compagnon.Modules;

// Le marché du jeu est ouvert, le joueur appuie sur sa touche : chaque annonce entièrement visible est
// lue, essayée sur le personnage, et ses gains et ses pertes s'écrivent à côté d'elle. Rien n'est lu
// sans la touche, sauf de quoi effacer quand la liste change.
public sealed partial class ModuleMarche(Services s) : Module(s)
{
    public override string Cle => "marche";
    public override string Nom => "Comparer dans le marché du jeu";
    public override string Aide => "Marché ouvert, une touche : gains et pertes de chaque annonce affichée, face à ce que vous portez.";

    public sealed record Resultat(AnnonceMarche Annonce, Comparaison? Essai, bool AvecRunes, string[] Perdues, double Note, string? Souci)
    {
        public int Rang { get; set; }
    }

    private volatile bool demande;
    private bool montre;
    private DateTime messageFin;
    private OpenCvSharp.Mat? empreinte;
    private LecteurMarche? lecteur;
    private static readonly Brush Rouge = Trait.B(255, 110, 96);
    public Resultat[] Derniers { get; private set; } = []; // pour les essais
    public int Duree { get; private set; }

    public void Demander() => demande = true;
    public override void Liberer() { Oublier(); lecteur = null; }
    private void Oublier() { montre = false; empreinte?.Dispose(); empreinte = null; messageFin = default; }

    public override async Task<int> TourAsync(Jeu jeu)
    {
        if (demande)
        {
            demande = false;
            if (montre) { Effacer(); Oublier(); return 100; }
            await ComparerAsync(jeu);
            return 100;
        }
        if (messageFin != default && DateTime.UtcNow > messageFin) { messageFin = default; if (!montre) Effacer(); }
        if (!montre) return messageFin != default ? 100 : 250;
        // La liste défile, change ou se ferme : ce qui est écrit ne vaut plus rien.
        if (!jeu.Devant) { Effacer(); Oublier(); return 250; }
        using var vue = jeu.Image(Temoin);
        if (vue is null || empreinte is null || Ecart(vue.Image) > 5) { Effacer(); Oublier(); }
        return 130;
    }

    private static readonly Box Temoin = new(LecteurMarche.Colonne.X, 100, LecteurMarche.Colonne.Width, 1300);
    private static OpenCvSharp.Mat Reduire(OpenCvSharp.Mat image)
    {
        using var zone = new OpenCvSharp.Mat(image, Temoin.Rect());
        using var gris = new OpenCvSharp.Mat();
        OpenCvSharp.Cv2.CvtColor(zone, gris, OpenCvSharp.ColorConversionCodes.BGR2GRAY);
        var petit = new OpenCvSharp.Mat();
        OpenCvSharp.Cv2.Resize(gris, petit, new OpenCvSharp.Size(158, 260), 0, 0, OpenCvSharp.InterpolationFlags.Area);
        return petit;
    }
    // En moyenne, sur les seules parties qui portent du texte : un fond noir ne doit pas noyer le changement.
    public double Ecart(OpenCvSharp.Mat image)
    {
        if (empreinte is null) return 0;
        using var p = Reduire(image);
        using var d = new OpenCvSharp.Mat();
        OpenCvSharp.Cv2.Absdiff(empreinte, p, d);
        using var texte = new OpenCvSharp.Mat();
        OpenCvSharp.Cv2.Threshold(empreinte, texte, 30, 255, OpenCvSharp.ThresholdTypes.Binary);
        return OpenCvSharp.Cv2.CountNonZero(texte) == 0 ? 0 : OpenCvSharp.Cv2.Mean(d, texte).Val0;
    }

    private async Task ComparerAsync(Jeu jeu)
    {
        var chrono = System.Diagnostics.Stopwatch.StartNew();
        using var vue = jeu.Image();
        if (vue is null) return;
        if (!S.Infobulles.DansMarket(vue.Image) || LecteurMarche.Cartes(vue.Image) is not { Length: > 0 } cartes) { Message(vue, "Ouvrez d'abord les résultats du marché", Trait.Jaune); return; }
        if (S.Personnage is not { } perso) return;
        empreinte = Reduire(vue.Image);
        montre = true;
        foreach (var _ in cartes.Take(1)) Dessiner(vue, dc => { foreach (var (t, _) in cartes) Cadre(dc, t, "Lecture...", Trait.Gris, []); });
        try
        {
            lecteur ??= new();
            var annonces = await lecteur.LireAsync(vue.Image);
            if (!await perso.Calculs.OuvrirAsync()) throw new ErreurCalcul(perso.Calculs.Etat);
            var portees = await perso.EquipementAsync();
            await perso.ReperesAsync();
            var l = new List<Resultat>();
            foreach (var a in annonces) l.Add(await EssayerAsync(perso, a, portees));
            int rang = 0;
            foreach (var r in l.Where(r => r.Essai is { Manques.Length: 0 }).OrderByDescending(r => r.Note)) r.Rang = ++rang;
            Derniers = [.. l];
            Duree = (int)chrono.ElapsedMilliseconds;
            foreach (var r in l) Journal.Noter($"marché : {r.Annonce.Nom}, {r.Annonce.Base} ; {r.Annonce.Prix} ; {r.Annonce.Vendeur} ; {Presenter(r).Titre} ; {string.Join(" ; ", Presenter(r).Lignes.Select(x => x.Texte))}");
            if (!montre) return; // effacé entre-temps
            if (l.Count == 0) { Oublier(); Message(vue, "Aucune annonce lisible en entier : faites défiler un peu", Trait.Jaune); return; }
            Dessiner(vue, dc => { foreach (var r in l) { var (titre, couleur, lignes) = Presenter(r); Cadre(dc, r.Annonce.Carte, titre, couleur, lignes); } });
        }
        catch (Exception e) when (e is ErreurCalcul or HttpRequestException or OperationCanceledException)
        {
            Journal.Noter("marché : " + e.Message);
            Oublier();
            Message(vue, "Comparaison impossible : " + (e.Message.Length > 80 ? e.Message[..80] + "..." : e.Message), Trait.Mauve);
        }
    }

    private void Message(GameCapture.Frame vue, string texte, Brush couleur)
    {
        messageFin = DateTime.UtcNow.AddSeconds(2.5);
        Dessiner(vue, dc => { var t = Trait.Texte(texte, 22, couleur); Trait.Plaque(dc, t, (2560 - t.Width) / 2 - 12, 96, 12, couleur); });
    }

    // À toutes les places possibles ; la meilleure est gardée. Mêmes options de combat avant et après (ReperesAsync).
    private static async Task<Resultat> EssayerAsync(Personnage perso, AnnonceMarche a, Personnage.Piece[] portees)
    {
        if (a.Places.Length == 0) return new(a, null, false, [], 0, "Cet objet ne s'équipe pas");
        Resultat? mieux = null;
        string souci = "";
        foreach (var place in a.Places)
        {
            var piece = portees.FirstOrDefault(p => p.Place == place);
            // Une arme ne remplace pas un bouclier ou un carquois.
            if (place == "Weapon 2" && a.Places.Length > 1 && (piece is null || !Arme(piece))) continue;
            Comparaison c;
            try { c = await perso.EssayerAsync(place, a.Ecrire(), a.Runes || place == "Amulet"); }
            catch (ErreurCalcul e) { souci = e.Message; continue; }
            string[] mods = [.. a.Lignes.Select(l => l.Texte ?? l.Brut)];
            string[] perdues = [.. Importantes.Where(i => (piece?.Lignes ?? []).Any(l => i.Motif.IsMatch(l)) && !mods.Any(l => i.Motif.IsMatch(l))).Select(i => i.Nom)];
            var r = new Resultat(a, c, a.Runes, perdues, Noter(c) - 8 * perdues.Length, null);
            if (mieux is null || r.Note > mieux.Note) mieux = r;
        }
        return mieux ?? new(a, null, false, [], 0, souci != "" ? "Calcul refusé pour cet objet" : "Pas de place pour cet objet");
    }

    private static bool Arme(Personnage.Piece p) => !Regex.IsMatch(p.Base, "Shield|Buckler|Targe|Focus|Quiver");
    private static readonly (string Nom, Regex Motif)[] Importantes =
    [
        ("Mana Leech", new("leech.*damage as mana", RegexOptions.IgnoreCase)), ("Life Leech", new("leech.*damage as life", RegexOptions.IgnoreCase)), ("Movement Speed", new("increased movement speed", RegexOptions.IgnoreCase)),
        ("Spirit", new("to spirit", RegexOptions.IgnoreCase)), ("Skill de la pièce", new("^grants skill", RegexOptions.IgnoreCase)), ("Charm Slot", new("charm slot", RegexOptions.IgnoreCase)), ("Item Rarity", new("rarity of items found", RegexOptions.IgnoreCase)),
    ];

    private static double P(Comparaison c, string cle) { var (a, b) = c.Valeurs.GetValueOrDefault(cle); return a == 0 ? 0 : (b - a) / Math.Abs(a) * 100; }
    private static double E(Comparaison c, string cle) { var (a, b) = c.Valeurs.GetValueOrDefault(cle); return b - a; }
    private static double Solide(Comparaison c) => P(c, "TotalEHP") + 0.5 * P(c, "PhysicalMaximumHitTaken");

    // Comme la page Achats : dégâts et solidité, une perte compte double.
    private static double Noter(Comparaison c)
    {
        static double D(double v) => v < 0 ? 2 * v : v;
        return D(P(c, "TotalDPS")) + D(P(c, "TotalEHP")) + 0.5 * D(P(c, "PhysicalMaximumHitTaken")) + 0.6 * D(P(c, "Life")) + 0.15 * D(P(c, "Mana")) + 0.25 * E(c, "ChaosResist") - 40 * c.Manques.Length;
    }

    public static (string Titre, Brush Couleur, (string Texte, Brush Couleur)[] Lignes) Presenter(Resultat r)
    {
        string rang = r.Rang > 0 ? $"{r.Rang}.  " : "";
        var non = r.Annonce.NonLues;
        var l = new List<(string, Brush)>();
        if (r.Essai is not { } c) return ("NON COMPARÉ", Trait.Gris, [(r.Souci ?? "", Trait.Gris)]);
        double d = P(c, "TotalDPS"), s = Solide(c);
        var (titre, couleur) = c.Manques.Length > 0 ? ("PAS ÉQUIPABLE", Rouge)
            : Math.Abs(d) < 1 && Math.Abs(s) < 1.5 ? ("À PEU PRÈS PAREIL", Trait.Gris)
            : d >= -0.5 && s >= -0.5 ? (d + s >= 10 ? "NETTEMENT MIEUX" : d + s >= 5 ? "MIEUX" : "UN PEU MIEUX", Trait.Vert)
            : d <= 0.5 && s <= 0.5 ? ("MOINS BIEN", Rouge) : ("COMPROMIS", Trait.Or);
        foreach (var m in c.Manques.Distinct()) l.Add(("✖ " + Court(m), Rouge));
        void Chiffre(string nom, string cle, bool pourcent)
        {
            double e = E(c, cle), p = P(c, cle);
            if (pourcent ? Math.Abs(p) < 0.05 : Math.Abs(e) < 5) { if (pourcent) l.Add(($"{nom}  =", Trait.Gris)); return; }
            l.Add(($"{nom}  {(pourcent ? $"{p:+0.0;−0.0} %" : $"{e:+#,0;−#,0}")}", e > 0 ? Trait.Vert : Rouge));
        }
        Chiffre("DPS", "TotalDPS", true);
        Chiffre("Effective HP", "TotalEHP", true);
        Chiffre("Gros coup Physical", "PhysicalMaximumHitTaken", true);
        Chiffre("Life", "Life", false);
        Chiffre("Armour", "Armour", false);
        // Seulement les résistances qui baissent sous le maximum, et celles qui y remontent.
        foreach (var e in new[] { "Fire", "Cold", "Lightning", "Chaos" })
            if (c.Valeurs.GetValueOrDefault(e + "Resist") is var (avant, apres) && Math.Abs(apres - avant) >= 1) l.Add(($"{e}  {avant:0} → {apres:0} %", apres > avant ? Trait.Vert : Rouge));
        if (r.Perdues.Length > 0) l.Add(("Perdu : " + string.Join(", ", r.Perdues), Trait.Or));
        if (non.Length > 0) l.Add(($"{non.Length} ligne{(non.Length > 1 ? "s" : "")} non lue{(non.Length > 1 ? "s" : "")}, non comptée{(non.Length > 1 ? "s" : "")}", Trait.Jaune));
        l.Add((c.Place[^1] is '1' or '2' ? $"{c.Place} : {c.Remplace.Split(',')[0]}" : $"à la place de {c.Remplace.Split(',')[0]}", Trait.Gris));
        if (r.AvecRunes) l.Add(("avec vos runes et qualité 20 %", Trait.Gris));
        else if (c.Place == "Amulet") l.Add(("avec votre onction, à refaire", Trait.Gris));
        return (rang + titre, couleur, [.. l]);
    }

    // « Il vous manquerait 18 de Dexterity pour Havoc Impaler » -> « il manque 18 Dexterity (Havoc Impaler) »
    private static string Court(string m) => Manque().Match(m) is { Success: true } x ? $"il manque {x.Groups[1].Value} {x.Groups[2].Value}" : m;
    [GeneratedRegex(@"manquerait (?:(\d+) de|de la) (\w+)")] private static partial Regex Manque();

    // À gauche de l'annonce, sur l'image de l'objet : le prix et les boutons d'achat, à droite, restent libres.
    private static void Cadre(DrawingContext dc, Box carte, string titre, Brush couleur, (string Texte, Brush Couleur)[] lignes)
    {
        const double gauche = 1006, largeur = 300; // après les deux petits boutons de la liste
        var t = Trait.Texte(titre, 20, couleur);
        double taille = lignes.Length > 10 ? 15 : 16.5, pas = lignes.Length > 10 ? 20 : 22.5;
        var textes = lignes.Select(l => { var x = Trait.Texte(l.Texte, taille, l.Couleur); x.MaxTextWidth = largeur - 24; x.MaxLineCount = 1; x.Trimming = TextTrimming.CharacterEllipsis; return x; }).ToArray();
        double h = 40 + (textes.Length > 0 ? textes.Length * pas + 8 : 0), y = carte.Y + 2;
        dc.DrawRectangle(Trait.Fond, new Pen(Trait.Bronze, 1.5), new Rect(gauche, y, largeur, h));
        dc.DrawRectangle(couleur, null, new Rect(gauche + 1, y + 1, 4, h - 2));
        dc.DrawText(t, new Point(gauche + 14, y + 6));
        if (textes.Length == 0) return;
        dc.DrawLine(new Pen(Trait.Bronze, 1), new Point(gauche + 14, y + 36), new Point(gauche + largeur - 12, y + 36));
        for (int i = 0; i < textes.Length; i++) dc.DrawText(textes[i], new Point(gauche + 14, y + 40 + i * pas));
    }
}
