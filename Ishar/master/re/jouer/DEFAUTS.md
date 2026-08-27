# Défauts relevés en jouant

Le banc d'essai mesure ce qu'on lui demande ; jouer révèle ce qu'on n'aurait
pas pensé à demander. Une entrée par défaut : le symptôme comme un joueur le
voit, la cause si elle est connue, et où c'est tranché.

## Corrigés en cours de partie

- **Aucune partie ne s'enregistrait.** Le menu disquette prenait les 1000 PO,
  demandait le nom, validait — et le répertoire restait vide, sans un mot.
  Cause : les deux bits de création du mode de `cfopen` (`0x200`/`0x400`,
  `IMG:01F97`) jetés par le portage. Corrigé et vérifié au pixel
  (commit `8a15965`).

## Ouverts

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
