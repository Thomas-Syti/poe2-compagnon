using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Compagnon.Deco;

namespace Compagnon;

// Les annonces trouvées : pour chacune, sa note, ses points, et ce qu'elle change face à la pièce portée.
public sealed partial class Fenetre
{
    private static readonly (string Nom, string Cle)[] Tris = [("Note", ""), ("Prix", "Prix"), ("DPS", "TotalDPS"), ("Effective HP", "TotalEHP"), ("Coup Physical", "PhysicalMaximumHitTaken"), ("Life", "Life"), ("Mana", "Mana")];
    private bool toutesOffres;

    private static double Pourcent((double Avant, double Apres) v) => v.Avant == 0 ? 0 : (v.Apres - v.Avant) / Math.Abs(v.Avant) * 100;
    private static (double Avant, double Apres) Valeur(Comparaison c, string cle) => cle switch
    {
        // Leech et régénération, chaque seconde.
        "ManaRendu" => (c.Valeurs.GetValueOrDefault("ManaLeechGainRate").Avant + c.Valeurs.GetValueOrDefault("ManaRegenRecovery").Avant, c.Valeurs.GetValueOrDefault("ManaLeechGainRate").Apres + c.Valeurs.GetValueOrDefault("ManaRegenRecovery").Apres),
        // Ce qui reste une fois toutes les pièces portées.
        "ResteStr" or "ResteDex" or "ResteInt" => (c.Valeurs.GetValueOrDefault(cle[5..]).Avant - c.Valeurs.GetValueOrDefault("Req" + cle[5..]).Avant, c.Valeurs.GetValueOrDefault(cle[5..]).Apres - c.Valeurs.GetValueOrDefault("Req" + cle[5..]).Apres),
        "EffectiveMovementSpeedMod" => (c.Valeurs.GetValueOrDefault(cle).Avant * 100, c.Valeurs.GetValueOrDefault(cle).Apres * 100),
        _ => c.Valeurs.GetValueOrDefault(cle),
    };

    // toutes : des annonces de plusieurs places (page Investir).
    private FrameworkElement Tableau(Offre[] offres, bool toutes)
    {
        var tout = new StackPanel();
        string dit = toutes ? (offres.Any(o => o.Note > 0) ? "En haut, le meilleur gain pour son prix. Plus bas, les pièces où rien ne bat la vôtre : le compromis le plus proche." : "À ce budget, rien ne bat votre équipement. Voici le compromis le plus proche pour chaque pièce.")
                + " Remplacez une pièce à la fois, le gain des autres change ensuite un peu."
            : $"{achats.Lues} annonces lues, {achats.Essayees} essayées en entier sur votre personnage."
            + (achats.Cachees > 0 ? $" {achats.Cachees} cachées : une autre, pas plus chère, fait au moins aussi bien." : "")
            + (offres.Any(o => o.Note > 0 && !o.Bloquee) ? "" : " Aucune ne bat votre pièce sur l'ensemble : regardez ce que vous acceptez de perdre.");
        tout.Children.Add(T(dit, 14, Texte));
        if (!toutes && achats.Restantes > 0) tout.Children.Add(T($"Le site de vente a demandé une pause : {achats.Restantes} recherches n'ont pas été faites. Relancez dans quelques minutes pour tout voir.", 14, Ambre));
        tout.Children.Add(T("Note sur 100 : 50 veut dire aussi bien que votre pièce. 1 point vaut environ 1 % de DPS ou d'Effective HP, et une perte compte double. Cliquez une annonce pour la voir à côté de la vôtre."
            + (offres.Any(o => o.Essai.Place == "Amulet") ? " Amulette comptée avec votre onction actuelle, à refaire." : ""), 13, Doux));
        if (!toutes && Paliers() is { } paliers) { tout.Children.Add(SousTitre("Le meilleur gain à chaque prix")); tout.Children.Add(paliers); }
        tout.Children.Add(SousTitre("Trier par"));
        tout.Children.Add(Choix([.. Tris.Select(t => t.Nom)], Tris.FirstOrDefault(t => t.Cle == tri).Nom ?? "Note", v => { tri = Tris.First(t => t.Nom == v).Cle; Aller(courante); }));

        Offre[] liste = [.. tri switch { "" => toutes ? offres.OrderByDescending(o => o.Note > 0 ? Achats.Avantage(o) : o.Note - 1000) : offres.OrderBy(o => o.Bloquee).ThenByDescending(o => o.Note), "Prix" => offres.OrderBy(o => o.Exalts), _ => offres.OrderByDescending(o => Pourcent(Valeur(o.Mesure, tri))) }];
        var portables = offres.Where(o => !o.Bloquee && o.Niveau <= perso.Niveau && o.Note > 0).ToArray();
        var (meilleure, affaire) = toutes ? (null, null) : (portables.MaxBy(o => o.Note), portables.MaxBy(Achats.Avantage));
        // Celles qui font moins bien que la pièce portée attendent derrière le bouton, s'il y a mieux.
        Offre[] vues = toutesOffres ? liste : [.. (portables.Length > 0 && !toutes ? liste.Where(o => o.Note > 0 && !o.Bloquee) : liste).Take(10)];
        foreach (var o in vues)
        {
            tout.Children.Add(CarteOffre(o, toutes, ReferenceEquals(o, meilleure), ReferenceEquals(o, affaire)));
            if (ReferenceEquals(o, ouverte)) tout.Children.Add(Detail(o, pieces.FirstOrDefault(p => p.Place == o.Essai.Place)));
        }
        if (toutesOffres ? liste.Length > 1 : liste.Length > vues.Length) tout.Children.Add(Bouton(toutesOffres ? "Montrer seulement les meilleures" : $"Montrer aussi les {liste.Length - vues.Length} moins bonnes", () => { toutesOffres = !toutesOffres; Aller(courante); }, true));
        return Carte(toutes ? "Vos meilleurs achats" : $"Résultats : {placeCherchee}", tout);
    }

    // Ce que chaque palier de budget apporte : payer dix fois plus ne vaut pas toujours le coup.
    private FrameworkElement? Paliers()
    {
        var (div, chaos) = (EnExalts(new(1, "divine")) ?? 0, EnExalts(new(1, "chaos")) ?? 0);
        if (div <= 0 || chaos <= 0) return null;
        var bonnes = achats.Mesurees.Where(o => !o.Bloquee && o.Niveau <= perso.Niveau).ToArray();
        var l = new List<FrameworkElement>();
        double avant = double.NegativeInfinity;
        foreach (var (nom, max) in new[] { ("5 chaos", 5 * chaos), ("1 divine", div), ("3 divines", 3 * div), ("5 divines", 5 * div), ("10 divines", 10 * div), ("25 divines", 25 * div), ("sans limite", double.MaxValue) })
        {
            if (bonnes.Where(o => o.Exalts <= max * 1.02).MaxBy(o => o.Note) is not { Note: > 0 } o || o.Note <= avant + 0.5) continue;
            avant = o.Note;
            bool bon = o.Note > 0;
            var p = new StackPanel { Margin = new(0, 4, 0, 4), Children = { T($"jusqu'à {nom}", 13, Doux), T($"{o.Points.Sur100:0} sur 100", 18, bon ? Vert : Doux, true), T($"DPS {Signe(Pourcent(Valeur(o.Mesure, "TotalDPS")))} %", 13), T(o.Prix, 13, OrVif) } };
            foreach (TextBlock t in p.Children) t.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new Border { Background = Brushes.Transparent, BorderBrush = BronzeSombre, BorderThickness = new(1), Margin = new(0, 6, 8, 0), Cursor = System.Windows.Input.Cursors.Hand, Child = p, ToolTip = o.Nom };
            b.MouseLeftButtonUp += (_, _) => { ouverte = offres?.FirstOrDefault(x => x.Texte == o.Texte); toutesOffres = true; Aller(courante); };
            l.Add(b);
        }
        return l.Count < 2 ? null : Colonnes([.. l]);
    }

    private static string Signe(double v, string format = "0.0") => (v > 0 ? "+" : v < 0 ? "−" : "") + Math.Abs(v).ToString(format);

    private FrameworkElement CarteOffre(Offre o, bool toutes, bool meilleure, bool affaire)
    {
        var c = o.Mesure;
        var corps = new StackPanel();

        // La note, l'objet et son prix, puis d'où viennent les points.
        double sur100 = o.Points.Sur100;
        var teinte = o.Bloquee ? Rouge : o.Note > 1 ? Vert : o.Note < -1 ? Rouge : Doux;
        var note = new StackPanel { Width = 82, VerticalAlignment = VerticalAlignment.Center, Children = { T($"{sur100:0}", 32, teinte, true), T("sur 100", 12, Doux) } };
        foreach (TextBlock t in note.Children) t.HorizontalAlignment = HorizontalAlignment.Center;
        var nom = new StackPanel { Width = 330, VerticalAlignment = VerticalAlignment.Center, Margin = new(4, 0, 10, 0) };
        if (toutes) nom.Children.Add(Capitales(o.Essai.Place, 16, Or));
        nom.Children.Add(T(o.Nom, 15, o.Rarete == "UNIQUE" ? Unique : Rare));
        nom.Children.Add(T(o.Prix, 17, OrVif, true));
        if (meilleure) nom.Children.Add(T("◆ La meilleure", 14, Vert, true));
        if (affaire) nom.Children.Add(T("★ La meilleure pour son prix", 14, OrVif, true));
        var points = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (sujet, v) in o.Points.Details)
            if (Math.Abs(v) >= 0.5) points.Children.Add(new Border { Margin = new(0, 3, 6, 3), Padding = new(8, 2, 8, 3), BorderThickness = new(1), BorderBrush = v > 0 ? Vert : Rouge, Child = T($"{sujet} {Signe(v, "0")}", 13, v > 0 ? Vert : Rouge) });
        points.Children.Add(new Border { Margin = new(0, 3, 6, 3), Padding = new(8, 2, 8, 3), Child = T($"= {Signe(o.Note, "0")} points", 13, Texte, true) });
        var etoile = T(EstGardee(o) ? "★" : "☆", 24, EstGardee(o) ? OrVif : Doux);
        (etoile.Cursor, etoile.ToolTip, etoile.VerticalAlignment, etoile.Margin) = (System.Windows.Input.Cursors.Hand, EstGardee(o) ? "Ne plus garder" : "Garder cette annonce", VerticalAlignment.Top, new(8, -4, 4, 0));
        etoile.MouseLeftButtonUp += (_, e) => { e.Handled = true; Garder(o); };
        DockPanel.SetDock(etoile, Dock.Right);
        DockPanel.SetDock(note, Dock.Left);
        DockPanel.SetDock(nom, Dock.Left);
        corps.Children.Add(new DockPanel { Children = { note, nom, etoile, points } });

        // Les chiffres qui décident : maintenant, avec elle, et l'écart.
        var grands = new List<FrameworkElement>();
        foreach (var (titre, cle) in new[] { ("DPS", "TotalDPS"), ("Effective HP", "TotalEHP"), ("Coup Physical", "PhysicalMaximumHitTaken"), ("Life", "Life"), ("Mana", "Mana"), ("Mana rendu /s", "ManaRendu") })
        {
            var v = Valeur(c, cle);
            double p = Pourcent(v);
            bool rien = Math.Abs(p) < 0.05;
            var pile = new StackPanel { Margin = new(0, 6, 0, 4), Children = { T(titre, 12.5, Or), T(rien ? "=" : Signe(p) + " %", 19, rien ? Doux : p > 0 ? Vert : Rouge, true), T(rien ? $"{v.Apres:#,0}" : $"{v.Avant:#,0} → {v.Apres:#,0}", 12.5, Texte) } };
            foreach (TextBlock t in pile.Children) (t.HorizontalAlignment, t.TextAlignment) = (HorizontalAlignment.Center, TextAlignment.Center);
            grands.Add(pile);
        }
        corps.Children.Add(Colonnes([.. grands]));

        // Le reste : seulement ce qui change.
        var petits = new WrapPanel { Margin = new(6, 0, 0, 2) };
        foreach (var (titre, avant, apres, ecart, couleur) in Autres(o).Where(x => x.Couleur is not null))
            petits.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 1, 18, 1), Children = { T(titre + " ", 12.5, Doux), T($"{avant} → {apres}  ", 12.5, Texte), T(ecart, 12.5, couleur) } });
        if (petits.Children.Count > 0) corps.Children.Add(petits);

        void Dit(string t, Brush b) { var x = T(t, 13, b); x.Margin = new(6, 1, 0, 1); corps.Children.Add(x); }
        if (o.Perdus.Length > 0) Dit("▼ Vous perdez : " + string.Join(", ", o.Perdus), Rouge);
        var manquants = Points.Manquants(o.Essai);
        if (o.Bloquee) Dit("✖ Pas équipable : il manque " + (manquants.Length > 0 ? string.Join(" et ", manquants.Select(m => $"{m.Combien:0} de {m.Nom}")) : string.Join(", ", o.Essai.Manques)) + ". Une autre pièce peut les apporter.", Rouge);
        else if (Points.PointsArbre(o.Essai) is > 0 and var n) Dit($"▲ Il manque {string.Join(" et ", manquants.Select(m => $"{m.Combien:0} de {m.Nom}"))} : {n} point{(n > 1 ? "s" : "")} d'arbre à mettre en attributs.", Ambre);
        if (o.Niveau > perso.Niveau) Dit($"✖ Niveau {o.Niveau} demandé, vous êtes {perso.Niveau}.", Rouge);
        if (o.Chaos is { } chaos) Dit($"? Gain de DPS à vérifier : {Signe(chaos.Sans)} % contre un ennemi sans Chaos Resistance, {Signe(chaos.Avec)} % s'il en a {Achats.Resistance} %.", Ambre);
        if (o.AvecRunes is not null) Dit(o.MesRunes ? "Chiffres avec vos runes actuelles, à remettre." : "Chiffres telle que vendue : ses runes valent mieux que les vôtres, ou autant.", Doux);

        bool ouvert = ReferenceEquals(o, ouverte);
        var fond = ouvert ? B(255, 200, 110, 26) : B(0, 0, 0, 70);
        var b2 = new Border { Background = fond, BorderBrush = meilleure ? Vert : affaire ? OrVif : BronzeSombre, BorderThickness = new(1), Margin = new(0, 8, 0, 0), Padding = new(8, 8, 8, 8), Cursor = System.Windows.Input.Cursors.Hand, Child = corps };
        b2.MouseEnter += (_, _) => b2.Background = B(255, 200, 110, 26);
        b2.MouseLeave += (_, _) => b2.Background = fond;
        b2.MouseLeftButtonUp += (_, _) => { ouverte = ouvert ? null : o; Aller(courante); };
        return b2;
    }

    // Tous les autres chiffres, en texte. Couleur nulle : rien ne change.
    private IEnumerable<(string Titre, string Avant, string Apres, string Ecart, Brush? Couleur)> Autres(Offre o)
    {
        var c = o.Mesure;
        foreach (var e in new[] { "Fire", "Cold", "Lightning", "Chaos" })
        {
            var (a, b) = Valeur(c, e + "ResistTotal");
            double max = perso.ResistMax(e), utile = Math.Min(b, max) - Math.Min(a, max);
            // Au-dessus du maximum, ni gain ni perte.
            yield return ($"{e} Resistance", $"{a:0}", $"{b:0} %", Math.Abs(utile) >= 0.5 ? Signe(utile, "0") + " %" : $"(maximum {max:0})", Math.Abs(b - a) < 0.5 ? null : Math.Abs(utile) < 0.5 ? Doux : utile > 0 ? Vert : Rouge);
        }
        foreach (var e in new[] { "Fire", "Cold", "Lightning", "Chaos" }) yield return Ligne($"Coup {e}", $"{e}MaximumHitTaken", true);
        yield return Ligne("Armour", "Armour", true);
        yield return Ligne("Evasion", "Evasion", true);
        yield return Ligne("Energy Shield", "EnergyShield", false);
        yield return Ligne("Vitesse", "EffectiveMovementSpeedMod", false, " %");
        yield return Ligne("Spirit libre", "SpiritUnreserved", false);
        if (o.Rarity != o.RarityActuelle) yield return ("Item Rarity de la pièce", $"{o.RarityActuelle:0}", $"{o.Rarity:0} %", Signe(o.Rarity - o.RarityActuelle, "0") + " %", o.Rarity > o.RarityActuelle ? Vert : Rouge);
        foreach (var (nom, cle) in new[] { ("Strength", "ResteStr"), ("Dexterity", "ResteDex"), ("Intelligence", "ResteInt") })
        {
            var (a, b) = Valeur(c, cle);
            // Une réserve plus petite ne gêne que si elle devient négative.
            yield return ($"{nom} en réserve", $"{a:0}", $"{b:0}", Signe(b - a, "0"), Math.Abs(b - a) < 0.5 ? null : b < 0 ? Rouge : b > a ? Vert : Doux);
        }

        (string, string, string, string, Brush?) Ligne(string titre, string cle, bool pourcent, string suffixe = "")
        {
            var v = Valeur(c, cle);
            double d = v.Apres - v.Avant;
            return (titre, $"{v.Avant:#,0}", $"{v.Apres:#,0}{suffixe}", pourcent && v.Avant != 0 ? Signe(Pourcent(v)) + " %" : Signe(d, "#,0") + suffixe, Math.Abs(d) < 0.5 ? null : d > 0 ? Vert : Rouge);
        }
    }

    // L'annonce et la pièce portée côte à côte, tous les chiffres, et de quoi retrouver l'annonce.
    private UIElement Detail(Offre o, Personnage.Piece? reference)
    {
        var w = new WrapPanel { Margin = new(6, 12, 0, 4) };
        w.Children.Add(CarteObjet($"annonce de {(o.Age == "" ? "date inconnue" : o.Age)}", o.Nom, o.Rarete, o.Lignes, 264));
        if (reference is not null) w.Children.Add(CarteObjet("votre pièce", reference.Nom, reference.Rarete, reference.Lignes, 264));
        var d = new StackPanel { Width = 262, Children = { T(o.Prix, 22, OrVif, true), T($"environ {o.Exalts:#,0} ex", 13, Doux), T($"Vendeur : {o.Vendeur}", 14.5) } };
        d.Children.Add(Bouton("Copier le vendeur", () => Copier(o.Vendeur, "Nom du vendeur copié."), true));
        if (o.Lien is { } lien) d.Children.Add(Bouton("Aller chez le vendeur", () => ChezVendeur(lien), true));
        d.Children.Add(SousTitre("Tous les autres chiffres"));
        foreach (var (titre, avant, apres, ecart, couleur) in Autres(o)) d.Children.Add(T(couleur is null ? $"{titre} : {apres}, inchangé" : $"{titre} : {avant} → {apres}  {ecart}", 13, couleur ?? Doux));
        if (o.AvecRunes is { } r)
        {
            var autre = o.MesRunes ? o.Essai : r;
            d.Children.Add(T($"{(o.MesRunes ? "Telle que vendue" : "Avec vos runes")} : DPS {Signe(Pourcent(Valeur(autre, "TotalDPS")))} %, Effective HP {Signe(Pourcent(Valeur(autre, "TotalEHP")))} %.", 13, Doux));
        }
        w.Children.Add(d);
        return w;
    }
}
