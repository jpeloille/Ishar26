# Suite de FINDINGS.md — corrections et résultats nouveaux

Session du 2026-08-16. Même méthode : désassemblage statique, aucune exécution
du binaire d'origine. Outillage rétabli dans `re/.venv` (capstone 5.0.7, la
version citée par `FINDINGS.md`), les scripts du dossier tournent de nouveau.

Ce fichier **corrige** `FINDINGS.md` sur quatre points et **ajoute** trois
résultats. Il ne le remplace pas.

---

## A. L'annexe A de `FINDINGS.md` est périmée d'une révision de script

La chaîne des horodatages l'établit :

| Fichier | Horodatage |
|---|---|
| `out/ANNEXES.md` (produit par `gen_annexes.py`) | 11:29 |
| `count_operands.py` | **11:39** |
| `FINDINGS.md` | 11:59 |

`FINDINGS.md` a été rédigé à 11:59 en reprenant l'annexe produite à 11:29,
alors que le script qui la produit avait été corrigé à 11:39. Les cinq
désaccords entre l'annexe A de `FINDINGS.md` et `out/ANNEXES.md` portent
exactement sur les cinq opcodes conditionnels (`6B`, `70`, `C3`, `C4`, `C5`) :
ce sont des annotations manuelles, pas une régénération.

Ré-exécution de `count_operands.py` : **250 établis, 6 conditionnels**, contre
« 251 établis, 5 conditionnels » au §13. Sept écarts :

| op | champ | Annexe A | ré-exécution | verdict |
|---|---|---|---|---|
| `2A` | opérandes | 0 | **1** | la ré-exécution a raison |
| `B7` | opérandes | 0 | **1** | la ré-exécution a raison |
| `B9` | opérandes | 0 | **1** | la ré-exécution a raison |
| `DA` | opérandes | 0 | **1** | la ré-exécution a raison |
| `45` | opérandes | 0 | 0 ou 1 | **les deux ont tort** — voir §C |
| `45` | octets directs | 3 | 2 ou 3 | **les deux ont tort** — voir §C |
| `70` | opérandes | 0 ou 1 | 0 ou 2 | non tranché |

**Réconciliation de `2A`, `B7`, `B9`, `DA`** — chacun appelle un point d'entrée
du décodeur inconditionnellement, dès la première ou la deuxième instruction :

```
opcode 2A -> IMG:2AFC   call 0x69AB          ; puis mov ax,dx / ... / ret
opcode B7 -> IMG:2A5E   mov ss:[0BAC],1 / call 0x69B5 / call 0x2ABE / ret
opcode B9 -> IMG:2A78   mov ss:[0BAC],2 / call 0x69B5 / call 0x2ABE / ret
opcode DA -> IMG:6DAA   call 0x69B8 / ret
```

Ce ne sont pas des queues partagées : c'est un `call` direct sur l'unique
chemin. Ces quatre opcodes consomment bien **1 opérande**. La cause de l'erreur
est celle que le §14 documente lui-même (« Points d'entrée du décodeur
incomplets ») : l'ancien jeu `DECODEURS` ne contenait que `69A6`, `699E`,
`69A9`, sans `69AB`, `69B5`, `69B8`. La correction de 11:39 a ajouté les trois
manquants — mais l'annexe n'a jamais été régénérée.

**À faire** : relancer `gen_annexes.py` et remplacer l'annexe A de
`FINDINGS.md`. Ne pas coder un interpréteur C# sur la table actuelle.

---

## B. Le pilote VGA n'affiche pas 16 couleurs — le §15 mélange deux pilotes

`START.EXE` embarque plusieurs pilotes vidéo, choisis au démarrage (détection
par `INT 10h AH=1Ah`, `IMG:0FD41` et `IMG:14B29`) :

| Pilote | Sélecteur de mode | Nature |
|---|---|---|
| CGA | `IMG:01F62`, `IMG:12BE6` — `mov ah,0 / mov al,04h` | 320×200×4 |
| EGA | `IMG:0FDD5` — `mov ax,000Dh` | 320×200×16 **planaire** |
| VGA | `IMG:0F639` — `mov ah,0 / mov al,13h` | 320×200×256 **linéaire** |

Mise en place du pilote VGA, juste après l'`int 10h` :

```
f63f  mov word ss:[0B86], 0A000h    ; segment du framebuffer
f646  mov word ss:[0B84], 0000h     ;              -> A000:0000
f64d  mov ax,40h / mov es,ax
f652  mov dx, es:[63h]              ; BIOS 40:63 = port de base du CRTC
f65c  call 0F6C1                    ; installe l'IRQ du retour vertical
f65f  mov word ss:[1DD5], 0140h     ; 0x140 = 320 -> pas de ligne
```

Framebuffer linéaire, pas de ligne 320 : **un octet par pixel**.

Et la routine de palette du bloc VGA, `IMG:0F550` :

```
f552  cmp byte ss:[0C69], 1
f55a  mov dx,3DAh / in al,dx / test al,8 / jz -   ; attente du retour vertical
f562  mov cx, 100h                                ; 256 entrees
f56c  mov si, 0E43h        ; palette courante  (768 o)
f56f  mov di, 1143h        ; ombre du DAC      (0x1143-0x0E43 = 0x300 = 768)
f572  mov dx, 3C8h         ; index DAC, puis 3C9 pour R, G, B
```

**256 entrées**, 768 octets de triplets RGB 6 bits, comparaison différentielle
contre une ombre, écriture synchronisée sur le retour vertical.

Les routines sur lesquelles le §15 fonde sa conclusion « 16 couleurs » —
`IMG:0FFA1` (`cmp cx,0x10`), `IMG:05B1A` (`mov cx,0x10`), et le contrôleur
d'attributs en identité sur 16 entrées (`IMG:0FEDF`–`0FF89`) — sont toutes dans
le bloc `0FDxx`–`0FFxx`, **collé au sélecteur de mode 0Dh**. C'est le pilote
EGA. Ce que confirment les 81 sites `mov dx,3C4h` (séquenceur, masque de plans)
et 85 sites `mov dx,3CEh` (contrôleur graphique) concentrés à partir de
`0x10000` : l'accès planaire est là, pas dans le bloc VGA.

**Conséquence pour un portage ciblant le VGA** : 256 couleurs, framebuffer
linéaire, aucune gestion de plans de bits. Le §15 reste juste pour le chemin
EGA / héritage Atari ST.

---

## C. Cinq opcodes lisent une chaîne en ligne dans le bytecode

Le modèle des §11 à §14 décrit un opcode comme « 1 octet d'opcode + N octets
directs + K opérandes ». **Il n'a aucun moyen d'exprimer une chaîne terminée
par zéro lue directement par le gestionnaire.** Cinq opcodes en lisent une :

| op | gestionnaire | consomme | aboutit à |
|---|---|---|---|
| `45` | `IMG:2DBD` | u16, puis chaîne\\0 | `call 78F9` — le **chargeur `.IO`** du §7 |
| `70` | `IMG:637F` | chaîne\\0, puis u16 | `jmp 1F97` — **open()** du §7 |
| `72` | `IMG:63AB` | chaîne\\0, puis u16 | `call 20EA`, puis `call 20B5` — **close()** |
| `73` | `IMG:63BA` | chaîne\\0 | `jmp 2120` |
| `76` | `IMG:63F8` | chaîne\\0 | `call 213F` |

**Deux de ces cinq opcodes ont une garde, statiquement décidable dans les deux
cas :**

| op | garde | effet |
|---|---|---|
| `45` | `lodsw / test ax,ax / je 0x2DD9` | identifiant nul → **pas de chaîne** (`ret` est en `0x2DD8`, donc `0x2DD9` est au-delà) |
| `70` | `cmp al,0FFh / je 0x6390` | octet `0xFF` → pas de chaîne |
| `72`, `73`, `76` | aucune | `mov dx,si` puis `lodsb` : chaîne inconditionnelle |

`re/bcmodel.py` implémente la garde de `70` mais **pas encore celle de `45`** :
il lit la chaîne même sur identifiant nul. Sans conséquence sur `MAIN.IO`, où
la séquence `45 00 00` n'apparaît **aucune fois** — mais à corriger avant
d'appliquer le modèle à d'autres scripts.

### Opcode `45` — la première sémantique entièrement établie

```
02DBD  call 0x1624
02DC0  lodsw                 ; le mot XX 00 observe au §9
02DC1  test ax,ax
02DC3  je   0x2DD9
02DC5  mov  ss:[0B04], ax    ; identifiant de ressource
02DC9  mov  dx, si           ; dx pointe la chaine qui suit
02DCB  push ds
02DCC  call 0x78F9           ; <<< IMG:078F9, le chargeur .IO du §7
02DCF  pop  ds
02DD0  sub  ah,ah
02DD2  lodsb                 ; saute la chaine
02DD3  cmp  ax,0
02DD6  jne  0x2DD2
02DD8  ret
```

`IMG:078F9` commence par `cmp word ss:[0B04], 0` — précisément la variable que
`IMG:02DC5` vient d'écrire. La boucle se referme.

**`45` = `charger_ressource(u16 identifiant, "nom.IO")`.**

Cela tranche une question laissée ouverte au §14, et dans l'autre sens que ce
qu'il supposait. Le §14 écrivait du motif `45 XX 00 <nom>\0` : « ressemble
davantage à une table d'enregistrements qu'à du code ». **C'est du code** —
l'opcode `45` avec son identifiant et sa chaîne en ligne.

La ligne du §9 se relit alors directement :

```
45 60 00  "iboishar.IO"\0     ->  charger_ressource(0x60, "iboishar.IO")
45 3d 00  "boishar.IO"\0      ->  charger_ressource(0x3D, "boishar.IO")
```

---

## D. Ce que le correctif change, et ce qu'il ne change pas

`re/bcmodel.py` reprend le modèle du §14 et lui ajoute les cinq opcodes à
chaîne. **Les deux colonnes ci-dessous utilisent toutes deux la table
d'opérandes corrigée** (250 / 6) : la seule variable est la gestion des chaînes.
Le modèle d'origine du dossier — ancienne table *et* pas de chaînes — n'a pas
été rejoué.

| Mesure | §14 | table corrigée, sans chaînes | table corrigée, avec chaînes |
|---|---|---|---|
| Meilleure entrée dans `0x500..0x64C` | s'arrête avant `0x660` | `0x64A`, 2 instr, fin `0x64C` | `0x64A`, 6 instr, fin **`0x666`** |
| Plafond dans la zone de code (`<0x5400`) | 44 instructions | **44** | **44** |

La colonne du milieu reproduit **exactement** les deux mesures du §14, alors
qu'elle emploie la table corrigée. C'est un résultat en soi : **les sept écarts
d'opérandes du §A n'ont aucun effet sur ces mesures.** Ils sont réels et il faut
les corriger, mais ils ne sont pas la cause de la désynchronisation.

Donc :

- **La zone des noms de fichiers devient franchissable.** Le §14 la disait
  « infranchissable » ; c'était l'absence des opcodes à chaîne.
- **Le plafond de 44 instructions ne bouge pas d'une unité.** Le modèle
  d'opérandes n'est donc pas la cause principale de la désynchronisation.

Des deux suspects que le §14 énumérait, c'est **le premier — la disposition du
bloc de script et son point d'entrée — qui reste debout.**

### La table de 76 entrées à `MAIN.IO:0x5326`

Paires `(u16, 0x0000)`, 76 entrées, valeurs de `0x012C` à `0x1384`, **toutes
dans la zone de code**, pas dominant 74 (46 fois) et pas secondaire 42 (9 fois).
Les valeurs alternent entre deux plages, l'une autour de `0x0100`–`0x0500`,
l'autre autour de `0x1170`–`0x1390`.

Essayées comme points d'entrée (`re/bcentries.py`) : 464 instructions décodées
au total, record **39** instructions depuis `0x012C`, aucune n'atteint 44.

**Et ce record de 39 est un artefact, pas un début de succès.** Le décodage
depuis `0x012C` donne quinze `op_29` d'affilée au pas de 5 octets, puis
`op_03 / nop`, puis trois `op_29` encore. Une longue série d'un même opcode de
largeur fixe est la signature d'une **table de données décodée comme du code** —
exactement l'artefact que le §14 décrivait (« des dizaines d'offsets adjacents
s'arrêtent au même endroit : c'est une resynchronisation de décodeur »).

Ce qui **renforce** la lecture qui suit : le pas régulier de 74 octets désigne
des **enregistrements de taille fixe**, pas des points d'entrée. À rapprocher des huit mots de l'en-tête de 22
octets de `MAIN.IO` — `[60, 50, 2304, 61, 24000, 0, 500, 0]` — dont le §7 dit
que l'un est multiplié par 6 et un autre par `0x26` (38).

---

## E. Où chercher ensuite

1. **Établir où le chargeur copie la charge utile de `MAIN.IO`** et comment
   `es:[bp-0x14]` est renseigné, au lieu de déduire l'entrée de l'en-tête.
   C'est ce que le §14 recommandait déjà et ça n'a pas été fait. Point de
   départ : `IMG:076CF`, la branche « variante 0 » du chargeur.
2. **Régénérer l'annexe A** et refaire le §13 avec le script corrigé.
3. **Modéliser les chaînes en ligne** dans `bcdasm.py` (fait dans
   `re/bcmodel.py`, à reporter).
4. **Cartographie complète** (§16 item 3) : descente récursive depuis
   `IMG:25E5` plus les vecteurs d'interruption installés, inventaire des
   fonctions, graphe d'appels, métriques de couverture. C'est le préalable à
   toute estimation de charge pour un portage C#.

---

## F. Cartographie de l'image dépaquetée (§16 item 3)

`re/map.py` — descente récursive depuis tous les points d'entrée connus,
inventaire des fonctions, découverte des tables de pointeurs par point fixe,
métriques de couverture. Sortie détaillée dans `out/map.json`.

### Le mécanisme que le dossier avait manqué : l'image déborde d'un segment

`FINDINGS.md` écrit au §1 que « l'image tient dans un seul segment ». C'est vrai
de l'image **empaquetée** (43 233 o). L'image **dépaquetée** fait 88 614 o, soit
1,35 segment. Le code atteint donc sa moitié haute par des **pointeurs
lointains** :

```
IMG:008EB   lcall 0000:8CB0      -> lineaire IMG:08CB0
IMG:00DC4   lcall 0E97:0EA8      -> lineaire IMG:0F818
IMG:012D8   lcall 0E97:0020      -> lineaire IMG:0E990
```

Le segment stocké est relatif à la base de chargement — ce sont les relocations
de `IMG:A8AC` (§3) qui y ajoutent le segment réel. L'adresse linéaire dans
l'image vaut donc `seg * 16 + off`.

**Sans cette résolution, la descente plafonne à 32 % et tout le bloc
`0x08CB0`–`0x15A26` (52 598 o, 59 % de l'image) reste invisible — pilotes vidéo
compris.** Avec, elle atteint les treize ancres du dossier sauf une.

### Résultat

| Métrique | Valeur |
|---|---|
| Fonctions atteintes | **669** |
| Octets couverts | 42 353 / 88 614 (**47,8 %**) |
| Zones nulles ≥ 256 o (données non initialisées) | 11 234 o en 8 plages |
| Couverture du code candidat | 42 353 / 76 100 (**55,7 %**) |
| Sauts et appels indirects non résolus | 52 |

Vecteurs d'interruption installés : `INT 08h` (`IMG:00D54`, plus deux écritures
directes en `0000:0020`), `INT 09h` (`IMG:01072`), `INT 0Ah` (`IMG:00E3D`,
`IMG:003F0`), `INT 0Fh` (`IMG:08CA9`).

Tables de pointeurs confirmées, bornées par la base de la suivante :
`0x0024` (231 entrées), `0x01F2` (83), `0x029C` (27, **34 sites indirects** —
la plus sollicitée après celle de la VM), `0x02D8` (27), `0x0460` (12),
`0x0487` (54).

### Répartition par sous-système

Mesurée en **octets distincts atteints** — un cumul par fonction compterait
huit fois la même queue partagée et gonflerait le total de ~70 %.

| Plage | Taille | Fn | Octets couverts | % | Sous-système |
|---|---|---|---|---|---|
| `00000..00500` | 1 280 | 2 | 8 | 0 % | tables de dispatch |
| `00500..01F00` | 6 656 | 47 | 5 077 | 76 % | noyau : interruptions, minuterie, clavier |
| `01F00..02600` | 1 792 | 16 | 1 041 | 74 % | primitives DOS, amorçage |
| `02600..06900` | 17 152 | 312 | **16 536** | **96 %** | **VM — 249 gestionnaires d'opcodes** |
| `06900..07100` | 2 048 | 72 | 1 450 | 71 % | VM — décodeur d'opérandes, 59 modes |
| `07100..07E00` | 3 328 | 74 | 3 227 | **97 %** | chargeur `.IO` + codec |
| `07E00..09A00` | 7 168 | 47 | 5 291 | 74 % | mémoire, EMS (`INT 67h`), disque |
| `09A00..0BAB0` | 8 368 | 24 | 2 224 | 27 % | non identifié (bloc bas) |
| `0BAB0..0E970` | 11 968 | 0 | 0 | 0 % | données / non atteint |
| `0E970..0FA50` | 4 320 | 26 | 3 551 | **82 %** | **pilote VGA** (mode 13h, DAC, CRTC) |
| `0FA50..10120` | 1 744 | 9 | 469 | 27 % | pilote EGA (mode 0Dh) |
| `10120..12560` | 9 280 | 4 | 502 | 5 % | blitter planaire EGA |
| `12560..14910` | 9 136 | 1 | 12 | 0 % | non identifié (bloc haut) |
| `14910..15A26` | 4 374 | 35 | 2 965 | 68 % | BIOS vidéo, souris (`INT 33h`), divers |

**Lecture pour un portage** : la VM (opcodes + décodeur) pèse 18 000 octets
couverts à 96 % et 71 % — c'est de très loin le gros du travail, et c'est
cohérent avec le fait que `START.EXE` *est* l'interpréteur. Le chargeur `.IO`
est couvert à 97 %, le pilote VGA à 82 %. Le blitter planaire EGA, couvert à
5 %, est hors périmètre d'une cible VGA.

### Réserve sur le chiffre de couverture

Ce n'est pas une mesure, c'est un résultat **dépendant des heuristiques**. Au
fil des six exécutions successives il est passé par 42,6 → 31,2 → 32,6 → 74,0
→ 55,0 → 47,8 %. Chaque variation correspond à une correction qui retirait des
graines fausses ou ajoutait un mécanisme réel ; la tendance va vers le juste,
mais 47,8 % reste un chiffre réglé, pas un fait. Les garde-fous en place :
plausibilité des cibles (y compris les pointeurs lointains — 0 rejet au dernier
tour), bornage des tables sur la base suivante, rejet des plages nulles.

### Périphériques réellement pilotés

| Port | Sites | Rôle |
|---|---|---|
| `0x0040` / `0x0043` / `0x0042` | 36 / 22 / 4 | PIT — minuterie et haut-parleur |
| `0x0388` | 16 | **AdLib — registre d'adresse** |
| `0x0061` | 10 | haut-parleur — porte |
| `0x03CE` / `0x03C4` | 13 / 5 | VGA — contrôleur graphique, séquenceur (chemin EGA) |
| `0x03DA` / `0x03C0` / `0x03C2` | 12 / 10 / 4 | VGA — retour vertical, attributs, sortie diverse |
| `0x03C8` / `0x03C9` / `0x03D4` | 1 / 3 / 3 | VGA — DAC et CRTC |
| `0x0201` | 11 | port jeu (manette) |
| `0x0021` / `0x0020` | 16 / 4 | PIC — masque d'IRQ, fin d'interruption |

Interruptions appelées : `INT 21h` (170 sites), `INT 13h` (38), `INT 10h` (29),
`INT 33h` (12, souris), `INT 12h` (12), `INT 67h` (8, EMS), `INT 11h`, `INT 16h`.

**Le son est confirmé AdLib + haut-parleur**, piloté par le code et des données
internes — cohérent avec les §6 et §9 (aucun fichier de musique sur le disque).

### Ce qui reste hors d'atteinte

Cinq blocs concentrent l'essentiel des 44 % non couverts :

| Plage | Taille | Hypothèse |
|---|---|---|
| `0BAAF..0E970` | 11 969 o | en grande partie nulle (BSS) |
| `12559..14904` | 9 131 o | atteint par un mécanisme non modélisé |
| `1104D..124E5` | 5 272 o | idem — voisin du blitter planaire |
| `09A5B..0ACC9` | 4 718 o | idem |
| `10118..10A50` | 2 360 o | idem |

Les 52 sauts et appels indirects non résolus sont la piste : leurs cibles
viennent de tables dont la borne n'est pas établie, ou de pointeurs calculés.

---

## G. Le point d'entrée du bytecode — le §14 est résolu

### La disposition mémoire, lue dans `IMG:076CF`

Les huit mots de l'en-tête de 22 octets sont consommés ainsi :

| Source | Calcul | Résultat pour `MAIN.IO` |
|---|---|---|
| `IMG:076F5` | `((mot0 >> 2) + 1) << 4` — zone d'en-tête | 256 o |
| `IMG:07710` | `mot1 * 6` — **table d'objets**, rangée en `ss:[0BD2]` | 50 × 6 = 300 o |
| `IMG:0772C` | `(mot4 >> 4) + 1` — zone d'état | 1501 paragraphes |
| `IMG:07747` | `(((mot6 + 3) * 0x26) >> 4) + 1` — enregistrements | 1195 paragraphes |
| `IMG:07760` | somme des deux → `ss:[0BC6]`, `ss:[0BCA]`, `ds` | **2696 paragraphes** |
| `IMG:07785` | `(mot3 & 0xF) << 16 \| mot2` — taille totale réclamée | 854 272 o |

`IMG:0777A` met `ss:[0BC8]` à zéro, et `IMG:07801` passe ce `ds:dx` au codec :
**la charge utile est décompressée au paragraphe 2696, offset 0** — l'octet
43 136 de l'image mémoire de la VM.

### L'ordonnanceur — `IMG:02632`

```
02632  mov bx, ss:[0B02]           ; index de la tache courante
02637  mov si, ss:[0BD2]           ; <<< base de la TABLE D'OBJETS (IMG:07710)
0263C  mov bx, es:[bx+si+4]        ; index suivant
0264C  mov bp, es:[bx+si]          ; <<< bp = contexte d'execution
...
02667  lds si, es:[bp-14]          ; <<< pointeur lointain vers le bloc de script
0266B  mov bx, [si+0A]             ; deplacement relatif, champ +0x0A
0266E  test bx,bx / je ...         ; nul -> pas de gestionnaire
02672  lea si, [bx+si+0A]          ; <<< si = bloc + 0x0A + mot@(bloc+0x0A)
02680  call 26EB                   ; la boucle d'interpretation
```

Et la seconde entrée, `IMG:026B6` :

```
026B6  lds si, es:[bp-14]
026BA  mov bx, [si+6]
026C7  lea si, [bx+si+6]           ; si = bloc + 6 + mot@(bloc+6)
026D2  call 26EB
```

### Pourquoi le §14 échouait

Le §14 avait trouvé **la bonne formule** — il écrit avoir essayé
« `6 + mot@6 = 0x4DCF` » et « `10 + mot@0x0A = 0x032B` ». Elle est exacte, aux
deux champs près.

**Il l'appliquait au mauvais point de départ.** Il prenait pour base l'offset 0
de `MAIN.IO` décompressé. Le vrai point de départ est le **bloc de script**
désigné par `es:[bp-0x14]`, dont l'adresse vient du contexte `bp`, lui-même lu
dans la table d'objets à `ss:[0BD2]`. Rien de tout cela n'est à l'offset 0 :

```
ss:[0BD2]  ->  table d'objets  ->  bp = contexte  ->  es:[bp-0x14] = bloc
                                                       bloc + 6    + mot@+6
                                                       bloc + 0x0A + mot@+0x0A
```

C'est exactement ce que le §14 recommandait de faire — « établir où le chargeur
copie la charge utile et comment `es:[bp-0x14]` est renseigné, au lieu de
déduire l'entrée de l'en-tête » — et que personne n'avait fait.

### Ce qu'il reste à établir

Les points d'entrée sont **relatifs à un bloc obtenu à l'exécution**. On ne peut
donc pas les calculer statiquement sans d'abord reconstituer la table d'objets
et les contextes — ce que fait l'initialisation, pas le chargeur. **C'est un
argument de plus pour l'interpréteur : il obtient ces adresses en tournant.**

`Ishar/Io/MainImage.cs` implémente la disposition ci-dessus ; sa sortie est
vérifiée conforme aux valeurs du désassemblage.

---

## H. L'amorçage — acquis partiels et point de blocage

### Les deux routines d'initialisation

`IMG:0813C` chaîne les entrées de **6 octets** de la table d'objets à
`ss:[0BD2]` : `bx += 6` à chaque tour, `es:[si-2] = bx`. C'est une liste de
slots libres.

`IMG:0785F` chaîne les enregistrements de **`0x26` = 38 octets** — les
**contextes d'exécution**, ceux que l'ordonnanceur charge dans `bp`. Le
chaînage passe par le champ `+4` (`mov [di+4], si` en `IMG:078CD`), la tête de
liste libre est `ss:[0BEC]`, et l'initialisation écrit :

```
07880  mov word [si+0C], 0
07885  mov word [si+0E], 0
0788A  mov word [si+16], 0x13F      ; 319
0788F  mov word [si+18], 0xC7       ; 199
078B2  mov byte [si], 0FE           ; sentinelle
```

> **Correction.** J'avais lu `0x13F` / `0xC7` (319 et 199) comme un rectangle de
> découpe aux dimensions du mode 13h, et présenté cela comme une confirmation
> indépendante du §B. **C'était une sur-interprétation, et elle est contredite.**
>
> D'abord, ces deux champs ne sont écrits que sur le **premier** des quatre
> enregistrements ; les suivants reçoivent d'autres champs. Ce n'est donc pas un
> gabarit de contexte générique.
>
> Ensuite et surtout, la passe de relocalisation `IMG:07FA9` compare le champ
> `es:[si-0x10]` — soit `enregistrement + 0x16`, le même champ — à `ss:[0B04]`,
> **l'identifiant de la ressource courante**. Ce champ désigne donc la ressource
> propriétaire du contexte, pas une coordonnée.
>
> La cible 320×200 reste établie par le §B (`ss:[1DD5] = 0x140` juste après
> l'`int 10h` du mode 13h) ; simplement, ceci n'en était pas une seconde preuve.

### Champs de contexte établis

L'allocateur `IMG:03626` fait un `pop` de la liste libre et renseigne :

| Champ | Écrit par | Contenu |
|---|---|---|
| `+0` | `IMG:03657` | marqueur `0xFF` (la sentinelle porte `0xFE`) |
| `+1` | `IMG:03654` | octet copié de `ss:[0C0E]` |
| `+2` | `IMG:0364D` | identifiant d'objet, copié de `es:[bp-0x16]` |
| `+4` | `IMG:03644` | chaînage — liste libre, puis liste de tâches |
| `+6` | `IMG:0366A` | chaînage secondaire, par objet |

`IMG:03B30` est l'opération inverse : remise de l'enregistrement en tête de la
liste libre et désinsertion des deux chaînes.

### Le bloc de script, vu par ses lecteurs

`es:[bp-0x14]` est un **pointeur lointain** vers un bloc dont les champs sont :

| Champ | Lu par | Rôle |
|---|---|---|
| `+6` | `IMG:026BA` | déplacement relatif → point d'entrée n° 1 |
| `+0x0A` | `IMG:0266B` | déplacement relatif → point d'entrée n° 2 |
| `+0x0E` / `+0x10` | `IMG:07DCE`, `IMG:07E6E` | déplacement **32 bits**, converti en `segment:offset` |

### `bp` pointe la **fin** de l'enregistrement : `bp = enregistrement + 0x26`

`es:[bp-0x14]` n'a aucun site d'écriture avec `bp` comme base — recherche
exhaustive des encodages `26 89 46 EC`, `26 C7 46 EC`, `26 C4/C5 76 EC` :
**9 lectures, zéro écriture**. Le champ est écrit avec un autre registre de
base, donc à un offset **positif** depuis le début de l'enregistrement.

Une première hypothèse, `bp = enregistrement + 0x18` (tirée de
`es:[bp-0x16]` ↔ `[di+2]`), se contredisait : `es:[bp-0x18]`, écrit **en mot**
par `IMG:0363A`, serait tombé sur les octets `+0` et `+1` que l'allocateur écrit
**séparément, en octets**.

La bonne valeur est `0x26`, la taille de l'enregistrement. Cinq contraintes
indépendantes concordent :

| Champ | Établi par | Rôle |
|---|---|---|
| `+0x0C` | init `[si+0C]=0` ↔ `es:[bp-0x1A]` | — |
| `+0x0E` | init `[si+0E]=0` ↔ `es:[bp-0x18]` | tête de liste fille, écrite par `IMG:0363A` |
| `+0x12` | `IMG:034F7` `[di+12]` ↔ `es:[bp-0x14]` | **offset du bloc de script** |
| `+0x14` | `IMG:034FA` `[di+14]` ↔ `es:[bp-0x12]` | **segment du bloc** — relocalisé par `IMG:07FE4` (`sub es:[si-0x12], cx`) |
| `+0x16` | `IMG:07FCE` `cmp es:[si-0x10], bp` | identifiant de la ressource propriétaire |

La contrainte décisive est la paire `+0x12` / `+0x14` : deux mots consécutifs
écrits à la suite après une allocation de contexte, lus comme un unique
pointeur lointain par `lds si, es:[bp-0x14]`. La passe de relocalisation la
confirme de façon indépendante en corrigeant le **segment** en `es:[si-0x12]`.

### Le site d'écriture du pointeur de bloc — `IMG:034E9`

```
034E9  call 0x3626                  ; alloue un contexte -> di
034EC  cmp byte [di], 0
034F1  mov byte [di], 2
034F4  call 0x3A4A                  ; produit le pointeur lointain bx:ax
034F7  mov word [di+12], bx         ; <<< offset   = es:[bp-0x14]
034FA  mov word [di+14], ax         ; <<< segment  = es:[bp-0x12]
034FD  ... [di+1E], [di+20], [di+23], [di+24], [di+25]  ; le reste du contexte
```

Et `IMG:03A4A` **dérive le bloc du contexte courant** :

```
03A53  lds bx, es:[bp-14]          ; le bloc du contexte COURANT
03A57  add bx, [bx+0E]             ; + champ +0x0E  -> table des sous-blocs
03A5A  add bx, [bx]                ; + premier mot de la table
03A5C  add bx, dx  (x4)            ; + 4 * index    -> entrees de 4 octets
03A67  ret                         ; bx:ax = bloc du nouveau contexte
```

C'est **récursif** : un contexte engendre des contextes dont les blocs sont des
sous-blocs du sien. Le **contexte racine** est donc créé autrement, et c'est le
seul maillon qui manque encore.

### Contrôle négatif sur la racine

Si le bloc racine était à l'offset 0 de `MAIN.IO` décompressé, ses champs
donneraient les deux entrées. On les mesure :

```
mot@6    = 0x4DC9  ->  entree 1 = 6  + mot@6     = 0x4DCF
mot@0x0A = 0x0321  ->  entree 2 = 10 + mot@0x0A  = 0x032B
mot@0x0E = 0x4EAE  ->  table des sous-blocs      = 0x4EAE
```

Décodage avec le **modèle corrigé** (opcodes à chaîne compris) : **6
instructions** depuis `0x4DCF`, **1** depuis `0x032B`. Le résultat négatif du
§14 tient donc, et les opcodes à chaîne n'y changent rien.

**Le bloc racine n'est pas à l'offset 0 de la charge utile.** Une piste : les
deux valeurs `0x4DCF` et `0x4EAE` sont voisines, ce qui suggère une zone
structurée vers `0x4D00`–`0x4F00` — à examiner.

### Le contexte racine : c'est l'objet 0, et le prologue y saute directement

`IMG:025E5`, le prologue du programme, en entier pour ce qui nous occupe :

```
025E5  mov ss, 0C0Bh / mov sp, 800h
025F6  mov ss:[0B6A], sp            ; sauvegarde du SP d'entree (§5)
025FC  call 072D                    ; initialisation
025FF  lcall 0, 8DBE                ; initialisation (appel lointain)
02604  call 7641                    ; <<< charge MAIN.IO
02607  mov ss:[0C58], 802h          ; tampons de chaines du decodeur d'operandes
0260E  mov ss:[0C5A], 902h
02615  mov ss:[0C5C], 0A02h
0261C  mov ss:[0C80], 1E7Eh
02623  sub bx, bx                   ; <<< index de tache = 0
02625  mov ss:[0B02], bx
0262A  mov si, ss:[0BD2]            ; base de la table d'objets
0262F  jmp 264C                     ; <<< entre dans l'ordonnanceur
0264C  mov bp, es:[bx+si]           ; bp = contexte de l'OBJET 0
```

Et `IMG:07641`, le chargement du script principal :

```
07641  mov word ss:[0B04], 0        ; identifiant de ressource = 0
07648  mov word ss:[0B02], 0        ; index de tache = 0
0764F  push ds / mov ds, cs
07654  mov dx, 7857h                ; -> la chaine « MAIN.IO » dans CS
07657  call 78F9                    ; le chargeur
```

`IMG:07857` contient bien la chaîne `MAIN.IO` — l'un des deux seuls noms de
fichiers cités dans tout `START.EXE` (§6).

**Le contexte racine est donc l'entrée 0 de la table d'objets**, créée pendant
le chargement de `MAIN.IO` avec l'identifiant de ressource 0. Le prologue ne
fait que mettre l'index à zéro et sauter dans l'ordonnanceur.

### La création d'objet — `IMG:08228` et `IMG:08269`

Six sites seulement écrivent dans la table d'objets. Deux forment la création :

```
08228  si = ss:[0BD2]              ; table d'objets
0822D  bp = ss:[0B02]              ; index de tache courant
08236  bx = ss:[0BDE]              ; tete de la liste libre d'objets
0823B  es:[bp+si+4] = bx           ; insere dans la chaine
08243  ss:[0BDE] = ax              ; pop de la liste libre
0824B  inc ss:[0BDC]               ; compteur d'objets
08254  cmp ax, ss:[0BDA]           ; <<< contre mot1 = 50, le nombre d'objets
0825D  ss:[0B06] = bx              ; index du nouvel objet

08269  bx = ss:[0BD2]
0826E  ax = ss:[0BD8]              ; pointeur d'allocation (fin de table, IMG:07727)
08272  si = dx                     ; descripteur
08274  ax += [si+12]               ; <<< allocation par avancement
0827B  ax += [si+16]
0827E  ax += 34h
08281  di = ss:[0B06]
08286  es:[bx+di] = ax             ; <<< POINTEUR DE CONTEXTE inscrit dans la table
0828D  bx = [si+14] ; ax += bx
08292  ss:[0BD8] = ax              ; avance le pointeur d'allocation
```

Le compteur est borné par `ss:[0BDA]`, c'est-à-dire **le mot 1 de l'en-tête**
(50) — la même valeur qui dimensionne la table d'objets au §G. La boucle est
cohérente de bout en bout.

### Une tension qu'il faut signaler, pas masquer

**Le `bp` de l'ordonnanceur vient de `IMG:08286` : c'est un offset produit par
allocation par avancement, pas un enregistrement de 38 octets.**

Or l'identification `bp = enregistrement + 0x26` ci-dessus reposait sur
`IMG:034F7` / `IMG:034FA`, qui écrivent `[di+0x12]` et `[di+0x14]` sur un
enregistrement obtenu de `IMG:03626` — l'allocateur de la liste `ss:[0BEC]`,
celle des enregistrements de 38 octets.

**Ce sont donc peut-être deux structures différentes.** La correspondance
sémantique reste forte — `IMG:03A4A` produit un pointeur de bloc de script,
`[di+0x12]`/`[di+0x14]` le rangent, `lds si, es:[bp-0x14]` le relit — et la
passe de relocalisation `IMG:07FE4` corrige bien un segment en `es:[si-0x12]`
sur des contextes lus *dans la table d'objets*. Mais l'égalité structurelle
`bp = di + 0x26` n'est pas démontrée si `di` et `bp` ne désignent pas la même
sorte de bloc.

Le terme `+ 0x34` de `IMG:0827E` suggère plutôt un en-tête de 0x34 octets
devant les données de l'objet, ce qui donnerait `bp = bloc + 0x34` et
`es:[bp-0x14] = bloc + 0x20`.

**Deux lectures possibles, aucune tranchée par lecture statique à ce stade.**
C'est exactement le genre d'ambiguïté qu'une exécution instrumentée lève en une
fois : il suffit d'observer l'adresse effective du premier
`lds si, es:[bp-0x14]`.

### Contrôle négatif sur la racine (inchangé)

Voir plus haut : décodées avec le modèle corrigé, les deux entrées calculées
depuis l'offset 0 de `MAIN.IO` donnent 6 et 1 instructions. **Le bloc racine
n'est pas à l'offset 0 de la charge utile**, et c'est cohérent avec le fait
qu'il est désigné par un pointeur inscrit à l'exécution.

---

## I. Le plafond de 44 instructions était en grande partie un artefact

### Le diagnostic qui manquait — `re/bcdiag.py`

Personne n'avait mesuré **pourquoi** le décodage s'arrête. Sur les 10 752
points d'entrée pairs de la zone de code (`< 0x5400`) :

| Cause de l'arrêt | Nombre | Part |
|---|---|---|
| octet de mode invalide — **vraie désynchronisation** | 5 516 | 51,3 % |
| opcode « conditionnel » — **le modèle refuse de décoder** | 5 236 | **48,7 %** |

Près de la moitié des arrêts ne sont pas des désynchronisations : ce sont des
abandons. `bcdasm.py` lève `Desync` dès qu'un opcode a un nombre d'opérandes ou
d'octets directs ambigu (`0 ou 2`, `0 ou 3`, `4 ou 5`…), ce qui concerne des
dizaines d'opcodes de l'annexe A. **Le plafond de 44 mesurait donc surtout la
fréquence de ces opcodes, pas la justesse du décodage.**

### Ce que donne le fait de choisir une branche — `re/bcpolitique.py`

En remplaçant le refus par un choix systématique — toujours le minimum, ou
toujours le maximum :

| Politique | Record | Depuis | Total sur tous les points d'entrée |
|---|---|---|---|
| refuser les ambigus (modèle du dossier) | **44** | `0x52F9` | — |
| toujours le **maximum** | 130 | `0x12BE` | 148 511 |
| toujours le **minimum** | **147** | `0x1254` | **182 593** |

**Trois fois mieux, et dans la zone de code.** Le record du modèle refusant les
ambigus était à `0x52F9`, c'est-à-dire à la frontière des données — un artefact
de resynchronisation. Le nouveau record est à `0x1254`, en plein dans le code.

Le minimum bat le maximum, ce qui suggère que les chemins « longs » du
comptage sont des sur-approximations : le parcours de flot de
`count_operands.py` traverse des queues partagées entre gestionnaires et
attribue à un opcode des lectures qui n'en relèvent pas — c'est le second
suspect que le §14 nommait lui-même.

### Ce que ça ne règle pas

147 instructions, ce n'est pas un script qui se décode en entier. Le modèle
reste incomplet. Mais la nature du problème a changé : **ce n'est plus « le
point d'entrée est faux » ni « le modèle d'opérandes est faux », c'est « les
comptes d'octets directs des opcodes ambigus doivent être tranchés un par
un »** — un travail fini, opcode par opcode, sur quelques dizaines de cas
identifiés.

### Contrôle négatif conservé — `re/bcblocs.py`

Balayage de toutes les bases de bloc possibles de la charge utile, en évaluant
les deux entrées `+6` et `+0x0A` : les meilleurs scores sont des offsets
consécutifs (`0x55EE`, `0x55F0`, `0x55F2`…) dont les compteurs décroissent de
deux en deux, et tous au-dessus de `0x5400`. C'est un même flux relu deux
octets plus loin — resynchronisation dans les données, pas une structure de
blocs. **Aucune base de bloc plausible n'est détectable ainsi.**

---

## J. Le bug de comptage : `add si, imm` n'était pas compté

### Classement des opcodes bloquants — `re/bcclassement.py`

Sur les 5 236 abandons de la zone de code, **un seul opcode en cause 58 %** :

| op | abandons | part | cumul | gestionnaire | octets directs |
|---|---|---|---|---|---|
| `14` | 3 046 | **58,2 %** | 58,2 % | `IMG:289C` | `0 ou 3` |
| `78` | 318 | 6,1 % | 64,2 % | `IMG:643C` | `4 ou 6 ou 8 ou 10` |
| `2E` | 317 | 6,1 % | 70,3 % | `IMG:5738` | `1 ou 2` |
| `77` | 260 | 5,0 % | 75,3 % | `IMG:6408` | `4 ou 6 ou 8` |
| `49` | 254 | 4,9 % | 80,1 % | `IMG:336F` | `0 ou 2 ou 3` |
| `2F` | 168 | 3,2 % | 83,3 % | `IMG:5768` | `1 ou 2` |

### La lecture d'`IMG:289C` règle la question

```
opcode 12 -> IMG:2885   test dx,dx / jne 288E / lodsb / cwde / add si,ax / ret
opcode 13 -> IMG:2890   test dx,dx / jne 2898 / lodsw /        add si,ax / ret
opcode 14 -> IMG:289C   test dx,dx / jne 28A5 / lodsw / inc si / add si,ax / ret
```

Ce sont des **branchements conditionnels** : `dx` porte le dernier opérande
évalué, `add si,ax` est le saut. Et les cibles du `jne`, c'est-à-dire le chemin
« branchement non pris » :

```
IMG:0288E   inc si    / ret        ; saute 1 octet
IMG:02898   add si, 2 / ret        ; saute 2 octets
IMG:028A5   add si, 3 / ret        ; saute 3 octets
```

**Les deux chemins consomment le même nombre d'octets.** Ces opcodes ne sont pas
ambigus : leur déplacement est de largeur fixe, 1, 2 ou 3 octets.

`count_operands.py` compte `lodsb` (+1), `lodsw` (+2) et `inc si` (+1) — **mais
pas `add si, imm`**. Le chemin non pris était donc crédité de 0 octet, d'où une
fausse ambiguïté `0 ou 2` / `0 ou 3`.

### Correctif et résultat — `re/count_operands2.py`

Une ligne : compter `add si, imm` comme une consommation du flux, en excluant
`add si, ax` qui est le saut lui-même.

| | avant | après |
|---|---|---|
| opcodes à octets directs ambigus | 30 | **26** |
| résolus | — | `13`, `14`, `16`, `17`, `19`, `1A`, `1C`, `1D` |

Quatre familles de triplets, sur le modèle des opcodes `05`/`06`/`07` : trois
largeurs de déplacement pour un même branchement.

**Plafond de décodage dans la zone de code :**

| Modèle | Record | Depuis |
|---|---|---|
| dossier d'origine | 44 | `0x52F9` (frontière des données) |
| « toujours le minimum », table d'origine | 147 | `0x1254` |
| **table corrigée, aucun ambigu forcé** | **128** | **`0x12C6`** |

128 est inférieur à 147 en valeur, mais les deux nombres ne sont pas de même
nature : 147 s'obtenait en **devinant** une branche pour chaque opcode ambigu,
128 s'obtient sans rien deviner — chaque opcode employé est établi. Et
**30 points d'entrée dépassent maintenant 100 instructions**, tous dans la zone
de code.

### La méthode est validée, le travail est fini et borné

26 opcodes restent ambigus. Chacun se règle comme le `14` : on lit son
gestionnaire, on identifie le chemin non compté, on corrige le compteur. Le
classement par fréquence donne l'ordre — `78`, `2E`, `77`, `49`, `2F` couvrent
25 % de plus à eux cinq.

Ce n'est plus une impasse mais une liste de courses.

### Suite de la liste : `2E` et `2F` sont des tables de branchement alignées

```
opcode 2E -> IMG:5738
  05739  call 69A6            ; 1 operande -> dx
  0573C  lodsb / sub ah,ah / inc ax / mov cx,ax   ; cx = octet + 1 entrees
  05742  test si,1 / je / inc si                  ; <<< ALIGNEMENT sur mot pair
  05749  cmp dx,[si] / ... / add si,4 / loop      ; entrees de 4 octets
```

**Ce n'est pas une ambiguïté d'exécution : c'est un alignement**, et le
désassembleur connaît la parité de sa propre position. L'opcode `2E` consomme
donc `1 opérande + 1 octet + (0 ou 1 de bourrage) + 4 × (octet + 1)`.
`2F` (`IMG:5768`) suit le même schéma avec une table indexée.

**Nouvelle catégorie à porter dans le modèle : les opcodes dont la longueur
dépend de l'alignement de la position courante.** `bcdasm.py` n'en a aucune
notion.

Implémenté pour `2E` : le total passe de 105 459 à 106 162 instructions
décodées, mais **le record reste à 128**. Le goulot est ailleurs.

### Ce qui arrête réellement les longues exécutions

Diagnostic sur toutes les exécutions atteignant 50 instructions
(`re/bcstop.py`) :

| Opcode | Cause | Occurrences |
|---|---|---|
| `2A` | **octet de mode invalide** | 83 |
| `59` | **octet de mode invalide** | 81 |
| `54` | **octet de mode invalide** | 61 |
| `3E` | **octet de mode invalide** | 52 |
| `AC` | **octet de mode invalide** | 23 |
| `78` | conditionnel | 17 |
| `2B` | conditionnel | 9 |

**Le problème a encore changé de nature.** Les opcodes ambigus ne pèsent plus
que 27 arrêts sur ~330 : la correction du §J les a largement neutralisés. Ce
qui bloque maintenant, ce sont des **octets de mode hors table**.

Exemple, l'arrêt de la meilleure exécution, à `0x13D2` :

```
octets : 00 06 58 42 1e 00 | 00 06 59 42 94 12 00 08 68 42
                                    ^^ op 59  ^^ mode 42 (« et »)
                                                 ^^ mode 94 -> INVALIDE
```

Le mode `0x42` est un opérateur binaire qui récurse ; le mode suivant vaut
`0x94`, au-delà du `0x74` que le §12 donne comme borne de la table.

Deux hypothèses, non tranchées :

1. **La borne `0x74` est fausse.** Le §12 la déduit de « la base de la table
   suivante » (`0x0268`). Si cette base n'est pas celle du dossier, la table des
   modes s'étend plus loin. `0x01F2 + 0x94 = 0x0286`, qui tombe dans la table
   `0x0284` du §11 — donc soit les tables se chevauchent, soit l'une des deux
   bases est mal établie.
2. **L'arité des opérateurs binaires est fausse.** Si le mode `0x42` ne récurse
   pas là où on le croit, l'octet `0x94` n'est pas un mode mais autre chose.

C'est la question suivante, et elle est bien posée : **où s'arrête réellement la
table des modes ?**

## K. La table des modes fait ~137 entrées, pas 59

La borne `0x74` du §12 est **fausse**. Elle était déduite de « la base de la
table suivante », supposée être `0x0268`. Or `0x0268` n'est pas la base d'une
autre table : c'est la **suite de la table des modes**.

Lecture directe de `IMG:0x01F2` au-delà de `0x74` :

| mode | offset | gestionnaire |
|---|---|---|
| `76` | `0x0268` | `IMG:6DF4` |
| `78` | `0x026A` | `IMG:6DF8` |
| `82` | `0x0274` | `IMG:6E83` |
| `92` | `0x0284` | `IMG:70EA` |
| `94` | `0x0286` | `IMG:70F9` |
| … | … | … |
| `120` | `0x0432` | `IMG:7156` |

**Tous les gestionnaires sont dans la plage `0x6DXX`–`0x76XX`**, contiguë à
celle des modes déjà connus (`0x69C7`–`0x6DE2`, `0x7140`–`0x7156`). La table
porte du contenu de `0x00` à `0x120`, puis **que des zéros de `0x122` à
`0x1A6`** — la vraie fin. Les entrées non nulles reprenant à `0x1A8` pointent
ailleurs (`IMG:410F`, `IMG:5452`, `IMG:FE50`) : autre chose, pas des modes.

**Conséquence pour le §11** : les « neuf autres tables byte-indexées » citées
aux bases `0x0268`, `0x0274`, `0x0284`, `0x0294`, `0x029C`, `0x02A4` tombent
toutes **à l'intérieur** de la table des modes. Ce ne sont pas des tables
distinctes ; ce sont des déplacements de sauts indirects qui pointent dans la
même table à des décalages différents.

### Effet mesuré — `re/bcmodes.py`

Les nouveaux modes `0x76`–`0x120` sont classés mécaniquement (comptage des
`lodsb`/`lodsw`/`inc si` et des appels au décodeur sur le chemin principal),
la table validée `0x00`–`0x74` du §12 étant conservée telle quelle :

| Modèle | Record | Total décodé |
|---|---|---|
| dossier d'origine | 44 | — |
| table d'opcodes corrigée (§J) | 128 | 105 459 |
| **+ table des modes étendue** | **129** | **113 107** (+7 %) |

Le blocage sur le mode `0x94` disparaît et le volume total progresse de 7 %,
**mais le plafond ne bouge quasiment pas**. La meilleure exécution s'arrête
maintenant pour une autre raison.

Deux réserves honnêtes :

- Le classement mécanique des nouveaux modes ne suit qu'un chemin par
  gestionnaire. Reclasser les 80 nouveaux modes à la main donnerait sans doute
  mieux — la première tentative, qui recalculait *aussi* les modes `0x00`–`0x74`
  mécaniquement, faisait **régresser** le record de 128 à 100, preuve que
  l'heuristique se trompe sur certains.
- Le plafond de ~129 tient donc à une troisième cause, encore non identifiée.

### Bilan de la campagne sur le §14

| Étape | Record | Ce qui a été corrigé |
|---|---|---|
| dossier | 44 | — |
| §C | 44 | 5 opcodes à chaîne en ligne (débloque la zone des noms de fichiers) |
| §J | 128 | `add si, imm` non compté → 8 opcodes faussement ambigus |
| §K | 129 | table des modes bornée à `0x74` au lieu de `0x120` |

Trois erreurs réelles trouvées et corrigées dans le dossier, chacune vérifiée
sur le binaire. Le décodage a triplé. **Il ne se synchronise toujours pas sur
l'ensemble d'un script**, et la cause suivante reste à trouver.

---

## L. Le point d'entrée réel : le champ `+2` du descripteur — le §14 est clos

### La création de l'objet racine, lue en entier

La fin du chemin « variante 0 » (`IMG:0783C`) met `ss:[0B06] = 0` — l'index du
nouvel objet — puis appelle `IMG:08268` avec `ds:dx` pointant la charge utile
décompressée et `si = dx` : **le descripteur de l'objet racine est à l'offset 0
de la charge utile.**

`IMG:08268` fait tout :

```
0826E  ax = ss:[0BD8]               ; allocateur (fin de la table d'objets)
08274  ax += [si+0x12]              ; -> ss:[0B0C], base de la pile VM
0827B  ax += [si+0x16] ; ax += 34h  ; -> bp
08286  es:[table + 0] = ax          ; l'entree 0 recoit le contexte
0828D  ss:[0BD8] += [si+0x14]       ; l'allocateur avance
082AE  met a zero [bp .. bp+[si+0x14])
082C5  bp-0x0A = bp-0x1C = bp-0x1E = base_pile - bp    ; SP de la VM (negatif)
082D7  bp-8 = dx + 2 + [si+2]  ;  bp-6 = ds            ; <<< PC INITIAL
082E3  bp-0x10 = [si]                                  ; identifiant
082E7  bp-0x14 = 0     ;  bp-0x12 = ds                 ; bloc de script = offset 0
082FA  bp-2 = 1 ; bp-1 = 1 ; bp-4 = 0xFF ; bp-0x24 = 2 ; ...
```

Puis la première passe de l'ordonnanceur : `bp-0x24 = 2` (positif) saute le bloc
du gestionnaire ; `bp-4 = 0xFF` passe à 1 ; `bp-1` tombe à 0 ; et l'exécution
entre par **`IMG:026A6 : lds si, es:[bp-8]`** — le fil principal.

### Pourquoi le §14 ne pouvait pas le trouver

Le premier bytecode exécuté est à **`charge + 2 + mot@2`**. Pour `MAIN.IO`,
`mot@2 = 0x16`, donc **l'offset `0x18`**.

Le §14 avait testé `6 + mot@6` (= `0x4DCF`) et `10 + mot@0x0A` (= `0x32B`) — les
champs des **gestionnaires secondaires** de l'ordonnanceur (`IMG:0266B`,
`IMG:026BA`), qui ne sont pris qu'aux passes suivantes, sous condition. Personne
n'avait essayé le champ `+2`, parce que son lecteur (`IMG:082D7`) est dans la
création d'objet, pas dans l'ordonnanceur.

Le bloc de script du contexte racine est bien `ds:0000` — l'offset 0 de la
charge utile. Le contrôle négatif du §H reste donc exact au sens strict (les
entrées `+6`/`+0x0A` calculées depuis l'offset 0 décodent mal — probablement
parce qu'elles ne sont atteintes qu'avec un état de VM constitué), mais la
conclusion « le bloc racine n'est pas à l'offset 0 » était **fausse** : il y est,
c'est l'entrée testée qui n'était pas la bonne.

### Vérification par l'exécution — la VM C#

`Machine.CreateRootObject()` porte `IMG:08268` champ par champ ;
`Machine.EnterMain()` porte `IMG:026A6`. Résultat :

```
objet racine : contexte 002A0, pile 0024C, zone de 4272 o, PC initial charge+0018
fil principal : PC = 0A898
77 instruction(s) franchie(s)
ARRET en 0A9A0 : opcode 78 a consommation non tranchee (IMG:643C)
```

La trace a l'allure d'un vrai programme : préambule (`op_46`, `op_7F`,
`op_C7`), tables de définition (`op_29` × dizaines, 5 octets chacun),
branchements (`op_14`, `op_15`, `op_17`, `op_1A`).

### L'ordre de consommation : 38 opcodes lisent l'opérande d'abord

Premier arrêt rencontré sur ce chemin : l'opcode `5A`, dont le gestionnaire
appelle le décodeur **avant** de lire ses octets directs (`call 69A6` en
`IMG:05359`, `lodsw` en `IMG:05369`). La table des comptes ne dit pas l'ordre.

`re/gen_shapes.py` extrait la **séquence ordonnée** de consommation de chaque
gestionnaire : 227 opcodes à chemins concordants, 43 mêlant opérandes et octets
directs, dont **38 en ordre « opérande d'abord »** :

```
1E 20 21 2E 2F 48 49 53 54 55 56 59 5A 5B 5C 5D 5E 5F 6C 8E 8F 93
9D 9E A3 A4 A5 A6 A7 A8 A9 AA AB BE CA CB CC E2
```

`Vm/OpcodeTable.cs` est régénéré avec ces séquences (`out/opcode_shapes.json`).

### Où est la limite maintenant

L'arrêt sur l'opcode `78` (`IMG:643C`) n'est plus un défaut de modèle : son
gestionnaire lit un mot, le teste, et **en lit un de plus si le premier est
nul** — puis appelle `read()` (`IMG:06422` pour son voisin `77`). Sa
consommation dépend d'une **valeur du flux**, indécidable en franchissement pur,
triviale en exécution.

Même chose pour les branchements `12`/`13`/`14` : le franchisseur suit toujours
le chemin « non pris » ; la vraie exécution suit `dx`. **La prochaine étape est
donc l'évaluateur d'opérandes avec les valeurs réelles** (les 59 modes du §12
sont entièrement spécifiés pour ça) et la sémantique des branchements — le
franchissement devient exécution.

---

## M. L'exécution réelle — sémantique du contrôle de flot et des opérateurs

### La VM C# exécute — premier fait acquis : le script *rend la main*

Avec l'évaluateur réel et les branchements, le premier passage du script racine
fait **27 instructions puis `op_3F` — fin de tâche** (`IMG:57B0` :
`es:[bp-4] = 0`, puis `jmp 2D94` si `ss:[0C19] != 0`). Les 77 « instructions »
du franchissement pur déroulaient *au-delà* du yield, dans des données. La VM
d'Ishar est coopérative : chaque tâche s'exécute jusqu'à son `op_3F`, à chaque
tic de l'ordonnanceur.

### Sémantique établie par lecture des gestionnaires

**Appels, sauts, retour :**

| op | gestionnaire | sémantique |
|---|---|---|
| `05`/`06`/`07` | `IMG:26FE`/`2711`/`2723` | appel : empile `si` sur la pile VM (`es:[bp-0x0A]`), `si += dép` (8 signé / 16 / 16, +1 octet) |
| `08`/`09`/`0A` | `IMG:2736`/`273B`/`273F` | saut inconditionnel, mêmes largeurs |
| `0B`–`10` | `IMG:2802`–`2807` | `ret` nus — non-opérations |
| `11` | `IMG:2808` | **retour** : dépile `si` ; si `ss:[0C19]==0` et pile remontée au niveau d'entrée → sortie de tâche (`jmp 2D94`) |
| `12`/`13`/`14` | `IMG:2885`/`2890`/`289C` | branche **si dx == 0** |
| `15`/`16`/`17` | `IMG:28A9`/`28B4`/`28C0` | branche **si dx != 0** |
| `18`/`19`/`1A` | `IMG:28CD`/`28D8`/`28E4` | branche **si dx == cx** |
| `1B`/`1C`/`1D` | `IMG:28F1`/`28FC`/`2908` | branche **si dx != cx** |
| `3F` | `IMG:57B0` | **fin de tâche** (yield coopératif) |

**Les opérateurs « binaires » combinent avec la valeur précédente de `dx`.**
`IMG:69A9` fait `mov cx, dx` *avant* de décoder : `x == 5` s'encode « feuille x »
puis « `4A`, feuille 5 ». `dx` et `cx` sont des registres persistants de la VM —
c'est ce que la réserve honnête du §12 pressentait.

| mode | sémantique (16 bits signés) | mode | sémantique |
|---|---|---|---|
| `42` | et | `52` | `<` → 0xFFFF/0 |
| `44` | ou | `54` | `>` |
| `46` | ouex | `56` | addition |
| `48` | non-ouex | `58` | soustraction (`cx − dx`) |
| `4A` | égal → 0xFFFF/0 | `5A` | **modulo** (`idiv`, diviseur nul → 1) |
| `4C` | différent | `5C` | **division** |
| `4E` | `≤` | `5E` | **multiplication** |
| `50` | `≥` | | |

**Cinquième erreur du dossier : le mode `68` n'est pas un binaire à deux
récursions** (annexe B). `IMG:6DA2` est `not dx / ret` — un unaire.

**Unaires :** `60` neg, `62` abs, `66` signe (−1/0/1), `68` non, `6C` identité ;
`64` = générateur congruentiel — **graine = graine × 0x7AB7 + 0xF881**
(`IMG:6D89`), résultat = mot haut de graine × valeur = tirage dans [0, valeur).
`40` **empile `dx` sur la pile d'indices** (`ss:[bx]`, `IMG:7140`) ; `36` dépile
dans `cx`. C'est ainsi que les variables indexées (`0C`/`0E`/`10`) reçoivent
leurs dimensions supplémentaires — le premier indice étant `dx` lui-même
(`IMG:6C3A : add ax, dx`).

### Sixième erreur : les `rep movsb` ne sont pas comptés

`gen_shapes.py` ne comptait ni `movsb` ni `movsw`. Or `op_46` (`IMG:2DED`)
copie **32 octets** du bytecode (`mov cx, 0x20 / rep movsb`) — son vrai gabarit
est `d35`, pas `d3`. Corrigé (suivi du dernier `mov cx, imm`), trois opcodes à
grosse charge apparaissent :

| op | forme | lecture |
|---|---|---|
| `46` | `d35` | définir un élément affichable : id, octet, **descripteur de 32 o** (x, y, l, h… — alloue un nœud de 38 o de la liste `ss:[0BEC]` : c'est la **liste d'affichage**) |
| `BC` | `o,d32` | opérande + **32 o = palette ST 16 couleurs** |
| `BE` | `o,o,d768` | 2 opérandes + **768 o = palette VGA 256 couleurs** |
| `E6` | `o,d768` | opérande + palette VGA |

Les palettes du jeu sont **dans le bytecode**, chargées par opcode — voilà
pourquoi le §15 ne trouvait pas d'enregistrements de palette dans les `.IO` à
offsets fixes.

### La limite actuelle, énoncée précisément

Le squelette exécute : évaluation réelle, branchements pris selon `dx`, appels
et retours sur la vraie pile VM, yield. Mais **`dx` est le registre physique,
et les gestionnaires le clobèrent** : `op_5A` (`IMG:5371`) fait
`mov dx, 0x2480` dans sa boucle de recherche — sa valeur de sortie n'est pas
l'opérande. Un branchement qui suit un tel opcode teste donc une valeur que
seule la sémantique du gestionnaire fournit.

**La suite du travail est l'implémentation des gestionnaires un par un, dans
l'ordre où la trace les rencontre** : `5A` (recherche dans une table à
`ss:2480`), `29` (enregistrements de 4 octets), `78` (lecture de données depuis
le fichier ouvert, largeur dépendant du flux), `46` (liste d'affichage), `C7`
(`bp-0x26`/`bp-0x27`), `7F` (accumule dans `ss:[0B98]`/`ss:[0B9A]`), `FF`
(écriture dans le tableau d'un autre objet). Le squelette et la trace rendent ce
travail incrémental et vérifiable à chaque pas.

---

## N. Le langage de la VM, élucidé par l'exécution

Session d'implémentation des gestionnaires dans l'ordre de la trace. Chaque
sémantique ci-dessous est lue dans le désassemblage, portée en C#, puis validée
par le pas suivant de la trace réelle.

### L'architecture des instructions : expression → destination

Les opcodes d'affectation se terminent par un **octet de destination**,
dispatché sur deux tables jumelles :

| Table | Verbe | Utilisée par |
|---|---|---|
| `0x29C` | `:=` (mov) | `op_1E` (affecter), `op_5A`/`op_57` (résultats de requête)… |
| `0x2D8` | `+=` (add) | `op_20` (ajouter), `op_21` (soustraire : `neg` puis `+=`) |

**Les « 9 autres tables » du §11 n'existent pas** : `0x29C` et `0x2D8` sont ces
deux jeux de destinations, et les « modes étendus » du §K au-delà de `0xAA`
sont leurs gestionnaires vus à travers la table des modes.

Les destinations couvrent : locales (dépl. 16 ou 8 bits), indexées, **globales**
(base = contexte racine `ss:[0BF6]`), **inter-objets** (l'offset d'objet est lu
dans une variable locale, puis résolu par la table d'objets), chacune en
octet / mot / chaîne ; plus `36` (empiler comme indice), `3A` (jeter),
`38` (chaîne d'indices : empile la **valeur**, évalue les expressions d'indice
jusqu'à l'échappement, re-dispatche — le dernier dépilé est la valeur).

Les **feuilles** du décodeur suivent la même grille : locales `06`–`1C`,
globales `1E`–`28`, inter-objets `2A`–`34`. Les « feuilles de 4 octets » de
l'annexe B sont les accès inter-objets (deux mots).

### Septième erreur d'annexe : le mode `3A`

Classé « feuille de 8 octets ». C'est `add sp, 2 / ret` — **l'échappement** qui
termine la boucle de séquence (mode `38` : évalue des expressions jusqu'à `3A`,
valeur = la dernière) et les chaînes d'indices des destinations.

### La bibliothèque (modes étendus élucidés)

| mode | rôle |
|---|---|
| `88` | concaténation de chaînes |
| `8A`–`94` | comparaisons de chaînes (=, ≠, ≤, ≥, <, >) |
| `9A` | chaîne → nombre (signe `-`, hexadécimal `$`) |
| `9C` | fichier existe ? |
| `9E` | caractère → chaîne |
| `82` / `84` / `86` | longueur / premier caractère / nombre → chaîne |
| `7C` | tronquer |
| `A6` | zéro |
| `6A` | dernière touche (`cs:[0x318]`, posée par l'INT 09h) |
| `7A` | attendre une touche (`IMG:143C`) |
| `76` / `78` / `A0`–`A8` | requêtes moteur (`IMG:1451` multiplexé, config…) — en souche |

### Opcodes implémentés et validés par la trace

| op | sémantique |
|---|---|
| `29` | **déclarer un tableau** : écrit dimensions et pas *avant* la variable — les métadonnées du §12 ; longueur 4+2n |
| `46` | définir un élément affichable : descripteur 32 o, alloue un nœud de 38 o (liste `ss:[0BEC]`) |
| `5A` | **requête de proximité** : portée², ressource ; distance 3D au carré (`IMG:5600` — les mots `+0/+2/+4` du contexte sont **x, y, z**) ; résultat trié + destination |
| `57` | résultat suivant de la requête + destination |
| `1E`/`1F`/`20`/`21` | affecter / évaluer / ajouter / soustraire |
| `C7` | paramètres de tâche (`bp-0x26`/`bp-0x27`) |
| `7F` | défilement (`ss:[0B98]`/`[0B9A]`) |
| `BC` | **palette ST 16 couleurs** depuis le bytecode (étage `ss:1743` → `ss:0E43`, la chaîne du §15) |
| `BE`/`E6` | **palette VGA 256 couleurs** (768 o) depuis le bytecode |
| `3A`/`3B` | drapeaux divers |
| `E0` | configuration vidéo (`ss:[1DD7..1DDD]`) |

### Ce que la trace réelle montre désormais

```
0AB53  op_1E 12 := var8[@03F81]      ; remplissage de tables de jeu
0AB99  appel 0AC78                    ; sous-programme
0AC7E  op_1F (-1) / branche non prise ; conditionnelles evaluees
0EAB9  op_21 1 += var8[4234]          ; increment...
0EABF  saut 0EA50                     ; ...et boucle arriere : une BOUCLE
0ADD9  retour 0AB9D                   ; retour au site d'appel exact
0F52D  op_BC palette ST (16)          ; LA PREMIERE PALETTE DU JEU
```

Boucles, sous-programmes, conditionnelles, et la première palette chargée.

### La limite courante

`0F577 : appel 137B2` — cible **au-delà de la charge utile**, en mémoire jamais
écrite (arrêt propre par l'instrumentation). Deux lectures possibles : un
sous-script que `op_45` aurait dû charger à la suite du script principal, ou
une divergence de flot due aux requêtes moteur encore en souche (`76`/`78`,
`op_D7`, `op_4B`…). **Prochaine étape : `op_45` — brancher le chargeur de
ressources déjà porté (`IoArchive`) sur la VM**, et remplacer les souches
moteur au fur et à mesure que la trace les exige.

---

## O. Le chargeur de ressources, les alias, et le rythme des tics

### `op_45` porté — la chaîne complète du chargeur

Lecture de la queue du chargeur pour les ressources (`IMG:07975`–`079A3`,
`IMG:8106`, `IMG:8182`) :

- **Déjà chargée ?** `IMG:8106` cherche l'identifiant dans la table triée de
  pointeurs lointains à `ss:[0BC2]` (4 octets par entrée, compte en
  `ss:[0BCE]`) — la clé de tri est le **premier mot de la charge utile**, qui
  est l'identifiant de la ressource (comme le descripteur racine : mot 0 = 0).
  Trouvée → le chargeur ne fait rien (`IMG:0790F`).
- **Chargement** : décompression à l'adresse courante `ss:[0BCA]:[0BC8]`,
  vérification `mot0 == id` (`IMG:07981`), enregistrement trié (`IMG:8182`),
  et **l'adresse de chargement avance au paragraphe suivant** — les ressources
  se rangent contiguëment après le script principal.
- Le script principal lui-même est enregistré comme ressource 0 par la queue
  variante 0 (`IMG:07839 : call 8182`).

Implémenté dans `Machine` : table `_resources`, pointeur `_loadPtr`,
chargement par `IoArchive` (validé 98/98), résolution du nom insensible à la
casse dans le répertoire du jeu.

### Huitième découverte structurante : les opcodes `E8`–`FF` sont des alias de modes

Le gestionnaire de l'opcode `k` dans cette plage **est** le gestionnaire du
mode `2×(k−0xE7)` : `op_F6` → `IMG:6ACD` = mode `1E` (lecture globale),
`op_E9` → `IMG:69D0` = mode `04`, `op_FF` → `IMG:6BF6` = mode `30`. Ce sont des
« expressions-instructions » : elles évaluent et posent `dx`. Les franchir sans
évaluer — ce que faisait le modèle à gabarits — faussait `dx` et donc les
branchements suivants.

### Neuvième correction : les opérandes transitifs

`op_DD` (`IMG:3A7A`) est compté « 0 opérande » par l'analyse de flot — mais son
corps fait `call 3A84`, le gestionnaire d'`op_4B`, qui appelle le décodeur.
**Un opérande transitif, invisible au comptage par gestionnaire.** C'était la
cause de l'« appel 137B2 » fantôme : le flux se désalignait d'un arbre
d'opérande. Corrigé en implémentant `op_DD` d'après son corps réel.

### Le vocabulaire de l'affichage, en passant

| op | sémantique |
|---|---|
| `47` | élément courant : `es:[bp-0x16] = mot` |
| `4E` | montrer un élément : drapeaux `& ~0x40 \| 0x80`, reclassement |
| `D7` | mode d'application de palette (`ss:[0BF4]`) |
| `4B` / `DD` | plan/priorité (`ss:[0C0E]`), variante avec `ss:[0BF3]` |
| `BA` | bloc de cinq paramètres globaux (`ss:[0BA0..0BA8]`) |
| `38` | trois champs de l'élément courant (`+0x2A/2C/2E`) + visible |
| `48`/`49` | **création de tâches** — consommation exacte portée (le 5ᵉ opérande passe par `699E`, qui préserve `dx`) ; l'effet attend le multitâche |

### `3F` et `42` : les deux yields

- **`op_3F`** (`IMG:57B0`) : `es:[bp-4] = 0` — la tâche **s'endort** (l'ordonnanceur
  la saute tant qu'on ne la réveille pas).
- **`op_42`** (`IMG:2D94`) : `add sp, 2 / ret` — dépile le retour de la boucle
  d'interprétation : la tâche **cède le tic** et reprend au même endroit au tic
  suivant (`si` sauvé en `bp-8` par `IMG:026B2`).

### État observable

```
tic 1 : ~205 instructions — initialisation complete du script racine
        (déclarations, éléments, palette ST, création de tâches consommée)
tic 2 : 13 instructions, tic cédé      <- la boucle d'attente du jeu
tic 3 : 7 instructions, tic cédé
tic 4 : 3 instructions, tic cédé
```

Le script racine s'initialise, puis entre dans sa boucle d'attente — il attend
les tâches créées par `op_49`, dont l'effet n'est pas encore porté. **Le
prochain chantier est le multitâche** : allouer les enregistrements de 38
octets (liste `ss:[0BEC]`, `bp = enregistrement + 0x26`), résoudre les blocs
enfants (`IMG:39F5` : table `+0x0E` du bloc courant), et faire tourner
l'ordonnanceur sur la liste chaînée complète.

---

## P. L'écran-titre tourne

### L'architecture des entités, tranchée

Trois faits de désassemblage règlent la question « qui exécute quoi » :

- **`IMG:08268` n'a qu'un appelant** : `IMG:07843`, le chemin variante 0. Il n'y
  a qu'un seul « gros » objet schedulable — la racine. Les ressources chargées
  par `op_45` sont des **données**, enregistrées dans la table triée.
- **`IMG:0837D`** (atteint par `op_44` via `ss:[0B06]`) est la **destruction**
  d'objet : compactage mémoire par `rep movsw`, recul de l'allocateur
  `ss:[0BD8]`, reliure de la table.
- Les enregistrements de 38 octets sont les **entités d'affichage** (sprites) :
  position en `+0x16/0x18/0x1A` — que `IMG:3C97` fait suivre le mouvement de
  l'objet après chaque passe d'interpréteur — bloc de données de sprite en
  `+0x12/0x14`, priorité en `+1`, miroir en `+0x23`. Leur « script » n'est pas
  du bytecode : aucun des cinq appelants de `IMG:26EB` n'est dans le
  processeur d'affichage.

### `IMG:3D3C` — la fin de tic, c'est-à-dire la trame

```
3D45  palette en attente (ss:[0C4A]) et affichage actif ->
      lcall 0E97:0028                     ; <<< L'INTERFACE PILOTE VIDEO
3D60  attendre que le compteur de tics (ss:[0C9A], pose par l'INT 08h)
      atteigne la cadence demandee (ss:[0C99])   ; le tempo du jeu
3D6B  scruter le clavier (IMG:1624)
3D7C  copier les parametres de vue vers le bloc pilote (1DBF..)
3DB4  parcourir la chaine des elements : visibles (drapeau 0x80) -> IMG:3E55
3DE9  puis la liste des enregistrements (sprites)
```

**Le pilote vidéo s'appelle par `lcall 0E97:offset`** — une table d'appels
lointains au début du segment `0E97` = plat `0xE970`, précisément le début du
bloc VGA de la carte §F. L'entrée `+0x28` est l'envoi de palette.

### La boucle d'attente du script racine, décodée octet par octet

```
42                        ceder le tic
1F 38 6A 4C 00 00 3A      dx = (derniere_touche != 0)
12 F6                     si faux -> reboucler (-10)
```

**« Tant que touche == 0 : céder le tic. » C'est l'écran-titre.** Une touche
injectée au tic 4 fait avancer le script, qui entre alors dans sa boucle
d'accueil :

- **contrôle 1** : `chaine[4242]` + mode `9C` — **« le fichier de sauvegarde
  existe-t-il ? »** (le nom est vide au premier lancement → non) ;
- **contrôles 2/3** : requêtes de configuration (mode `A0`) comparées à des
  lettres (`'?'`, `'B'`) — la détection de lecteur ;
- puis : montrer l'élément `42`, paramètres (`op_BA 33,1,7,9,58`), palette ST,
  **créer l'entité bloc 73 priorité 10** (`op_49`), sons (`op_BF 127,0,100,10`),
  et re-céder le tic.

Cadence observée en C# : cycle de trois points de cession (28/13/7 instructions
par tic) — l'oisiveté animée d'un écran-titre.

### État de la machine

```
tic 1  : ~205 instructions   initialisation complete
tic 2-3: attente de touche   (3 instructions par tic)
tic 4  : touche injectee -> le script avance
tic 5+ : boucle d'accueil    28/13/7 par tic, palette et entite relancees
```

### Ce qui manque pour l'image

1. **L'effet d'`op_49`** : créer l'enregistrement de 38 octets (liste
   `ss:[0BEC]`, insertion par priorité via `IMG:35CF`, champs lus aux
   §H et ci-dessus) — l'entité bloc 73 est l'animation du titre.
2. **Le rendu** : le parcours d'éléments de `IMG:3D3C` (`IMG:3E55` par élément
   visible) vers une surface 320×200, avec la palette déjà capturée — puis SDL.
3. Les données de sprite du bloc 73 : dans la charge de `MAIN.IO`, résolues par
   la table `+0x0E` du bloc racine (`IMG:39F5`).

---

## Q. Les entités naissent, la fenêtre s'ouvre

### La table de `0x5326`, enfin identifiée

La table de 76 paires repérée au §D — et testée en vain comme points d'entrée —
est **la table des sous-blocs** (`T2 = T + mot@T`, `IMG:39F5`) : chaque entrée
de 4 octets est un déplacement relatif vers un bloc d'entité. La boucle est
bouclée sur une des plus vieilles énigmes du dossier.

### Le bloc 73 : l'animation du titre

```
655C  FF 03                          ; multi-entites, 3+1 = 4 couches
655E  46 00  9F 00  03 00  64 00    ; bloc 0x46, x+159, y+3, z+100
6566  47 00  9F 00  02 00  64 00    ; bloc 0x47, x+159, y+2, z+100
656E  48 00  9F 00  01 00  64 00    ; bloc 0x48, x+159, y+1, z+100
```

Quatre couches centrées x=159 — le logo animé. Et les descripteurs d'éléments
confirment la scène : l'élément `E` est une fenêtre (0,0)-(255,125), l'élément
`42` est **le canevas plein écran** — bornes `0x13F`/`0xC7` = 319/199.

### `op_48`/`op_49` : l'effet, porté

`SpawnEntity` résout le bloc (table `+0x0E`), déplie les descripteurs de
couches (miroir = bit 15 du sous-bloc, `IMG:3488`), et `CreateRecord` alloue
l'enregistrement de 38 octets : marqueur `0xFF`, priorité, élément propriétaire
(`es:[bp-0x16]` — **l'élément 42**, posé par `op_47`), chaînage dans la liste
de la tâche (`bp-0x18`) et sur le nœud d'affichage de l'élément (`+6`),
pointeur de bloc (`+0x12/0x14`), position (`+0x16/18/1A`), miroir (`+0x23`).

Vérifié à l'exécution :

```
entite : enr. 05E90, element 42, bloc 10DCA, (159,3,100) prio 10
entite : enr. 05EB6, element 42, bloc 10DD0, (159,2,100) prio 10
```

### La table d'entrées du pilote vidéo — `IMG:0E970`

Des paires `call …/retf` tous les 4 octets :

| entrée | cible | rôle |
|---|---|---|
| `+00` | `F630` | passage en mode 13h |
| `+08` | `EB18` | **le blitter** (la plus grosse fonction du bloc VGA, 560 instr.) |
| `+14` | `F54B` | envoi de palette au DAC (§B) |
| autres | `F67E`, `EAB8`, `F5AC`, `F9CD`, `F89A` | à identifier |

### La fenêtre

`IsharView` (SDL3) : canevas 320×200 mis à l'échelle, un tic de VM par image,
clavier → `LastKey` (comme l'INT 09h → `cs:[0x318]`, remis à zéro au
relâchement), et l'affichage de l'état réel — palette du script convertie
(ST 3 bits ou VGA 6 bits), rectangles des éléments visibles, marqueurs des
entités. `dotnet run -- --game …/MAIN.IO`.

**Le blitter `EB18` est la dernière pièce entre cet état et l'image
authentique** : il consomme les enregistrements (bloc de données `+0x12`,
position, miroir) et pose les pixels. Son portage est le prochain chantier,
avec l'identification du format de sprite dans les blocs `0x46`–`0x48`.

---

## R. Le logo Silmarils s'affiche — le format graphique est établi

### Le format de sprite — première approche, **corrigée en §S**

> **Attention.** Les tailles d'en-tête et de ligne données dans ce paragraphe
> sont fausses ; elles ont été établies empiriquement sur l'emblème, où les
> valeurs justes et les valeurs approchées coïncident. Le §S les tranche par le
> désassemblage du blitter. Ne pas s'y fier : **en-tête de 8 octets**, mots
> `+2`/`+4` = largeur **− 1** et hauteur **− 1**, pas de ligne = largeur ;
> bloc-palette = **4 octets** d'en-tête puis 768 octets RGB.

Ce qui reste vrai de cette étape :

- Les types de blocs : `0x14` (sprite 8 bits), `0x10` (sprite 4 bits, longtemps
  cru « animé »), `0xFF` (multi-couches), `0xFE` (**palette**).
- **Le bloc-palette existe et se résout par index** — c'est la réponse à la
  question ouverte du §15 : les palettes sont des blocs de ressource, pas des
  tables à offset fixe.
- `LOGO.IO` est une **ressource-objet autonome** : descripteur complet
  (id `0x40`, PC `+0x18`, table de blocs `+0x0E`), son propre script, ses
  sprites, sa palette.

### Sémantiques corrigées en chemin

| op | réalité (les gabarits d'origine étaient faux) |
|---|---|
| `BC` | **fondu de palette** (vitesse) — les « 32 octets » étaient un `rep movsw` interne (`ss:1743→0E43`) compté à tort comme flux |
| `BE` | **palette depuis un bloc** (bloc, vitesse via `699E`) — `IMG:5BBD` résout par `39F5`, exige le type `0xFE` |
| `E6` | sauvegarde de palette (`ss:1443→1763/1A63`) |
| `2B`/`2C`/`2D` | **djnz** : déplacement puis destination `+=`, `dx = −1`, branche sur résultat non nul — la boucle « attendre N tics » du titre |
| `A6`–`AB` | les variantes de spawn : miroir inversé (`bp-3 ^ 1`), résolution relative (`ss:[0C15]`) |
| `78` (mode) | classe vidéo `IMG:0F49` : 2000 + {0 CGA, 1, 2 EGA, **4 VGA**} — répondre 0 suivait le chemin CGA |

Et une correction de VM : `op_42` sauvait le PC relatif au segment de MAIN pour
toutes les tâches — la reprise de LOGO partait dans ses propres pixels
(`0x17709` = base LOGO + delta MAIN). L'offset est relatif à `bp-6`.

### Le résultat, et ce qu'il avait de faux

`dotnet run` affichait bien une image produite par le pipeline authentique
— script de `LOGO.IO` exécuté par la VM, palette par `op_BE` bloc 6, entités
spawnées avec miroirs et priorités — mais **ce n'était pas le logo** : couleurs
violet/jaune au lieu d'or sur noir, sprites empilés en haut de l'écran. Trois
erreurs, toutes rectifiées en §S : l'en-tête du bloc-palette, l'en-tête des
blocs graphiques, et l'absence de projection. Le §S remplace la description du
format donnée ci-dessus partout où elle diffère.

---

## S. Le logo est juste : en-têtes, projection, et cycle de vie des entités

Le §R affichait « un » logo, pas « le » logo. La comparaison avec une capture du
jeu a montré trois erreurs distinctes, chacune tranchée par le désassemblage —
pas par ajustement à l'image.

### S.1 Le bloc-palette : en-tête de **4** octets, RGB direct

Le §R lisait les 768 octets à `+2`. La preuve est double.

**Structurelle** : dans `LOGO.IO`, le bloc-palette occupe `0x4EC8` et le bloc
suivant commence à `0x51CC` — soit **772 = 4 + 768** octets exactement.

**Visuelle** : à `+2`, l'indice 17 (18 % des pixels de l'emblème) vaut
`(255,255,0)`, d'où le disque jaune ; à `+4` il vaut `(0,0,0)` et la rampe
18–43 devient `(42,0,0) → (255,234,160)`, l'or exact de l'emblème.

    bloc 0xFE, variante 0xFF :  [type][variante][2 octets] puis 256 × (R,G,B)

Une lecture décalée d'un octet imite un ordre `G,B,R` sur une rampe lisse — c'est
ce faux-semblant qui avait fait retenir `+2`.

### S.2 Les blocs graphiques : en-tête de **8** octets, dimensions **moins un**

Le blitter le dit trois fois :

| adresse | code | conséquence |
|---|---|---|
| `IMG:EB6F` | `cx = ax + [si+2]` | le rectangle va de `x` à `x + [+2]` **inclus** |
| `IMG:EC93` | `dx = x2 − x1 ; inc dx` | il compte `[+2] + 1` pixels par ligne |
| `IMG:ECB0` | `bx = [si+2] ; inc bx ; mul bx` | le pas d'une ligne source est `[+2] + 1` |
| `IMG:ECDE` | `add si, 8` | les pixels commencent à `bloc + 8` |

Donc `[+2]` et `[+4]` portent **largeur − 1** et **hauteur − 1**. L'emblème est
144 × 118, pas 143 × 117. Le §R avait trouvé « lignes arrondies au mot pair »
parce que toutes les largeurs du logo sont impaires : `(w+1)&~1` et `w+1` y
coïncident. Sur une largeur paire les deux formules divergent — c'est `w+1`.

L'octet `+6` est une **base de palette**, utilisée par le format ci-dessous.

### S.3 Deux formats de pixels

- **`0x14`** (`IMG:EDF2`) — un octet par pixel, indice de palette,
  `0` = transparent. Pas de ligne = largeur.
- **`0x10`** (`IMG:EEC3`) — **deux pixels par octet**, quartet haut d'abord,
  `0` = transparent, sinon `quartet + [bloc+6]`. Pas de ligne = largeur / 2.
  C'est le format des scintillements du logo : les lire en 8 bits donnait le
  bruit bleuté qui bordait les lettres.

### S.4 La projection : `IMG:36E1`, et le sprite est **centré**

Rien ne posait les sprites à leur place parce que la projection n'était pas
portée. Elle tient en quelques lignes, appliquées à l'**élément** propriétaire
de l'enregistrement (`bx = ss:[0BF6] + enr.[+2]`) :

    x,y,z  = enr.[+16,+18,+1A] − élément[+16,+18,+1A]      IMG:36FE
    si élément[1] ≥ 0 :   x' = x ; y' = k·y − z ; prof = y  IMG:3943, k = élément[0x24]
    sinon             :   matrice 3×3 en élément[0x20..0x28]  IMG:395C
    x' >>= élément[0x1C] ; y' >>= élément[0x1C]            IMG:37F9
    x' += élément[0x0A] ; y' += élément[0x0C]              IMG:3803
    coin = (x' − [bloc+2]/2, y' − [bloc+4]/2)              IMG:390F

La dernière ligne est la clé : **le sprite est centré sur le point projeté**,
horizontalement *et* verticalement. Et dans le repère simple, `y` est la
profondeur, `z` la hauteur comptée **vers le haut** — d'où le signe.

La division perspective (`IMG:3752`) ne s'applique que si `élément[0x1D] ≥ 0` ;
l'écran-titre comme la vue 3D la neutralisent par `−1`. Non portée.

L'élément `0x42` de `MAIN.IO`, défini par `op_46` à `IMG:0A8BC`, donne :
`+0A = 0`, `+0C = 199`, `+1C = 0`, `+1D = −1`, `+24 = 0`, rectangle
`0,0 → 319,199`. La projection s'y réduit à **`(x, 199 − z)`**, ce que les
positions du script confirment : emblème `(155, 2, 130)` → centre `(155, 69)` ;
`S (47,0,55)` → `(47,144)` ; `il (91,4,43)` → `(91,156)` ; `mar (174,4,38)` →
`(174,161)` ; `s (291,4,36)` → `(291,163)`. Le mot occupe `x 7..306`, l'emblème
`y 11..128`.

### S.5 L'élément courant se transmet — sinon rien n'est tracé

`op_47` (`IMG:2EF3`) pose l'élément courant dans `es:[bp-0x16]`, et
`CreateObjectFrom` le met à **0** (`IMG:07846`). Or la boucle d'affichage
parcourt la chaîne des éléments et **s'arrête sur 0** (`IMG:3DB4`) : les
enregistrements d'un objet resté à l'élément 0 ne sont jamais tracés. `LOGO.IO`
n'appelle jamais `op_47` — il hérite de la tâche créatrice, qui a posé `0x42`.
Le déclencheur d'origine reste à trouver ; en attendant le chargement force
l'héritage, ce qui est le comportement que le pipeline exige.

### S.6 Les enregistrements sont **recyclés**, pas empilés

Le script du logo recrée ses entités à chaque tic. Sans mécanisme, quarante
images donnent quarante copies. Il y en a un, en `IMG:34B7`..`IMG:35CF` :

- la liste des enregistrements d'une tâche est **triée par (élément, priorité)** ;
- `IMG:35CF` y cherche la clé ; `IMG:3626` n'alloue que si elle manque ;
- dans une pile de couches (`ss:[0C13]`, posé par `IMG:3455`), `IMG:34D7`
  parcourt la suite des enregistrements de même clé jusqu'à en trouver un à
  l'état `0` — « posé » — et le marque `2` pour que le suivant passe au
  suivant ;
- la passe de mise à jour (`IMG:3E55`, terminée par `IMG:4210` `mov [di],0`)
  ramène tout le monde à `0` entre les tâches et le tracé.

L'état est donc le pivot : sans lui, ou bien tout s'empile, ou bien toutes les
entités de même priorité se réduisent à une seule. Les cinq groupes du logo
naissent d'un unique `op_49 (0,0,0, bloc 5, prio 0)` sur un bloc `0xFF` à six
couches — même clé pour les six.

Le tri de la chaîne d'affichage (`IMG:4278` : profondeur, puis `+0x20`, puis
priorité) est reproduit au tracé, la passe de placement n'étant pas portée.

### Le résultat

`dotnet run` affiche le logo Silmarils **conforme** : emblème doré aux trois
gemmes rouge, verte et bleue, « Silmarils » en cursive dorée sous le dragon-S,
et les scintillements animés autour des lettres. Le fond est noir, l'indice 0
de la palette du bloc.

Reste : le fondu d'ouverture (`op_BC`, aujourd'hui instantané), le pas
d'animation des blocs `0x10` (`IMG:45D3`, les sprites sont figés sur leur
première image), la division perspective pour la vue 3D, et le déclencheur
authentique du chargement de `LOGO.IO` dans `MAIN`.

---

## T. L'introduction se déroule seule, jusqu'à l'écran-titre d'Ishar

Le §S affichait le logo, mais `LOGO.IO` était chargé de force par le programme
hôte. Cette étape-ci retire l'échafaudage : `MAIN.IO` conduit lui-même toute
l'introduction — logo, présentation, écran-titre — et s'arrête sur l'attente
d'entrée qui précède le jeu.

### T.1 Ce qui bloquait : la casse des noms de fichiers

Le script demande `main.io`, `logo.IO`, `presen.IO` ; le disque porte
`MAIN.IO`, `LOGO.IO`, `PRESEN.IO`. DOS ne distinguait pas la casse, le portage
si. Le mode `9C` (« ce fichier existe-t-il ? », `IMG:6F55`) répondait donc
toujours *non*, et `MAIN` tombait dans la branche « pas de données ici » : une
boîte de dialogue **« DISK A »**, répétée sans fin.

Le contenu de la boîte est ce qui a tranché. `op_B9` (`IMG:2A78`) imprime la
chaîne pointée par `ss:[0C58]` ; l'afficher a montré un prompt de disquette, pas
un menu — donc le problème était l'accès aux fichiers, pas l'interface. Une
recherche insensible à la casse a suffi.

Les deux requêtes de disque qui l'entourent sont désormais portées :

| mode | rôle réel |
|---|---|
| `A0` (`IMG:6F6D`) | **sélection de lecteur** : `a`/`b` valident une disquette (INT 11h puis gestionnaire d'erreur critique), `c` sélectionne sans valider, `?` rend le lecteur courant. Rend la lettre, ou 0. |
| `76` (`IMG:1451`) | les jauges : place libre des tas, nombre d'enregistrements libres (`IMG:1545`), et **place libre d'un lecteur** (INT 21h AH=36h, ramenée au kilo-octet, plafonnée à 32000 par `IMG:1596`). |

### T.2 Le déclencheur d'origine : `op_45` charge, `op_40` anime

C'était la question laissée ouverte au §S. Elle se sépare en deux opcodes :

- **`op_45`** amène le fichier en mémoire et l'enregistre sous son identifiant ;
- **`op_40`** (`IMG:2CE2`) retrouve la ressource par identifiant (`IMG:8106`),
  en fait une **tâche** (`IMG:8224`), puis lui fait **hériter des champs de son
  créateur** — position, drapeaux, et surtout **l'élément courant** `bp-0x16`,
  sans lequel rien de ce que la tâche crée ne serait tracé. La valeur produite
  est le numéro d'entrée, rangé par un octet de destination.

`op_3D` (`IMG:2DE5`) décharge, `op_DE`/`op_41` (`IMG:2D76`/`2D80`) tuent une
tâche, `op_44` (`IMG:2DA7`) la termine elle-même — depuis la racine, c'est la
fin du programme. Les routines d'origine **compactent la mémoire** derrière
elles (`IMG:837D`, `IMG:803B` : `rep movsw` puis correction de tous les
contextes) ; le compactage n'est pas porté, rien ne bouge et la place n'est pas
reprise. Les pointeurs déjà distribués restent donc valides.

La suite que `MAIN` déroule alors, sans aide :

    logo.IO → présentation (presen.IO, preson.IO, presti.IO)
            → iboishar.IO (les échantillons sonores, pas une image)
            → auteur.IO (l'écran des auteurs)
            → l'écran-titre, et l'attente d'entrée

### T.3 Le défaut de fond du générateur de gabarits

Cinq désynchronisations d'affilée venaient toutes de la même cause :
`gen_shapes.py` ne suit pas les **sauts de queue**. Beaucoup de gestionnaires
finissent par `jmp IMG:291B`, le lecteur d'octet de **destination** ; le gabarit
généré le perd, et tout ce qui suit l'opcode glisse d'un octet ou plus.

`re/audit_opcodes.py` suit désormais le flot linéaire de chaque gestionnaire —
sauts directs suivis, appels courts inspectés, lectures faites pendant que `si`
est sauvegardé ignorées — et compare à `OpcodeTable.cs`. Verdict : **37 écarts
sur 256**, presque tous « destination oubliée ». Les vingt-deux qui n'ont pas de
sémantique portée à la main sont corrigés par une table dans `Machine.cs`, avec
un jeton `dest`.

Cinq opcodes ont mérité une implémentation complète :

| op | réalité |
|---|---|
| `86` | **la souris** (`IMG:6649` → `IMG:1259`, `cs:[11BD/11BF/11C1]`) et **trois** octets de destination : abscisse, ordonnée, boutons. Le gabarit disait « rien ». |
| `94` | toutes les tâches d'un identifiant donné (`IMG:510F`), résultat dans la table `ss:[1E7E]` que `op_57` égrène. Un mot **et** une destination. |
| `2F` | table de saut indexée (`IMG:5768`) : opérande, compte, alignement, biais, puis compte+1 déplacements. |
| `6F` | données littérales (`IMG:58BC`) : `déplacement, compte`, puis compte−1 octets copiés dans la variable. |
| `9D`/`9E` | jouer un échantillon (`IMG:62BB`) — cinq opérandes, en-tête de 16 octets sur les données. |

### T.4 Trois corrections de sémantique

**Les opérateurs binaires relisent `cx`.** Le décodeur pose `cx = dx` avant
d'évaluer l'opérande droite, et le gestionnaire fait `or dx, cx` — avec le `cx`
d'**après**, pas une copie prise avant. La différence n'apparaît que si
l'opérande droite touche `cx` : c'est exactement ce que fait le mode `36`
(`IMG:7147` : `dx = cx ; cx = dépilé`). L'idiome `40 … 44 36` — empiler,
calculer, ou-avec-le-dépilé — en dépend, et c'est lui qui teste la touche dans
la boucle d'attente de l'écran-titre. Avec une copie, la touche n'était jamais
vue.

**`op_3F` cède le tic.** `IMG:57B0` éteint `bp-4` puis, si `ss:[0C19]` n'est pas
nul, saute au même `add sp,2 / ret` que `op_42`. L'ordonnanceur (`IMG:2632`) met
`ss:[0C19]` à zéro avant les gestionnaires de tic et l'**incrémente avant le fil
principal** (`IMG:26AA`) — donc dans un fil principal, `op_3F` cède. Le lire
comme un `ret` faisait tourner en rond la boucle « s'endort ; si condition,
recommencer ».

**Les adresses 16 bits sont relatives au segment de la tâche.** `PushPc`/`PopPc`
et l'entrée de bloc rangée dans un enregistrement employaient le segment de
`MAIN` pour toutes les tâches. C'est la même faute que celle corrigée sur
`op_42` au §R, et elle ne se voyait pas tant qu'une seule ressource était
chargée près de `MAIN` : `iboishar.IO` à `0x4FEE0` déborde le mot de 16 bits.

### T.5 Les sept formats de pixels

Le §S n'en portait que deux. Le répartiteur du blitter (`IMG:EBE5`) en donne
sept, et la présentation les emploie tous :

| type | bits | 0 transparent | base | en-tête | handler |
|---|---|---|---|---|---|
| `00` | 4 | oui | 0 | 6 | `IMG:EEA1` |
| `02` | 4 | non | 0 | 6 | `IMG:EF74` |
| `10` | 4 | oui | `[+6]` | 8 | `IMG:EEC3` |
| `12` | 4 | non | `[+6]` | 8 | `IMG:EF96` |
| `14` | 8 | oui | — | 8 | `IMG:EDF2` |
| `16` | 8 | non | — | 8 | `IMG:EE70` |
| `01` | — | rectangle plein de la couleur `[+1]` | | | `IMG:F032` |

Les types `00` et `02` refont `sub si,2` après la mise en place commune : d'où
leur en-tête de 6 octets. `re/blocs.py` rend n'importe quelle ressource en
planche-contact avec cette table.

### T.6 `op_4B` n'est pas un « plan » : il efface

Le premier modèle lisait `op_4B` comme un réglage de plan, évalué puis jeté.
`IMG:3A84` dit autre chose : l'opérande devient la priorité courante
(`ss:[0C0E]`), puis une boucle cherche — tant qu'il y en a — un enregistrement
de la clé (élément courant, cette priorité) et le passe à `IMG:3AFA`, qui le
marque « à retirer » et le sort de la liste de la tâche ; la passe de mise à
jour le libère. **C'est l'effacement d'un plan d'entités**, et le script s'en
sert à chaque changement de scène. `op_DD` (`IMG:3A7A`) est le même, précédé de
`ss:[0BF3] = 1`.

L'ignorer laissait tout à l'écran : **169 enregistrements** accumulés sur une
seule tâche, et le sorcier de la présentation posé par-dessus l'écran-titre. Le
porter les ramène à six. Ici les deux temps sont fondus — l'enregistrement
quitte aussi la chaîne d'affichage et retourne à la liste libre tout de suite,
donc il disparaît une image plus tôt qu'à l'origine.

Le troisième critère de tri de `IMG:4278`, l'octet `enr.+0x20`, reste nul : il
vient de `bp-0x2B`, que seul `op_CF` écrit — et l'introduction ne l'appelle
jamais. La superposition ne dépend donc ici que de la profondeur et de la
priorité, comme dans le portage.

### Le résultat

`dotnet run` : le logo Silmarils, puis — une touche pressée — la présentation
animée, puis **l'écran-titre d'Ishar**, « ISHAR / LEGEND OF THE FORTRESS » en
entrelacs celtiques. La VM s'y arrête, dans la boucle d'attente d'entrée
`0AF98` de `MAIN` (`tant que touche == 0 et bouton == 0`).

C'est la frontière voulue, et elle est **vérifiée** : 6000 tics et quatre
touches plus tard, l'écran-titre tient et aucun `op_45` n'a chargé `en1.IO`,
`dealer.IO`, `sorcier.IO` ni `wardog.IO` — la rafale d'`IMG:0CAB9` qui amène le
monde du jeu.

Ce qui n'est pas encore tracé : **le texte** (`op_B9` collecte les chaînes, rien
ne les dessine — les bandeaux du menu restent des rectangles vides), un bandeau
gris résiduel en haut du titre, et le fondu d'ouverture.

---

## U. Le décor manquait : l'adresse d'un bloc tient sur 32 bits

L'introduction se déroulait, mais sur du noir : ni les portes, ni le décor. La
cause n'était pas dans le script — elle était dans la résolution d'adresse.

### U.1 Le mot haut de l'entrée

`IMG:45DC` :

    les bx, [di+8]
    mov cx, es:[bx]        ; poids faible
    mov ax, es:[bx+2]      ; poids FORT
    add bx, cx
    jae .1
    inc ax                 ; la retenue de l'addition 16 bits
  .1
    xchg al, ah
    shl ax, 1 (x4)         ; le poids fort devient un increment de segment
    add ax, es

Le déplacement d'une entrée de bloc est donc **sur 32 bits**. Ne lire que le mot
bas plafonne toute ressource à 64 ko de son entrée : dans `presen.IO`
(143 608 o), l'entrée 1 vaut `0A 51 01 00` — soit `0x1510A`, pas `0x510A`. Le
mot bas seul tombait au milieu de données de pixels, l'en-tête y était du bruit,
et le bloc était rejeté comme « pas un sprite ». Toutes les grandes images de la
présentation étaient dans ce cas.

Corrigé, le bloc 1 de `presen.IO` cesse d'être un fantôme de 13 362 × 8 789 pour
devenir ce qu'il est : une image **160 × 200 de type `0x16`** — le battant de la
porte de pierre. Le même correctif rend visibles seize grandes images dans neuf
ressources, dont l'arcade au ruisseau (`presen.IO` bloc 44, 192 × 180).

### U.2 Le miroir d'une couche nie Δx avec le drapeau d'**avant**

Le décor est fait de deux volets : l'image et son miroir. `IMG:3465` nie le Δx
de la couche selon `ss:[0C12]` **tel qu'il est à ce moment** ; le bit 15 de la
couche ne bascule ce drapeau qu'ensuite (`IMG:3490`). Prendre le drapeau
d'après — donc nier le Δx du volet miroir — l'envoyait à `x = −79` au lieu de
`+79`, entièrement hors de l'écran. D'où un décor à moitié noir.

Les deux volets se rejoignent maintenant au centre : la porte est entière.

### U.3 Le rendez-vous des tâches

`op_3E` (`IMG:57C1`) **réveille** une tâche, `op_35` (`IMG:5798`) l'endort :
l'opérande est la poignée que rend `op_40`, et le drapeau d'éveil `bp-4` de
cette tâche passe à 1 ou à 0. Les franchir sans rien faire laissait chaque
scène endormie pour toujours après son premier tableau.

### U.4 Le texte est fait de sprites

`IMG:2B93` : le moteur n'a pas de moteur de texte. `op_BA` donne le premier code
de caractère, le premier bloc, les avances et le nombre de glyphes ; `op_B9`
calcule `code − premier`, y ajoute le premier bloc, et **appelle le corps de
création d'entité** — le même que `op_49`. Trois drapeaux l'accompagnent :
`ss:[0C15] = 1` fait chercher le bloc dans la table de la **racine** (les 71
blocs de type `0x00` de `MAIN.IO` sont la police), `ss:[0C14] = 1` force un
enregistrement neuf, `ss:[0C12] = 0` annule le miroir. Le curseur avance dans
les mêmes globales que le spawn, et le saut de ligne **retranche** de `z`.

### État

Le décor de portes s'affiche en entier. La présentation reste **tronquée** :
ses tâches s'endorment, ne réveillent que la tâche principale, et `MAIN` attend
`var8[0x7B] == 1` que personne n'écrit. Deux pistes ouvertes — qui écrit cette
variable, et le compteur de période `bp-1`/`bp-2` de l'ordonnanceur
(`IMG:269D` : `dec byte es:[bp-1] / jne`), non porté, qui fait tourner toutes
les tâches à chaque tic au lieu d'une sur N.

---

## V. L'ordonnanceur donne trois tours de parole, pas un

Notre `RunTick` n'exécutait que le fil principal de chaque tâche. `IMG:2632` en
exécute **trois**, et c'est ce qui débloque l'introduction.

### V.1 Les trois phases

    IMG:2655   ss:[0C19] = 0
    IMG:2665   si bp-0x24 est négatif et son bit 1 clair, et si le mot +0x0A
               du bloc de script n'est pas nul :
               PHASE 1 — le gestionnaire « avant », à bloc + [bloc+0x0A] + 0x0A
    IMG:268E   si bp-4 est nul → tâche suivante ; 0xFF devient 1
    IMG:269D   dec bp-1 ; si non nul → tâche suivante
    IMG:26A3   ss:[0C19]++ ; PHASE 2 — le fil principal, repris à bp-8
    IMG:26B2   bp-8 = le point atteint          ← le seul PC conservé
    IMG:26B6   PHASE 3 — le gestionnaire « après », à bloc + [bloc+6] + 6
    IMG:26E0   bp-1 = bp-2                      ← rechargement de la période
    IMG:2649   en fin de chaîne : la passe d'affichage (IMG:3D3C)

Les gestionnaires ne conservent pas leur point d'arrêt : ils repartent de leur
début à chaque tic, et leur pointeur de pile est rendu tel qu'il était
(`IMG:2675`/`2683`). Seul le fil principal a son `bp-8`.

`MAIN.IO` porte les deux (`+6 = 0x4DC9`, `+0x0A = 0x0321`), `LOGO.IO` le
premier (`+0x0A = 0x0016`) ; `presen`/`preson`/`presti` n'en ont pas.

### V.2 La boîte aux lettres

Le gestionnaire « avant » n'est armé que par le **bit 7** de `bp-0x24`, et un
seul endroit le pose : `IMG:5846`, dans `op_61`.

`op_61 <n> <cible> <arg…>` dépose `n+1` mots dans un **anneau de messages** du
contexte visé — tête d'écriture `bp-0x1C`, tête de lecture `bp-0x1E`, anneau de
`bloc[+0x16]` octets se refermant à `-0x34` — puis arme le gestionnaire. Le
mode `72` (`IMG:5854`) en dépile un et rend `-1` quand la file est vide, en
désarmant le bit 7 ; `op_66` (`IMG:588A`) la vide d'un coup. `op_62`/`op_63`
ferment et rouvrent la boîte (bit 0), `op_64`/`op_65` suspendent et rétablissent
le gestionnaire (bit 1).

C'est le canal par lequel une scène en appelle une autre. Sans lui, chaque
tâche restait bloquée après son premier tableau.

### V.3 Le premier tic doit passer par l'ordonnanceur

`op_42` ne range rien : c'est `IMG:26B2` qui sauve le point atteint. Notre
`op_42` le faisait lui-même, ce qui masquait le fait que le tic 1, exécuté hors
ordonnanceur par le programme hôte, ne sauvait jamais `bp-8` — `MAIN` repartait
de son point d'entrée au tic 2. Tous les tics passent maintenant par
`RunTick`.

### État

`MAIN` n'est plus bloqué : il traverse le logo, la présentation et parvient à
l'écran-titre sans intervention. Le décor de portes s'affiche.

Mais **la durée des scènes est fausse** : le logo ne tient que ~24 tics au lieu
d'une centaine, et l'introduction défile. Les compteurs de temporisation
(`op_2B`) s'égrènent bien à raison d'un par tic — mesuré : un `cède le tic` par
tâche et par tic — donc le rythme se joue ailleurs : le compteur de période
`bp-2` (tout à 1 chez nous) et la cadence du tic elle-même, liée au balayage
vertical par `ss:[0C99]`/`ss:[0C9A]` (`op_67`, `IMG:58B3`), non portée.

---

## W. La VM est vérifiée contre un second interprète : 87 436 instructions sans un écart

Jusqu'ici la seule mesure de justesse était « est-ce que ça ressemble à la
vidéo ». C'est une mesure qui ne dit ni *où* ni *quoi*. Le dossier a maintenant
un étalon.

### La VM d'Ishar s'appelle ALIS, et elle est publique

Silmarils n'a pas écrit un interpréteur par jeu : `START.EXE` est un portage PC
d'**ALIS** — *Actor Language Integrated System* — la machine virtuelle maison
utilisée d'*Ishar* à *Robinson's Requiem*. Les `.IO` du PC sont la compilation
du **même** bytecode que les `.AO` de l'Amiga : jeu d'opcodes identique,
disposition de contexte identique.

Le dépôt `maestun/alis` en donne une réimplémentation en C, avec un mode
listing (`-d`) qui trace chaque opcode franchi. Il tourne sur nos fichiers
d'origine et s'identifie tout seul :

```
Starting Ishar 1 IBM PC (ALIS ver. 2.0)
- script data table count: 60 (0x3c), located at 0x20000
```

C'est un **témoin**, pas une autorité : à chaque désaccord, c'est `START.EXE`
qui tranche. Trois désaccords sont apparus, et les trois lui ont donné tort
(voir plus bas). Sa valeur est ailleurs : il fournit une trace de référence
contre laquelle diffuser la nôtre, pas à pas.

### Les 256 opcodes ont enfin un nom

`OpcodeTable.Names` porte les noms d'origine. Ils confirment, sans les avoir
cherchés, presque tous les acquis des sections précédentes :

| opcode | nom | ce que le dossier en disait |
|---|---|---|
| `45` | `cload` | chargement d'une ressource — §O |
| `40` / `3C` | `clive` / `cwlive` | naissance d'une tâche |
| `3F` / `42` | `csleep` / `cstop` | les deux « yields » — §O |
| `61` | `csend` | l'anneau de messages — §V |
| `62`–`66` | `cscanon`, `cscanoff`, `cinteron`, `cinteroff`, `cscanclr` | les bits 0 et 1 de `bp-0x24` — §V |
| `6A` | `ctiming` | la cadence du tic |
| `4B` / `DD` | `cerasen` / `ccancen` | suppression par priorité — §S |
| `B9` / `BA` | `csputprint` / `cfont` | le texte est fait de sprites — §S |
| `BC` / `BE` | `ctoblack` / `ctopalet` | les deux fondus — §R |

Le contexte d'exécution est confirmé champ par champ : `-0x01` compteur de
période, `-0x02` rechargement, `-0x04` éveil, `-0x08` PC du fil principal,
`-0x0A` pile d'expressions, `-0x14` bloc de script, `-0x1C`/`-0x1E` têtes de
l'anneau, `-0x24` drapeaux. La taille du contexte d'Ishar 1 est **0x34**,
exactement la borne où notre anneau de messages se referme.

### La méthode : deux traces, un seul point de comparaison

Les adresses absolues ne sont pas comparables — chaque interprète a sa
disposition mémoire. Ce qui l'est, c'est la **suite des opcodes franchis**.
`ISHAR_TRACE=<fichier>` la produit de notre côté, `-d` de l'autre, et
`re/tracediff.py` cherche le premier écart.

Deux sources de bruit devaient disparaître avant que la comparaison ait un sens
— toutes deux sont des *entrées*, pas du code :

- **le tirage aléatoire** : `ISHAR_SEED` et `ALIS_SEED` figent la graine. Les
  deux générateurs sont d'ailleurs le même : `graine = graine × 0x7AB7 + 0xF881`,
  puis le mot haut du produit par l'étendue ;
- **la touche** : `MAIN` attend littéralement `while (inkey() == 0) cstop()`.
  `ISHAR_AUTOKEY` et `ALIS_KEYFRAME` l'enfoncent à la même image.

### Le résultat

**87 436 instructions, six scripts — `MAIN.IO`, `logo.io`, `presen.io`,
`preson.io`, `presti.io`, `iboishar.io` — sans un seul écart.** Toute
l'introduction, du premier `cdefsc` à la musique du titre.

### Les défauts que la comparaison a trouvés

Chacun a été confirmé dans `START.EXE` avant d'être corrigé.

**1. L'ordonnanceur relisait la chaîne trop tôt.** `IMG:0263C` lit le maillon
suivant *au sommet* du tour, donc **après** l'exécution de la tâche précédente.
Nous le lisions avant. Conséquence : une tâche créée par `clive` pendant le tic
n'était jamais visitée. `LOGO.IO` naissait à chaque tic sans jamais être
ordonnancée — la première divergence tombait au pas 200.

**2. Une tâche naissait au mauvais endroit de la chaîne.** `IMG:08228` prend
`bp = ss:[0B02]`, l'entrée **en cours d'exécution**, et insère la nouvelle
juste derrière elle. Nous insérions toujours derrière la racine. `presen.IO`
engendrait `preson.IO` qui se retrouvait *devant* elle dans le tour. Corrigé,
la trace passe de 12 321 pas identiques à la totalité.

**3. Le format des blocs-palette était lu à moitié.** Un bloc `0xFE` porte
`[+1] = nombre − 1` et `[+2] = index de départ`. Deux formes coexistent
(`IMG:5A4F`) :

- `[+1] ≠ 0` : `nombre` couleurs sur huit bits depuis `[+4]`, que le DAC ne
  prend que sur six (`shr al,1` deux fois) ;
- `[+1] = 0` : **seize** couleurs au format Atari ST, trois bits par composante,
  deux octets chacune depuis `[+2]` (`IMG:5B1A`). C'est le bloc que le pilote
  EGA copie tel quel en `rep movsw` de 16 mots (`IMG:59C9`).

Nous copiions 768 octets dans tous les cas. Les blocs 61 à 64 de `PRESEN.IO`
font 34 octets : nous versions 734 octets de voisinage dans la palette, d'où les
images violet et vert entre les portes et l'arcade. La palette est en outre
**persistante** : une mise à jour partielle ne doit pas effacer le reste.

`cpalette` (`op_68`) lui-même n'était pas porté — 33 changements de couleurs
jetés sur la seule introduction. C'est l'opcode que la présentation emploie à
chaque tableau ; `ctopalet` ne sert qu'aux deux fondus.

### Les trois erreurs du témoin

Pour mémoire, parce qu'elles disent quoi ne pas croire :

- `sys_get_model()` rend `2000` pour tout PC. `IMG:0F49` mappe le pilote
  détecté (`ss:[2894]` : 2 CGA, 7 Hercules, 3 EGA, **5 VGA**) sur
  `2000 + {0, 1, 2, 4}` : Ishar 1 VGA vaut **2004**. Avec 2000, le témoin
  suivait le chemin CGA du script.
- son test d'existence de fichier est sensible à la casse : sur un système de
  fichiers Unix il concluait que `main.io` n'existait pas.
- `oexistf` et `omodel` mis à part, aucun écart n'a été imputable au témoin.

### Le contrôle des gabarits vient gratuitement avec

Les deux traces portent l'adresse. Quand deux pas consécutifs sont dans le même
script, `pc[k+1] − pc[k]` est la **longueur** de l'instruction *k* — donc son
gabarit de consommation. `tracediff.py` compare ces distances :

```
gabarits : 64209 longueur(s) comparee(s) sur 48 opcode(s) distinct(s)
           tous conformes.
```

C'est le contrôle que `gen_shapes.py` ne sait pas faire — il rate les sauts de
queue vers `IMG:291B` et 37 gabarits sur 256 avaient dû être repris à la main.
« Aucun opcode n'a divergé » devient « les 48 gabarits franchis sont justes ».

### Trois défauts que seule l'image révélait

La trace est aveugle au rendu. Deux erreurs sont restées invisibles jusqu'à ce
qu'on regarde l'écran — et toutes deux se tranchent dans le binaire.

**4. La cadence du tic était deux fois trop rapide.** `IMG:0C51` se cale sur un
début de balayage vertical, programme le canal 0 du PIT en **mode 3** avec le
diviseur `0xFFFF`, laisse passer exactement une trame, puis lit le compteur.
En mode 3 le compteur décroît de **deux** par top : la lecture vaut le double
des tops écoulés, et le `shr ax,1` de `IMG:0C88` la **convertit en tops** — il
ne divise pas la période, comme le dossier l'avait lu. Le diviseur programmé est
donc le nombre de tops d'une trame (moins 100 de marge) :

```
1 193 182 / (17 024 − 100) = 70,5 Hz   — une interruption par trame vidéo
```

C'est la conception d'origine, celle de l'Atari ST où l'unité est le retour de
balayage à 50 Hz : `ctiming` (`op_6A`) ne compte pas des millisecondes mais des
**trames par tic de jeu**. La présentation emploie `ctiming` 4 puis 5, soit 17
puis 14 images par seconde. À 140 Hz elle durait 5 s ; à 70,5 Hz elle en dure
**dix**.

**5. La liste d'affichage était triée à l'envers.** `IMG:4278` est une insertion
triée dans la chaîne `+6`. Le sens se lit à `IMG:04298` : un `jl` fait
**avancer**, un `jg` fait **insérer**. La chaîne est donc en ordre
**décroissant** de profondeur, et le tracé la parcourt de la tête à la queue —
le lointain d'abord, le proche par-dessus. Nous triions en ordre croissant : le
décor, à la profondeur 100, était peint **par-dessus** tout le reste.

Ce que ce seul tri cachait, à la profondeur 50 et 0 :

- le **sorcier encapuchonné** en robe rouge qui lève son bâton devant la grille ;
- l'**éclair** qu'il lance, et l'ouverture des battants ;
- le **titre `ISHAR`** gravé au-dessus du ruisseau.

Autrement dit toute l'introduction, sauf les fonds. Le tri doit aussi être
**stable** : à clés égales l'ordre est celui de la chaîne, et `List.Sort` ne le
préserve pas.

**6. L'écran ne doit pas être effacé entre deux images.** Nous le remettions au
fond à chaque trame avant de retracer toute la liste. L'original ne l'efface
jamais : `draw` (`IMG:3D3C`) travaille en double tampon persistant et ne repeint
que ce qui a bougé.

Le raisonnement qui tranche n'a pas demandé une ligne de désassemblage. À la fin
de l'introduction, `presen` et `presti` meurent : de notre côté comme du sien il
ne reste que **deux** tâches vivantes, `MAIN` et la musique, et aucun sprite. Or
le témoin affiche toujours l'écran-titre. Ce sont donc des **pixels rémanents**,
pas un tracé. Effacer chaque trame rendait l'écran noir dès la fin de la
présentation — et c'est précisément là que nous devions arriver.

Ce qui manque encore de ce mécanisme : l'effacement **sélectif** d'une entité qui
meurt. `killent` ne repeint le fond sous ses sprites que si le drapeau `ferase`
est mis. C'est pourquoi le logo disparaît franchement alors que le titre reste ;
faute de le modéliser, les pixels du logo survivent une trentaine de tics avant
que le tableau suivant les recouvre.

### Contre-épreuve au pixel

Le témoin a été instrumenté pour écrire une image PPM tous les *N* tours
(`ALIS_SHOTS`), en regard de notre `ISHAR_SHOTS`. Sur dix points de contrôle
répartis de l'apparition du sorcier à l'écran-titre :

```
notre tic   440  vs  reference 440 :    119/64000 pixels ecartes (0,19 %)
notre tic   460  vs  reference 460 :      0/64000 pixels ecartes (0,00 %)
notre tic   480 … 860                     0/64000 pixels ecartes (0,00 %)
```

**Zéro pixel d'écart** partout sauf au tic 440, où 0,19 % de l'image diffère —
un sprite en mouvement décalé d'une trame, l'introduction n'étant synchronisée
qu'à la touche injectée. Le rendu 4 bits, 8 bits, la palette, la projection, le
centrage, le miroir et l'ordre de tracé sont donc justes, et pas seulement
« plausibles ».

### La portée exacte de « zéro écart »

Il faut lire ce résultat pour ce qu'il est : **48 opcodes sur 256**, ceux que
l'introduction franchit, sur six scripts. Le monde du jeu en exerce un ensemble
largement disjoint et non vérifié — les opcodes de carte (`cdefmap`, `csetmap`,
`cputmap`, `ctexmap`, `cwalkmap`), les requêtes d'entités par classe
(`cfindcla`, `cnearcla`, `cviewcla`), les fichiers (`cfopen`, `cfreadv`,
`cfwritev` — les sauvegardes), la saisie (`csinput`, `cvinput`).

La bonne nouvelle est que le banc, lui, ne demande rien de plus : une touche
supplémentaire dans `ALIS_KEYFRAME` et `ISHAR_AUTOKEY` pousse les deux
interprètes plus loin, et le même `tracediff.py` tranche. C'est le contrôle le
moins cher qui reste à faire, et c'est là que vivent les 200 autres opcodes.

De même, le tampon persistant n'est validé **que sur l'introduction**, qui en
est le cas le plus favorable : elle est dominée par des fonds opaques plein
écran retracés à chaque image, ce qui masque l'absence d'effacement sélectif.
La vue de jeu, elle, fait bouger de petits sprites sur un fond fixe — il faut
s'y attendre à des traînées tant que `ferase` et les fenêtres sales ne sont pas
portés.

### Ce que la comparaison ne couvre pas

- **Le son** — `cmusic`, `cinstru`, `cding`, `cdelsound` sont, avec `ccancall`
  et `cquality`, les seuls opcodes de l'introduction encore au repli.
- **Les fondus** — `ctoblack` et `ctopalet` s'appliquent d'un coup ; la durée
  est lue et ignorée.
- **L'effacement sélectif** (`ferase`), ci-dessus.
- **Le monde du jeu** — nous nous arrêtons à l'écran-titre, comme convenu.

---

## X. Le clavier et le son : deux périphériques lus dans le binaire

### Le clavier n'utilise pas le BIOS

`START.EXE` détourne l'interruption `09h` et **vide le tampon du BIOS** à chaque
touche (`IMG:010B5` recopie la queue sur la tête de `0040:001A`). Il lit le port
`0x60` lui-même :

```
in  al, 0x60
bl = al & 0x7F ; bx = bl - 1                 ; l'index est le code MOINS UN
enfoncement : cs:[bx+0x31A] = 1 ; al = cs:[bx+0x4BE]
              si al != 0xFE  ->  cs:[0x318] = al
relâchement : cs:[bx+0x31A] = 0 ; si al != 0xFE  ->  cs:[0x318] = 0
```

Deux tables comptent, et elles sont **dans le binaire** : `cs:[0x4BE]` sans
majuscule, `cs:[0x43E]` avec. Elles rendent de l'**ASCII** — `0x1B` pour Échap,
`0x0D` pour Entrée, `0xBB`..`0xC4` pour les touches de fonction. C'est bien cet
espace que le script compare : la boucle du titre teste `inkey == 0x1B`, un
raccourci teste `0x78` (« x »). `0xFE` marque les modificateurs, qui changent
l'état de la touche sans rapporter de code.

La disposition se corrige au démarrage (`IMG:00FDD`) : `0x29` octets recopiés à
l'index `0x0E`, soit les codes `0x0F` à `0x37` — les trois rangées de lettres.
La rangée des chiffres, elle, n'est jamais corrigée et reste française même en
QWERTY : le binaire fait ainsi.

`oshiftkey` (mode `0x74`, `IMG:01431`) n'est pas une table mais un
`int 16h ah=02` masqué par `0x1F` : bit 0 majuscule droite, 1 gauche,
2 contrôle, 3 alternative. Le gestionnaire d'après-tic de `MAIN` teste
`& 0x0C` — contrôle ou alternative. `ojoy` (mode `0x6E`) rend zéro sans manette
(`IMG:013EC`), et `ogetkey` (mode `0x7A`, `IMG:0143C`) attend une touche puis
son relâchement — il fige la VM, ce que nous déléguons à l'hôte pour ne pas
figer la fenêtre.

### `START.STP` : quatorze octets qui décident

Le fichier de réglages porte sept couples. Le défaut est bâti dans
l'exécutable, en `IMG:140EE` : `RBVVSBP1J1M1KA`. Celui livré ici est
`RBVVSAP1J0M1KA`. Le lecteur n'analyse pas des couples, il indexe des positions
fixes — `[5]` le son, `[0x0D]` le clavier.

Le son passe par deux tableaux enchaînés (`IMG:14CA6` puis `IMG:15755`) :

| lettre | `cs:[0x5FC]` | `ss:[0x2890]` | appareil |
|---|---|---|---|
| `I` | 0 | 1 | haut-parleur interne |
| `A` | 1 | 2 | **AdLib** |
| `B` | 2 | 3 | Sound Blaster |
| `G`, `C` | 4 | 3 | le `jmp` de `IMG:15781` saute la branche qui les distinguait |
| `N` | 3 | 0 | aucun |

Ce jeu-ci est donc installé en **AdLib**, et en clavier **AZERTY**.

### Les trois pilotes, et lequel on rend

Chacun mixe les mêmes voix en logiciel — c'est la sortie qui diffère, et elle
diffère franchement :

| appareil | ce qu'il pousse | source |
|---|---|---|
| haut-parleur | **un bit**, bit 1 du port `0x61` | modelé (voir plus bas) |
| AdLib | **six bits**, registre de niveau de l'OPL | `IMG:093B7` |
| Sound Blaster | **huit bits** par DMA, mixés à **12 kHz** | `IMG:0B587`, `ds:[0xD3] = 12000` |

La Sound Blaster n'est pas « de l'AdLib en mieux » : elle porte bien un OPL
compatible pour les tons (`IMG:090E1`, `IMG:09105` écrivent les registres
`0x40`, `0xA0`, `0xB0`), mais les sons numérisés passent par un **pilote chargé
à part** — `lcall 0941:2177`, soit `IMG:0B587` — qui remplit des voix de dix-sept
octets avec un pas en virgule fixe 16.16 (`ss:[0xE18] / [0xD3]` pour la partie
entière) et sort le mélange par DMA. Sa cadence est écrite en clair dans son
segment de données : `[0xD3] = 12000`, valeur dont `IMG:0B31D` tire le diviseur
du PIT (`1 193 180 / 12 000 = 99`).

Rendre à 44 100 Hz sans tenir compte de ces 12 kHz donnerait un son **meilleur**
que celui de la carte, ce qui n'est pas le but : le convertisseur ne reçoit que
douze mille valeurs par seconde, et tout ce qui dépasse 6 kHz revient replié. La
sortie Sound Blaster échantillonne donc et maintient à cette cadence.

Mesuré sur les deux mêmes secondes de musique :

```
Sound Blaster  :  316 niveaux, 10 629 changements/s
AdLib          :   90 niveaux, 17 340 changements/s
haut-parleur   :    2 niveaux, 30 094 changements/s
```

La Sound Blaster a le plus de résolution d'amplitude et la cadence la plus
basse : c'est exactement le compromis que fait le matériel.

**C'est elle que nous rendons par défaut**, et c'est un choix, pas une lecture —
cette installation-ci demande `SA`, donc l'AdLib. `ISHAR_SON` choisit
(`I`, `A`, `B`, `N`), et `S` suit ce que demande `START.STP`. La trace
d'amorçage dit toujours les deux :

```
reglages : clavier Azerty, son Adlib — rendu en SoundBlaster
```

### La touche devient un instrument de mesure

`ISHAR_AUTOKEY` et `ALIS_KEYFRAME` prennent maintenant un **code**, et le même
des deux côtés : celui que le jeu reçoit. Une touche au-delà de l'écran-titre
fait charger `auteur.io` — l'écran de protection — sur les deux interprètes, et
le différentiel tient :

```
reference : 72255 pas, 7 script(s)
AUCUN ECART d'opcode ; 53009 longueurs, 54 opcodes, tous conformes
```

Sept scripts au lieu de six, 54 opcodes au lieu de 48. Une correspondance de
touche fausse se verrait comme un écart d'instruction, à la branche exacte.

### Le son : deux appareils, deux grains

Un bloc de son est de type `0x01` :

```
[0]      type = 0x01
[1]      cadence, en milliers d'échantillons par seconde (IMG:06336 : × 1000)
[2..3]   longueur TOTALE du bloc     (IMG:06318 : moins 0x10 pour le corps)
[0x10..] les échantillons, huit bits NON signés
```

`PRESON.IO` en porte trois, à 8 et 5 kHz. `csound` (`op_9D`, `IMG:062BB`)
consomme cinq opérandes — le bloc, la période, la priorité, un mot, et une
cadence qui prime sur celle du bloc quand elle n'est pas nulle.

Tous les pilotes jouent ces sons — `IMG:087F3` ne refuse que l'appareil 0 —
avec ce dont ils disposent ; le tableau des trois est plus haut.

Une réserve, qu'il faut poser : le six-bits de l'AdLib est **lu** (`IMG:093B7`)
et les douze kilohertz de la Sound Blaster aussi (`ds:[0xD3]`), mais le un-bit
du haut-parleur est **modelé**. Ce qui est établi de ce côté, c'est qu'il joue
bien les sons numérisés et qu'il n'a que le bit 1 du port `0x61`. La boucle qui
pousse chaque octet pour `cs:[0xE940] == 1` n'a pas été retrouvée : si elle
recharge le PIT à chaque échantillon, la résolution réelle avoisine sept bits, et
le timbre serait moins rêche que le nôtre.

Le haut-parleur sait en outre un ton carré, `IMG:08C2E` : canal 2 du PIT en
mode 3, diviseur `[di+0x0A] + 0x64`, donc `1 193 182 / diviseur` hertz.

### Ce que le différentiel a corrigé au passage

`cmusic` (`op_95`) consomme **six** opérandes et non un, bien que son
gestionnaire n'en résolve qu'un. La référence avançait de 15 octets là où notre
lecture n'en prenait que 3 : l'écart tombait à l'instruction suivante. C'est
exactement le genre de faute que le contrôle des gabarits attrape et qu'une
capture d'écran ne montre jamais.

### Ce qui reste

- **La musique.** `IBOISHAR.IO` porte dix blocs de type `0x02` et trois de type
  `0x04` ; `cmusic` teste ce type et branche (`IMG:0622B`). Le format n'est pas
  décodé, et la banque de timbres FM que `cinstru` charge — dix timbres, `0`
  à `9`, dans l'introduction — n'est pas portée. Les opérandes sont consommés
  justement, donc rien ne dérive.
- **Le synthétiseur FM** de l'OPL2 lui-même, pour cette musique.
- **Les cinq voies** du pilote Sound Blaster (`IMG:0B587` indexe des entrées de
  dix-sept octets), là où nous n'en avons qu'une pour les bruitages.
- **La programmation du DMA elle-même** (ports `0x0A`, `0x0B`, `0x0C`, `0x83`),
  non lue : ce qui est établi, c'est le pas de ré-échantillonnage, la cadence et
  la largeur de la sortie, pas la mécanique du transfert.
- **Le ton FM.** `cding` produit un carré du PIT sur le haut-parleur, mais une
  note de l'OPL sur les deux autres cartes — `IMG:090E1` pose le niveau
  (registre `0x40`), `IMG:09105` la hauteur (registres `0xA0`/`0xB0`), depuis le
  même champ `[di+0x0A]`. Ce chemin n'est pas porté ; `cding` reste au repli.
- **Les cinq voies.** `IMG:08805` arbitre la priorité d'un son nouveau contre
  cinq voies (`cs:[0xDEAE]` et suivantes, espacées de `0x10`). Nous n'en avons
  qu'une, et le dernier son demandé l'emporte — un arbitrage inventé aurait été
  pire qu'aucun.

---

## Y. La musique : ce n'est pas de la synthèse FM, c'est un module de traqueur

### Le contresens que « version AdLib » invite à faire

On attend d'une musique AdLib qu'elle soit de la synthèse FM, et de `cinstru`
qu'il charge des timbres à deux opérateurs. C'est faux ici, et les données le
disent d'elles-mêmes : les dix blocs que `cinstru` range dans `IBOISHAR.IO` font
3 à 16 kilo-octets et portent `[+1] = 0x0A`. Ce sont des **échantillons
numérisés à 10 kHz**, avec points de bouclage.

Les deux sources concordent, et c'est ce qui emporte l'affaire :

- `START.EXE`, en `IMG:0871A`, parcourt les trente-deux timbres et ne bascule
  sur un autre chemin que si **trois au moins** sont de type 6 ;
- le second interprète fait exactement le même test (`2 < opl2inst`), et range
  le type 5 pour le générateur de l'Atari, le 6 pour l'OPL2.

Les timbres d'Ishar sont de type **2**. Ni l'un ni l'autre : le lecteur **mixe
quatre voies d'échantillons en logiciel**, et la carte ne sert que de
convertisseur — la diffusion se fait par le registre de niveau de l'OPL
(`IMG:093B7`), c'est-à-dire sur six bits.

### Le format, établi et vérifié

Un timbre, type `0x02` :

```
[0]      type = 0x02
[1]      cadence nominale, en milliers (0x0A)
[2..3]   longueur, en ÉCHANTILLONS      (IMG:061E3 : `mov cx, [di+2]`, un mot)
[6..7]   0 = huit bits signés, sinon quatre bits empaquetés
[8..0B]  début de boucle        [0C..0F] fin de boucle
[0x10..] les échantillons
```

**Deux erreurs y étaient, et elles s'entendaient.** Le §Y d'origine annonçait
« huit bits signés » : c'est faux pour huit timbres sur dix.

*Quatre bits, pas huit.* Le silence au début d'un timbre s'écrit `78 78 78 78` —
en quartets, 7, 8, 7, 8, les deux valeurs qui encadrent le centre ; en octets ce
serait un carré à pleine amplitude. Au milieu d'un son, `ba a9 64 33 24 6b bc a8`
donne 11, 10, 10, 9, 6, 4, 3, 3, 2, 4, 6, 11, 11, 12, 10, 8 — une oscillation
lisse. Mesurée sur les dix timbres, la part d'énergie sous 1 kHz passe de 17-38 %
en octets à **86-96 %** en quartets. Neuf sur dix tranchent dans le même sens ;
le dixième a `[+6] = 0`, et c'est ce champ qui distingue les deux formats.

*La longueur compte des échantillons, pas des octets.* La structure du timbre 1
le montre : sur 12 234 échantillons annoncés, la mesure trouve 12 230 quartets de
son réel — puis, si l'on lit deux fois plus loin, autant de zéros. Lire la
longueur comme un compte d'octets faisait donc jouer douze mille zéros après
chaque timbre, soit une valeur tenue à −0,94 de pleine échelle. La composante
continue du mélange atteignait **−4 770** sur ±24 000.

Corrigés, sur le même passage : continu **−450** au lieu de −4 770, et la part
au-dessus de 6 kHz tombe de 22 % à 7 %.

Une partition, type `0x04`, à partir de **`bloc + 6`** (`IMG:0623C` : `add di, 6`) :

```
[0]        nombre de motifs
[1]        (ignoré)
[2..0x85]  la liste d'ordre
[0x86..]   les motifs, 0x400 octets = 64 lignes de 0x10 = 4 voies de 4 octets
```

Une case de voie, en **gros-boutiste** — les modules ont été composés sur Atari
et livrés tels quels, même en version PC :

```
mot[0]   période (12 bits) ; le bit 12 est le bit haut du timbre
octet[2] quartet haut = timbre, quartet bas = commande
octet[3] paramètre
```

Trois contrôles ont précédé la première ligne de code, et chacun aurait pu faire
échouer le portage en silence :

1. **L'ordre des octets.** Sur le premier motif, les 61 périodes non nulles
   tombent **toutes** dans `1..0x357` lues en gros-boutiste, et **aucune** dans
   l'autre sens. La borne `0x357` n'est pas un choix : c'est la taille de la
   table de fréquences.
2. **La formule d'adresse.** `0x86 + n × 0x400` donne 13 452 pour treize motifs
   et 3 212 pour trois — à seize octets près de la taille réelle des deux blocs,
   le même résidu dans les deux cas.
3. **Le signe des échantillons.** La courbe `0a 08 06 03 ff fb f7 f3` ne
   traverse zéro qu'en lecture signée ; non signée elle sauterait de 3 à 255.
   Ce contrôle a aussi corrigé `csound`, que §X lisait de travers. Il valait
   pour les blocs de **bruitage** (type `0x01`) ; je l'ai étendu à tort aux
   timbres de musique (type `0x02`), qui sont un autre format — voir plus haut.

### La cadence du lecteur n'est pas celle de la machine

`mutaloop = 0x3E7 / (50000 / fréquence) + 1` : à 44 100 Hz cela fait 882
échantillons, soit exactement **50 Hz** — le retour de balayage de l'Atari. Le
séquenceur ne bat donc pas au tic de la VM, qui est à 70,5 Hz et change avec
`ctiming`. L'accrocher au tic aurait donné un tempo faux *et* dérivant.

La hauteur vient de `pas = (50000 / fréquence) × 0x48D378 / période / 65536`.
La constante `0x48D378` vaut 4 772 728, soit **exactement quatre fois l'horloge
du PIT**.

### Ce que la mesure dit : comparer les notes, pas le son

Le premier réflexe a été de graver les deux mélanges et de corréler les
enveloppes. Ça n'a rien donné de concluant : 0,70 au décalage zéro sur les huit
premières secondes, puis 0,19 à 0,38 sur les huit fenêtres suivantes, avec un
décalage qui oscille entre +0,81 s et −1,49 s. Une erreur de tempo dériverait
**dans un sens** ; une oscillation ressemble à un corrélateur qui s'accroche à
la mauvaise répétition d'un passage répétitif. La mesure était mauvaise, pas le
lecteur — et ajouter les effets n'a pas déplacé un chiffre, ce qui aurait dû
suffire à en douter.

La bonne mesure ne passe pas par l'audio. Les deux interprètes journalisent
leurs **évènements de notes** — motif, ligne, voie, période, timbre, commande,
paramètre (`ISHAR_NOTES` et `ALIS_NOTES`) — et on compare les journaux. C'est
immunisé contre le ré-échantillonnage, l'ordre d'écrêtage, la structure du
mélangeur et la gigue de capture temps réel, c'est-à-dire contre tout ce qui
rendait la corrélation inutile.

```
3008 évènements de notes — AUCUN ÉCART
```

752 lignes lues, quatre voies, sur treize motifs : même ordre, mêmes lignes,
mêmes périodes, mêmes timbres, mêmes commandes. **Le séquenceur est exact.**
Ce qui resterait d'audible tient au mélangeur, plus au séquenceur.

Le tempo se contrôle par le calcul, et il tombe juste : 797 lignes en 83,5 s
font **0,105 s par ligne**, quand l'enveloppe de la référence bat à 0,104 s.
Le morceau du titre tient les quatre voies pendant plus de quatre-vingt-dix
secondes, jusqu'au douzième motif sur treize.

### Les effets : 700 applications, et c'est le bon compte

700 semblait peu. Le décompte fait sur le journal des notes le confirme
pourtant : la seule commande **continue** que ce morceau emploie est `0xA`, le
glissando de volume, sur 140 lignes — à cinq tics par ligne, exactement 700. Les
autres commandes présentes (`0xC` volume, `0xF` vitesse, `0xD` fin de motif)
sont ponctuelles et n'agissent qu'à la lecture de la ligne. C'est pourquoi les
porter n'a rien changé à l'oreille : leurs pas valent une unité de volume.

### Deux fautes que la mesure a débusquées

**La durée est signée.** `muduree` négatif ne se décrémente jamais
(`if (muduree > 0) muduree--`) : le morceau tient alors indéfiniment. Traiter la
valeur comme non signée envoyait la musique en fondu au bout de quelques
secondes.

**`cdelmusic` n'arrête pas, il éteint.** Son opérande est une **durée de
fondu**, en tics de 50 Hz — l'introduction s'en sert avec 50, soit une seconde.
Couper sec faisait disparaître le morceau d'un coup.

### Le grain s'applique au mélange, pas à une voix

Le pilote mélange tout en logiciel puis pousse le résultat à l'appareil. La
quantification est donc celle du **mélange entier** :

```
Sound Blaster  : 316 niveaux distincts sur deux secondes de musique
AdLib          :  90 niveaux distincts
haut-parleur   :   2 niveaux distincts
```

Ne quantifier qu'une voix laissait les deux appareils rendre la musique de façon
rigoureusement identique — ce qui aurait dû sauter aux yeux plus tôt.

### Ce que le témoin ne peut pas arbitrer

Il faut le dire, parce que ça borne tout ce qui précède : **le second interprète
ne joue pas les mêmes timbres que nous**. Instrumenté pour journaliser les octets
qu'il donne à son mélangeur, il rend `00 ff fe ff 00 01 00 ff fe 00 01 00 ff fe
ff 00 01 00 ff fd fc fb fe ff 01 00 03 02 01 00 01 00 ff fe fc fe fd` — trente-
sept octets consécutifs qui ne figurent **dans aucun `.IO` du jeu**, et une
longueur (`0x0C01`) qui ne correspond à aucun bloc de `IBOISHAR`. Sa partition
est pourtant la bonne, aux 3 008 évènements près.

Conséquence : sur le timbre, il n'y a pas d'oracle. La partition se vérifie
contre lui, le rendu ne se vérifie que contre les données et l'oreille. La
comparaison spectrale reste indicative — et elle indique qu'après correction
notre rendu est de la même famille que le sien aux vingt premières secondes, mais
plus brillant ensuite. Cet écart-là n'est pas clos.

### Le timbre 3, et ce qu'il laisse ouvert

Après correction, notre rendu reste plus brillant que celui du témoin sur les
derniers motifs — 27 % d'énergie au-dessus de 6 kHz contre 5,6 %. `ISHAR_MUET`
remplace un timbre par du silence sans le retirer de la table, et désigne le
coupable sans ambiguïté : **le timbre 3**. Seul, il fait 53 % au-dessus de
6 kHz ; muet, l'écart s'effondre.

Mesuré à sa vraie longueur, ce timbre porte 2,1 % d'énergie sous 1 kHz, 57,7 %
entre 3 et 5 kHz, et un écart-type de 94,7 sur ±120. C'est du **bruit à pleine
amplitude**. Six lectures ont été essayées — quartets poids fort, quartets poids
faible, octets signés, octets non signés, et les deux variantes en différences —
aucune ne le rend mélodique ; les variantes en différences dérivent de plusieurs
milliers, ce qui les élimine. Le timbre 5 se comporte pareil.

Deux explications tiennent, et la mesure ne les départage pas :

1. ce sont des **percussions**, et notre rendu leur est fidèle — le morceau les
   emploie toujours à volume plein (64), trois à six fois par motif, ce qui
   cadre avec une caisse claire ;
2. il existe un **troisième format** que ce dossier n'a pas trouvé.

Le témoin ne peut pas trancher : il ne lit pas les mêmes timbres (voir plus bas).
Tant que ce point n'est pas clos, **la musique n'est pas déclarée juste** — sa
partition l'est, son timbre non.

### Ce qui reste

- **Le timbre 3 et le timbre 5**, ci-dessus.
- **Le timbre 7**, seul avec le 5 à porter `[+6] = 0` : la règle tirée de ce
  champ n'a que deux cas pour la soutenir.
- **Les effets par voie non portés** : `0x4` (vibrato), `0x7` (trémolo), `0xE`
  (les commandes étendues). Les quatre continus — glissandos de hauteur, de
  volume et vers la note — le sont.
- **Le mode « chip »** (`mv2_chiprout`, timbres de type 5) et le **vrai chemin
  OPL2** (type 6), qu'Ishar 1 n'emploie pas mais que d'autres jeux ALIS oui.
- **Les cinq voies de bruitage** (`IMG:08805`), dont nous n'avons qu'une.
- **`csetvolum` en cours de morceau.** `IMG:060E5` écrit dans `ss:[0xCDB]`, la
  case même que remplit le deuxième opérande de `cmusic` : c'est donc le volume
  de la musique, et `ss:[0xDFE]` celui des bruitages. Les deux voies sont
  portées séparément, mais aucun script de l'introduction n'appelle
  `csetvolum` — la chose est écrite, pas éprouvée.

---

## Z. Couverture des 256 opcodes : trois choses différentes

« Couvert » recouvre trois propriétés qu'il ne faut pas confondre, sous peine de
fausse assurance. `re/couverture.py` les sépare et les compte.

| | ce que c'est | où on en est |
|---|---|---|
| **gabarit** | ce que l'opcode prend au flux | 256/256 lus, **aucune erreur connue** |
| **effet** | ce qu'il fait | 115 portés, 133 au repli, 8 non-opérations |
| **preuve** | le gabarit est-il *vérifié* ou seulement *lu* ? | 66 vérifiés par exécution |

Le gabarit est la propriété **critique** : s'y tromper désynchronise tout ce qui
suit sans rien faire planter — le programme continue sur des octets qui ne sont
plus les siens. L'effet, lui, ne dérive pas : il manque.

### Les huit non-opérations sont réelles

`00`, `36 cclock`, `37`, `8B`, `B2 casleepfar`, `B3 casleepon`, `B4 casleepoff`,
`B5 crunfilm` : les huit entrées de la table de répartition pointent **toutes**
sur `IMG:26F9`, un `ret` nu. Ce n'est pas une lecture ratée du générateur — le
portage PC les a bel et bien vidées, là où le second interprète les implémente
pour les versions 68000. C'était la vérification la moins chère et le pire
défaut possible : un opcode réel pris pour une non-opération ne consomme rien,
et le flux dérive à l'instant même.

### `re/gabarits.py` — l'analyseur qui suit les sauts de queue

Le générateur d'origine comptait les lectures d'un gestionnaire mais s'arrêtait
au premier saut. Le nouvel analyseur suit les sauts inconditionnels, reconnaît
les six points d'entrée du décodeur d'expressions, le lecteur de destination
(`IMG:291B`), et deux choses que le compte naïf manquait :

- **`rep movsb`** avance le pointeur de bytecode de `cx` octets. C'est ainsi que
  `cdefworld` en prend sept — un mot puis cinq — là où on n'en voyait que deux.
- **les sous-routines déléguées** : `IMG:48CC` lit un opérande pour le compte de
  `cwlive` et `cwmov`. La récursion est volontairement limitée à celles-là :
  dans une sous-routine quelconque, `si` sert à tout autre chose, et suivre ses
  `lodsb` sur-compte le gabarit.

Confronté aux 256 : **quatre désaccords seulement**, tous sur des opcodes portés
dont c'est le code qui décide (le gabarit du tableau n'y est pas lu), et tous
les quatre déjà prouvés par le différentiel. Quarante-huit autres portent sur
des analyses incomplètes — gestionnaires à branches ou à boucle — dont le
résultat n'est qu'un minorant, sans valeur de preuve.

### Une famille entière était fausse

La confrontation a révélé un défaut de groupe, et pas un accident isolé. Les
opcodes d'interrogation d'entités — `0x53`–`0x60`, `0x8E`, `0x8F`, `0x9C`,
`0xA5`, `0xCA`–`0xCC`, `0xE1` — partagent une même queue : leur boucle de
recherche se termine en `IMG:5349` par `pop si` puis `jmp 0x4BC4`, le lecteur de
destination. Six d'entre eux codaient cette queue en `d1`, ce qui n'est juste
que si la destination tient sur un seul octet. Elle peut en prendre plus, et le
flux glissait alors — sur une famille qui ne sert qu'au monde du jeu, c'est-à-dire
exactement là où nous n'avions pas encore mis les pieds.

Corrigés : `5B`, `5D`, `5E`, `9C`, `CB`, `CC`.

### `cfopen` avait deux chemins et nous n'en lisions qu'un

`IMG:06383` teste le premier octet. À `0xFF` le gestionnaire saute en
`IMG:06390`, qui fait `add si,1` **puis deux appels au décodeur**. Nous ne
consommions que l'octet : deux opérandes restaient dans le flux, et tout ce qui
suit glissait. C'est l'opcode des sauvegardes — il n'a jamais été franchi, et
l'erreur attendait la première partie sauvée.

### Les trois derniers effets perdus

`cding` (`6D`), `cquality` (`D5`) et `ccancall` (`DC`) étaient les seuls opcodes
que le jeu **exécute** en perdant leur effet. Portés :

- `cding` : quatre opérandes — priorité, volume, fréquence, durée ; une durée
  nulle ne joue rien (`IMG:5ED0`). La fréquence est un diviseur du canal 2 du
  PIT, auquel le pilote ajoute `0x64` (`IMG:08C35`), et le volume décroît
  linéairement sur la durée.
- `ccancall` : efface tout ce que le script a posé sans le tuer — même corps que
  la fin de tâche, sans le déchaînement de l'entrée d'objet.
- `cquality` : le niveau de détail demandé ; rien ne le lit encore.

**Plus aucun opcode franchi ne perd son effet.**

### Le mur n'était pas la protection — c'était un menu

La couverture par exécution plafonnait à 58 opcodes, et `auteur.IO` semblait être
l'écran de protection. Il ne l'est pas : c'est l'écran des **auteurs**, que MAIN
affiche puis tue (`cblast`) dès qu'une touche arrive.

Le vrai mur était ailleurs, et il s'est nommé lui-même. La trace montrait
`op_2F cswitch2 table (13) : -36 hors de [0,3]`. Or 13 est le code d'Entrée
(`0x0D`) et 13 − 49 = −36 : **la table part de `'1'`** (0x31), et elle a quatre
entrées. C'est un menu à quatre choix, et nous lui envoyions Entrée.

Avec `ISHAR_AUTOKEY=…:0x31`, le jeu s'ouvre : `param.io`, puis `plaine.io`,
`arbre.io`, `lacustre.io`, `gerdep.io`, `frise.io`, `souris.io`, et les
personnages — `buste.IO`, `orc.IO`, `wardog.IO`, `barbare.IO`, `kiriela.IO`,
`azal.IO`. **Vingt-trois scripts** côté témoin, deux millions de pas.

Le différentiel tient sur **24 200 pas** dans `param.io`, l'écran des options,
avant de diverger sur un mode de rangement en table (`smaintc`) que nous
décodons autrement. C'est la piste suivante, et elle est nette.

### Ce que l'ouverture a révélé

Huit opcodes nouveaux, dont deux de **contrôle de flot** qui ne faisaient rien :

- **`cstart`** (`30`/`31`/`32`) n'est pas un `cjsr`. Il n'y a qu'une seule
  adresse de retour en attente, retenue par son emplacement dans la pile de la
  tâche (`bp-0x0C`, zéro = aucune) ; un second `cstart` alors que la première
  est en cours ne rempile pas. Et depuis un **gestionnaire**, le point de reprise
  qu'il écrit n'est pas le sien mais celui du **fil principal** (`bp-8`), qu'il
  redirige avant de réveiller la tâche : c'est ainsi qu'un superviseur fait
  avancer sa scène. `cleave` (`33`) est son retour, et se comporte en `cret`
  quand aucune case n'est retenue.
- **`cswitch1`** (`2E`) est une table **triée** : quatre octets par entrée, une
  clé puis un déplacement. Le tri sert — dès qu'une clé dépasse la valeur
  cherchée, le gestionnaire abandonne et saute le reste. Ne pas brancher laissait
  le script prendre le chemin par défaut.

Et **`cfopen` franchit ses deux branches** — dont celle à `0xFF` que ce même
tour venait de corriger. Sans ce correctif, le flux dérivait là, au premier
fichier ouvert. Le jeu y lit `TAB1.FIC` : 361 octets sur 361, lus.

### Ce qui borne la suite maintenant

Trois opcodes seulement s'exécutent encore sans effet : `cerasall`, `cdefmouse`,
et la branche de `cfopen` qui **construit** son nom de fichier à partir de
l'accumulateur de chaînes — celle des sauvegardes (`CONT1.FIC`, `EN1.FIC`).

La protection par le manuel, elle, n'a pas encore été rencontrée. Les codes en
sont connus (`P4L1M7 BEGAN`, `P6L2M7 LEFT`, …) et attendent la saisie de texte.

## AA. Le monde du jeu passe en entier : 9 114 588 pas, 23 scripts, zéro écart

Le §Z laissait le différentiel à **24 200 pas** dans `param.io`. Il couvre
maintenant **toute la trace du témoin** — vingt-trois scripts, de `MAIN.IO`
jusqu'à `souris.io` et les personnages. Deux passes du témoin, l'une de 200
secondes (2 230 374 pas), l'autre de 900 (**9 114 588 pas**) : aucun écart ni
sur l'une ni sur l'autre. Notre exécution va bien au delà — 15 456 529 pas sur
20 000 tics, sans arrêt.

### Les commandes exactes

Elles sont notées ici parce que la position de la touche est une **entrée** :
la changer déplace le premier écart sans que rien n'ait bougé dans la VM.

```
# le témoin — 400, 700, … 1900
cd /tmp/ishar-data && ALIS_NOTES=/dev/null \
  ALIS_KEYFRAME=$(python3 -c "print(','.join(f'{t}:0x31' for t in range(400,2000,300)))") \
  ALIS_SEED=4660 SDL_VIDEODRIVER=dummy SDL_AUDIODRIVER=dummy \
  timeout 200 /tmp/alis/b/alis -m -d /tmp/ishar-data > /tmp/alis-jeu.txt 2>&1

# nous — les mêmes, décalées d'un tic (le tic 1 précède la première image)
KEYS=$(python3 -c "print(','.join(f'{t}:0x31' for t in range(401,2000,300)))")
ISHAR_SEED=4660 ISHAR_AUTOKEY=$KEYS ISHAR_TRACE=/tmp/nous.txt \
  dotnet run --project Ishar -- --boot Ishar/master/Ishar/MAIN.IO --frames 20000

python3 Ishar/master/re/tracediff.py /tmp/alis-jeu.txt /tmp/nous.txt
```

Une touche de trop suffit à tout fausser : une passe avec
`range(401,6000,300)` a produit un « écart » au pas 965 651, dans `souris.io`,
sur un `oinkey` qui rendait `0x31` chez nous et `0` chez le témoin. Ce n'était
pas la VM — c'était la sixième pression, que le témoin n'avait jamais reçue.

### Quatre défauts, trouvés dans cet ordre

**1. `clistent` ne faisait rien** (`IMG:51AF`). C'est la requête la plus simple
de la famille : aucun critère, elle range **toute la chaîne d'objets** à partir
du maillon suivant la racine. `encont.io` s'en sert pour balayer les
rencontres ; sans elle, `csuccent` rendait encore le résultat du `cfindtyp`
précédent et la boucle tournait une fois au lieu de trois.

**2. Toute la famille collectait trop.** `ss:[0C96]` est un drapeau d'un octet,
posé par le seul `callentity` (`67`, `IMG:570B`), remis à zéro à chaque tour de
tâche (`IMG:0264F`) **et par la requête qui le consomme**. Sans lui,
`cfindtyp` s'arrête à son premier résultat (`IMG:5146`) et `cneartyp` ne garde
que le plus proche — sa table ne fait alors qu'une case, pré-remplie du couple
sentinelle `FFFF`/`7FFF` (`IMG:5380`). Nous les gardions tous, toujours.

Portés avec : `cpredent` (`58`, le curseur recule), `crstent` (`60`, il
rembobine), `cmatent` (`E1`, la valeur jumelle rangée en `+0x100`).

**3. Les `.FIC` sont gros-boutistes.** C'est le défaut le plus instructif du
lot. `encont.io` calculait `table[28] − octet` et trouvait **3 829** là où le
témoin trouvait **4**. Les octets 56–57 de `EN1.FIC` sont `00 0F` : lus en
petit-boutiste, `0x0F00` = 3 840 ; en gros-boutiste, 15. Et 15 − 11 = 4.

Le binaire le dit sans ambiguïté :

```
IMG:06427   cmp byte ptr [si-2], 2      ; la taille d'un élément de la variable
IMG:06433   lodsw / xchg ah,al / stosw  ; retourne tout le tampon
```

`cfreadb` **retourne les mots après lecture**, et seulement si la variable de
destination est un tableau de mots — ce que dit l'octet de taille rangé en
`variable − 2`, le voisin de l'octet de dimensions du §Z. `cfwriteb` retourne
avant d'écrire puis remet en place (`IMG:0645E`, `IMG:06485`) : le tampon *est*
la variable, il faut la rendre intacte.

Ces fichiers portent des dates de 1986–87. Ils viennent du 68000 ; le portage PC
ne les a pas convertis, il les retourne à chaque lecture.

**4. `oprnd` — le tirage reproductible** (`mode 70`, `IMG:6DE2`). Ce n'est pas
`ornd` : il ne touche pas à la graine globale. La sienne est **dépilée de la
pile d'expression** — la même que `opushacc` (`IMG:7140` empile, `IMG:7147` et
`IMG:6DE2` dépilent) — tournée de six bits à droite avant le pas du générateur,
et **rien n'est rangé en retour**. La même graine rend donc toujours le même
tirage : c'est ce qui donne à une case de carte un décor stable d'un passage à
l'autre, sans avoir à le mémoriser.

### Le clavier n'a pas de défaut, et le menu des langues veut le pavé numérique

Le blocage sur l'écran des langues n'en est pas un. L'ISR d'origine ne lit
**qu'une seule** des deux tables de traduction :

```
IMG:01090   mov al, byte ptr cs:[bx + 0x4be]   ; enfoncement
IMG:010A6   mov al, byte ptr cs:[bx + 0x4be]   ; relâchement
```

`cs:[0x43E]`, la table avec majuscule, est bien remplie au démarrage
(`IMG:01034`) et **jamais lue** : les deux seuls octets `3E 04` du code sont
celui-là et une donnée. La recherche est exhaustive, pas indicative.

Or la rangée des chiffres reste **française dans les trois dispositions** — le
correctif de disposition ne recopie que `0x29` octets à partir de l'index
`0x0E`, c'est-à-dire les lettres. La touche « 1 » donne donc `&`, quel que soit
le réglage de `START.STP`.

Un menu qui compare à `'1'` (`cswitch2`, table à quatre entrées partant de
`0x31`) attend le **pavé numérique** : code d'analyse `0x4F`, index `0x4E`,
caractère `0x31`. C'est d'ailleurs ce que le banc d'essai enfonce depuis le
début — `CodeAnalysePour(0x31)` ne trouve que cette touche-là.

`dotnet run --project Ishar -- --clavier <répertoire>` le montre en trois
lignes, et `ISHAR_CLAVIER=1` journalise chaque touche du jeu en direct.

### Les huit derniers effets perdus, et deux opcodes que le PC a vidés

Le différentiel une fois à zéro, il restait huit opcodes que le jeu **exécute**
en perdant leur effet. Tous les huit écrivent un champ du contexte, et le
binaire les décrit en trois lignes chacun :

| opcode | `IMG:` | ce qu'il écrit |
|---|---|---|
| `4C cset` / `4D cmov` | `3B86` / `3B9C` | `bp+0`, `bp+2`, `bp+4` — x, y, z |
| `51 cforme` / `52 cdelforme` | `48B5` / `48BD` | `bp-0x1A`, un mot (`-1` = aucune) |
| `83 clinking` | `3678` | `bp-0x2A`, un mot |
| `9F credon` / `A0 credoff` | `368F` / `3695` | `bp-0x25`, un octet (`0` / `0xFF`) |
| `CF cordspr` | `36C8` | `bp-0x2B`, un octet |
| `84 cmouson` / `85 cmousoff` | `660D` / `662E` | `ss:[0CB1]`, `ss:[0CB2]` |
| `87 cdefmouse` | `665C` | le bloc du dessin de pointeur |

`cset` et `cmov` **alternent** évaluation et rangement — `call 69A6` puis
`mov es:[bp],dx`, puis le suivant. Tout évaluer d'abord ferait lire à la
deuxième expression un `x` qui n'a pas encore changé.

Et deux opcodes que le portage PC a **vidés sans les rendre nuls** :
`clinepalet` (`D8`, `IMG:58CE`) et `cxyscroll` (`82`, `IMG:67AE`) évaluent
leurs deux opérandes et rendent la main. Ce ne sont pas des non-opérations —
leur gabarit compte pour deux expressions — mais ils ne font rien. Les nommer
évite de les compter comme des effets perdus.

Vérification qu'ils s'exécutent bien : chaque nouveau gestionnaire écrit son
propre libellé dans la trace, et huit des treize apparaissent —
`op_4C position (0, 0, 199)`, `op_51 forme 3`, `op_83 chainage 6`,
`op_84 pointeur visible`, `op_87 pointeur bloc 0`, `op_A0 reduction coupee`,
`op_CF ordre 129`, `op_D8 (126, 2)`. Les cinq autres ne sont pas franchis dans
cette exécution, et leur gabarit reste *lu*, pas *vérifié* : le dossier ne
prétend pas mieux.

### État de la couverture

| | où on en est |
|---|---|
| effet | **138 portés**, 110 au repli, 8 non-opérations |
| gabarit | 256/256 lus, **78 vérifiés par exécution** |
| différentiel | 9 114 588 pas, 23 scripts, **0 écart** — le témoin est épuisé |

**Plus aucun opcode franchi ne perd son effet.**

Le dernier à le paraître était un artefact de mesure : `couverture.py` déduit
« porté » d'un `case` dans `Advance`, et `cfopen` est le seul opcode branché
*avant* le switch — sa forme dépend du premier octet du flux, pas de son
numéro. Le script reconnaît maintenant aussi cette forme.

### `tracediff.py` diffuse au fil de l'eau

Les traces se comptent désormais en gigaoctets — 770 Mo pour 6,7 millions de
pas du côté témoin. Tout charger en mémoire n'était plus tenable : le
comparateur est devenu un générateur, avec une fenêtre glissante de huit pas
pour le contexte d'un écart et un contrôle de gabarits incrémental. Les
chiffres sont identiques à ceux de l'ancienne version sur le même couple.

---

## AB. Deux défauts que le différentiel ne pouvait pas voir

Le différentiel compare la **suite des opcodes**. Un défaut qui n'en change pas
l'ordre lui est invisible, même s'il vide l'écran de la moitié de son texte.
Deux tels défauts se cachaient dans le monde du jeu, et il a fallu comparer les
**images** pour les trouver.

### Comparer des images sans palette commune

Les deux interprètes n'étendent pas de la même façon les six bits du DAC VGA en
huit. Sur un plein écran, **52 111 pixels sur 52 842 différaient d'au plus 3**
— c'est-à-dire pas du tout, à la marge de conversion près. Les 731 qui
restaient étaient le vrai sujet. Le critère est donc « écart supérieur à 4 sur
au moins une composante » : en deçà, c'est le quantum du convertisseur.

### 1. Le pointeur lointain d'un glyphe prenait le mauvais segment

`IMG:3A4A` rend un couple : `bx` = l'offset de l'entrée de table, `ax` = **le
segment du bloc qu'il vient d'ouvrir**. Et ce bloc est celui de la tâche, ou
celui de la **racine** quand `ss:[0C15]` est posé (`IMG:3A6F` : `bp = ss:[0BF6]`).

Nous prenions toujours le segment de la tâche. Pour une entité ordinaire les
deux coïncident et rien ne paraît. Pour un **glyphe de texte**, l'entrée vient
de la table de `MAIN` alors que le segment venait du script courant : le
pointeur se coupait en deux, et sa relecture tombait un multiple de `0x10000`
plus loin.

Conséquence : **tout texte imprimé par une tâche autre que la racine existait,
occupait son enregistrement d'affichage, et ne se dessinait jamais.** Rien ne le
signalait — le tracé se contente de sauter un enregistrement dont le sprite ne
se résout pas. Le menu des langues, imprimé par `MAIN`, s'affichait ; le nom du
personnage dans le bandeau, imprimé par `frise.io`, non.

C'est ce qu'ajoute `Machine.RecordsMuets()` : la liste des enregistrements que
`ResolveSprite` refuse. La différence entre « l'entité n'a pas été créée » et
« elle l'a été mais on ne sait pas la dessiner » n'était mesurée nulle part.

### 2. Un tableau de chaînes a son pas dans la variable

Le décodeur a **trois** indexeurs, pas deux :

| | pas | modes |
|---|---|---|
| `IMG:06C2E` | 1, figé (`add ax,dx`) | `0E`, `1A`, `26`, `32` — octets |
| `IMG:06C5B` | 2, figé (`add dx,dx`) | `10`, `1C`, `28`, `34` — mots |
| **`IMG:06C8A`** | **`es:[var-2]`, lu** (`mov al,es:[di]` / `mul dx`) | `0C`, `18`, `24`, `30` — **chaînes** |

Une chaîne n'a pas de taille universelle : c'est le compilateur qui range la
sienne dans l'octet `var-2`, le voisin de l'octet de dimensions du §Z. Nous
passions 1 pour ces modes-là, si bien que l'index tombait **au caractère près
au lieu de la chaîne près** : le nom du deuxième personnage devenait la deuxième
lettre du premier. La trace disait `csputprint texte « Z » (1 glyphe)` là où le
témoin disait `odirp 0xac ["ARAMIR"]`.

Les quatre modes sont corrigés d'après le binaire ; **un seul est prouvé par
l'exécution**. Le mode `24` l'est deux fois — en lecture par le nom qui
s'affiche, en rangement par le `globChaine[@` de la trace. Les modes `0C`, `18`
et `30` ne sont franchis nulle part dans les vingt-trois scripts parcourus :
leur correction est *lue*, pas *vérifiée*, et le dossier ne prétend pas
autrement.

### Ce que la comparaison au pixel donne maintenant

Trente et un points de contrôle, du premier tic à la plaine. Écarts au delà du
quantum du DAC :

| tics | pixels | |
|---|---|---|
| 1 | 11 620 | **artefact d'alignement** — voir ci-dessous |
| 100–400 | 1 789 – 2 281 | présentation, 2,8 – 3,6 % |
| 500 | 198 | 0,31 % |
| **600 – 800** | **0** | l'écran-titre, au pixel |
| 900 – 1 000 | 1 608 | 2,5 % |
| 1 100 – 1 600 | 203 – 610 | menu des options, 0,3 – 1,0 % |
| 1 700 – 1 900 | 2 539 | 4,0 % |
| **2 000 – 3 000** | **254** | la plaine, 0,40 % — était 731 |

Le point à 11 620 pixels n'est pas un défaut : au tic 1 notre image porte déjà
le logo Silmarils, celle du témoin est encore **noire**. Son compteur d'images
avance avec l'horloge de l'hôte et sa première capture précède son premier
tracé ; le nôtre suit le premier tic. Aucun autre point de contrôle ne dépasse
4 %.

Les 254 restants ne sont pas des entités perdues : au tic 3 000 comme au tic
1 100, `RecordsMuets()` ne rend **rien** et les deux éléments comptent
90 / 90 et 62 / 62 enregistrements traçables. Ce qui reste tient donc au tracé
lui-même — quelques pixels de la barre de vie et le liseré des portraits.

### Ce que ces deux correctifs ne changent pas

L'introduction n'imprime aucun texte : ni `csputprint`, ni `cfont`, ni un seul
mode de chaîne indexé sur ses 87 436 pas. Les deux défauts lui sont étrangers,
et la mesure au pixel du §W tient telle qu'elle est écrite.

---

## AC. L'étalon ne se range pas dans `/tmp`

Un redémarrage a effacé `/tmp`. Avec lui sont partis le témoin instrumenté, ses
deux traces de référence (428 Mo et 770 Mo), les planches d'images des deux
côtés, et la copie des fichiers du jeu sur laquelle il tournait. Le code du
projet, lui, était intact — il vit sous `~`.

Reconstruire l'instrumentation a demandé de fouiller un journal de conversation
de 31 Mo. C'est faisable une fois ; ce n'est pas une méthode. **L'étalon d'un
travail différentiel se versionne avec ce qu'il mesure.**

### `re/temoin/instrumenter.py`

Un script unique, idempotent, qui clone `maestun/alis` au commit `19a95afd`,
pose les sept correctifs et bâtit. Chacun porte son ancre, sa marque de
présence et son titre ; une ancre introuvable arrête le script en nommant le
commit de référence plutôt que de poser un correctif de travers.

| correctif | ce qu'il fait |
|---|---|
| `return 2004` | **une correction, pas une instrumentation** : le témoin annonce du CGA pour la version PC, là où `START.EXE` établit du VGA (`IMG:0F49` : `ss:[2894] = 5`) |
| `ALIS_SEED` | fige le tirage — c'est une **entrée**, et deux tirages différents divergent sans qu'aucun ait tort |
| compteur d'images | s'incrémente là où l'ordonnanceur boucle la chaîne des tâches : l'unité comparable à notre « tic » |
| `ALIS_KEYFRAME` | `image[:code],…` en ASCII, le même espace que `ISHAR_AUTOKEY`, maintenu **deux images** comme de notre côté |
| `ALIS_SHOTS` | `<répertoire>:<pas>` — une image PPM. Le répertoire doit exister : `fopen` n'en crée pas, et l'échec est muet |
| `ALIS_NOTES` | le journal du séquenceur, pour comparer les notes sans passer par l'audio |

`re/temoin/instrumentation-brute.txt` garde les cinquante-sept opérations
telles qu'elles ont été retrouvées — matière première, pas documentation.

### Les traces ne s'y rangent pas non plus

`~/Builds/ishar-traces/` — l'étalon a deux moitiés, l'interprète et ce qu'il
produit. Les nôtres se régénèrent en quelques minutes ; celles du témoin
coûtent quinze minutes de calcul, et elles étaient la moitié irremplaçable.

### Ce qu'il faut sur la machine

`find_package(SDL2 REQUIRED)` : il faut **`libsdl2-dev`**. Notre projet, lui,
tire SDL3 par NuGet et n'a besoin de rien d'installé — d'où la surprise.

---

## AD. La souris visait à côté, et les fondus n'existaient pas

Deux portages menés sans le témoin — le binaire suffit à les dicter, et le
résultat se contrôle sur notre seule exécution.

### La souris parlait en pixels d'écran

La fenêtre fait quatre fois la taille du jeu et le letterbox ajoute des bandes.
Les coordonnées d'un évènement SDL sont donc en pixels d'écran, là où la VM
attend le repère 320 × 200 — le curseur du jeu suivait la souris **au quart de
sa course**, décalé des bandes. `SDL_ConvertEventToRenderCoordinates` fait la
conversion inverse de la présentation logique ; il fallait l'appeler.

Trois autres choses manquaient sur ce chemin :

- **les boutons sont un masque de bits.** `INT 33h` rend bit 0 le gauche, bit 1
  le droit, bit 2 le milieu. Nous rangions le numéro du bouton, et un relâchement
  effaçait l'état des autres : le clic droit se perdait dès que le gauche était
  tenu — ce dont Ishar se sert pour prendre un objet.
- **sans souris, la lecture rend (-1, -1, 0)** (`IMG:1293`), pas (0, 0, 0). Le
  script s'en sert pour savoir qu'il n'y en a pas ; un zéro lui ferait croire à
  un curseur posé en haut à gauche.
- **le mode VGA ne divise ni ne décale.** `IMG:127B` ne divise l'abscisse par
  deux que si `ss:[2896] != 1`, et `IMG:1284` n'ajoute 1 que si le drapeau est
  nul. `IMG:15715` le met à 1 pour tout mode au delà de 3 — donc pour le nôtre.
  Les coordonnées du pilote **sont** celles du jeu, et c'est exactement ce que
  la présentation logique nous donne.

### Le fondu : deux palettes, pas une

La cause était structurelle. Nous n'avions **qu'une** palette, celle que la
fenêtre relit ; les opcodes écrivaient dedans, et tout fondu était instantané
par construction. L'original en tient deux :

```
ss:[0E43]   la palette VIVANTE — celle que le DAC reçoit
ss:[1443]   la palette VISÉE   — celle que les opcodes construisent
ss:[1763]   ) deux emplacements de garde, que `csavepal` (E6) remplit
ss:[1A63]   ) et que -1 / -2 relisent
```

`IMG:F839` fait une étape : chaque composante de la vivante avance vers celle
qu'elle vise, sans la dépasser. `IMG:F818` la déclenche depuis l'horloge, et le
décompte descend jusqu'à devenir **négatif** avant qu'une étape passe — une
recharge de *n* donne donc une étape tous les *n + 1* tics.

La durée demandée n'est ni un nombre d'étapes ni un nombre de tics : c'est l'un
**ou** l'autre, selon qu'elle est plus courte ou plus longue que les 63 niveaux
du convertisseur.

| durée | étapes | niveaux par étape | tics par étape |
|---|---|---|---|
| 0 | — | — | installation immédiate |
| < 63 | la durée | `63 / durée + 1` | 2 |
| ≥ 63 | 63 | 1 | `durée / 63 + 2` |

Et ce qui sépare `cpalette` de `ctopalet` tient à un seul zéro : `IMG:5993`
remet les trois compteurs à zéro puis appelle le même `topalette` avec `cx = 0`.

Ce que l'introduction en fait, maintenant que la trace le dit :

```
op_BC vers le noir en 16 (16 etape(s) de 4, 2 tic(s) chacune)
op_BE palette bloc 6 en 50 (50 etape(s) de 2)
op_BE palette bloc 0 en 30 (30 etape(s) de 3)
```

Trente-trois `cpalette` restent instantanés — c'est leur rôle.

### Un troisième opcode que le portage PC a vidé

`cmovcolor` (`BD`, `IMG:5B8B`) évalue ses deux opérandes et rend la main.
Il rejoint `clinepalet` (`D8`) et `cxyscroll` (`82`) : trois fonctions de la
couche graphique Atari/Amiga — cyclage de couleurs, rupture de palette en cours
de balayage, défilement matériel — dont le VGA n'a pas l'équivalent, et que le
portage a vidées sans les rendre nulles. Leur gabarit compte toujours, et les
trois partagent désormais le même cas.

Une variable de la même famille est écrite et **jamais lue** : `ss:[0CBB]`, le
nombre d'étapes, que les deux chemins de `topalette` posent (`IMG:5A13`,
`IMG:5A29`). Recherche exhaustive des deux octets dans l'image : aucune lecture.
Le fondu s'arrête quand la palette vivante a rejoint la visée, pas quand un
compteur tombe à zéro.

### Le curseur du jeu

`cdefmouse` ne retenait que son bloc ; rien ne le dessinait. Trois routines s'en
chargent, et elles tiennent en peu de lignes :

```
IMG:F96A   sauve les pixels que le curseur va recouvrir
IMG:F8B8   pose le dessin par-dessus, le zéro transparent
IMG:F9CD   remet le fond en place
```

Deux choses que seul le binaire dit :

- **le curseur fait seize pixels de côté, quoi que dise l'en-tête de son bloc.**
  `IMG:F8CC` et `IMG:F8DE` chargent 16 en dur, et seuls les bords de l'écran les
  raccourcissent — à partir de la ligne 184 et de la colonne 304. Le bloc que le
  jeu désigne mesure d'ailleurs exactement 16 × 16, en quatre bits.
- **le tampon de sauvegarde porte son propre en-tête** — l'endroit, la largeur
  et la hauteur réellement sauvées (`IMG:F9A6`). La découpe est donc décidée à
  la sauvegarde, pas à la restitution, ce qui rend le bord droit juste sans cas
  particulier.

Et une distinction qui a coûté un essai : `IMG:3A4A` rend une **entrée** de
table, `IMG:39F5` rend le **bloc** qu'elle désigne. L'enregistrement d'affichage
retient l'entrée — le bloc est résolu à chaque image, ce qui laisse le tas se
compacter dessous. Le curseur, lui, retient le bloc (`ss:[0CB4]`, `IMG:0667D`).
Les confondre donnait un sprite irrésoluble.

`ISHAR_SOURIS=x,y[,vx,vy]` pose la souris et la fait dériver d'un tic à l'autre,
en faisant le tour de l'écran. Sans écran il n'y a personne pour la bouger, et
un curseur qui se dessine sans se défaire ne se remarque qu'en mouvement : après
2 800 tics de balayage, l'image ne diffère de celle sans curseur **que par les
seize pixels de côté qu'il occupe**, exactement là où il est attendu.

### Une clé de tri portée mais inerte

`cordspr` (`CF`) pose `bp-0x2B`, que `IMG:3510` recopie dans `enr.+0x20` — la
clé du **milieu** dans le tri d'affichage (`IMG:42A2`), celle qui manquait. Le
mécanisme est en place de bout en bout.

Il ne sert à rien pour l'instant, et le dossier doit le dire : `cordspr` n'est
franchi **qu'une fois** en 15,4 millions de pas, et sur les 152 blocs de la
liste d'affichage au tic 8 000, **les 152 portent un ordre nul**. La clé est
donc *lue* dans le binaire, pas *vérifiée* par l'exécution — la distinction du
§Z s'applique ici aussi.

### La planche se prend avant le curseur

Un piège que le curseur vient de créer : `ISHAR_SHOTS` écrit son PPM depuis le
même tampon que celui où le curseur se dessine. Laissé après, il aurait mis deux
cents pixels d'écart dans **chaque** image de la prochaine comparaison — soit
exactement le bruit que le critère du quantum du DAC venait d'éliminer.

Le témoin place son `alis_dump_ppm` avant `sys_dirty_mouse` ; nous plaçons la
capture entre la liste d'affichage et le curseur. Contrôlé : quatre points de
contrôle, curseur en mouvement, **0 pixel** d'écart avec les planches d'avant.

### Contrôle

Le monde du jeu rend **5 687 063 pas** sur 8 000 tics, exactement comme la
dernière mesure vérifiée contre le témoin : ni la palette ni le curseur ne
rétroagissent sur l'exécution. Le codec reste à 98/98, l'écran-titre et la plaine sont inchangés
à l'œil, et la luminance moyenne monte maintenant par paliers là où elle
sautait d'un coup.

---

## AE. Quarante opcodes de moins à écrire

En dressant la liste de ce qui reste (`re/PLAN.md`), le premier réflexe a été de
**lire les gestionnaires plutôt que de les compter**. Seize des 110 opcodes sans
effet sont des `ret` nus — le portage PC les a vidés, exactement comme les huit
déjà connus du §Z.

| op | nom | | op | nom | | op | nom | | op | nom |
|---|---|---|---|---|---|---|---|---|---|---|
| `01` | `cesc1` | | `02` | `cesc2` | | `03` | `cesc3` | | `04` | `cbreakpt` |
| `0B` | `cjsrabs` | | `0C` | `cjmpabs` | | `0D` | `cjsrind16` | | `0E` | `cjsrind24` |
| `0F` | `cjmpind16` | | `10` | `cjmpind24` | | `22` | `cmul` | | `23` | `cdiv` |
| `C8` | `cscmap` | | `C9` | `cscdump` | | `D3` | `cengine` | | `D4` | `cautobase` |

### Les six formes de saut tiennent en sept octets

`IMG:2801`..`2807` : sept `C3` consécutifs. Absolue, indirecte sur 16 bits,
indirecte sur 24, avec ou sans retour empilé — toutes abandonnées. Elles
servaient aux sauts inter-scripts dans l'espace **plat** du 68000 ; le portage
segmenté, où le code d'une tâche tient dans un segment de 16 bits (§U), n'en a
pas voulu. Le jeu s'en passe : `cjsr8/16/24` et `cjmp8/16/24`, relatifs, sont
portés et franchis des millions de fois.

`cmul` et `cdiv` (`IMG:2969`, `IMG:296A`) surprennent moins qu'il n'y paraît :
les opérateurs arithmétiques du langage sont des **modes** — `omul`, `odiv`,
`omod` — et ceux-là fonctionnent. Ces deux opcodes-là étaient une autre voie,
inutilisée.

### Un signal pour la suite

`cscmap`, `cscdump`, `cengine` et `cautobase` appartiennent à la famille du
monde 3D — le plus gros bloc de ce qui reste. Quatre y sont déjà vides. Il est
donc probable qu'une part du bloc le soit aussi, et le compte de ce qui reste à
écrire ne vaudra qu'après lecture, gestionnaire par gestionnaire.

### Sans risque, et vérifié

Les seize ont un gabarit de **zéro octet** dans notre table : leur repli ne
consommait déjà rien, donc aucune désynchronisation n'était en jeu. Ils passent
en `OpcodeKind.Unused`, qui rend `nop` sans consommer.

Contrôles après bascule : codec 98/98, et le monde du jeu rend **5 687 063 pas**
sur 8 000 tics — au pas près la mesure d'avant.

| | avant | après |
|---|---|---|
| portés | 138 | 138 |
| au repli | 110 | **94** |
| non-opérations | 8 | **24** |

---

## AF. La table des opcodes s'arrête à `E6` — le portage PC n'en a que 231

Deuxième surprise du même travail. `IMG:026F2` :

```
026EB   sub ah, ah
026ED   lodsb                          ; al = l'opcode
026EE   add ax, ax
026F0   mov bx, ax
026F2   call word ptr cs:[bx + 0x24]   ; ← aucune borne
026F7   jmp 0x26EB
```

La table des opcodes commence donc en `cs:[0x24]`. Celle des modes commence en
`cs:[0x1F2]` (§K). Or **`0x24 + 2 × 0xE7 = 0x1F2`** : les deux tables se
**recouvrent**, et l'entrée d'un opcode `k ≥ 0xE7` *est* celle du mode
`2 × (k − 0xE7)`.

Vérifié entrée par entrée dans l'image, sans exception :

| opcode | | mode | handler commun |
|---|---|---|---|
| `E7` | ≡ | `00` | `IMG:069C7` |
| `E8` | ≡ | `02` | `IMG:069CC` |
| … | | … | |
| `FF` | ≡ | `30` | `IMG:06BF6` |

Le portage PC d'ALIS pour Ishar 1 a donc **231 opcodes**, `00` à `E6`. Les noms
au delà — `czoom`, `cwalkmap`, `caset`, `cscsky`, `cneartab`… — viennent du
témoin, qui couvre les jeux Silmarils plus tardifs, où le jeu d'opcodes s'est
étendu jusqu'à remplir les 256. Sur cette version-là, ils n'existent pas.

C'est aussi ce qui explique pourquoi quatre opcodes du « moteur 3D » se sont
révélés vides au §AE : le moteur de scène de ce jeu-là n'est pas dans les
opcodes hauts. Vingt-cinq entrées de plus disparaissent de la liste du travail
restant, dont l'essentiel de ce qu'on croyait être le monde 3D.

### Le mécanisme était porté ; sa borne était fausse

`Machine.Advance` avait déjà un `case >= 0xE8` qui renvoie l'opcode vers le mode
correspondant, avec le bon calcul. Mais la borne partait de `0xE8` : **`op_E7`
retombait au repli** alors qu'il est l'alias du mode `00`. Aucun script ne le
franchit, mais s'il le faisait il ne poserait pas `dx` et le branchement suivant
serait faux. Corrigé à `>= 0xE7`.

`couverture.py` ne reconnaissait pas la forme `case >= 0xNN:` sans borne haute —
il ne lisait que les intervalles fermés — et comptait les vingt-cinq alias au
repli. Corrigé aussi : c'est ce genre d'erreur de mesure qui fait croire à du
travail qui n'existe pas.

### Bilan des deux sections

| | avant | après |
|---|---|---|
| portés | 138 | **162** |
| au repli | 110 | **70** |
| non-opérations | 8 | **24** |
| opcodes inexistants | 0 | **25** |

Et une observation sur la forme du travail restant : **quarante-quatre des
soixante-dix gestionnaires font seize octets ou moins** — un ou deux appels au
décodeur et une écriture de champ. Le gros de ce qui reste est aussi le moins
cher.

---

## AG. Le différentiel divergeait au pas 147, et aucune des deux machines n'avait tort

Le témoin rebâti, la première comparaison s'arrête au **pas 147**, dans
`MAIN.IO`, à quelques instructions du démarrage. Notre trace faisait pourtant
exactement 15 456 529 pas, au pas près la mesure d'avant : notre côté n'avait
pas bougé.

Le témoin imprime son expression, et elle est sans ambiguïté :

```
--> 04: oimmp    ["main.io"]
--> 9c: oexistf
--> 40: opushacc
--> 04: oimmp    ["mcave.io"]
--> 9c: oexistf
--> 42: oand
--> 3a: ofin     [ = 0]
```

`MAIN.IO` teste l'existence de **`main.io`** et de **`mcave.io`**, en
minuscules, et branche sur le résultat. Nous répondons « présents », le témoin
« absents ».

La première explication venait toute seule : DOS ne distinguait pas la casse,
notre `FindGameFile` non plus — c'est délibéré — et le témoin sur Linux, si. Un
lien en minuscules à côté de chaque fichier aurait donc réglé la question.

**Il ne l'a pas réglée.** Deuxième passe, même écart au même pas. La vraie cause
est dans le témoin, trois appels plus bas :

```c
u8 sys_fexists(char * path) {
    FILE * fp = fopen(strlower(path), "rb");
```

Il met **tout le chemin** en minuscules, répertoires compris. Le jeu était dans
`~/Builds/ishar-data` ; il cherchait `/home/jpeloille/builds/ishar-data/main.io`,
avec un `b` minuscule, et ne trouvait rien — quels que soient les noms de
fichiers. L'ancienne référence, elle, tournait depuis `/tmp/ishar-data`, un
chemin déjà tout en minuscules : voilà pourquoi elle marchait.

Le remède est donc un **chemin entièrement en minuscules** —
`/home/jpeloille/ishar-data`. Dès la correction, le témoin charge `logo.io`,
`presen.io`, `preson.io` : l'introduction se déroule.

Ce n'est ni un défaut de VM ni, à proprement parler, un défaut de comparaison :
c'est une contrainte du témoin qu'il fallait connaître. La leçon vaut d'être
notée telle quelle — **la première explication plausible était fausse, et seule
la seconde passe l'a montré**. Une hypothèse qui n'est pas mise à l'épreuve
coûte le temps qu'elle prétend faire gagner.

### Au passage : la longueur de la référence dépend de la charge de la machine

Le témoin tourne en **temps réel** : son compteur d'images avance avec l'horloge
de l'hôte. Une passe de 900 secondes lancée pendant qu'une autre trace tournait
a produit 626 193 pas là où une passe tranquille en donne onze millions. Ce
n'est ni une régression ni une confirmation — c'est une référence plus courte,
et il faut le dire quand on cite le chiffre.

---

## AH. La mesure rétablie, et ce qu'elle valide

`libsdl2-dev` demandait `sudo`. SDL2 a donc été bâti depuis ses sources dans
`~/Builds/sdl2-prefix`, sans toucher au système ; le témoin se compile contre
lui par `-DCMAKE_PREFIX_PATH`.

Le différentiel, une fois le piège du §AG levé :

```
reference : 7 641 011 pas, 23 script(s)
nous      : 15 456 529 pas

AUCUN ECART d'opcode sur les 7 641 011 pas comparables.
gabarits : 6 134 484 longueur(s) comparee(s) sur 74 opcode(s) distinct(s)
           tous conformes.
```

La référence est plus courte que les 11 710 009 d'une passe antérieure : le
témoin avance avec l'horloge de l'hôte, et celle-ci a eu dix minutes au lieu de
quinze. Ce n'est ni une régression ni une confirmation de l'ancien chiffre.

Ce que ces 7,6 millions de pas valident, et qui ne l'était pas :

- les quatre portages du §AD faits sans témoin — souris, fondus, curseur,
  photographie des champs de tâche ;
- les **quarante et un opcodes** portés depuis, avec les six gabarits corrigés ;
- les deux corrections de dernière minute — `cstopret` et `cerase`/`ccancel`.

### Deux erreurs de lecture, corrigées avant d'être mesurées

Aucune n'aurait été prise par le différentiel : elles vivent dans des branches
qu'aucun script franchi n'emprunte. Elles ont été trouvées en relisant le
binaire, pas la trace.

**`cstopret` (43).** Sa branche hors du fil principal part en `IMG:2D94`, que je
n'avais pas désassemblé. Ce sont deux instructions — `add sp, 2 ; ret` — qui
défont le cadre d'appel de l'interprète et **rendent la main**, exactement comme
`cstop`. J'y avais mis une fin de programme : le premier `cstopret` hors du fil
principal aurait tué l'exécution entière.

**`cerase` (4A) et `ccancel` (DB).** J'avais lu `IMG:3B00 : jne 0x3B22` comme
« le drapeau fait sauter la suppression ». C'est l'inverse : `3B22` **est** la
suppression, et la plus expéditive — elle décroche l'enregistrement et le rend
à la liste libre `ss:[0BEC]`. Sans le drapeau, `IMG:3B08` le marque d'abord
(état 1) et diffère la libération. Les deux retirent ; seul le moment les
sépare, et notre modèle les fond comme il fond déjà `cerasen`/`ccancen`.

### Une réserve, notée plutôt que tue

`IMG:69B8`, l'entrée **chaîne** du décodeur d'expressions, échange les deux
accumulateurs `ss:[0C58]` et `ss:[0C5A]` avant de décoder. Nous n'en avons
qu'un. Le gabarit reste juste — les deux entrées lisent les mêmes octets — mais
`cspicprint` (B7) et `cautofile` (DA) pourraient prendre la mauvaise des deux
chaînes. Aucun script franchi ne les emploie ; la réserve est dans le code.

---

## AI. Le déplacement, la détection, et les derniers du repli

*Cette séance a **vidé le repli** : de 29 opcodes à zéro. Ce qui suit
est ce que la lecture a donné en chemin — y compris trois défauts de
`START.EXE` qu'il a fallu reproduire, et un compteur qui mentait.*

`ctstmov` (53), `ctstset` (54), `cftstmov` (55), `cftstset` (56), `cvtstmov`
(8E), `cvftstmov` (8F), `cwtstmov` (A3), `cwftstmov` (A4) et `ctstform` (A5) ne
sont pas neuf algorithmes. Chacun remplit six mots de travail puis fait
`call 0x4BDD` et `jmp 0x4BC4` :

| mot | rôle |
|---|---|
| `ss:[0C6A/6C/6E]` | la position **visée** |
| `ss:[0C70]` | le miroir, copié de `bp-3` |
| `ss:[0C72]` | la forme du mobile |
| `ss:[0C74]` | le masque |

Ils ne diffèrent **que** par la façon d'obtenir ces six mots : delta contre
absolu, vecteur propre (`bp+9/0A/0B`) contre centre d'une forme (`IMG:48CC`),
forme propre (`bp-0x1A`) contre forme donnée.

### Ce qui, lui, ne s'en déduit pas

Le plan disait « les autres se déduisent ». C'est faux, et un simple relevé des
cibles d'appel dans chaque gestionnaire le montre : les treize autres de la
famille passent par `IMG:5600`, `52CD`, `5533`, `536C`, `5292`, `50DB`, `548F`,
`5454` ou `67C1`/`6813`. Aucun ne touche `4BDD`. On s'en est tenu aux neuf, pour
qu'un échec soit localisable.

### Le gabarit, mécaniquement

Sans exécution, la seule vérification possible est de **compter les
`call 0x69A6`** dans chaque gestionnaire — un appel, un opérande — et de
comparer à ce que déclare `ShapeAudit`. Les neuf concordent :

| op | `69A6` | autre | gabarit |
|---|---|---|---|
| `53` | 4 | — | `o,o,o,o,dest` |
| `54` | 4 | — | `o,o,o,o,dest` |
| `55` | 5 | — | `o,o,o,o,o,dest` |
| `56` | 5 | — | `o,o,o,o,o,dest` |
| `8E` | 1 | `bp+9/0A/0B` | `o,dest` |
| `8F` | 2 | idem | `o,o,dest` |
| `A3` | 1 | `call 0x48CC`, qui en évalue **un** | `o,o,dest` |
| `A4` | 2 | idem | `o,o,o,dest` |
| `A5` | 2 | — | `o,o,dest` |

### La table des FORMES n'est pas la table des entrées

`bloc[+0x0E]` ne mène pas à une table mais à un petit **répertoire** :

```
en-tête = bloc + w(bloc+0x0E)
  +0 (mot)      -> table des ENTRÉES,  pas 4   <- ce que ResolveBlock emprunte
  +6 (double)   -> table des FORMES,   pas 2   <- IMG:4C02
```

Une forme s'atteint ensuite par `F + w(F + 2·indice)`.

**Un désaccord dans le binaire lui-même.** `IMG:4BFD` lit `bloc[+0x0E]` sur
seize bits ; `IMG:485A`, qui vise le même en-tête, le lit sur trente-deux
(`+0x0E` bas, `+0x10` haut). Le second interprète normalise en 32 bits partout.
Nous gardons la lecture courte là où le binaire la fait courte : si le mot haut
est un jour non nul, c'est `4BDD` qui se trompe, pas le portage.

### La forme est un arbre

Mot d'en-tête : le type dans l'octet bas, et quand son **bit 7** est mis, un
nombre d'enfants dans l'octet haut. Les enfants sont des indices dans la même
table ; les négatifs sont sautés. Une feuille porte ensuite un **masque** (mot
`+2`) puis six coordonnées — un coin, puis une étendue — en octets signés
(type 0) ou en mots (type 1). Type ≥ 2 : pas de contact.

La recherche croise **chaque feuille du mobile avec chaque feuille du
candidat** : `IMG:4D58` ne « retourne » pas, il tombe dans `IMG:4E58`, qui
échange `ds`/`es` et `si`/`di` pour rejouer la même boucle sur l'autre arbre.

Deux asymétries qu'il ne faut pas lisser :

- **Le masque n'est testé que du côté candidat.** `IMG:4D58` fait `add si,2` et
  passe outre celui du mobile.
- **`ss:[0B20]` n'est écrit que par les branches en octets** — `IMG:4D66` et
  `IMG:4EBA` — et ce n'est pas la même chose qu'elles y mettent : l'en-tête
  pour le mobile, le masque *filtré* pour le candidat. Les branches en mots
  (`4DC0`, `4F15`) ne l'écrivent pas du tout. `IMG:5600`, la routine de
  distance de `cnearent`, le relit.

### `ss:[0C96]` survit à un test de déplacement

Neuf sites éteignent le drapeau « tout collecter » de `callentity` : `IMG:5105`,
`5155`, `51A5`, `51D7`, `534A`, `5432`, `5511`, `5561`, et l'ordonnanceur en
`IMG:0264F`. **Aucun n'est sur ce chemin.** `IMG:4BDD` le lit (`4CFF`) sans
l'éteindre, et `IMG:4BC4` ne touche que le curseur. Le drapeau vaut donc encore
pour la requête suivante du même tour. `CloreRequete` a pris un paramètre plutôt
qu'un doublon.

### Le piège du témoin : il a deux tables d'opcodes

`newalis.c` laisse **217** des 231 opcodes du portage PC en `MISSING`. En le
lisant, on conclut que le différentiel est aveugle sur presque tout — et on se
trompe : Ishar 1 est une version *antérieure*, c'est `opcodes.c` qui sert, et
celui-là n'en laisse creux que **vingt-trois** :

```
54 6F 72 73 76 7E 7F 81 93 A3 A4 CB CC D9 DB E3 E7 EA ED F0 F1 F2 F3
```

De nos neuf, trois seulement sont dans cette liste : `54`, `A3`, `A4`. Les six
autres, le témoin les implémente — le différentiel peut donc les juger.
`couverture.py` relève désormais cette liste tout seul, et dit combien
d'opcodes **portés chez nous mais creux chez lui** échappent à toute
vérification : dix-sept aujourd'hui, dont quatre portés au §1 bis (`7E`, `7F`,
`81`, `D9`, `DB`).

Un creux ne consomme pas ses opérandes : le premier `ctstset` franchi
**désynchronise** la trace de référence, et `PLAINE.IO` en contient (voir plus
bas la réserve sur le comptage). Une divergence à cet endroit ne sera pas notre
faute — encore faut-il l'avoir écrit avant de la voir.

### La seconde lecture, et son accord

Le témoin, lui, a `clipform` — sa propre lecture de `IMG:4BDD`, faite d'une
autre main sur le binaire 68000. Elle concorde point par point :

| point | `IMG:4BDD` | témoin |
|---|---|---|
| type de la forme | octet bas de l'en-tête | `(s8)xread16(formedata)` **sur PC seulement** |
| nombre d'enfants | octet haut | `xread8(formedata-1)` |
| masque | mot `+2`, candidat seul | `xread16(ent_formedata) & matmask` |
| valeur retenue | `ss:[0C7E]` = masque brut | `alis.goodmat` |
| miroir | négation du coin **et** de l'étendue | idem |
| ordre de normalisation | y, z, x | idem |
| filtre d'entité | même lieu, forme ≥ 0, pas soi | idem |
| « tout collecter » | `ss:[0C96]` | `alis.fallent` |

Le détail « sur PC seulement » est précieux : le témoin traite le mot entier sur
68000 et son seul octet bas sur PC. C'est exactement ce que fait `test al, al`.

### Comment on a franchi la famille — et ce qui reste sans preuve

`--boot` ne peut pas : l'interface d'exploration d'Ishar est pilotée à la
souris, et le clavier n'y remplace rien. Deux instruments ont été ajoutés :

- **`ISHAR_CLIC=x,y[,bouton]:debut[,pas]`** dans la vue SDL — pose la souris et
  enfonce son bouton deux tics durant, périodiquement.
- **La trace `ISHAR_TRACE` sur le chemin SDL aussi**, pas seulement sous
  `--boot` : sans elle il n'y avait aucun moyen de voir ce que le clic déclenche.

Un clic dans la vue 3D (160, 60) franchit **`ctstform` 110 fois** en 3 200 tics,
sans désynchronisation ni arrêt. Un clic sur la rose des vents ne franchit rien
— la marche du groupe demande davantage que ce que ce banc sait produire.

**Ce qui n'est pas prouvé, et qu'il ne faut pas laisser croire :** les 110
appels rendent tous « 0 touche ». Un compteur de diagnostic dit pourquoi : la
chaîne compte quatorze entités, **aucune ne porte de forme** — un seul `cforme`
(51) s'exécute dans toute la partie observée. La plaine est vide. Le chemin
« contact positif » n'a donc jamais été emprunté ; seul le chemin « rien à
toucher » l'a été. C'est un franchissement, pas une validation de l'effet.

### Les données confirment la forme, et donnent son échelle

`LOUP.IO` porte six formes, et elles ne laissent aucun doute :

```
table 0x02d7e
 forme 0: en-tête 0000  masque 0001  coin (-13,0,-3)  étendue (26,1,92)
 forme 1: en-tête 0000  masque 0001  coin  (-9,0,-1)  étendue (14,1,60)
 forme 2: en-tête 0000  masque 0001  coin  (-4,0,-1)  étendue  (8,1,39)
 forme 3: en-tête 0000  masque 0001  coin  (-4,0,-1)  étendue  (6,1,25)
 forme 4: en-tête 0000  masque 0001  coin  (-3,0,-1)  étendue  (6,1,15)
 forme 5: en-tête 0000  masque 0001  coin  (-3,0,0)   étendue  (6,1,8)
```

Six feuilles de type 0, dix octets chacune — en-tête, masque, six octets signés
— espacées d'exactement dix : la disposition lue dans `IMG:4D66` se vérifie
octet pour octet. Le masque `0001` est la matière « créature ». Et les six
boîtes décroissantes sont les **six niveaux de détail** : le loup mesure 26 de
large et 92 de profond au plus près, 6 sur 8 au plus loin. `ORC.IO` en a six
aussi, aux mêmes indices.

**Un fait que le code seul ne donnait pas :** l'octet haut de l'en-tête d'une
feuille vaut **zéro**. Le mot entier est donc positif. C'est ce qui tranche la
question suivante.

### `cfindmat` (93) a deux défauts, et ils sont dans `START.EXE`

**Premier — l'aiguillage des enfants est inversé.** `IMG:4FD0` descend le même
arbre de formes que `IMG:4BDD`, mais ses deux tests ne s'accordent pas :

| site | octets | test | groupe si |
|---|---|---|---|
| racine, `IMG:504D` | `84 db 79 06` | `test bl,bl` — l'octet BAS | négatif |
| enfants, `IMG:50A9` | `85 c0 79 c3` | `test ax,ax` — le MOT | **positif** |

`IMG:4BDD` fait `test al,al` / `js` aux deux endroits (`IMG:4D54`), et le second
interprète aussi (`traitfirm` : `(s8)xread8(...) < 0` sur PC). Seul `IMG:50A9`
sort du rang — et comme une feuille réelle a l'en-tête `0000`, donc un mot
positif, tout enfant-feuille part chez l'itérateur de groupe, qui y lit un
compte nul et rend « rien ». `cfindmat` est donc aveugle aux formes composites.

**Second — la table jumelle est lue au lieu d'être écrite.**

```
IMG:4CE6   a1 7e 0c        mov ax, ss:[0C7E]        ; 4BDD : on écrit
IMG:4CEF   89 84 00 01     mov ss:[si+0x100], ax
IMG:50E5   8b 85 00 01     mov ax, ss:[di+0x100]    ; 93   : on lit
IMG:50EA   a3 7e 0c        mov ss:[0C7E], ax
```

Les mêmes deux instructions, source et destination échangées. `cfindmat`
n'écrit jamais la jumelle : `cmatent` (E1), après lui, rend ce qu'une requête
plus ancienne y avait laissé.

C'est ce qui a obligé à corriger notre modèle : `_queryValues` était vidée à
chaque requête, ce qui aurait rendu zéro là où le jeu rend une valeur périmée.
La table jumelle est de la **mémoire** ; elle est maintenant persistante, et
aucune clôture n'y écrit de sentinelle — ni `IMG:4D0A`, ni `IMG:5100`, ni
`IMG:5150` ne le font.

**Un troisième détail, plus petit :** `IMG:50C0` pose le masque sur le seul
**octet bas** de `ss:[0C74]` (`mov byte ptr`), là où la famille du contact y met
un mot entier. L'octet haut garde ce que la requête d'avant y avait laissé. Le
masque est donc devenu un champ de la machine, pas un paramètre.

### Au passage : `IMG:48CC` et la version de la ressource

Le lecteur de vecteur qu'emploient `cwtstmov`, `cwftstmov`, `cwmov` et `cwlive`
rend le **centre** de la boîte d'une forme — le coin plus la demi-étendue,
`sar` par un. Et il n'applique le miroir que si l'octet 5 de l'en-tête de la
ressource, recopié en `bp-0x2E`, vaut `0x15` ou plus. Les ressources plus
anciennes gardent leur abscisse : une compatibilité de format inscrite dans le
moteur.

### Ce que `IMG:48CC` a débloqué au passage

Trois opcodes l'attendaient et sont tombés avec lui :

- **`cwmov` (A2, `IMG:3BCE`)** — le vecteur ajouté à `x`, `y`, `z`. Le pendant
  de `cvmov` (90), qui prend les trois octets que la tâche porte au lieu du
  centre d'une forme.
- **`cwlive` (3C, `IMG:2CCE`)** — c'est `clive` (40, `IMG:2CE2`) avec un
  préfixe : le vecteur va dans `ss:[0C6A/6C/6E]`, `clive` y met zéro, et le
  corps commun l'ajoute à la position dont la nouvelle tâche vient d'hériter
  (`IMG:2D43`). L'opérande se lit **avant** l'identifiant de ressource.

### Le champ d'étoiles, et un `dx` qui rend l'ancienne valeur

`cbackstar` (D1, `IMG:5D1C`) et `cstarring` (D2, `IMG:5D75`) écrivent dans les
mêmes huit mots — mais du **segment de code**, `cs:[5D0C]`..`cs:[5D1A]`, pas du
contexte : ils survivent aux tâches. Le premier en prend six et remet le
septième à zéro ; le second les huit. `cbackstar` fait de plus commuter deux
bits de l'octet `+1` de l'élément courant (`bp-0x16` décalé de la racine) :
`& 0xE7` toujours, `| 0x18` si le premier mot n'est pas nul.

`cscback` (DF, `IMG:3225`) a un détail qu'on ne devine pas : il **empile
l'ancien** `ss:[1DA5]` en entrant (`mov dh,0 ; mov dl,ss:[1DA5] ; push dx`) et
le dépile en sortant. `dx` rend donc la valeur *précédente*, étendue de zéro, et
non celle qu'il vient de poser. Un script qui lit `dx` juste après verrait
autre chose que ce qu'il croit avoir écrit.

Réserve : rien ne relit encore ces treize mots. Le rendu 3D n'existe pas. Ils
sont *portés* au sens où l'état est juste et le flux consommé exactement ; ils
ne sont pas *observables*.

### `cnear*` et `cview*` sont le même code, à un drapeau près

Huit opcodes, trois boucles, une routine de mesure. `IMG:5353` (`cneartyp`) et
`IMG:5594` (`cviewtyp`) tombent tous deux dans `IMG:536C` ; `IMG:5274`
(`cnearmat`) et `IMG:556B` (`cviewmat`) dans `IMG:5292` ; `IMG:543B`
(`cnearcla`) et `IMG:55B8` (`cviewcla`) dans `IMG:5454`. `cnearent`
(`IMG:551A`) et `cviewent` (`IMG:55DC`) partagent `IMG:5533`.

Ce qui les sépare tient en un octet, `ss:[0C76]` : à zéro la sphère, à un le
**cône** — et alors un opérande de plus donne son ouverture.

`IMG:5600` fait la mesure. Les trois écarts se calculent sur seize bits, leurs
carrés s'additionnent sur trente-deux ; la portée vient d'un `mul` — non signé.
En mode cône, le produit scalaire de l'écart par le vecteur propre de la tâche
(`bp+9/0A/0B`, octets signés) est multiplié par `ss:[0C7C]` et comparé au carré
de la distance.

Deux détails qui ne se devinent pas :

- **`cnearent`, `cviewent`, `cnearmat` et `cviewmat` n'excluent pas soi-même.**
  `IMG:5541` et `IMG:52D0` ne comparent pas `bp` à `di` ; `IMG:53C3` et
  `IMG:54A2`, si. Une entité peut donc se trouver elle-même quand la recherche
  porte sur la matière ou sur une entité désignée, pas quand elle porte sur la
  ressource ou la classe.
- **`IMG:51E0` est un tri à bulles**, donc STABLE. Sans `callentity`, le
  gestionnaire ne garde qu'une case et, à distance égale, garde le PREMIER
  (`jae` fait sauter l'égalité). `List.Sort` étant instable, le portage passe
  par `OrderBy`.

### La table jumelle ne contient pas de distances

Trois instructions du binaire atteignent `ss:[...+0x100]`, et trois seulement :

| adresse | quoi |
|---|---|
| `IMG:4CEF` | `mov ss:[si+0x100], ax` — **la seule écriture**, dans `IMG:4BDD` |
| `IMG:4BD5` | `mov dx, ss:[bx+0x100]` — `cmatent` (E1) |
| `IMG:50E5` | `mov ax, ss:[di+0x100]` — la lecture à l'envers de `cfindmat` |

Aucune des huit recherches par distance n'y touche : leurs distances vont dans
une table à part, `ss:[0x2480]`, qui ne sert qu'au tri et que rien ne relit
ensuite. **Ce que rend `cmatent` est donc une matière, pas une distance** — et
notre `cneartyp` y rangeait la distance, ce qui aurait fait rendre à `cmatent`
un nombre au lieu d'un masque. Corrigé, comme le commentaire qui l'affirmait.

C'est encore un défaut du genre §AB : invisible au différentiel, parce que ni
`cneartyp` ni `cmatent` ne sont franchis par les scripts mesurés.

### `capproach` et `cescape` ne déplacent rien

Ils **choisissent une direction**. `IMG:67C1` calcule l'écart vers la cible ;
`IMG:6813` en fait le produit scalaire avec un vecteur candidat ; la boucle
garde celui dont le produit est le plus grand (`capproach`, `IMG:68DD`) ou le
plus petit (`cescape`, `IMG:6951`), et le recopie dans le vecteur propre de la
tâche — `bp+9/0A/0B` — avec son rang en `bp+8`. Le déplacement, lui, viendra de
`cvmov` (90), qui applique ce vecteur.

Les candidats viennent du jeu de la tâche (`bp-0x20`, posé par `csetvect`). S'il
n'y en a pas, `IMG:680A` en désigne un **gravé dans le code**, en `cs:0x6866` :
un octet de compte moins un, puis vingt-six triplets d'octets signés.

```
 ( 1, 0, 0) ( 1, 1, 0) ( 0, 1, 0) (-1, 1, 0)
 (-1, 0, 0) (-1,-1, 0) ( 0,-1, 0) ( 1,-1, 0)
 ( 1, 0, 1) ( 1, 1, 1) ( 0, 1, 1) (-1, 1, 1)
 (-1, 0, 1) (-1,-1, 1) ( 0,-1, 1) ( 1,-1, 1)  ( 0, 0, 1)
 ( 1, 0,-1) ( 1, 1,-1) ( 0, 1,-1) (-1, 1,-1)
 (-1, 0,-1) (-1,-1,-1) ( 0,-1,-1) ( 1,-1,-1)  ( 0, 0,-1)
```

C'est le cube 3 × 3 × 3 privé de son centre : les huit du plan d'abord, puis les
neuf qui montent, puis les neuf qui descendent. La table est recopiée telle
quelle dans le portage et comparée octet par octet au binaire.

### `cdefcolor` (69) : une réserve plutôt qu'une certitude

Deux expressions — le rang, puis la couleur par `IMG:699E`, l'entrée du décodeur
qui range dans `cx` sans perdre `dx` — puis un mot, **octets retournés**
(`xchg cl,ch`), à `ss:[0E43] + 2 × rang`, et la palette repart au matériel.

La garde est `ss:[0x2897] == 1`. Ce drapeau se pose en `IMG:1571F` pour tout
mode vidéo autre que 0, 1 et 3 ; en VGA (`cs:[0x3A6] = 5`) il vaut donc **un**,
et l'opcode agit. Or un pas de deux octets ne s'accorde pas aux trois octets par
couleur d'une palette VGA. Ou bien `ss:[0E43]` porte, par ce chemin, une palette
de mots que le pilote (`lcall 0E97:0014`) convertit, ou bien l'opcode abîme la
palette en VGA. Aucun script mesuré ne le franchit. On écrit ce que le binaire
écrit, et la réserve est dans le code autant que dans le dossier.

### Les trois écritures de fichier, et où elles vont

`cfcreat` (72), `cfdel` (73) et `cfwritei` (76) sont les seuls opcodes du
portage qui créent et effacent des fichiers. Ce qu'ils font, en `INT 21h` :

| op | appel DOS | détail |
|---|---|---|
| `72` | `AH=3Ch`, attribut nul | puis **fermeture immédiate** (`IMG:20B5`) : il crée un fichier VIDE |
| `73` | `AH=41h` (`IMG:2120`) | erreur n° 9 en cas d'échec |
| `76` | `AH=40h` (`IMG:213F`) | `cx` compte la chaîne **avec** son octet nul (`IMG:63FC` : `inc cx` avant chaque `lodsb`) |

`IMG:20EA`, que le désassemblage donnait pour « l'appel de création », est en
fait le choix du lecteur (`AH=0Eh`, sous garde `ss:[0x289B]`) ; il *tombe* dans
la création en `IMG:210D`. Lire l'entrée sans lire la suite aurait fait croire
que `cfcreat` ne crée rien.

Le mot que `IMG:63B2` lit après la chaîne serait l'attribut du fichier — mais
`IMG:210D` fait `sub cx, cx` juste avant l'`int 21h`. Ce n'est donc pas nous qui
le jetons : c'est le binaire, une instruction avant de s'en servir.

**Où ils écrivent.** Le jeu MS-DOS posait ses sauvegardes à côté de
`START.EXE`. Ici, `<répertoire du jeu>/../sauvegardes` — soit
`master/sauvegardes` dans l'arborescence courante — que `ISHAR_SAUVEGARDES`
déplace, créé à la première écriture et **interrogé en premier** par
`FindGameFile` — sans quoi une partie enregistrée ne se relirait
pas. Les fichiers d'origine ne sont jamais touchés : `cfdel` n'efface que là,
`cfcreat` n'y crée que là, et `OuvrirFichier` n'accorde l'écriture qu'aux
fichiers qui s'y trouvent, quel que soit le mode demandé par `cfopen`. Le
répertoire `master/` porte des données de Silmarils ; un script égaré ne doit
pas pouvoir en écraser une.

Le répertoire de sauvegarde tombe ainsi sous la même exclusion que le reste de
`master/`, qui n'a pas à être versionné. C'est voulu : une partie enregistrée
n'a pas plus à l'être. `--boot` affiche désormais le chemin retenu, pour qu'il
ne soit jamais une surprise.

### Un compteur qui mentait par omission

`couverture.py` cherchait `case 0x..` et `op == 0x..`. Les trois écritures sont
traitées hors du `switch`, dans le bloc `OpcodeKind.String`, par un
`op is 0x72 or 0x73 or 0x76` — que le motif ne voyait pas. Deux d'entre elles
passaient quand même pour portées, par accident : `EcrireFichier` contient un
`switch` interne dont les `case 0x72:` et `case 0x73:` tombaient dans le champ du
motif, mais pas le `default:` qui traitait `0x76`.

Un compteur qui se trompe *en faveur* du portage est pire qu'un compteur muet.
Le `default:` est devenu un `case 0x76:` explicite, et le motif reconnaît
désormais la forme filtrée du C# moderne.

### `cboxf` (7C) : le dernier du repli

Il fallait d'abord comprendre ce qu'il n'est pas. `IMG:64D8` prend un nœud dans
la zone des enregistrements (`ss:[0BE8]`) **décalé de `ss:[0BF0]`** — et
`ss:[0BF0]` n'est écrit nulle part : l'adresse n'apparaît qu'une fois dans toute
l'image, ici même, en lecture. Elle vaut donc zéro, et le nœud est celui
d'indice **zéro**, c'est-à-dire celui sur lequel la chaîne d'affichage se
termine et que la passe de rendu ne visite jamais. Ce n'est pas une entrée dans
la liste d'affichage : c'est un bloc de paramètres pour le pilote, appelé
sur-le-champ (`lcall 0E97:0008` puis `0E97:0010`). `cboxf` dessine
**immédiatement**, comme `cplot`.

**Le descripteur.** Le nœud pointe sur `ss:0x0B60`, et `cboxf` y écrit trois
champs seulement : `ss:[0B65]`, `ss:[0B66]`, `ss:[0B68]`. Aucune instruction du
binaire n'écrit `0x0B60`, `0x0B62` ni `0x0B64` — ces adresses n'apparaissent
nulle part ailleurs dans l'image. Ce sont donc des valeurs figées, et une seule
lecture les rendait cohérentes : le champ `+8` d'un enregistrement est une
**entrée**, pas un bloc, et `BlockOf` lui ajoute un déplacement de 32 bits ; avec
`w(0x0B60) = 4`, le bloc tomberait sur `0x0B64`.

Ce n'est plus une conjecture. Le segment de données est lisible (voir ci-après),
et il dit :

```
ss:0B60 : 04 00 00 00   un déplacement de 32 bits valant QUATRE
ss:0B64 : 01            type de lutin 0x01
ss:0B65 : 00            couleur       — ce que cboxf écrit
ss:0B66 : 00 00         largeur − 1   — idem
ss:0B68 : 00 00         hauteur − 1   — idem
```

C'est **exactement** la disposition du type `0x01` que `SpriteDuBloc` connaît
déjà : le rectangle plein, couleur en `+1`, dimensions en `+2` et `+4`, moins un
chacune.

**Ce qu'il fait, alors.** Deux écarts, pas deux coins : le rectangle part de la
position de tracé courante — `ss:[0B98]`/`ss:[0B9A]`, celle que `cplot` pose —
et la fait AVANCER. Un écart négatif recule le coin et se retourne. L'encre est
celle de `cink` ; hors VGA, `IMG:6516` n'en garde que deux bits.

**Et la boîte alignée sur seize pixels ?** `IMG:655B` fait `and 0xFFF0` à gauche
et `or 0x0F` à droite avant d'appeler le pilote. Ce n'est pas la surface peinte :
c'est la région à rafraîchir. Le chemin ordinaire du rendu remplit les mêmes
mots (`IMG:3EFB` → `ss:[0C1A]`..`[0C20]`, recopiés en `ss:[0C40]`.. par
`IMG:44B5`) mais aux bornes **exactes** du nœud, sans aucun alignement — et
notre rendu est déjà juste au pixel sur l'écran-titre. Notre fenêtre repeint
tout l'écran à chaque image ; elle n'a l'usage ni de l'une ni de l'autre.

`cdraw` (7A) et `cbox` (7B), eux, sont bien vides sur PC : deux expressions et
`ret`, six octets avant `cboxf` dans le binaire. La ligne et le rectangle
**creux** n'ont pas été portés ; le rectangle **plein**, si.

### Le segment de données est lisible, et il ne contient presque rien

Il a suffi de chercher où le programme dépaqueté pose sa pile :

```
IMG:025E5   mov ax, 0x0C0B
IMG:025E8   mov ss, ax
IMG:025EA   mov sp, 0x0800
```

`cs` vaut zéro dans l'image à plat — vérifié de longue date, `cs:0x6866` y donne
bien la table des vingt-six directions. Donc **`ss:0` est à l'offset image
`0x0C0B × 16 = 0xC0B0`**, et toute variable `ss:[XXXX]` du désassemblage se lit
directement dans le fichier. `re/ssdata.py` le fait.

Ce qui vaut surtout par son **vide** : sur les 10 496 premiers octets, 841 sont
non nuls, en treize plages. Tout le reste est de la BSS que le programme
remplit. Les treize, elles, sont des constantes qu'aucune instruction n'écrit :

| plage | ce que c'est |
|---|---|
| `0B60`, `0B64` | le descripteur de `cboxf` — déplacement 4, type `0x01` |
| `0E35`..`0E42` | quatorze octets décroissants (`CD 9A 7B 66 58 4D 44 3D 38 33 2F 2C 29 26`), juste avant la palette vivante |
| `1143`..`1442` | 768 octets à `FF`, entre la palette vivante (`0E43`) et la palette cible (`1443`) |
| `28C0`..`28EB` | 44 octets en `E8 xx xx CB` — des appels suivis de `retf` : une table de renvois |
| `0BA0`, `0BBA`, `0CC9`, `0E0B`, `1D63`, `1E3D`, `28F8`, `28FC` | de un à trois octets chacune |

Deux de ces plages sont des pistes pour le §6 : la suite décroissante ressemble
à une table d'atténuation, et le tampon de 768 octets à `FF` entre les deux
palettes en fait un **troisième**, dont le rôle reste à établir. Elles ne sont
pas poursuivies ici.

### Une méthode de comptage qui gonflait

Pour savoir qui emploie un opcode, `bcdasm` désassemble chaque `.IO` depuis
toutes les adresses et garde celles qui décodent « assez loin ». Avec le seuil
usuel de 40 instructions, le relevé donnait 12 `cboxf` dans `LOGO.IO` et 39 dans
`OBJET.IO`. En portant le seuil à 200, il n'en reste **zéro** dans `LOGO.IO` et
**deux** dans `OBJET.IO`.

Le bytecode est dense et sans alignement : partir d'un octet quelconque produit
volontiers quarante instructions plausibles, et l'une d'elles tombe un jour sur
`7C`. Les comptes du seuil bas sont du bruit ; seule la **présence** confirmée
par un décodage long tient.

Ce qui vaut aussi pour ce qui a été écrit plus haut : `PLAINE.IO` emploie bien
`cftstmov` et `ctstset` — au seuil de 80, un `ctstset` et quatre `cftstmov`, et
`RPLAINE.IO` cinq et trois — mais pas les trente-quatre du premier relevé. La
conclusion tenait, le chiffre non. `cboxf`, lui, est dans `OBJET.IO` : l'écran
des objets, avec `cbox` à côté de lui — le cadre creux que le portage PC ne
dessine pas, et le fond plein qu'il dessine.

### Où en est le compte

| | avant | après |
|---|---|---|
| portés | 203 | **232** |
| au repli | 29 | **0** |
| non-opérations (`ret` nus) | 24 | 24 |

Le différentiel n'a pas bougé : **7 641 011 pas, zéro écart**, 6 134 484
longueurs comparées. Il ne le pouvait pas — aucun des 29 nouveaux n'est franchi
par les scripts qu'il traverse, et le témoin est creux sur **neuf** d'entre eux
(`54`, `72`, `73`, `76`, `93`, `A3`, `A4`, `CB`, `CC` ; les quatorze autres de
la liste des vingt-trois sont antérieurs à cette séance). Ce
qu'il prouve, c'est qu'aucun des 203 d'avant n'a été cassé en route, ce qui
n'est pas rien : la table jumelle, `CloreRequete` et `clive` ont tous trois été
retouchés.

Ce qui les prouve, eux, est plus modeste et il faut le dire tel quel : le compte
mécanique des `call 0x69A6` pour les gabarits, l'accord d'une seconde lecture
(`clipform`) pour la géométrie du contact, les données de `LOUP.IO` pour la
disposition des formes, et un franchissement réel — `ctstform`, 1 320 fois —
qui n'a jamais rien touché parce que la plaine est vide.


---

## AJ. Quatre tables, pas trois — et « soixante-cinq modes » qui étaient quatre

Le §1 avait montré que la table des opcodes s'arrête à `E6` parce que
`cs:[0x24 + 2 × 0xE7]` est `cs:[0x1F2]`, la table des modes. La même chose se
reproduit deux fois de plus.

```
IMG:69AE   sub ax,ax ; lodsb al ; mov di,ax ; jmp cs:[di + 0x1F2]   les MODES
IMG:2932                                      jmp cs:[di + 0x29C]   les DESTINATIONS
IMG:295A                                      jmp cs:[di + 0x2D8]   ...les mêmes, en « += »
```

`0x1F2 + 0xAA = 0x29C` et `0x29C + 0x3C = 0x2D8`. D'où la carte complète du
segment de code entre `cs:0x024` et `cs:0x314` :

| base | table | entrées | fin |
|---|---|---|---|
| `0x024` | opcodes | 231 (`00`..`E6`) | `0x1F2` |
| `0x1F2` | modes d'opérande | **85** (`00`..`A8`) | `0x29C` |
| `0x29C` | destinations | **30** (`00`..`3A`) | `0x2D8` |
| `0x2D8` | destinations « += » | les mêmes 30 | `0x314` |

Quatre tables contiguës, chacune commençant où la précédente finit, et pas un
octet de séparation.

### Le « += » n'est pas un drapeau, c'est une autre base

`op_1E` (`cstore`) saute sur `cs:[di + 0x29C]`, `op_20` et `op_21` sur
`cs:[di + 0x2D8]`. Le même octet de destination donne donc `mov` ou `add`
suivant l'opcode qui l'a lu. Vérifié entrée par entrée : pour tout code `c`,
`cs:[0x29C + c]` et `cs:[0x2D8 + c]` sont deux gestionnaires jumeaux, l'un
`mov byte es:[bp+di], dl`, l'autre `add byte es:[bp+di], dl` — sauf deux, `36`
(empiler) et `3A` (jeter), où les deux bases donnent le **même** gestionnaire,
l'addition n'y ayant pas de sens.

Notre `ReadDestination(ref p, bool add)` modélisait déjà cela exactement, par un
paramètre côté appelant. Ce qui, en revanche, n'était pas su, c'est que les
« codes de destination `0x42` à `0x76` » du relevé n'existent pas : ce sont les
codes `0x06` à `0x3A` vus depuis l'autre base.

### De soixante-cinq à quatre

L'annexe B annonçait 65 modes sans sémantique. Le compte réel, une fois les
bornes connues :

| | |
|---|---|
| entrées de la table des modes | 85 |
| portées | 79 |
| entrées nulles (`3C`, `3E`) — le mode n'existe pas | 2 |
| **restant à écrire** | **4** |

Les 61 autres étaient des destinations, des destinations « += », ou des modes
déjà portés que le relevé comptait mal (voir plus bas).

### Un second compteur avec le même défaut que le premier

*(La lecture des étiquettes `case` vit désormais dans `re/csutil.py`, dont les
deux relevés se servent : elle ne peut plus être réécrite de travers une
troisième fois.)*

`modes.py`, écrit pour ce §5, cherchait `case 0x([0-9A-F]{2})`. Or
`case 0x8A or 0x8C or 0x8E or 0x90 or 0x92 or 0x94:` porte **six** modes et le
motif n'en voyait qu'un. Le relevé annonçait onze modes à écrire ; il y en avait
quatre. C'est exactement le défaut que `couverture.py` avait eu de son côté, et
il se corrige de la même façon : lire l'étiquette entière, pas son premier
terme. Deux compteurs, le même angle mort, à quelques jours d'intervalle.

### Les quatre derniers, et un cinquième défaut du binaire

- **`96`** (`IMG:7093` → `IMG:702D`) — empile la chaîne courante dans le tampon
  descendant, du dernier octet vers le premier : elle s'y retrouve à l'endroit.
- **`98`** (`IMG:7097` → `IMG:707F`) — échange les deux accumulateurs, puis
  dépile dans le second.
- **`7E`** (`IMG:6E13`) — dépile une chaîne, va jusqu'à son zéro, recule de `dx`
  caractères sans passer avant le début, recopie. Un `right$`.
- **`80`** (`IMG:6E4F`) — devrait être un `mid$`. **Il ne l'est pas.** Il dépile
  un décalage puis une chaîne, recopie **un seul** octet, et n'a aucun retour de
  boucle :

```
6E6E  4A        dec dx
6E6F  AC        lodsb
6E70  AA        stosb
6E71  4A        dec dx
6E72  84 C0     test al, al
6E74  74 08     je   6E7E      ; octet nul -> fin
6E76  85 D2     test dx, dx
6E78  79 04     jns  6E7E      ; dx >= 0 -> fin, SANS ecrire le zero
6E7A  26 C6 05 00  mov byte es:[di], 0
6E7E            fin
```

Aucune instruction de l'image ne saute à l'intérieur de ce bloc — vérifié sur
toute la plage `0x6000`–`0x7800`. Pour une longueur de 1 le résultat est juste ;
au-delà, la chaîne garde la queue de celle qu'on vient de dépiler. Reproduit
tel quel, comme les trois défauts du §AI.

### La comparaison de chaînes avait, elle aussi, deux singularités

`IMG:6FF2` sert les six modes `8A`..`94`, qui étaient portés — mais par un
`string.CompareOrdinal`, qui ne rend ni l'une ni l'autre :

- **La différence se calcule sur un OCTET** (`IMG:7026` : `sub al, ss:[si-1]`),
  et les branchements qui la lisent sont signés. Deux caractères dont l'écart
  dépasse 127 se comparent à l'envers.
- **Une chaîne gauche épuisée vaut ÉGALITÉ.** `IMG:7016` teste l'octet de
  `ss:[0C5A]` *avant* de soustraire : s'il est nul, la routine rend « égal »
  sans regarder plus loin. « A » comparé à « AB » est donc égal ; « AB »
  comparé à « A » ne l'est pas.

Le portage a désormais sa propre `ComparerChaines`, et les deux accumulateurs
`ss:[0C58]`/`ss:[0C5A]` que `IMG:69B8` échange — la réserve notée au §AH est
levée pour les comparaisons ; elle demeure pour `cspicprint` et `cautofile`.

Un détail de fidélité qui a failli passer : `IMG:6FF4`/`6FF9` chargent les
**deux** pointeurs au moment de comparer, pas avant de décoder. Capturer
l'accumulateur de gauche *avant* la récursion — ce que le portage faisait —
diverge dès qu'une sous-expression y touche, par une comparaison imbriquée ou un
mode `98`. Il se lit maintenant après.

### Et l'instrument qui dit ce que tout cela vaut

`ISHAR_MODES=<fichier>` recense les franchissements par octet de mode, et
`modes.py <fichier>` en fait la colonne manquante. Sur l'exécution de
référence :

```
modes d'opérande franchis : 48 distincts, 44 839 130 évaluations
portés mais JAMAIS franchis : 35
  0C 0E 18 22 2C 2E 30 32 34 46 48 66 68 6C 7A 7C 7E 80 84 86 88 8A 8C 8E
  90 92 94 96 98 9A 9E A0 A2 A4 A6
```

**Les six comparaisons de chaînes `8A`..`94` sont dans la seconde liste.** Le
différentiel n'a donc rien validé de la nouvelle `ComparerChaines` : zéro écart
signifiait « jamais appelée », pas « appelée et conforme ». Les quatre modes
écrits ici — `7E`, `80`, `96`, `98` — y sont aussi. Tout ce §5 est *lu*, pas
*vérifié*, et il fallait un compteur pour le savoir plutôt que le supposer.

Ce que la mesure établit en revanche : **48 modes sur 83 sont franchis**, et
44,8 millions de fois. Ceux-là, le différentiel les a bien éprouvés.


---

## AK. Les deux constantes, le tri d'affichage, et l'arbitrage du son

### `ss:1143` : l'ombre du convertisseur

Les 768 octets à `FF` entre la palette vivante (`ss:0E43`) et la palette cible
(`ss:1443`) se sont expliqués d'un coup, à `IMG:0F55A` :

```
0F55A  mov dx, 0x3DA           ; attendre le retour de balayage
0F55D  in al, dx ; test al,8 ; je -3
0F562  mov cx, 0x100           ; 256 couleurs
0F565  mov ax, 0x0C0B ; mov ds, ax ; mov es, ax
0F56C  mov si, 0x0E43          ; la palette VIVANTE
0F56F  mov di, 0x1143          ; ce que le DAC a deja recu
0F572  mov dx, 0x3C8           ; l'index d'ecriture du DAC
0F577  cmpsw / cmpsb           ; trois octets
0F578  jne ...                 ; differents -> ecrire cette couleur
```

C'est l'**ombre du convertisseur** : une copie de ce que le matériel porte
déjà, pour n'envoyer que les couleurs qui ont changé, et au retour de balayage
pour qu'aucune image ne montre une palette à moitié installée. Elle est remplie
de `FF` parce qu'un DAC VGA ne rend que six bits — `FF` ne peut égaler aucune
couleur réelle, et la première passe écrit donc les 256.

Notre fenêtre relit la palette entière à chaque image : l'ombre est une
optimisation dont nous n'avons pas l'usage. Elle est identifiée, pas portée.

### `ss:0E35` : une table de réciproques que rien n'adresse

Les quatorze octets décroissants juste avant la palette :

```
CD 9A 7B 66 58 4D 44 3D 38 33 2F 2C 29 26
205 154 123 102 88 77 68 61 56 51 47 44 41 38
```

La suite est **`t[i] = 615 / (3 + i)`**, à l'arrondi près, pour `i` de 0 à 13 —
vérifiable sur les entiers exacts : `615/3 = 205`, `615/6 = 102`, `615/9 = 68`,
`615/12 = 51`, `615/15 = 41`.

Mais **aucune instruction ne nomme cette adresse** : la paire d'octets `35 0E`
n'apparaît nulle part dans l'image, ni comme immédiat ni comme déplacement.
C'est de la donnée morte, comme la table clavier avec majuscule du §8. La forme
est établie, l'emploi non.

### Le tri d'affichage : la règle d'égalité n'était pas anecdotique

Le dossier disait que la règle de `IMG:42AD` — à trois clés égales, un
enregistrement NEUF passe devant, un autre passe derrière — ne se voyait
« qu'entre deux sprites de mêmes profondeur, ordre et priorité ». Un compteur a
tranché : **249 396 égalités en 3 200 images**, soixante-dix-huit par image.

La passe de mise à jour, `IMG:3F3A`, s'est révélée être un **automate sur
l'octet d'état** de l'enregistrement, et non un tri répété :

| `[rec]` | ce que la passe en fait |
|---|---|
| `0` | déjà placé — elle l'ignore (`IMG:3F45`) |
| `1` | mort — rendu à la liste libre (`IMG:4002`) |
| autre (`0xFF` à la naissance, `IMG:3657`) | projeté, décroché, **réinséré** (`IMG:3FC7`), état remis à zéro (`IMG:42BA`) |

Un enregistrement n'est donc rangé qu'**une fois**, au tic de sa naissance.
C'est ce qui rend le portage tenable : il suffit d'insérer au bon endroit, pas
de retrier chaque tic.

`IMG:4278` fait l'insertion sur trois clés décroissantes — profondeur
(`+0x10`), ordre (`+0x20`), priorité (`+1`) — avec deux règles qu'on ne devine
pas : `IMG:4293` **saute** un voisin dont l'état est négatif (pas encore rangé),
et `IMG:42AD` tranche les égalités par l'état de l'arrivant.

Le portage trie désormais à l'insertion et ne trie plus au tracé. Un second
compteur le contrôle : **zéro paire en désordre** sur 3 200 images, et le compte
d'égalités est le même avant et après — 249 396 des deux côtés, ce qui est
attendu : c'est une propriété des données, pas de la méthode de tri.

### Et ce n'est pas la règle d'égalité qui a changé le rendu

Le rendu a bougé de **1 833 pixels sur neuf images**. Il était tentant de
l'attribuer à la règle de `IMG:42AD` ; c'est faux, et la vérification vaut d'être
écrite. Dans le portage, `neuf` est vrai sur tous les chemins qui mènent à
`InsererTrie` — l'état ne retombe à zéro qu'à `IMG:42BA`, après l'insertion — donc
un arrivant passe TOUJOURS devant ses égaux. Et l'ancien tri donnait le même
ordre : `AllocateRecord` accroche en tête, et un tri stable préserve l'ordre de
la chaîne. Les deux disent « le plus récent devant ». La règle ne pouvait rien
changer.

Ce qui a changé, c'est autre chose, et c'était un vrai défaut : l'ancien code
accumulait les enregistrements de **tous** les éléments dans une seule liste,
puis triait le tout. Or `IMG:4443` boucle sur les éléments par-dessus, et
n'entre dans la chaîne `+6` que d'un élément à la fois :

```
4443  bx = racine + cx        ; l'element
444A  test es:[bx], 0x40      ; cache ? -> suivant
4450  di = es:[bx+2]          ; son noeud
445B  call 0x4535             ; tracer SA chaine
447A  di = [di+6]             ; ...maillon par maillon
```

L'original **ne trie jamais entre éléments**. Un tri global mélangeait les
profondeurs de deux éléments qui n'ont pas à se comparer. C'est corrigé du même
coup, et c'est de là que viennent les 1 833 pixels.

**Ce qui reste non établi :** la comparaison au pixel avec le témoin, qui
demande d'aligner les images — il compte les images rendues, nous les tics, et
son horloge est la vraie. À l'image 400 les deux montrent bien le logo
Silmarils, mais à dix pixels de hauteur d'écart : une phase d'animation, pas un
défaut de tracé. Cet alignement n'a pas été refait ici.

### `csound` : l'arbitrage a toujours lieu

`IMG:08805` compare la priorité d'un bruitage à **cinq** — les quatre voies du
traqueur (`cs:[0xDEAE]` et suivantes, espacées de `0x10`) et le bruitage en
cours (`cs:[0xCEBB]`) — et le refuse s'il perd contre l'une d'elles.

`IMG:0880F` a l'air de sauter tout cela quand l'appareil offre plusieurs voies :

```
0880F  cmp byte cs:[0xE93E], 1
       ja 0x883A                  ; « plus d'une voie » -> accepter d'office
```

`ja` est un « strictement au-dessus ». Or `cs:[0xE93E]` vaut `0` dans l'image
statique et n'est jamais écrit qu'avec `1` (`IMG:08D2C`, `IMG:08D6F`). **Le saut
est mort** : l'arbitrage s'applique toujours.

La cinquième comparaison est portée : `cs:[0xCEBB]` vaut `0x80` au repos
(`IMG:088C9`), donc n'importe quel bruitage passe quand rien ne joue, et un
bruitage en cours ne cède qu'à une priorité au moins égale. Les quatre voies du
traqueur ne le sont pas — leur champ de priorité n'a pas été lu, et un arbitrage
inventé serait pire qu'un arbitrage partiel avoué. La trace marque désormais les
refus.

**Un arbitrage a trois sorties, pas deux.** Introduire une priorité qui persiste
crée aussitôt le risque qu'elle ne retombe jamais. Les deux fins de lecture la
remettaient bien au repos, mais `cdelsound` (`Taire`) la laissait à **zéro** —
et zéro est une priorité légitime : après une coupure, tout bruitage de priorité
négative aurait été refusé pour toujours. Zéro refus dans la trace ne disait
rien là-dessus : aucun son n'était contesté. C'est en relisant les sorties, pas
en lisant le compteur, qu'on le voit.


---

## AL. Une partie jouée, et trois pannes — dont une qui attendait depuis le début

Julien a joué, a fait des rencontres, et tout a cassé : arrêt sur exception,
affichage fautif, et gel. Trois symptômes, et la tentation d'accuser ce qui
venait d'être écrit — la famille du contact, jamais franchie, ou le tri
d'affichage, changé le jour même. Le premier coupable est ailleurs, et il est
plus ancien que tout le reste.

### La trace était sans borne, et toujours active

`Trace.Instruction` ajoutait une entrée par pas franchi — un tuple et une
**chaîne formatée** — dans une `List` que rien ne vidait. Aucune exécution de
mesure ne dépasse vingt mille tics ; une partie jouée, si.

Le chiffre, mesuré : **1 778 594 pas en 3 200 tics**, soit 556 par tic. À
cinquante tics par seconde, c'est **vingt-huit mille pas par seconde**, cent
millions par heure. La liste finit par occuper des gigaoctets — et
`List<T>` ne peut pas dépasser deux gigaoctets de tableau interne : passé une
heure de jeu environ, elle lève `OutOfMemoryException`. Avant cela, la machine
pagine : le jeu rame, puis se fige.

**Un seul défaut, et il explique les trois symptômes.** Il n'était visible ni au
différentiel, ni aux planches-contact, ni au test d'or — aucun de ces bancs ne
joue plus de quelques minutes. Il fallait quelqu'un qui joue.

La trace est désormais **bornée** : on ne garde que les quatre mille derniers
pas, sauf si `ISHAR_TRACE` demande la trace entière. Le recensement par opcode,
lui, reste **exact** : il est tenu à part, dans un tableau de 256 entiers que le
bornage n'atteint pas. Mesuré à 3 200 tics : 217 Mo avec la trace complète,
176 Mo sans — et l'écart croît linéairement, sans plafond.

### Un rapport d'arrêt, parce qu'une partie ne se rejoue pas

`Machine.EcrireRapport` écrit, au moment de l'arrêt : le tic, le type et le
message de l'exception, la pile, le contexte et le PC, l'état des compteurs
d'affichage, la souris, les ressources chargées, et les **trois cents derniers
pas** de la trace. Dans le répertoire des sauvegardes, ou là où
`ISHAR_RAPPORT` le demande.

Le tic 1 est couvert aussi : il s'exécute **hors** de la boucle de la vue, donc
hors de son filet, et un arrêt y remontait nu.

C'est le pendant, pour le jeu, de ce que le différentiel est pour la mesure :
les chemins qu'aucun banc ne traverse ne se documentent qu'au moment où
quelqu'un les emprunte.

### Jouer sans personne : `ISHAR_CLICS`

`ISHAR_CLIC` ne savait poser qu'un point et le marteler. Pour jouer il faut une
suite — amener la souris, la laisser, appuyer, relâcher, aller ailleurs — d'où
`ISHAR_CLICS=tic:x:y[:bouton][,…]`. Une partie ne se rejoue pas à la main : sans
scénario, aucun changement de code ne peut être jugé sur la même séquence.

La carte des commandes, établie en cliquant un bouton à la fois et en regardant
tourner la rose des vents :

```
 (266,57) LA CARTE  (288,57) ?           (310,57) sauvegarde (« DISK »)
 (266,78) ?         (288,79) AVANCER     (310,78) ?
 (266,98) TOURNER   (288,108) reculer    (310,98) TOURNER
```

Le bouton en grille ouvre une **carte** — une grille de cases à la place du
pavé de déplacement, avec un carré rouge pour la position du groupe. De quoi
s'orienter, ce qui manquait cruellement : soixante mille tics de marche au
hasard n'ont pas suffi à trouver la ville.

Et le monde du jeu, une fois qu'on y marche, **se rend au pixel près** : zéro
écart avec le témoin au-delà du quantum du DAC — l'écart maximal par pixel est
de 3, c'est-à-dire l'arrondi de l'expansion six bits vers huit. La mesure au
pixel que le §6 réclamait est donc faite, au moins sur cette image-là.

### Le gel, situé : `op_DC ccancall`, au tic 6 451

En jouant pour de bon — dix pas en avant, un quart de tour, indéfiniment — le
jeu se fige toujours au **même tic**, 6 451. Reproductible à la graine près.

Le situer a demandé trois instruments emboîtés, chacun parce que le précédent
ne suffisait pas :

1. Un **chien de garde** dans la boucle d'image, qui dit l'étape en cours quand
   elle ne change plus. Verdict : `vm tic 6451` — donc pas le tracé.
2. Un marqueur dans `RunTick` : `tache 60`.
3. Un marqueur posé **avant** l'appel au gestionnaire d'opcode. Verdict :
   `DC (ccancall) en B9EFB`.

Le troisième était nécessaire, et la raison mérite d'être retenue : le compteur
de pas ne s'incrémente qu'**après** le retour du gestionnaire. Un opcode qui
boucle est donc invisible à toute garde posée dans la boucle d'exécution — le
budget de 50 000 pas n'est jamais atteint, et rien ne signale rien.

La cause : `ViderEnregistrements` et `UnlinkRecord` portaient, chacun, le même
parcours de chaîne — et tous deux **sans garde**.

```csharp
for (var q = node; q != 0; q = Memory.ReadWord(q + 6))
    if (Memory.ReadWord(q + 6) == rec) { … break; }
```

Une chaîne bouclée y tourne indéfiniment. Le parcours est maintenant écrit une
seule fois, borné, et une sortie par la borne se **compte** au lieu de se taire.

### Le tri à l'insertion était incomplet, et donc nuisible

Restait à savoir d'où venait la boucle. Un interrupteur — `ISHAR_TRI` — a suffi
à trancher, en rejouant deux fois la même partie :

| sur 12 000 tics de jeu | chaînes bouclées | paires en désordre | gel |
|---|---|---|---|
| tri à l'insertion (hier) | **63** | **11 360** | oui, tic 6 451 |
| tri au tracé (avant-hier) | 0 | 0 | non |

Le désordre dit ce qui manque. Ranger à l'insertion suppose qu'un
enregistrement soit **re-rangé quand il bouge**. Dans l'original c'est l'état
`2` — « déplacé » — qui le demande, et `IMG:3F3A` le traite comme le `0xFF` de
la naissance. Rien ici ne le pose : `UpdateRecords` remet tous les états à zéro
à chaque tic. Les profondeurs de la chaîne se figent donc à la naissance, et le
groupe qui avance repeint dans un ordre périmé — **« ça s'affiche mal »**.

Le tri à l'insertion est donc **éteint par défaut**. Il reste écrit, avec son
interrupteur, parce qu'il est juste dans sa partie lue : `rangesprite` du projet
C le confirme mot pour mot. Il lui manque son déclencheur.

*Un portage fidèle à moitié est pire qu'une approximation avouée.* Le tri au
tracé n'est pas ce que fait `START.EXE` ; il ne casse rien. Celui-ci fait la
bonne chose au mauvais moment.

**Correction, le lendemain.** Le tableau ci-dessus a été mesuré sur UN trajet.
Sur un autre — une marche au hasard de soixante mille tics — une chaîne se
casse au tic 3 232 **avec le tri éteint** :

```
CHAINE ABIMEE tic 3232, element E, noeud 05E44 :
  05E44 06A96 068A8 065B0 0FFAC 061FA 06A96 … <-- 06A96 REVU au rang 6
```

`0FFAC` est **hors du réservoir** — la zone des enregistrements va de `05DD0`
à `0A79A`. Un maillon pointe donc sur autre chose que sur un enregistrement.
Ce n'est pas un mauvais rangement : c'est une **écriture égarée**.

La conclusion « c'est le tri » était donc trop rapide. Le tri l'aggrave — 63
cas contre 1 sur des trajets comparables — mais il n'est pas seul en cause. Le
diagnostic tenait sur une comparaison à un seul trajet ; il en fallait deux.
Le compteur signale désormais les maillons hors réservoir explicitement,
plutôt que de les laisser passer pour des cycles.

### Le contrôle d'intégrité que le second interprète porte déjà

`image.c` du projet C teste, à chaque passe, si un maillon se pointe lui-même
(« ERROR: link = 0 ») ou si deux se pointent l'un l'autre (« ERROR: infinite
loop »), et casse la boucle. Qu'un tel contrôle existe dit assez que le cas se
produit. Le même est posé ici, mais il **compte** au lieu de réparer en
silence — `ChainesCassees`, affiché à la fin de chaque exécution. Zéro sur les
bancs actuels.

### Ce que le projet C a confirmé, et ce qu'il n'a pas

`rangesprite` (`image.c`) est sa lecture de `IMG:4278`, et elle concorde avec la
nôtre jusqu'au détail :

```c
if (-1 < linksprite->state                       // IMG:4293 : sauter les etats negatifs
    && linksprite->newd <= newd1
    && (linksprite->newd < newd1
        || (linksprite->cordspr <= cordspr1
            && (linksprite->cordspr < cordspr1
                || (linksprite->numelem <= numelem1
                    && (linksprite->numelem < numelem1
                        || -1 == sprite1->state))))))   // IMG:42AD : neuf devant
    break;
```

Trois clés, l'état négatif sauté, l'égalité tranchée par la nouveauté de
l'arrivant — et l'appelant lui passe toujours la **tête de l'élément** comme
point de départ (`rangesprite(spriteidx, prevspidx, screenidx)`), ce qui
confirme que le rangement est bien par élément et jamais global.

En revanche il n'apporte rien sur `ctstset` : **toutes** ses branches — `master`,
`main`, `experimental`, `cleanup`, `audio` — le laissent en `MISSING`. Le dépôt
distant est d'ailleurs au même commit que notre clone. Sur cette famille-là, il
n'y a pas de second lecteur.


---

## AM. Le rapport d'arrêt a servi le jour même

Julien a rejoué, et le fichier `arret.txt` est arrivé. Il dit trois choses, et
la troisième est la bonne.

```
ARRET au tic 1902 : IndexOutOfRangeException
accès hors image : FFFFFFDE + 1 (taille FFFF0)
   at Ishar.Vm.Machine.RunTask(…) Machine.cs:5267
contexte 05448, PC AF106, dx 0
```

`0xFFFFFFDE` vaut −34, et `RunTask` lit `ctx - 0x24` : donc **`ctx` valait 2**.
La table d'objets portait un contexte absurde. C'est le symptôme, pas la cause.

La queue de la trace donne l'antécédent :

```
ARRET en 6329F : opcode 87 : mode impair 89 en 632A0
```

Un octet de mode IMPAIR, c'est un flux d'opérandes désaligné : l'exécution avait
déjà déraillé. Mais ce n'est toujours pas la cause — et les remarques, elles,
la donnent :

```
[tic 1904] creation d'entite : plus d'enregistrements libres   × 9
```

**Le réservoir d'enregistrements d'affichage était à sec.** Il n'en existe que
500 (`noeuds d'affichage : zone 05DD0, 500 libres`). Une fois vide, plus aucune
entité ne se crée, et tout ce qui suit est faux.

### Ce que la partie disait d'elle-même

Les ressources chargées, dans le rapport, nomment l'endroit : `60 iboishar.IO`
et `61 itaverne.IO` — **l'intérieur d'une taverne**, une scène dense. Et les
entités du tic 1904 se comptent par dizaines, toutes sur l'élément `E`, à des
coordonnées d'intérieur.

Mesuré sur ma propre partie — vingt mille tics de plaine et de forêt —
**9 772 enregistrements pris, 9 597 rendus, crête 190 sur 500**. Dehors, le
réservoir respire. Dedans, il déborde.

Reste à savoir lequel : nous en prenons trop, ou nous en rendons trop peu. Les
compteurs sont désormais posés (`Enregistrements`), et le rapport d'arrêt les
imprime avec la mention **RÉSERVOIR À SEC** quand la liste libre est vide.

### Ce que `cerasall` fait vraiment

En cherchant la fuite, `IMG:3ADB` s'est laissé lire, et il ne fait pas ce qu'on
croyait :

```
3AFA  cmp byte ss:[0BF3], 0
3B00  jne 3B22          ; le drapeau -> suppression EXPEDITIVE
3B02  al = [di]         ; sinon, l'ETAT de l'enregistrement
3B04  js  3B22          ; negatif (0xFF, neuf) -> suppression expeditive
3B08  [di] = 1          ; sinon : marquer « a retirer » et DIFFERER
```

Un enregistrement déjà posé n'est pas rendu tout de suite : il est **marqué
`1`** et c'est la passe de mise à jour (`IMG:4002`) qui le rendra au tic
suivant. Seuls les neufs, et le cas du drapeau, partent sur-le-champ.

Notre `ViderEnregistrements` rend tout immédiatement — plus expéditif, donc pas
la fuite. Mais cela souligne à quel point l'état de l'enregistrement gouverne
tout ce mécanisme : la naissance (`0xFF`), le déplacement (`2`), la mort (`1`),
le repos (`0`). Nous en portons deux sur quatre, et
`UpdateRecords` écrase les autres à chaque tic. C'est la même lacune que celle
qui a fait éteindre le tri à l'insertion (§AL).

### Trois pannes, trois causes, aucune commune

| symptôme | cause | état |
|---|---|---|
| gel après une heure | trace sans borne, `List` au-delà de 2 Go | corrigé (§AL) |
| gel au tic 6 451 | parcours de chaîne sans garde | corrigé (§AL) |
| affichage fautif | tri à l'insertion sans l'état « déplacé » | éteint (§AL) |
| arrêt au tic 1 902 | réservoir d'enregistrements à sec | **ouvert** |

La tentation, au premier symptôme, était d'accuser ce qui venait d'être écrit.
Sur quatre, un seul l'était.


---

## AN. « Tout finit par se superposer » — l'écran n'est jamais effacé

Le troisième symptôme n'était ni un gel ni une fuite. Julien, en combat :

> une fois que je rencontre des méchants je perds l'affichage de mon
> personnage, l'image n'est plus cohérente, je vois plein de monstres, si je
> bouge les boutons de l'écran ne réagissent pas et tout finit par se
> superposer.

La réponse était déjà écrite dans notre propre code, en commentaire de
`Render` : **l'écran n'est pas effacé entre deux images**, et l'effacement
sélectif d'une entité qui bouge ou qui meurt n'est pas porté.

Dehors, cela ne se voyait pas : l'élément de décor repeint l'écran entier à
chaque image, donc tout ce qui traîne est recouvert. En combat, les monstres se
déplacent sur un fond fixe — chaque position qu'ils ont occupée garde son
monstre, le portrait du personnage finit sous les couches, et l'écran devient
une bouillie. Le défaut était connu, classé « cosmétique » parce que seul
l'écran-titre le montrait. Il bloque en réalité tout le jeu.

### Ce que fait l'original, et que nous n'avons pas

Le second interprète le donne en clair (`image.c`) : **deux tampons** et une
**liste de fenêtres sales**.

```c
oldfen();                       // restaurer physic -> logic sur les fenetres sales
image.ptabfen = image.tabfen;   // vider la liste
… affiscr(scene) …              // dessiner, et memfen() par sprite
image.physic = image.logic;     // echanger
image.logic  = oldphys;
```

`memfen()` empile un rectangle, `oldfen()` les restaure tous, `trsfen()` recopie
un rectangle d'un tampon à l'autre. C'est le double tampon à rectangles sales,
au complet. Nous n'avons qu'un tampon, jamais remis à zéro.

C'est aussi ce que devenaient `ss:[0C1A]`..`[0C20]` et leur copie en
`ss:[0C40]` (§AK) : la **fenêtre sale** de l'objet en cours, que `IMG:3EFB`
remplit aux bornes exactes du nœud et que `IMG:655B` aligne sur seize pixels
pour `cboxf`. On les avait identifiées comme « région à rafraîchir » sans voir
qu'il manquait tout le mécanisme qui s'en sert.

### Un interrupteur pour trancher, en attendant le mécanisme

`ISHAR_EFFACE=1` efface l'écran avant chaque image. **Ce n'est pas fidèle** —
les écrans fixes de l'introduction s'éteignent dès que la tâche qui les peignait
meurt — mais c'est le défaut exactement à l'envers, et le comparer dit lequel
gêne où. Vérifié : avec lui, le monde du jeu se rend correctement et
l'écran-titre devient noir.

C'est la même méthode que `ISHAR_TRI` : quand deux comportements sont faux dans
des sens opposés, l'interrupteur vaut mieux que le raisonnement.


---

## AO. La cause première : les contextes de tâche écrasent le réservoir

Le plantage à l'approche des monstres a fini par livrer sa chaîne complète. Il
a fallu descendre quatre étages, et chaque étage n'était que le symptôme du
suivant.

| ce qu'on voit | ce que c'est |
|---|---|
| `IndexOutOfRange`, `ctx` valant 2 | la table d'objets porte n'importe quoi |
| « opcode 87 : mode impair 89 » | l'exécution avait déjà déraillé |
| « plus d'enregistrements libres » × 9 | le réservoir est à sec |
| 212 tenus sur 503, liste libre VIDE | 291 enregistrements introuvables |
| liste libre pointant sur `00060` | le chaînage `+4` a reçu autre chose |
| **`CreateObjectFrom` écrit dans `05E22`** | **un contexte de tâche est dans le réservoir** |

### Le guet

Compter ne suffisait plus, et border non plus : chaque garde posée déplaçait le
symptôme sans le nommer. Il a fallu **prendre l'écriture sur le fait** — un
observateur sur `VmMemory.WriteWord`, actif seulement pour le champ `+4` d'un
enregistrement et une valeur qui n'en est pas un, qui se tait dès qu'il a parlé
et rend la pile d'appel :

```
GUET tic 6372 : ecriture de 00018 dans 05E22 (+4 d'un enregistrement)
   at Ishar.Vm.Machine.CreateObjectFrom(…)
   at Ishar.Vm.Machine.SpawnObject(…)
```

Une demi-journée de raisonnement n'avait pas trouvé ce qu'une pile d'appel a dit
d'un coup. **Quand le raisonnement tourne en rond sur une corruption de
structure, il faut instrumenter l'écriture, pas relire le code.**

### Ce que c'est

`CreateObjectFrom` place le contexte d'une tâche à
`_allocPtr + [0x12] + [0x16] + 0x34` — un allocateur **par avancement**, qui ne
recule jamais. L'original récupère la place par le **compactage du tas**,
`IMG:837D`/`IMG:803B`, que notre propre commentaire décrit déjà :

> *« Sans cela le tas ne se retasse jamais, et il est borné : une tâche retient
> le segment de son code sur seize bits, ce qui plafonne l'adressable à un
> mégaoctet. »*

Il n'est pas porté. Au bout de quelques milliers de tics de créations et de
morts de tâches — et un combat en crée beaucoup — le pointeur atteint la zone
des enregistrements et se met à l'écraser. Le `+4` d'un enregistrement reçoit
un morceau de contexte, la liste libre s'y perd, le réservoir tombe à sec, la
création d'entités s'arrête, et l'affichage part en morceaux.

**Tout ce que Julien décrivait tient là-dedans**, et le manque était listé au
plan depuis longtemps, classé « mémoire », sans qu'on sache qu'il rendait le
jeu injouable passé quelques minutes.

### Les verrous posés en attendant

Le compactage est un vrai morceau. En attendant, la propagation est coupée :
aucun maillon hors du réservoir n'entre dans une chaîne ni dans la liste libre,
et chaque refus se compte (`MaillonsAberrants`). Un réservoir perdu devient
ainsi une anomalie mesurée au lieu d'une partie ruinée — mais **ce ne sont que
des verrous** : la cause reste entière, et le compactage reste à écrire.

### Trois instruments nés de cette chasse

- **`AuditReservoir`** — quand la liste libre se vide, recense les 503
  enregistrements : libres, dans une tâche, dans un élément, **perdus**. C'est
  lui qui a montré que le compte des prises et des rendus pouvait être juste
  pendant que la structure était fausse.
- **`VerifierListeLibre`** — compare, à chaque tic, la LONGUEUR de la liste à
  ce qu'elle devrait être. Le tic où les deux divergent est le seul endroit où
  il vaille la peine de chercher.
- **`ISHAR_GUET=1`** — l'observateur d'écriture ci-dessus.


---

---

## AP. La reprise des contextes, et ce que §AN avait mal lu

### Le tas : reprendre sur place plutôt que compacter

`CreateObjectFrom` allouait par avancement pur. Le §AO l'avait nommé ; voici la
mesure, prise sur une marche ordinaire dans la plaine, graine 4660 :

```
SONDE tic 2600 : blits 166, libres 332, aberrants 0
TAS SATURE tic 2724 : le contexte 05D74..05DDC empiete sur le reservoir [05DD0..0A880]
LISTE LIBRE tic 2730 : liste libre de 0 maillons, 319 attendus
SONDE tic 2800 : blits  76, libres   1, aberrants  216
SONDE tic 6000 : blits  76, libres   1, aberrants 9816
```

La liste d'affichage se fige à 76 et n'en bouge plus : les captures des tics
3 200 et 5 600 sont **identiques au pixel**. L'écran que Julien photographie
n'est pas un écran fautif, c'est un **cadavre** — le jeu a cessé de tourner, et
rien n'efface, donc la dernière image tient.

`KillTask` rend désormais le bloc du contexte mort, et `CreateObjectFrom` le
redemande avant de faire avancer `ss:[0BD8]`. Trois précautions :

- **Fusion des voisins.** Sans elle, mille morts émiettent la zone en trous dont
  aucun ne ressert : la liste libre serait pleine et l'avancement continuerait.
- **Le bloc du sommet se rend au pointeur**, seul moyen que la zone redescende.
- **Une quarantaine d'un tic.** Une tâche peut mourir alors que son contexte est
  encore tenu en variable locale — `op_DE` sur sa propre poignée, `ccancall`.
  Servir sa place à une naissance du même tic la ferait réécrire sous les pieds
  de qui la lit. Un tic d'attente supprime la classe entière.

Ce n'est **pas** le compactage d'origine (`IMG:837D`), et la raison est
inscrite dans le code : l'original compacte parce qu'une tâche retient le
segment de son code sur seize bits, donc la place doit rester d'un seul tenant.
Notre mémoire est plate et les contextes sont désignés par une adresse entière ;
la contrainte n'existe pas. Reprendre sur place obtient le même effet sans rien
déplacer — et surtout sans avoir à relire un `ctx` devenu périmé au milieu d'un
opcode, ce que le compactage fidèle aurait imposé partout où `RunTask` tient son
contexte en paramètre.

`ISHAR_TAS=0` rend l'avancement pur, et rejoue donc la panne à volonté. C'est
l'interrupteur qui tranche, comme `ISHAR_TRI` et `ISHAR_EFFACE` :

| | `alloc` au tic 4000 | verdict |
|---|---|---|
| `ISHAR_TAS=0` | `05D2E`, puis `TAS SATURE` au tic 4274 | réservoir mort, écran figé |
| défaut | `05108`, stable | 20 000 tics sans incident |

Mesuré à 14 000 tics : 90 contextes rendus, 52 repris, un seul trou résiduel,
zéro maillon aberrant, et le jeu se joue — onze images distinctes sur quinze.

### `oldfen`/`memfen` ne sont pas l'effacement

Le §AN concluait qu'il manquait le double tampon à rectangles sales, et donnait
`image.c` en preuve. La lecture était fausse, et la source le dit :

```c
void oldfen(void) {
    for (s16 *tabptr = image.tabfen; tabptr < image.ptabfen; tabptr += 4) {
        …  tvtofen();          // -> trsfen(image.physic, image.logic)
    }
}
```

`oldfen` recopie **physic vers logic** sur les rectangles sales. `logic` est le
tampon arrière, vieux de deux images ; `physic` est ce qui est affiché. Or
physic ne diffère de l'image d'il y a deux tours que dans les rectangles qu'on
vient de salir — les recopier remet donc simplement `logic` à niveau de
`physic`. C'est une **synchronisation de double tampon**, une économie de bande
passante. Ce n'est pas un effacement, et notre tampon unique persistant en est
déjà l'équivalent exact. Le porter n'aurait **rien** changé à l'écran.

Le seul effacement du moteur est `clrfen`, et il est **par élément**. `affiscr`
choisit son tracé sur `numelem`, l'octet `+1` de l'élément :

```c
if ((get_scr_numelem(scene) & 0x10) == 0) { …  chemin par liens …  }
else { …  fenêtre de l'élément ;  if ((numelem & 0x40) == 0) clrfen(); …  }
```

Relevé sur le jeu en marche, nos deux éléments portent `numelem = 0x40` :

```
elE:etat80/num40@(0,0)255x125     el42:etat80/num40@(0,0)319x199
```

Donc ni `clrfen` (bit `0x40` mis), ni carte de fond (`wback` exige le bit `4`),
et le chemin par liens (`inilink`/`iremplink`/`iefflink`/`fenetre`). La valeur
n'est pas un défaut de portage : `op_46` l'écrit depuis le bytecode.

Ce que ce chemin fait, quand une entité bouge, c'est redessiner **tous les
sprites qui coupent la fenêtre sale**, du fond vers l'avant. L'effacement n'est
donc pas une routine : c'est **le sprite de décor**, au fond de la pile, qui
recouvre l'ancienne position. Notre tracé repeint la liste d'affichage entière à
chaque image — un sur-ensemble strict de cette fenêtre-là.

Il serait commode d'en conclure que le décor présent nous met à l'abri de la
traînée. **C'est faux, et nos propres relevés le disent** : sous `ISHAR_TAS=0`
la liste ne s'effondre pas seulement, elle **explose** — `blits 662` au tic
5 000, `blits 661` au tic 7 000, pendant que le décor y est toujours. Une chaîne
d'enregistrements corrompue rend des maillons périmés et dupliqués ; les
repeindre tous produit exactement la superposition de monstres de la photo,
décor compris. Ce qui décide n'est donc pas la présence du fond, c'est la
**santé de la chaîne**.

La cause reste celle du §AO — et le combat, une fois trouvé, le **mesure** au
lieu de le déduire.

### Le combat, enfin rejouable, et l'A/B qui tranche

La route est courte et se joue au clavier seul : vingt pas au sud, un quart à
gauche, vingt pas à l'est, un quart à gauche, et le groupe tombe sur quatre
porteurs de masse vers le tic 2 100.

```bash
KEYS=$(python3 /tmp/jeu.py "a20 g a20 g a30 g a30")   # cf. la route du sud
SDL_VIDEODRIVER=dummy ISHAR_SEED=4660 ISHAR_AUTOKEY="$KEYS" \
  ISHAR_SHOTS=/tmp/j2:20 dotnet run --project Ishar -- --frames 3400
```

Le même combat, au même tic, avec le seul `ISHAR_TAS` pour différence :

| | `ISHAR_TAS=0` | défaut |
|---|---|---|
| `TAS SATURE` | tic **1 684**, avant la rencontre | jamais |
| liste libre | morte au tic 2 043 | 370 maillons, stable |
| `blits` au tic 3 000 | **2** | 128 |
| l'écran | monstres empilés, portrait vidé de son visage, nom rongé en « AR MIR », barres LIFE disparues | quatre monstres distincts, ARAMIR intact, tout le bandeau juste |

C'est **la photo de Julien**, reproduite à la commande : son bandeau affichait
`sprites 1`, nous mesurons `blits 2` au même stade. Le tas était bien toute la
panne.

### Ce que cela règle du §AN

Sur quinze images consécutives de l'approche des monstres, le tracé corrigé ne
**traîne pas** : chaque image montre les silhouettes à leur place, nettes, sans
rémanence de la position précédente. L'hypothèse tient donc, et elle est
maintenant vérifiée là où elle comptait : notre repeinte de la liste d'affichage
entière est un sur-ensemble du redessin par fenêtre sale, et le chemin par liens
(`fenetre`, `calcfen`, `addlink`, `inilink`) n'est **pas nécessaire** pour que le
combat soit lisible.

Ce qui restait à prouver l'a été par la négative, et il faut dire la limite :
c'est **un** combat, contre quatre adversaires, sur quinze images. Rien n'exclut
qu'un autre cas — beaucoup d'entités, un fond qui ne se repeint pas — révèle un
besoin réel. La machine à états à moitié portée que §AM signale (naissance
`0xFF`, déplacement `2`, mort `1`, repos `0`) reste, elle, une lacune connue.
Mais elle n'est plus ce qui empêche de jouer.

### Jouer au clavier, et la route du sud

Julien joue **au clavier**, pas à la souris. Le pavé numérique rend des chiffres
ASCII (table `cs:[0x4BE]`, index `0x47`..`0x53`) : `0x38` avance, `0x32` recule,
`0x34` et `0x36` tournent. `ISHAR_AUTOKEY` enfonce au tic demandé et relâche
deux tics plus tard — une frappe discrète, donc un pas.

L'intro se comprime : des touches tous les quarante tics dès le tic 50 ouvrent
le monde vers le tic 800, contre 1 900 avec l'espacement de trois cents du §AA.
Cela compte, parce que le tic est la seule mesure comparable d'une exécution à
l'autre, et que la photo de Julien est datée du tic 1 480.

```bash
FAST=$(python3 -c "print(','.join(f'{t}:0x31' for t in range(50,1000,40)))")
MARCHE=$(python3 -c "print(','.join(f'{t}:0x38' for t in range(1000,9000,25)))")
SDL_VIDEODRIVER=dummy ISHAR_SEED=4660 ISHAR_AUTOKEY="$FAST,$MARCHE" \
  ISHAR_SHOTS=/tmp/f:200 dotnet run --project Ishar -- --frames 9000
```

La boussole part **S en haut** — la rose est tournée de 180°, N en bas et E à
gauche — donc le groupe regarde déjà le sud et `0x38` seul suffit à suivre la
route décrite. Au bout d'environ soixante-dix pas il bute sur un **fourré**,
avec une tour à l'horizon ; la carte (`(266,57)`) l'y montre en haut à gauche de
la grille.

Marcher droit au sud ne mène qu'au fourré, et **aucun monstre n'y vient** :
huit mille tics d'attente sur place n'ont rien donné. Ce qui en amène, c'est de
**tourner** — une spirale autour du départ (`a20 g a20 g a30 g a30 g a40 …`)
croise les quatre porteurs de masse dès le tic 2 100. La leçon vaut d'être
retenue : chercher une rencontre en ligne droite, c'est buter sur le premier
obstacle et n'explorer plus rien. Le détour amène aussi la cinématique de
**Krogh**, qui se rend parfaitement — plein écran, palette juste — et qui suit
la mort du groupe : quatre adversaires en armure contre des personnages de
départ, l'issue n'est pas douteuse.


### L'instrument

`ISHAR_SONDE=N` met sur une même ligne la taille de la liste d'affichage et la
santé du réservoir. Les instruments existants disaient QUE le réservoir mourait ;
celui-ci dit ce que l'écran en subit. Le relevé « blits 152 → 76, libres 346 → 1 »
au même tic est ce qui a relié la corruption du tas à l'image figée — deux
symptômes que rien ne rapprochait tant qu'ils étaient mesurés séparément.


---

## AQ. Le sac qu'on n'attrape pas : l'objet porte n'est jamais dessine

Julien, une fois le tas repare et un combat gagne :

> je n'arrive pas a attraper le sac avec ma souris pour le deposer sur aramir.

### Ce qui marche, et qu'il fallait etablir d'abord

Le reflexe serait de chercher un opcode manquant. Trois mesures l'ecartent :

- **Le releve des opcodes a effet perdu est VIDE** pendant tout un combat et
  toute une manipulation d'objet. Rien ne se consomme sans agir.
- **Le clic repond** : sur le portrait, la fiche d'equipement s'ouvre — epee en
  main gauche, main droite libre.
- **Le glisser-deposer aboutit** : presser sur la case de l'epee, deplacer
  bouton enfonce, relacher sur l'autre case, et l'epee change de main.

Le mecanisme est donc entier. Ce qui manque est ailleurs.

### Ce qui manque : le retour visuel, en entier

En suivant l'etat du pointeur tic par tic (`ISHAR_POINTEUR=1`) :

```
tic 1603 : op_85 pointeur cache        <- au moment ou l'on prend l'objet
   ...219 tics de transport...
tic 1903 : op_84 pointeur visible      <- au moment ou on le repose
```

Le script **cache la fleche exprès** pendant qu'on porte un objet : c'est
l'objet qui doit prendre sa place. Or, sur ces 219 tics :

- la liste d'affichage ne bouge pas d'un blit (149 avant, 149 pendant) ;
- aucun blit n'existe pres de la souris, hors decor ;
- **zero** `cdefmouse`, **zero** `cmouson`, et un seul `cput`.

Entre l'instant ou l'on saisit et celui ou l'on lache, l'ecran ne montre donc
**ni pointeur ni objet**. On vise a l'aveugle. C'est exactement ce que decrit
Julien : le sac ne se laisse pas attraper parce que rien ne dit ou est la souris
ni ce qu'elle tient.

La boucle du script de souris, relevee dans la trace, est pourtant complete :
`cmouse` (lire), `cerasall` (effacer), `cset` (poser la position) — une fois par
tic. `cerasall` rapporte « 0 entite(s) » a chaque passage : la tache n'a aucun
sprite a effacer.

Il serait tentant d'en conclure que le branchement menant au `cput` n'est jamais
pris. **C'est faux, et la trace le dit** : il l'est exactement une fois.

```
0076af 1f ceval  (-1)                      <- pris
0076bb 2f cswitch2 table (-40) -> entree 30
00786c 48 cput   entite (bloc 42) x1       <- une seule fois pour 119 cerasall
```

Le defaut n'est donc pas « la pose ne s'execute jamais » mais « elle s'execute
une fois et ne laisse rien ». Et le rendu est hors de cause : un compteur des
enregistrements que `DisplayList` JETTE — lutin irresoluble, element masque —
reste **fige a 52/69** pendant toute la manipulation. Rien n'est ecarte au
trace ; l'enregistrement n'entre simplement jamais dans la chaine.

C'est la que reprendra le travail, et la question est etroite : pourquoi le
`cput` du tic de saisie ne laisse-t-il pas d'enregistrement sur la tache que
`cerasall` interroge ensuite ?

### Un defaut d'entree, lui, trouve et corrige : le clic qui se perd

La boucle de la vue **draine tous les evenements SDL** avant de faire tourner le
moindre tic :

```csharp
while (SDL.PollEvent(out var e)) { … Handle(in e); }   // tout le lot
…
_machine.RunTick(50_000);                               // puis la VM
```

Un appui suivi de son relachement dans le meme lot laisse donc le masque a zero,
et la VM **ne voit jamais rien passer**. L'original n'avait pas ce probleme : le
gestionnaire d'INT 33h s'executait entre les instructions du jeu, a une
granularite bien plus fine que l'image. Le second interprete resout la meme
difficulte de la meme facon :

```c
u8 lb_seen = mouse.lb || mouse.lb_clicked;      // sys_consume_mouse()
```

L'etat courant **ou** un clic survenu depuis la derniere lecture. `MouseButtons`
memorise desormais les bits qui s'allument, et `op_86` les consomme.
`ISHAR_CLIC_MEMO=0` rend la lecture crue.

Une reserve a porter au compte de cette correction : **elle n'est pas
demontree**. Le harnais `ISHAR_CLICS` tient toujours le bouton un tic entier, et
ne sait donc pas produire le clic qui se perd ; l'A/B sur un clic d'un tic donne
deux images identiques. La correction s'appuie sur la lecture du code et sur le
temoin, pas sur une mesure. Elle ne peut rien casser — un clic tenu se lit comme
avant — mais c'est au joueur de dire si elle change quelque chose.

### La route du combat, et ce qu'elle a coute

Trouver un combat a demande de comprendre que **marcher droit ne suffit pas** :
plein sud on bute sur un fourre et huit mille tics d'attente n'amenent personne.
C'est en **tournant** qu'on croise du monde. La spirale du §AP y mene au tic
2 100. Gagner est une autre affaire : un personnage de depart seul contre quatre
porteurs de masse survit parfois, tue rarement, et le sac n'est pas tombe.

Le contournement qui a permis d'avancer sans sac : **jeter puis reprendre un
objet qu'on possede deja**. L'epee d'Aramir rejoue la meme interaction que le
sac, a volonte, en mille tics. Quand la scene reelle est hors d'atteinte, il
faut chercher la scene equivalente.


---

## AR. Deux curseurs a l'ecran

Julien : « le curseur de linux reste present par dessus le curseur souris du
jeu ».

Sur la machine d'origine il n'y en a qu'un : le pilote INT 33h pose `ss:[0CB4]`
dans la memoire video et rien ne flotte au-dessus. La fenetre SDL, elle, laisse
celui du bureau — decale de celui du jeu par le letterbox et la mise a
l'echelle, puisque l'un est en pixels d'ecran et l'autre dans le repere 320x200.
On suit des yeux le mauvais des deux, et on vise faux.

`SDL.HideCursor()` a la creation de la fenetre. `ISHAR_CURSEUR_HOTE=1` le garde.

Ce commutateur n'est pas de la coquetterie, et la raison tient au §AQ : tant que
le pointeur du jeu peut disparaitre — ce qu'il fait des qu'on porte un objet —
le curseur du bureau reste le SEUL repere a l'ecran. S'en priver sans reserve
rendrait ce moment-la injouable au lieu de simplement laid. Les deux defauts se
tiennent, et il faut les lever dans cet ordre : d'abord l'objet porte, ensuite
seulement on pourra masquer l'hote sans filet.


---

## AS. La tete double : un enregistrement orphelin, trace pour toujours

Julien, sur une capture de combat : « la tete des monstres est parfoit double
quand ils bougent sur place ».

### La mesure

`ISHAR_DUMP_TIC` vide la liste d'affichage d'un tic, avec l'ADRESSE du lutin de
chaque bloc — deux entrees partageant la meme adresse a quelques pixels d'ecart
sont un doublon. Au tic 2140, le lutin `438D6` (32x26, le casque a cornes)
apparait **cinq fois** pour **trois** monstres :

```
438D6 en (183,47)   438D6 en (61,47)
438D6 en (169,58)   438D6 en (112,58)   438D6 en (47,58)
```

Marquees sur l'image, les boites ne laissent aucun doute : deux des trois
monstres portent deux tetes, decalees de (14, -11). Le troisieme — le seul dont
la tache tourne encore — n'en a qu'une.

Et le doublon est **fige** : aux tics 2133-2137 la tete vivante passe de
`(169,58)` a `(174,61)` pendant que `(183,47)` ne bouge pas d'un pixel.

### La cause

`ISHAR_ENR=1` dit chaque enregistrement alloue ou reutilise, avec sa tache :

```
tic 2043 : ALLOUE 065FC / 0788A / 06694        (contexte 050DA)   3 couches
tic 2045 : reutilise 065FC / 0788A / 06694
tic 2045 : ALLOUE 066E0                        <-- une QUATRIEME couche
tic 2048 : reutilise 065FC / 0788A / 06694     <-- plus que trois
```

La pose du tic 2045 demande quatre couches ; la tache n'en a que trois, elle en
alloue une de plus. Au tic 2048 la pose n'en demande plus que trois : le
quatrieme enregistrement n'est **plus jamais reclame, jamais libere**, et
`UpdateRecords` le remet a l'etat 0 — « pose » — a chaque tic. Il reste donc
dans la chaine de l'element et se trace indefiniment, avec le contenu qu'il
avait au tic 2045.

Le script du monstre n'appelle aucun effacement : ni `cerase`, ni `cerasen`, ni
`cerasall`. Il se contente de reposer ses couches. Rien, chez nous, ne ramasse
celle qui reste.

C'est la lacune que le §AM nommait sans en mesurer la portee : « la naissance
(`0xFF`), le deplacement (`2`), la mort (`1`), le repos (`0`). Nous en portons
deux sur quatre. » Il manque le sort de l'enregistrement qu'une pose plus courte
laisse derriere elle.

### Le compte de couches est JUSTE — desassemble, pas suppose

Deux lectures s'opposaient : ou bien il manque le ramassage de l'enregistrement
non reclame, ou bien `SpawnEntity` cree une couche de trop. `IMG:3435` tranche :

```
03435  sub cx, cx
03437  mov cl, [bx+1]        ; cx = N
0343A  inc cx                ; cx = N+1
0343E  jmp 0x34ad            ; on saute DIRECTEMENT sur le `loop`
034AD  loop 0x3441           ; decremente d'abord, branche ensuite
```

`cx = N+1`, puis saut sur le `loop`, qui decremente **avant** de brancher : le
corps s'execute exactement **N** fois. Notre `var count = ReadByte(child + 1)`
est donc juste, et l'hypothese de la couche en trop est morte.

`IMG:34B7` (le placement) a ete relu de la meme facon, instruction par
instruction : chemin de couche (`ss:[0C13]`), recherche de cle (`call 35CF`),
avance sur les enregistrements deja reclames (`call 35AE`), allocation
(`call 3626`) **sans** marquage, marquage a `2` sinon avec le `js` qui epargne
l'etat negatif. Notre `CreateRecord` en est une transposition exacte.

Le defaut n'est donc ni dans le compte, ni dans le placement.

### Ou est la divergence : `UpdateRecords` n'est pas un portage

Notre passe de mise a jour parcourt la chaine de la **tache** (`+4`) et ecrit 0
partout. L'originale, `IMG:3E55`, parcourt la chaine de l'**element** (`+6`) et
AIGUILLE sur l'etat :

```
03EB5  mov al, [di]           ; l'etat de l'enregistrement
03EB9  je  0x3E9E             ; 0     -> passe au suivant, intact
03EC7  cmp al, 2   -> 0x409B  ; 2     -> deplace : replace
03ECE  cmp al, 0xFF -> 0x4084 ; 0xFF  -> neuf : place
03ED2  jmp 0x40B4             ; le reste (1) -> MORT : retire
```

Quatre etats, quatre traitements. Nous n'en distinguons aucun. C'est exactement
la lacune du §AM, et elle est maintenant situee a l'instruction pres.

`IMG:3CEB`, le pre-passage, a ete lu aussi : il ajoute a l'element le deplacement
en attente (`+0x2A..0x2E`, pose par `op_38`), puis marque a `2` tous les
enregistrements de sa chaine restes a `0`. Ce n'est pas le ramassage cherche.

### Ce qui reste ouvert, et pourquoi on s'arrete la

Personne, dans ce qu'on a lu, ne marque l'orphelin a l'etat `1`. Le script du
monstre n'efface pas — verifie opcode par opcode sur les tics 2043 a 2050 : ni
`cerase` (4A), ni `cerasen` (4B), ni `cerasall` (50/DC). Tant qu'on n'a pas
trouve QUI condamne un enregistrement qu'une pose plus courte laisse derriere
elle, ecrire le retrait serait inventer une regle et non en porter une.

Le portage complet de `IMG:3E55` — les quatre branches, sur la chaine de
l'element — est le prochain morceau, et il est bien delimite.

### Une lecon d'instrument, payee comptant

La premiere version de la sonde `ISHAR_ENR` s'etait inseree en `else if` **avant**
le `Memory.WriteByte(rec, 2)` d'origine, et l'avalait des que la sonde etait
active. Elle faisait alors « constater » que quatre couches se rabattaient sur un
seul enregistrement — un defaut spectaculaire, entierement fabrique par
l'observateur. Il s'en est fallu d'une relecture pour qu'il entre dans ce
journal comme un fait.

**Une sonde qui se met sur le chemin du code qu'elle observe ne mesure plus
rien.** Elle se lit avant, jamais a la place.


---

## AT. Ce que le C apprend sur le curseur — et ce qu'il ne faut pas en tirer

Julien precise le symptome : « quand tu cliques sur le sac ton pointeur prend
alors la forme du sac mais il ne bouge plus ». Le pointeur CHANGE de forme —
donc `cdefmouse` est bien franchi, ce que le chemin de l'inventaire (§AQ) ne
faisait pas. Deux chemins distincts, donc, et c'est celui de l'objet AU SOL qui
compte.

### Ce que le second interprete montre

```c
void sys_enable_mouse(u8 enable) {
    mouse.enabled = enable;
    if (!mouse.enabled) alis.desmouse = NULL;   // cacher EFFACE le dessin
    dirty_mouse = true;
}

static void cdefmouse(void) {
    ...
    u8 *ptr = alis.mem + addr + xread32(addr);
    if (*ptr == 0 || *ptr == 0x10 || *ptr == 0x14)   // format VALIDE seulement
    { alis.desmouse = ptr; set_update_cursor(); }
}
```

Et surtout : `sys_dirty_mouse` construit un **curseur materiel SDL** a partir de
`desmouse`, dimensionne par l'en-tete du lutin (`+2`, `+4`). Chez le temoin le
pointeur du jeu EST le curseur systeme : il suit la souris nativement et ne peut
pas se figer. Chez nous il est peint dans le tampon a `MouseX/MouseY`.

**Consequence a retenir : si notre image se fige, le curseur se fige avec elle.**
Chez le temoin, non. Le meme symptome n'a donc pas la meme cause de part et
d'autre, et « le pointeur ne bouge plus » peut vouloir dire « la VM ne tourne
plus » sans que rien ne soit casse dans le curseur.

### Quatre points verifies FIDELES, par desassemblage et non par lecture du C

Le temoin vient de l'Atari ; notre cible est le binaire PC. La ou les deux
different, c'est le PC qui tranche. Chaque point a ete desassemble :

| point | temoin | PC | notre portage |
|---|---|---|---|
| `csetmouse` retranche 1 | non | **oui** (`IMG:12A7` : `sub dx,1 / sub cx,1`) | oui — fidele |
| la lecture rajoute 1 | — | **seulement si `[2896]==0`** (`IMG:1284`), donc jamais en VGA | non — fidele |
| taille du curseur | en-tete du lutin | **16x16 en dur**, ecrete a 184/304 (`IMG:F8CC/F8DE`) | 16x16 — fidele |
| pas de la source | largeur reelle | **16 octets** (`IMG:F8F6 : mov ax,0x10 / sub ax,dx`) | 16 — fidele |
| `cdefvect` | `1 + 3n + 3` | — | `1 + 3n + 3` — identique |

L'asymetrie `csetmouse`/`cmouse` — retrancher un sans jamais le rendre — est
donc **dans le binaire d'origine**, pas dans notre portage. Elle avait tout d'une
piste ; elle n'en est pas une.

### Le seul manque avere : `cdefmouse` fait plus chez nous que poser une forme

`IMG:665C` en entier :

```
0665C  mov ss:[0C15], 0        ; table du script courant
06662  call 0x69A6             ; l'operande
0666E  call 0x3A4A             ; resout l'ENTREE de table -> bx:ax
06671  mov ss:[0B2E], bx       ; on la garde
06676  mov ss:[0B30], ax
0667A  call 0x39F5             ; resout le BLOC -> bx:ax
0667D  mov ss:[0CB4], bx       ; le DESSIN du curseur   <- seul point porte
06682  mov ss:[0CB6], ax
06688  les di, ss:[0BE8]       ; + ss:[0CAE] : une structure « pointeur »
06697  mov es:[di+8], cx       ; on y range l'ENTREE
066A0  mov es:[di+0xA], cx
```

Nous ne portons que `ss:[0CB4/0CB6]`. Les deux ecritures en `+8`/`+0xA` de la
structure designee par `ss:[0BE8] + ss:[0CAE]` ne sont pas faites. Or
`IMG:6767`, juste a cote, lit `es:[di+0x0C]`/`+0x0E` de cette meme structure et
ecrit `+0x16`/`+0x18` — position courante et position nouvelle. Il y a donc une
**entite pointeur** avec sa geometrie, que `cdefmouse` renseigne et que nous
ignorons.

C'est la piste, et elle est etroite : identifier `ss:[0BE8]` et `ss:[0CAE]`,
puis porter les deux ecritures.

### Le depart, tranche : ce n'est pas un gel

Le bandeau F1 continue de monter pendant que le pointeur est fige. La VM tourne
donc, et le defaut est bien dans le pointeur.

### Ce que la mesure a ensuite elimine

- **`csetmouse` n'est jamais franchi.** Aucun `op_88` de toute une partie : le
  script n'impose jamais la position. Elle ne vient que des evenements SDL.
- **La tache de souris ne dort pas.** `ctx 046B6` lit `op_86` a chaque tic et
  voit le deplacement (120,80 -> 130,70 -> 140,60).
- **Le test de zone est correct.** Le bytecode a `006B22` se decode en
  `glob16[0x76] < 0x100` ET `glob16[0x78] > 0x48` — soit « la souris est-elle
  dans la vue 3D » (256 x 126, l'ordonnee comptee a l'envers : `199 - y`).
  Verifie des deux cotes : `0` souris dans le bandeau, `-1` souris dans la vue.
  Notre VM l'evalue juste.

Le cycle d'entretien de l'objet porte est donc `cerasall` -> `cset` -> `cput`,
une fois par tic. Un objet qui ne suit plus, c'est ce cycle qui s'interrompt.

### Le manque avere : le curseur est une ENTITE, et nous n'en faisons pas une

`IMG:40D9` range la position projetee d'un enregistrement dans `[di+8]` et
`[di+0xA]` — donc ces deux champs sont le pointeur de lutin resolu **d'un
enregistrement**. Or `cdefmouse` (`IMG:665C`) ecrit exactement la, dans la
structure designee par `ss:[0BE8] + ss:[0CAE]` :

```
0666E  call 0x3A4A          ; resout l'ENTREE de table
0667A  call 0x39F5          ; resout le BLOC
0667D  mov ss:[0CB4], bx    ; le dessin du curseur    <- seul point porte
06688  les di, ss:[0BE8]    ; + ss:[0CAE]
06697  mov es:[di+8], cx    ; le lutin de l'ENREGISTREMENT du curseur
066A0  mov es:[di+0xA], cx
```

**Le curseur de l'original est un enregistrement**, et `cdefmouse` lui echange
son lutin en place. Nous ne tenons qu'un `PointeurBloc` peint a part. Les deux
ecritures ne sont pas portees.

`IMG:6767`, qui deplacerait cet enregistrement en ecrivant ses champs `+0x16` /
`+0x18`, est en revanche **du code mort** dans la version PC : aucun `call`,
aucun `jmp`, aucune entree de table n'y mene — verifie par balayage de tout le
binaire. La piste s'arrete la, et il ne faut pas la prolonger par raisonnement.

### Ce qu'on ne peut pas conclure d'ici

L'etat exact de Julien — un objet PRIS AU SOL, accroche au curseur — n'a pas ete
reproduit. Le glisser depuis l'inventaire emprunte un autre chemin : il ne
franchit jamais `cdefmouse`. Faute de sac, la derniere marche manque.


---

## AU. Le curseur de l'original, identifie en entier — et pourquoi le porter ne servait a rien

La piste du §AT etait : `cdefmouse` ecrit dans une structure a
`ss:[0BE8] + ss:[0CAE]` que nous ignorons. Elle a ete suivie jusqu'au bout.

### Les deux adresses

- **`ss:[0BE8]`** : la base de la zone des enregistrements. Le §AL l'avait deja
  nommee a propos de `cboxf` (« la zone des enregistrements `ss:[0BE8]` decalee
  de `ss:[0BF0]` »).
- **`ss:[0CAE]`** : le deplacement de l'**enregistrement 3** — celui que notre
  propre `InitContexts` initialise deja, sentinelle `0xFE`, `+0x0C`/`+0x0E` a
  zero. Ecrit une seule fois, a l'initialisation (`IMG:78A2`).

Donc `ss:[0BE8] + ss:[0CAE]` est **l'enregistrement du curseur** : `+8`/`+0xA`
son lutin, `+0x0C`/`+0x0E` sa position ecran, `+0x22` son miroir.

### A quoi il sert vraiment

`IMG:12981`, le trace du curseur par le pilote (`lcall 0E97:0020`) :

```
12986  add di, ss:[0CAE]      ; l'enregistrement 3
1298B  mov byte [di+0x22], 0
1298F  mov ax, ss:[0CA6]      ; X du curseur
12993  mov [di+0x0C], ax      ; -> sa position ecran
12996  mov ss:[0C40], ax      ; -> et la FENETRE SALE
```

Et `IMG:44AB` le relit pour composer la meme fenetre. L'enregistrement 3
n'existe donc que pour **integrer le curseur au mecanisme de fenetres sales** —
celui que nous n'avons pas, et que notre save-under remplace.

**Conclusion : porter les ecritures de `cdefmouse` ne changerait rien
d'observable.** La piste est un cul-de-sac, mais un cul-de-sac ETABLI. C'est
tout ce qu'on demandait a la piste 1.

### Le mecanisme complet, pour memoire

```
IMG:670D   ; le rafraichissement, appele quand la souris peut avoir bouge
  cmp [0CB1], 0 / js ret     ; curseur cache -> rien
  add [0CB2], 1 / jne ret    ; garde de reentrance
  call 1259                  ; lit la souris
  cmp ax, [0CA6] ...         ; a-t-elle bouge ?
  lcall 0E97:001C            ; EFFACE a l'ancienne place
  mov [0CA6], ax             ; retient la nouvelle
  lcall 0E97:0020            ; REDESSINE
```

`ss:[0CB1]` : 1 visible, `0xFF` cache — pose par `cmouson`/`cmousoff`.
`ss:[0CB2]` : la garde de reentrance, reamorcee a `0xFF` par `cmouson`.
`ss:[0CB4]` : le dessin, pose par `cdefmouse`.

Notre `PointeurARedessiner` porte le nom de `ss:[0CB2]` mais n'est **lu nulle
part** : il ne commande rien. A retirer ou a brancher, mais pas a laisser en
faux temoin.

### Ce qui a ete fait a la place : le curseur materiel

Le second interprete tient le curseur du jeu pour un curseur **systeme** —
`sys_dirty_mouse` batit un `SDL_Cursor` depuis `desmouse` et le pose. Nous
faisons desormais pareil : `MajCurseurMateriel` accorde le curseur SDL sur ce
que la VM demande (la forme de `cdefmouse`, la visibilite de
`cmouson`/`cmousoff`), signature (bloc, palette) pour ne le rebatir que lorsque
l'un des deux change.

La deviation est assumee et son interet est precis : **un curseur materiel est
deplace par le serveur graphique, pas par notre boucle**. Il ne peut ni se
figer, ni prendre du retard, ni laisser de trainee. `ISHAR_CURSEUR=peint` rend
l'ancien comportement.

### La reserve etait fondee : c'est une ENTITE, pas le curseur

Le bandeau F1 a tranche. Julien : « le curseur de la souris est bien vu bougeant
mais le sac non ». Le curseur suit donc la souris ; l'objet porte, non. Ce qui
se fige est un **enregistrement**, pas le pointeur — et le curseur materiel,
utile par ailleurs, n'y changera rien.

`cset` (`IMG:3B86`) a ete desassemble pour en avoir le coeur net : il n'ecrit que
`es:[bp]`, `+2`, `+4` — la position de la tache — et **ne marque aucun
enregistrement**. Notre portage est identique. Des deux cotes, donc, une entite
ne suit sa tache que si le script la **REPOSE** a chaque tic.

La question restante est donc unique et etroite : la tache qui tient le sac
repose-t-elle, ou pas ? `ISHAR_SAC=1` rend une ligne par tic —

```
SAC tic 1079 : souris (0,0) b0 blits 143 pointeur 10D20 | poses : 04FB0x9 04E82x35 ...
SAC tic 1714 : souris (130,70) b1 blits 149 pointeur cache | poses : AUCUNE POSE
```

— la souris, la taille de la liste d'affichage, l'etat du pointeur, et QUI a pose
une entite pendant ce tic. `AUCUNE POSE` pendant que la souris bouge dit que le
script saute la pose ; une pose par tic dirait que le defaut est dans notre
placement. Rien d'autre a l'ecran ne separe ces deux pannes.


---

## AV. Le sac est pose UNE fois, puis abandonne

Le releve `ISHAR_SAC=1` d'une vraie partie, au moment du ramassage :

```
tic 1074 : souris (143,115) b0 blits 171 pointeur 10D20 | AUCUNE POSE
tic 1075 : souris (143,115) b1 blits 171 pointeur 10D20 | poses : 04D22x1
tic 1076 : souris (143,115) b1 blits 171 pointeur cache | AUCUNE POSE
tic 1085 : souris (129,101) b0 blits 171 pointeur cache | AUCUNE POSE
tic 1147 : souris (167,118) b0 blits 171 pointeur cache | AUCUNE POSE
```

Tout y est :

- Le clic (`b1`) au tic 1075 fait poser **une** entite par la tache `04D22`.
- `blits` ne bouge pas (171 avant, 171 apres) : l'enregistrement a ete
  **reutilise**, pas cree. Le sac qui etait au sol vient d'etre replace, une
  fois, a l'endroit du clic.
- Le tic suivant, le pointeur passe a `cache` (`cmousoff`).
- Ensuite la souris parcourt tout l'ecran — et **plus une seule pose**, jamais.

Ce que le joueur prend pour « le pointeur a pris la forme du sac » est donc le
**sac lui-meme**, immobile a l'endroit du clic, pendant que la fleche s'efface.
Il ne suit pas la souris parce que personne ne le repose.

`cset` (`IMG:3B86`) ayant ete desassemble — il n'ecrit que la position de la
tache, sans marquer aucun enregistrement — il n'existe, ni chez nous ni dans
l'original, de mecanisme qui ferait suivre une entite toute seule. La seule
question qui reste est donc : **quelle branche le script prend-il apres le
clic, et pourquoi ne repose-t-il pas ?**

`ISHAR_SAC=2` la capture sans rien demander au joueur : le masquage du pointeur
sert de declencheur — c'est le seul repere fiable — et la dictee est bornee a
trois tics et 1200 lignes. De quoi lire une decision de script sans reclamer une
trace de cinquante megaoctets pour en extraire deux cents pas.


---

## AW. `IMG:3C97` — une tache qui bouge emmene ses entites, et nous ne le faisions pas

C'est la cause du sac qui ne suit pas la souris. Elle a demande d'aller jusqu'au
bout de la chaine, et chaque etage a ete mesure avant le suivant.

### Ce que la dictee a montre

`ISHAR_SAC=2`, resserre sur la seule tache qui avait pose l'objet, sur huit tics
et sans troncature. Sa boucle complete, identique a chaque tic :

```
12597  ceval (0)                  ; gestionnaire « avant »
1259A  cbz8  branche 1258A
1258A  cstore 148 := var16[0]     ; sa position X = souris X
12590  cstore  79 := var16[4]     ; sa position Z = 199 - souris Y
--- puis le fil principal ---
12959  ceval (0)                  ; un raccourci clavier, legitimement faux
12968  cbz24 branche 12985        ; cede le tic
```

**La tache suit la souris au pixel** — (148,120) a l'ecran donne bien (148,79) —
et ne repose JAMAIS son entite. Or `IMG:3554` etablit que l'enregistrement porte
une COPIE de la position de sa tache, prise a sa naissance, et `IMG:36E1` que la
projection la lit telle quelle. Rien, donc, ne devrait faire suivre le sac.

### La routine manquante

Elle est juste apres celle qui sauve la position, et elle n'avait jamais ete
lue :

```
03C97  ; IMG:3C97
03C9A  mov ax, es:[bp]        ; position ACTUELLE de la tache
03C9E  sub ax, ss:[0BFA]      ; moins la position SAUVEE -> le deplacement
03CB5  jne 0x3CC2             ; l'un des trois est-il non nul ?
03CBF  jmp 0x3CE7             ;   non -> rien
03CC7  mov di, es:[bp-0x18]   ; la chaine d'enregistrements DE LA TACHE
03CCF  cmp byte [di], 0
03CD4  mov byte [di], 2       ; marque « deplace », sans ecraser un 0xFF
03CD7  add [di+0x16], ax      ; ET TRANSLATE l'enregistrement du deplacement
03CDA  add [di+0x18], cx
03CDD  add [di+0x1A], dx
03CE0  mov di, [di+4]         ; l'enregistrement suivant
03CE5  jne 0x3CCF
```

Et l'ordonnanceur (`IMG:2655`) l'encadre en deux endroits :

```
0267D  call 3C76   ; sauve      \  autour du gestionnaire « avant »
02680  call 26EB   ; execute    |
0268B  call 3C97   ; translate  /

026A3  call 3C76   ; sauve      \  autour du fil principal
026AF  call 26EB   ;            |  et du gestionnaire « apres »
026DD  call 3C97   ; translate  /
```

Une entite ne suit donc pas sa tache par projection : elle est **translatee du
meme deplacement**, explicitement, deux fois par tic.

### Pourquoi le manque avait tenu si longtemps

Les monstres **reposent** leurs couches a chaque tic (§AS) : la copie est alors
recalculee a la naissance de l'enregistrement, et le manque ne se voit pas. Seul
un objet pose UNE fois puis simplement deplace — l'objet qu'on ramasse — le
revele. C'est le cas le plus rare du jeu, et le seul qui l'expose.

### Les fausses pistes, et ce qu'elles ont coute

Chacune paraissait tenir, et chacune a ete tuee par le desassemblage :

| piste | verdict |
|---|---|
| `csetmouse` retranche 1 sans que la lecture le rende | **fidele** (`IMG:12A7`, `IMG:1284`) |
| curseur 16x16 code en dur | **fidele** (`IMG:F8CC/F8DE/F8F6`) |
| `cdefvect` consomme le mauvais nombre d'octets | **identique** au temoin |
| `cdefmouse` n'ecrit pas l'enregistrement 3 | vrai, mais cet enregistrement ne sert qu'aux **fenetres sales** — sans effet chez nous |
| `IMG:6767` deplacerait le curseur | **code mort** sur PC : aucune reference dans tout le binaire |
| le compte de couches est faux d'une unite | **juste** (`IMG:3435` : `cx = N+1`, saut sur le `loop` qui pre-decremente) |
| `cset` marque les enregistrements | **non** (`IMG:3B86` n'ecrit que trois mots) |

Sept lectures plausibles, sept refutations. La bonne routine etait a douze
octets de l'une d'elles — `IMG:3C97` suit immediatement `IMG:3C76`, que le
portage citait deja en commentaire sans avoir lu la suite.

### Verifications

- **Confirme en jeu par Julien** : l'objet ramasse suit desormais le curseur.
- Le portage a ete recoupe avec la reference (`github.com/maestun/alis`), et les
  trois points concordent :
  - `updtcoord` (`src/alis.c`) est identique a ce qui a ete ecrit — meme delta,
    meme garde, meme parcours de la chaine `to_next` (le `+4`), meme
    `state 0 -> 2`, memes additions ;
  - `screen.h` documente `depx`/`depy`/`depz` en **0x16 / 0x18 / 0x1A**, les
    champs translates ;
  - `savecoord`/`updtcoord` encadrent le gestionnaire « avant » sous la meme
    condition (`0x24 < 0 && !(0x24 & 2)`), puis le fil principal **apres** les
    tests de sommeil et de periode.

  Le desassemblage et la reimplementation en C, arrives par deux chemins
  independants, disent la meme chose. C'est le meilleur controle disponible sur
  ce projet.
- Test d'or du codec : 98/98.
- Huit mille tics de jeu : reservoir stable, aucun `TAS SATURE`, aucun arret.
- Le compteur `suivies` du bandeau montre **30** entites deplacees des le tic
  2100 : le mecanisme s'execute, il n'est pas inerte.
- La tete double (§AS) n'en est **pas** affectee — cinq exemplaires avant, cinq
  apres. C'est un autre defaut, celui de l'enregistrement orphelin, et il reste
  ouvert.

---

## AX. `putfin` — ce qu'aucune couche n'a reclame doit partir

Le §AS avait situe la tete double a l'instruction pres — une pose de quatre
couches suivie d'une pose de trois laisse le quatrieme enregistrement dans la
chaine, jamais reclame, jamais libere — mais s'arretait faute de savoir QUI
condamne cet orphelin. La reponse est dans la reimplementation de reference, et
elle porte un nom : `putfin`.

### Le recyclage, en entier

Le mecanisme a deux moities, et nous n'en portions qu'une :

1. **La prise.** Au sein d'une pile de couches, chaque couche cherche un
   enregistrement de la meme cle (element, priorite) reste a l'etat `0`, le
   marque `2`, et n'en cree un que s'il n'en reste plus. C'est `IMG:34BC`, que
   notre `CreateRecord` porte depuis longtemps.
2. **Le ramassage.** A la fin de la pose — et seulement au niveau le plus
   exterieur — les enregistrements de cette cle **encore a l'etat `0`** n'ont
   servi a personne : ils sont retires. C'est `putfin`, et nous ne l'avions pas.

La garde du niveau exterieur compte : au milieu d'une pile, les couches
suivantes n'ont pas encore reclame leur place, et les retirer les en priverait.
Le drapeau est `ss:[0C13]` chez nous, `fmuldes` chez le temoin.

### La mesure

Meme scene de combat, meme graine, un seul interrupteur :

```
ISHAR_PUTFIN=0   lutin 438D6 en (47,58) (61,47) (112,58) (169,58) (183,47)   5 tetes
ISHAR_PUTFIN=1   lutin 438D6 en (47,58)         (112,58) (169,58)            3 tetes
```

Trois monstres, trois tetes. Les deux orphelins — reconnaissables a leur decalage
constant de (14, -11) et a leur immobilite pendant que la tete vivante bougeait —
ont disparu.

### Verifications

- Test d'or du codec : 98/98.
- Huit mille tics de jeu : reservoir stable a 370 libres, zero maillon aberrant,
  4 783 enregistrements pris pour 4 655 rendus — le recyclage tourne sans fuir.
- Aucun effet sur le suivi des entites (§AW) : `suivies` continue de monter.

### Ce que cela dit du reste

`UpdateRecords` reste un bouchon : il ecrit `0` partout la ou `IMG:3E55` aiguille
sur quatre etats. Mais le manque etait ailleurs — pas dans la passe de mise a
jour, dans la POSE. L'etat `1` (« mort ») n'est toujours pose par personne chez
nous, et `cerase`/`cerasen`/`cerasall` continuent de fondre les deux temps en
retirant tout de suite. Ce sont des ecarts connus, documentes, et desormais sans
symptome connu.

---

## AY. La fiche de personnage : le script des messages n'etait jamais charge

Julien : « je ne vois pas les donnees affichees, idem pour les gold et
l'experience ». Les libelles s'affichent, les nombres non.

### Un faux bug ecarte d'abord

La trace montrait trente `csputprint` rendant zero glyphe. Leur operande est
`[04 0D 0A 00]` : un litteral CR LF. **Ce sont des retours a la ligne**, et
`PrintString` a raison de n'en tracer aucun glyphe. Rien d'anormal.

### Le vrai defaut trouve en chemin : l'identifiant d'une ressource

`op_40` reclamait une tache depuis la ressource `0E` et notre VM la disait
ABSENTE. Or `0E` est `MESSAGE.IO` — le script des messages, celui qui met en
forme les textes du jeu — et le chargeur le demande sous l'identifiant `63` :

```
op_45 63 "messagee.IO" -> 30200 (8416 o)
```

Le binaire tranche. `IMG:0797E` lit le PREMIER MOT du fichier charge, `IMG:07981`
le compare a l'identifiant demande, et `IMG:81AB` — l'inscription — relit ce
meme mot. **C'est le mot du fichier qui fait foi, pas la demande.** Nous
inscrivions la demande.

Consequence : `messagee.IO` entrait dans la table sous `63`, le script cherchait
`0E`, et tout le script des messages n'existait donc jamais. Depuis la
correction, la fiche affiche ARAMIR / WARRIOR / HUMAIN, LEVEL, EXPERIENCE,
VITALITY, PHYSICAL, MENTAL, et les commandes DISMISS, FIRST AID, GIVE ITEM,
GIVE MONEY, KILL, MAP, ORIENTATION — tout ce qui manquait.

Notre commentaire d'origine disait « son premier mot DOIT ETRE l'identifiant
demande ». C'etait une lecture, pas une mesure ; le desassemblage dit l'inverse.

### Ce qui reste : les valeurs numeriques

Elles manquent toujours, et la piste est resserree :

- **Les valeurs ne sont pas dans les libelles.** L'operande de la ligne LEVEL est
  `[04 4C 45 56 45 4C 20 20 20 20 20 3A 20 00]` — le litteral « LEVEL     : »
  termine par un zero, sans chiffre.
- **Les cases de chaines indexees se lisent correctement** mais sont vides :
  `chaine[0] depl 22 pas 44 dims 0 -> 0516C = «  »`. L'adresse, le pas et le
  nombre de dimensions sont sains ; c'est le contenu qui n'a jamais ete ecrit.
- **Le mode `0x86`, « nombre -> chaine », n'est franchi AUCUNE fois** de toute la
  session, fiche comprise. Compteur `nb->txt` : zero.
- **`op_26` du binaire** (`IMG:02AB1`) pose `ss:[0BAC] = 0`, evalue un operande,
  puis appelle `IMG:2ABE` — **la meme routine d'impression que `csputprint`**,
  qui parcourt l'accumulateur de chaines et passe chaque caractere a
  `IMG:2B14`. Notre portage, lui, envoie `op_24`/`op_26` vers une console DOS
  tenue pour invisible en mode graphique.

Le prochain pas est donc `IMG:2B14` : c'est la que `ss:[0BAC]` choisit entre la
console du BIOS et le texte en lutins. Si le mode `0` dessine bien a l'ecran,
notre lecture « console invisible » est fausse et c'est la que passent les
valeurs.

---

## AZ. Le C en regard du binaire PC — ce qu'il nomme, ce qu'il tranche, ce qu'il rate

Le témoin a servi jusqu'ici comme **oracle d'exécution** : deux traces, un
différentiel, zéro écart. On le lit ici comme **source**, ligne à ligne, en
regard du désassemblage de `START.EXE`. Ce n'est pas le même exercice et il a
ses pièges propres.

### L'outil qui manquait — `re/dasm.py`, puis `re/listing.py`

`stub.py` désassemble l'EXE **empaqueté**, `bcdasm.py` le **bytecode** : aucun
des deux ne sort une routine x86 de la VM. `re/dasm.py <IMG>` le fait, bornes
prises dans `out/map.json`, avec un arrêt au premier `ret` qu'aucun saut ne
dépasse — sans quoi `IMG:837D` rend 24 ko, parce que les bornes de `map.py`
couvrent une composante entière, queues partagées comprises.

```bash
re/.venv/bin/python re/dasm.py 837D -c     # + les appelants
re/.venv/bin/python re/dasm.py 803B 0x180 -t
```

`re/listing.py` en sort la version complète, **`out/START.asm`** — 34 408
lignes pour les 88 614 octets de l'image. Il ne prétend pas que tout est du
code, et c'est tout l'intérêt : la deuxième colonne dit d'où vient chaque ligne.

| colonne | quoi | compte |
|---|---|---|
| *(vide)* | flot suivi depuis le point d'entrée, les tables, les vecteurs — la descente de `map.py` | 16 864, soit 42 353 o, **47,8 %**, 669 entrées |
| `+` | flot suivi depuis une graine de la **seconde passe** (`re/trous.py`) | 6 640, cumul **67,0 %**, 246 entrées neuves |
| `?` | jamais atteint, lu **linéairement** — non vérifié | 3 611 |
| `.` | vidage hexadécimal : données, bourrage, ou octets refusés | 1 616 lignes |

Chaque entrée de fonction porte son nom `IMG:`, son nombre d'instructions et
**ses appelants** ; les cibles de `call`/`jmp` connues sont annotées ; un index
des 669 entrées et la liste des conflits ferment le fichier.

### Ce que le listing ne garantit pas

La première version était fausse à deux endroits, et les deux méritent d'être
écrits parce qu'ils se reproduiront.

**Un balayage linéaire n'est en phase que par chance.** La v1 désassemblait
chaque plage atteinte depuis son début. `IMG:086EC` — une routine que deux
`call` désignent — tombait alors **au milieu** d'un `add byte ptr [0x3e80], ch`
fabriqué par des octets de bourrage qui la précèdent. Le listing suit désormais
`carte.debuts`, les frontières que `map.py` établit en suivant le flot, et ne
laisse jamais une instruction avaler une entrée appelée. Le contrôle est
mécanique : **chacune des 669 entrées est soit étiquetée, soit déclarée en
conflit** — 645 et 24, aucune muette.

**Vingt-quatre entrées de `map.json` sont des fantômes.** Elles tombent dans une
instruction du flot et aucune n'est la cible d'un `call` : ce sont des graines
du point fixe sur les tables, dont les bornes ne sont que des plausibilités.
`IMG:04256` en est une — la vraie instruction est `IMG:04255`
`36 a3 64 0c mov ss:[0xC64], ax`, et la « fonction » commence un octet plus
loin, dans le préfixe `36`. Le listing les regroupe en fin de fichier et les
marque `FANTOME` dans l'index. **Ne pas les citer comme fonctions** : deux
citations du présent §AZ en venaient (`IMG:03635` pour `createlem`, qui est
`IMG:03626` ; `IMG:04256`, qui est `IMG:04197`).

### Les 52,2 % restants : 19 points repris, le reste demande une exécution

La question — peut-on prouver le reste ? — se règle par la mesure. D'abord ce
qui est **exclu**, vérifié et non supposé :

- **aucun `call`/`jmp` direct** du code atteint ne désigne une des grandes
  plages non atteintes ;
- **aucun pointeur lointain rejeté** : `map.py` en compte zéro, donc rien n'a
  été écarté à tort par son test de plausibilité ;
- **deux sauts lointains indirects seulement** dans tout le binaire —
  `IMG:00D68 ljmp cs:[0BF2]` et `IMG:010C7 ljmp cs:[0314]`. Les deux pointeurs
  valent `00000000` dans l'image et sont écrits à l'exécution
  (`IMG:00C04`/`00C09`, `IMG:01045`/`0104A`) : ce sont des vecteurs DOS
  sauvegardés, ils sortent de l'image ;
- **le balayage brut ne sert à rien.** Chercher dans toute l'image les mots
  doubles `seg:off` dont la cible tombe dans un trou et passe `plausible()`
  donne **2 773 candidats** sur 88 000 fenêtres — le taux du hasard.

Ce qui marche est ailleurs : **les plages non atteintes portent leur propre
graphe d'appel**. Une lecture linéaire d'un trou expose ses `call`/`jmp`
directs internes ; les cibles qui restent dans le trou et passent `plausible()`
sont des entrées candidates, et la descente **réelle** repart de là.
`re/trous.py` fait cette passe :

```
graines           : 238
fonctions         : 287 explorees, dont 246 hors de la carte d'origine
couverture        : 42353 -> 59400 o sur 88614  (47.8 % -> 67.0 %)
forme             : 276/287 atteignent ret/iret/jmp indirect
graphe            : 87 ont un appelant parmi les neuves
```

**+19,2 points.** Les deux contrôles comptent plus que le chiffre : 276 des 287
routines atteignent une sortie franche, et 87 sont la cible d'un `call` d'une
autre routine neuve. Un découpage linéaire fautif ne produit pas un graphe
d'appel cohérent.

Ces graines **ne sont pas versées dans `out/map.json`** : les 669 fonctions que
tout le dossier cite ne bougent pas d'une passe heuristique. Le listing les
marque `+`, un cran en dessous du vide — du flot, mais amorcé par une lecture
qui peut être en mauvaise phase.

**Ce qui reste après ça : 29 214 octets, 33 %**, et c'est majoritairement des
données — 46 % de zéros, 25 % d'imprimables. Les quatre plus grosses plages le
disent : `IMG:0BAAF` (11 969 o, 92 % de zéros — la BSS), `IMG:13D70` (2 964 o,
94 % d'imprimables — des textes), `IMG:00023` et `IMG:003F7` (les tables de
dispatch). Le code encore non prouvé se compte en une dizaine de milliers
d'octets, en plages courtes et dispersées.

### Le reste n'est pas un trou de méthode : c'est du matériel qu'on n'a pas

Avant de conclure qu'il faut émuler, il fallait savoir **ce qu'on cherche**.
Deux mesures le disent.

**D'abord, 33 % de l'image ne veut pas dire 33 % du code.** Des 29 214 octets
restants, **7 267 seulement ont une forme de code** — moins de 30 % de zéros,
moins de 60 % d'imprimables, plus de 10 % de motifs x86 courants. Le reste,
21 947 octets, est de la donnée. Rapportée au code réel, la couverture prouvée
n'est donc pas de 67 % mais de **59 438 / 66 705, soit près de 89 %**.

**Ensuite, ces 7 267 octets se nomment tout seuls** — par les ports qu'ils
touchent :

| port | quoi | occurrences |
|---|---|---|
| `0x3C4` | séquenceur VGA | 35 |
| `0x3CE` | contrôleur graphique VGA | 33 |
| `0x3DA` / `0x3D4` / `0x3C2` | état, CRTC, sortie diverse | 18 |
| `0x40` / `0x42` / `0x43` / `0x61` | PIT et porte du haut-parleur | 27 |
| `0x388` / `0x389` | AdLib | 3 |

`0x3C4` et `0x3CE` écrits en masse, c'est un **pilote planaire** — les plans de
bits de l'EGA et du mode X —, pas le mode 256 couleurs chaîné qu'Ishar 1
emploie. **C'est le second pilote du §B**, celui que le §15 confondait avec le
premier. Et le bloc de `IMG:1043C` à `IMG:11947` en est la forme déroulée :
**seize copies** d'une même routine de 257 octets, à pas croissant, dont
`IMG:1104D` reprend les 78 premiers octets. Aucune table de l'image ne les
désigne — cherché, en offsets near comme en pointeurs lointains, rien.

Le reste, ports `0x40`/`0x42`/`0x43`/`0x61`, est le **haut-parleur interne**.

**Ce que ça change pour l'émulation.** Un DOSBox-X avec journal de code
(`LOGC`), ou un hôte DOS minimal bâti sur Unicorn — le paquet s'installe dans
le `.venv` sans `sudo`, vérifié — donnerait les adresses réellement franchies.
Mais ces chemins-là sont sélectionnés par une **détection de matériel** : une
exécution n'allume qu'un pilote, celui de la machine émulée, et laisse les
autres éteints **par construction**. Émuler ne rendrait donc pas les 33 %, ni
même les 8 % — au mieux un ou deux kilo-octets, contre une journée de mise en
place d'un hôte DOS.

L'émulation reste la bonne réponse à une **autre** question — une trace d'or de
l'exécutable d'origine, à comparer pas à pas avec notre VM. Mais le dossier a
déjà le témoin `maestun/alis` pour ça (§W, §AA), et il porte sur le bytecode,
qui est ce qu'on porte.

### Ce qui demeure, par construction

- les octets encore marqués `?` sont une lecture linéaire, jamais vérifiée
  par un flot ; une lecture linéaire se resynchronise seule mais peut partir
  sur un mauvais pied, et rien ne dit où ;
- « aucun appelant » ne veut pas dire fantôme. `IMG:03142` (op `E5`),
  `IMG:0342D` et `IMG:03CFE` n'en ont pas et sont bien du code : une table les
  atteint. Le fantôme, c'est l'entrée qui tombe **dans** une instruction ;
- ce n'est **pas un source réassemblable** : pas d'étiquettes symboliques, pas
  de directives de segment, les données en hexadécimal. C'est un document de
  lecture, et `dasm.py` reste l'outil pour une routine précise.

Le classement des plages non atteintes se fait **par morceaux**, pas par plage.
Le faire par plage était faux : `IMG:12559` porte 14 % de motifs x86 *et* une
chaîne imprimable de 303 octets — c'est un pilote avec sa table de textes
dedans, et il ressort maintenant en 6 408 o de code et 2 723 o de données. Les
tables de pointeurs trouvées par le point fixe de `map.py` sont marquées données
d'office : sans ça, le listing présentait la table de dispatch de la VM comme du
code.

**Ce que le listing a rendu visible d'un coup :** 29 301 octets portaient des
instructions qu'aucune descente n'avait atteintes, et près de 20 000 tenaient en
cinq blocs — `IMG:12559` (6 408 o), `IMG:1104D` (5 272 o), `IMG:09A5B`
(4 699 o), `IMG:10118` (2 360 o), `IMG:10AA7` (1 143 o). Les deux derniers
partagent un **prologue de 78 octets identique** (`2E A1 38 00 / 84 E4 / 74 05
…`), donc une même famille de pilote déclinée deux fois. Ce sont des routines
qu'aucun `call` n'atteint depuis le point d'entrée — installées en vecteur
d'interruption, ou appelées par une table que le point fixe n'a pas bornée.
C'est là que vivait ce que le dossier n'avait pas lu — et c'est cet inventaire
qui a rendu la seconde passe possible (ci-dessous).

### La règle de lecture, et le fichier qu'il ne faut pas ouvrir

- **`opcodes.c` est la bonne table.** `newalis.c` est celle d'une version
  postérieure et laisse 217 opcodes creux ; s'y fier ferait déclarer aveugle un
  différentiel qui voit très bien. Déjà dit dans le plan, redit ici pour que la
  section se lise seule.
- **Le C a un chemin DOS, et un seul.** `render3d.c:1641 render3d_init` choisit
  `calclan0_dos` / `doland_dos` / `landtofi_dos` / `clrvga_dos` / `vgatofen_dos`
  quand `alis.platform.is_little_endian`, donc **`render3d_dos.c` est le fichier
  de lignée PC** pour le rendu du terrain, et `render3d_68k.c` celui de l'Atari.
  Partout ailleurs — `alis.c`, `script.c`, `image.c`, `opcodes.c` — il n'y a
  qu'un seul corps, écrit d'après le 68000.
- **Là où les deux diffèrent, c'est le PC qui tranche.** Règle du §AT, tenue ici
  aussi : chaque ligne du tableau ci-dessous porte l'adresse `IMG:` d'où elle
  est tirée, pas la ligne de C qui l'a suggérée.
- **Un décalage systématique, et un seul.** Un pointeur 24 ou 32 bits du C
  devient sur PC une paire `offset:segment`. Le *segment* tombe donc à
  `champ + 2`, et c'est ce qui rend lisibles `IMG:07FE4` (`sub es:[si-0x12], cx`
  pour le champ `-0x14`), `IMG:08019` (`+0x0A` pour `newad` à `+0x08`) et
  `IMG:08023` (`+0x14` pour `data` à `+0x12`). **Hors de cette conversion, les
  offsets se transposent tels quels** — vérifié champ par champ ci-dessous.
  Ce n'était pas acquis d'avance, et ça ne dispense pas de la règle précédente :
  les offsets coïncident, les *rôles* pas toujours, et c'est sur un rôle que le
  §AT s'est trompé (voir plus bas, `newx`/`depx`).

### La correspondance des modules

| C | fonction | PC | établi par |
|---|---|---|---|
| `opcodes.c` | `cunload` (op `3D`) | `IMG:2DE5` | table des opcodes |
| `opcodes.c` | `ckill` (op `41`) | `IMG:2D80` | table des opcodes |
| `opcodes.c` | `cexit` (op `44`) | `IMG:2DA7` | table des opcodes |
| `opcodes.c` | `cload` (op `45`) | `IMG:2DBD` | table des opcodes |
| `opcodes.c` | `cerasall` (op `50`) | `IMG:3ADB` | table des opcodes |
| `opcodes.c` | `killent` | `IMG:837D` | corps identique, ci-dessous |
| `opcodes.c` | `shrinkprog` | `IMG:803B` + `IMG:7EE3` | corps identique, ci-dessous |
| `opcodes.c` | `debprotf` | `IMG:8106` | appelée au même point de `shrinkprog` |
| `script.c` | `script_live` | `IMG:8268` | `+[si+12] +[si+16] +0x34 +[si+14]` |
| `script.c` | `get_context_size` | constante `0x34` (`IMG:083BB`, `IMG:0827E`) | |
| `script.c` | accesseurs `vram-XX` | mêmes offsets négatifs | ci-dessous |
| `alis.c` | `updtcoord` | `IMG:3C97` | corps identique, ci-dessous |
| `alis.c` | `savecoord` | `IMG:3C76` | pose `ss:[0BFA..0BFE]` depuis `es:[bp+0..+4]` — **et un quatrième mot**, `es:[bp+6] → ss:[0C00]`, qu'aucune branche Ishar 1 du C ne lit |
| `image.c` | `sSprite` | l'enregistrement de 0x26 o | ci-dessous |
| `image.c` | `rangesprite` | `IMG:4278` | corps identique, ci-dessous |
| `image.c` | `searchelem` | `IMG:35CF` | appelée au même point de `putin` |
| `image.c` | `createlem` | `IMG:3626` / `IMG:3635` | pose l'état `0xFF` |
| `image.c` | `killelem` | `IMG:3AFA` | pose l'état `1` |
| `image.c` | `putin` (branche carte) | `IMG:3142` (op `E5`) | corps identique |
| `image.c` | `depscreen` | `IMG:3CFE` | corps identique, avec deux écarts |
| `render3d_dos.c` | terrain | non rapproché | — |

La comparaison des **opcodes** est mécanisée depuis longtemps et n'a pas à être
refaite à la main : `couverture.py` la relit dans `opcodes.c` et donne, ce jour,
**232 portés, 0 au repli, 24 inutilisés**, dont **23 creux chez le témoin**.

---

### 1. Le compactage du tas — `IMG:837D` et `IMG:803B` sont `killent` et `shrinkprog`

C'était la première ligne du plan. Les deux routines se lisent **instruction
pour instruction** dans le C.

`killent(entidx)` ↔ `IMG:837D` :

| C | PC |
|---|---|
| `vram = xread32(alis.atent + killent)` | `08395  mov bp, es:[bx+di]` |
| `if (vram == 0) { alis.ferase = 0; return; }` | `0839B  jne 83AE` … `083A7  mov ss:[0BF3], 0` |
| `cerasall()` | `083AE  call 0x3ADB` |
| `shrinkby = xread32(vram - 0x14)` | `083B1  lds si, es:[bp-0x14]` |
| `datasize = [+0x16] + [+0x12] + contextsize` | `083B5  cx=[si+12] ; +[si+16] ; add cx, 0x34` |
| `shrinkby = [+0x14] + datasize` | `083BE  ax=[si+14]` … `083C5  add cx, ax` |
| `target = vram - datasize ; source = target + shrinkby` | `083C3  sub di, cx` … `083CB  add si, cx` |
| la copie `while (source < alis.finent)` | `083CD  bx=ss:[0BD8]` … `083DC  rep movsw` |
| `alis.finent -= shrinkby` | `083DE  sub ss:[0BD8], dx` |
| la boucle de correction des `atent` | `083EA`..`08405`, dont `08402  sub es:[bx+di], dx` |
| le décrochage + mise en liste libre | `08407`..`08426` |
| `alis.nbent--` | `0842C  dec ss:[0BDC]` |
| `if (alis.varD5 == killent) { … cstop(); }` | `08431  cmp ss:[0B02], bx` … `08465  jmp 0x2632` |

`shrinkprog(start, length, id)` ↔ `IMG:803B` (choix de la plage) puis
`IMG:7EE3` (copie et relocalisation) :

| C | PC |
|---|---|
| `if (id != -1 && id != get_0x10_script_id(vram_org))` | `08048  cmp ax, 0xFFFF` / `08050  cmp ax, es:[bp-0x10]` |
| `index = debprotf(id)` | `08059  call 0x8106` |
| la recherche du plus petit `atprog[i] > data_org` | `08075`..`08092` |
| `if (data_end == …) data_end = alis.finprog` | `08094  cmp cx,-1` / `08099  cx = ss:[0BCA]` |
| la copie vers la place libérée | `07EFE  rep movsw` (dans `IMG:7EE3`) |
| `alis.finprog -= length` | `07F36  sub ss:[0BCA], cx` |
| le retrait de l'entrée de `atprog` | `07F4C`..`07F69` (**un seul** `rep movsw`) |
| `alis.dernprog -= 4 ; alis.nbprog--` | `07F6B  sub ss:[0BD0], 4` / `07F71  dec ss:[0BCE]` |
| « Shifting range » : `data_org -= length` | `07F95`..`07FA7` |
| `if (id == get_0x10_script_id(…)) killent(entidx)` | `07FCE  cmp es:[si-0x10], bp` / `07FD9  call 0x837D` |
| `pc`, `pc_org`, `0x14`, `0x08` corrigés | `07FE4  sub es:[si-0x12], cx` / `07FE8  sub es:[si-6], cx` |
| la passe sur les lutins : `newad`, `data` | `08012`..`08026`, `+0x0A` et `+0x14` |

Une réserve sur ce rapprochement : `IMG:803B` intercale, entre le choix de la
plage et l'appel à `IMG:7EE3`, un `lcall 0:8ADB` (`IMG:080CA`) encadré d'un
`push`/`pop` de tous les registres. **Ce n'est pas la copie** — `IMG:8ADB` est
gardée par `cs:[0xE940]` et enchaîne quatre `lcall` vers `IMG:0B619` avec un
index `0`..`3` en `cs:[0xCECA]`, soit une routine à **quatre plans VGA**. Son
rôle n'est pas établi et le C n'a rien en face. À lire avant de porter la suite.

**Ce que le PC fait et que le C ne peut pas faire : il compte en paragraphes.**
`080A3 mov ds, cx` / `080A9 mov es, ax` chargent des **segments**, `cx` est un
nombre de paragraphes, et la copie de `IMG:7EE3` avance par tranches de `0xFF0`
paragraphes en réajustant `ds`/`es` (`07F05`..`07F25`) parce qu'un `rep movsw`
ne franchit pas 64 ko. C'est la raison d'être du compactage : une tâche retient
le segment de son code sur seize bits, la place doit rester d'un seul tenant.
Notre `Compacter` retranche `longueur / 16` à un mot de segment pour la même
raison, et c'est juste.

Le dictionnaire des variables statiques, au passage :

| `ss:` | C | rôle |
|---|---|---|
| `0B02` | `alis.varD5` | l'entrée en cours d'exécution |
| `0B04` | — | l'identifiant passé à `cunload` |
| `0B06` | `alis.varD7` | l'entrée visée par `killent` |
| `0BAB` | `id != 0` | le drapeau que `IMG:803B` pose pour `IMG:7EE3` |
| `0BC2` / `0BCE` / `0BD0` | `atprog` / `nbprog` / `dernprog` | la table des ressources |
| `0BCA` | `alis.finprog` | le sommet des ressources |
| `0BD2` / `0BDC` / `0BDE` | `atent` / `nbent` / `dernent` | la table des tâches |
| `0BD8` | `alis.finent` | **l'allocateur par avancement** |
| `0BE8` | — | base lointaine des enregistrements |
| `0BF3` | `alis.ferase` | |
| `0BFA`/`0BFC`/`0BFE` | `image.oldcx/cy/cz` | la position d'avant le tour |
| `0C16` | `screen.ptscreen` | tête de la liste des écrans |

**Ce que le C confirme, et qui n'était pas acquis :** `ss:[0BD8]` est bien un
allocateur par avancement (`script_live` : `alis.finent += …`), et **son seul
mécanisme de reprise est `killent`**. Le §AO avait trouvé le symptôme — les
contextes montent jusqu'à écraser le réservoir — sans pouvoir dire s'il
manquait une liste libre ou un compactage. C'est un compactage, et il n'y a
rien d'autre.

**Ce que notre portage a, et ce qui lui manque.** `Machine.Compacter` porte la
partie `shrinkprog` : la copie, `_loadPtr`, les adresses de ressources, et les
deux pointeurs lointains `bp-0x14` / `bp-8`. Il **ne porte pas** les trois
autres passes de `IMG:7EE3` : le retrait de l'entrée d'`atprog`
(`07F4C`..`07F71`), la mise à mort des tâches dont l'identifiant est celui de la
ressource déchargée (`07FCE`/`07FD9`), et la correction des lutins `newad` /
`data` (`08012`..`08026`). Et `Machine.KillTask` porte la moitié de `killent` :
il rend l'entrée et vide les enregistrements, mais **ne descend pas la zone des
tâches** (`083DC rep movsw`, `083DE sub ss:[0BD8], dx`) ni ne corrige les
`atent` survivants (`08402`). À la place, `_contextesLibres` tient une liste
libre — déviation assumée et documentée, la mémoire plate n'ayant pas la
contrainte de seize bits qui impose le compactage. **Le plan peut donc être
corrigé : le compactage n'est pas « à porter », il est porté à moitié, et ce
qui manque est nommé ci-dessus.**

---

### 2. L'en-tête de contexte fait 0x34 octets — le §H est tranché

`get_context_size()` (`script.c:828`) rend **`0x34` pour Ishar 1 et 2**, `0x3e`
pour Ishar 3, Robinson's Requiem et Deus. Le PC met la constante en dur, aux
deux mêmes endroits que le C l'emploie : `IMG:083BB` (`add cx, 0x34`, dans
`killent`) et `IMG:0827E` (`add ax, 0x34`, dans `script_live`).

Le §H hésitait entre deux lectures — `bp = enregistrement + 0x26` ou
`bp = bloc + 0x34` — et notait qu'aucune ne se démontrait par lecture statique.
**C'est la seconde.** `bp` (le `vram_org` du C) pointe la fin d'un en-tête de
contexte de `0x34` octets ; tous ses champs se lisent en offsets **négatifs**.
Les deux structures du §H sont bien deux structures différentes, comme il le
soupçonnait : l'en-tête de contexte (`0x34` o, offsets négatifs depuis `bp`) et
l'enregistrement d'affichage (`0x26` o, offsets positifs depuis `di`).

Le C nomme l'en-tête en entier. Les lignes vérifiées côté PC portent leur
adresse ; les autres sont des noms à confirmer, pas des faits :

| offset | C | vérifié sur PC |
|---|---|---|
| `-0x3e`…`-0x36` | `wait_time`, `wait_cycles`, deux inconnus | (Ishar 3 seulement) |
| `-0x2f` | `chsprite` | |
| `-0x2d` / `-0x2c` | `calign` | `IMG:03505..03552` → `rec+0x25` / `rec+0x24` |
| `-0x2b` | `cordspr` | `IMG:03505..03552` → `rec+0x20` |
| `-0x2a` | `clinking` | `IMG:03505..03552` → `rec+0x1E` |
| `-0x27` / `-0x26` | `creducing` | `IMG:0352A` → `rec+0x1D` / `rec+0x1C` |
| `-0x25` | `credon` / `credoff` | `IMG:03505..03552` → `rec+0x1C` |
| `-0x24` | `scan_inter` | `IMG:0265B` — les drapeaux de l'ordonnanceur |
| `-0x22` | `cworld` | |
| `-0x20` | `set_vect` | |
| `-0x1e` / `-0x1c` | `scan_clr` | |
| `-0x1a` | `cforme` | |
| `-0x18` | tête de la chaîne `to_next` | `IMG:03AE3`, `IMG:03CC7` |
| `-0x16` | `screen_id` | |
| `-0x14` (32 b) | `script_org` — offset puis **segment** en `-0x12` | `IMG:083B1`, `IMG:07FE4` |
| `-0x10` | `script_id` | `IMG:07FCE`, `IMG:08050` |
| `-0x0e` | `script_ent` | |
| `-0x0c` / `-0x0a` | `vacc_offset` | |
| `-0x08` (32 b) | `script_ret` — segment en `-0x06` | `IMG:07FE8` |
| `-0x04` | `cstart` / `csleep` | |
| `-0x03` | `xinv` | |
| `-0x02` / `-0x01` | `wait_cycles` / `wait_count` | |
| `+0` / `+2` / `+4` | `wcx` / `wcy` / `wcz` | `IMG:03C9A`..`03CB0` |

---

### 3. L'enregistrement d'affichage EST le `sSprite` du C

`image.h:29` déclare une structure de `0x30` octets. Le nôtre en fait `0x26`.
**Les offsets communs coïncident tous**, à la conversion pointeur près :

| offset | C | vérifié sur PC |
|---|---|---|
| `+0x00` | `state` | `IMG:03657` (`0xFF`), `IMG:03B08` (`1`), `IMG:03CD4` (`2`), `IMG:042BA` (`0`) |
| `+0x01` | `numelem` | `IMG:03654` (écriture), `IMG:042A6` (comparaison) |
| `+0x02` | `screen_id` | `IMG:03649` — c'est l'« élément » de notre portage, même chose |
| `+0x04` | `to_next` | `IMG:03CE0` |
| `+0x06` | `link` | `IMG:0428C`, `IMG:042B2` |
| `+0x08` (32 b) | `newad`, segment en `+0x0A` | `IMG:08012`/`08019` (relocalisation), écrit par `IMG:040D9` |
| `+0x0C` / `+0x0E` | `newx` / `newy` | `IMG:06767` |
| `+0x10` | `newd` | `IMG:0427F`, `IMG:04298` |
| `+0x12` (32 b) | `data`, segment en `+0x14` | `IMG:0801C`/`08023`, écrit par `IMG:034F7`/`034FA` |
| `+0x16` / `+0x18` / `+0x1A` | `depx` / `depy` / `depz` | `IMG:03CD7`/`03CDA`/`03CDD` |
| `+0x1C` / `+0x1D` | `credon_off` / `creducing` | `IMG:03505..03552`, depuis `ctx-0x25` puis `ctx-0x26`/`-0x27` |
| `+0x1E` | `clinking` | `IMG:03505..03552`, depuis `ctx-0x2A` |
| `+0x20` | `cordspr` | `IMG:04282` (tri), `IMG:03505..03552` depuis `ctx-0x2B` |
| `+0x21` | `chsprite` | — |
| `+0x22` | `script_ent` | non vérifié — `IMG:03FA8` y teste un **signe d'octet**, ce qu'un indice de tâche n'appelle pas |
| `+0x24`…`+0x27` | `sprite_0x28` | `IMG:03505..03552` y met les deux octets de `calign` |
| `+0x28`…`+0x2F` | `width`, `height`, `newzoomx`, `newzoomy` | **absents du PC** — l'enregistrement s'arrête à `0x26` |

**Les deux nomenclatures se recoupent par paires.** Notre instantané
`IMG:03505..03552` copie `ctx-0x2A → rec+0x1E`, `ctx-0x2B → rec+0x20`,
`ctx-0x2C/-0x2D → rec+0x24/+0x25`, `ctx-0x25 → rec+0x1C`, `ctx-0x27/-0x26 →
rec+0x1D/+0x1C`. Le C nomme les deux bouts séparément — `clinking`, `cordspr`,
`calign`, `credon_off`, `creducing` d'un côté comme de l'autre — et les cinq
paires tombent juste. Deux jeux de noms établis indépendamment, qui s'accordent
sur cinq champs : c'est la meilleure confirmation qu'on ait de l'instantané.

Deux corrections de lecture en tombent :

- Le §AT lisait `IMG:6767` comme « position courante et position nouvelle », et
  **il avait raison** — le C explique pourquoi. L'enregistrement porte deux
  jeux : un *en attente* (`data`, `depx`, `depy` en `+0x12`, `+0x16`, `+0x18`)
  et un *validé* (`newad`, `newx`, `newy` en `+0x08`, `+0x0C`, `+0x0E`).
  `IMG:04210` fait la validation, champ par champ et dans cet ordre exact —
  c'est le `csprite->newad = image.newad ; newx ; newy` d'`affiscr`
  (`image.c:2394`) — puis pose l'état `0`. Le tic suivant repart de l'en-attente.
  C'est la confirmation la plus nette qu'on ait du tableau ci-dessus : quatre
  paires de champs se correspondent deux à deux dans une seule routine.
- Le §AT et le §AU concluaient que `cdefmouse` « échange le lutin de
  l'enregistrement du curseur » en écrivant `es:[di+8]` et `es:[di+0xA]`. Le C
  le confirme et le nomme : ces deux mots sont l'`offset` et le `segment` du
  champ **`newad`**, l'adresse du lutin à tracer. Le §AT proposait aussi, pour
  ces deux mêmes mots, « la position projetée d'un enregistrement ». Cette
  lecture-là est **exclue** sans avoir besoin du C : `IMG:08019` retranche un
  nombre de paragraphes à `+0x0A` pendant le compactage, ce qui n'a de sens que
  sur le segment d'un pointeur lointain.

---

### 4. Qui pose l'état « déplacé » — la question du §AL est close

Les quatre états du C sont les nôtres : `-1` (`0xFF`) à la naissance, `2`
déplacé, `1` mort, `0` rangé. Le balayage de **toutes** les écritures d'octet
immédiat (`0`, `1`, `2`, `0xFF`, `0xFE`) à `[di]`/`[bx]`/`[si]`/`[bp]` dans le
binaire en donne trente et une, dont **dix** sur le champ `+0` d'un
enregistrement. Les voici toutes ; toutes se retrouvent dans le C sauf la
dernière ligne.

Colonne « atteint depuis » : c'est l'entrée de fonction que le listing place
au-dessus de l'écriture, pas un englobant au sens des bornes de `map.json` —
celles-ci couvrent une composante entière, queues partagées comprises.
`IMG:03142`, `IMG:0342D` et `IMG:03CFE` n'ont aucun appelant : ce sont des
routines que seule une table atteint, pas des artefacts.

| PC | atteint depuis | C | porté |
|---|---|---|---|
| `IMG:03657` → `0xFF` | `IMG:03626` | `createlem` | oui |
| `IMG:03B08` → `1` | `IMG:03AFA` | `killelem` | oui |
| `IMG:031A8` → `2` | `IMG:03142` (op `E5`) | `putin`, branche carte | **non** |
| `IMG:034F1` → `2` | `IMG:0342D` | `putin`, branche lutin | oui |
| `IMG:03CD4` → `2` | `IMG:03C97` | `updtcoord` | oui (§AW) |
| `IMG:03D2D` → `2` | `IMG:03CFE` | `depscreen` | **non** |
| `IMG:042BA` → `0` | `IMG:04278` | `rangesprite` | oui |
| `IMG:0422E` → `0` | `IMG:04197` | `affiscr`, la validation | l'état oui, la copie **non** |
| `IMG:04267` → `0xFF`, `IMG:0426F` → `0xFE` | `IMG:04197` | **sans équivalent dans le C** | non |

`IMG:03C97` est `updtcoord` (`alis.c:1035`), et le rapprochement est exact
jusqu'à l'ordre des registres :

```
03C9A  ax = es:[bp]   - ss:[0BFA]     s16 addx = xread16(addr + 0) - image.oldcx;
03CA3  cx = es:[bp+2] - ss:[0BFC]     s16 addy = …oldcy;
03CAC  dx = es:[bp+4] - ss:[0BFE]     s16 addz = …oldcz;
03CB5  si les trois sont nuls, sortir if (addz || addx || addy)
03CC7  di = es:[bp-0x18]              for (sprite = SPRITE_VAR(get_0x18_unknown(vram));
03CCF  si [di] == 0                       if (sprite->state == 0)
03CD4      [di] = 2                            sprite->state = 2;
03CD7  [di+0x16] += ax                    sprite->depx += addx;
03CDA  [di+0x18] += cx                    sprite->depy += addy;
03CDD  [di+0x1A] += dx                    sprite->depz += addz;
03CE0  di = [di+4]                         sprite = SPRITE_VAR(sprite->to_next))
```

Et `IMG:04278` est `rangesprite`, le **tri à l'insertion** que le §AL a éteint :

```
0427F  ax = [di+0x10]     newd1      04293  cmp byte [bx],0 / js   -1 < state
04282  dl = [di+0x20]     cordspr1   04298  cmp ax,[bx+0x10]       newd
04285  dh = [di+1]        numelem1   0429F  cmp dl,[bx+0x20]       cordspr
0428C  bx = [bx+6]        ->link     042A6  cmp dh,[bx+1]          numelem
042B2  [di+6] = bx                   042AD  cmp byte [di],0xFF     -1 == state1
042BA  [di] = 0           state = 0
```

**Le §AL demandait « trouver qui pose l'état déplacé dans `START.EXE` ».** Il y
a quatre écritures de l'état `2`, pas une ; deux sont portées, deux ne le sont
pas — `IMG:031A8` (`putin` de la carte) et `IMG:03D2D` (`depscreen`). Ce sont elles
qu'il faut poser avant de rallumer `ISHAR_TRI`, pas une routine unique.

**Et le jeu validé ne vit pas chez nous — mais ce n'est pas un retard.**
`IMG:04210` recopie `+0x12`→`+0x08`, `+0x14`→`+0x0A`, `+0x16`→`+0x0C`,
`+0x18`→`+0x0E`, `+0x23`→`+0x22`, puis pose l'état `0` : c'est le
`csprite->newad = image.newad ; newx ; newy` d'`affiscr`. Notre `UpdateRecords`
pose l'état `0` et n'écrit que la profondeur `+0x10` ; `Projeter` lit
`rec+0x16`/`+0x18`/`+0x1A`, donc **l'en-attente**, à chaque tracé.

On pourrait en conclure un décalage d'un tic. **Il n'y en a pas**, et le §AB le
mesure déjà : zéro écart au pixel. La raison est dans `affiscr` — la projection
(`deptopix`), la validation et le tracé sont dans le **même** tour de boucle.
Le jeu validé n'est pas un état retardé, c'est un **mémo** : l'original ne
reprojette que les enregistrements dont l'état n'est pas `0`, et relit la copie
pour les autres ; nous reprojetons tout, à chaque fois. Même résultat, plus de
travail.

L'écart n'apparaît donc que là où l'état ne suit pas. Un enregistrement dont les
entrées changent **sans** que quelqu'un pose l'état `2` garde, chez l'original,
sa position et sa profondeur d'avant ; chez nous il suit immédiatement. C'est
exactement la panne du §AL vue par l'autre bout — « les profondeurs se figent à
la naissance » — et c'est ce qui rend les deux écritures manquantes de l'état
`2` (`IMG:031A8`, `IMG:03D2D`) plus importantes que leur taille. **Ce n'est pas
la copie qu'il faut porter en premier, c'est l'état.**

---

### 5. Cinq écarts relevés — le C en dit plus, ou autrement, que le binaire PC

1. **`depscreen` remet à zéro les incréments d'écran, et le C ne le fait pas.**
   `IMG:03D0A`..`03D16` écrivent `0` dans `es:[si+0x2A]`, `+0x2C`, `+0x2E`
   juste après les avoir ajoutés à `+0x16`/`+0x18`/`+0x1A`. Sans cette remise à
   zéro, le décor dérive d'un tic sur l'autre.
2. **`depscreen` efface le bit 7 de l'état d'écran sans condition.**
   `IMG:03D32 and es:[si], 0x7F`. Le C réserve ce même `& 0x7f` à Targhan sur
   Amiga et Atari. Pour Ishar 1 PC, c'est inconditionnel.
3. **`depscreen` du PC ne teste pas `chsprite`.** `IMG:03D28` ne compare que
   l'état. Le C ajoute `-1 < (s8)sprite->chsprite`.
4. **`rangesprite` du PC n'a pas le préambule `wback` du C.** `IMG:04278` passe
   du prologue à la lecture de `newd` ; les six lignes du C sur
   `image.wback` / `backsprite` / `backprof` / `pback` n'ont aucune contrepartie.
   Notre portage a raison de ne pas les avoir.
5. **`shrinkprog` du C a un défaut d'indice que le PC n'a pas.** La boucle de
   retrait de `loaded_scripts` est gardée par `if (idx > 0)` : quand la
   ressource déchargée est la **première** de la table, la condition n'est
   jamais vraie et la table n'est pas tassée. Le PC fait le retrait par un
   `rep movsw` unique depuis la case trouvée (`IMG:07F4C`..`07F69`), sans cas
   particulier. À ne pas transcrire.

### Un écart de plus, celui-là à mesurer et non à conclure

Dans `IMG:7EE3`, la boucle qui tue les tâches de la ressource déchargée
reprend, **après** `call 0x837D`, par `jmp 0x7FBB` — c'est-à-dire
`mov bx, es:[bx+di+4]` avec `bx` valant encore l'entrée qu'on vient de tuer. Or
`IMG:08422` vient d'écrire dans ce champ `+4` l'ancienne tête de **liste
libre** (`ss:[0BDE]`). La boucle enchaînerait donc sur la liste libre, dont les
entrées ont `atent[e] = 0` : `si` vaudrait `0`, et `IMG:07FDE`/`07FE4`/`07FE8`
compareraient puis écriraient à `es:[0xFFEE]` et `es:[0xFFFA]`, tout en haut du
segment. Le C, lui, reprend à `prevent` — l'auteur y a laissé un commentaire,
signe qu'il s'est posé la question.

C'est une **lecture, pas une mesure**, et le dossier a pour règle de ne pas
écrire ce que la mesure n'a pas dit. Elle est vérifiable en une passe :
`ISHAR_GUET=1` pose déjà un observateur sur `WriteWord` (§AO), et il suffit de
provoquer un `cunload` qui tue au moins deux tâches pour voir si ces deux
offsets sont touchés. Tant que ça n'a pas été fait, on n'en tire rien — en
particulier **pas** de lien avec le maillon `0FFAC` du §AL, qui est une adresse
de notre mémoire plate et non un offset de segment : les rapprocher demanderait
d'abord de savoir où tombe `es` à ce moment-là.


---

## Note d'intendance

- Environnement Python rétabli : `re/.venv` (capstone 5.0.7). Les scripts
  s'exécutent par `re/.venv/bin/python`. À exclure du dépôt.
- `re/dasm.py` (§AZ) désassemble une routine x86 de `out/START.unpacked.bin`,
  bornes prises dans `out/map.json`, arrêt au premier `ret` qu'aucun saut ne
  dépasse. `-t` pour tout le domaine, `-c` pour les appelants.
- `re/trous.py` (§AZ) est la seconde passe : elle amorce la descente sur les
  cibles de `call` internes aux plages non atteintes et porte la couverture de
  47,8 % à 67,0 %. Elle n'écrit pas dans `out/map.json`.
- `re/listing.py` sort `out/START.asm`, le listing complet de l'image (1,7 Mo,
  34 400 lignes). Il importe `map.py` — dont tout le rapport est sous
  `if __name__ == "__main__"` — pour en reprendre la couverture octet par
  octet. Régénérable à volonté, donc à exclure du dépôt comme `out/map.json`.
- `out/opcode_operands.json` a été régénéré par la ré-exécution de
  `count_operands.py` : il contient désormais les valeurs corrigées
  (250 / 6). Les anciennes valeurs restent lisibles dans `out/ANNEXES.md`.
