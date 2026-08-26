# Ce que `START.asm` dit du portage C#

**Objet** — arbitrer `Ishar/Vm/*.cs` contre le **binaire**, et non contre le
témoin C. `AUDIT-C.md` compare deux interprètes ; ce fichier-ci compare le
portage à la seule chose qui ne se trompe pas, l'exécutable dépaqueté, tel que
`out/START.asm` le donne à lire.

**Ce que le listing apporte de neuf.** `FINDINGS-SUITE.md` porte déjà les faits
tirés du binaire, adresse par adresse. Le listing complet, lui, porte une chose
qu'aucun autre document n'a : **une colonne de certitude sur chacun des 88 614
octets**. Les quatre degrés — flot (`   `), flot de seconde passe (`+`), lecture
linéaire (`?`), vidage (`.`) — permettent une question que personne n'avait
encore posée : *sur quel degré de certitude chaque affirmation du C# repose-t-elle ?*

Trois verdicts, comme dans `AUDIT-C.md`, mais avec un arbitre binaire :

| verdict | ce que ça veut dire |
|---|---|
| **confirmé** | le C# fait ce que le listing montre |
| **écart** | le listing montre autre chose ; le C# est fautif |
| **non lu** | le C# affirme quelque chose que le listing ne prouve pas |

---

## 1. Le croisement — où le C# pose les pieds

Les 1 001 mentions `IMG:` des sources C# se réduisent à **697 adresses
distinctes**, chacune classée par le degré du listing à cette adresse :

| degré du listing | adresses citées | part |
|---|---|---|
| flot depuis le point d'entrée | 652 | 93,5 % |
| flot de seconde passe (`+`, `trous.py`) | 23 | 3,3 % |
| **lecture linéaire, jamais atteinte (`?`)** | **19** | 2,7 % |
| **vidage hexadécimal (`.`)** | **3** | 0,4 % |
| hors listing | 0 | — |

**Zéro citation hors image, zéro adresse inventée.** Sur 697, aucune ne tombe
en dehors des bornes du fichier. C'est le premier résultat, et il est bon.

### 1.1 Les 22 citations qui ne reposent pas sur du flot — **non lu**

Dix-sept des dix-neuf `?` forment **une seule grappe**, `IMG:06DD0`–`IMG:07108`,
et c'est la famille des chaînes de caractères : les trois tampons que le
prologue installe en `ss:[0C58]`, `ss:[0C5A]`, `ss:[0C5C]` (`IMG:02607`–`02615`,
valeurs `0x802` / `0x902` / `0xA02`). Le C# s'en sert pour les opcodes
`7C` (tronquer, `IMG:6DFE`), `84` (premier caractère, `IMG:6F2B`),
`96` (pile de chaînes, `IMG:7093`) et la famille voisine.

```
IMG:06DD0 06DDE  (vidage)   IMG:06DFE 06E13 06E2B 06E4F 06E83
IMG:06F2B 06F38 06F45 06F55 06F6D 06FAD 06FBA
IMG:07093 07097 070AE 07108
```

Les trois restantes : `IMG:01249` (`IsharView.cs`), `IMG:093B7` (`Son.cs`),
`IMG:0F7F2` (`Machine.cs`), plus `IMG:140EE` (`Reglages.cs`) qui tombe dans un
vidage — vraisemblablement une table de données, ce qui est légitime.

Un contrôle de phase a été tenté — les cibles de saut de la grappe tombent-elles
sur des débuts d'instruction ? — et il **n'a aucun pouvoir discriminant** :
118 sur 118 dans la grappe douteuse, mais aussi 52 sur 52 dans le cœur de
l'interprète et 69 sur 69 en zone basse. Un test qui ne sépare pas ce dont on
doute de ce en quoi on a confiance ne prouve rien ; il n'est pas retenu.

Reste le fait brut, qui se suffit : ces routines n'ont **jamais été atteintes
par la descente**. Le C# les a portées sur une lecture linéaire, pas sur un
flot. **À nommer comme telles tant que `map.py` ou `trous.py` ne les atteint
pas.**

## 2. Le sens inverse — le moteur que le portage n'a pas regardé

Sur les **669 routines** que la descente a établies (25 649 octets) :

| | routines | octets |
|---|---|---|
| citées par au moins un commentaire C# | 366 | 18 119 |
| **jamais citées** | **303** | **7 530** |

Les plus grosses jamais citées, en octets :

```
IMG:0185E 302   IMG:0F2DE 266   IMG:01B9E 244   IMG:0B392 208   IMG:15208 203
IMG:016CE 194   IMG:0072D 183   IMG:153FD 159   IMG:08F49 121   IMG:10F1E 113
```

`IMG:0072D` est appelé par le prologue lui-même (`IMG:025FC`) et `IMG:01624`
par `IMG:02DBD` : ce ne sont pas des routines mortes, c'est **la couche
système** — DOS, VGA, interruptions, temporisation — que le portage remplace
par SDL au lieu de la porter. Le reste se répartit ainsi :

| région | octets de flot | effleurés | part effleurée |
|---|---|---|---|
| `00000`–`02600` amorce, DOS, VGA, interruptions | 5 138 | 3 224 | 63 % |
| `02600`–`02900` ordonnanceur + boucle d'interprétation | 719 | 574 | 80 % |
| `02900`–`06900` gestionnaires d'opcodes | 11 335 | 10 795 | **95 %** |
| `06900`–`07200` décodeur d'opérandes + chaînes | 827 | 508 | 61 % |
| `07200`–`08C00` disposition mémoire, objets, ressources | 2 559 | 1 716 | 67 % |
| `08C00`–`0F000` son, fichiers, divers | 2 615 | 761 | **29 %** |
| `0F000`–`15A66` rendu, terrain, bas niveau | 2 456 | 541 | **22 %** |

**Ce compteur se trompe en faveur du portage, et il faut le dire.** Une routine
est comptée « effleurée » dès qu'**une seule** citation tombe dans ses bornes,
et ce sont alors **tous** ses octets qui basculent : un commentaire citant
`IMG:3CCF` crédite les 302 octets de la routine qui le contient. Ces parts
mesurent donc l'**attention portée**, pas la couverture — ce sont des bornes
supérieures. Le classement, lui, résiste : les gestionnaires sont regardés,
le son et le rendu ne le sont pas.

**« 232 opcodes portés » ne dit rien du moteur.** Le compteur d'opcodes mesure
la région à 95 % et laisse dans l'ombre celles à 29 % et 22 %. Un chiffre cité
sans sa région est trompeur.

## 3. Trois invariants de structure, lus dans le listing

### 3.1 La boucle d'interprétation ne rend jamais la main — **confirmé**

```
026EB   sub  ah, ah
026ED   lodsb
026EE   add  ax, ax
026F0   mov  bx, ax
026F2   call word ptr cs:[bx + 0x24]
026F7   jmp  0x26EB                     ; inconditionnel
```

Aucune sortie. Pourtant l'ordonnanceur l'**appelle** trois fois (`IMG:02680`,
`026AF`, `026D2`) et reprend la main. La sortie est ailleurs : `IMG:02D94`,
deux instructions, `add sp, 2 / ret` — le gestionnaire **jette l'adresse de
retour de la boucle** et rend la main à l'ordonnanceur.

Le C# porte **trois des quatre chemins** qui mènent à `IMG:02D94` :
`TickYield` pour les opcodes `42`, `43` et `3F`, avec le détail juste que
`IMG:02D98` (`cstopret`) dépile d'abord dans le fil principal et pas en dehors
(`Machine.cs:3760`–3780). Le quatrième chemin est `IMG:0281B`, et il manque —
c'est l'objet du §3.4.

### 3.2 `ss:[0C19]` — **confirmé**

L'ordonnanceur exécute jusqu'à **trois corps par tâche et par tic** : le
gestionnaire `[si+0x0A]` (`IMG:02667`, sous condition du signe et du bit 1 de
`es:[bp-0x24]`), le fil principal repris en `es:[bp-8]`, puis le gestionnaire
`[si+6]` (`IMG:026B6`). Le drapeau `ss:[0C19]` vaut zéro pour le premier et le
troisième, et il est incrémenté pour le second (`IMG:026AA`).

Ce n'est pas de la décoration : à `IMG:0274A` il sélectionne **deux corps
entièrement différents** de `cstart`. Le C# le modélise sous le nom
`InMainThread` et branche aux mêmes endroits.

### 3.3 `ss:[0C56]` — **écart**

Le global n'a que **neuf références dans tout le binaire**, toutes entre
`IMG:02679` et `IMG:02814`. C'est le canal par lequel la pile de la VM traverse
un gestionnaire de tic. Autour de chaque appel à `IMG:026EB` :

```
02675   mov ax, es:[bp-0xA]      02679   mov ss:[0C56], ax
02680   call 0x26EB
02683   mov ax, ss:[0C56]        02687   mov es:[bp-0xA], ax
```

Le portage, `Machine.cs:6081`–6083 (`RunHandler`) :

```csharp
var pile = Memory.ReadWord(ctx + FieldStackPointer);    // ss:[0C56]
var steps = Run(maxSteps);
Memory.WriteWord(ctx + FieldStackPointer, pile);        // restaure la valeur d'ENTREE
```

**Ce n'est pas la même chose.** L'original relit le **global**, pas la copie —
et trois sites l'écrivent pendant le corps, tous dans le chemin
`ss:[0C19] == 0`, c'est-à-dire **exactement le chemin gestionnaire** :

| site | opcode | effet |
|---|---|---|
| `IMG:02765` | `cstart`, première case | `C56 -= 2` |
| `IMG:0277E` | `cstart`, case déjà prise | `C56 := es:[bp-0xC]` |
| `IMG:027E0` | `cleave` | `C56 := es:[bp-0xC] + 2` |

Donc un `cstart` exécuté depuis un gestionnaire réserve une case qui, dans
l'original, **survit au gestionnaire** : `es:[bp-0xA]` ressort décrémenté de 2.
Dans le portage, la restauration la rend. Le fil principal du même tic repart
alors avec un pointeur de pile 2 octets trop haut, et son premier `cjsr`
(`PushPc`, opcodes `05`–`07`) écrit **par-dessus** la case que `es:[bp-0xC]`
désigne toujours ; le `cleave` qui suit relit une adresse de retour écrasée.

Le C# modélise pourtant bien la descente côté `cstart` (`Machine.cs:2698`–2702,
`StackPointer = sp`) : c'est la restauration de `RunHandler` qui la défait. Le
commentaire de `RunHandler` — « son pointeur de pile est rendu tel qu'il était
(`IMG:2675`/`2683`) » — est la lecture à corriger : ces deux instructions ne
restaurent pas, elles font **transiter** par un global que `30`–`33` modifient.

Le cas apparié — `cstart` et `cleave` dans le même corps — retombe juste par
accident, ce qui explique qu'on ne l'ait pas vu.

### 3.4 L'opcode `11` hors du fil principal — **écart**

Même famille, même cause. `IMG:02808`, le corps de `cret` :

```
02808   cmp byte ss:[0C19], 0
0280E   jne 0x281E             ; fil principal : dépiler
02810   mov ax, es:[bp-0xA]
02814   cmp ax, ss:[0C56]
02819   jl  0x281E             ; il reste de l'empilé depuis l'entrée : dépiler
0281B   jmp 0x2D94             ; sinon : add sp,2 / ret -> FIN du gestionnaire
```

Autrement dit : **dans un gestionnaire, un `ret` sur pile vide n'est pas un
retour, c'est la fin du corps.** C'est le mécanisme normal de terminaison d'un
gestionnaire de tic.

Le portage dépile inconditionnellement (`Machine.cs:2648`–2653,
`case 0x11: var next = PopPc();`). Il n'a pas le test. Un corps de gestionnaire
qui se termine par `cret` fait donc dépiler au portage un mot qui n'est pas à
lui, et il repart à une adresse arbitraire — en pratique interceptée par le
garde `Memory.IsWritten(pc)` de `Run`, qui arrête la trace au lieu de corrompre
en silence.

**Ces deux écarts sont réels et dormants sur le chemin mesuré.** Le
différentiel contre le témoin ne peut pas les voir si le témoin restaure lui
aussi — il est écrit d'après le 68000 et n'a aucune raison de porter un global
du portage PC. C'est le cas d'école de ce que le listing tranche et que
7 641 011 pas de différentiel laissent passer.

Mesure faite après correction, banc `--boot` de l'introduction, 2 500 tics,
`ISHAR_SEED=4660` et les touches automatiques du `PLAN.md` :

| | avant | après |
|---|---|---|
| tics exécutés | 2 500 / 2 500 | 2 500 / 2 500 |
| instructions franchies | **1 209 453** | **1 209 453** |
| budgets de pas épuisés | 0 | 0 |
| `op_11` terminant un corps de gestionnaire | — | **0** |

**Au pas près.** Sur 39 Mo de trace, `op_11` n'est jamais franchi hors du fil
principal, et les 27 franchissements de `30`–`33` ne changent rien au compte.
L'introduction ne prend donc **aucun** des deux chemins fautifs : le correctif
n'est pas une régression, et ce banc-là ne le valide pas non plus. La portée
des deux écarts est le **jeu** — la famille du contact, la souris, les
superviseurs de scène — pas la séquence d'ouverture. C'est cohérent avec le
fait que le portage joue son introduction sans rien montrer de ces fautes.

## 4. Un doute levé — `RecordSize` — **confirmé**

Le commentaire de `Machine.cs:36` affirme deux tailles à la fois : `0x26` pour
un nœud d'affichage, `0x34` pour un contexte d'exécution. Les deux sont dans le
binaire, et il n'y a pas de contradiction — les champs cités (`bp-0x24`,
`bp-0x14`, `bp-0x0A`) tiennent tous sous `0x34` :

```
IMG:07894   add si, 0x26        ; pas d'un noeud d'affichage
IMG:0827E   add ax, 0x34        ; en-tete de contexte sous bp
```

---

## 5. Les correctifs

### 5.1 Modéliser `ss:[0C56]` — six sites, une variable

Le fond de l'affaire : le portage a fondu **deux variables de l'original en une
seule**. `es:[bp-0xA]` est le pointeur de pile du corps en cours ; `ss:[0C56]`
est le pointeur de pile que le gestionnaire rendra à la tâche. Les opcodes
`05`–`07` et `11` travaillent sur le premier, les opcodes `30`–`33` — dans le
chemin gestionnaire uniquement — sur le second. `IMG:02814` les **compare**,
ce qui suffit à prouver qu'ils sont distincts.

Ajouter le champ manquant :

```csharp
/// <summary>
/// <c>ss:[0C56]</c> — le pointeur de pile qu'un gestionnaire de tic rendra à
/// sa tâche. Distinct de <see cref="StackPointer"/> (<c>es:[bp-0xA]</c>), qui
/// est celui du corps en cours : `IMG:02814` compare les deux.
/// </summary>
private short _pileGestionnaire;
```

**Un seul champ, sans sauvegarde autour de la réentrance** : `IMG:0837D`, le
cinquième appelant de la boucle, empile `ax`–`bp` mais **pas** `ss:[0C56]`. Le
global est bien partagé au travers d'une réentrance, et le reproduire demande
de ne rien sauver.

| asm | ce que fait l'original | `Machine.cs` aujourd'hui | correctif |
|---|---|---|---|
| `02679` / `026CE` | `C56 := bp-0xA` | copie locale `pile` | `_pileGestionnaire = StackPointer` |
| `02683` / `026D9` | `bp-0xA := C56` | `bp-0xA := pile` | `StackPointer = _pileGestionnaire` |
| `02759`–`02765` | `cstart` gest., 1<sup>re</sup> case : `C56 -= 2`, `bp-0xC := C56` | écrit `StackPointer` | lire et écrire `_pileGestionnaire` |
| `0277A`–`0277E` | `cstart` gest., case prise : `C56 := bp-0xC` | **rien** | ajouter `_pileGestionnaire = caseRetour` |
| `027D0`–`027E0` | `cleave` gest. : `C56 := bp-0xC + 2` | `StackPointer = caseRetour + 2` | `_pileGestionnaire = caseRetour + 2` |
| `027E6`–`02801` | `cleave` fil principal : `bp-0xA := bp-0xC + 2` | idem | **rien à changer** |

Le dernier chemin est déjà juste, et il faut le dire : la faute n'est pas dans
`cleave`, elle est dans le fait d'écrire `bp-0xA` **aussi** dans le chemin
gestionnaire.

**Contrôle** : un `cstart` exécuté depuis un gestionnaire doit laisser
`es:[bp-0xA]` décrémenté de 2 à la sortie du gestionnaire. Aujourd'hui il le
laisse inchangé.

**Le différentiel peut se mettre à diverger après ce correctif, et ce ne sera
pas une régression.** `ss:[0C56]` est un global du portage PC ; le témoin est
écrit d'après le 68000 et n'a aucune raison de le porter. Si l'écart apparaît,
c'est le cas « le C a tort » d'`AUDIT-C.md`. **L'arbitre est le binaire, pas la
trace de référence** — ne pas défaire le correctif pour ramener le compteur à
zéro.

### 5.2 `case 0x11` — reconnaître la fin d'un corps

`IMG:02808` : hors du fil principal, si le pointeur de pile est revenu au
niveau d'entrée du gestionnaire, `cret` ne dépile pas, il **termine le corps**.

```csharp
case 0x11:
{
    // IMG:02814 : dans un gestionnaire, un `ret` sur pile vide n'est pas un
    // retour — c'est la fin du corps (jmp 0x2D94).
    if (!InMainThread && StackPointer >= _pileGestionnaire)
    {
        text = "op_11 fin du corps du gestionnaire";
        throw new FinDeCorps(p);
    }

    var next = PopPc();
    text = $"retour {next:X5}";
    return next;
}
```

**Ne pas réutiliser `TickYield` ici.** Les deux sorties sont le même
`add sp, 2 / ret` dans l'original, mais le portage a greffé sur `TickYield` un
sens que l'original n'a pas : `_tickYield` remonte en `again`, et `Program.cs:376`
arrête la boucle `--boot` quand aucune tâche n'a cédé. Un gestionnaire qui se
termine normalement à chaque tic rendrait `again` toujours vrai et masquerait
tous les arrêts. D'où une exception distincte, attrapée dans `Run` comme les
autres mais sans toucher `_tickYield` :

```csharp
/// <summary>
/// Levée par <c>op_11</c> hors du fil principal (<c>IMG:0281B</c>) : le corps
/// du gestionnaire est fini. Même sortie que <c>op_42</c> dans l'original —
/// mais ce n'est pas un tic cédé, et <c>again</c> ne doit pas s'en émouvoir.
/// </summary>
public sealed class FinDeCorps(int position) : Exception
{
    public int Position { get; } = position;
}
```

**Contrôle** : un corps de gestionnaire terminé par `cret` doit rendre la main
sans dépiler. Aujourd'hui il dépile un mot qui n'est pas à lui et repart à une
adresse arbitraire — en pratique interceptée par le garde `Memory.IsWritten`
de `Run`, donc **visible comme un arrêt de trace**, pas comme une corruption.
S'il y a des arrêts inexpliqués dans les traces, c'est le premier suspect.

### 5.3 Le commentaire de `RunHandler` — à réécrire

« son pointeur de pile est rendu tel qu'il était (`IMG:2675`/`2683`) » : ces
deux instructions ne restaurent pas, elles font **transiter** par un global que
`30`–`33` modifient. Le commentaire a probablement précédé le code et l'a
guidé ; le laisser en l'état referait la faute.

### 5.4 Outillage — amener la grappe des chaînes au flot

`IMG:06DD0`–`07108` est la seule zone où le portage s'appuie sur de la lecture
linéaire (§1.1). Une graine dans `trous.py` depuis la table des modes ferait
passer 17 citations de `?` à `+`, et permettrait de relire les opcodes `7C`,
`84` et `96` sur du flot.

### 5.5 Documentation — ne plus citer « 232 opcodes portés » seul

Le chiffre mesure une région à 95 % et laisse dans l'ombre celles à 29 % et
22 %. À accompagner de la carte du §2.

---

*Établi contre `out/START.asm` (34 408 lignes) et `out/map.json`. Les comptes
se recalculent : `re/croise_citations.py` (§1), `re/citations_orphelines.py` et
`re/carte_regions.py` (§2).*
