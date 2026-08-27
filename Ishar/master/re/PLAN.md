# Ce qu'il reste à écrire — plan de travail

*Relevé du jour : **232 opcodes portés**, **plus rien au repli**, **24
non-opérations réelles** ; **83 modes d'opérande sur 85**, les deux autres étant
des entrées nulles. Vingt-trois des 232 sont **creux chez le témoin** : le
différentiel n'en dit rien (§2).*

*Différentiel : **7 641 011 pas, 23 scripts, zéro écart** — 6 134 484 longueurs
d'instruction comparées, toutes conformes. Référence plus courte que les
11 710 009 d'une passe antérieure : le témoin tourne en temps réel et celle-ci
a eu dix minutes, pas quinze.*

*Ce chiffre de différentiel est **antérieur au correctif de la pile des
gestionnaires** (§0 quater) et doit être refait. Il peut diverger sans que ce
soit une régression : `ss:[0C56]` est un global du portage PC, le témoin est
écrit d'après le 68000 et n'a aucune raison de le porter.*

*Le portage PC n'a que **231 opcodes**, `00` à `E6` — voir §1.*

*Et « 232 opcodes portés » ne dit rien du moteur. Le croisement des commentaires
du C# avec le listing (`AUDIT-ASM.md` §2) donne la couverture par région —
gestionnaires d'opcodes **95 %**, ordonnanceur 80 %, mémoire et objets 67 %,
décodeur d'opérandes 61 %, **son 29 %, rendu 22 %**. Le compteur d'opcodes
mesure la région déjà faite. Les deux régions les plus basses sont exactement
les deux sections les plus ouvertes de ce plan, §6 et §7 : deux mesures
indépendantes qui désignent le même travail.*

## Comment se servir de ce fichier

Chaque entrée porte **où c'est dans le binaire**, **ce que ça fait** et
**comment on saura que c'est juste**. On les prend une par une ; à chaque fois :

1. lire le gestionnaire — `re/.venv/bin/python re/dasm.py <IMG> -c` sort la
   routine depuis `re/out/START.unpacked.bin`, bornes prises dans `out/map.json`
   et arrêt au premier `ret` qu'aucun saut ne dépasse (`-t` pour tout le
   domaine). Pour lire autour, `re/listing.py` régénère `out/START.asm`, le
   listing complet des 88 614 octets, à quatre degrés de certitude : flot de
   `map.py` (47,8 %), flot de la seconde passe `re/trous.py` marqué `+`
   (cumul 67,0 %), lecture linéaire marquée `?`, données en hexadécimal ;
2. écrire le cas dans `Machine.Advance` ou `Machine.Evaluate` ;
3. `dotnet build`, puis les contrôles ci-dessous ;
4. le différentiel contre le témoin.

**Le segment de données se lit.** `ss:0` est à l'offset image `0xC0B0`
(`IMG:025E5 : mov ax, 0x0C0B ; mov ss, ax`, et `cs` vaut zéro dans l'image à
plat). `re/ssdata.py <offset>` lit n'importe quelle variable `ss:[…]` statique,
et `--dur` liste les treize seules plages non nulles. C'est ce qui a transformé
la lecture de `cboxf` d'une conjecture en un fait.

```bash
# non-régression, après chaque portage
dotnet run --project Ishar -- --verify-io Ishar/master/Ishar --reference Ishar/master/re/out/io   # 98/98
dotnet run --project Ishar -- --vm-info                                                          # conforme

# notre trace — 15 456 529 pas attendus
KEYS=$(python3 -c "print(','.join(f'{t}:0x31' for t in range(401,2000,300)))")
ISHAR_SEED=4660 ISHAR_AUTOKEY=$KEYS ISHAR_TRACE=~/Builds/ishar-traces/jeu.txt \
  dotnet run --project Ishar -- --boot Ishar/master/Ishar/MAIN.IO --frames 20000

# celle du témoin — depuis un chemin TOUT EN MINUSCULES (voir §0)
cd ~/ishar-data && ALIS_NOTES=/dev/null \
  ALIS_KEYFRAME=$(python3 -c "print(','.join(f'{t}:0x31' for t in range(400,2000,300)))") \
  ALIS_SEED=4660 SDL_VIDEODRIVER=dummy SDL_AUDIODRIVER=dummy \
  timeout 900 ~/Builds/alis-temoin/b/alis -m -d ~/ishar-data > ~/Builds/ishar-traces/ref-jeu.txt 2>&1

python3 Ishar/master/re/tracediff.py ~/Builds/ishar-traces/ref-jeu.txt ~/Builds/ishar-traces/jeu.txt
```

**Le témoin tourne en temps réel** : la longueur de sa trace dépend de la charge
de la machine, pas du code. Ne rien lancer d'autre pendant, et citer le chiffre
obtenu plutôt qu'un chiffre d'une autre passe.

**Un compteur qui se trompe en faveur du portage est pire qu'un compteur muet.**
`couverture.py` ne voyait que `case 0x..` et `op == 0x..` ; un opcode traité hors
du `switch` passait pour un repli, et deux l'ont franchi par accident. Le motif
reconnaît désormais aussi `op is 0xNN or …`. Quand un chiffre change sans qu'on
ait écrit de code, chercher d'abord le compteur.

**Un chiffre de couverture sans sa région ne veut rien dire** — corollaire du
précédent, appris à `AUDIT-ASM.md` §2. La carte par région y est elle-même une
borne supérieure : une routine y compte pour « regardée » dès qu'**une seule**
citation tombe dans ses bornes, et ce sont alors tous ses octets qui basculent.
Elle mesure l'attention portée, pas la couverture. C'est dit dans le document,
et il faut que ça le reste.

**Le binaire est l'arbitre, le témoin est une piste.** `AUDIT-C.md` compare deux
interprètes ; `AUDIT-ASM.md` compare le portage à `out/START.asm`, qui ne se
trompe pas. Quand les deux se contredisent, c'est le second qui tranche — et un
différentiel qui se met à diverger après un correctif arbitré contre le binaire
n'est pas une régression. Ses comptes se recalculent : `re/croise_citations.py`,
`re/citations_orphelines.py`, `re/carte_regions.py`.

**Le témoin n'a pas tout non plus.** Vingt-trois opcodes sont creux chez lui
(`MISSING` puis retour immédiat, sans consommer les opérandes). Sur ceux-là le
différentiel ne dit rien, et il **diverge** dès qu'ils sont franchis.
`couverture.py` les relève désormais tout seul, dans `opcodes.c` — surtout pas
dans `newalis.c`, qui est la table d'une version *postérieure* et en laisse 217
creux : s'y fier ferait déclarer aveugle un différentiel qui voit très bien.

**Et le témoin a une lignée PC, une seule.** `render3d.c:1641 render3d_init`
choisit `calclan0_dos` / `doland_dos` / `landtofi_dos` / `clrvga_dos` /
`vgatofen_dos` quand la plateforme est petit-boutienne : `render3d_dos.c` est
donc le fichier à ouvrir pour le rendu du terrain, `render3d_68k.c` celui de
l'Atari. Partout ailleurs — `alis.c`, `script.c`, `image.c`, `opcodes.c` — il
n'y a qu'un corps, écrit d'après le 68000, et c'est le PC qui tranche (§AZ).

**Franchir la famille du contact demande une souris.** `--boot` n'en a pas et
l'exploration d'Ishar n'obéit qu'à elle. Le banc pour ces opcodes-là :

```bash
ISHAR_SEED=4660 ISHAR_AUTOKEY=$KEYS ISHAR_CLIC=160,60:2100,20 \
  ISHAR_TRACE=/tmp/clic.txt SDL_VIDEODRIVER=dummy SDL_AUDIODRIVER=dummy \
  dotnet run --project Ishar -- --frames 3200          # LD_LIBRARY_PATH=~/Builds/sdl2-prefix/lib
```

**Trois règles apprises à leurs dépens.** *Ne pas écrire dans le dossier ce que
la mesure n'a pas encore dit* — un opcode porté d'après le binaire mais jamais
franchi est *lu*, pas *vérifié*, et un opcode franchi sans jamais **trouver**
n'a prouvé que sa branche vide. *Lire le gestionnaire avant de prévoir le
travail* — ce plan a perdu 40 entrées à sa propre écriture. *Vérifier de quelle
table du témoin on parle* avant de conclure qu'il ne sait rien.

---

## 0 ter. Le reste du binaire — **§AZ**

- [x] **Le listing complet** (`re/listing.py` -> `out/START.asm`) et la
      **seconde passe** (`re/trous.py`) : la couverture prouvée par le flot
      passe de **47,8 % à 67,0 %**, 246 routines de plus. Les graines ne sont
      pas versées dans `out/map.json`.
- [x] **Vingt-quatre entrées de `map.json` sont des fantômes** — elles tombent
      dans une instruction du flot et aucune n'est cible d'un `call`. Le
      listing les regroupe et les marque. Ne pas les citer comme fonctions.
- [x] **Le reste est identifié, et il n'appelle pas d'émulation.** Statiquement
      la recherche est close : aucun `call`/`jmp` direct ne désigne les plages
      manquantes, aucun pointeur lointain n'a été rejeté à tort, les deux seuls
      sauts lointains indirects vont à des vecteurs DOS écrits à l'exécution, et
      le balayage brut des `seg:off` rend 2 773 candidats — le taux du hasard.
      Mais **33 % de l'image n'est pas 33 % du code** : sur les 29 214 octets
      restants, **7 267 seulement ont une forme de code**, soit une couverture
      réelle de **~89 % du code**. Et ces 7 267 se nomment par leurs ports :
      `0x3C4`/`0x3CE` en masse — le **pilote planaire** du §B, déroulé en seize
      copies de `IMG:1043C` à `IMG:11947` — plus le haut-parleur interne
      (`0x40`/`0x42`/`0x43`/`0x61`). Des chemins que la détection de matériel
      n'emprunte pas : une exécution n'en allumerait qu'un.
- [x] **Le listing a servi d'arbitre** (`AUDIT-ASM.md`). Sa colonne de
      certitude — flot, seconde passe `+`, lecture linéaire `?`, vidage `.` —
      permet une question qu'aucun autre document ne pose : *sur quel degré de
      certitude chaque affirmation du C# repose-t-elle ?* Les 1 001 mentions
      `IMG:` des sources se réduisent à **697 adresses**, dont **93,5 % de
      flot**, aucune hors image, aucune inventée. Deux écarts en sont sortis
      (§0 quater), et une carte de ce que le portage n'a pas regardé : sur les
      669 routines du flot, **303 (7 530 o) ne sont citées nulle part**.
- [ ] **Amener au flot la grappe des chaînes**, `IMG:06DD0`..`IMG:07108` : c'est
      la **seule** zone où le portage s'appuie sur de la lecture linéaire — 17
      des 19 citations `?`, et ce sont les opcodes `7C`, `84`, `96` et leurs
      voisins, plus les trois tampons `ss:[0C58]`/`[0C5A]`/`[0C5C]` que le
      prologue installe (`IMG:02607`..`02615`). Une graine dans `trous.py`
      depuis la table des modes les ferait passer de `?` à `+`. Portés sur une
      lecture, ils sont *lus*, pas *vérifiés* — la première des trois règles.
- [ ] **Si un jour on veut ces derniers pour-cent** : hôte DOS minimal sur
      Unicorn (installable dans le `.venv` sans `sudo`, vérifié) ou DOSBox-X
      avec `LOGC`. Une journée de mise en place pour un ou deux kilo-octets.

---

## 0 quater. La pile des gestionnaires — **`AUDIT-ASM.md`**

Le portage fondait **deux variables de l'original en une seule**.
`es:[bp-0x0A]` est la pile du corps en cours — celle que les opcodes d'appel
`05`–`07` et `11` manipulent ; `ss:[0C56]` est celle qu'un gestionnaire de tic
rendra à sa tâche, et c'est sur elle que `30`–`33` travaillent **hors du fil
principal**. `IMG:02814` les **compare** : la preuve qu'elles sont distinctes
tenait dans une instruction.

- [x] **`_pileGestionnaire` (`ss:[0C56]`)**, cinq sites. `RunHandler` **transite**
      par le global au lieu de restaurer la valeur d'entrée
      (`IMG:02679`/`02683`) : un `cstart` depuis un gestionnaire réserve une
      case qui **survit au gestionnaire**, là où le portage la rendait — et le
      premier `cjsr` du fil principal écrivait par-dessus l'adresse de retour
      que `es:[bp-0x0C]` désigne encore. `cstart` hors fil principal prend sa
      case sur le global (`IMG:02759`/`02765`) et le recale quand la case est
      déjà prise (`IMG:0277A`, qui **manquait entièrement**) ; `cleave` écrit
      `bp-0x0A` dans le fil principal (`IMG:027FD`) et le global en dehors
      (`IMG:027E0`), au lieu du premier dans les deux cas.
      **Un seul champ, sans sauvegarde autour de la réentrance** : `IMG:0837D`
      empile `ax`–`bp` mais pas `ss:[0C56]`.
- [x] **`op_11` : un `ret` sur pile vide dans un gestionnaire n'est pas un
      retour, c'est la fin du corps** (`IMG:02814`/`0281B`). C'est le mécanisme
      normal de terminaison d'un corps de tic, et il manquait : le portage
      dépilait un mot qui n'était pas à lui. Exception `FinDeCorps`, et
      **surtout pas `TickYield`** — son drapeau remonte en `again`, et la boucle
      `--boot` s'arrête quand aucune tâche n'a cédé ; un gestionnaire qui se
      termine normalement à chaque tic rendrait `again` toujours vrai et
      **masquerait tous les arrêts**. Les deux sorties sont pourtant le même
      `add sp, 2 / ret` dans l'original : c'est le portage qui a greffé sur
      `TickYield` un sens que l'original n'a pas.
- [x] **Ce que JOUER dit, et que le banc ne pouvait pas dire.** Compteurs posés
      sur les trois chemins (`HorsFilPrincipal`, imprimés en fin de course) :
      sur six parties relancées d'affilée, **0 fin de corps, 8 `cstart` hors du
      fil principal, 0 `cleave`** ; sur deux cents pas de marche, **0 / 2 / 0**.
      Deux conclusions, opposées, et il faut les deux :
      la moitié `op_11`/`FinDeCorps` du correctif n'est **jamais franchie** en
      jouant — elle reste sans épreuve ; la moitié `cstart` hors fil, elle,
      **l'est**, plusieurs fois par partie, là où `--boot` ne la touchait
      jamais. Ce que ce banc-ci ne pouvait pas valider, une partie le franchit.
- [ ] **Valider au banc souris.** Mesuré : `--boot`, 2 500 tics, **1 209 453
      instructions avant comme après, au pas près**, et `op_11` n'est jamais
      franchi hors du fil principal sur 39 Mo de trace. L'introduction ne prend
      **aucun** des deux chemins fautifs — le correctif n'est donc pas une
      régression, et ce banc-là ne le valide pas non plus. Leur portée est le
      **jeu** : superviseurs de scène, famille du contact. Le banc `ISHAR_CLIC`
      ci-dessus est celui qui peut trancher.
- [ ] **Refaire le différentiel**, périmé depuis (voir l'en-tête). S'il diverge
      sur ces chemins, l'arbitre est le binaire.

---

## 0 bis. Jouer est un banc que nous n'avions pas — **§AL**

Une partie jouée traverse en une heure ce qu'aucune mesure ne traverse en vingt
mille tics. Trois pannes en sont sorties d'un coup, et la première n'avait rien
à voir avec ce qui venait d'être écrit.

- [x] **La trace était sans borne**, et toujours active : un tuple et une chaîne
      formatée par pas, dans une `List` que rien ne vidait. **556 pas par tic**,
      donc vingt-huit mille par seconde, cent millions par heure — la liste
      dépasse les deux gigaoctets de tableau interne au bout d'une heure environ
      et lève `OutOfMemoryException`. Avant cela, la machine pagine : ça rame,
      puis ça gèle. **Un seul défaut pour les trois symptômes.** Elle est bornée
      à 4 096 pas, sauf si `ISHAR_TRACE` demande tout ; le recensement par
      opcode reste exact, tenu à part.
- [x] **Un rapport d'arrêt** — `Machine.EcrireRapport` : tic, exception, pile,
      contexte, PC, compteurs, souris, ressources chargées, et les 300 derniers
      pas. Dans le répertoire des sauvegardes, ou `ISHAR_RAPPORT`. Le tic 1 est
      couvert aussi : il tourne hors de la boucle de la vue, donc hors de son
      filet.
- [x] **Le contrôle d'intégrité des chaînes d'affichage**, celui que le projet C
      porte déjà (`image.c`, « ERROR: infinite loop »). Il compte au lieu de
      réparer en silence. Zéro sur les bancs actuels.
- [x] **Rejoué** — et les deux autres symptômes étaient bien à eux.
- [x] **Le gel situé** : `op_DC ccancall`, tic 6 451, reproductible à la graine
      près. Deux parcours de chaîne d'affichage étaient écrits **sans garde**
      (`ViderEnregistrements`, `UnlinkRecord`) ; une chaîne bouclée y tournait
      indéfiniment. Le parcours est maintenant unique, borné, et compté.
      **À retenir** : le compteur de pas ne s'incrémente qu'APRÈS le retour du
      gestionnaire, donc un opcode qui boucle est invisible à toute garde posée
      dans la boucle d'exécution. Il a fallu un marqueur posé AVANT l'appel.
- [x] **L'affichage fautif expliqué** : le tri à l'insertion, écrit la veille,
      est **incomplet**. Ranger à l'insertion suppose qu'un enregistrement soit
      re-rangé quand il bouge — l'état `2`, « déplacé », de `IMG:3F3A`. Rien ne
      le pose ici, donc les profondeurs se figent à la naissance et le groupe
      qui avance repeint dans un ordre périmé. Mesuré sur 12 000 tics de jeu :

      tri a l'insertion : 63 chaines bouclees, 11 360 paires en desordre, gel
      tri au trace      :  0                   0                          non

      Il est donc **éteint par défaut** (`ISHAR_TRI=1` le rallume). Un portage
      fidèle à moitié est pire qu'une approximation avouée.
- [ ] **Mais le tri n'est pas seul en cause** — mesuré le lendemain sur un
      autre trajet : une chaîne se casse **avec le tri éteint**, et le maillon
      fautif (`0FFAC`) est **hors du réservoir** (`05DD0`..`0A79A`). Ce n'est
      pas un mauvais rangement, c'est une écriture égarée. La comparaison
      précédente ne portait que sur un trajet ; il en fallait deux.
- [x] **Les instruments pour jouer** : `ISHAR_CLICS` (un scénario de souris),
      un chien de garde qui nomme l'étape bloquée, des marqueurs d'étape dans
      la machine, et le compte des budgets de pas épuisés.
- [x] **La comparaison au pixel du monde du jeu** — celle que le §0 et le §6
      réclamaient : **zéro écart** avec le témoin au-delà du quantum du DAC,
      l'écart maximal par pixel étant de 3.
- [x] **Trouver qui pose l'état « déplacé »** dans `START.EXE` — **fait (§AZ)**,
      et la réponse n'est pas une routine mais **huit écritures**, relevées par
      balayage de tout le binaire et toutes retrouvées dans le C sauf une :
      `IMG:03657` (`0xFF`, `createlem`), `IMG:03B08` (`1`, `killelem`),
      `IMG:042BA` (`0`, `rangesprite`), `IMG:0422E` (`0`, la validation
      d'`affiscr`, dans `IMG:04197`), et pour l'état `2` `IMG:034F1` (`putin`, branche lutin),
      `IMG:03CD4` (`updtcoord`), `IMG:031A8` (`putin`, branche carte) et
      `IMG:03D2D` (`depscreen`).
- [ ] **La validation d'un enregistrement n'est pas portée** (§AZ). `IMG:04210`
      recopie l'en-attente (`+0x12`/`+0x14`, `+0x16`, `+0x18`, `+0x23`) vers le
      validé (`+0x08`/`+0x0A`, `+0x0C`, `+0x0E`, `+0x22`) puis pose l'état `0` —
      c'est le `csprite->newad = image.newad ; newx ; newy` d'`affiscr`. Nous
      posons l'état et reprojetons depuis l'en-attente à chaque tracé.
      **Ce n'est pas un retard** : chez l'original projection, validation et
      tracé sont dans le même tour de boucle, et le §AB mesure zéro écart au
      pixel. Le jeu validé est un **mémo** — l'original ne reprojette que ce
      dont l'état n'est pas `0`. L'écart n'apparaît donc que là où l'état ne
      suit pas, ce qui remet les deux écritures d'état `2` manquantes en
      priorité devant la copie elle-même.
- [ ] **Poser les deux écritures d'état `2` qui manquent** avant de rallumer
      `ISHAR_TRI` : `IMG:031A8` (branche carte de `putin`, `IMG:03142`, op `E5`)
      et `IMG:03D2D` (`depscreen`, `IMG:03CFE`). Les deux autres écritures de
      l'état `2` sont portées, ainsi que celles de `0xFF`, `1` et `0`.
      `IMG:04256` pose en outre un état `0xFE` sans équivalent dans le C — à
      lire avant de conclure que la machine à états en a quatre.
- [x] **Le rapport d'arrêt a servi le jour même** (§AM) : `IndexOutOfRange` au
      tic 1 902, `ctx` valant 2. Symptôme. L'antécédent, dans la trace :
      « opcode 87 : mode impair 89 » — l'exécution avait déjà déraillé. Et la
      cause, dans les remarques : **« plus d'enregistrements libres » neuf fois
      au tic 1 904**.
- [x] **CAUSE PREMIÈRE TROUVÉE** (§AO) : `CreateObjectFrom` place les contextes
      de tâche par un allocateur **qui n'a jamais reculé**, et au bout de
      quelques milliers de tics il atteint la zone des enregistrements et
      l'écrase. Le `+4` d'un enregistrement reçoit un morceau de contexte, la
      liste libre s'y perd, le réservoir tombe à sec, la création d'entités
      s'arrête, l'exécution déraille. **C'est le compactage de la ZONE DES
      TÂCHES qui manque** — `IMG:083DC`/`IMG:083DE`, dans `killent`, la seule
      chose qui fasse redescendre `ss:[0BD8]`. Listé depuis longtemps, classé
      « mémoire », sans qu'on sache qu'il rendait le jeu injouable.
      Pris sur le fait par `ISHAR_GUET=1`, un observateur sur `WriteWord` : une
      demi-journée de raisonnement n'avait pas trouvé ce qu'une pile d'appel a
      dit d'un coup.

      **Correction de lecture** : ce n'est pas `IMG:07EE3` (`IMG:0803B` /
      `op_3D`), le compactage du **tas des ressources**, qui répare cela. Les
      deux zones ne se touchent pas — celle des tâches monte depuis la table
      d'objets vers le réservoir d'enregistrements, celle des ressources vit
      au-dessus du bytecode. Ce qui a effectivement réparé le §AO, c'est
      `_contextesLibres` : liste libre, meilleur ajustement, fusion des
      voisins, rembobinage du sommet, avec `ISHAR_TAS=0` pour rejouer la panne.
      La ligne ci-dessous est un autre travail.
- [x] **LE COMPACTAGE DU TAS EST FINI** — `IMG:07EE3`, les cinq passes.
      Le relevé « trois passes manquantes » en comptait une de trop : le retrait
      de l'entrée d'`atprog` (`07F4C`..`07F71`) n'a jamais manqué — c'est le
      `_resources.RemoveAt` de l'appelant, la table étant ici une liste et non
      une zone à retasser. Manquaient **deux** passes, et elles sont posées :
      la **mise à mort des tâches** dont l'identifiant est celui de la
      ressource déchargée (`07FCE`/`07FD9`) et la **correction des lutins**
      `newad` / `data` (`08012`..`08026`, `+0x08` et `+0x12` de chaque
      enregistrement de chaîne d'affichage).

      Trois choses en plus, que le rapprochement avec le C a fait apparaître :

      - **Les deux refus de `IMG:0803B`.** `op_3D` (`IMG:02DE5`) ne fait que
        ranger le mot en `ss:[0B04]` et **sauter** en `IMG:0803B` : les gardes
        de celui-ci sont donc sur le chemin. `0xFFFF` ne décharge rien
        (`08048`), et **une tâche ne décharge pas son propre programme**
        (`08050`) — c'est aussi ce qui garantit que la passe des tâches ne tue
        jamais la tâche courante.
      - **La longueur reprise n'est pas la longueur déclarée** : `08078`..`08099`
        prend l'écart jusqu'à la ressource **suivante**, et jusqu'à l'adresse de
        chargement s'il n'y en a pas au-dessus. Sans effet aujourd'hui — les
        deux coïncident — mais un bloc rétréci (`IMG:07D4E`) laisse la sienne
        périmée.
      - **Le compteur de programme vivant.** `bp-8` et `bp-6` sont corrigés,
        donc `TaskBase` et les retours empilés se recalent seuls ; le `Pc`
        linéaire de la tâche **en train de tourner**, lui, est tenu hors de la
        mémoire de la VM. `Compacter` rend de combien son bloc est descendu et
        `op_3D` en retranche autant à son `p` — c'est le
        `script->pc -= length` du témoin, que ni le plan ni le portage
        n'avaient relevé.

      **Une divergence assumée, et c'est un défaut de l'original** : `IMG:07FDC`
      reboucle sur `bx` alors que `IMG:08422` vient d'y ranger la tête de la
      liste **libre** — la boucle s'en va parcourir les entrées mortes et lit
      `es:[-0x10]`. Le témoin contourne par `entidx = prevent` ; ici le
      successeur est lu **avant** la mise à mort.

      `KillTask` **descend désormais la zone des tâches** (`083CD`..`083DC` la
      copie, `083DE` le recul de `finent`, `08402` les `atent` survivants) —
      voir `DescendreZone`. La liste libre reste en repli pour le seul cas que
      l'original traite en relançant l'interprétation (le tueur au-dessus de sa
      victime), jamais rencontré en 142 morts mesurées. Ce qui a tranché :
      une partie arrêtée au tic 11 123 avec **582 nés, 560 rendus** — pas de
      fuite — et **1 148 o libres en cinq trous** contre **408 d'un seul
      tenant** demandés. L'émiettement, donc ; et seul le déplacement recolle
      des trous qui ne se touchent pas. Le portage d'avant reste accessible
      par `ISHAR_TAS=1`. C'est cette
      zone-là, pas le tas des ressources, qui cause le §AO : elle monte depuis
      la table d'objets vers le réservoir d'enregistrements, quand le tas des
      ressources vit **au-dessus** du bytecode. Les deux ne se touchent pas, et
      le message `TAS SATURÉ` le dit désormais correctement.

      **Ce que le listing ajoute** (`AUDIT-ASM.md` §5.1) : `IMG:0837D` est le
      **cinquième appelant de la boucle d'interprétation** — le compactage
      **relance l'interprétation sur une tâche dont la mémoire vient de bouger
      sous elle**. Il empile `ax`–`bp` et `bp` deux fois, mais **pas
      `ss:[0C56]`** : la pile des gestionnaires est réellement partagée au
      travers de cette réentrance, et la reproduire demande de ne rien sauver.
      Le listing confirme aussi que c'est bien lui — `rep movsw` en `083DC`,
      `sub ss:[0BD8], dx` en `083DE`, et la taille recalculée
      `[0x12] + [0x16] + 0x34`, le même `0x34` que `CreateObjectFrom`.
- [ ] **Les deux nouvelles passes ne sont pas encore ÉPROUVÉES.** Personne ne
      leur a encore donné de travail, et le rapport le dit maintenant à voix
      haute. Sur l'introduction seule (`ISHAR_AUTOKEY=200,1400,2600`,
      6 000 tics) : **5 décharges, 390 608 o repris dont 494 016 déplacés,
      0 tâche emportée, 0 lutin recorrigé sur 0 vu, 0 recalage du PC,
      0 pointeur pendu**. `ISHAR_COMPACT=1` donne la raison, tic par tic : à
      chacune des cinq, la **seule tâche vivante est la racine**
      (`0:0@0A880`, sous la zone déplacée) et les **deux chaînes d'affichage
      sont vides**.

      **Un seul relevé sur onze** a montré la passe 5 au travail :
      **9 décharges, 520 960 o repris, 0 lutin recorrigé sur 241 VUS** — elle
      parcourt de vrais enregistrements et n'en corrige aucun, ce qui est juste,
      leurs formes étant sous la zone déplacée. Les dix autres passes — dont
      sept de 12 000 tics avec la souris (`ISHAR_CLIC=160,60:2100,20`) et des
      touches jusqu'au tic 3 700 — donnent toutes **7 décharges, 472 272 o
      repris dont 494 016 déplacés, 0 sur 0 lutin, 514 pris, crête 187**,
      identiques au chiffre près. Ce n'est donc ni la durée ni la souris qui
      manquent : c'est le **lieu**. Il faut une décharge **sous** une tâche
      vivante, seule situation qui exerce la passe 4 et le recalage du PC, et
      c'est la même partie que réclament le §2 et le §0. Citer « 241 » comme le
      résultat du banc serait citer l'exception ; voir la ligne suivante.

      Un contrôle indépendant tourne après chaque compactage : il balaie tout
      le réservoir (liste libre et trois enregistrements réservés exceptés) et
      toutes les tâches, sans emprunter les chaînes que les passes suivent, et
      imprime `POINTEUR PENDU`. Le critère des tâches est exact — `bp-0x14`
      n'est écrit qu'à la naissance de l'objet, avec l'adresse de chargement de
      sa ressource, donc il doit à tout instant valoir l'une des adresses de
      `_resources`. Le chemin de report est éprouvé en inversant les deux
      prédicats : 5 relevés par compactage, 25 sur la partie, échantillon de
      huit et compte tenu à part.
- [ ] **Une passe sur onze s'est écartée, et on ne sait pas pourquoi.** À
      graine et touches identiques : dix passes au chiffre près (7 décharges,
      472 272 o, 514 pris, crête 187) et **une seule** partie bien plus loin
      (9 décharges, 16 837 pris, 241 lutins vus). Deux explications ont été
      essayées et **écartées** :

      - *la compilation à la volée du premier lancement* — non : une
        reconstruction forcée suivie de trois passes rend les trois fois le
        chiffre commun ;
      - *la cadence en temps réel* — non : `IsharView.Run` ne prend la montre
        (`chrono.Elapsed`) que hors capture ; sous `--frames N`, `_capped` est
        posé et c'est **un tic par image**, sans horloge (`IsharView.cs:312`).

      Reste la piste la plus simple, non établie : la passe écartée tournait
      dans une **vraie fenêtre**, sans `SDL_VIDEODRIVER=dummy`, donc exposée
      aux évènements de souris et de clavier de la machine — et un évènement
      égaré au bon moment fait franchir le menu du titre, ce qui ressemble
      exactement à « la partie va plus loin ». Trois passes en `dummy` sont
      stables, mais elles ne prouvent rien : la ligne de base l'était déjà. La
      recette du banc, en tête de ce fichier, pose les deux pilotes `dummy` ;
      **les omettre était l'erreur**, et c'est ce qu'il faut corriger avant de
      chercher plus loin.

      Sans `ISHAR_SEED`, en revanche, la variance est attendue et expliquée :
      `op_2A` à opérande nulle sème depuis `Environment.TickCount64`
      (`Machine.cs:5544`). Les relevés sans graine — 137, 139, 14 146
      enregistrements pris — n'ont rien d'énigmatique.
- [x] **Les verrous en attendant** : aucun maillon hors du réservoir n'entre
      dans une chaîne ni dans la liste libre, et chaque refus se compte. Un
      réservoir perdu devient une anomalie mesurée au lieu d'une partie ruinée.
- [ ] **Le réservoir d'enregistrements se vide dans les intérieurs.** Il n'y en
      a que 500. Ma partie — plaine et forêt, 20 000 tics — n'en tient que
      **190 en crête**, 9 772 pris pour 9 597 rendus. Celle de Julien, dans la
      taverne (`60 iboishar.IO`, `61 itaverne.IO`), les épuise. Reste à savoir
      si nous en prenons trop ou en rendons trop peu ; les compteurs sont posés
      et le rapport imprime **RÉSERVOIR À SEC**.
- [x] **L'état de l'enregistrement gouverne tout ce mécanisme** — naissance
      `0xFF`, déplacement `2`, mort `1`, repos `0`. Le relevé « nous n'en
      portons que deux » était **périmé** : les quatre sont posés
      (`IMG:03657`, `IMG:03B08`, `IMG:03CD4`, `IMG:042BA`), et le C emploie
      exactement les mêmes valeurs (`s8 state`, `-1` pour la naissance). Ce qui
      manque, ce sont deux **sites** d'écriture de l'état `2`, ligne ci-dessus.

---

## 0. La mesure — **rétablie**

- [x] **SDL2** bâti depuis les sources dans `~/Builds/sdl2-prefix`, sans toucher
      au système (`libsdl2-dev` aurait demandé `sudo`).
- [x] **Le témoin** bâti par `re/temoin/instrumenter.py` dans
      `~/Builds/alis-temoin` — sept correctifs, tous posés sur un clone neuf.
- [x] **Les traces** régénérées dans `~/Builds/ishar-traces/`, pas dans `/tmp`.
- [x] **Le chemin du jeu doit être tout en minuscules.** `MAIN.IO` teste
      `oexistf("main.io")` et `oexistf("mcave.io")` dès la 140ᵉ instruction et
      branche dessus. Le `sys_fexists` du témoin fait
      `fopen(strlower(path))` — il met **tout le chemin** en minuscules,
      répertoires compris : depuis `~/Builds/ishar-data` il cherchait
      `/home/…/builds/…` et ne trouvait rien. Le jeu vit désormais dans
      `/home/jpeloille/ishar-data`, et `instrumenter.py` refuse un chemin qui
      porte une majuscule. Les liens en minuscules sur les noms de fichiers
      restent posés — ils ne suffisaient pas, mais ils sont justes.
- [x] **Recontrôler les portages faits sans témoin** — souris, fondus, curseur,
      instantané des champs de tâche, `calign`, `cmovcolor` : compris dans les
      7 641 011 pas ci-dessus, sans écart.
- [ ] **Reprendre la comparaison au pixel** du monde du jeu (§AB) : la planche
      se prend maintenant avant le curseur, le critère reste l'écart au delà du
      quantum du DAC.

---

## 1. Quarante « manques » qui n'en étaient pas — **déjà fait**

En dressant la liste, le premier réflexe a été de lire les gestionnaires plutôt
que de les compter. Deux découvertes.

### Seize `ret` nus

Le portage PC les a vidés, comme les huit déjà connus du §Z :

| op | nom | | op | nom | | op | nom | | op | nom |
|---|---|---|---|---|---|---|---|---|---|---|
| `01` | `cesc1` | | `02` | `cesc2` | | `03` | `cesc3` | | `04` | `cbreakpt` |
| `0B` | `cjsrabs` | | `0C` | `cjmpabs` | | `0D` | `cjsrind16` | | `0E` | `cjsrind24` |
| `0F` | `cjmpind16` | | `10` | `cjmpind24` | | `22` | `cmul` | | `23` | `cdiv` |
| `C8` | `cscmap` | | `C9` | `cscdump` | | `D3` | `cengine` | | `D4` | `cautobase` |

Les six formes de saut tiennent en sept `C3` consécutifs (`IMG:2801`..`2807`).
Elles servaient aux sauts inter-scripts dans l'espace **plat** du 68000 ; le
portage segmenté, où le code d'une tâche tient dans un segment de 16 bits (§U),
n'en a pas voulu. Le jeu s'en passe : les formes **relatives** — `cjsr8/16/24`,
`cjmp8/16/24` — sont portées et franchies des millions de fois.

`cmul` et `cdiv` de même : les opérateurs arithmétiques du langage sont des
**modes** (`omul`, `odiv`, `omod`), et ceux-là fonctionnent.

### La table des opcodes s'arrête à `E6`

`IMG:026F2` : `call word ptr cs:[bx + 0x24]`, **sans aucune borne**. La table des
opcodes commence donc en `cs:[0x24]`, celle des modes en `cs:[0x1F2]` — et
`0x24 + 2 × 0xE7 = 0x1F2`. **Les deux tables se recouvrent.** L'entrée d'un
opcode `k ≥ 0xE7` *est* celle du mode `2 × (k − 0xE7)`, vérifié entrée par
entrée : `E7 -> IMG:069C7 = mode 00` … `FF -> IMG:06BF6 = mode 30`.

Le portage PC a donc **231 opcodes**, `00` à `E6`. Les noms au delà — `czoom`,
`cwalkmap`, `caset`, `cscsky`… — viennent du témoin, qui couvre les jeux
Silmarils plus tardifs où le jeu d'opcodes s'est étendu. Vingt-cinq entrées du
plan disparaissent avec eux, dont la moitié de ce qu'on croyait être le moteur
3D.

Le mécanisme était déjà porté ; sa **borne partait de `0xE8`**, si bien que
`op_E7` retombait au repli alors qu'il est l'alias du mode `00`. Corrigé.
`couverture.py` ne reconnaissait pas non plus la forme `case >= 0xNN:` et
comptait les vingt-cinq au repli.

**Bilan : 110 → 70 opcodes à écrire ; 8 → 24 non-opérations ; 138 → 162 portés.**

---

## 1 bis. Quarante et un opcodes portés d'affilée

Le §1 ayant dégagé le terrain, les gestionnaires courts se sont enchaînés. Tous
lus dans le binaire, tous contrôlés — codec 98/98 et **5 687 063 pas** sur
8 000 tics, inchangés à chaque étape.

**Six gabarits faux** ont été trouvés au passage, et c'est le vrai gain :

| op | la table disait | le binaire dit |
|---|---|---|
| `89 cdefvect` | 1 octet direct | un octet `n`, puis `3n + 3` sautés — **longueur variable** |
| `91 cdefworld` | 2 octets directs | un mot **puis cinq** (`rep movsb`) — le §Z l'avait relevé sans corriger la table |
| `25 csprinti` | 1 octet direct | une **chaîne** terminée par zéro, dans le flux |
| `AF cgettime` | rien | **trois** octets de destination |
| `B0` / `B1` | rien | un octet de destination chacun |
| `74 cfreadv` | 1 octet direct | un octet de **destination**, de longueur variable |

Chacun aurait désynchronisé le flux au premier script qui l'emploie.

**Encore huit opcodes vidés** par le portage PC, qui consomment sans agir :
`6E cnoise` (quatre expressions), `7A cdraw`, `7B cbox`, `81 cpicture`,
`D9 cautomode`, `DA cautofile` (une **chaîne**), et l'horloge entière —
`AE csettime` et `AF cgettime` appellent `IMG:144F` et `IMG:1450`, deux `C3`.

**Et un boutisme de plus** : `cfreadv`/`cfwritev` retournent leur mot
(`xchg dl, dh`), comme `cfreadb` le fait pour les tableaux (§AA).

Restent surtout les gestionnaires longs — la détection de collision et ses
dérivés.

---

## 2. Le déplacement et la détection — **fait**, 22 sur 22

- [x] **Les neuf qui passent par `IMG:4BDD`** — `ctstmov` (53), `ctstset` (54),
      `cftstmov` (55), `cftstset` (56), `cvtstmov` (8E), `cvftstmov` (8F),
      `cwtstmov` (A3), `cwftstmov` (A4), `ctstform` (A5). Une seule routine de
      recherche, neuf façons de la préparer. Voir §AI du dossier : l'arbre de
      formes, le répertoire `bloc[+0x0E]`, le masque testé du seul côté
      candidat, et `ss:[0C96]` qui **survit** à un test de déplacement.
- [x] **`IMG:48CC`**, le lecteur de vecteur, porté avec eux : il rend le centre
      de la boîte d'une forme, et n'applique le miroir qu'aux ressources de
      version `0x15` ou plus. `cwmov` (A2) et `cwlive` (3C) l'attendaient aussi.
- [x] **Les gabarits**, vérifiés mécaniquement par le compte des `call 0x69A6` :
      les neuf concordent avec `ShapeAudit`.
- [x] **Franchis** — `ctstform` 110 fois, sur un clic dans la vue 3D. Il a fallu
      deux instruments pour y arriver : `ISHAR_CLIC` et la trace sur le chemin
      SDL (`--boot` n'a pas de souris, et l'exploration d'Ishar n'obéit qu'à
      elle).
- [ ] **Ce qui reste sans preuve** : aucun contact **positif** n'a été observé.
      La plaine est vide — quatorze entités dans la chaîne, aucune ne portant de
      forme. Seul le chemin « rien à toucher » a été emprunté. Pour aller plus
      loin il faut une rencontre, donc une partie menée bien plus avant.

- [x] **`cwmov` (A2)**, le douzième : `IMG:48CC` et rien d'autre, trois mots
      ajoutés à la position. `cvmov` (90) et `cfindcla` (CA) l'étaient déjà.

- [x] **`cfindmat` (93)** et sa routine `IMG:4FD0` — la matière sans la
      géométrie. Deux défauts du binaire reproduits tels quels : l'aiguillage
      des enfants inversé (`IMG:50A9`) et la table jumelle lue au lieu d'être
      écrite (`IMG:50E5`). Voir §AI.
- [x] **Les huit recherches par distance** — `cnearent` (59), `cneartyp` (5A),
      `cnearmat` (5B), `cviewent` (5C), `cviewtyp` (5D), `cviewmat` (5E),
      `cnearcla` (CB), `cviewcla` (CC). Trois boucles, une mesure
      (`IMG:5600`), un drapeau (`ss:[0C76]`) pour passer de la sphère au cône.
      `cneartyp` était déjà porté, et **mal** : il rangeait la distance dans la
      table jumelle, qu'aucune de ces boucles ne touche.

- [x] **`capproach` (8C) et `cescape` (8D)** — ils ne déplacent rien : ils
      CHOISISSENT une direction. Parmi les vecteurs disponibles, celui dont le
      produit scalaire avec la direction de la cible est le plus grand ou le
      plus petit devient le vecteur propre de la tâche. Les vecteurs viennent du
      jeu de la tâche (`bp-0x20`) ou, à défaut, d'une table de **vingt-six**
      gravée en `cs:0x6866` — le cube 3 × 3 × 3 privé de son centre. La table
      est recopiée telle quelle et vérifiée octet par octet contre le binaire.

---

## 3. Le monde 3D et la carte — **fait**

- [x] `cdefworld` (91), `cworld` (92), `cautomode` (D9), `cautofile` (DA) au
      §1 bis.
- [x] `cbackstar` (D1) et `cstarring` (D2) — six expressions puis un mot remis à
      zéro pour l'un, huit expressions pour l'autre, dans les mêmes huit mots du
      **segment de code** (`cs:[5D0C]`..`cs:[5D1A]`). `cbackstar` fait de plus
      commuter deux bits de l'octet `+1` de l'élément courant : `& 0xE7`
      toujours, `| 0x18` si le premier mot n'est pas nul.
- [x] `cscback` (DF) — un octet et cinq mots. Le gestionnaire empile l'**ancien**
      octet en entrant et le dépile en sortant : `dx` rend la valeur précédente.
- [x] `cwmov` (A2) et `cwlive` (3C), qui attendaient `IMG:48CC`. `cwlive` est
      `clive` précédé d'un décalage ajouté à la position héritée (`IMG:2D43`).

**Réserve honnête** : rien ne relit encore `_etoiles` ni `_fondScene` — le rendu
3D n'existe pas. Ces trois-là sont *portés* au sens où leur état est juste et
leur flux consommé exactement ; ils ne sont pas *observables*.

---

## 4. Le reste des familles — **fait**

Le dégraissage a emporté presque tout ce que cette section annonçait. Il reste :

- [x] **`69 cdefcolor`** (`IMG:5B6C`) — deux expressions, puis un mot aux
  octets retournés à `ss:[0E43] + 2 × rang`. Porté avec une réserve écrite : le
  pas de deux octets ne s'accorde pas aux trois octets par couleur d'une palette
  VGA, et la garde `ss:[0x2897]` vaut pourtant 1 en VGA. Voir §AI.
- [x] **`7C cboxf`** (`IMG:64D0`) — le rectangle **plein**, et le seul du
  dessin vectoriel que le portage PC ait gardé avec `cplot`. Il ne passe pas par
  la liste d'affichage : il remplit l'enregistrement d'indice zéro — celui sur
  lequel la chaîne se termine — et appelle le pilote sur-le-champ. Le
  descripteur gravé en `ss:0x0B60` se révèle être un en-tête de lutin de type
  `0x01`, celui que `SpriteDuBloc` connaît déjà. Voir §AI.
- [x] **Les trois ÉCRITURES de fichier** — `cfcreat` (72, `IMG:63AB` :
  `INT 21h AH=3Ch` avec un attribut nul puis fermeture immédiate — il crée un
  fichier **vide**, et le mot qui suit la chaîne est lu et jeté), `cfdel` (73,
  `IMG:63BA` : `AH=41h`) et `cfwritei` (76, `IMG:63F8` : `AH=40h`, et `cx`
  compte la chaîne **avec** son octet nul).

**La décision prise.** Ces trois-là sont les seuls opcodes du portage qui créent
et effacent des fichiers. Le jeu MS-DOS les posait à côté de `START.EXE` ; ici
ils écrivent dans un répertoire à part :

```
<répertoire du jeu>/../sauvegardes        (ISHAR_SAUVEGARDES le déplace)
   = master/sauvegardes dans l'arborescence courante
```

Il tombe sous la même exclusion que le reste de `master/` — voulu : une partie
enregistrée n'a pas à être versionnée non plus. `--boot` affiche le chemin
retenu.

créé à la première écriture, et **interrogé en premier** par `FindGameFile` pour
qu'une partie enregistrée se relise. Les fichiers d'origine ne sont jamais
touchés : `cfdel` n'efface que dans ce répertoire, `cfcreat` n'y crée que là, et
`OuvrirFichier` n'accorde l'écriture qu'aux fichiers qui s'y trouvent — quel que
soit le mode demandé par `cfopen`.

---

## 5. Les modes d'opérande — **fait**, 83 sur 85

Il n'y en avait pas 65 à écrire. Il y en avait **quatre**.

La table des modes ne va pas jusqu'à `0xFE` : elle s'arrête à `0xA8`, parce que
`cs:[0x1F2 + 0xAA]` est `cs:[0x29C]`, la table des **destinations**. Et celle-ci
est suivie d'elle-même, à `cs:[0x2D8]`, pour les affectations « += ». **Quatre
tables contiguës**, chacune commençant où la précédente finit :

```
0x024  opcodes             231 entrées  -> 0x1F2
0x1F2  modes                85 entrées  -> 0x29C
0x29C  destinations         30 entrées  -> 0x2D8   (IMG:2932)
0x2D8  destinations « += »  les mêmes   -> 0x314   (IMG:295A)
```

- [x] **`96`** et **`98`** — la pile de chaînes : empiler, et dépiler dans le
      second accumulateur après échange.
- [x] **`7E`** — `right$`.
- [x] **`80`** — devrait être `mid$` ; le gestionnaire n'a pas de retour de
      boucle et ne recopie qu'un caractère. Cinquième défaut du binaire
      reproduit tel quel (§AJ).
- [x] **La comparaison de chaînes** (`8A`..`94`), qui était portée mais par un
      `CompareOrdinal` : `IMG:6FF2` soustrait sur un OCTET, et rend « égal » dès
      que la chaîne de gauche est épuisée.
- [x] **`re/modes.py`** — le recensement, qui lit la table dans le binaire et
      les `case` dans `Machine.cs`. `--vm-info` ne décrit que le début de la
      table et le dit désormais.
- [x] **`ISHAR_MODES=<fichier>`** — le compteur de franchissements, et
      `modes.py <fichier>` qui en fait une colonne. Il a servi tout de suite :

      modes franchis : 48 distincts sur 83, 44 839 130 évaluations
      portés mais JAMAIS franchis : 35, dont les six comparaisons 8A..94

      **Le différentiel n'a donc rien validé de ce §5.** Les quatre modes écrits
      ici et la comparaison corrigée ne sont pas franchis : « zéro écart »
      voulait dire « jamais appelé ». Il fallait un compteur pour le savoir.
- [x] **`re/csutil.py`** — la lecture des étiquettes `case`, en UN seul endroit.
      Deux compteurs avaient eu le même angle mort ; il n'y en aura pas un
      troisième.

**Les deux qui restent n'existent pas** : `3C` et `3E` ont une entrée **nulle**,
et un `jmp cs:[..]` y sauterait à `cs:0000`, c'est-à-dire dans les tables de
dispatch elles-mêmes.

---

## 6. Le rendu

- [x] **`cboxf`** y est arrivé par la bande : c'est un tracé **immédiat**, pas
      une entrée dans la liste d'affichage. La fenêtre le ramasse comme elle
      ramasse `cplot`, après la liste et avant le curseur. Ni l'un ni l'autre
      n'est franchi par les exécutions mesurées ; `--boot`, qui n'a personne
      pour les ramasser, en affiche désormais le compte.
- [x] **Les deux constantes du segment de données** (§AK). `ss:1143` est
      l'**ombre du convertisseur** : ce que le DAC porte déjà, pour que
      `IMG:0F55A` n'envoie au retour de balayage que les couleurs changées. Elle
      est à `FF` parce qu'un DAC VGA ne rend que six bits et que `FF` ne peut
      égaler aucune couleur — la première passe écrit donc les 256. Notre
      fenêtre relit tout à chaque image : identifiée, pas portée.
      `ss:0E35` est la suite **`615 / (3 + i)`** pour `i` de 0 à 13. Mais la
      paire d'octets `35 0E` n'apparaît **nulle part** dans l'image : aucune
      instruction ne nomme cette adresse. Donnée morte, comme la table clavier
      avec majuscule du §8.
- [~] **Le tri à l'insertion** (`IMG:3F3A` + `IMG:4278`), écrit mais **éteint**
      faute de l'état « déplacé » — voir §0 bis. Ce qui suit reste vrai de ce
      qui est écrit ; c'est le déclencheur qui manque. La passe de mise à jour est un **automate sur l'octet d'état** :
      `0` déjà placé, `1` mort, autre — `0xFF` à la naissance — projeté,
      décroché, réinséré. Un enregistrement n'est rangé qu'**une fois**, et
      c'est ce qui rend le portage tenable.
      La règle d'égalité de `IMG:42AD` n'était pas anecdotique : **249 396
      égalités en 3 200 images**. Contrôle : `DesordreTri` reste à **zéro**.
- [x] **Le tri global entre éléments**, qui était un défaut : l'ancien code
      accumulait les enregistrements de TOUS les éléments avant de trier, alors
      que `IMG:4443` boucle sur les éléments par-dessus et n'entre que dans la
      chaîne d'un seul à la fois. L'original ne trie jamais entre éléments.
      C'est de là que viennent les 1 833 pixels changés, et non de la règle
      d'égalité — laquelle donne le même ordre qu'avant (le plus récent devant
      dans les deux cas).
- [x] **Vérifié au pixel** (§AL) : sur le monde du jeu, **zéro écart** avec le
      témoin au-delà du quantum du DAC. L'alignement des images n'a pas eu à
      être calculé — la scène est stable assez longtemps pour que n'importe
      quelle image de la plage convienne.
*La carte par région du binaire met le rendu à **22 %** — la région la moins
regardée de toute l'image, avec le son. Ce n'est pas une queue de liste, c'est
le sous-système que le portage a le moins lu (en-tête, et `AUDIT-ASM.md` §2).*

- [ ] **Le tri à l'insertion est éteint** : il lui manque l'état « déplacé ».
      Voir §0 bis.
- [ ] **L'effacement sélectif — LE point bloquant du jeu**, et non un détail
      cosmétique. Julien : « une fois que je rencontre des méchants je perds
      l'affichage de mon personnage, je vois plein de monstres, tout finit par
      se superposer. » Dehors cela ne se voit pas — le décor repeint l'écran
      entier à chaque image ; en combat les monstres bougent sur un fond fixe et
      **rien ne les efface**.

      L'architecture manquante est celle du second interprète : **deux tampons**
      (`image.physic`, `image.logic`) et une liste de **fenêtres sales**
      (`memfen` les enregistre, `oldfen` les restaure, `trsfen` les recopie),
      échangés à chaque image (`image.c`, la fin de la passe d'affichage). Nous
      n'avons qu'un tampon, jamais effacé.

      `ISHAR_EFFACE=1` efface l'écran à chaque image : ce n'est PAS fidèle — les
      écrans fixes de l'introduction s'éteignent — mais c'est le défaut
      exactement à l'envers, et le comparer dit lequel gêne où. Vérifié : avec
      lui, le monde du jeu se rend correctement et l'écran-titre devient noir.
- [ ] **La clé de tri du milieu**, portée mais **inerte** : `cordspr` n'est
      franchi qu'une fois en 15,4 M de pas et les 152 blocs de la liste portent
      un ordre nul. À reprendre quand le jeu s'en servira.

---

## 7. Le son

*La région `08C00`–`0F000` est à **29 %** de routines regardées : avec le rendu,
le moins lu du binaire. Les quatre cases ci-dessous ne sont pas quatre détails.*

- [x] **L'arbitrage de `csound`** — et d'abord ceci : `IMG:0880F` a l'air de le
      sauter quand l'appareil offre plusieurs voies (`cmp byte cs:[0xE93E], 1 ;
      ja`), mais `ja` est un « strictement au-dessus » et cet octet ne vaut
      jamais que 0 ou 1. **Le saut est mort, l'arbitrage s'applique toujours.**
      La cinquième comparaison — contre le bruitage en cours, `cs:[0xCEBB]`,
      `0x80` au repos — est portée ; la trace marque les refus.
- [ ] **Les quatre voies du traqueur** dans cet arbitrage (`cs:[0xDEAE]` et
      suivantes, espacées de `0x10`) : leur champ de priorité n'a pas été lu.
      Un arbitrage inventé serait pire qu'un arbitrage partiel avoué.
- [ ] **La voie FM de `cding`** sur AdLib et Sound Blaster — champ `[di+0x0A]`.
- [ ] **Les effets par voie** `0x4`, `0x7`, `0xE` du traqueur.
- [ ] **Les instruments 3 et 5** — bruit à pleine amplitude. Percussion, ou
      troisième format. Le témoin ne peut pas trancher : il ne lit pas les mêmes
      octets (37 octets consécutifs introuvables dans les `.IO`).

---

## 8. Ce qui n'est pas un manque

- **vingt-quatre non-opérations réelles** — les huit du §Z (tous sur
  `IMG:26F9`) et les seize du §1.
- **vingt-cinq opcodes qui n'existent pas** — `E7`..`FF`, alias des modes `00`
  à `30` par recouvrement de tables.
- **trois opcodes vidés mais à gabarit** — `cxyscroll` (`82`), `cmovcolor`
  (`BD`), `clinepalet` (`D8`) : deux expressions consommées, aucun effet. Ils ne
  peuvent pas passer `Unused` : leur gabarit compte.
- **`ss:[0CBB]`**, le nombre d'étapes du fondu : posé, **jamais lu**.
- **la table de traduction avec majuscule** `cs:[0x43E]` : remplie au démarrage,
  jamais lue. C'est pourquoi le menu des langues veut le pavé numérique.

---

## Annexe A — le repli est vide

Les 232 opcodes du portage PC sont écrits : 24 sont des `ret` nus (§1), 25 sont
les alias de modes (§1), 183 ont un effet. **Aucun ne tombe plus dans le
traitement générique.**

Reste à les **prouver**, ce qui est un autre travail : le différentiel n'en
traverse que 78, et le témoin est creux sur 23 d'entre eux. Le tableau de bord
est `couverture.py`, qui distingue désormais trois choses — le gabarit, l'effet,
et si le témoin a de quoi juger.

---

## Annexe B — la table des modes est complète

83 modes portés sur 85 ; les deux autres (`3C`, `3E`) ont une entrée nulle et
n'existent pas. Le relevé se refait par `python3 re/modes.py -v`, qui lit la
table dans `out/START.unpacked.bin` et les `case` dans `Machine.cs` : il ne peut
pas dériver du code.
