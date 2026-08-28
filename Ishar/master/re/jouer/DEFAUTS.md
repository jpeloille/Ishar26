# Défauts relevés en jouant

Le banc d'essai mesure ce qu'on lui demande ; jouer révèle ce qu'on n'aurait
pas pensé à demander. Une entrée par défaut : le symptôme comme un joueur le
voit, la cause si elle est connue, et où c'est tranché.

## Corrigés en cours de partie

- **Le texte des menus s'arrêtait au milieu d'un mot, et l'affichage partait
  en morceaux.** Vu le 27 août, menu disquette : « SAUVEGARDER LA PARTIE EN
  COURS » en entier, puis « REPRE » et plus rien.

  Ce n'était **pas** un défaut de texte. `op_B9` n'a pas de moteur de
  caractères : chaque glyphe est UNE ENTITÉ de plus (`PrintString`,
  `IMG:2B93`). Réservoir vide, `SpawnEntity` rend faux — et `PrintString`
  continue d'avancer son curseur sans rien poser. Sondé au canal (`textes`),
  le menu composait pourtant ses quatre lignes entières : la machine avait
  raison, l'affichage n'avait plus de quoi.

  La cause était trois crans plus haut, et la sortie d'erreur la donnait dans
  l'ordre : `TAS SATURE` (un contexte de tâche mord sur le réservoir) →
  `LISTE LIBRE` (le chaînage `+4` de dix enregistrements écrasé décroche tout
  l'aval) → `RESERVOIR A SEC`. C'était le **§AO**, qu'on croyait refermé par
  `_contextesLibres`.

  **Ce que les cinq nombres ont dit**, au tic 11 123 d'une partie de Julien :
  `582 nés, 560 rendus, 390 repris, 5 trous de 1 148 o, alloc 05DBA`. Aucune
  fuite — 22 contextes vivants, exactement le compte. La place libre valait
  **1 148 o** quand la naissance suivante en demandait **408 d'un seul
  tenant** : trois fois assez de place, et pas une case où la mettre. Ce
  n'était donc ni une fuite ni la demande, c'était **l'émiettement**.

  **Correctif : le compactage de la zone des tâches est porté** —
  `IMG:083CD`..`083DC` (la copie), `IMG:083DE` (`finent` recule),
  `IMG:08402` (les contextes survivants recalés), dans `KillTask`. C'est le
  seul mécanisme de reprise de `ss:[0BD8]`, le listing le dit sans détour, et
  une liste libre ne recolle que les trous **voisins** : seul le déplacement
  les rend voisins. `ISHAR_TAS` a trois états — `0` l'avancement pur (rejoue
  le §AO), `1` la liste libre seule (le portage d'avant), défaut le
  compactage.

  Éprouvé, et les comptes ne bougent pas d'une unité :

  | banc | avant | après |
  |---|---|---|
  | `banc.py` | — | **0 anomalie nouvelle sur 7 classes**, 134 cases, 65 murs |
  | 6 parties relancées | 3 958 enr. pris / 3 708 rendus, `alloc 05328`, 1 trou | **3 958 / 3 708**, `alloc 052A0`, **0 trou**, 146 compactages, 0 refus |
  | 200 pas de marche | 14 494 / 14 341, `alloc 051B6`, 2 trous | **14 494 / 14 341**, `alloc 0508A`, **0 trou**, 50 compactages, 0 refus |

  Le jeu fait exactement la même chose ; c'est la mémoire qui est rangée.

  **La réserve, et elle compte** : la demande vivante de la scène de Julien
  valait 22 306 o sur les 23 460 que l'en-tête laisse à la zone — **95 %**. Le
  compactage rend contiguë la place qui existait, il n'en crée pas. Cette
  scène-là passe ; une plus peuplée retrouvera le plafond, et ce sera alors
  une autre question — celle de savoir si l'original y tenait vraiment.

- **Aucune partie ne s'enregistrait.** Le menu disquette prenait les 1000 PO,
  demandait le nom, validait — et le répertoire restait vide, sans un mot.
  Cause : les deux bits de création du mode de `cfopen` (`0x200`/`0x400`,
  `IMG:01F97`) jetés par le portage. Corrigé et vérifié au pixel
  (commit `8a15965`).

## Ouverts

- **Un équipier s'appelle `UNKNOWN`, et le vote de l'équipe n'a pas de
  votants.** Vu le 28 août : le bandeau du bas donne `ARAMIR`, `KIRIELA`,
  **`UNKNOWN`**, `KYRIAN` ; la boîte du vote aligne trois `: POUR` **sans un
  nom devant**.

  Ce n'est pas un défaut d'affichage, et le canal le montre sans un pixel —
  `textes` rend, à l'enrôlement :

  ```
  ''            <- la chaîne VIDE, là où le nom devrait être
  ' : POUR'
  ```

  Une chaîne vide est imprimée à la place du nom, et le nom, lui, sort à côté
  (`BORMINH` juste avant, `ARAMIR` juste avant `EQUIPIER ADMIS`). C'est la
  signature du défaut déjà écrit plus bas pour les sauvegardes : `IMG:069B8`
  **échange deux accumulateurs de chaîne** (`ss:[0C58]`/`ss:[0C5A]`) et le
  portage n'en a qu'un, `LastString`. Ce qu'un opcode compose, son voisin
  l'imprime — la mauvaise moitié du temps.

  Reproductible à volonté : l'ouverture de `pilote.py` traverse l'enrôlement,
  et le relevé `textes` en sort tel quel. À trancher sur le binaire, avec la
  même question que pour `cfopen` : quel opcode lit lequel des deux tampons.

- **Toutes les sauvegardes tombent dans le même fichier `.SAV`.** Le nom tapé
  se voit à l'écran (`P1.SAV`) mais n'arrive pas à `cfopen`, qui reçoit la
  chaîne vide : `IMG:069B8` échange deux tampons (`ss:[0C58]`/`ss:[0C5A]`)
  que le portage ne modélise pas — il n'a qu'un `LastString`. Une partie
  écrase l'autre. (Réserve du commit `8a15965`.)

- **Le portage ignore CONTROL sur les touches de déplacement.** Les deux camps
  de l'ancienne querelle parlaient de touches DIFFÉRENTES, et aucun n'avait
  tort.

  Le manuel (`Ishar Legend of the Fortress.pdf`, p. 5, ERGONOMIE) dit que le
  pavé numérique **nu** émule les déplacements de la *souris*, et que le groupe
  se déplace par **CONTROL + 1 à 6**, « conformément aux 6 déplacements du
  panneau de commande ». La p. 6 numérote ce panneau : (5) latéral gauche,
  (6) avant, (7) latéral droit, (8) quart de tour gauche, (9) reculer,
  (10) quart de tour droit. En reportant 1→5, 2→6, … 6→10, on retrouve
  exactement la « liste qui circule » : 1/3 latéraux, 4/6 quarts de tour.

  Sondé sur le portage (`/tmp/sonde_touches.py`, trois pressions par
  candidat, verdict à la boussole et au sol qui défile) :

  | touche | chiffre nu | CONTROL + chiffre |
  |---|---|---|
  | 1 | quart de tour E→S | quart de tour E→S |
  | 2 | déplacement | déplacement |
  | 3 | quart de tour S→E | quart de tour S→E |
  | 4 | déplacement | déplacement |
  | 6 | déplacement | déplacement |
  | 8 | déplacement | — |

  **Les deux colonnes sont identiques : le modificateur ne change rien.** Le
  portage n'implémente donc ni l'émulation souris du pavé nu, ni la
  distinction CONTROL. Ce qu'il expose, c'est la seule table 8/2 avant-arrière,
  1/3 quarts de tour, 4/6 latéraux — celle que `partie.py` a relevée à la
  boussole et sur laquelle il joue.

  Reste ouvert, et c'est le binaire qui tranchera (`IMG:...`, table des touches
  du panneau) : le PC d'origine exigeait-il vraiment CONTROL ? Si oui, un
  joueur du vrai jeu qui presse « 8 » nu déplace son curseur et ne marche pas —
  écart de fidélité sans conséquence pour le pilote, qui pilote ce portage-ci,
  mais qu'il faut avoir écrit. Le manuel est une corroboration, pas l'autorité.

- **La sauvegarde en jeu coûte 1000 PO sur les 2000 de départ.** Règle du
  jeu, pas défaut du portage — mais elle interdit de sauvegarder deux fois
  avant d'avoir gagné de l'argent, ce qui pèse sur toute campagne outillée.

## Relevés de partie (comportements du jeu, pas du portage)

- **Les deux gardiens de la brèche sud tuent un duo de niveau 1.** Mesuré
  trois fois : la vie d'ARAMIR fond de 0,87 à 0 en six échanges, riposte
  comprise, épée en main et file indienne posée. Soit un mur de niveau
  voulu par le jeu (revenir plus fort), soit nos coups ne portent pas — à
  départager en lisant l'état du bouton ATTACK pendant la frappe.
- **La file indienne protège réellement l'arrière** : BORMINA finit à 0,51
  puis 0,97 dans les campagnes 2 et 3, quand la ligne la laissait à 0,05.
  Conforme au livret.
- **Les monstres patrouillent** : la même case est tantôt libre, tantôt
  sous menace (silhouette 0,57 puis rien). Un pilote qui note les monstres
  comme des murs empoisonne sa propre carte — corrigé dans `pilote.py`.

## Relevés de partie (comportements du jeu, pas du portage)

- **Les deux gardiens des abords sud tuent un duo de niveau 1.** Mesuré trois
  fois : la vie d'ARAMIR fond de 0,87 à 0 en six échanges, riposte comprise,
  épée en main et file indienne posée. Soit un mur de niveau voulu par le jeu
  (revenir plus fort), soit nos coups ne portent pas — à départager en lisant
  l'état du bouton ATTACK pendant la frappe.
- **La file indienne protège réellement l'arrière** : BORMINA finit à 0,97
  dans la campagne 3, quand la ligne la laissait à 0,05. Conforme au livret.
- **Les monstres patrouillent** : la même case est tantôt libre, tantôt sous
  menace. Un pilote qui note les monstres comme des murs empoisonne sa
  propre carte — et une « menace » immuable au troisième passage n'est pas
  une ronde mais un obstacle mal classé. Les deux règles sont dans
  `pilote.py`.

## Défauts du harnais (le pilote, pas le jeu)

Relevés en relisant les 298 vues de la campagne du 27 août, image par image.
Tous corrigés dans `pilote.py`.

- **Le combat s'arrêtait au premier coup.** La sortie de `riposter()` lisait
  `silhouette() < 0,30` — or le gardien d'Angarahn au contact ne pèse que
  **0,03** dans le ciel (rangs 49..110 seulement, sur 68 colonnes). La
  condition était donc vraie d'entrée : un tour, et on repartait marcher.
  Le journal montre le groupe encaissant 0,77 puis 0,69, 0,51, 0,41, 0,31 en
  ne rendant qu'un coup à chaque fois. La sortie se prend désormais sur deux
  tours **calmes** — ni coup reçu, ni rien qui remue devant.

- **On frappait avec une case vide.** `for i in range(self.membres())` passe
  un COMPTE pour un rang : ARAMIR tombé, c'est son médaillon éteint qu'on
  martelait pendant que BORMINA regardait. On frappe maintenant aux rangs
  réellement vivants.

- **Le groupe se lisait sur la seule barre d'ARAMIR.** La campagne 2 s'est
  déclarée à l'agonie avec BORMINA encore à 0,51. Les cinq barres sont
  relevées à chaque observation ; l'agonie, c'est quand plus personne ne
  tient debout, et un coup reçu se voit sur n'importe laquelle.

- **Un « pas » sur vingt n'avait pas eu lieu.** Le seuil portait sur la
  MOYENNE de l'écart d'image (3,0). Un vrai pas redessine le sol d'un bord à
  l'autre — 100 % des colonnes, moyenne de 3,3 en plaine rase à 49 face à un
  mur ; le gardien qui lève sa masse ne touche que 27 % des colonnes,
  toujours les mêmes (96..163), pour une moyenne de 5. Reclassement des 100
  « pas » du journal : 95 vrais, 5 le gardien — et aucun vrai pas perdu. Cinq
  suffisent : une position tenue par estime ne se rattrape pas d'un pas
  inventé.

- **Soixante enrôlements, zéro recrue : on visait l'arbre.** `personne_en_vue()`
  retenait la bande la **plus large** découpée sur le ciel — et c'est le
  feuillage du bord gauche, jamais l'errante. Mesuré sur la vue à trois pas du
  départ, graine 4660, là où `ouverture()` clique à x=128 et réussit :

  | bande | largeur | genre rendu par `horizon()` | ce que c'est |
  |---|---|---|---|
  | x=0..101 | 101 px | vegetation | l'arbre du bord |
  | x=115..146 | 31 px | creature | **BORMINA** |
  | x=107..167 | 60 px | creature | le gardien d'Angarahn |

  La règle retenue : parmi les massifs de **chair**, celui de taille humaine
  (8 à 45 px) le plus proche du centre de la vue. La végétation s'écarte par la
  couleur, le colosse par la largeur, et les deux tests sont indépendants.
  Contrôle positif, jeu lancé : 128, 131, 130 aux trois pas de l'ouverture,
  contre `None` partout auparavant.

  **Limite mesurée, pas supposée** : à sept pas l'errante ne fait plus que dix
  pixels, sa couleur se noie dans l'herbe et `horizon()` la classe
  « vegetation ». On ne recrute qu'à portée de marche.

  S'y ajoutent une seule tentative par case et un disjoncteur à trois refus —
  le livret veut que les caractères s'accordent, un groupe désuni refuse la
  recrue, et s'acharner ne l'y fera pas consentir.

- **`soigner()` n'était jamais appelé.** 298 pas, la vie du groupe de 2,00 à
  0,36, pas un pansement. Le pansement d'après-combat est posé, avec la
  mémoire qu'exige le livret : un blessé retouché ne se soigne pas deux fois,
  on retient donc le niveau auquel on l'a traité.

## Défauts de la couche IA, relevés au premier appel réel

- **Le schéma de décision était refusé par l'API.** `budget` portait
  `minimum: 5, maximum: 60` ; la sortie structurée répond
  « `For 'integer' type, properties maximum, minimum are not supported` ».
  Les bornes sont désormais **dites dans les règles et rabattues côté Python** :
  une consigne de prompt n'engage à rien, un clamp si.

- **Et le repli ne criait pas — c'est le vrai défaut.** Le gestionnaire de
  `conduire` rattrape toute exception et joue « marcher S » en notant l'erreur
  au journal. Sur un schéma invalide, donc sur un échec à **chaque** appel, la
  campagne a tourné en se repliant tour après tour : une partie qui avait
  l'air d'être pilotée et qui suivait en réalité les objectifs écrits, sous un
  costume. Rien à l'écran ne l'aurait dit ; il a fallu lire le journal.

  **Un repli qui ne crie pas est un repli qui ment.** Trois échecs d'affilée ne
  sont plus une coupure réseau, c'est la chaîne qui est cassée : `conduire`
  rompt maintenant sur `ESPRIT MUET`, sur la sortie d'erreur et au journal. Une
  réponse remet le compteur à zéro, donc une vraie coupure passagère ne coûte
  toujours rien.

  À en retenir pour tout le harnais : **vérifier la chaîne par un appel unique
  avant d'engager une campagne**. Une partie, c'est dix minutes et de vraies
  dépenses ; un appel, c'est deux secondes et il dit la même chose.

## Ce que la première campagne pilotée a livré (18 décisions, 0,31 $)

Dix-sept décisions réelles, aucun repli muet, aucune anomalie de la machine.
Le modèle a atteint le bâtiment d'Angarahn vers (7..10, 23..25) et y a cherché
la porte trois fois. **Chaque décision était juste ; ce sont les gestes qu'on
lui avait donnés qui ne l'étaient pas.**

- **LE JEU VIVAIT PENDANT QUE LE PILOTE RÉFLÉCHISSAIT — le défaut principal.**
  `IsharView.Run` faisait tourner la VM à chaque tour de boucle, que le tube
  porte un ordre ou non. Avec un modèle qui met vingt secondes à répondre, cela
  donne : **85 pas commandés, moins de dix mille tics d'ordres, et 400 000 tics
  consommés.** Deux conséquences, et la seconde est la grave :

  - le budget de `--frames` s'épuisait en pleine partie et le jeu s'arrêtait
    sous le pilote (`BrokenPipeError`, c'est ainsi qu'on l'a vu) ;
  - **le monde bougeait entre l'observation et la décision.** Les monstres
    patrouillent ; ce que le modèle avait vu n'était plus ce sur quoi son ordre
    agissait. Toute la chaîne de décision reposait sur une vue périmée de
    milliers de tics.

  Corrigé : le temps du jeu est tenu immobile tant qu'aucun ordre n'est en
  cours — file vide, aucune réponse due, aucune touche à relâcher. C'est ce
  que le canal promettait depuis le début (« le pilote et le jeu avancent au
  pas, sans course ») sans le tenir. Le chien de garde a fallu prévenir : une
  étape qui ne change pas pendant vingt secondes n'est plus un gel, c'est une
  attente normale.

- **`marcher` était le seul geste de déplacement, et il est trop grossier.**
  Il pousse jusqu'au prochain événement ou jusqu'à épuisement du budget. Le
  journal donne la mesure, décision par décision :

      16.  marcher N  b=25    (15,24) -> (14,3)    21 pas   <-- ÉCART

  La décision 16 écrit « je remonte **d'un cran** au nord pour retrouver une
  case ouverte ». Elle en a obtenu **vingt et un**, et le groupe s'est retrouvé
  à vingt-deux cases d'Angarahn qu'il venait de trouver — le village a été
  perdu pour le reste de la partie. L'intention était dans le `pourquoi` ; le
  vocabulaire ne savait pas la porter. D'où le geste **`pas`** : une à trois
  cases, et on rend la main.

- **Le marcheur choisissait la direction à la place de l'esprit.** Sur un mur,
  `explorer` tournait vers `_candidates()[0]` **puis** rendait la main : la
  décision suivante se prenait donc sur une vue déjà choisie par le réflexe.
  `_candidates()` est le meilleur choix aveugle — la case la moins foulée, à
  droite d'abord — mais il ne sait ni ce qu'il y a dans le ciel ni ce qu'un PNJ
  vient de dire. Il rend maintenant la main **sans avoir tourné**.

- **Le dialogue s'effaçait avant qu'on l'ait lu.** La branche `dialogue`
  attendait 200 tics puis observait, et ne rendait la main qu'ensuite : l'esprit
  décidait sur une vue déjà vide. Il la reçoit désormais **la boîte encore à
  l'écran**, et le geste `parler` tourne la page — sans quoi on ne lit que la
  première ligne de ce qu'un PNJ a à dire, quand c'est la dernière qui porte la
  route (longplay, plus bas).

- **Le canal ne rend chaque chaîne qu'une fois.** Sans mémoire côté joueur, la
  première page d'un échange était perdue au moment de lire la seconde. Les
  échanges sont maintenant tenus en liste et les vingt dernières lignes
  accompagnent chaque décision, avec les barres LIFE d'avant — un coup encaissé
  ne se voit pas toujours à l'écran, mais toujours sur les barres.

**Ce que la couche a fait de bien, et qu'aucun seuil ne savait faire** :
décision 7, « ce que le marcheur prend pour une menace, c'est la façade
elle-même » — `_bloc_devant` ne distingue pas un gardien d'un mur qui grandit à
l'approche, et cinq campagnes ont reculé devant des murs pour cette raison. Le
modèle a tranché sur le contexte : bandeau ANGARAHN, massif gris pierre, donc
bâtiment, donc on pousse dessus. Décision 17 a écarté « FRAGONIR » comme une
enseigne et non comme un homme à enrôler, en lisant le canal de texte.

## Les correctifs, éprouvés (partie de huit décisions)

- **Le temps du jeu est réellement tenu.** Sonde directe : on demande le tic,
  on se tait dix secondes comme un modèle qui réfléchit, on redemande.
  **1 tic brûlé** (1435 -> 1437, dont un pour la mesure). Avant, c'étaient des
  milliers par seconde.

- **`pas` fait ce qu'il dit.** Décision 2 : « je me décale **juste de deux
  crans** à l'ouest » -> (18,0) vers (16,0), **deux cases**. À comparer au
  « d'un cran au nord » de la campagne précédente, qui en avait donné
  vingt et un.

- **PREMIÈRE RECRUE DE TOUTES LES CAMPAGNES, et c'est la lecture des échanges
  qui l'a obtenue.** Décision 4 : « **Fragonir dit lui-même qu'il aimerait tant
  venir avec nous** : l'écran est calme, une créature de taille humaine est
  devant, je l'enrôle. » Le journal confirme — `enrolement, avant: 2, apres: 3`,
  fiche ouverte, et le bilan finit à **trois membres à 0,97**. La campagne du
  27 août avait tenté soixante enrôlements pour zéro recrue, en visant des
  buissons ; celle-ci en réussit un en huit décisions, parce qu'elle a lu ce
  que le personnage disait au lieu de mesurer sa largeur en pixels.

- **Le banc ne bouge pas** : 134 cases, 65 murs, 11 menaces, code 0 — les
  mêmes chiffres qu'avant tous ces changements. Le chemin scripté n'a rien
  senti du geste neuf, de la direction rendue à l'esprit, ni de l'arrêt du
  temps.

**Pas encore éprouvé** : le geste `parler`. Un seul dialogue s'est présenté et
le modèle a choisi de ne pas tourner la page. Le clic au centre de la vue est
tiré du livret, pas d'un relevé — il reste à confirmer en jouant, et c'est
exactement le genre de chose que ce fichier existe pour rappeler.

## Ce que le banc a établi (27 août, après-midi)

`banc.py` rejoue la même partie sous graine 4660, pilotes SDL muets, objectifs
écrits et **carte de départ gelée** (`banc/carte-banc.json`, que rien ne
réécrit). Il compare l'**ensemble des classes d'anomalie** présentes à
`banc/reference.json`, jamais leurs comptes — le §0 bis relève une passe sur
onze qui s'écarte au chiffre près sans cause connue, et un banc qui échouerait
là-dessus crierait au loup une fois sur dix.

- **Trois courses figées, trois relevés identiques au caractère près** —
  134 cases, 65 murs, 11 menaces, 13 murs notés, verdict `budget`, et **aucune**
  classe d'anomalie. C'est la première fois qu'une partie est reproductible de
  bout en bout. Cela **corrobore** la piste du §0 bis (les deux pilotes `dummy`
  omis expliquaient la passe divergente) sans la prouver : la ligne de base
  était déjà stable, c'est le fichier lui-même qui le dit.

- **Le banc sait échouer, et c'est ce qui le rend utile.** Contrôle positif :
  `ISHAR_TAS=0` rend l'allocateur de contextes à son avancement pur et rejoue
  la panne du §AO. Le banc sort en **code 1** sur `TAS SATURE`, et la partie se
  dégrade visiblement au passage — **37 cases au lieu de 134, 81 menaces au
  lieu de 11** : la chaîne d'affichage corrompue fait voir des silhouettes
  partout, et le marcheur recule devant du décor.

- **Un « repère » n'est pas un point de décision, et le journal l'a dit avant
  la première campagne pilotée.** `_reperes_notes` est indexé par (x, y, cap) :
  une case neuve à chaque pas, donc un toit à l'horizon en produit **un par
  pas**. Compté sur une course du banc : **40 repères pour 174 pas**, quand les
  murs n'en font que 13 et les menaces 11 — et `CARTE.md` montre le même
  chapelet, dix d'affilée de (16,5) à (16,14) cap S. Un esprit rappelé là-dessus
  brûlerait ses quarante décisions à répondre « continue » à un bâtiment qui ne
  bouge pas. Retiré de `esprit.POINTS` ; le bâtiment reste dans chaque paquet
  d'observation par `horizon()`, et le réflexe `_bat_vu` va chercher la porte
  sans qu'on le lui demande. **Le banc ne pouvait pas l'attraper** — il tourne
  avec `rendre_sur` vide ; c'est son journal, pas son verdict, qui l'a livré.

## Ce que le jeu DIT, et que nous ne lisions pas

`Machine.Texts` retenait déjà chaque chaîne composée par `op_B9` ; l'ordre
`textes` du canal de pilotage la rend maintenant au joueur. Relevé à l'ouverture
d'une partie, sans reconnaître un seul pixel de caractère :

    1 - ENGLISH · 2 - FRANCAIS · 3 - DEUTSCH · 4 - ITALIANO
    EXIT · DONNER OBJET · DONNER ARGENT · ASSASSINER · LICENCIER · ENROLER
    CROCHETER · ORIENTATION · PREMIERS SOINS · CARTE
    NIVEAU : · FORCE : · CONSTITUTION : · AGILITE : · INTELLIGENCE :
    VOLEUR · HUMAIN · VOTE DE L'EQUIPE : · EQUIPIER ADMIS

Le menu ACTION entier, la fiche d'un personnage et le verdict du vote. Deux
conséquences immédiates : un pilote n'a plus à deviner qu'un enrôlement a pris
(« EQUIPIER ADMIS » le dit), et les coordonnées de clic codées en dur dans
`enroler_en_vue` pourront un jour se déduire du libellé au lieu d'être relevées
à la règle.

- **La recrue s'appelle BORMINH, pas BORMINA.** C'est la chaîne que le jeu
  imprime lui-même sur sa fiche et dans le vote. Tous nos écrits — `pilote.py`,
  `CARTE.md`, ce fichier — la nomment BORMINA depuis la première campagne, d'où
  la confusion entre la voleuse recrutée et la ligne de la carte. Sans
  conséquence de jeu, mais c'est une lecture à corriger, et elle montre ce que
  vaut le canal : nous avions lu un nom à l'écran, le jeu en dit un autre.

## Sources extérieures : ce qu'on peut leur demander

- **Le longplay de JemyM est une capture AMIGA.** `https://youtu.be/FoHtan3TqwM`
  (« Ishar 1 01/11 West Coast Kendoria », 1042 s). Deux preuves concordantes :
  son carton de titre annonce le montage — WHDLoad v1.4 sous WinUAE 6.0.3, tous
  deux des outils Amiga ; et l'image publiée en 900×720 sort d'une source
  320×256 par un facteur uniforme de 2,8125 sur les deux axes, quand un
  320×200 PC exigerait 2,8125 × 3,60, donc des pixels non carrés.

  Conséquence, et elle est ferme : **rien de cette vidéo ne vaut pour les
  touches ni pour les pixels.** La géographie, elle, ne change pas d'une
  version à l'autre — l'itinéraire reste exploitable, comme forme (tant de pas
  au sud, puis à l'est) et non comme coordonnées.

  Bonne surprise en revanche : la disposition de l'écran Amiga est celle du PC
  — cinq ACTION/ATTACK, cinq barres LIFE, le parchemin de région en haut à
  droite, la boussole à lettre tournante, le bouton DISK. Et les PNJ y donnent
  la route à voix haute : l'un d'eux, vers 5 min, envoie le groupe au sud, en
  pays d'Angarahn, vers un village et sa taverne — ce que `campagne.py`
  cherchait déjà à l'aveugle.

## À surveiller en jouant

- **L'effacement sélectif** (`ISHAR_EFFACE`, §0 bis du plan) : en combat, des
  lutins qui laissent des traînées. Rien d'observé encore — les combats ont
  été brefs et perdus.
- **Le réservoir d'enregistrements dans les intérieurs** (500, §0 bis) :
  suivre `RÉSERVOIR À SEC` dès qu'une taverne s'ouvre.
- **Le son** (§7, région la moins portée) : la campagne joue muette
  (`SDL_AUDIODRIVER=dummy` sur les sondes) ; les sessions visibles doivent
  écouter.
