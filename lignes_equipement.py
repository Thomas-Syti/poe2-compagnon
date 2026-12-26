# Fabrique lignes/equipement.json : pour chaque type de pièce, les lignes possibles, leurs valeurs et leur
# identifiant sur le site de vente. Source : Data/QueryMods.lua et Data/TradeSiteStats.lua du moteur.
# Usage : python lignes_equipement.py <dossier moteur>
import json, re, sys
from pathlib import Path

def lire(texte):
    """Une table Lua de données simples, en dictionnaires."""
    jeton = re.compile(r'(?:\s|--[^\n]*\n)*(\[\s*"((?:[^"\\]|\\.)*)"\s*\]\s*=|\{|\}|,|"((?:[^"\\]|\\.)*)"|-?[\d.]+(?:e-?\d+)?|true|false)')
    pos, pile, cle = texte.index('return {') + 7, [], None
    while m := jeton.match(texte, pos):
        pos, t = m.end(), m[1]
        if t[0] == '[': cle = m[2]
        elif t == '}':
            fini = pile.pop()
            if not pile: return fini
        elif t != ',':
            v = {} if t == '{' else m[3].replace('\\"', '"').replace('\\n', '\n') if t[0] == '"' else t == 'true' if t in ('true', 'false') else float(t)
            if pile: pile[-1][cle if cle is not None else len(pile[-1])] = v
            cle = None
            if t == '{': pile.append(v)
    raise SystemExit('fichier illisible')

PIECES = [(g, n, s, c) for g, l in {
    'Armures': [('Helmet', 'armour.helmet', 'Helmet'), ('Body Armour', 'armour.chest', 'Chest'), ('Gloves', 'armour.gloves', 'Gloves'), ('Boots', 'armour.boots', 'Boots'), ('Shield', 'armour.shield', 'Shield'), ('Focus', 'armour.focus', 'Focus'), ('Quiver', 'armour.quiver', 'Quiver')],
    'Bijoux': [('Amulet', 'accessory.amulet', 'Amulet'), ('Ring', 'accessory.ring', 'Ring'), ('Belt', 'accessory.belt', 'Belt'), ('Jewel', 'jewel', 'BaseJewel')],
    'Armes': [('One Hand Sword', 'weapon.onesword', '1HSword'), ('Two Hand Sword', 'weapon.twosword', '2HSword'), ('One Hand Axe', 'weapon.oneaxe', '1HAxe'), ('Two Hand Axe', 'weapon.twoaxe', '2HAxe'), ('One Hand Mace', 'weapon.onemace', '1HMace'), ('Two Hand Mace', 'weapon.twomace', '2HMace'),
              ('Spear', 'weapon.spear', 'Spear'), ('Flail', 'weapon.flail', 'Flail'), ('Dagger', 'weapon.dagger', 'Dagger'), ('Claw', 'weapon.claw', 'Claw'), ('Quarterstaff', 'weapon.warstaff', 'Quarterstaff'), ('Talisman', 'weapon.talisman', 'Talisman'), ('Bow', 'weapon.bow', 'Bow'), ('Crossbow', 'weapon.crossbow', 'Crossbow'),
              ('Wand', 'weapon.wand', 'Wand'), ('Staff', 'weapon.staff', 'Staff'), ('Sceptre', 'weapon.sceptre', 'Sceptre')],
}.items() for n, s, c in l]

# Les lignes que les joueurs cherchent le plus, dans cet ordre ; les autres sont montrées sur demande.
COURANTES = ['# to maximum Life', '#% increased Movement Speed', '# to maximum Energy Shield', '# to maximum Energy Shield (Local)', '# to maximum Mana', '# to Spirit',
    '#% to Fire Resistance', '#% to Cold Resistance', '#% to Lightning Resistance', '#% to Chaos Resistance', '#% to all Elemental Resistances', '#% increased Rarity of Items found',
    '#% increased maximum Life', '#% increased maximum Energy Shield', '#% increased maximum Mana', '# to Level of all Melee Skills', '# to Level of all Attack Skills', '# to Level of all Projectile Skills', '# to Level of all Spell Skills', '# to Level of all Minion Skills',
    '#% increased Physical Damage', 'Adds # to # Physical Damage', 'Adds # to # Physical Damage to Attacks', '#% increased Attack Speed (Local)', '#% increased Attack Speed', '#% increased Cast Speed', '#% increased Spell Damage', '#% more Spell Damage', '#% increased Elemental Damage with Attacks',
    '#% to Critical Hit Chance', '#% increased Critical Hit Chance', '#% increased Critical Hit Chance for Attacks', '#% increased Critical Hit Chance for Spells', '#% to Critical Damage Bonus', '#% increased Critical Damage Bonus', '#% increased Critical Spell Damage Bonus',
    '# to Strength', '# to Dexterity', '# to Intelligence', '# to all Attributes', '#% increased Block chance (Local)', '#% increased Mana Regeneration Rate', 'Leech #% of Physical Attack Damage as Life', 'Leech #% of Physical Attack Damage as Mana', 'Leeches #% of Physical Damage as Life', 'Leeches #% of Physical Damage as Mana',
    '#% increased Damage with Bow Skills', '#% increased Flask Charges gained', '#% increased Charm Charges gained', '#% increased Attack Damage', '#% increased Melee Damage', '#% increased Projectile Damage', '#% increased Global Physical Damage', '#% increased Elemental Damage', '#% increased Area of Effect', '#% increased Armour', '#% increased Evasion Rating',
    'Minions deal #% increased Damage', 'Gain #% of Damage as Extra Fire Damage', 'Gain #% of Damage as Extra Cold Damage', 'Gain #% of Damage as Extra Lightning Damage', '# to Level of all Fire Spell Skills', '# to Level of all Cold Spell Skills', '# to Level of all Lightning Spell Skills', '# to Level of all Chaos Spell Skills', '# to Level of all Physical Spell Skills']

donnees = Path(sys.argv[1]) / 'Data'
mods = lire((donnees / 'QueryMods.lua').read_text('utf8'))['Explicit']
site = {}
def ranger(t):
    if 'id' in t and 'text' in t: site[t['id']] = t['text']
    for v in t.values():
        if isinstance(v, dict): ranger(v)
ranger(lire((donnees / 'TradeSiteStats.lua').read_text('utf8')))

sortie = []
for groupe, nom, categorie, cle in PIECES:
    lignes = []
    for m in mods.values():
        v, tr = m.get(cle), m['tradeMod']
        if not isinstance(v, dict) or v['max'] <= 0 or '\n' in tr['text']: continue
        assert tr['id'] in site, tr
        texte = site[tr['id']]
        rang = COURANTES.index(texte) if texte in COURANTES else -1
        lignes.append((rang if rang >= 0 else 999, texte.lower(), {'stat': tr['id'], 'texte': texte, 'min': v['min'], 'max': v['max'], 'plus': bool(m.get('usePositiveSign')), 'courante': rang >= 0}))
    assert lignes, nom
    haut = []
    if groupe != 'Armes' and nom not in ('Focus', 'Quiver', 'Jewel'):
        i = 'pseudo.pseudo_total_elemental_resistance'
        haut = [{'stat': i, 'texte': site[i].replace('+#% total', '#% total'), 'min': 10, 'max': 120, 'plus': True, 'courante': True}]
    lignes.sort(key=lambda x: x[:2])
    vues = {}
    for l in [*haut, *(x[2] for x in lignes)]: vues.setdefault(l['stat'], l)
    sortie.append({'groupe': groupe, 'nom': nom, 'site': categorie, 'lignes': [*vues.values()]})
    print(nom, len(vues), 'dont courantes', sum(l['courante'] for l in vues.values()))
Path(__file__).with_name('lignes').joinpath('equipement.json').write_text(json.dumps(sortie, ensure_ascii=False, separators=(',', ':')), 'utf8')
