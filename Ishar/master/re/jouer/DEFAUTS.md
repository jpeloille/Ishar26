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

- **La liste des commandes du manuel ne colle pas au build** : au pavé
  numérique, 1/3 tournent et 4/6 font les pas latéraux — l'inverse de la
  liste fournie. Tranché à la boussole, trois pressions par touche
  (`partie.py`). À confronter un jour au binaire (`IMG:...`, table des
  touches du panneau) pour savoir si c'est le portage ou le manuel qui
  se trompe.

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

## À surveiller en jouant

- **L'effacement sélectif** (`ISHAR_EFFACE`, §0 bis du plan) : en combat, des
  lutins qui laissent des traînées. Rien d'observé encore — les combats ont
  été brefs et perdus.
- **Le réservoir d'enregistrements dans les intérieurs** (500, §0 bis) :
  suivre `RÉSERVOIR À SEC` dès qu'une taverne s'ouvre.
- **Le son** (§7, région la moins portée) : la campagne joue muette
  (`SDL_AUDIODRIVER=dummy` sur les sondes) ; les sessions visibles doivent
  écouter.
