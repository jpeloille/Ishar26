# Audit du portage C# contre le témoin C

**Objet** — comparer `Ishar/Vm/*.cs` (et ce qu'`Io/` fournit à la VM) au second
interprète, `~/Builds/alis-temoin/src/`, opcode par opcode et sous-système par
sous-système.

**Ce que le témoin est, et ce qu'il n'est pas.** C'est un moteur ALIS
**multi-plateformes et multi-versions** : `alis.platform.version >= 30` branche
partout, `render3d_68k.c` et `render3d_dos.c` coexistent, et sa table d'opcodes
va jusqu'à `FF` alors que le portage PC d'Ishar 1 s'arrête à `E6` (§AF). Il n'est
donc **pas un oracle**. Toute divergence relevée ici est une *piste*, pas une
faute, tant qu'elle n'a pas été tranchée contre `out/START.unpacked.bin`.

Trois verdicts, et les trois sont écrits :

| verdict | ce que ça veut dire |
|---|---|
| **écart** | arbitré contre le binaire : le C# est fautif |
| **le C a tort** | le C# est juste, le témoin porte autre chose (autre version, autre plateforme, ou une faute) |
| **pas d'arbitre** | le témoin est creux, le différentiel muet, le binaire non lu — l'incertitude est réelle et nommée |

Les deux derniers comptent autant que le premier : sans eux, un lecteur futur
« corrigerait » du code juste pour le faire ressembler au C.

**État de l'arbre au moment de l'audit** — `dotnet build` : 0 avertissement.
`--verify-io` : 98 conformes, 0 en écart, sur 98. `--vm-info` : conforme.
`couverture.py` : 232 portés, 0 au repli, 24 inutilisés.

---

## 1. L'alignement des tables, vérifié avant toute comparaison

Comparer `case 0x..` du C# à `DECL_OPCODE(0x.., ...)` du C n'a de sens que si
les deux numérotations sont la même. Contrôlée sur trois repères indépendants
avant de lire un seul gestionnaire :

| repère | C# | C | verdict |
|---|---|---|---|
| bloc de saut `05`–`11` | `05` appel 8 bits … `11` retour | `cjsr8` … `cret` | identique |
| table de branchement triée `2E` | `IMG:5738`, 4 o par entrée | `cswitch1` | identique |
| appel à une case `30`–`33` | `cstart` / `cleave` nommés dans les commentaires | `cstart8/16/24`, `cleave` | identique |

**La numérotation est la même de `00` à `E6`.** Au-delà, elle ne l'est pas et ne
peut pas l'être : `0x24 + 2 × 0xE7 = 0x1F2`, les tables d'opcodes et de modes se
recouvrent, et l'entrée d'un opcode `k ≥ 0xE7` **est** celle du mode `2 × (k − 0xE7)`
(§AF). Le nom que le témoin y porte (`csczoom`, `ctexmap`, …) désigne un autre
opcode d'une autre version. **Ces 25 entrées sont hors comparaison par
construction**, et l'audit ne les traite pas.

Contrôle mécanique, en plus des trois repères : les 231 adresses de
gestionnaire d'`OpcodeTable.cs` ont été relues dans la table de dispatch du
binaire (`IMG:0x0024 + 2 × op`). **Zéro désaccord sur 231.**

## 2. Le recensement croisé — où l'audit a un arbitre

`re/audit_c.py` joint les deux tables et range chaque opcode selon ce que
chaque côté en a. Seules les lignes où **les deux** portent du code se
comparent ; le reste se trie tout seul.

| | compte |
|---|---|
| arbitrable — C# porté **et** C implémenté | **189** |
| C# porté, **C creux** (`MISSING` / `[N/I]`) — aucun arbitre | 17 |
| C# porté, C absent | 1 (`47 cscreen`) |
| C# `ret nu`, C implémenté | 7 |
| C# `ret nu`, C creux ou absent | 17 |
| hors table PC (`≥ E7`) | 25 |

Les 17 sans arbitre, nommément — sur ceux-là le différentiel ne dit **rien**, et
il se désynchronise dès qu'ils sont franchis, parce qu'un creux ne consomme pas
ses opérandes :

```
3B cswitching  54 ctstset  6F cinitab   72 cfcreat  73 cfdel    76 cfwritei
7E cpset       7F cpmove   81 cpicture  93 cfindmat A3 cwtstmov A4 cwftstmov
CB cnearcla    CC cviewcla D9 cautomode DB ccancel  E3 cdefmap
```

### 2.1 Les sept que le C implémente et que nous appelons `ret nu` — **le C a tort**

`01 cesc1`, `36 cclock`, `B2 casleepfar`, `B3 casleepon`, `B4 casleepoff`,
`B5 crunfilm`, `C8 cscmap`. Le témoin en a du code — `casleepfar` fait 32 lignes.

Tranché contre le binaire, en lisant l'octet **à l'adresse où la table de
dispatch envoie** :

```
00 -> 26F9  c3      01 -> 26FA  c3      22 -> 2969  c3      23 -> 296A  c3
36 -> 26F9  c3      B2 -> 26F9  c3      B3 -> 26F9  c3      B4 -> 26F9  c3
B5 -> 26F9  c3      C8 -> 31EB  c3
```

`c3` est `ret`. **Le portage PC d'Ishar 1 n'implémente réellement pas ces
opcodes** — ni `cmul` (`22`) ni `cdiv` (`23`), dont l'arithmétique passe par les
modes d'opérande `5E` et `5C`. Le C les porte pour d'autres cibles. Le C# est
juste. **Ne pas « corriger ».**

### 2.2 Un décompte à rectifier : `3B` n'est pas porté, il est nul

`OpcodeTable.cs` classe `3B` en `Simple` avec un gabarit vide, et `Advance` lui
donne un `case` qui ne fait rien — commenté `// ret nu`, donc la lecture est
juste. Mais son gestionnaire `IMG:2E93` **est** un `c3` nu, exactement comme les
24 entrées classées `Unused`.

Le comportement est bon ; c'est le **compteur** qui ment. `couverture.py`
annonce « 232 portés, 24 inutilisés » là où le binaire dit 231 et 25. Un
opcode qui ne fait rien est compté comme un opcode qu'on a écrit.

> **Correctif** — passer `3B` en `OpcodeKind.Unused` dans `OpcodeTable.cs`, et
> retirer son `case`. Le relevé devient « 231 portés, 25 inutilisés », qui est
> ce que le binaire porte.

*Verdict : écart de comptabilité, pas d'exécution.*

### 2.3 Le contrôle mécanique des gabarits — la liste, close

C'est la propriété **critique** : `couverture.py` le dit en toutes lettres —
« *s'y tromper désynchronise tout ce qui suit, sans que rien ne plante* ». Un
compte de destinations faux est cosmétique ; **un compte d'opérandes faux est
une désynchronisation silencieuse.**

`audit_c.py` compte de chaque côté — un opérande par `readexec_opername*()` chez
le témoin, un `o` dans le gabarit chez nous ; un octet direct par
`script_read8/16/32()` contre `d<N>` ; une destination par `cstore_continue()`
contre `dest`. **31 lignes sur 189 divergent.** Elles sont toutes tranchées
ci-dessous, contre le binaire, avec `re/compte_ops.py` — un parcours borné du
gestionnaire qui compte les appels au décodeur (`69A6`/`699E`/`69B5`/`69B8`),
les `lodsb`/`lodsw`/`inc si`/`add si, imm`, et les entrées de la table des
destinations.

| op | binaire (o / octets / dest) | C# | témoin | verdict |
|---|---|---|---|---|
| `1E cstore` | 1 / 3 / 0 | `Evaluate` + `ReadDestination` | 1/0/1 | faux positif — la destination est comptée en octets par le parcours |
| `2E cswitch1` | 1 / 1..2 / 0 | codé à la main (table triée) | 1/3/0 | faux positif — table de longueur variable |
| `3C cwlive` | 1 / 2 / 1 | `o,d2,dest` | 0/0/0 | faux positif — `get_vector()` chez le C ; **C# = binaire** |
| `53 ctstmov` | 4 / 0 / — | `o,o,o,o,dest` | 4/0/0 | faux positif — `dest` via `clipmov` |
| `55 cftstmov` | 5 / 0 / — | `o,o,o,o,o,dest` | 5/0/0 | idem |
| `56 cftstset` | 5 / 0 / — | `o,o,o,o,o,dest` | 5/0/0 | idem |
| `57 csuccent` | 0 / 0 / 1 | `ReadDestination` seul | 0/0/1 | faux positif — étiquette, pas compte |
| `59 cnearent` | 2 / 0 / 1 | `o,o,dest` | 2/0/0 | faux positif |
| `5A cneartyp` | 1 / 2 / 0..1 | `o,d2,dest` | **2**/1/0 | **le C a tort** — branche non-PC |
| `5B cnearmat` | 2 / 0 / 0..1 | `o,o,dest` | 2/0/0 | faux positif |
| `5C cviewent` | 3 / 0 / 1 | `o,o,o,dest` | 3/0/0 | faux positif |
| `5D cviewtyp` | 2 / 2 / 0..1 | `o,o,d2,dest` | **3**/1/0 | **le C a tort** — branche non-PC |
| `5E cviewmat` | 3 / 0 / 0..1 | `o,o,o,dest` | 3/0/0 | faux positif |
| `60 crstent` | 0 / 0 / 1 | `dest` | 0/0/0 | faux positif |
| `61 csend` | 2 / 1 / 0 **+ boucle** | `d1,o` puis `n+1` opérandes | 3/1/0 + boucle | faux positif — compte variable des deux côtés |
| `70 cfopen` | 0..2 / 0 / 0 | deux chemins (`0xFF` ou chaîne) | 2/1/0 | faux positif — deux chemins des deux côtés |
| `86 cmouse` | 0 / 0 / **3** | trois destinations | 0/0/3 | **identique** |
| `8E cvtstmov` | 1 / 0 / — | `o,dest` | 1/0/0 | faux positif |
| `8F cvftstmov` | 2 / 0 / — | `o,o,dest` | 2/0/0 | faux positif |
| `94 cfindtyp` | 0 / 2 / 0..1 | `d2,dest` | **1**/1/0 | **le C a tort** — branche non-PC |
| `95 cmusic` | **6** / 0 / 0 | 6 `Evaluate` | 0/0/0 | faux positif — `music()` ; **C# = binaire** |
| `9C clistent` | 0 / 0 / 0..1 | `dest` | 0/0/0 | faux positif |
| `9D csound` | **5** / 0 / 0 | 5 `Evaluate` | 0/0/0 | faux positif — `sound()` ; **C# = binaire** |
| `9E cmsound` | **5** / 0 / 0 | 5 `Evaluate` | 0/0/0 | idem |
| `A2 cwmov` | 1 / 0 / 0 | `VecteurForme` | 0/0/0 | faux positif — helper |
| `A5 ctstform` | 2 / 0 / — | `o,o,dest` | 2/0/0 | faux positif |
| `AC cmmusic` | **6** / 0 / 0 | 6 `Evaluate` | 0/0/0 | faux positif — helper |
| `CA cfindcla` | 1 / 0 / 0..1 | `o,dest` | 1/0/0 | faux positif |
| `D6 chsprite` | **4** / 0 / 0 | 4 `Evaluate` | **7**/0/0 | **le C a tort** — branche `chsprite == 9` |
| `E4 csetmap` | **6** / 2..4 / 0 | `d2` + 6 `Evaluate` | **12**/2/0 | **le C a tort** |
| `E5 cputmap` | **4** / 2..4 / 0 | `d2` + 4 `Evaluate` | **8**/2/0 | **le C a tort** |

**Aucun écart.** Sur les 31 divergences, six sont des branches non-PC du témoin
et vingt-cinq sont des artefacts de comptage — un `cstore_continue()` atteint
par une routine intermédiaire (`clipent`, `clipmov`, `crstent`), un compte
variable, ou une étiquette `d1` qui désigne l'octet de destination.

Deux réserves honnêtes. D'abord, **dix de ces trente-et-un sont franchis en
partie jouée** — `1E`, `2E`, `57`, `61`, `70`, `86`, `94`, `95`, `9C`, `9D` — et
le différentiel y prouve la longueur ; les vingt-et-un autres ne tiennent que de
la lecture du binaire, `D6`, `E4` et `E5` compris. Ensuite, `compte_ops.py`
**borne** son exploration (profondeur 24, 4 000 blocs) et le signale ;
sur les sept gestionnaires bornés le compte d'opérandes du chemin principal est
sûr, la borne haute des octets ne l'est pas — c'est ainsi que `9D` se lit
« 0..16 octets » alors que le différentiel prouve qu'il n'en prend aucun.

---

## 3. Le décodeur d'opérandes — `EvalMode` contre `opernames.c`

La table des modes s'aligne aussi : `0x00`–`0xA8` par pas de deux des deux
côtés, 85 entrées, et les deux tables nulles `3C`/`3E` sont nulles chez le
témoin (`pnul`). Les repères arithmétiques concordent un à un, en tenant compte
de ce que `cx` du C# est `varD6` du C et `dx` est `varD7` :

| mode | C | C# | |
|---|---|---|---|
| `4E`/`50`/`52`/`54` | `varD6 ≤ varD7`, … | `Cx <= Dx`, … | identique |
| `58 osub` | `varD6 -= varD7` | `Cx - Dx` | identique |
| `5A`/`5C` | `varD6 %= varD7`, `/=` | `Cx % Dx`, `Cx / Dx` | identique |
| `48 oeqv` | `~(D7 ^ D6)` | `~(Dx ^ Cx)` | identique |
| `64 ornd` | `graine × 0x7AB7 − 0x77F`, mot haut du produit | `× 0x7AB7 + 0xF881`, `>> 16` | identique (`−0x77F ≡ +0xF881` sur 16 bits) |
| `70 oprnd` | `(u16)(g << 10 \| g >> 6)` puis le même pas | `ror 6`, même pas | identique |
| `72 oscan` | limite `-0x35`, `& 0x7f` sur `+0x24` | `>= -0x34`, `& 0x7F` | identique |
| `36 opile` / `40 opushacc` | `D7 = D6 ; D6 = *acc++` / `*--acc = D7` | idem | identique |

Rien à redire sur cette part. Ce qui suit est ailleurs.

### 3.1 `Math.Abs(short.MinValue)` **lève** — le processeur, lui, enroule

*Fichier* `Vm/Machine.cs:6888` — *binaire* `IMG:6D74` — **écart**

```
IMG:06D74  85 d2       test dx, dx
IMG:06D76  79 02       jns  0x6d7a
IMG:06D78  f7 da       neg  dx
IMG:06D7A  c3          ret
```

`neg dx` sur `-32768` rend `-32768` : le débordement est signalé dans `OF` et
personne ne le lit. Le portage écrit :

```csharp
case 0x62: return Dx = Math.Abs(Dx);
```

`Math.Abs(short)` **lève `OverflowException`** pour `short.MinValue`. Sur cette
valeur, l'original continue et nous nous arrêtons — c'est un plantage là où le
jeu a un comportement défini. Le voisin `case 0x60` (`-Dx` via `(short)`) est,
lui, correct : il enroule.

> **Correctif** — `case 0x62: return Dx = Dx < 0 ? (short)-Dx : Dx;`

C'est la **seule** occurrence : `Math.Abs` sur un entier n'apparaît nulle part
ailleurs dans `Vm/` (les deux autres portent sur `int` et sur `Io/Png.cs`).

### 3.2 La pile d'expression n'est pas remise à zéro entre deux opérandes

*Fichier* `Vm/Machine.cs:6489` — *binaire* `IMG:69A6` — **écart**

Le décodeur commence par ça, et c'est la première instruction :

```
IMG:069A6  bb 7c 27    mov bx, 0x277c      ; <- la pile, remise a sa base
IMG:069A9  8b ca       mov cx, dx
IMG:069AB  2b c0       sub ax, ax
IMG:069AD  ac          lodsb
IMG:069B0  2e ff a5 f2 01  jmp cs:[di+0x1f2]
```

`bx` est **une seule pile**, descendante, base `0x277C`, partagée par les mots
*et* par les chaînes :

| routine | ce que ça fait |
|---|---|
| `IMG:7140` (mode `40`) | `sub bx,2 ; ss:[bx] = dx` — empile un mot |
| `IMG:7147` (mode `36`) | `cx = ss:[bx] ; bx += 2` — dépile un mot |
| `IMG:6DE2` (mode `70`) | `ax = ss:[bx] ; bx += 2` |
| `IMG:6E5C` (mode `80`) | `si += ss:[bx] ; bx += 2` |
| `IMG:702D` | recopie l'accumulateur A vers `[bx]` à reculons — **empile une chaîne** |
| `IMG:704C` | recopie `[bx]` vers l'accumulateur A — **dépile une chaîne** |

Les 233 sites qui appellent `69A6` la remettent donc à sa base à **chaque
opérande de premier niveau** ; les entrées `69A9`/`69AB`/`69B8`, utilisées à
l'intérieur d'un arbre, ne la remettent pas (19 + 2 + 10 sites).

Le portage modélise cette pile unique par **deux** piles — `_indexStack` pour
les mots, `_pileChaines` pour les chaînes. La simulation est fidèle tant que les
empilements et dépilements sont bien appariés, et `Evaluate` remet bien
`_indexStack` à zéro :

```csharp
private short Evaluate(ref int p)
{
    _indexStack.Clear();          // <- IMG:69A6, pour les mots
    Dx = EvalNode(ref p, 0);
    return Dx;
}
```

**`_pileChaines` n'est jamais vidée.** Le seul `Clear` du fichier porte sur
`_indexStack`. Tout empilement non dépilé s'y accumule pour la durée de la
partie, là où le binaire le jette au prochain opérande. Deux conséquences, et
la seconde est la vraie :

1. la pile croît sans borne — c'est exactement la panne du §AL, une liste que
   rien ne vide, à ceci près qu'elle ne grandit qu'au rythme des chaînes ;
2. **un dépilement ultérieur rend la mauvaise chaîne.** Les modes `7E`
   (`right$`), `80` (`mid$`) et `98` dépilent : après un déséquilibre, ils
   prennent la chaîne d'un opérande antérieur au lieu de la leur.

> **Correctif** — `_pileChaines.Clear();` à côté de `_indexStack.Clear()`.

### 3.3 Le mode `7C` (`left$`) ne dépile pas la chaîne qu'il tronque

*Fichier* `Vm/Machine.cs:6770` — *binaire* `IMG:6DFE` — **écart**

```
IMG:06DFE  57                push di
IMG:06DFF  e8 4a 02          call 0x704c        ; <- DEPILE la chaine dans l'accumulateur A
IMG:06E02  36 8b 3e 58 0c    mov  di, ss:[0xc58]
IMG:06E07  81 e2 ff 00       and  dx, 0xff
IMG:06E0B  8b da             mov  bx, dx
IMG:06E0D  36 c6 01 00       mov  byte ptr ss:[bx+di], 0
IMG:06E11  5f                pop  di
IMG:06E12  c3                ret
```

C'est la même chorégraphie que ses deux voisins, `7E` (`IMG:6E17 call 0x704c`)
et `80` (`IMG:6E62 call 0x704c`) : le script empile la chaîne (mode `96`),
évalue la longueur, puis le mode la **dépile** et la tronque. Le témoin la fait
aussi — `oleft` commence par `pop_sd7()`.

Le portage tronque `LastString` sur place, sans dépiler :

```csharp
case 0x7C:
{
    var n = Dx & 0xFF;
    if (n < LastString.Length)
        LastString = LastString[..n];
    return Dx;
}
```

Deux effets. **L'entrée empilée reste** — c'est le déséquilibre du §3.2, et
`left$` en est la source la plus probable. Et si l'évaluation de la longueur a
touché à l'accumulateur — n'importe quelle sous-expression qui pose une chaîne —
c'est **la mauvaise chaîne** qui est tronquée : l'original reprend la sienne à
la pile, nous gardons celle qui traîne.

> **Correctif**
> ```csharp
> case 0x7C:
> {
>     LastString = _pileChaines.Count > 0 ? _pileChaines.Pop() : "";   // IMG:704C
>     var n = Dx & 0xFF;
>     if (n < LastString.Length)
>         LastString = LastString[..n];
>     return Dx;
> }
> ```

*Note* — le binaire écrase ensuite `bx` (`mov bx, dx`) : après un `left$`, sa
pile d'expression pointe sur `ss:[dx & 0xff]`. C'est un défaut de l'original,
sans portée au-delà de l'opérande courant puisque `69A6` la remet à sa base. Le
portage ne le reproduit pas, et il n'y a pas lieu de le reproduire.

### 3.4 Le mode `88` (concaténation) n'échange pas les accumulateurs

*Fichier* `Vm/Machine.cs:6634` — *binaire* `IMG:7108`/`IMG:712E` — **écart, portée étroite**

`IMG:7108` entre par `call 0x69B8`, l'entrée qui **échange** les deux
accumulateurs avant de décoder — la même que les six comparaisons de chaînes,
que le portage traite bien. Puis, après avoir recopié A à la fin de B, il
échange **une seconde fois** (`IMG:712E`–`7137`).

Résultat net : A porte `gauche + droite` — ce que le portage produit — mais
**B porte la droite**, et le portage laisse B inchangé.

Ça ne se voit que si quelque chose lit B sans l'avoir posé d'abord. Les six
comparaisons échangent puis décodent, donc elles écrasent A et sont à l'abri.
Le mode `98` ne l'est pas : il échange puis dépile dans B, et son A vient donc
de l'ancien B. Après une concaténation, l'original y trouve la droite et nous y
trouvons ce qui traînait.

> **Correctif** — modéliser les *deux* échanges, sans quoi une sous-expression
> qui lit B pendant le décodage de la droite verrait encore le mauvais tampon :
>
> ```csharp
> case 0x88:
> {
>     (LastString, _chaineB) = (_chaineB, LastString);   // IMG:69B8 — premier echange
>     Dx = EvalNode(ref p, depth + 1);                   // la droite arrive dans A
>     var droite = LastString;
>     LastString = _chaineB + droite;                    // B portait la gauche
>     _chaineB = droite;                                 // IMG:712E — second echange
>     return Dx;
> }
> ```

### 3.5 Le mode `76` (`ofree`) : deux requêtes sur cinq rendent zéro

*Fichier* `Vm/Machine.cs:6812` — *binaire* `IMG:1451` — **effet manquant**

Le répartiteur d'`IMG:1451` traite cinq requêtes numériques et huit lettres :

| `dx` | binaire | ce que c'est | portage |
|---|---|---|---|
| `0` | `IMG:14BD` — `ss:[0B94/0B96] … − ss:[0BCA] − ss:[0BC8]>>…` | place du **premier** tas | approximé, mémoire libre globale |
| `1` | `IMG:14F6` — `ss:[0BE0/0BE2] … − ss:[0BD6] − ss:[0BD8]>>…` | place du **second** tas | **même valeur que `0`** |
| `2` | `IMG:152F` — `ss:[0BCC] − ss:[0BCE]` | tâches libres (`maxprog − nbprog`) | **rend 0** |
| `3` | `IMG:153A` — `ss:[0BDA] − ss:[0BDC]` | entités libres (`maxent − nbent`) | **rend 0** |
| `4` | `IMG:1545` | enregistrements d'affichage libres | porté, exact |
| lettre | `IMG:1565…` | place du lecteur | porté |

Le témoin les distingue toutes les quatre (`maxprog − nbprog`, `maxent − nbent`).
Les deux tas confondus est une approximation assumée ; **`2` et `3` à zéro ne
l'est pas** : un script qui demande « reste-t-il de la place pour une entité ? »
lit « aucune » et renonce. Le portage le note dans la trace, donc un passage
suffirait à savoir si le jeu s'en sert — mais tant que la mesure n'est pas
faite, c'est un effet manquant, pas un effet absent.

*Verdict : effet manquant, portée non mesurée.*

### 3.6 `oval` (mode `9A`) : une exception là où le binaire s'arrête, et deux libéralités

*Fichier* `Vm/Machine.cs:6713` — *binaire* `IMG:6E9E` — **écart**

```csharp
var digit = hex ? Convert.ToInt32(ch.ToString(), 16) : ch - '0';
if (digit < 0 || digit >= (hex ? 16 : 10))
    break;
```

`Convert.ToInt32(string, 16)` **lève `FormatException`** sur un caractère qui
n'est pas hexadécimal : le garde de la ligne suivante n'est jamais atteint.
`val("$12z")` arrête l'original et plante le portage.

L'original s'arrête, toujours, sans faute :

```
IMG:06ECC  80 fa 30    cmp dl, 0x30
IMG:06ECF  72 4d       jb  0x6f1e        ; < '0' -> fini
IMG:06ED1  80 fa 39    cmp dl, 0x39
IMG:06ED4  77 48       ja  0x6f1e        ; > '9' -> fini
```

> **Correctif** — remplacer la conversion par une table locale :
> `var digit = ch is >= '0' and <= '9' ? ch - '0' : hex && (ch | 0x20) is >= 'a' and <= 'f' ? (ch | 0x20) - 'a' + 10 : -1;`

Deux libéralités s'y ajoutent, moindres mais réelles :

* **`LastString.Trim()`** — l'original ne coupe rien : `val(" 12")` vaut **0**
  chez lui (`' '` = `0x20 < 0x30`, arrêt immédiat) et 12 chez nous.
* **le préfixe `$` ne dépend pas de la chaîne dans le binaire.**
  `IMG:06EBE` teste `ss:[di]`, pas `ss:[si]` — et `di` porte le numéro de mode,
  `0x9A`. Le second `mov dl, byte ptr ss:[di]` d'`IMG:06EE8` fait de même, tout
  en incrémentant `si`.

  Où tombe `ss:[0x9A]` ? **Dans la pile machine.** `IMG:025EA : mov sp, 0x800`,
  juste après `mov ss, 0x0C0B` : la pile part de `ss:0x800` et **descend**, donc
  `ss:[0x000..0x800]` est de la pile, et `0x9A` est à 1 894 octets de
  profondeur. Aucune écriture nommée n'y va — la recherche des cinq encodages
  de `mov` vers `ss:[0x009A]` (immédiat, `al`, registre en `disp16`) ne rend
  **rien** — et l'octet vaut `00` dans l'image.

  Donc : la branche hexadécimale n'est pas commandée par la chaîne mais par ce
  qu'une excursion profonde de la pile a laissé là. En pratique elle ne se prend
  pas — il faudrait qu'un `0x24` traîne à cette profondeur — mais **ce n'est pas
  du code mort, c'est du code non déterministe**, et la nuance interdit de
  « reproduire fidèlement » quoi que ce soit ici.

  Concrètement : `val("$1F")` vaut 0 chez l'original (le `$` n'est pas un
  chiffre, arrêt immédiat) et 31 chez nous. Le témoin, lui, lit bien `*string` :
  il a *corrigé* le défaut. Pour la cible PC, c'est nous qui divergeons — mais
  s'aligner voudrait dire porter un aléa, ce qui n'a pas de sens. **À laisser
  tel quel, en le sachant.**

*La correction du plantage est nécessaire ; reproduire les deux libéralités est
un choix, à faire en connaissance de cause.*

### 3.7 `IMG:69B5` : deux opcodes décodent en échangeant, et l'un tourne tout le temps

*Fichier* `Vm/Machine.cs:3873` et `4941` — *binaire* `IMG:2A64`, `IMG:2A7E` — **écart**

Le décodeur a **trois** portes, pas deux, et la troisième a exactement deux
appelants :

```
IMG:02A5E  36 c6 06 ac 0b 01    mov byte ptr ss:[0xbac], 1   ; op_B7 cspicprint
IMG:02A64  e8 4e 3f             call 0x69b5
...
IMG:02A78  36 c6 06 ac 0b 02    mov byte ptr ss:[0xbac], 2   ; op_B9 csputprint
IMG:02A7E  e8 34 3f             call 0x69b5
```

`IMG:69B5` remet la pile à sa base **et** échange les deux accumulateurs de
chaîne avant de décoder. Les deux appelants sont des **gestionnaires d'opcode**,
pas des gestionnaires de mode — le correctif du §3.2, placé dans `Evaluate`,
couvre donc bien la remise à zéro de la pile. Ce qu'il ne couvre pas, c'est
l'échange.

Le portage décode les deux par `Evaluate` nu. Pour la valeur imprimée c'est
sans effet — l'opérande décodé atterrit dans l'accumulateur A des deux côtés —
mais **`_chaineB` reste ce qu'il était**, là où l'original y laisse la chaîne
qui occupait A avant l'impression.

Le commentaire du `case 0x24 or 0x26 or 0xB6 or 0xB7 or 0xB8` relève déjà
`IMG:69B5`, mais il conclut « *Nous n'en avons qu'un (`LastString`)* » et
« *Aucun script franchi ne l'emploie* ». Les deux phrases sont **périmées** :

* le second accumulateur existe désormais — `_chaineB`, ajouté pour les
  comparaisons de chaînes du §3.4 ;
* `op_B9` est franchi **en partie jouée** — il est dans les 77 opcodes de
  `jeu.txt`, et c'est le moteur de texte du jeu. `op_B7`, lui, ne l'est pas.

L'effet observable reste subordonné à une lecture de B non précédée d'une pose —
le mode `98`, non franchi sous ce banc. Mais l'**état** diverge à chaque
impression de texte, c'est-à-dire constamment.

> **Correctif** — pour `0xB7` et `0xB9`, échanger avant de décoder :
> ```csharp
> (LastString, _chaineB) = (_chaineB, LastString);   // IMG:69B5
> var v = Evaluate(ref p);
> ```
> et corriger les deux phrases périmées du commentaire.

---

## 4. `op_69` (`cdefcolor`) écrit dans le mauvais tampon de palette

*Fichier* `Vm/Machine.cs:3117` — *binaire* `IMG:5B6C` — **écart**

C'est le défaut le plus net de l'audit. Le gestionnaire d'origine :

```
IMG:05B6C  e8 37 0e             call 0x69a6           ; rang    -> dx
IMG:05B6F  e8 2c 0e             call 0x699e           ; couleur -> cx
IMG:05B72  36 80 3e 97 28 01    cmp byte ptr ss:[0x2897], 1
IMG:05B78  75 10                jne 0x5b8a            ; <- sinon RIEN
IMG:05B7A  8d 3e 43 0e          lea di, [0xe43]       ; <- le tampon ST, en MOTS
IMG:05B7E  03 d2                add dx, dx
IMG:05B80  03 fa                add di, dx
IMG:05B82  86 e9                xchg cl, ch
IMG:05B84  36 89 0d             mov word ptr ss:[di], cx
IMG:05B87  e8 c0 ff             call 0x5b4a           ; -> le pilote reprogramme
IMG:05B8A  c3                   ret
```

`ss:0E43` est le tampon de **seize couleurs au format Atari ST**, un mot par
couleur — celui-là même que `op_BC` recopie depuis `ss:1743` et que
`IMG:5B4A` passe au pilote (`ds:si = ss:0E43`, `lcall 0E97:0014`). La palette
du convertisseur, elle, est ailleurs : `ss:1443`, **768 octets, trois par
indice**, et c'est celle que `ApplyPalette` et le fondu manipulent.

Le portage écrit le mot brut dans **la palette du convertisseur**, au pas de
deux :

```csharp
var a = 2 * rang;
_palette[a]     = (byte)(couleur >> 8);
_palette[a + 1] = (byte)couleur;
PaletteSale = true;
```

Trois fautes en trois lignes : **mauvais tampon** (la palette vivante au lieu du
tampon ST), **mauvais pas** (2 au lieu de 3), et **valeurs non converties** (un
mot ST de 3 bits par composante posé tel quel dans un convertisseur qui attend
0–63). `op_69 rang=0, couleur=0x0777` pose `_palette[0] = 0x07` et
`_palette[1] = 0x77` — soit 119 pour une composante bornée à 63, dans l'indice 0,
et `PaletteSale` fait téléverser le résultat. La condition `ss:[0x2897] == 1`
n'est pas modélisée non plus.

**La conversion juste est déjà dans le fichier** : c'est celle du cas
`nombre == 1` d'`ApplyPalette`, `IMG:5B1A`..`5B45`. Après le `xchg cl, ch`,
l'octet bas vaut `couleur >> 8` et l'octet haut `couleur & 0xFF`, donc :

```csharp
// IMG:5B1A..5B45 — R dans l'octet haut de l'operande, G et B dans le bas
var r = Etendre(((couleur >> 8) & 0xFF) << 3);
var g = Etendre((couleur & 0xF0) >> 1);
var b = Etendre((couleur & 0x0F) << 3);
```

Le témoin dit la même chose sous une autre échelle — `cdefcolor`, branche
non-Amiga : `r = (rawcolor[1] & 7) << 5`, `g = (rawcolor[0] >> 4) << 5`,
`b = (rawcolor[0] & 7) << 5`, rangés dans `image.mpalet` — **son propre tableau
de palette, au pas de quatre**, suivi de `setmpalet()`. Les deux témoins
concordent : `cdefcolor` définit une couleur dans un tampon dédié, il ne poke
pas le convertisseur.

**Ce qui reste ouvert** — *quels* indices du convertisseur le pilote programme
depuis `ss:0E43`. Le `lcall 0E97:0014` part dans un pilote chargé à part, hors
de `START.EXE` : la réponse n'est pas dans l'image, et l'affirmer serait deviner.
Seize registres, vraisemblablement `0`–`15` ; à confirmer en lisant le pilote.
Le reste — ne plus écrire dans `_palette` au pas de deux — ne dépend pas de
cette réponse.

### Ce que la mesure dit de sa portée

`op_69` n'est **jamais franchi** dans la trace d'une partie jouée
(`~/Builds/ishar-traces/jeu.txt`, 501 Mo, 77 opcodes distincts) ni dans
l'introduction. C'est un défaut **latent** : réel dans le binaire, sans effet
observé à ce jour. Il est rangé ici avec les autres parce qu'un audit qui tait
ce qui ne s'est pas encore déclenché ne sert à rien — mais la priorité de
correction est celle-là, pas celle d'un défaut vivant.

---

## 5. Les surfaces que le différentiel ne peut pas voir

Le différentiel compare **l'identité et la longueur des instructions** — 7 641 011
pas, zéro écart. Il ne compare ni un pixel, ni une couleur, ni un octet écrit
sur disque, ni l'ordre de la chaîne d'affichage, ni la disposition du
répartiteur. Tout ce qui suit est hors de sa portée, et c'est là que l'audit a
cherché.

| surface | C# | témoin | verdict | profondeur |
|---|---|---|---|---|
| tri d'affichage | `InsererTrie` | `rangesprite` (`image.c:1400`) | **identique**, clé par clé | ligne à ligne |
| décrochage | `DecrocherDeLElement` | `delprec` (`image.c:882`) | **le C a tort** | ligne à ligne |
| ordonnanceur | `RunTick` / `RunTask` / `RunHandler` | `alis_main_V2` (`alis.c:1119`) | **identique** | ligne à ligne |
| clavier | `Vm/Clavier.cs` | `sys/sys.c` (`io_inkey`, `io_getkey`, `io_shiftkey`) | **non audité** | aucune |
| fondu et palette | `LancerFondu` / `PasDeFondu` / `Etendre` | `topalette` / `toblackpal` (`image.c`) | conforme, sauf §4 | ciblée |
| `ctopalet` négatif | `case 0xBE` | `ctopalet` | **le C a tort** | ciblée |
| fichiers | `case 0x74/75/77/78` | `cfreadv` … `cfwriteb` | **identique**, boutisme compris | ciblée |
| codec `.IO` | `Io/IoArchive.cs` | `unpack.c` | **épinglé ailleurs** — 98/98 octet à octet | non relu |
| contact et portée | `DansLaPortee` / `Toucher` | `sviewtyp` / `clipent` | arbitré contre le binaire (§AI) | survol |
| son et musique | `Vm/Son.cs`, `Vm/Musique.cs` | `audio/music_v1.c` | **pas d'arbitre** | survol |

### 5.1 Le tri d'affichage est juste, clé par clé

`rangesprite` s'insère devant le premier maillon qui satisfait, en une seule
condition imbriquée :

```c
-1 < linksprite->state && linksprite->newd <= newd1
&& (linksprite->newd < newd1
    || (linksprite->cordspr <= cordspr1
        && (linksprite->cordspr < cordspr1
            || (linksprite->numelem <= numelem1
                && (linksprite->numelem < numelem1 || -1 == sprite1->state)))))
```

`InsererTrie` la déplie en quatre étages — état négatif ignoré, profondeur
`[rec+0x10]` en `short`, ordre `[rec+0x20]` en `sbyte`, priorité `[rec+1]` en
`sbyte`, puis « à trois clés égales, un enregistrement **neuf** (`[rec] == 0xFF`)
passe devant » — et **les quatre étages tombent juste**, largeurs et signes
compris. C'est la règle de `IMG:42AD` que le §AK avait établie ; le témoin la
confirme mot pour mot.

*Une seule différence, délibérée* : le portage borne la marche à 600 maillons et
compte l'anomalie (`ChainesCassees`). Le C ne borne rien. Un garde-fou n'est pas
un écart.

### 5.1 bis Pourquoi `alis_main_V2` et non `V3`

Le témoin a deux ordonnanceurs, `alis_main_V2` et `alis_main_V3`, choisis sur
`alis.platform.version >= 30`. C'est **V2** qui décrit notre cible, et deux
faits indépendants le disent :

* `oscan` (mode `72`) prend sa limite d'anneau à `alis.platform.version >= 30 ?
  -0x3f : -0x35`. Le binaire compare à `-0x34` en `IMG:586E` — c'est-à-dire
  `-0x35 <`, **la branche `< 30`** ;
* les offsets `ALIS_SCR_WCY`/`WCZ` valent `8`/`16` en version ≥ 30 et `2`/`4`
  en deçà. Les trois premiers mots du contexte sont `x`, `y`, `z` au pas de
  deux dans le portage comme dans le binaire (`IMG:3B86`) — encore la branche
  `< 30`.

Toute la comparaison de l'ordonnanceur porte donc sur `V2`. Lire `V3` aurait
donné un désaccord par ligne, et aucun n'aurait été réel.

### 5.1 ter Le clavier n'a pas été audité

`Vm/Clavier.cs` (230 lignes) n'a **pas** été comparé à `sys/sys.c`. Seuls les
quatre modes qui l'interrogent l'ont été, contre `opernames.c` : `6A` (`oinkey`),
`6E` (`ojoy`, rend 0 sans manette), `74` (`oshiftkey`, masque `0x1F`) et `7A`
(`ogetkey`). Le fichier lui-même — file d'attente, traduction des codes de
balayage, gestion des modificateurs — est hors de ce relevé. C'est une lacune
nommée, pas une conformité constatée.

### 5.2 `delprec` : le C se décroche mal

```c
if (elemidx == get_scr_screen_id(scridx)) {
    set_scr_screen_id(scridx, cursprvar->screen_id);   // <- ->link attendu
    return;
}
```

En tête de chaîne, le C range **l'identifiant d'écran** du maillon là où il
devrait ranger son **successeur**. Le portage n'a pas le cas : la tête vit en
`nœud+6`, donc `DecrocherDeLElement` n'a qu'une boucle et une seule écriture,
`IMG:42B2`. **Rien à changer** — noté pour qu'on n'aille pas chercher là un
alignement qui n'existe pas.

### 5.3 `ctopalet` : le témoin ne restaure jamais

```c
u16 palidx = alis.varD7;
if (palidx < 0)              // <- toujours faux : palidx est u16
    restorepal(palidx, duration);
```

Le voisin `cpalette` déclare `s16 palidx` et branche bien. Le portage traite le
cas — `case 0xBE`, `blkIdx is -1 or -2`, les deux emplacements de garde de
`IMG:5BD5`. **Le C# est juste.**

### 5.4 Fichiers : le boutisme est traité des deux côtés

Le témoin porte la note : *« \*.fic files in all platforms are identical, for PC
we have to do byteswaping »*, et retourne les mots dans `cfreadv`, `cfwritev`,
`cfreadb`, `cfwriteb`. Le portage fait la même chose en citant
`IMG:063D9`/`063E6`/`0642D`, et retourne à l'aller **et au retour** pour
`cfwriteb`, de sorte que la mémoire est rendue intacte. Conforme.

Deux nuances sans conséquence relevée : le portage ne retourne que les octets
**effectivement lus** là où le C retourne la longueur demandée (le portage suit
`IMG:0642D`, `cx = ax >> 1`, où `ax` est le compte rendu par DOS) ; et
`cfcreat`/`cfdel`/`cfwritei` sont **creux chez le témoin** — sur ces trois-là il
n'y a pas d'arbitre, seulement le binaire, et le portage le cite.

### 5.5 Son et musique : pas d'arbitre

Le témoin n'a qu'un moteur musical vivant, `music_v1.c`, câblé par
`alis.c:934` (`audio.soundrout = mv1_soundrout`). Sa table de fréquences
s'appelle `mv1_tabfrq_st` et ses routines calculent des périodes Atari ST
(`mv1_calcvolmusic` : `(8 >> vol) << 2`, les quatre voies du YM/Paula).
`Vm/Musique.cs` porte le **traqueur du PC**, échantillonné (§Y).

Les noms de champs concordent — `Musique.cs` annote déjà `mutemp`, `mutempo`,
`muvolgen` d'après le témoin — mais **les corps ne se comparent pas** : ce n'est
pas la même machine sonore. Sur cette surface l'audit n'a **pas d'arbitre**, et
il ne prétend pas en avoir un. Le seul juge possible est le binaire, §X et §Y.

*Profondeur atteinte : survol. Aucune ligne de `Son.cs` ni de `Musique.cs` n'a
été comparée instruction par instruction.*

### 5.6 Le codec `.IO` : épinglé ailleurs, non relu

`unpack.c` n'a pas été relu. Ce n'est pas une lacune : `--verify-io` compare
**octet à octet** les 98 ressources décompressées à la sortie de référence de
`unpack_io.py`, et rend 98/98. Une preuve d'égalité de sortie vaut mieux qu'une
comparaison de source.

---

## 6. Ce que la mesure atteint, et ce qu'elle n'atteint pas

Un audit qui ne dit pas ce qui n'a **jamais tourné** donne une fausse assurance.
Deux recensements, pris pendant cet audit :

**Opcodes.** La trace d'une partie jouée (`~/Builds/ishar-traces/jeu.txt`,
501 Mo) franchit **77 opcodes distincts**. Le portage en écrit 231. **154
opcodes portés ne sont franchis par aucune mesure disponible** : ils sont *lus*
dans le binaire, pas *vérifiés*. Le différentiel, si long soit-il, ne dit rien
d'eux.

**Modes d'opérande.** Recensement pris pendant l'audit
(`ISHAR_MODES`, `--boot`, jusqu'au sommeil de l'écran-titre) :

```
00 02 04 06 08 0a 10 12 14 16 1a 1c 1e 20 24 26 28 2a 36 38 3a 40 42 44
4a 4c 4e 50 52 54 56 58 5a 5c 5e 60 62 64 6a 6e 70 72 74 76 78 82 9c a8
```

soit **48 modes sur 85**. Conséquences directes pour les défauts ci-dessus :

| défaut | mode / opcode | franchissements mesurés | portée |
|---|---|---|---|
| §3.1 `Math.Abs` | mode `62` | **9 055** | code vivant ; il faut la valeur `-32768` pour lever |
| §3.5 `ofree` | mode `76` | **3** | vivant ; quelle requête, non mesuré |
| §3.2 pile de chaînes | modes `96`/`98` | **0** | latent sous ce banc |
| §3.3 `left$` | mode `7C` | **0** | latent sous ce banc |
| §3.4 concaténation | mode `88` | **0** | latent sous ce banc |
| §3.6 `oval` | mode `9A` | **0** | latent sous ce banc |
| §3.7 `op_B7`/`op_B9` | opcode `B9` | **franchi en partie jouée** | état de `_chaineB` faux en permanence |
| §4 `cdefcolor` | opcode `69` | **0**, y compris en partie jouée | latent |

**Le banc n'a pas de souris.** `--boot` ne franchit pas ce que l'exploration
d'Ishar déclenche — fiche de personnage, sauvegardes, saisie de texte —, et
c'est précisément là que vivent les modes de chaîne. Les modes `82` (`olen`,
1 fois) et `9C` (`oexistf`, 8 fois) montrent que les chaînes *circulent* déjà ;
la pile, elle, ne s'ouvre pas encore. **Le seul moyen de trancher est le banc
`ISHAR_CLIC` du PLAN, une partie jouée avec `ISHAR_MODES`.** Tant qu'il n'a pas
tourné, « latent » veut dire « non déclenché ici », pas « inatteignable ».

---

## 7. Ce que le témoin n'apprend pas

Trois zones où la comparaison ne rend rien, et il vaut mieux l'écrire :

1. **Les 25 entrées `≥ E7`.** Le témoin y nomme d'autres opcodes d'une autre
   version. Aucune information (§1).
2. **Les 17 opcodes creux.** `MISSING` ou `[N/I]` chez lui : le différentiel s'y
   désynchronise au lieu d'y voir. Un seul est franchi en partie jouée — `3B`,
   une fois, et c'est un `ret` nu (§2.2).
3. **Les branches `version >= 30` et non-PC.** Le témoin porte partout des
   chemins Atari tardif et Amiga. Trois fois pendant cet audit, un écart de
   comptage d'opérandes n'était que ça : `cneartyp`, `cviewtyp` et `cfindtyp`
   lisent un **mot immédiat** sur PC (`script_read16()`) là où les autres
   plateformes évaluent un opérande — et le portage lit bien le mot immédiat,
   `IMG:5369`, `IMG:5451`, `IMG:0510F`.

Un exemple pour finir, qui résume le rapport du portage au témoin. `cfindtyp`
masque son identifiant chez le C :

```c
if (alis.varD7 < 0)
    alis.varD7 &= 0xff;
```

Le binaire PC ne le fait pas — `IMG:0512B : cmp dx, word ptr es:[di - 0x10]`,
une comparaison 16 bits nue. **Le portage ne masque pas, et il a raison.**

---

## 8. Ce qu'il y a à faire, par ordre

| | où | ce que c'est | vivant ? |
|---|---|---|---|
| 1 | `Machine.cs:6888` | `Math.Abs(Dx)` lève sur `-32768` ; `Dx < 0 ? (short)-Dx : Dx` | mode franchi 9 055 fois |
| 2 | `Machine.cs:6713` | `Convert.ToInt32(…, 16)` lève ; table locale de chiffres | latent |
| 3 | `Machine.cs:6489` | `_pileChaines.Clear()` manquant (`IMG:69A6`) | latent, mais croissance sans borne |
| 4 | `Machine.cs:6770` | mode `7C` : dépiler avant de tronquer (`IMG:704C`) | latent |
| 5 | `Machine.cs:3117` | `op_69` écrit dans la palette vivante au pas de 2 | latent |
| 6 | `Machine.cs:6634` | mode `88` : poser `_chaineB` (second échange, `IMG:712E`) | latent |
| 7 | `Machine.cs:3873`, `4941` | `op_B7`/`op_B9` : échanger les accumulateurs (`IMG:69B5`) | `op_B9` franchi en partie jouée |
| 8 | `Machine.cs:6812` | `ofree` `2`/`3` rendent 0 ; `0`/`1` rendent la même valeur | mode franchi 3 fois |
| 9 | `OpcodeTable.cs` | `3B` en `Unused` : 231 portés, 25 nuls | comptabilité |

*Pré-vol du n° 9* — `3B` est franchi **une fois** en partie jouée, donc le
reclassement doit être sûr à l'exécution. Il l'est : `Advance` traite
`OpcodeKind.Unused` par `text = "nop"; return p;` (`Machine.cs:5271`), sans
lever ni compter de repli. Retirer le `case` ne change donc rien d'autre que le
compteur — ce qui est le but.

Les correctifs sont écrits en toutes lettres dans les sections correspondantes.
Aucun n'a été appliqué : ce document est un relevé, pas une modification.

**Et la mesure qui manque** — le banc `ISHAR_CLIC` du PLAN, une partie jouée
avec `ISHAR_MODES=…`. Elle dirait en une heure lesquels des « latents »
sont vivants, et rangerait le reste. C'est le prolongement naturel de cet audit,
pas ce qu'il fait.

---

## Outillage laissé

* `re/audit_c.py` — le recensement croisé du §2 (`--tsv` pour la table brute).
* `re/compte_ops.py` — `compte_ops.py <op hex> [...]` : ce qu'un gestionnaire
  prend au flux, lu dans le binaire. Parcours **borné**, et il le dit quand la
  borne l'a arrêté — un compteur qui se trompe en faveur du portage est pire
  qu'un compteur muet (PLAN, §0).
* `re/desasm.py` — `desasm.py <IMG> [n]`, désassemblage d'un fragment de
  l'image dépaquetée. Ne pas le nommer `dis.py` : il masquerait le module
  `dis` de la bibliothèque standard, dont `capstone` dépend.
