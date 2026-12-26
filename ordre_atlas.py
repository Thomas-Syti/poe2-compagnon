# L'ordre des points d'Atlas conseillé par le Compagnon, écrit à la main après avoir comparé plusieurs guides.
# Seuls les grands points sont listés ; les petits qui y mènent sont ajoutés par le chemin le plus court.
# Usage : python ordre_atlas.py  (réécrit « plans » dans data/atlas.json)
import json, os
from collections import deque
F = os.path.join(os.path.dirname(os.path.abspath(__file__)), "data", "atlas.json")

ORDRES = {
    # Plus de Rares, puis des waystones en continu, puis les Rares plus forts ; les villes et la Corruption, qui durcissent les maps, à la fin.
    "main": """Delwyn's Tracking; Light of the Draíocht; Eons of Escalation; Serle's Legacy; Energised Runes; Eons of Domination; Treasured Caches; Bardiyan Craftsmanship; Eons of Contamination;
        Desert Adept; Mutating Monsters; Mountain Adept; Adaptive Biology; The Journey Ahead; Nemesis Rising; Evolving Throngs; Symbiotic Strongboxes; Overlord's Influence;
        Healing the Land; Environment of the Exceptional; Grass Mastery; Civil Turmoil; Adversary's Hoard; Matriarch's Power; Divine Power; Patriarch's Power; Spires of the Precursors; The Chosen Path;
        Scattered Relics; Seasonal Blessing; Edict's Aftermath; Multi-Dimensional Lattice; Fellow Outcasts; Dressed in Fineries; Swamp Adept; Grass Adept; Forest Adept; Water Adept;
        Essence Dowsing; Craftsman's Creed; Blood on the Stones; Divined Blessing; Unseen Rivers; Well-equipped Opponents; Crystalline Overgrowth; Uncommon Alliances; Viridi's Sacrifice; Curious Spirits; Irregular Stones;
        Overlord's Domain; Crystalline Patterns; Legendary Duels; On the Wind; Fabled Showdown; History of the Precursors; Gift of the Cleansed; Mountain Mastery; Water Mastery; Spirit-Touched Spoils; Gathered Masses;
        Intensifying Energies; Famous Locals; Lord of the Runes; Sacred Sap; Corrupted Lattices; History of the Ezomytes; History of the Vaal; History of the Faridun;
        Cataclysm's Wake; Civil Contentment; Precursor Influence; Heart of Corruption; Forest Mastery; Desert Mastery; Swamp Mastery""",
    "abyss-omens": """From Below; Dark Depths; Strange Aversions; Rotting Bones; Vile Treasures; Balance of Power; Ghastly Relics; Lord of the Pit; Sprawling Rupture; Unholy Influence; Dark Bloodlines; Shadow of Undeath;
        Abyssal Ire; Close to the Surface; Stir the Swarm; Endless War; Armaments of Evil; Blessing of the Source""",
    "abyss-chests": """Strange Aversions; Rotting Bones; Balance of Power; Ghastly Relics; From Below; Dark Depths; Lord of the Pit; Vile Treasures; Abyssal Ire; Close to the Surface; Sprawling Rupture; Stir the Swarm; Endless War;
        Dark Bloodlines; Shadow of Undeath; Unholy Influence; Armaments of Evil; Blessing of the Source""",
    "ritual-omens": """Tempting Offers; Reborn in Shadow; From the Mists; Patient Devotion; Traveller's Woe; Bring Forth the Unseen; Between Two Worlds; Ancient Enmities; Royal Tithe; Magnanimous Offerings; Prayer and Pledge; Ongoing Chants;
        Mysterious Rites; Umbral Gathering; Hour of the Nameless; Invigorated Sacrifices; Royal Lenience; Spreading Darkness""",
    "ritual-uniques": """Reborn in Shadow; Tempting Offers; Traveller's Woe; Spreading Darkness; Royal Tithe; Hour of the Nameless; Ongoing Chants; Patient Devotion; From the Mists; Umbral Gathering; Magnanimous Offerings; Bring Forth the Unseen;
        Prayer and Pledge; Between Two Worlds; Mysterious Rites; Ancient Enmities; Royal Lenience; Invigorated Sacrifices""",
    "breach-gifts": """Breeding Program; Moment of Risk; Diverse Control; Reality Wound; Shape the Chains; Growing Wealth; Frantic Invasion; Study the Chains; Swelling Hives; Provoke the Swarm; Sole Purpose; Tear Open the Rift;
        Essence Transference; Flesh Flower; Exquisite Design; Reactive Hiveseeding""",
    "delirium": """There's nowhere to hide...; You thought you were free?; Is this about me... or you?; The mirrors... the mirrors!; I know your childhood fears...; Come on! Face me!; You can't scare me anymore!; I see your true nature now!;
        Is that the best you've got?!; You can't just wake up from this one.; These demons are all your own...; Get out of my head!; Recurring Nightmares; Are you sure you want to do that?; I'm not alone anymore!""",
    "exp-chests": """Steady Development; Strategic Advantage; Expanding Territory; Sown Seeds; The Quest Continues; Double or Nothing; Gaining Traction; Calculated Investment; Buried Ambition; Face the Past; Feeling Lucky?; Cultivate the Sea""",
    "temple": """Offerings to the Queen; Military Reinforcements; Loyal Gatekeepers; Patrolling Legions; Stolen Authority; Training and Preparation; Power Relays; Efficient Arteries; Transcendent Progress; Protected Treasures; Expanded Designs;
        Bloodrite Vestments; Riches of the Empire; Atziri's Assets; Xipocado's Machinations; Secrets of the Ancients; Royal Prerogative; The Lost Architect""",
}
CHOIX = {
    "main": {"The Journey Ahead": "Rarity d'abord ; Pack Size quand tout meurt vite", "Nemesis Rising": "Rarity d'abord ; plus de Rares ensuite"},
    "delirium": {"Recurring Nightmares": "Le Fog s'étend à plus de maps"},
    "exp-chests": {"Steady Development": "Un Explosive de plus au début ; un Remnant quand vous les placez bien", "Strategic Advantage": "Explosives plus rapides ; monstres affaiblis si vous peinez", "Expanding Territory": "Plus d'Expeditions, donc plus de Logbooks",
        "Double or Nothing": "Rien de plus si les Expeditions sont déjà dures", "Calculated Investment": "Plus d'objets par Runic Modifier", "Cultivate the Sea": "Water"},
    "temple": {"Atziri's Assets": "Temple Currency"},
}
# Ce que fait chaque grand point, en français, pour les arbres qui n'avaient que le texte du jeu.
TEXTES = {
    "Delirium": {"The mirrors... the mirrors!": "50 % plus de petits miroirs dans le Fog", "Recurring Nightmares": "Règle la façon dont le Fog s'étend depuis un Grand Mirror", "Is this about me... or you?": "Débloque les Simulacrum Splinters (maps 75+)",
        "I see your true nature now!": "Des Shards peuvent ajouter un boss, ou un Grand Mirror", "You thought you were free?": "25 % de chance d'un Simulacrum de plus", "There's nowhere to hide...": "Le Fog couvre toutes les maps autour d'un Simulacrum",
        "Are you sure you want to do that?": "Un miroir de Delirium en plus dans les maps à Grand Mirror", "I know your childhood fears...": "25 % de Liquid Emotions en plus, parfois Ancient", "You can't scare me anymore!": "Les boss peuvent donner des Potent Emotions",
        "Is that the best you've got?!": "50 % plus de Shards d'Escalation", "You can't just wake up from this one.": "Le Fog dure 30 % de plus", "Come on! Face me!": "Plus de boss dans le Fog, et chacun arrête le temps 10 secondes",
        "Get out of my head!": "Magics plus dangereux : 25 % ont un modificateur de plus", "These demons are all your own...": "Les Rares font toujours apparaître des démons", "I'm not alone anymore!": "Les Azmeri Spirits créent des petits miroirs"},
    "Expedition": {"Gaining Traction": "Chaque Remnant activé donne plus de Rarity", "Feeling Lucky?": "Farrow vend du Liquid Verisium", "Calculated Investment": "Un bonus au choix par Runic Modifier", "The Quest Continues": "Grand Expeditions plus riches et +1 niveau de zone",
        "Expanding Territory": "Plus de Remnants, ou plus d'Expeditions", "Double or Nothing": "Règle les Runic Modifiers ajoutés par les Remnants", "Strategic Advantage": "Explosives plus rapides, ou monstres affaiblis", "Cultivate the Sea": "Les îles comptent aussi comme un autre type de zone",
        "Buried Ambition": "Des Verisium Sentries peuvent apparaître", "Steady Development": "Un Explosive ou un Remnant de plus", "Face the Past": "Le Tomb of the Fallen Knight peut apparaître", "Sown Seeds": "Beaucoup plus de Logbooks grâce aux Runic Modifiers"},
    "Incursion": {"Expanded Designs": "Une salle spéciale de plus après l'Architect", "Royal Prerogative": "15 % de chance de garder une salle spéciale", "Protected Treasures": "Une salle spéciale sur deux a plus de coffres ou d'objets", "Power Relays": "Bonus de salle 10 % plus forts",
        "Secrets of the Ancients": "Des salles qui ajoutent un bonus de type de zone", "Transcendent Progress": "Les salles montent jusqu'au Tier 4", "Xipocado's Machinations": "Bonus plus forts pour chaque salle différente", "Efficient Arteries": "Bonus 15 % plus forts pour les salles à 4 voisines",
        "Training and Preparation": "Le Temple gagne un niveau de zone", "Riches of the Empire": "15 % de chance de doubler la Temple Currency", "Bloodrite Vestments": "Le coffre d'Atziri donne un Sacrificial Regalia", "Stolen Authority": "35 % de Medallions en plus",
        "Atziri's Assets": "Une récompense de plus dans le coffre d'Atziri", "Military Reinforcements": "Les Vaal Beacons appellent plus de monstres", "The Lost Architect": "Les boss du Temple peuvent donner le Medallion de Zantipi", "Loyal Gatekeepers": "Un boss de Vaal Beacon sur deux porte une Essence",
        "Offerings to the Queen": "Chaque Vaal Beacon corrompt un Rare ou un boss", "Patrolling Legions": "Chaque Vaal Beacon peut ajouter un boss Vaal"},
}

def main():
    d = json.load(open(F, encoding="utf8"))
    arbres = {a["cle"]: a for a in d["arbres"]}
    for p in d["plans"]:
        a = arbres[p["arbre"]]
        noms = {n["nom"]: n["id"] for n in a["noeuds"] if n["taille"] > 0}
        voisins = {}
        for x, y in a["liens"]:
            voisins.setdefault(x, []).append(y); voisins.setdefault(y, []).append(x)
        permis = set(p["ordre"]) | {a["depart"]}
        grands = {n["id"] for n in a["noeuds"] if n["taille"] > 0}
        pris, ordre = {a["depart"]}, []
        voulus = [x.strip() for x in ORDRES[p["cle"]].split(";")]
        inconnus = [v for v in voulus if v not in noms]
        if inconnus: raise SystemExit(f"{p['cle']} : noms inconnus {inconnus}")
        def vers(but, eviter):
            avant, file = {i: None for i in pris}, deque(sorted(pris))
            while file:
                x = file.popleft()
                if x == but:
                    c = []
                    while x is not None and x not in pris: c.append(x); x = avant[x]
                    return c[::-1]
                for y in voisins.get(x, []):
                    if y not in avant and y in permis and not (y in eviter and y != but): avant[y] = x; file.append(y)
            return None
        for v in voulus:
            but = noms[v]
            if but in pris: continue
            # De préférence sans traverser un grand point prévu plus tard.
            c = vers(but, grands - pris) or vers(but, set())
            if c is None: raise SystemExit(f"{p['cle']} : {v} n'est relié à rien")
            for i in c:
                if i in grands and i != but: print(f"  {p['cle']} : {v} passe par {next(n['nom'] for n in a['noeuds'] if n['id'] == i)}")
            ordre += c; pris |= set(c)
        reste = [i for i in p["ordre"] if i not in pris]
        if reste: print(f"  {p['cle']} : ajoutés à la fin", reste); ordre += reste
        assert len(ordre) == len(set(ordre)) and set(ordre) == set(p["ordre"])
        p["ordre"] = ordre
        if p["cle"] in ("exp-chests", "delirium", "temple"): p["choix"] = {}
        for n, t in CHOIX.get(p["cle"], {}).items(): p["choix"][str(noms[n])] = t
        print(p["cle"], len(ordre), "points,", len(voulus), "grands")
    for a in d["arbres"]:
        for n in a["noeuds"]:
            n.pop("stats", None)
            if n["nom"] in TEXTES.get(a["cle"], {}) and n["taille"] > 0: n["texte"] = TEXTES[a["cle"]][n["nom"]]
        manque = [t for t in TEXTES.get(a["cle"], {}) if t not in {n["nom"] for n in a["noeuds"]}]
        if manque: raise SystemExit(f"texte sans point : {manque}")
    d["source"] = "Noms et positions : données du jeu 1.0. Ordre : choisi pour le Compagnon après comparaison de plusieurs guides."
    json.dump(d, open(F, "w", encoding="utf8"), ensure_ascii=False, separators=(",", ":"))

main()
