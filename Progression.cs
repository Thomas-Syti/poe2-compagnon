using System.Windows;
using System.Windows.Media;
using Poe2Pricer.Core;

namespace Compagnon;

public sealed record Etat(DateTime Quand, string Nom, int Niveau, double Dps, double Life, double Ehp, bool Combat = false);

// Une ligne par mise à jour du personnage, pour voir le chemin parcouru (progression.json).
public static class Progression
{
    private static string Fichier => Path.Combine(AppContext.BaseDirectory, "progression.json");

    public static Etat[] Lire()
    {
        try { return File.Exists(Fichier) ? JsonFiles.Read<Etat[]>(Fichier) : []; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidDataException) { return []; }
    }

    public static void Ajouter(Personnage p)
    {
        var e = new Etat(DateTime.Now, p.Nom, p.Niveau, Math.Round(p.V("TotalDPS")), Math.Round(p.V("Life")), Math.Round(p.V("TotalEHP")), p.EnCombat);
        var l = Lire();
        // Rien n'a bougé : pas de ligne de plus.
        if (l.LastOrDefault(x => x.Nom == p.Nom) is { } d && (d.Niveau, d.Dps, d.Life, d.Ehp, d.Combat) == (e.Niveau, e.Dps, e.Life, e.Ehp, e.Combat)) return;
        try { JsonFiles.Write(Fichier, (Etat[])[.. l.TakeLast(499), e]); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Journal.Noter("progression : " + x.Message); }
    }
}

// Une petite courbe dorée : première valeur à gauche, dernière à droite.
public sealed class Courbe(double[] valeurs, string nom) : FrameworkElement
{
    protected override Size MeasureOverride(Size t) => new(double.IsInfinity(t.Width) ? 240 : t.Width, 92);

    protected override void OnRender(DrawingContext dc)
    {
        double l = ActualWidth, h = ActualHeight, haut = 34, bas = h - 8;
        var titre = new FormattedText($"{nom}  {valeurs[0]:#,0} → {valeurs[^1]:#,0}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Deco.Police, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 15, Deco.Texte, 1);
        dc.DrawText(titre, new(4, 4));
        dc.DrawLine(new Pen(Deco.BronzeSombre, 1), new(4, bas), new(l - 4, bas));
        if (valeurs.Length < 2) return;
        double mini = valeurs.Min(), ecart = Math.Max(1, valeurs.Max() - mini);
        Point P(int i) => new(8 + (l - 16) * i / (valeurs.Length - 1), bas - 4 - (bas - haut - 8) * (valeurs[i] - mini) / ecart);
        var g = new StreamGeometry();
        using (var s = g.Open()) { s.BeginFigure(P(0), false, false); s.PolyLineTo([.. Enumerable.Range(1, valeurs.Length - 1).Select(P)], true, true); }
        dc.DrawGeometry(null, new Pen(Deco.Or, 2), g);
        dc.DrawEllipse(Deco.OrVif, null, P(valeurs.Length - 1), 4, 4);
    }
}
