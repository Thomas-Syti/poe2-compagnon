<p align="center"><img src="docs/banniere.png" alt="PoE2 Compagnon : les prix et les bons choix, affichés dans votre jeu"></p>

<p align="center"><b>Combien ça vaut ? Je prends quoi au Rituel ? Quel point d'Atlas ensuite ?</b><br>La réponse s'affiche directement dans Path of Exile 2, en français.</p>

## Télécharger

1. À droite de cette page, ouvrez **Releases** et prenez **PoE2-Compagnon-Setup.exe**.
2. Double-cliquez et suivez les étapes. Pas besoin d'être administrateur.
3. Dans le jeu : langue anglaise, affichage « Windowed Fullscreen ».

Vous préférez ne rien installer ? Prenez **PoE2-Compagnon.zip**, faites « Extraire tout », puis lancez **PoE2 Compagnon.exe**.

**Mettre à jour :** fermez le jeu et lancez le nouveau setup par-dessus. Vos réglages et votre personnage sont gardés.

Sans compte et sans mot de passe. Windows prévient que le programme n'est pas signé : le code est ici, vous pouvez le lire ou le construire vous-même.

## Survolez, vous savez ce que ça vaut

![Le prix d'un Omen et d'un unique au survol](docs/survol.png)

Uniques, monnaies, Omens, runes, tablettes, Lineage Supports : le prix du jour, et s'il monte ou s'il chute.

## Votre Atlas, point par point

![Les prochains points numérotés sur l'arbre d'Atlas, qui suivent le défilement](docs/atlas.gif)

Les prochains points sont numérotés sur l'arbre du jeu. L'outil voit ceux que vous avez déjà, sur les 7 arbres : principal, Abyss, Breach, Ritual, Delirium, Expedition et Temple.

## Au Rituel, plus d'hésitation

![Le prix de chaque objet dans la fenêtre du Rituel](docs/rituel.png)

Le prix de chaque objet, quoi prendre avec votre Tribute, et les Omens grisés à vérifier avant un reroll.

## Vos bonnes waystones, éclairées d'un coup

![La page Recherche](docs/recherche.png)

Choisissez : 40 % de Monster Effectiveness, 15 % de Pack Size, sans telle ligne dangereuse. L'outil écrit la recherche, vous la collez dans le coffre avec Ctrl+F.

## Dans le marché du jeu, comparez en une touche

![Les gains et les pertes à côté de chaque annonce](docs/marche.png)

Importez votre personnage, faites votre recherche comme d'habitude, puis **Ctrl+Alt+C** : à côté de chaque annonce, ce que vous gagnez, ce que vous perdez, et si vous pouvez la porter.

## Il cherche votre équipement à votre place

![La page Achats](docs/achats.png)

L'outil essaie chaque ligne possible sur votre personnage et coche ce qui rapporte le plus. Tout se corrige : minimum, maximum, lignes voulues ou refusées, tous les filtres utiles du marché. Puis le site officiel s'ouvre avec la recherche déjà remplie. C'est toujours vous qui achetez.

![Les lignes de tablettes conseillées, marquées d'une étoile](docs/tablettes.png)

Pour les tablettes, les lignes conseillées ont une étoile et sont déjà cochées. Vos choix et vos budgets sont gardés pour chaque type.

## Allumez ou éteignez tout d'une touche

![La page Affichages](docs/affichages.png)

Quatre profils en un clic : Conseillé, Discret, Combat, Complet. Puis un interrupteur et une touche au choix par affichage, une autre touche pour tout masquer d'un coup, et un petit menu posé sur le jeu.

## Un prix en deux secondes

![La recherche rapide](docs/rapide.png)

**Ctrl+K** dans l'outil, **Ctrl+Alt+K** depuis le jeu : tapez quelques lettres, le prix s'affiche. Suivez un objet, et l'outil vous prévient si son prix bouge de 20 %.

## Importez votre personnage et suivez un build

![Un personnage importé](docs/personnage.png)

Sans compte ni mot de passe : collez le code de votre personnage (poe.ninja, Path of Building, pobb.in...). Vous voyez vos chiffres, et Ctrl+C sur un objet dit ce que vous gagnez ou perdez. Il est gardé sur votre PC avec ses versions d'avant, et rouvert tout seul. Ajoutez un fichier **.build** de Maxroll ou de Mobalytics : la page Arbre donne les points à prendre, dans l'ordre.

## Et aussi

- **Coffre et inventaire :** la valeur totale de l'onglet ouvert.
- **Waystones :** les lignes dangereuses. Avec votre personnage importé, celles qui visent votre point faible passent en rouge.
- **Sessions :** vos maps, leur durée, vos morts.
- **Filtre :** un filtre d'objets aux prix du jour, à partir de votre filtre NeverSink.
- **Bourse :** tous les prix, et leur variation sur 7 jours.

![La page Bourse](docs/bourse.png)

Dans le jeu, le Rituel, l'Atlas et le coffre ont chacun leur petit bouton allumé/éteint.

## Est-ce sûr ?

Le Compagnon regarde l'image du jeu, l'objet que vous copiez avec Ctrl+C, et le journal du jeu (changements de zone et morts seulement, jamais les messages). Il demande les prix à [poe.ninja](https://poe.ninja), et le code d'un build au site du lien que vous collez. Il ne clique pas, n'appuie sur aucune touche, ne lit pas la mémoire du jeu et n'envoie rien à personne.

C'est un outil de joueur gratuit, sans lien avec Grinding Gear Games, qui n'approuve aucun outil externe : vous l'utilisez à vos risques.

## Limites

Les prix sont indicatifs. Les objets rares et magiques n'ont pas de prix. Mis au point en 2560 × 1440 ; les autres écrans 16:9 sont adaptés, mais moins testés.

## Pour les curieux

Construire soi-même, avec le SDK .NET 10, Git Bash et Python :

```
bash construire.sh sortie PoE2-Compagnon.zip
```

Avec [Inno Setup 6](https://jrsoftware.org/isinfo.php) installé, le setup est construit aussi, dans `sortie`.

L'ordre des points d'Atlas est dans [ordre_atlas.py](ordre_atlas.py) : il se change en une ligne. Il a été choisi après comparaison de plusieurs guides, dont [Metabot](https://metabot.gg/en/path-of-exile-2/guides/atlas-guide), [Raiddex](https://raiddex.com/en/path-of-exile-2/guides/atlas-passive-tree), [Xboosty](https://xboosty.com/blog/path-of-exile-2/poe-2-atlas-tree-guide-node-order-and-first-maps-in-1-0-134), [Guides-factory](https://guides-factory.com/guides/poe2-abyss-farming-guide) et [Poe2fun](https://poe2fun.com/guides/breach-atlas-passives-guide).

Les calculs de personnage utilisent les formules de Path of Building. Pour les inclure, donnez à `construire.sh` le dossier d'un [Path of Building PoE2 avec MCP](https://github.com/filipecavalc/PathOfBuilding-PoE2-mcp), corrigé par `outils/corriger.py` : `MOTEUR=<dossier> bash construire.sh ...`. `outils/preparer_moteur.py` en retire tout ce qui touche à un compte.

## Licence

Code sous [licence MIT](LICENSE). La lecture d'image est reprise de [poe2pricer](https://github.com/saxe78/poe2pricer) (saxe78) et de [poe2-ritual-checker](https://github.com/Dev-Jahn/poe2-ritual-checker) (Dev-Jahn), licence MIT : voir [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Les formules de calcul viennent de [Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) (MIT). Projet sans lien avec Path of Building, Maxroll, Mobalytics ou poe.ninja. Les images, noms et textes du jeu appartiennent à Grinding Gear Games.
