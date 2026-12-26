namespace Compagnon;

// Plusieurs pièces achetées ensemble, avec les chiffres mesurés ensemble.
public sealed record Ensemble(string Titre, Offre[] Pieces, double Exalts, Dictionary<string, (double Avant, double Apres)> Valeurs, double Note)
{
    public double Ecart(string cle) => Valeurs.GetValueOrDefault(cle) is var v ? v.Apres - v.Avant : 0;
    public double Pourcent(string cle) => Valeurs.GetValueOrDefault(cle) is { Avant: > 0 } v ? (v.Apres - v.Avant) / v.Avant * 100 : 0;
    public string[] Manques => [.. new[] { ("Str", "Strength"), ("Dex", "Dexterity"), ("Int", "Intelligence") }.Where(a => Valeurs.GetValueOrDefault(a.Item1).Apres < Valeurs.GetValueOrDefault("Req" + a.Item1).Apres).Select(a => $"{Math.Ceiling(Valeurs["Req" + a.Item1].Apres - Valeurs[a.Item1].Apres):0} de {a.Item2}")];
}

// La meilleure combinaison pour un budget total : une perte sur une pièce peut être rattrapée par une autre,
// ce qu'aucune recherche pièce par pièce ne voit.
public static class Combinaisons
{
    private static readonly string[] Elements = ["Fire", "Cold", "Lightning"];

    private sealed record Voie(Offre[] Pieces, double Prix, double Score, double Peine, double Dps, double Coup, double Ehp, double Life, double Chaos, double Mana, double Rarity, double[] Res, double[] Attr, double[] Req);

    // Les offres qui méritent d'être combinées : les meilleures de plusieurs points de vue, à tous les prix.
    private static Offre[] Trier(IEnumerable<Offre> offres, int niveau)
    {
        var l = offres.Where(o => o.Niveau <= niveau).ToArray();
        double P(Offre o, string c) => o.Essai.Valeurs.GetValueOrDefault(c) is { Avant: > 0 } v ? (v.Apres - v.Avant) / v.Avant * 100 : 0;
        double E(Offre o, string c) => o.Essai.Valeurs.GetValueOrDefault(c) is var v ? v.Apres - v.Avant : 0;
        Func<Offre, double>[] vues =
        [
            o => o.Note + 40 * o.Essai.Manques.Length, o => (o.Note + 40 * o.Essai.Manques.Length + 20) / Math.Log(o.Exalts + 20), o => P(o, "PhysicalMaximumHitTaken"), o => P(o, "TotalDPS"), o => P(o, "TotalEHP"),
            o => E(o, "FireResistTotal"), o => E(o, "ColdResistTotal"), o => E(o, "LightningResistTotal"), o => E(o, "Dex") + E(o, "Str") + E(o, "Int"), o => P(o, "PhysicalMaximumHitTaken") / Math.Log(o.Exalts + 20),
        ];
        return [.. vues.SelectMany((v, i) => l.OrderByDescending(v).Take(i < 3 ? 5 : 3)).Distinct()];
    }

    public static async Task<Ensemble[]> ChercherAsync(Personnage perso, IReadOnlyDictionary<string, Offre[]> candidats, double budget, string priorite, Action<string> etat)
    {
        etat("Calcul des meilleures combinaisons...");
        var (kd, ks) = Achats.Priorites(priorite);
        double[] max = [.. Elements.Select(perso.ResistMax)], res = [.. Elements.Select(e => perso.V(e + "ResistTotal"))];
        // Une résistance déjà sous le maximum doit seulement ne pas baisser.
        double[] seuil = [.. Elements.Select((_, i) => Math.Min(max[i], res[i]))];
        string[] attributs = ["Str", "Dex", "Int"];
        Voie Ajouter(Voie v, Offre o)
        {
            var x = o.Essai.Valeurs;
            double P(string c) => x.GetValueOrDefault(c) is { Avant: > 0 } a ? Math.Log(Math.Max(0.2, a.Apres / a.Avant)) * 100 : 0;
            double E(string c) => x.GetValueOrDefault(c) is var a ? a.Apres - a.Avant : 0;
            double[] r = [.. Elements.Select((e, i) => v.Res[i] + E(e + "ResistTotal"))];
            double[] at = [.. attributs.Select((a, i) => v.Attr[i] + E(a))], rq = [.. attributs.Select((a, i) => Math.Max(v.Req[i], x.GetValueOrDefault("Req" + a).Apres))];
            // EHP mesuré pièce par pièce : la part due à une résistance perdue est rattrapée ailleurs, on ne la compte qu'à la fin.
            double perdu = Elements.Select((e, i) => Math.Max(0, max[i] - (res[i] + E(e + "ResistTotal")))).Sum();
            var n = new Voie([.. v.Pieces, o], v.Prix + o.Exalts, 0, 0, v.Dps + P("TotalDPS"), v.Coup + P("PhysicalMaximumHitTaken"), v.Ehp + P("TotalEHP") + 0.4 * perdu, v.Life + P("Life"), v.Chaos + E("ChaosResistTotal"), v.Mana + P("Mana"), v.Rarity + o.Rarity - o.RarityActuelle, r, at, rq);
            double manque = Elements.Select((_, i) => Math.Max(0, seuil[i] - r[i])).Sum(), attr = attributs.Select((_, i) => Math.Max(0, rq[i] - at[i])).Sum();
            static double D(double p) => p < 0 ? 2 * p : p; // une perte compte double, comme pour une seule pièce
            return n with { Score = kd * D(n.Dps) + ks * (D(n.Ehp) + 0.5 * D(n.Coup)) + 0.6 * D(n.Life) + 0.15 * D(n.Mana) + 0.25 * n.Chaos + 0.35 * n.Rarity - 3 * n.Pieces.Sum(p => p.Perdus.Length), Peine = 1.2 * manque + 2 * attr };
        }
        var depart = new Voie([], 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, res, [.. attributs.Select(perso.V)], [0, 0, 0]);
        var retenues = candidats.Select(c => Trier(c.Value, perso.Niveau)).Where(c => c.Length > 0).ToArray();
        // Une recherche par but : la meilleure partout n'est pas celle qui protège le plus, ni celle qui frappe le plus.
        IEnumerable<Voie> Chercher(Func<Voie, double> but, double argent, int combien, Func<Voie, bool>? si = null)
        {
            var voies = new List<Voie> { depart };
            foreach (var offres in retenues)
            {
                voies = [.. voies.SelectMany(v => offres.Where(o => v.Prix + o.Exalts <= argent * 1.005 && v.Pieces.All(p => p.Texte != o.Texte)).Select(o => Ajouter(v, o)).Prepend(v))];
                // Ce qui manque en route peut encore être rattrapé : il ne compte qu'en partie avant la fin.
                if (voies.Count > 1200) voies = [.. voies.GroupBy(v => (int)(v.Prix / Math.Max(1, argent) * 8)).SelectMany(g => g.OrderByDescending(v => but(v) - 0.3 * v.Peine).Take(150))];
            }
            return voies.Where(v => v.Pieces.Length > 0 && si?.Invoke(v) != false).OrderByDescending(v => but(v) - v.Peine).Take(combien);
        }
        var essais = Chercher(v => v.Score, budget, 6)
            .Concat(Chercher(v => 3 * v.Coup + 0.25 * v.Score, budget, 7, v => v.Dps >= -6))
            .Concat(Chercher(v => 2 * v.Coup + 0.5 * v.Score, budget, 5, v => v.Dps >= -0.4))
            .Concat(Chercher(v => 3 * v.Dps + 0.25 * v.Score, budget, 5, v => v.Coup >= -3))
            .Concat(Chercher(v => v.Score + v.Coup, budget / 2, 4)).DistinctBy(v => string.Join('|', v.Pieces.Select(p => p.Vendeur + p.Nom))).ToArray();
        if (essais.Length == 0) return [];
        etat($"{essais.Length} combinaisons essayées ensemble sur votre personnage...");
        var mesures = await perso.EssayerEnsembleAsync([.. essais.Select(v => v.Pieces.Select(p => (p.Essai.Place, p.Texte)).ToArray())]);
        var l = new List<Ensemble>();
        foreach (var (v, m) in essais.Zip(mesures))
        {
            var e = new Ensemble("", v.Pieces, v.Prix, m, 0);
            double D(string c) => e.Pourcent(c) is < 0 and var p ? 2 * p : e.Pourcent(c);
            double sous = Elements.Select((x, i) => Math.Max(0, seuil[i] - m.GetValueOrDefault(x + "ResistTotal").Apres)).Sum();
            l.Add(e with { Note = kd * D("TotalDPS") + ks * (D("TotalEHP") + 0.5 * D("PhysicalMaximumHitTaken")) + 0.6 * D("Life") + 0.15 * D("Mana") + 0.25 * e.Ecart("ChaosResistTotal") + 0.35 * v.Rarity - 0.5 * sous - 40 * e.Manques.Length - 3 * v.Pieces.Sum(p => p.Perdus.Length) });
        }
        // Portables, et sans résistance tombée sous ce que le joueur a déjà (deux points près).
        var valables = l.Where(e => e.Manques.Length == 0 && Elements.Select((x, i) => seuil[i] - e.Valeurs.GetValueOrDefault(x + "ResistTotal").Apres).All(x => x <= 2)).ToArray();
        var choix = new List<Ensemble>();
        void Prendre(string titre, IEnumerable<Ensemble> parmi, Func<Ensemble, double> but) { if (parmi.MaxBy(but) is { } e && choix.All(c => !c.Pieces.SequenceEqual(e.Pieces))) choix.Add(e with { Titre = titre }); }
        double Coup(Ensemble e) => e.Pourcent("PhysicalMaximumHitTaken");
        double Dps(Ensemble e) => e.Pourcent("TotalDPS");
        Prendre("La meilleure dans l'ensemble", valables.Where(e => e.Note > 1), e => e.Note);
        Prendre("Pour encaisser les gros coups Physical", valables.Where(e => Coup(e) >= 2), e => 3 * Coup(e) + 0.25 * e.Note);
        Prendre("Plus solide, sans perdre de dégâts", valables.Where(e => Coup(e) >= 2 && Dps(e) >= -0.3), e => 2 * Coup(e) + 0.5 * e.Note);
        Prendre("Pour faire plus de dégâts", valables.Where(e => Dps(e) >= 2), e => 3 * Dps(e) + 0.25 * e.Note);
        Prendre("Pour la moitié du budget", valables.Where(e => e.Exalts <= budget / 2 && (e.Note > 1 || Coup(e) >= 3)), e => e.Note + Coup(e));
        return [.. choix];
    }

    // L'ordre où les équiper : d'abord celles qui passent seules, puis celles que les précédentes rendent possibles.
    public static Offre[] Ordonner(Ensemble e, Personnage perso)
    {
        var reste = e.Pieces.ToList();
        var l = new List<Offre>();
        string[] a = ["Str", "Dex", "Int"];
        double[] ici = [.. a.Select(perso.V)];
        while (reste.Count > 0)
        {
            double Manque(Offre o) => a.Select((x, i) => Math.Max(0, o.Essai.Valeurs.GetValueOrDefault("Req" + x).Apres - ici[i] - (o.Essai.Valeurs.GetValueOrDefault(x) is var v ? v.Apres - v.Avant : 0))).Sum();
            var o = reste.MinBy(Manque)!;
            for (int i = 0; i < 3; i++) ici[i] += o.Essai.Valeurs.GetValueOrDefault(a[i]) is var v ? v.Apres - v.Avant : 0;
            reste.Remove(o);
            l.Add(o);
        }
        return [.. l];
    }
}
