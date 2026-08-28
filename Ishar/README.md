# Ishar

Recréation d'Ishar 1 (PC MS-DOS, VGA) en C# : la machine virtuelle du moteur
Silmarils, reconstruite par rétro-ingénierie, exécute le `MAIN.IO` d'origine
dans une fenêtre SDL3.

## Les données du jeu

Ce dépôt ne contient **pas** les données d'Ishar : elles restent la propriété de
Silmarils. Copiez celles de votre propre exemplaire dans `Ishar/master/Ishar/`
(`MAIN.IO`, `START.EXE`, les `.IO` et les `.FIC`) avant de lancer quoi que ce
soit. Les images exportées (`Ishar/master/png/`) et les références du test d'or
(`Ishar/master/re/out/io/`) se régénèrent depuis ces fichiers — voir plus bas.

## Lancer

```bash
dotnet run          # depuis Ishar/ ou la racine : MAIN.IO est auto-détecté
```

Ouvre la fenêtre sur un canevas 320×200 et déroule **l'introduction d'origine** :
logo Silmarils, présentation animée, puis **l'écran-titre d'Ishar**. La VM
exécute le script au rythme d'un tic par image et le clavier alimente la
variable « dernière touche » comme le gestionnaire d'INT 09h d'origine ; chaque
écran attend une touche pour passer au suivant (Échap quitte, **F1** affiche
l'état de la machine : tic, sprites tracés, palette).

`MAIN.IO` conduit la séquence seul : `op_45` charge une ressource, `op_40` en
fait une tâche qui hérite de l'élément courant, `op_DE`/`op_3D` la libèrent.
La VM s'arrête sur la boucle d'attente d'entrée de l'écran-titre — juste avant
que le choix du menu ne fasse charger le monde du jeu.

Les sprites sont projetés comme dans le jeu (`IMG:36E1` : position relative à
l'élément, échelle, origine écran, sprite **centré** sur le point obtenu) et
tracés dans l'ordre de la chaîne d'affichage. Les sept formats du blitter sont
portés (4 et 8 bits par pixel, transparent ou opaque, base de palette, remplissage).
Le texte (`op_B9`), l'ordre de superposition et le fondu (`op_BC`) restent à faire.

Pour rejouer la séquence sans écran :

```bash
ISHAR_AUTOKEY=200,1400,2600 ISHAR_SHOTS=/tmp/planche:150 \
  dotnet run -- --frames 4500      # une capture PPM tous les 150 tics
```

Options :

```bash
dotnet run -- --game <chemin/MAIN.IO>   # chemin explicite
dotnet run -- --frames 60               # sortie après 60 images (test, CI)
dotnet run -- --demo                    # l'ancien template SDL (carré rebondissant)
```

## Jouer, et s'en servir comme banc d'essai

Une partie jouée traverse en une heure ce qu'aucune mesure ne traverse en vingt
mille tics : trois pannes majeures sont sorties d'une seule (`master/re/PLAN.md`,
§0 bis). Le dossier `master/re/jouer/` en fait un instrument.

### Le canal de pilotage

`ISHAR_PILOTE=<rép>` ouvre deux tubes nommés — le jeu lit ses ordres dans
`<rép>/ordres` et répond dans `<rép>/etat`, **une ligne par ordre**, sans course :

```
touche 0x38 [modificateurs] [delai]   enfoncée deux tics
attends N                             N tics plus tard
souris x y [bouton]                   le curseur posé, enfoncé, relâché
capture /chemin.ppm                   la planche écrite
textes /chemin.txt                    ce que le jeu a IMPRIMÉ depuis le dernier appel
fin                                   le jeu s'arrête
```

`textes` mérite un mot : le moteur n'a pas de moteur de texte — chaque caractère
est un sprite de plus (`op_B9`, `IMG:2B93`) — mais la machine retient les
chaînes qu'il compose. Les lire, c'est lire les dialogues, les fiches et les
menus **sans reconnaître un seul pixel de caractère** : `1 - ENGLISH`,
`PREMIERS SOINS`, `VOTE DE L'EQUIPE :`, `EQUIPIER ADMIS`.

Contrairement à `ISHAR_AUTOKEY` et `ISHAR_CLICS`, qui figent la séquence au
lancement, chaque décision se prend ici sur ce que l'écran vient de montrer.

### Le joueur

Tout se lance **depuis la racine du dépôt**, et rien n'a besoin d'être installé
pour les deux premières formes :

```bash
dotnet build                                          # après toute retouche du C#
python3 Ishar/master/re/jouer/banc.py                 # mesurer : code 0 ou 1
python3 Ishar/master/re/jouer/campagne.py /tmp/partie # jouer, fenêtre ouverte
ISHAR_ESPRIT=1 python3 Ishar/master/re/jouer/campagne.py /tmp/partie   # jouer, piloté
```

`dotnet build` n'est pas décoratif : le pilote lance `dotnet run --no-build`
(`jouer/pilote.py`), donc un binaire périmé rejouerait l'ancienne version **sans
le dire**. Le reste se débrouille seul — le répertoire de travail se crée, et la
racine du dépôt se déduit du chemin du module, pas du répertoire courant.

Deux couches, et c'est délibéré :

- **les réflexes** (`pilote.py`) — la boussole, les cinq barres LIFE, la
  géométrie du pas, la mémoire des murs, la fuite sous 40 %, la file indienne.
  Chaque seuil est tiré d'un relevé au pixel, pas d'une intuition ; ils sont
  documentés dans le fichier et dans `jouer/DEFAUTS.md` ;
- **l'esprit** (`esprit.py`, `ISHAR_ESPRIT=1`) — Claude regarde la vue et le
  texte du jeu et choisit le prochain **objectif**, jamais le prochain pas. Une
  vingtaine à une quarantaine de décisions par campagne, aux points où le
  marcheur rend la main (`explorer(rendre_sur=...)`). Sans clé, la campagne suit
  les objectifs écrits et rien ne casse — mais `ISHAR_ESPRIT=1` sans clé
  s'arrête **avant** d'allumer le jeu plutôt que deux minutes plus tard.

Un appel raté ne coûte pas la campagne : l'esprit se replie sur « marcher S »
et le note. Mais **trois d'affilée rompent la partie** sur `ESPRIT MUET`, à
l'écran et au journal — ce n'est alors plus une coupure réseau, c'est la chaîne
qui est cassée, et une campagne qui se replie à chaque tour joue les objectifs
écrits sous un costume. Le premier essai réel l'a payé (`jouer/DEFAUTS.md`).

Ce qu'il faut pour l'esprit, et les deux pièges qui coûtent une demi-heure :

```bash
pip install --user --break-system-packages 'anthropic>=1'
export ANTHROPIC_API_KEY=...        # console.anthropic.com
```

- Les distributions récentes marquent leur Python « géré par le système »
  (PEP 668) : un `pip install` nu est **refusé**. D'où `--user`, qui est déjà
  d'où vient `numpy` sur cette machine.
- **Ne pas prendre `apt install python3-anthropic`** : il en est encore au
  majeur **0.79**, quand `esprit.py` emploie l'API actuelle (`output_config`,
  `thinking={"type": "adaptive"}`, le repli côté serveur). Le paquet a l'air
  juste et échoue obscurément.
- Attention aussi : `ant` n'est pas la CLI Anthropic ici, c'est **Apache Ant**.

Les variables qui comptent au lancement :

| variable | effet |
|---|---|
| `ISHAR_ECRAN=0` | jouer sans fenêtre (pilotes SDL muets) — `1` par défaut |
| `ISHAR_ESPRIT=1` | l'esprit prend la conduite au lieu des objectifs écrits |
| `ISHAR_ESPRIT_TOURS` | nombre maximal de décisions (40) |
| `ISHAR_ESPRIT_MODELE` | `claude-opus-5` par défaut |
| `ISHAR_ESPRIT_EFFORT` | `medium` par défaut |
| `ISHAR_TAS=0` | rejoue la panne du §AO — le contrôle positif du banc |
| `ISHAR_TAS=1` | la liste libre seule, sans le compactage de la zone des tâches |

Ce qu'une campagne laisse derrière elle, dans son répertoire de travail :
`journal.jsonl` (une ligne par événement, dont chaque `decision` avec son
`pourquoi`), les captures `pas*.ppm`, `sortie.txt` / `erreur.txt`, et
`anomalies.txt` si la machine a crié.

`jouer/CARTE.md` et `jouer/carte.json` sont la mémoire des expéditions : le
monde ne change pas d'une graine à l'autre, et payer deux fois le même mur est
la seule chose qu'un joueur outillé n'a pas le droit de faire.

### Le banc de non-régression

```bash
python3 Ishar/master/re/jouer/banc.py
# -> banc : 0 anomalie nouvelle sur 7 classes suivies
#           134 cases, 65 murs, 2 membre(s), verdict=budget
```

Rejoue la **même** partie — graine 4660, pilotes SDL muets, objectifs écrits,
carte de départ gelée — et compare ce que la machine a crié à
`jouer/banc/reference.json` : `GEL`, `TAS SATURE`, `POINTEUR PENDU`,
`MAILLON ABERRANT`, `CHAINE ABIMEE`, `RESERVOIR A SEC`, rapport d'arrêt. Code de
retour 0 si aucune classe nouvelle, 1 sinon — utilisable en CI, comme le test
d'or du codec. `--refaire-reference` la réécrit ; c'est un geste délibéré.

Le verdict porte sur l'**ensemble des classes**, jamais sur leurs comptes : le
§0 bis relève une passe sur onze qui s'écarte au chiffre près sans cause connue,
et un banc qui crierait au loup une fois sur dix serait un banc qu'on apprend à
ignorer. Les comptes sont imprimés, pas jugés.

Le contrôle qui le rend crédible est qu'il sache échouer :

```bash
ISHAR_TAS=0 python3 Ishar/master/re/jouer/banc.py
# -> banc : 1 ANOMALIE(S) NOUVELLE(S) : + TAS SATURE   (code 1)
```

`ISHAR_TAS=0` rend l'allocateur de contextes à son avancement pur et rejoue la
panne du §AO. La partie se dégrade au passage — 37 cases au lieu de 134,
81 menaces au lieu de 11 : la chaîne d'affichage corrompue fait voir des
silhouettes partout.

## Test d'or du codec `.IO`

```bash
dotnet run --project Ishar -- --verify-io Ishar/master/Ishar \
                             --reference Ishar/master/re/out/io
# -> 98 conformes, 0 en écart, 0 en erreur, sur 98
```

Décompresse les 98 fichiers `.IO` d'origine et compare **octet à octet** avec la sortie
de référence de `master/re/unpack_io.py`. Code de retour 0 si tout est conforme, 1 sinon —
utilisable en CI. `-v` détaille chaque fichier.

C'est le garde-fou du portage : toute régression du codec est détectée immédiatement,
sans rien supposer du format.

## Exporter les images en PNG

```bash
dotnet run --project Ishar -- --export-png Ishar/master/Ishar --out Ishar/master/png
# -> 2030 PNG écrits depuis 98 ressources, 0 bloc en débord
```

Décompresse les 98 `.IO`, parcourt leur table de blocs (`IMG:39F5`) et sort **chaque
bloc graphique** en PNG indexé 8 bits : `master/png/<RESSOURCE>/b<indice>_t<type>_<l>x<h>.png`.
Le PNG est indexé parce que le jeu l'est — l'`IDAT` garde l'octet exact du blitter,
le `PLTE` la palette du script, et l'indice 0 passe en `tRNS` quand le format le veut
transparent. `index.json` récapitule chaque bloc : type, dimensions, base de palette, opacité.

| type | format | compte |
|---|---|---|
| `0x10` / `0x12` | 4 bits, base `[bloc+6]`, transparent / opaque | 1 298 / 28 |
| `0x00` / `0x02` | 4 bits, base 0, en-tête de 6 octets | 205 / 11 |
| `0x14` / `0x16` | 8 bits, transparent / opaque | 52 / 8 |
| `0x01` | rectangle plein de la couleur `[bloc+1]` | 109 |

Soit **1 711 blocs**, plus 319 doubles pour les ressources à plusieurs palettes
(un jeu par palette, dans `pal<NN>/` : PRESEN en a six, GEREN dix-neuf). Les blocs
`0xFF` ne portent pas de pixels — ce sont des piles de couches (§S.6) — et treize
ressources n'ont aucun bloc : ce sont les banques de sons et les tables
(`IBOISHAR`, `SAMB`, `PARAM`, `MONSTRE`…).

Le format est contrôlé au passage, comme le codec l'est par son test d'or : la taille
implicite de chaque bloc doit tenir dans l'écart jusqu'au bloc suivant. L'export rend
la couverture, pas seulement les fautes :

```
format : 3117 entrées déclarées, 3117 résolues ; 1771 blocs mesurables,
         1746 à l'octet près, 25 suivis de remplissage, 0 en débord
```

**1 746 blocs sur 1 771 tombent à l'octet près** — c'est ce qui établit le pas
`(l + 1) / 2` des formats 4 bits sur les largeurs impaires, que le §R laissait ambigu,
et l'en-tête de 6 octets des types `0x00`/`0x02` et `0x01`. Aucune entrée déclarée
n'est perdue et aucun bloc ne mord sur son voisin.

### La palette, seule part incertaine

La couleur ne se juge pas par fichier mais **par indice**. Une palette de seize
couleurs à `0x40` ne couvre que `0x40`–`0x4F` ; un sprite 4 bits de base `0x62` —
DARKWIZ en a — sort de cette plage même si sa ressource porte une palette. `index.json`
compte donc, pour chaque bloc, les indices qu'il pose (`IndicesUtilises`) et ceux
qu'aucune palette de sa ressource n'installe (`IndicesEmpruntes`). **1 207 blocs sur
1 711 empruntent au moins un indice** à la palette de fond : c'est la part exacte de
l'export dont la couleur vient d'un choix et non du fichier.

`--palette <fichier.IO>` désigne la ressource qui sert de fond, `FVILLE.IO` par défaut,
et `--palette <fichier.IO>#<bloc>` n'en retient **qu'une** palette — utile quand la
ressource en porte plusieurs pour plusieurs écrans (PRESEN a quatre rampes ST à
l'indice 0, seules candidates pour les sprites 4 bits de base 0 d'OBJET, OBJINT,
FRISE et PRESTI). Un numéro qui n'est pas une palette est refusé avec la liste des
numéros valides.

Le défaut n'est pas arbitraire. Les banques `0x60`–`0xD0` — personnages, portraits,
objets — sont **identiques** dans FVILLE, FCAVE, FTEMPLE, FOND, FRISE, GEREN et
GERDEP : tout ce qui s'y trouve est juste sous n'importe laquelle. Les banques
`0x00`–`0x50` changent avec le décor, et c'est là que vivent les bases de VILLE,
PLAINE, FORET et des cavernes — pour ces blocs-là, la couleur est celle du décor
choisi, pas une vérité du fichier.

Rendre chacun sous la palette que le script lui charge vraiment demande la VM, pas
la table de blocs : c'est le prolongement naturel de ce mode, pas ce qu'il fait.

## Démarrer la machine virtuelle

```bash
dotnet run --project Ishar -- --boot Ishar/master/Ishar/MAIN.IO
dotnet run --project Ishar -- --boot Ishar/master/Ishar/MAIN.IO --entry 0xBB46
```

Construit l'image mémoire (854 272 o), y décompresse la charge utile à l'offset
calculé depuis l'en-tête de 22 octets, applique les initialisations du chargeur, puis
interprète le bytecode en journalisant chaque instruction franchie.

La mémoire est **instrumentée** : toute lecture d'un octet jamais écrit est signalée
avec son adresse. C'est ainsi qu'on localise les champs renseignés par du code pas
encore porté — sans les deviner.

`--entry` impose un point d'entrée, pour les essais dirigés.

## Fichiers

| Fichier              | Rôle                                                              |
|----------------------|-------------------------------------------------------------------|
| `Program.cs`         | Point d'entrée, arguments de ligne de commande                     |
| `Game.cs`            | Fenêtre, boucle, `Update(dt)` pour la logique, `Render()` pour l'affichage |
| `Io/IoHeader.cs`     | En-tête `.IO` : taille, drapeau, variante, disposition mémoire de la VM |
| `Io/IoArchive.cs`    | Codec `.IO` — lecture de bits MSB, littéraux, correspondances       |
| `Io/IoGoldenCheck.cs`| Le test d'or ci-dessus                                             |
| `Io/TableDeBlocs.cs` | La table de blocs d'une ressource : blocs graphiques, palettes, contrôle de bornes |
| `Io/Png.cs`          | Encodeur PNG en couleurs indexées                                  |
| `Io/ExportPng.cs`    | L'export ci-dessus                                                 |
| `Io/MainImage.cs`    | Disposition mémoire de la VM, calculée depuis l'en-tête (`IMG:076CF`) |
| `Vm/VmMemory.cs`     | Mémoire plate, offsets 16 bits signés, suivi des octets non initialisés |
| `Vm/OperandMode.cs`  | Les modes du décodeur d'opérandes (`IMG:0x01F2`)                   |
| `Vm/OpcodeTable.cs`  | Les 256 opcodes — **généré**, ne pas éditer à la main               |
| `Vm/Machine.cs`      | Image, initialisations, ordonnanceur, boucle d'interprétation       |
| `Vm/Trace.cs`        | Journal d'exécution                                                |

Le dossier de rétro-ingénierie qui spécifie ces formats est dans `master/re/`
(`FINDINGS.md` et sa suite `FINDINGS-SUITE.md`). Chaque routine portée cite les
adresses `IMG:` dont elle est tirée.

La fenêtre fait 1280 × 720 au démarrage et est redimensionnable ; `Update` lit la taille courante
via `SDL.GetRenderOutputSize`, donc le rebond reste correct après un redimensionnement.

## SDL3 : d'où viennent les binaires

- `SDL3-CS` : les bindings managés (API idiomatique — `SDL.Init`, `SDL.CreateWindowAndRenderer`…).
- `SDL3-CS.Linux` / `.Windows` / `.MacOS` : les bibliothèques **natives**, livrées par NuGet.
  Rien à installer sur la machine : elles sont copiées dans
  `bin/Debug/net10.0/runtimes/<rid>/native/` et chargées automatiquement.

On peut ne garder que la ligne de son OS dans le `.csproj` pour alléger `bin/` ; les trois sont
nécessaires pour publier vers une autre plateforme (`dotnet publish -r win-x64`, etc.).

**Dépannage (Linux)** — si le chargement de `libSDL3.so` échoue (dépendances Wayland/X11 du système) :

```bash
sudo apt install libsdl3-dev     # installe SDL3 + le symlink libSDL3.so
```

puis supprimer les `PackageReference` `SDL3-CS.*` natifs du `.csproj` : le SDL3 du système prend le
relais. Attention, sans le paquet `-dev` le système n'expose que `libSDL3.so.0`, que .NET ne sait pas
résoudre — c'est justement pourquoi les natifs NuGet sont le choix par défaut.

## Aller plus loin

Images, polices, audio : ajouter le package correspondant à son OS.

```bash
dotnet add package SDL3-CS.Linux.Image     # SDL_image
dotnet add package SDL3-CS.Linux.TTF       # SDL_ttf
dotnet add package SDL3-CS.Linux.Mixer     # SDL_mixer
```

Documentation des bindings : <https://github.com/edwardgushchin/SDL3-CS> ·
documentation SDL3 : <https://wiki.libsdl.org/SDL3/>
