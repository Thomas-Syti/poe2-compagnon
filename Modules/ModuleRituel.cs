using System.Windows;
using System.Windows.Media;
using Poe2Pricer.Core;
using Poe2Pricer.Core.Market;

namespace Compagnon.Modules;

// Fenêtre du Rituel : un avis sur chaque objet, les meilleurs listés à droite.
public sealed class ModuleRituel(Services s) : Module(s)
{
    public override string Cle => "rituel";
    public override string Nom => "Conseils du Rituel";
    public override string Aide => "Prix et avis sur chaque objet de la fenêtre du Rituel.";

    private readonly LookContext contexte = new(Journal.Noter);
    private Pipeline? lecture;
    private FavoursGameWindow? rituel;
    private IOpenWindow? ouvert;
    private Box? zone; // la grille sur l'écran
    private bool cache; // couverte par une autre fenêtre
    private volatile bool relire;
    private DateTime suivi, controle;
    private string dernier = "";
    private bool gestes; // la grille a bougé depuis la dernière vérification
    private int aVerifier; // vérifications rapprochées qui restent
    private bool tirage; // reroll en cours : on attend que la grille se pose
    private DateTime tirageDepuis;
    private OpenCvSharp.Mat? pose; // la grille au dernier regard, en petit
    private int bulleLue; // l'infobulle dont le coût a déjà été cherché

    // Ce que les infobulles ont appris sur les objets que l'image seule ne suffit pas à nommer.
    private readonly List<Appris> appris = [];
    private readonly List<(int X, int Y, int Cout)> couts = [];
    private int? reserve;
    private Box? grilleVue; // la grille dans l'image
    public sealed record Appris(int X, int Y, string Nom, Price? Prix);

    public override void Relire() => relire = true;

    // Un « ? » ou un « ! » survolé garde ensuite le nom et le prix lus dans son infobulle. Un grand
    // objet inconnu est parfois lu en plusieurs morceaux : ceux qui touchent le premier disparaissent.
    public static Ligne[] Completer(Ligne[] lignes, IReadOnlyCollection<Appris> appris, Reglages r)
    {
        static bool Floue(Ligne l) => l.Avis is Avis.SansPrix or Avis.Survoler;
        static bool Touche(Box a, Box b) => a.X <= b.Right + 4 && b.X <= a.Right + 4 && a.Y <= b.Bottom + 4 && b.Y <= a.Bottom + 4;
        var suite = lignes.ToList();
        foreach (var a in appris)
        {
            if (suite.FirstOrDefault(l => Floue(l) && l.Cadre.Holds(a.X, a.Y)) is not { } trouvee) continue;
            suite.Remove(trouvee);
            suite.RemoveAll(l => Floue(l) && l.Cadre.Width < 100 && l.Cadre.Height < 100 && Touche(l.Cadre, trouvee.Cadre) && !appris.Any(x => x != a && l.Cadre.Holds(x.X, x.Y)));
            suite.Add(a.Prix is { } p ? trouvee with { Nom = a.Nom, Avis = Conseil.AvisDe(p, r), Texte = Conseil.Ecrire(p), Divine = p.Divine } : trouvee with { Nom = a.Nom, Avis = Avis.Laisser, Texte = a.Nom, Divine = -1 });
        }
        return [.. suite.OrderBy(l => l.Avis == Avis.PeuSur).ThenByDescending(l => l.Divine)];
    }

    public static Ligne[] AvecCouts(Ligne[] lignes, IReadOnlyCollection<(int X, int Y, int Cout)> couts) =>
        [.. lignes.Select(l => couts.LastOrDefault(c => l.Cadre.Holds(c.X, c.Y)) is { Cout: > 0 } c ? l with { Cout = c.Cout } : l)];

    public static Appris? Apprendre(Infobulle i, (int X, int Y) souris, PriceBook livre, Reglages r)
    {
        if (i.Genre is "rare" or "magic" or "white") return new(souris.X, souris.Y, i.Genre == "rare" ? "rare" : i.Genre == "magic" ? "magique" : "normal", null);
        if (i.Genre != "unique" || Estimateur.Estimer(i.Titre, livre, r) is not { Divine: >= 0 } e) return null;
        string nom = e.Texte.Split(" : ", 2).Last().Split("  ")[0];
        return new(souris.X, souris.Y, nom, new Price(e.Divine, livre.ExaltedPerDivine, null, "") { ChaosPerDivine = livre.ChaosPerDivine });
    }

    public override void Liberer()
    {
        Fermer();
        lecture?.Dispose();
        (lecture, rituel) = (null, null);
        GC.Collect();
    }

    private int Fermer()
    {
        (ouvert, cache, tirage) = (null, false, false);
        S.Affichage.RetirerBouton(Cle);
        appris.Clear();
        couts.Clear();
        reserve = null;
        Effacer();
        return 100;
    }

    public override async Task<int> TourAsync(Jeu jeu)
    {
        lecture ??= new Pipeline(Path.Combine(Services.Donnees, "catalog"), Services.Images);
        rituel ??= new FavoursGameWindow(lecture);
        if (!jeu.Devant)
        {
            // Alt+Tab : tant que rien ne couvre le Rituel, l'affichage reste. Couvert, il se cache
            // mais la lecture est gardée pour revenir tout de suite.
            if (ouvert is null)
                return 400;
            if (!jeu.Decouvert(zone))
            {
                if (!cache) { cache = true; Effacer(); S.Affichage.RetirerBouton(Cle); }
                return 150;
            }
        }
        if (cache) (cache, suivi) = (false, default);
        if (relire)
        {
            relire = false;
            rituel.Oublier();
            Fermer();
        }
        if (ouvert is null)
        {
            using var vue = jeu.Image();
            if (vue is null || await rituel.LookAsync(vue, contexte) is not { } trouve)
                return 400;
            suivi = controle = DateTime.UtcNow;
            ouvert = await AfficherAsync(trouve, vue);
            return 100;
        }
        bool bouge = false;
        using (var coup = jeu.Image(ouvert.GlanceArea))
        {
            if (coup is null) return Fermer();
            if (tirage)
            {
                // Les objets arrivent : on lit dès que deux regards de suite sont pareils.
                if (!Posee(coup.Image) && DateTime.UtcNow - tirageDepuis < TimeSpan.FromSeconds(1.5)) return 70;
                return await RelireAsync(jeu);
            }
            if (FavoursGameWindow.Change(ouvert, coup.Image) >= 0.4)
            {
                (tirage, tirageDepuis) = (true, DateTime.UtcNow);
                Posee(coup.Image);
                Effacer(); // ces prix sont ceux d'autres objets
                return 70;
            }
            switch (ouvert.Glance(coup.Image, contexte))
            {
                case Glance.Gone: return Fermer();
                case Glance.Reread r:
                    (ouvert, bouge) = (r.Next, true);
                    if (r.ClearNow) Effacer();
                    break;
            }
        }
        if (jeu.Devant && S.Prix.Livre is { } prix && grilleVue is { } cases && (await S.Infobulles.LireAsync(jeu)).FirstOrDefault() is { } bulle
            && S.Infobulles.Pointeur is { } souris && cases.Holds(souris.X, souris.Y))
        {
            if (Apprendre(bulle, souris, prix, S.Reglages) is { } neuf && !appris.Any(a => a.Nom == neuf.Nom && Math.Abs(a.X - neuf.X) < 60 && Math.Abs(a.Y - neuf.Y) < 60))
            {
                appris.Add(neuf);
                bouge = true;
            }
            if (bulle.Numero != bulleLue)
            {
                bulleLue = bulle.Numero;
                if (Tribut.Cout(await bulle.Corps()) is { } cout && !couts.Contains((souris.X, souris.Y, cout)))
                {
                    couts.Add((souris.X, souris.Y, cout));
                    bouge = true;
                }
            }
        }
        gestes |= bouge;
        if (bouge || DateTime.UtcNow - suivi > TimeSpan.FromSeconds(aVerifier > 0 ? 0.3 : 1))
        {
            using var vue = jeu.Image();
            if (vue is null || await ouvert.FollowAsync(vue, contexte) is not { } suite) return Fermer();
            ouvert = await AfficherAsync(suite, vue);
            suivi = DateTime.UtcNow;
            // Souris hors de la grille, donc pas d'infobulle dessus : même tirage qu'avant ? Dès que la
            // grille a bougé (reroll), on regarde deux fois de près : pendant et après l'animation.
            bool libre = vue.Pointer is not { } p || !FavoursGameWindow.SurGrille(ouvert, p);
            if (libre && gestes)
            {
                if (aVerifier == 0) controle = DateTime.UtcNow; // sans repousser une vérification déjà prévue
                (gestes, aVerifier) = (false, 3);
            }
            // Par sécurité : la grille entière est relue et comparée. Souris dessus, une infobulle peut
            // tromper : il faut alors que la plupart des objets aient changé.
            var attente = aVerifier > 0 ? TimeSpan.FromMilliseconds(350) : TimeSpan.FromSeconds(libre ? 4 : 3);
            if ((libre || gestes) && DateTime.UtcNow - controle > attente)
            {
                var (memes, autres) = await rituel.ComparerAsync(ouvert, vue);
                aVerifier = Math.Max(0, aVerifier - 1);
                controle = DateTime.UtcNow;
                if (libre ? autres >= (aVerifier > 0 ? 1 : 2) : autres >= 3 + 3 * memes) return await RelireAsync(jeu);
            }
        }
        return 100;
    }

    private bool Posee(OpenCvSharp.Mat image)
    {
        if (grilleVue is not { } g) return true;
        using var c = new OpenCvSharp.Mat(image, new OpenCvSharp.Rect(g.X, g.Y, g.Width, g.Height).Intersect(new(0, 0, image.Width, image.Height)));
        var petit = new OpenCvSharp.Mat();
        OpenCvSharp.Cv2.Resize(c, petit, new OpenCvSharp.Size(96, 80), 0, 0, OpenCvSharp.InterpolationFlags.Area);
        double ecart = 99;
        if (pose is not null) { using var d = new OpenCvSharp.Mat(); OpenCvSharp.Cv2.Absdiff(petit, pose, d); var x = OpenCvSharp.Cv2.Mean(d); ecart = (x.Val0 + x.Val1 + x.Val2) / 3; }
        pose?.Dispose();
        pose = petit;
        return ecart < 0.6;
    }

    // Tout relire sans fermer. Si c'est bien un autre tirage, ce que les infobulles avaient appris est oublié.
    private async Task<int> RelireAsync(Jeu jeu)
    {
        tirage = false;
        using var vue = jeu.Image();
        if (vue is null || await rituel!.LookAsync(vue, contexte) is not { } neuf) return Fermer();
        if (!rituel.MemeTirage)
        {
            appris.Clear();
            couts.Clear();
            Journal.Noter("Rituel : nouveau tirage, tout est relu");
        }
        ouvert = await AfficherAsync(neuf, vue);
        (gestes, aVerifier) = (false, 2);
        suivi = controle = DateTime.UtcNow;
        return 100;
    }

    private async Task<IOpenWindow> AfficherAsync(IOpenWindow fenetre, GameCapture.Frame vue)
    {
        var lu = await fenetre.LabelAsync(vue, contexte);
        if (S.Prix.Livre is { } livre && lecture!.Locator.Locate(vue.Image) is { } grille)
        {
            grilleVue = grille.Bounds;
            var lignes = AvecCouts(Completer(Conseil.Pour(lu.Tous, livre, S.Reglages, NomDe), appris, S.Reglages), couts);
            lignes = [.. lignes.Select(l => l with { Cachee = !lu.Items.Any(i => l.Cadre.Holds(i.Bounds.X + i.Bounds.Width / 2, i.Bounds.Y + i.Bounds.Height / 2)) })];
            reserve = await Tribut.ReserveAsync(vue.Image, lecture.Titles) ?? reserve;
            var conseils = Tribut.Conseils(lignes, reserve, livre.ExaltedPerDivine, S.Reglages);
            string resume = $"Rituel : {lignes.Length} objets, {lignes.Count(l => l.Avis is Avis.Top or Avis.Prendre)} à prendre, meilleur : {lignes.FirstOrDefault()?.Nom} {lignes.FirstOrDefault()?.Texte}";
            if (resume != dernier) Journal.Noter(dernier = resume);
            var g = grille.Bounds;
            zone = new((int)(vue.ScreenBounds.X + g.X * vue.Scale), (int)(vue.ScreenBounds.Y + g.Y * vue.Scale), (int)(g.Width * vue.Scale), (int)(g.Height * vue.Scale));
            PoserBouton(vue, g.Right + 90, g.Y - 38, "Conseils");
            if (S.Reglages.Montre(Cle)) Dessiner(vue, dc => Peindre(dc, g, lignes, conseils));
            else Effacer();
        }
        return lu.Next;
    }

    private Dictionary<string, string>? nomsParId;
    private string? NomDe(string id) => (nomsParId ??= lecture!.Recognizer.Catalog.Items.ToDictionary(i => i.Id, i => i.NameEn)).GetValueOrDefault(id);

    public static Brush Couleur(Avis a) => a switch { Avis.Top => Trait.Or, Avis.Prendre => Trait.Vert, Avis.AVoir => Trait.Jaune, Avis.PeuSur => Trait.Mauve, Avis.Survoler or Avis.SansPrix => Trait.Bleu, _ => Trait.Gris };
    public static string Mot(Avis a) => a switch { Avis.Top => "PRENDRE OU REPORTER", Avis.Prendre => "PRENDRE", Avis.PeuSur => "PRIX PEU SÛR, À VÉRIFIER", Avis.AVoir => "SI TRIBUTE EN TROP", Avis.Survoler => "SURVOLER", Avis.SansPrix => "PRIX INCONNU", _ => "LAISSER" };

    public static void Peindre(DrawingContext dc, Box grille, Ligne[] lignes, (string Texte, Brush Couleur)[]? conseils = null)
    {
        foreach (var l in lignes.Where(l => !l.Cachee))
        {
            var cadre = new Rect(l.Cadre.X + 2, l.Cadre.Y + 2, l.Cadre.Width - 4, l.Cadre.Height - 4);
            if (l.Avis is Avis.Top or Avis.Prendre or Avis.PeuSur)
                dc.DrawRectangle(null, new Pen(Couleur(l.Avis), l.Avis == Avis.Top ? 4 : 3), cadre);
            var t = Trait.Texte(l.Texte, 17, Couleur(l.Avis));
            Trait.Plaque(dc, t, cadre.X + (cadre.Width - t.Width) / 2 - 4, cadre.Bottom - t.Height - 5);
            if (l.Cout is { } cout && l.Divine > 0)
            {
                var c = Trait.Texte($"{cout:#,0} T", 13, Trait.Gris);
                Trait.Plaque(dc, c, cadre.X + (cadre.Width - c.Width) / 2 - 4, cadre.Y + 1);
            }
        }
        var bons = lignes.Where(l => l.Avis is Avis.Top or Avis.Prendre or Avis.PeuSur)
            .GroupBy(l => l.Nom).Select(g => (Ligne: g.First(), Nombre: g.Count())).Take(8).ToArray();
        var titre = Trait.Texte(bons.Length == 0 && !lignes.Any(l => l.Peut is not null) ? "Rien de cher ici" : bons.Length == 0 ? "À vérifier" : "À prendre en premier", 20, Brushes.White);
        var textes = bons.Select(b => Trait.Texte($"{Mot(b.Ligne.Avis)}   {(b.Nombre > 1 ? b.Nombre + " × " : "")}{b.Ligne.Nom}   {b.Ligne.Texte}", 17, Couleur(b.Ligne.Avis))).ToArray();
        // Grisés faute de Tribute, plusieurs Omens ont la même image : on nomme le plus cher possible.
        textes = [.. textes, .. lignes.Where(l => l.Peut is not null).GroupBy(l => l.Peut).Select(g => Trait.Texte($"SURVOLER   {(g.Count() > 1 ? g.Count() + " grisés" : "grisé")}, peut-être {g.Key}", 17, Trait.Bleu)), .. (conseils ?? []).Select(c => Trait.Texte(c.Texte, 17, c.Couleur))];
        double x = grille.Right + 90, y = grille.Y;
        double largeur = textes.Select(t => t.Width).Append(titre.Width).Max() + 24;
        dc.DrawRoundedRectangle(Trait.Fond, null, new Rect(x, y, largeur, 40 + textes.Length * 26 + 6), 6, 6);
        dc.DrawText(titre, new Point(x + 12, y + 8));
        for (int i = 0; i < textes.Length; i++)
            dc.DrawText(textes[i], new Point(x + 12, y + 40 + i * 26));
    }
}
