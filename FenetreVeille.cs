using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Compagnon.Deco;

namespace Compagnon;

// Les veilles : une recherche gardée, refaite doucement, et un mot quand une meilleure annonce apparaît.
// Une seule toutes les 10 minutes, chacune au plus toutes les 30 : le site limite les recherches, et le jeu passe avant.
public sealed partial class Fenetre
{
    private static readonly TimeSpan EntreDeux = TimeSpan.FromMinutes(10), Chacune = TimeSpan.FromMinutes(30);
    private const int VeillesMax = 5;
    private DateTime derniereVeille = DateTime.Now; // pas au démarrage
    private CancellationTokenSource? veille;
    private readonly Dictionary<string, Offre[]> offresVeille = [];
    private readonly Dictionary<string, OffreTablette[]> tablettesVeille = [];

    private void DemarrerVeille()
    {
        if (!Calculs.Compte) return;
        var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        t.Tick += (_, _) => _ = VeillerAsync();
        t.Start();
    }

    // Laquelle refaire maintenant ? Aucune si ce n'est pas l'heure.
    public static Veille? AFaire(IEnumerable<Veille> veilles, DateTime maintenant, DateTime derniere) =>
        maintenant - derniere < EntreDeux ? null : veilles.Where(v => v.Active && maintenant - v.Derniere >= Chacune).OrderBy(v => v.Derniere).FirstOrDefault();

    private async Task VeillerAsync()
    {
        if (veille is not null || achatsEnCours || calculEnCours || !calculs.Pret || !perso.Connu || Taux.Livre is null || moteur?.Jeu.Ouvert != true && !IsVisible) return;
        if (AFaire(reglages.Veilles, DateTime.Now, derniereVeille) is { } v) await FaireAsync(v);
    }

    private async Task FaireAsync(Veille v)
    {
        derniereVeille = DateTime.Now;
        veille = new();
        var jeton = veille.Token;
        (double Note, string Dit)? mieux = null;
        try
        {
            double max = EnExalts(v.Budget) ?? 0;
            if (max <= 0) return;
            if (v.Genre == "Tablettes")
            {
                var lignes = Tablettes.Lignes(v.Quoi).Where(l => Voulues(v.Quoi).Contains(l.Stat)).ToArray();
                int n = Math.Min(reglages.TabletteMinimum.GetValueOrDefault(v.Quoi, 2), lignes.Length);
                var r = await Task.Run(() => new Tablettes(calculs) { Arret = jeton }.ChercherAsync(v.Quoi, lignes, n, max, _ => { }), jeton);
                tablettesVeille[v.Id] = r;
                if (r.MaxBy(Tablettes.Avantage) is { } t) mieux = (Tablettes.Avantage(t) * 100, $"{t.Nom} à {t.Prix}");
            }
            else
            {
                var piece = pieces.FirstOrDefault(p => p.Place == v.Quoi);
                var a = new Achats(calculs, perso) { Arret = jeton };
                var choix = reglages.PersoChoix.TryGetValue(v.Quoi, out var c) ? c : new();
                string prio = reglages.PersoPriorite;
                var plus = new Stuff.Plus(reglages.AchatFiltres with { BudgetMini = 0, Nom = "" }, 0, "", (double)v.Budget.Somme, v.Budget.Devise);
                int niveau = perso.Niveau;
                var r = await Task.Run(async () => await a.ChercherAsync(v.Quoi, max, (await a.BesoinsAsync(v.Quoi, piece, prio, _ => { })).Regler(choix, plus, niveau), prio, piece, _ => { }, true), jeton);
                offresVeille[v.Id] = r;
                if (r.Where(o => !o.Bloquee && o.Niveau <= niveau).MaxBy(o => o.Note) is { Note: > 0 } o) mieux = (o.Note, $"{o.Nom.Split(", ")[0]} à {o.Prix}, note {o.Points.Sur100:0} sur 100");
            }
        }
        catch (Exception e) when (Prevu(e)) { }
        finally
        {
            veille.Dispose();
            veille = null;
        }
        if (jeton.IsCancellationRequested) return;
        // Signalée seulement si elle bat la dernière signalée : pas deux fois la même.
        bool neuve = mieux is { } m && m.Note > v.NoteVue * 1.05 + 1;
        Changer(reglages with { Veilles = [.. reglages.Veilles.Select(x => x.Id != v.Id ? x : x with { Derniere = DateTime.Now, NoteVue = neuve ? mieux!.Value.Note : x.NoteVue, Trouvee = neuve ? mieux!.Value.Dit : x.Trouvee })] });
        if (neuve) { Journal.Noter($"veille {v.Nom} : {mieux!.Value.Dit}"); Prevenir($"Veille : {v.Nom}", mieux.Value.Dit); }
        if (courante is "Accueil" or "Achats" && !IsKeyboardFocusWithin) Aller(courante);
    }

    // Le joueur cherche lui-même : la veille lui laisse la place.
    private async Task LibererAsync()
    {
        veille?.Cancel();
        for (int i = 0; i < 100 && veille is not null; i++) await Task.Delay(100);
    }

    private void Surveiller(string genre, string quoi)
    {
        if (reglages.Veilles.Any(v => v.Genre == genre && v.Quoi == quoi)) { Dire($"« {quoi} » est déjà surveillé."); return; }
        if (reglages.Veilles.Length >= VeillesMax) { Dire($"{VeillesMax} veilles au plus : enlevez-en une d'abord."); return; }
        double vue = genre == "Tablettes" ? tablettesVues?.Select(o => Tablettes.Avantage(o) * 100).DefaultIfEmpty(0).Max() ?? 0 : offres?.Where(o => !o.Bloquee).Select(o => o.Note).DefaultIfEmpty(0).Max() ?? 0;
        Changer(reglages with { Veilles = [.. reglages.Veilles, new(Guid.NewGuid().ToString("N")[..8], quoi, genre, quoi, new(budget, devise), true, DateTime.Now, vue)] });
        Aller(courante);
        Dire($"« {quoi} » est surveillé : vous serez prévenu quand une annonce bat celles-ci. Environ toutes les 30 minutes, outil ouvert.");
    }

    private void OuvrirVeille(Veille v)
    {
        Changer(reglages with { AchatsOnglet = v.Genre, Veilles = [.. reglages.Veilles.Select(x => x.Id == v.Id ? x with { Trouvee = null } : x)] });
        if (v.Genre == "Tablettes") { typeTablette = v.Quoi; if (tablettesVeille.TryGetValue(v.Id, out var t)) (tablettesVues, typeCherche) = (t, v.Quoi); }
        else { place = v.Quoi; if (offresVeille.TryGetValue(v.Id, out var o)) (offres, placeCherchee, tri, ouverte) = (o, v.Quoi, "", null); }
        Aller("Achats");
        if (!tablettesVeille.ContainsKey(v.Id) && !offresVeille.ContainsKey(v.Id)) Dire("Les annonces trouvées avant la fermeture de l'outil ne sont plus en mémoire : cliquez « Chercher ».");
    }

    private FrameworkElement? CarteVeilles()
    {
        if (reglages.Veilles.Length == 0) return null;
        return Repli("veilles", $"Vos veilles ({reglages.Veilles.Length})", string.Join(", ", reglages.Veilles.Select(v => v.Nom)), false, () =>
        [
            .. reglages.Veilles.Select(v =>
            {
                var p = Pastille(v.Active);
                (p.Cursor, p.Margin) = (System.Windows.Input.Cursors.Hand, new(12, 0, 12, 0));
                p.MouseLeftButtonUp += (_, _) => { Changer(reglages with { Veilles = [.. reglages.Veilles.Select(x => x.Id == v.Id ? x with { Active = !x.Active } : x)] }); Aller(courante); };
                var croix = T("✕", 15, Doux);
                (croix.Cursor, croix.ToolTip) = (System.Windows.Input.Cursors.Hand, "Enlever cette veille");
                croix.MouseLeftButtonUp += (_, _) => { Changer(reglages with { Veilles = [.. reglages.Veilles.Where(x => x.Id != v.Id)] }); Aller(courante); };
                DockPanel.SetDock(croix, Dock.Right);
                DockPanel.SetDock(p, Dock.Right);
                return (UIElement)new DockPanel { Margin = new(0, 6, 0, 0), Children = { croix, p, new StackPanel { Children = { T($"{v.Nom}, {v.Budget.Somme:0.##} {v.Budget.Devise} au plus", 15, v.Active ? Texte : Doux), T(v.Trouvee is { } t ? "Trouvé : " + t : $"Vérifié {Il_y_a(v.Derniere)}, rien de mieux depuis.", 13, v.Trouvee is null ? Doux : Vert) } } } };
            }),
            T("Une recherche légère toutes les 30 minutes au plus par veille, quand le jeu ou cette fenêtre est ouvert. L'outil n'achète rien et n'écrit à personne.", 13, Doux),
        ]);
    }

    // ---- Annonces gardées, pour y revenir plus tard ----

    private bool EstGardee(Offre o) => reglages.Gardees.Any(g => g.Vendeur == o.Vendeur && g.Nom == o.Nom && g.Prix == o.Prix);
    private void Garder(Offre o)
    {
        Changer(reglages with { Gardees = EstGardee(o) ? [.. reglages.Gardees.Where(g => !(g.Vendeur == o.Vendeur && g.Nom == o.Nom && g.Prix == o.Prix))]
            : [new(o.Nom, o.Essai.Place, o.Prix, o.Vendeur, o.Lien, $"note {o.Points.Sur100:0} sur 100, DPS {Signe(Pourcent(Valeur(o.Mesure, "TotalDPS")))} %, Effective HP {Signe(Pourcent(Valeur(o.Mesure, "TotalEHP")))} %", DateTime.Now), .. reglages.Gardees.Take(29)] });
        Aller(courante);
    }

    private FrameworkElement? CarteAnnoncesGardees()
    {
        if (reglages.Gardees.Length == 0) return null;
        return Repli("gardees", $"Annonces gardées ({reglages.Gardees.Length})", "Elles ont pu être vendues depuis", false, () =>
        [.. reglages.Gardees.Select(g =>
        {
            var croix = T("✕", 15, Doux);
            (croix.Cursor, croix.ToolTip, croix.Margin) = (System.Windows.Input.Cursors.Hand, "Oublier cette annonce", new(12, 0, 0, 0));
            croix.MouseLeftButtonUp += (_, _) => { Changer(reglages with { Gardees = [.. reglages.Gardees.Where(x => x != g)] }); Aller(courante); };
            DockPanel.SetDock(croix, Dock.Right);
            var d = new DockPanel { Margin = new(0, 6, 0, 0), Children = { croix } };
            if (g.Lien is { } lien) { var b = Bouton("Aller chez le vendeur", () => ChezVendeur(lien), true); b.Margin = new(12, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
            d.Children.Add(new StackPanel { Children = { T($"{g.Quoi} : {g.Nom}, {g.Prix}", 15, Rare), T($"{g.Resume}. Gardée {Il_y_a(g.Quand)}.", 13, Doux) } });
            return (UIElement)d;
        })]);
    }
}
