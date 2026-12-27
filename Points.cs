namespace Compagnon;

// Ce qu'une pièce rapporte, rangé par sujet, d'après les chiffres mesurés avant et après. Une perte compte
// double. L'unité : 1 % de DPS ou d'Effective HP vaut environ 1 point.
public sealed record Points(double Degats, double Solidite, double VieMana, double Resistances, double Butin, double Pertes, double Port)
{
    public double Total => Degats + Solidite + VieMana + Resistances + Butin + Pertes + Port;
    // 50 : aussi bien que la pièce portée. Jamais tout à fait 0 ni 100.
    public double Sur100 => 100 / (1 + Math.Exp(-Total / 30));
    public (string Nom, double Valeur)[] Details => [("Dégâts", Degats), ("Solidité", Solidite), ("Life et mana", VieMana), ("Résistances", Resistances), ("Item Rarity", Butin), ("Pertes", Pertes), ("À corriger", Port)];

    private static readonly string[] Elements = ["Fire", "Cold", "Lightning"];
    private static readonly (string Cle, string Nom)[] Attributs = [("Str", "Strength"), ("Dex", "Dexterity"), ("Int", "Intelligence")];
    public const int ParPoint = 5, PointsAcceptes = 2; // un point d'attribut de l'arbre donne 5

    // Ce qui manque pour porter la pièce : attribut et nombre.
    public static (string Nom, double Combien)[] Manquants(Comparaison c) => [.. Attributs.Select(a => (a.Nom, Math.Ceiling(c.Valeurs.GetValueOrDefault("Req" + a.Cle).Apres - c.Valeurs.GetValueOrDefault(a.Cle).Apres))).Where(a => a.Item2 > 0)];
    // Points d'arbre qu'il faudrait changer en attributs ; null si c'est trop, ou si le manque est autre chose.
    public static int? PointsArbre(Comparaison c) => c.Manques.Length == 0 ? 0 : Manquants(c).Sum(a => (int)Math.Ceiling(a.Combien / ParPoint)) is > 0 and <= PointsAcceptes and var n ? n : null;

    // perdus : ce que la pièce portée avait et que celle-ci n'a pas (Achats.Importantes).
    public static Points Compter(Comparaison c, double rarity, string priorite, IReadOnlyCollection<string> perdus)
    {
        var (kd, ks) = Achats.Priorites(priorite);
        (double Avant, double Apres) V(string cle) => c.Valeurs.GetValueOrDefault(cle);
        static double Double(double v) => v < 0 ? 2 * v : v;
        double P(string cle) => V(cle) is { Avant: > 0 } v ? Double((v.Apres - v.Avant) / v.Avant * 100) : 0;
        double E(string cle) => V(cle) is var v ? v.Apres - v.Avant : 0;
        // Mana rendu chaque seconde, Leech et régénération ensemble : un Leech perdu ne coûte que ce qu'il rendait.
        var mana = (Avant: V("ManaLeechGainRate").Avant + V("ManaRegenRecovery").Avant, Apres: V("ManaLeechGainRate").Apres + V("ManaRegenRecovery").Apres);
        double rendu = mana.Avant > 0 ? Double(Math.Clamp((mana.Apres - mana.Avant) / mana.Avant * 100, -100, 50)) : 0;
        double pertes = 0;
        if (perdus.Contains("Spirit") && V("SpiritUnreserved").Apres < 0) pertes -= Math.Min(25, 5 - V("SpiritUnreserved").Apres); // une aura s'éteint
        if (perdus.Contains("Skill de la pièce")) pertes -= 3;
        if (perdus.Contains("Charm Slot")) pertes -= 3;
        if (perdus.Contains(Achats.Onction)) pertes -= 3;
        pertes += Math.Min(0, 50 * E("EffectiveMovementSpeedMod"));
        return new(kd * P("TotalDPS"),
            ks * (P("TotalEHP") + 0.5 * P("PhysicalMaximumHitTaken") + 0.1 * (P("FireMaximumHitTaken") + P("ColdMaximumHitTaken") + P("LightningMaximumHitTaken") + P("ChaosMaximumHitTaken"))) + Math.Max(0, 50 * E("EffectiveMovementSpeedMod")),
            0.6 * P("Life") + 0.15 * P("Mana") + 0.1 * rendu,
            // Les résistances écrites, bornées au maximum : ce qui dépasse ne rapporte rien.
            0.3 * Elements.Sum(e => Double(E(e + "Resist"))) + 0.25 * Double(E("ChaosResist")),
            0.35 * rarity, pertes, c.Manques.Length == 0 ? 0 : PointsArbre(c) is { } n ? -4 * n : -40 * c.Manques.Length);
    }
}
