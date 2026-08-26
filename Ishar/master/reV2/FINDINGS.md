# Rétro-ingénierie d'Ishar 1 (PC DOS)

**Cible** — `START.EXE`, 43 265 octets, Silmarils, daté 13/05/1994.
SHA-256 `3ea63234c97b77d88e3c18aa5d88ac10dede1f10daf2854225b88b7d948d588b`.
Accompagné de 98 fichiers `.IO` (96 compressés, `BLANCPC.IO` stocké, `MAIN.IO` en
variante 0), 8 fichiers `.FIC`, `START.PIF`, `START.STP`.

**Méthode** — désassemblage 16 bits statique (capstone 5.0.7). **Aucune exécution :
tout ce qui suit est lu dans le binaire.** Aucune réimplémentation tierce n'est
consultée ni réutilisée.

**Adressage** — EXE au format MZ, en-tête de 32 octets (`cparhdr=2`), donc
`offset_fichier = offset_image + 0x20`. L'image tient dans un seul segment ;
les adresses sont notées `IMG:xxxx`, relatives à la base de chargement.

---

## 1. En-tête MZ

| Champ | Valeur | Lecture |
|---|---|---|
| `e_cblp` / `e_cp` | `0x0101` / 85 | image = 43 233 o, exactement la fin du fichier |
| `e_crlc` | 1 | **une seule relocation** : `0x0A8D:0x000F` → image `0xA8DF` |
| `e_cparhdr` | 2 | en-tête de 32 octets seulement |
| `e_minalloc` | `0x0B73` | 46 896 o réclamés en plus — la marge de décompression |
| `e_ss:e_sp` | `15FA:0080` | |
| `e_cs:e_ip` | `0000:0003` | entrée à l'image `0x0003`, fichier `0x23` |

L'unique relocation porte sur l'image `0xA8DF`, c'est-à-dire le champ segment du
`ljmp 0:0x25E5` en `IMG:A8DC` — le chargeur DOS y écrit le segment de chargement.
C'est ainsi que le point d'entrée d'origine est atteint après dépaquetage.

Aucune signature de packer du commerce : ni `LZ91` (LZEXE), ni `PKLITE`, ni
EXEPACK. Le packer est maison.

## 2. Le stub d'entrée — `IMG:0003..0038`

```
IMG:0003  fc              cld
IMG:0004  06 1e 0e        push es / push ds / push cs
IMG:0007  8c c8           mov ax,cs
IMG:0009  01 06 38 01     add [0x138],ax        ; DS=PSP -> patche l'image 0x38
IMG:000D  ba 96 0a        mov dx,0x0A96
IMG:0010  03 c2           add ax,dx             ; ax = cs+0x0A96
IMG:0012  8b d8           mov bx,ax
IMG:0014  05 64 0b        add ax,0x0B64         ; ax = cs+0x15FA
IMG:0017  8e db 8e c0     mov ds,bx / mov es,ax
IMG:001B  33 f6 33 ff     xor si,si / xor di,di
IMG:001F  b9 08 00 f3 a5  mov cx,8 / rep movsw  ; 16 octets
IMG:0024  4b 48 4a        dec bx / dec ax / dec dx
IMG:0027  79 ee           jns IMG:0017
IMG:0029  8e c3 8e d8     mov es,bx / mov ds,ax
IMG:002D  be 4a 00 ad     mov si,0x4A / lodsw
IMG:0031  8b e8 b2 10     mov bp,ax / mov dl,0x10
IMG:0035  ea dc 05 8c 15  ljmp 0x158C:0x05DC
```

Trois faits s'en déduisent, chacun vérifiable sur les octets ci-dessus :

**a. `add [0x138],ax` relocalise le `ljmp` du stub.** À l'entrée d'un EXE, DOS
laisse `DS = ES = PSP`, et l'image est chargée en `PSP+0x10`. Donc `PSP:0x138`
désigne l'octet d'image `0x38`, qui est précisément le champ segment du
`ljmp 0x158C:0x05DC` situé en `IMG:0035`. Le stub ajoute `cs` à une cible
autrement absolue.

**b. La boucle déplace l'image de `0x0B64` paragraphes vers le haut.** Elle
recopie 16 octets par tour, de `cs+0x0A96` vers `cs+0x15FA`, en décrémentant les
deux segments et `dx` jusqu'à ce que `dx` devienne négatif — soit `0x0A97`
paragraphes, la totalité de l'image. Copie descendante, donc sûre malgré le
recouvrement. Les 46 144 octets ainsi libérés sont la marge d'expansion, ce que
confirme `e_minalloc = 0x0B73`.

**c. `bp` et `dl` sont l'état du flux de bits, pas des adresses.** `lodsw` charge
le premier mot du flux compressé, `dl = 0x10` en compte les 16 bits. À la sortie
du stub, `di` vaut **16** et non 0 — reliquat du dernier `rep movsw` — de sorte
que `es:di = (cs-1):0x0010` désigne exactement `cs:0000`, le début de la sortie.

Le `push cs` de `IMG:0006` est dépilé bien plus loin, par le `pop bp` de
`IMG:A8A3` : `bp` y redevient le segment de chargement et sert alors de delta aux
relocations. Le registre a donc deux rôles successifs.

**Le flux compressé commence à l'image `0x3A`** (fichier `0x5A`) : c'est
`ds:si = (cs+0x0B63):0x4A`, soit l'image relogée + `0x3A`.

## 3. Le décompresseur — `IMG:A7E3..A8E1`, 254 octets

### Extraction d'un bit — `IMG:A7E3`

```
IMG:A7E3  d1 ed     shr bp,1      ; CF = bit de poids faible
IMG:A7E5  fe ca     dec dl
IMG:A7E7  75 05     jne IMG:A7EE
IMG:A7E9  ad        lodsw         ; buffer vide : recharge 16 bits
IMG:A7EA  8b e8     mov bp,ax
IMG:A7EC  b2 10     mov dl,0x10
IMG:A7EE  c3        ret
```

`DEC` ne modifie pas `CF`, ni `LODSW`, ni `MOV` : le bit extrait survit jusqu'au
`ret`. Le flux est donc lu par mots de 16 bits, consommés **du poids faible vers
le poids fort**.

### Boucle principale — `IMG:A85C`

| Bits lus | Suite | Sens |
|---|---|---|
| `1` | `movsb` | littéral : un octet copié depuis le flux |
| `0 0` + `al != 0xFF` | `IMG:A854` | longueur 2, déplacement `[-256..-1]` |
| `0 1` | `IMG:A849` | 3 bits de poids fort en plus, `dec bh`, longueur 2 |
| `1` (2ᵉ bit) | `IMG:A7EF` | forme longue |
| `0 0` + `al == 0xFF` | contrôle | bit suivant : `0` = fin de flux, `1` = renormalisation |

Dans tous les cas de référence arrière, l'octet de poids faible du déplacement
vient d'un `lodsb` (`IMG:A867`) et le poids fort est bâti à partir de `0xFF` :
le déplacement est **toujours négatif**, et `es:[bx+di]` relit la sortie déjà
écrite.

### Forme longue — `IMG:A7EF`

Poids fort : un bit systématique, puis un code de terminaison qui autorise
jusqu'à trois bits supplémentaires, avec `dh` doublé à chaque tour et retranché
en fin (`sub bh,dh`, `IMG:A80B`).

Longueur, trois codages imbriqués :

| Chemin | Longueurs | Adresse |
|---|---|---|
| 4 bits en unaire, puis 2 bits | 3 à 8 | `IMG:A80D..A826` |
| 3 bits + 9 | 9 à 16 | `IMG:A831..A83C` |
| un octet + `0x11` | 17 à 272 | `IMG:A841` |

### Les deux renormalisations de segment — `IMG:A87C..A8A1`

`shr di,4 ; add es,di ; sub ah,2 ; and di,0xF ; add di,0x2000` laisse
`es*16 + di` **inchangé** : c'est une pure remise en forme de la paire
segment:offset pour que `di` ne déborde jamais. Idem pour `ds:si`. Sans objet
dans un modèle à plat. Le flux n'en contient qu'une seule occurrence.

### Fin de flux — `IMG:A8A3`

`pop bp` récupère le `push cs`, puis la boucle `IMG:A8AC..A8C3` applique les
relocations de l'image dépaquetée : mots positifs = nouveau segment, mots
négatifs = déplacement dans le segment courant. Enfin `add bp,0x158D`,
`mov ss,bp`, mise à zéro de tous les registres, et `ljmp 0:0x25E5`.

## 4. Dépaquetage — résultat et contrôles

`re/unpack_exe.py` réimplémente l'algorithme ci-dessus. Sortie : **88 614
octets**, ratio 2,05. Quatre contrôles indépendants concordent.

**a. Le flux et le code pavent l'image exactement.** Le flux est consommé de
l'image `0x3A` à `0xA7E3`, et `0xA7E3` est précisément la première instruction du
décompresseur. Il reste 254 octets, soit exactement la taille de ce code. Ni
trou, ni recouvrement. Un algorithme faux ne s'arrêterait pas sur cette
frontière.

**b. L'expansion tient dans la marge, au plus juste.** 45 381 octets d'expansion
contre 46 144 libérés par le déplacement du stub : 763 octets de reste.

**c. L'entropie chute de 7,83 à 6,50.**

**d. `IMG:25E5` est un prologue de programme canonique :**
```
b8 0b 0c    mov ax,0x0C0B
8e d0       mov ss,ax
bc 00 08    mov sp,0x0800
50 53 51 52 57 56 1e 06 55   push ax,bx,cx,dx,di,si,ds,es,bp
36 89 26 6a 0b               mov ss:[0x0B6A],sp
fc          cld
e8 ..       call ...
```

## 5. Disposition mémoire

*Section en cours de constitution — deux faits acquis à ce stade.*

Le prologue `IMG:25E5` fixe `SS = base + 0x0C0B` et `SP = 0x0800`, puis écrit
`SP` dans `ss:[0x0B6A]`. La pile occupe donc l'image `0xC0B0..0xC8B0`, à
l'intérieur des 88 614 octets dépaquetés, et `SS:0x0B6A` est le premier global
identifié — la sauvegarde du pointeur de pile d'entrée, vraisemblablement pour
la sortie du programme.

## 6. Ce que les chaînes de l'image dépaquetée établissent

**Quatre dispositions de clavier** sont câblées : AZERTY, QWERTZ et QWERTY, en
majuscules et minuscules, plus les rangées du pavé numérique. Elles répondent aux
quatre langues des fichiers `MESSAGE.IO` / `MESSAGED` / `MESSAGEE` / `MESSAGEI`
(FR / DE / EN / IT) et `TEXTIN` / `TEXTIND` / `TEXTINE` / `TEXTINI`.

**Seuls deux noms de fichiers sont cités dans tout `START.EXE`** : `main.io` et
`blancpc.io`, en minuscules. Aucun autre fichier `.IO` ou `.FIC` du disque n'y
apparaît — soit 102 `.IO` et 8 `.FIC` jamais nommés par le x86.

C'est un résultat structurant : `START.EXE` est un **amorceur**. Il sait charger
le script principal et rien d'autre ; les ressources sont désignées depuis le
script. `BLANCPC.IO` est d'ailleurs le seul `.IO` stocké non compressé (voir §6),
ce qui en fait un cas particulier traité par l'amorceur lui-même.

**Le contrôle de complétude n'est donc pas tranché à ce stade.** Aucun fichier
cité ne manque, mais la liste des ressources attendues n'est pas dans le x86.
Elle sera lisible dans `MAIN.IO` décompressé. C'est également là que devra se
régler le sort du son : aucun fichier de musique n'existe sur le disque et aucun
n'est cité ici.

## 7. Le chargeur `.IO` — `IMG:078F9`

Trois primitives DOS, identifiées par recoupement avec les sites `INT 21h` :

| Routine | Rôle | Preuve |
|---|---|---|
| `sub_1F97` | `open(ds:dx, ax = mode)` | `IMG:01FE9` `mov ax,2 / mov ah,3D / int 21h` |
| `sub_212D` | `read(ds:dx, cx)` | `IMG:02134` `mov bx,ss:[0BBE] / mov ah,3F` |
| `sub_20B5` | `close()` | `IMG:020BC` `mov bx,ss:[0BBE] / mov ah,3E` |

`ss:[0x0BBE]` est le descripteur de fichier courant, unique et global.

`IMG:07911` lit **exactement 6 octets** dans `ss:0x2480` : c'est tout l'en-tête
commun. Les mots sont ensuite repris en `IMG:0793A..0793E` — `ss:[0x2480]` en
`cx`, `ss:[0x2482]` en `ax` — et `ss:[0x2484]` est testé en `IMG:07924`.

**Le drapeau n'est jamais comparé à `0xA1`.** Une recherche exhaustive des formes
`cmp al,0A1`, `cmp ah,0A1`, `cmp ax,..A1` sur toute l'image ne rend rien. Le test
réel est en deux temps :

```
07943  and ah, 0FE          ; le bit 0 est efface
0794B  cmp byte ss:[0B57], 0
07951  jns  IMG:07965       ; bit 7 a zero -> fichier stocke
...
07A2E  and al, 0F0
07A30  cmp al, 0A0
07A32  jne  IMG:07A3A       ; -> codec en ligne
07A34  call IMG:07B85       ; -> codec des .IO
```

Donc **bit 7 = compressé, bit 0 = variante de codec délibérément masquée**,
et le choix du codec se fait sur le quartet haut. Le bloc en ligne `IMG:07A3A`
traite les drapeaux `0x80` et suivants ; sa comparaison à `0xA0` en `IMG:07A62`
est inatteignable, vestige d'une routine partagée entre plusieurs titres.

`IMG:07956` fait `sub cx,6` : **la taille déclarée inclut l'en-tête**. Ce que
confirme `BLANCPC.IO`, dont la taille déclarée égale exactement la taille du
fichier.

### Le chemin du script principal — `IMG:076CF`

Quand le mot de variante vaut 0, `IMG:07924` branche en `IMG:076CF`, qui lit
**16 octets de plus** (`mov cx,0x10 / mov dx,0x2486 / call read`). L'en-tête de
`MAIN.IO` fait donc **22 octets**, non 6.

Ces 16 octets ne sont pas des paramètres de codec mais la description de l'image
mémoire de la VM : `IMG:07710` multiplie un champ par 6, `IMG:07752` un autre par
`0x26` (38), un troisième est converti en paragraphes. Ce sont des compteurs de
tables avec leurs tailles d'entrée. Pour `MAIN.IO` ils valent
`[60, 50, 2304, 61, 24000, 0, 500, 0]`.

## 8. Le codec des `.IO` — `sub_7B85`

Lecture des bits, `sub_7CEB` (`sub_7CE9` n'est que `mov cl,3` en amont) :
bits pris **du poids fort vers le faible**, dans des mots de **16 bits
gros-boutistes** (`xchg bl,bh`, `IMG:07D14`). C'est l'inverse exact du packer de
l'EXE. `ch` compte les bits restants, le tampon est rechargé par blocs de
`0x1F40` = 8000 octets (`IMG:07D26`).

Fin de flux, `sub_7CBF` : le pointeur de sortie normalisé est comparé à la fin
calculée en `IMG:07A25`. Le verdict est rendu par `cmp ax,ax` (égal, donc fini)
ou `cmp sp,1` (jamais égal, donc pas fini).

**Les 8 premiers octets de la charge utile sont une table.** `IMG:07BC2..07BE1`
les recopie en `cs:0x7CB7`, et `IMG:07C3D` les relit par
`mov cl, byte ptr cs:[bp + 0x7CB7]`, où `bp` est un sélecteur de 3 bits. Ce sont
donc **8 largeurs de champ, embarquées par fichier**. Croisées avec le
`and ax,3` de `IMG:07C42` :

| Sélecteur | Bits de déplacement | Longueur |
|---|---|---|
| 0 | 11 | longue |
| 1 | 9 | 2 |
| 2 | 10 | 3 |
| 3 | 11 | 4 |
| 4 | 7 | longue |
| 5 | 5 | 2 |
| 6 | 6 | 3 |
| 7 | 7 | 4 |

Deux familles — déplacements longs pour 0 à 3, courts pour 4 à 7 — chacune
déclinée en longueurs 2, 3, 4 et « longue ». La table est constante sur les 96
fichiers (`0B 09 0A 0B 07 05 06 07`), mais elle est bien lue dans chaque fichier.

Structure du flux :

- bit à 1 → **série de littéraux** : longueur par groupes de 2 bits cumulés tant
  que le groupe vaut 3, plus 1 ; puis autant d'octets de 8 bits.
- bit à 0 → **correspondance** : sélecteur de 3 bits, déplacement sur `W[sel]`
  bits, source `sortie[i - déplacement - 1]`.
  Longueur `(sel & 3) + 1` si non nul, sinon groupes de 3 bits cumulés tant que
  le groupe vaut 7, plus 5.
- `IMG:07C30` : après une série de littéraux, le code saute **directement** au
  traitement d'une correspondance sans relire de bit de sélection. Une série est
  donc toujours suivie d'une correspondance.

### Résultat

`re/unpack_io.py` : **98 fichiers sur 98 conformes**. Taille produite exactement
égale à la taille déclarée, flux d'entrée intégralement consommé.

Deux ajustements, tous deux justifiés par le code :

- La dernière correspondance dépasse la cible de 1 à 4 octets : sa boucle de copie
  ne s'interrompt pas en cours, le test de fin n'ayant lieu qu'en `IMG:07BE6` et
  `IMG:07C30`. L'original écrit aussi ce débord dans son tampon ; la sortie est
  tronquée à la taille déclarée.
- En fin de fichier le décodeur peut précharger un mot incomplet. L'original lit
  dans un tampon de 8000 octets rechargé et ne s'en soucie pas, le test de fin
  l'arrêtant avant. On complète par des zéros.

**Validation sémantique** — les quatre versions linguistiques décompressées
présentent les mêmes champs, au même gabarit de colonnes : `NIVEAU` / `LEVEL` /
`LEVEL` / `LIVELLO`, `EXPERIENCE` / `ERFAHRUNG` / `ESPERIENZA`, et ainsi de
suite en français, anglais, allemand et italien.

## 9. Complétude de la copie

`MAIN.IO` décompressé cite **108 noms de fichiers**. L'opcode `0x45` prend un mot
puis un nom terminé par zéro :

```
45 60 00  "iboishar.IO"\0        45 61 00  "itaverne.IO"\0
45 3d 00  "boishar.IO"\0         45 2e 00  "taverne.IO"\0
```

**Trois noms cités n'ont pas de fichier correspondant sur le disque** :
`boishar.io`, `taverne.io`, `tableau.io`. Ce sont bien des chaînes distinctes,
chacune précédée de son terminateur et portant un identifiant propre — pas des
fragments d'un nom plus long.

Trois explications restent ouvertes : copie incomplète, branches mortes du
script, ou noms construits à l'exécution. **Elles ne seront départagées qu'au
désassemblage du bytecode**, quand on saura si ces références sont atteignables.

Un quatrième nom, `ptab1.fic`, était un faux positif : le `0x70` qui précède
`TAB1.FIC` est un opcode, non un caractère.

Aucun fichier de son ni de musique n'est cité. Cohérent avec le §6 : le son est
piloté par le code et des données internes, port `0x61` pour le haut-parleur et
`0x389` pour le registre AdLib.

## 10. Format des fichiers `.IO` — ce qui est établi par les octets seuls

En-tête de 14 octets, lu sur les 96 fichiers :

| Offset | Taille | Sens |
|---|---|---|
| 0 | u24 LE | taille décompressée |
| 3 | u8 | `0xA1` = compressé, `0x00` = stocké |
| 4 | u16 LE | variante : `0x0001` partout, `0x0000` pour `MAIN.IO` |
| 6 | 8 o | bloc constant `0B 09 0A 0B 07 05 06 07` |

`BLANCPC.IO` porte `flag = 0x00` et une taille déclarée égale à la taille du
fichier : il est stocké brut. C'est ce qui valide la sémantique du flag.

`MAIN.IO` est le seul en `ver = 0x0000`, avec un bloc différent
(`3C 00 32 00 00 09 3D 00`). Le rôle de ces 8 octets **n'est pas établi** et ne
sera pas deviné : il sera lu dans la routine de chargement de l'image
dépaquetée. Rien ne garantit qu'il s'agisse des mêmes paramètres dans les deux
variantes.

## 11. La machine virtuelle — boucle et table de dispatch

### La boucle d'interprétation — `IMG:026EB..026F7`

```
IMG:026EB  2a e4              sub ah, ah
IMG:026ED  ac                 lodsb                        ; octet d'opcode
IMG:026EE  03 c0              add ax, ax                   ; index x 2
IMG:026F0  8b d8              mov bx, ax
IMG:026F2  2e ff 97 24 00     call word ptr cs:[bx + 0x24] ; gestionnaire
IMG:026F7  eb f2              jmp IMG:026EB
```

Six instructions. **La base `0x0024` et le facteur 2 sont lus ici, non déduits.**
C'est un `call` et non un `jmp` : les gestionnaires se terminent par `ret` et
rendent la main à la boucle. La boucle est elle-même un sous-programme, appelée
en `IMG:026D2`, encadrée par la sauvegarde et la restauration de `es:[bp-0x0A]`.

Trois registres de la VM en découlent :

| Registre | Rôle | Preuve |
|---|---|---|
| `si` | compteur de programme du bytecode | `lodsb` de `IMG:026ED`, et tous les gestionnaires lisent leurs opérandes par `lodsb`/`lodsw` |
| `es:[bp-0x0A]` | pointeur de pile de la VM | `IMG:26FE..2710` le décrémente de 2 puis y écrit `si` |
| `es:bp` | base du contexte d'exécution | tous les accès d'état passent par `es:[bp-…]` |

**Erreur corrigée en cours de route.** J'avais d'abord placé la table en
`IMG:0x002E`, sur la foi d'une heuristique de plage d'adresses. C'était faux de
cinq entrées : l'entrée 4 vaut `0x0022` — l'adresse de `ret` nus en
`IMG:0021..0023` — et sortait de ma fenêtre de filtrage, tronquant la série. La
boucle a tranché.

### La table — `IMG:0x0024`, 231 entrées

> **Corrigé au §17.** Cette section a d'abord lu 256 entrées et compté 249
> gestionnaires distincts. La table s'arrête en réalité à `0x01F1` : les 25 mots
> suivants appartiennent à la table des modes du décodeur d'opérandes. Le compte
> juste est 231 opcodes, 224 gestionnaires distincts.

224 gestionnaires distincts. Huit opcodes — `00`, `36`, `37`, `8B`, `B2`, `B3`,
`B4`, `B5` — pointent sur `IMG:26F9`, l'un des cinq `ret` nus de
`IMG:026F9..026FD` : ce sont les entrées inutilisées.

Les gestionnaires sont **contigus et rangés dans l'ordre des opcodes**, ce qui
donne gratuitement leurs bornes : la fin de l'un est le début du suivant.
**Nuancé au §17** : mesure faite sur le flot réel, 183 gestionnaires sur 224 sont
contigus, 41 ne le sont pas.
Opcode `05` → `IMG:26FE..2710`, `06` → `2711..2722`, `07` → `2723..2735`.

Les trois premiers vrais opcodes sont trois variantes d'appel qui ne diffèrent
que par la largeur du déplacement :

```
26FE  lodsb                      ; opcode 05 : deplacement 8 bits
26FF  mov di, es:[bp-0A]         ; pointeur de pile VM
2703  sub di, 2                  ; on empile
2706  mov es:[bp-0A], di
270A  mov es:[bp+di], si         ; sauvegarde du compteur de script
270D  cwde
270E  add si, ax                 ; saut relatif
2710  ret
```

`06` fait de même avec `lodsw`, `07` avec `lodsw` puis `inc si`.

### Le décodeur d'opérandes partagé — `IMG:69A6`

Appelé par **233 des 256 gestionnaires**, et premier appel de 98 d'entre eux.
C'est une **seconde boucle de dispatch** :

```
69A6  mov bx, 277C
69AB  sub ax, ax
69AD  lodsb                          ; octet lu dans le bytecode
69AE  mov di, ax
69B0  jmp word ptr cs:[di + 01F2]    ; seconde table
```

`di` reçoit l'octet **sans doublement** : la table `0x01F2` est donc indexée en
octets, ce qui implique que les octets de mode d'adressage sont pairs. Elle
compte une trentaine d'entrées, pointant sur des gestionnaires contigus à partir
de `IMG:69C7` — immédiatement après le décodeur lui-même.

Neuf autres tables byte-indexées existent, chacune désignée par un unique saut
indirect : bases `0x0268`, `0x0274`, `0x0284`, `0x0294`, `0x029C`, `0x02A4`,
`0x02D8`, `0x0460`, `0x0487`. **Corrigé au §17** : les deux dernières tombent
dans les dispositions de clavier du §6 et ne contiennent pas d'adresses — sept
tables seulement désignent du code.

### Consommation d'opérandes — état

`re/opcodes.py` compte les opérandes lues **directement** dans chaque
gestionnaire (`lodsb`, `lodsw`, `inc si`, `add si,imm`).

- **97 opcodes établis** — gestionnaire autonome, sans appel sortant.
  Répartition : 51 sans opérande, 9 d'un octet, 24 de deux, 9 de trois,
  3 de quatre, 1 de six.
- **151 opcodes à établir à la main** — le gestionnaire appelle du code partagé,
  au premier rang duquel `IMG:69A6`. Leur consommation dépend du mode
  d'adressage décodé à l'exécution, donc **variable** : elle ne peut pas être
  une constante par opcode. C'est le point à résoudre avant tout désassembleur
  de bytecode.

Aucune sémantique n'est attribuée à un opcode à ce stade. Le seul dont le sens
soit établi est `0x45` du côté bytecode (§9) — et cette numérotation est celle
des octets observés dans `MAIN.IO`, qu'il reste à rapprocher de la table.

## 12. Le décodeur d'opérandes — `IMG:69A6`

Appelé par 233 des 256 gestionnaires d'opcodes. Trois points d'entrée :

```
IMG:699E  push dx / call 69A6 / mov cx,dx / pop dx / ret
IMG:69A6  mov bx, 277C          ; reinitialise la pile d'indices
IMG:69A9  mov cx, dx            ; <- point d'entree de la recursion
IMG:69AB  sub ax, ax
IMG:69AD  lodsb                 ; octet de mode, lu dans le bytecode
IMG:69AE  mov di, ax
IMG:69B0  jmp word ptr cs:[di + 01F2]
```

`di` reçoit l'octet **sans doublement** : la table est indexée en octets, donc
les octets de mode sont pairs. Elle s'étend de `0x01F2` à `0x0268` — borne
donnée par la base de la table suivante — soit les modes `0x00` à `0x74`,
59 entrées dont 2 nulles (`0x3C`, `0x3E`).

### Ce n'est pas un décodeur d'adressage : c'est un évaluateur d'expressions

La valeur décodée revient dans `dx`. Le point d'entrée `IMG:69A9` fait
`mov cx,dx` **avant** de décoder : il range l'opérande courant dans `cx` puis
lit un nouveau mode. Les modes du second bloc s'en servent pour recurser :

```
IMG:6CC5  call 69A9 / and dx,cx / ret        ; mode 42 : ET
IMG:6CCB  call 69A9 / or  dx,cx / ret        ; mode 44 : OU
IMG:6CD1  call 69A9 / xor dx,cx / ret        ; mode 46 : OU exclusif
IMG:6CD7  call 69A9 / xor dx,cx / not dx     ; mode 48
IMG:6CDF  call 69A9 / cmp dx,cx -> 0xFFFF|0  ; mode 4A : egalite
IMG:6CED  call 69A9 / cmp dx,cx -> 0xFFFF|0  ; mode 4C : inegalite
IMG:6D71  neg dx                             ; mode 60 : negation, unaire
IMG:6D74  test dx,dx / jns / neg dx          ; mode 62 : valeur absolue, unaire
```

Les opérandes du bytecode sont donc des **arbres d'expression**, encodés en
préfixe. **La taille d'un opérande n'est pas une constante par opcode : elle se
calcule en parcourant l'arbre.** C'est ce qui rendait indéterminée la
consommation de 151 opcodes sur 256 (§11), et c'est la clé du désassembleur.

### Classification des 59 modes

| Nature | Nombre | Modes |
|---|---|---|
| Feuille | 28 | `00`-`34` (27) et `3A` |
| Opérateur binaire | 16 | `42`-`5E` et `68` |
| Opérateur unaire | 13 | `36`, `38`, `40`, `60`-`66`, `6A`-`74` |
| Entrée nulle | 2 | `3C`, `3E` |

Les feuilles consomment 1, 2, 4 ou 8 octets. **Un seul mode est de longueur
variable** : le `0x04`, chaîne littérale copiée depuis le bytecode vers
`ss:[0x0C58]` jusqu'au zéro terminal (`IMG:69D0`).

Les feuilles s'organisent en **triplets réguliers** — octet, mot, chaîne —
déclinés en direct et indexé :

| Modes | Octets | Forme |
|---|---|---|
| `06` `08` `0A` / `0C` `0E` `10` | 2 | déplacement 16 bits, direct puis indexé |
| `12` `14` `16` / `18` `1A` `1C` | 1 | déplacement 8 bits |
| `1E` `20` `22` / `24` `26` `28` | 2 | |
| `2A` `2C` `2E` / `30` `32` `34` | 4 | |

`00` est un immédiat 8 bits étendu au signe (`cwde`), `02` un immédiat 16 bits.
Les variables sont relatives à `es:bp`, le contexte d'exécution.

**Correction de méthode.** Un premier comptage mécanique donnait huit modes de
longueur variable et surestimait le mode `0A` à 3 octets. Deux causes, toutes
deux visibles dans le code : le mode `0A` détourne `si` par
`push si / mov si,bp / add si,ax / … / pop si`, de sorte que le `lodsb` interne
lit **la variable** et non le flux ; et une boucle arrière n'indique une longueur
variable que si elle reboucle sur un `lodsb` du flux lui-même. Après correction,
un seul mode reste variable.

### Structure des variables tableau

Trois routines d'indexation — `IMG:6C2E` (octet), `IMG:6C5B` (mot),
`IMG:6C8A` — révèlent la disposition :

```
6C31  mov cl, es:[bp+di-1]   ; nombre de dimensions, juste AVANT la variable
6C37  lea di, [bp+di-2]      ; table des pas, vers l'arriere
6C3A  add ax, dx             ; base + premier indice
6C42  mov ax, ss:[bx]        ; bx : pile d'indices, initialisee a 0x277C
6C4B  mul word ptr es:[di]   ; multiplication par le pas de dimension
```

Une variable tableau porte ses métadonnées immédiatement avant ses données.
Ces routines lisent `ss:[bx]` et **jamais `si`** : elles ne consomment aucun
octet de bytecode.

## 13. Comptage des opérandes par opcode

Un opcode consomme un opérande chaque fois que son gestionnaire appelle le
décodeur — `IMG:69A6`, `IMG:699E`, ou son point d'entrée récursif `IMG:69A9`.
Le comptage ne peut pas être un simple dénombrement d'appels : un gestionnaire
peut n'appeler le décodeur que sur une branche. `re/count_operands.py`
construit donc le graphe de flot de chaque gestionnaire, énumère les chemins de
l'entrée jusqu'à chaque sortie, et compare les comptes obtenus.

### Deux corrections de modèle imposées par le code

**Les gestionnaires ne sont pas des blocs clos.** Beaucoup se terminent par un
`jmp` et non par un `ret` :

```
opcode 1F -> IMG:2937   mov bx,277C / jmp 69A9    ; saut terminal dans le decodeur
opcode 21 -> IMG:295F   ...        / jmp 2943     ; saute DANS le gestionnaire voisin
opcode 30 -> IMG:2744   lodsb / cwde / jmp 274A   ; enjambe le gestionnaire suivant
```

Les gestionnaires partagent leurs queues et s'entrelacent. La borne « fin de
l'un = début du suivant » reste vraie pour les **débuts**, mais l'appliquer au
suivi de flot coupait les chemins avant tout `ret` : 48 opcodes restaient sans
conclusion. Le flot doit être suivi sans borne, en décodant à la demande.

**Un saut terminal vers le décodeur consomme un opérande.** `jmp 69A9` fait
lire un mode par le décodeur, dont le `ret` rend alors la main directement à la
boucle d'interprétation. Ces sauts comptent donc pour un opérande.

### Résultat

| État | Nombre |
|---|---|
| Nombre d'opérandes **établi** | **251** |
| Conditionnel, dépend d'une valeur d'exécution | **5** |
| Non conclu | **0** |

Répartition des 251 établis :

| Opérandes | Opcodes |
|---|---|
| 0 | 140 |
| 1 | 50 |
| 2 | 27 |
| 3 | 9 |
| 4 | 9 |
| 5 | 9 |
| 6 | 5 |
| 7 | 1 |
| 8 | 1 |

Les opcodes `00` à `04` pointent sur cinq `ret` nus distincts
(`IMG:26F9..26FD` et `IMG:0022`) : ce sont des non-opérations. Les trois
premiers opcodes actifs, `05`, `06`, `07`, ne consomment aucun opérande au sens
du décodeur mais lisent respectivement 1, 2 et 3 octets directement — ce sont
les trois variantes d'appel décrites au §11.

### Les cinq opcodes conditionnels

> **Corrigé au §17** : ils sont six — `45`, `6B`, `70`, `C3`, `C4`, `C5`.

| Opcode | Gestionnaire | Comptes | Condition |
|---|---|---|---|
| `6B` | `IMG:5DB8` | 4 ou 5 | branchement après le 4ᵉ opérande |
| `70` | `IMG:637F` | 0 ou 1 | selon que l'octet suivant vaut `0xFF` |
| `C3` | `IMG:2F61` | 0 ou 3 | `es:[bp-0x16]` nul ou non |
| `C4` | `IMG:2F8F` | 0 ou 3 | idem |
| `C5` | `IMG:3025` | 2 ou 3 | idem |

Le cas `C3` a été vérifié jusqu'au bout : `IMG:02F8E`, cible du saut « valeur
nulle », est un `ret` nu. Le gestionnaire consomme donc réellement 0 ou 3
opérandes selon l'état de la VM. `es:[bp-0x16]` n'a qu'un seul site d'écriture,
`IMG:02EFA`.

**Conséquence à retenir pour le désassembleur** : le bytecode n'est pas
statiquement décodable dans le cas général pour ces cinq opcodes. Il faudra
examiner leurs occurrences réelles dans `MAIN.IO` et les scripts — il se peut
qu'elles n'apparaissent pas, ou qu'elles apparaissent dans un contexte où la
valeur est connue. Rien ne sera supposé : le désassembleur les signalera.

L'opcode `70` est d'une autre nature : sa condition porte sur **le bytecode
lui-même** (`cmp al,0xFF`), donc elle est statiquement décidable. Son
gestionnaire lit une chaîne terminée par zéro puis saute en `IMG:1F97`,
c'est-à-dire `open()` — voir §7. C'est une piste sérieuse pour rattacher les
noms de fichiers observés au §9, mais **la correspondance n'est pas établie** :
les noms relevés dans `MAIN.IO` étaient précédés de l'octet `0x45`, et le lien
avec la table reste à faire.

Tableau complet des 256 opcodes en **annexe A**, des 59 modes en **annexe B**,
désassemblage des routines pivots en **annexe C**.

## 14. Désassembleur de bytecode — résultat négatif

`re/bcdasm.py` implémente le modèle des §11 à §13 : un opcode consomme 1 octet,
plus N octets directs, plus K opérandes, chaque opérande étant un arbre décrit
par la table des modes. **Il ne synchronise pas sur le bytecode réel.**

### Trois mesures concordantes

- Aucun point d'entrée entre `0x500` et `0x64C` ne décode au-delà de `0x660`.
  La zone contenant les noms de fichiers est infranchissable.
- Dans la zone de code (`< 0x5400`, voir plus bas), le meilleur décodage
  plafonne à **44 instructions**.
- Les 1328 points d'entrée qui décodent plus de 40 instructions se concentrent
  **au-delà de `0x5400`**, dans les données, et des dizaines d'offsets
  adjacents s'arrêtent au même endroit : c'est une resynchronisation de
  décodeur, non une lecture correcte.

### La contradiction la plus instructive

Le mode `0x04` est le seul à introduire une chaîne en ligne (`IMG:69D0`). Or
l'octet qui précède `"iboishar.IO"` vaut `0x00` :

```
0x648  14 13 00 00 45 60 00 69 62 6f 69 73 68 61 72 2e
                        ^^ debut de la chaine
```

**Les chaînes de `MAIN.IO` ne sont donc pas des opérandes en mode `0x04`.** Le
motif régulier `45 XX 00 <nom>\0`, répété pour chaque ressource avec un
identifiant propre, ressemble davantage à une table d'enregistrements qu'à du
code. C'est la meilleure piste pour la suite.

### Erreurs corrigées en chemin, et leur effet

Trois défauts ont été trouvés et corrigés ; aucun n'a suffi.

1. **Points d'entrée du décodeur incomplets.** Je n'avais retenu que `69A6`,
   `699E`, `69A9`. Or `69B5` et `69B8` se terminent par `jmp 69AB`, et le mode
   `0x38` appelle `69AB` directement. Le mode `38` était donc classé unaire à
   tort, et la seconde récursion du mode `0x68` manquée.
2. **Le parcours de flot suivait les sauts vers la boucle d'interprétation.**
   Le `lodsb` de `IMG:026ED`, qui lit l'octet d'opcode *suivant*, était compté
   comme un octet direct du gestionnaire courant. Tout gestionnaire finissant
   par un saut vers la boucle gagnait un octet fantôme.
3. **Les huit opcodes pointant sur un `ret` nu étaient traités comme
   invalides.** Ce sont des non-opérations, parfaitement légales. Comme `0x00`
   en fait partie et qu'un cinquième des octets du fichier sont nuls, le
   décodage échouait presque partout. Cette correction a fait passer le nombre
   de points d'entrée viables de 0 à 1328 — sans pour autant rendre le
   décodage juste.

### Ce qui reste solide, et ce qui ne l'est plus

Restent établis par lecture du binaire : la boucle d'interprétation
(`IMG:026EB`), la base `0x0024` et le facteur 2, le décodeur `IMG:69A6`, sa
table `0x01F2`, la nature et la largeur des 59 modes.

**N'est pas établi** : la façon dont les opérandes d'un opcode apparaissent
réellement dans le flux. Le modèle « 1 octet d'opcode + N octets directs +
K opérandes introduits chacun par un octet de mode » ne reproduit pas le
bytecode observé.

Deux suspects, par ordre de vraisemblance :

- **La disposition du bloc de script.** Les deux entrées calculées depuis
  l'en-tête (`6 + mot@6 = 0x4DCF` et `10 + mot@0x0A = 0x032B`) échouent toutes
  deux dès les premières instructions, et `0x032B` tombe manifestement sur une
  table de paires de mots croissantes. Il faut établir où le chargeur copie la
  charge utile et comment `es:[bp-0x14]` est renseigné, au lieu de déduire
  l'entrée de l'en-tête.
- **Les octets directs.** 29 opcodes ont un compte ambigu selon le chemin. Le
  parcours traverse des queues partagées entre gestionnaires, ce qui peut
  attribuer à un opcode des lectures qui n'en relèvent pas.

Profil de structure de `MAIN.IO` décompressé, par tranche de 1 Ko : la
proportion d'octets nuls reste autour de 20 % jusqu'à `0x5400`, puis passe
brutalement à 60-77 %. La frontière code/données est donc nette.

## 15. La palette — format, chaîne de traitement, localisation

### Format : 32 octets, 16 couleurs, format Atari ST

Établi par **deux routines indépendantes** qui s'accordent.

`IMG:0FFA1`, écriture directe du DAC VGA :

```
IMG:0FFB3  lodsb / shl al,1 x3          -> ROUGE
IMG:0FFBB  lodsb / mov bl,al / and 70 / shr 1  -> VERT
IMG:0FFC3  mov al,bl / and 07 / shl al,1 x3    -> BLEU
IMG:0FFCF  cmp cx, 0x10                 -> 16 couleurs, pas 256
```

`IMG:05B1A`, conversion ST vers triplets VGA :

```
IMG:05B1A  mov cx, 0x10          ; 16 couleurs
IMG:05B20  lodsw                 ; al = octet 0, ah = octet 1
IMG:05B21  shl al,1 x3 / or al,7 -> ROUGE
IMG:05B2C  and ah,F0 / shr 1 / or 7 -> VERT
IMG:05B37  and ah,0F / shl 1 x3 / or 7 -> BLEU
```

Donc, par couleur :

| Octet | Bits | Canal |
|---|---|---|
| 0 | 2-0 | rouge |
| 1 | 6-4 | vert |
| 1 | 2-0 | bleu |

Trois bits par canal, mise à l'échelle `v << 3`, puis **`or 7` si le résultat est
non nul** — ce qui fait monter 7 à 63 plutôt qu'à 56, saturant correctement le
blanc. Une palette complète fait **32 octets**.

C'est le format 9 bits de l'Atari ST, cohérent avec un moteur d'origine 68000.
Ishar affiche donc **16 couleurs** choisies parmi 512, rendues via le DAC VGA.
Le code qui précède `IMG:0FF93` programme d'ailleurs le contrôleur d'attributs
(port `0x3C0`) en identité sur 16 entrées, ce qui le confirme par une troisième
voie.

### Chaîne de traitement

```
ressource (ES:BX+2)
   --[IMG:059C9  mov cx,0x10 / rep movsw]-->  SS:0x0E43   32 octets, format ST
   --[IMG:05B1A  conversion]-->                triplets VGA 6 bits
   --[IMG:0F562  comparaison differentielle]--> DAC, port 0x3C9
                 contre SS:0x1143 = etat courant du DAC
```

`SS:0x1143` est initialisé à `0xFF` dans l'image et `SS:0x0E43` à zéro : à la
première passe toutes les entrées diffèrent, donc les 256 sont écrites. C'est le
mécanisme de rafraîchissement complet.

**Correction en cours de route.** J'avais d'abord lu `SS:0x0E43` comme le tampon
courant et `SS:0x1143` comme la cible. C'est l'inverse : `0x0E43` compte **neuf**
sites de référence dont sept `lea di` — c'est là que le jeu **écrit** — quand
`0x1143` n'en a qu'un, dans la routine différentielle.

### Localisation dans les ressources

`IMG:059C9` copie 32 octets depuis **`ES:BX + 2`**. Un enregistrement de palette
dans une ressource est donc **2 octets de préfixe suivis des 32 octets de
palette**.

**Ce qui n'est pas encore établi** : à quel offset de chaque `.IO` se trouvent ces
enregistrements, et ce que pointe `BX`. Cela dépend de l'en-tête de ressource
générique, non encore décodé.

### Deux fausses pistes, pour mémoire

Elles viennent toutes deux d'avoir cherché un motif au lieu de lire une routine.

- **« Palette VGA 6 bits à `LOGO.IO:0x745` »** — faux. Une fenêtre glissante
  découpait une longue plage d'octets faibles en tranches de 768 ; les cinq
  premières « palettes » étaient espacées d'exactement `0x300`. Aucun des 98
  fichiers ne contient de plage de 768 octets. 74 % de `LOGO.IO` est fait
  d'octets inférieurs à 64.
- **Recherche de blocs de 512 octets** respectant la contrainte 3 bits — 17 914
  positions glissantes dans un seul fichier. Non discriminant.

La bonne taille était 32.

## 16. À faire

Acquis : dépaquetage de `START.EXE` (§2-4), chargeur et codec `.IO` (§7-8),
98 fichiers sur 98 décompressés, boucle d'interprétation et table de dispatch
de la VM (§11), décodeur d'opérandes et ses 59 modes (§12), nombre d'opérandes
des 256 opcodes (§13). **Tout est réuni pour écrire le désassembleur de
bytecode.**

Reste à faire :

1. **Désassembleur du bytecode** de `MAIN.IO` et des scripts — le livrable le
   plus proche de « le source du jeu ». La marche à suivre est entièrement
   déterminée :
   - lire un octet d'opcode, consulter l'annexe A pour ses octets directs et son
     nombre d'opérandes ;
   - pour chaque opérande, lire un octet de mode et descendre récursivement
     l'arbre d'expression selon l'annexe B — feuille, opérateur unaire,
     opérateur binaire ;
   - signaler sans les résoudre les cinq opcodes conditionnels (§13) et vérifier
     empiriquement s'ils apparaissent.

   Point d'entrée du script : à déterminer dans l'en-tête de 22 octets de
   `MAIN.IO` (§7), dont les huit mots valent `[60, 50, 2304, 61, 24000, 0, 500,
   0]`.
2. **Sémantique des opcodes.** Aucune n'est attribuée à ce stade. Les seuls
   points d'ancrage acquis sont les trois variantes d'appel (opcodes `05`, `06`,
   `07`, §11) et l'opcode `70`, dont le gestionnaire lit une chaîne en ligne puis
   saute dans `open()` (§13). Le lien avec l'octet `0x45` relevé devant les noms
   de fichiers de `MAIN.IO` (§9) **reste à établir**.
3. ~~**Descente récursive**~~ — **fait, §17**. Depuis `IMG:25E5`, avec entrées supplémentaires pour les
   gestionnaires d'interruption installés (vecteurs `00`, `08`, `09`, `0A`, `0F`,
   `24`, `67`) : ils ne sont jamais la cible d'un `call` et resteraient invisibles
   à une descente partie du seul point d'entrée. Métriques de couverture à
   produire.
4. **Trancher les trois noms cités sans fichier** (§9) une fois le bytecode
   lisible : atteignables ou non.
5. Format des `.FIC` (sauvegardes), format graphique et palettes, moteur de rendu
   3D, son AdLib et haut-parleur.

---

## 17. Descente récursive du x86 — `re/disasm.py`

Portage du désassembleur en descente récursive écrit pour `DIGGER.COM`
(`digger/re/disasm.py`) : capstone 5.0.7 `CS_MODE_16`, base d'adressage `0x0000`
au lieu de `0x100`, entrée `IMG:25E5`. Aucune exécution.

**12 155 instructions, 30 605 octets. La dernière instruction décodée finit en
`IMG:84D8` ; sur `IMG:0000..84D8` la couverture est de 90,0 %.** Au-delà,
54 606 octets ne sont jamais atteints : données, tampons et la pile
`0xC0B0..0xC8B0` du §5.

### Ce qu'il faut amorcer, et pourquoi

On n'entre dans la VM par aucun `call` direct. Trois amorçages, chacun lu dans
le binaire :

| Amorçage | Nombre | Lu dans |
|---|---|---|
| `IMG:25E5` | 1 | prologue, §4d |
| Gestionnaires d'opcode | 224 distincts | `call word ptr cs:[bx + 0x24]`, `IMG:26F2` (`2e ff 97 24 00`) |
| Gestionnaires de mode | 57 non nuls | `jmp word ptr cs:[di + 0x1F2]`, `IMG:69B0` (`2e ff a5 f2 01`) |
| Tables byte-indexées du §12 | 81 cibles | les sept tables `0x0268`..`0x02D8` |
| Vecteurs d'interruption | 4 | `int 21h AH=25h`, seconde passe |

Sans le deuxième amorçage la machine virtuelle entière reste invisible ; sans le
quatrième, les deux ISR le restent — elles sont dans les trous de couverture
`IMG:00D54` et `IMG:01072` avant d'être amorcées. Leurs adresses figurent
pourtant en clair dans deux globales, `cs:[0x0BF2]` et `cs:[0x0314]`, où les
anciens vecteurs sont sauvegardés puis relus pour la restauration — mais rien
n'appelle *à travers* ces globales : le seul chemin vers les gestionnaires passe
par le contrôleur d'interruptions, hors de portée d'une descente statique.

### La table des opcodes compte 231 entrées, non 256

**Les deux tables se chevauchent.** Une seule des deux lectures est imposée par
une instruction. `jmp word ptr cs:[di + 0x1F2]` (`IMG:69B0`) donne à `di` l'octet
de mode sans doublement, et le §12 a établi les 59 modes `00` à `74` : la table
des modes **occupe donc `0x01F2..0x0267`, c'est lu**. La table des opcodes, elle,
est indexée par `opcode * 2` depuis `0x0024` par `call word ptr cs:[bx + 0x24]`
(`IMG:26F2`) — et **rien dans la boucle ne la borne** : les six instructions de
`IMG:026EB` ne contiennent aucun test de plage. Le nombre 256 était une
supposition, pas une lecture.

Les deux lectures ne peuvent pas être vraies ensemble : les mots `0x01F2..0x0222`
appartiennent aux deux. Celle qui est imposée par une instruction l'emporte, d'où
un **majorant** :

    (0x01F2 - 0x0024) / 2 = 231 entrées, opcodes 0x00 à 0xE6

**Ce majorant n'est pas un garde-fou.** Mesure faite sur les gestionnaires de
mode : `IMG:69C7` (`lodsb ; cwde ; mov dx,ax ; ret`), `IMG:69CC`, `IMG:69D0`… se
terminent tous par un `ret` franc et lisent `si`. Un octet `≥ 0xE7` rencontré à
une position d'opcode partirait donc dans un gestionnaire de mode, consommerait
du bytecode comme s'il s'agissait d'une opérande, et rendrait proprement la main
à `IMG:026F7` : le jeu ne planterait pas, il dériverait. Savoir si un tel octet
apparaît vraiment se tranche du côté du bytecode, là où le §14 est bloqué.

**Contrôle** : les 25 mots lus au-delà, en `0x01F2..0x0222`, sont exactement les
25 premières cibles de la table des modes — `69C7`, `69CC`, `69D0`, `69E3`… Le
recouvrement est intégral, sans une seule valeur qui diffère.

**Correction du §11 et de l'annexe A.** L'annexe A liste 256 opcodes et 249
gestionnaires distincts ; les 25 derniers, `0xE7` à `0xFF`, sont les
gestionnaires de mode `00` à `30` lus comme s'ils étaient des gestionnaires
d'opcode. Le compte juste est **231 opcodes, 224 gestionnaires distincts**. Les
huit entrées inutilisées (`00`, `36`, `37`, `8B`, `B2`, `B3`, `B4`, `B5`) tombent
toutes dans `0x00..0xE6` et pointent bien sur `IMG:26F9` ; l'entrée 4 vaut bien
`0x0022`. Les deux ancrages du §11 tiennent.

### Les gestionnaires ne sont pas tous contigus

Le §11 posait que « la fin de l'un est le début du suivant ». Mesure faite sur
le flot réel de chaque gestionnaire : **183 sur 224 sont contigus, 41 ne le sont
pas.** Les écarts vont de 1 octet à 3 135. Les plus larges — `IMG:3C3B` (+3135),
`IMG:36D0` (+921), `IMG:2AFC` (+401) — correspondent à des sous-programmes
partagés logés entre deux gestionnaires, atteints par `call` depuis ailleurs.

Sans effet sur le §13 : `re/count_operands.py` calculait bien un `extent` fondé
sur cette hypothèse, mais ne s'en servait pas — le parcours y décode sans borne.

### Quatre vecteurs installés, un cinquième seulement lu

| Vecteur | Gestionnaire | Posé en | Restauré |
|---|---|---|---|
| `00h` division par zéro | `IMG:0E47` | `IMG:07CF` | non |
| `08h` timer | `IMG:0D54` | `IMG:0C19`, `IMG:0CF2` | `IMG:0D41` |
| `09h` clavier | `IMG:1072` | `IMG:105A` | `IMG:106E` |
| `24h` erreur critique | `IMG:0E9D` | `IMG:07AE`, `IMG:096E`, `IMG:0979` | oui |

**Correction du §16.3**, qui annonçait les vecteurs `00`, `08`, `09`, `0A`, `0F`,
`24`, `67`. `0A` et `0F` ne sont installés nulle part dans le code atteint.
`67h` n'est pas installé non plus : il est **lu** (`AH=35h AL=67h`, `IMG:0B31`)
pour comparer huit octets à la signature d'un pilote EMS, puis appelé
(`int 67h AH=41h`, obtention de la fenêtre de pages). C'est une détection de
mémoire étendue, pas un détournement.

Ports relevés : `0x20` (fin d'interruption), `0x21` (masque du PIC), `0x40`/`0x43`
(timer 8253), `0x60` (donnée clavier) — tous dans les deux ISR.

### Deux des dix tables byte-indexées n'en sont pas

Le §12 relevait dix tables. Sept désignent bien du code (`0x0268`, `0x0274`,
`0x0284`, `0x0294`, `0x029C`, `0x02A4`, `0x02D8`), et leurs 81 cibles couvrent
`IMG:6DF4..762B` — 3 000 octets de code qu'aucune autre voie n'atteint : les
sauts indirects qui les utilisent vivent eux-mêmes dans ce code.

Les deux dernières, `0x0460` et `0x0487`, tombent dans le bloc de dispositions de
clavier qui commence vers `0x039A` (§6). Leurs « entrées » sont des paires
d'octets ASCII — `4a48` = « JH », `4c4b` = « LK », `3837` = « 87 ». Ce sont des
rangées de touches, pas des adresses.

### Neuf blocs de code sans aucune xref

La descente laisse neuf trous qui se désassemblent pourtant de bout en bout, sans
octet nul, et que rien ne désigne :

    IMG:00A14 (91 o)   IMG:00AD0 (78 o)   IMG:01F0B (97 o)   IMG:01F75 (34 o)
    IMG:02FC0 (101 o)  IMG:03BE4 (87 o)   IMG:043D1 (42 o)   IMG:044FF (54 o)
    IMG:06767 (34 o)

Le filtre écarte tout ce qui est sous `0x0024` : 34 octets quelconques se
désassemblent toujours, et rien en dessous de la table de dispatch n'est ni code
ni table.

Deux sont parlants. `IMG:2FC0` suit immédiatement le `ret` du gestionnaire de
l'opcode `A2` (`IMG:2F8F`) et reprend sa structure exacte — `call 69A6 ; push dx`
répété trois fois, puis trois écritures d'octet à des déplacements voisins.
`IMG:3BE4` est dans le même rapport au gestionnaire de l'opcode `C4`
(`IMG:3BCE`). Ce sont vraisemblablement des variantes abandonnées, laissées dans
le binaire et retirées de la table de dispatch.

### Résultat négatif : la descente ne déplace aucun compte d'opérandes

`count_operands.py --from-disasm` rejoue le comptage du §13 sur le seul code
réellement atteint, et marque les queues traversées qui portent plus d'une xref.
**57 des 231 opcodes traversent au moins une queue partagée, et aucun compte ne
change** — ni les opérandes, ni les octets directs. Le diff contre le comptage
d'origine est vide sur les 231 opcodes communs ; la seule différence est la
disparition des 25 entrées fantômes.

L'hypothèse de départ — « une queue à une seule xref appartient au gestionnaire,
une queue à plusieurs est partagée, et c'est ce qui fausse les octets directs » —
**ne résout donc pas les 30 opcodes au compte ambigu**. Ils restent ceux du §14 :
`13`, `14`, `16`, `17`, `19`, `1A`, `1C`, `1D`, `2B`-`2F`, `45`, `48`, `49`,
`5F`, `70`, `77`, `78`, `A6`-`AB`, `BE`, `E3`, `E4`, `E5`. Les six opcodes à
nombre d'opérandes conditionnel sont `45`, `6B`, `70`, `C3`, `C4`, `C5` — six et
non cinq comme l'écrivait le §13.

Le modèle x86 du §13 sort donc **confirmé, pas corrigé**. Ce qui bloque le
désassembleur de bytecode (§14) est ailleurs : dans la disposition du bloc de
script, premier suspect déjà nommé.

### Deux corrections aux annexes

`re/gen_annexes.py` lisait les 256 premiers mots de la table de dispatch :
l'annexe A tombe à **231 lignes**.

Le listing « Dépaquetage de `START.EXE` : extraction d'un bit » de l'annexe C
disassemblait `out/START.unpacked.bin` en `0xA7E3` — mais le décompresseur
n'existe que dans le fichier **packé**. L'annexe montrait donc des données lues
comme du code (`add al,bh ; ret ; ret ; pushaw ; mov dx,0x1234 ; out dx,al`). Le
listing corrigé est celui du §3, à l'octet près : `shr bp,1 ; dec dl ; jne ;
lodsw ; mov bp,ax ; mov dl,0x10 ; ret`.

### Sorties

`re/out/disasm.txt` (listing avec labels et xrefs), `re/out/disasm.json`
(instructions, xrefs, graphe d'appel, extents mesurés, vecteurs, trous),
`re/out/coverage.txt` (rapport ci-dessus), `re/out/opcode_operands_disasm.json`.
Le comptage d'origine sur 256 entrées est conservé en
`re/out/opcode_operands.256.json` pour le diff.

---

## Annexe A — Les 231 opcodes de la machine virtuelle

Table de dispatch `IMG:0x0024`, indexee par `opcode * 2` (boucle `IMG:026EB`). Elle s'arrete a `0x01F1` : les mots suivants appartiennent a la table des modes du decodeur d'operandes (§17).

`operandes` = nombre d'appels au decodeur `IMG:69A6` / `IMG:699E` / `IMG:69A9` sur les chemins allant de l'entree du gestionnaire a sa sortie. `octets directs` = octets lus dans le flux par le gestionnaire lui-meme (`lodsb`, `lodsw`, `inc si`), hors decodeur.

| op | gestionnaire | operandes | octets directs | remarque |
|---|---|---|---|---|
| `00` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `01` | `IMG:26FA` | 0 | 0 |  |
| `02` | `IMG:26FB` | 0 | 0 |  |
| `03` | `IMG:26FC` | 0 | 0 |  |
| `04` | `IMG:0022` | 0 | 0 |  |
| `05` | `IMG:26FE` | 0 | 1 |  |
| `06` | `IMG:2711` | 0 | 2 |  |
| `07` | `IMG:2723` | 0 | 3 |  |
| `08` | `IMG:2736` | 0 | 1 |  |
| `09` | `IMG:273B` | 0 | 2 |  |
| `0A` | `IMG:273F` | 0 | 3 |  |
| `0B` | `IMG:2802` | 0 | 0 |  |
| `0C` | `IMG:2803` | 0 | 0 |  |
| `0D` | `IMG:2804` | 0 | 0 |  |
| `0E` | `IMG:2805` | 0 | 0 |  |
| `0F` | `IMG:2806` | 0 | 0 |  |
| `10` | `IMG:2807` | 0 | 0 |  |
| `11` | `IMG:2808` | 0 | 0 |  |
| `12` | `IMG:2885` | 0 | 1 |  |
| `13` | `IMG:2890` | 0 | 0 ou 2 |  |
| `14` | `IMG:289C` | 0 | 0 ou 3 |  |
| `15` | `IMG:28A9` | 0 | 1 |  |
| `16` | `IMG:28B4` | 0 | 0 ou 2 |  |
| `17` | `IMG:28C0` | 0 | 0 ou 3 |  |
| `18` | `IMG:28CD` | 0 | 1 |  |
| `19` | `IMG:28D8` | 0 | 0 ou 2 |  |
| `1A` | `IMG:28E4` | 0 | 0 ou 3 |  |
| `1B` | `IMG:28F1` | 0 | 1 |  |
| `1C` | `IMG:28FC` | 0 | 0 ou 2 |  |
| `1D` | `IMG:2908` | 0 | 0 ou 3 |  |
| `1E` | `IMG:2915` | 1 | 1 | coupe |
| `1F` | `IMG:2937` | 1 | 0 |  |
| `20` | `IMG:293D` | 1 | 1 | coupe |
| `21` | `IMG:295F` | 1 | 1 | coupe |
| `22` | `IMG:2969` | 0 | 0 |  |
| `23` | `IMG:296A` | 0 | 0 |  |
| `24` | `IMG:2A92` | 1 | 0 |  |
| `25` | `IMG:2A9F` | 0 | 1 |  |
| `26` | `IMG:2AB1` | 1 | 0 |  |
| `27` | `IMG:2ACE` | 2 | 0 |  |
| `28` | `IMG:2AE2` | 1 | 0 |  |
| `29` | `IMG:5713` | 0 | 4 |  |
| `2A` | `IMG:2AFC` | 1 | 0 |  |
| `2B` | `IMG:2837` | 0 | 1 ou 2 |  |
| `2C` | `IMG:2850` | 0 | 0 ou 2 |  |
| `2D` | `IMG:286A` | 0 | 0 ou 3 |  |
| `2E` | `IMG:5738` | 1 | 1 ou 2 |  |
| `2F` | `IMG:5768` | 1 | 1 ou 2 |  |
| `30` | `IMG:2744` | 0 | 1 |  |
| `31` | `IMG:2749` | 0 | 2 |  |
| `32` | `IMG:27B9` | 0 | 3 |  |
| `33` | `IMG:27BD` | 0 | 0 |  |
| `34` | `IMG:67B5` | 1 | 0 |  |
| `35` | `IMG:5798` | 1 | 0 |  |
| `36` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `37` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `38` | `IMG:2E9B` | 3 | 0 |  |
| `39` | `IMG:2EC0` | 3 | 0 |  |
| `3A` | `IMG:2E94` | 0 | 0 |  |
| `3B` | `IMG:2E93` | 0 | 0 |  |
| `3C` | `IMG:2CCE` | 0 | 3 | coupe |
| `3D` | `IMG:2DE5` | 0 | 2 |  |
| `3E` | `IMG:57C1` | 1 | 0 |  |
| `3F` | `IMG:57B0` | 0 | 0 |  |
| `40` | `IMG:2CE2` | 0 | 3 | coupe |
| `41` | `IMG:2D80` | 1 | 0 |  |
| `42` | `IMG:2D94` | 0 | 0 |  |
| `43` | `IMG:2D98` | 0 | 0 |  |
| `44` | `IMG:2DA7` | 0 | 0 |  |
| `45` | `IMG:2DBD` | 0 ou 1 | 2 ou 3 | **conditionnel** : depend d'une valeur d'execution |
| `46` | `IMG:2DED` | 0 | 3 |  |
| `47` | `IMG:2EF3` | 0 | 2 |  |
| `48` | `IMG:333F` | 1 | 0 ou 2 ou 3 |  |
| `49` | `IMG:336F` | 5 | 0 ou 2 ou 3 |  |
| `4A` | `IMG:3AAE` | 0 | 0 |  |
| `4B` | `IMG:3A84` | 1 | 0 |  |
| `4C` | `IMG:3B86` | 3 | 0 |  |
| `4D` | `IMG:3B9C` | 3 | 0 |  |
| `4E` | `IMG:325F` | 0 | 2 |  |
| `4F` | `IMG:3279` | 0 | 2 |  |
| `50` | `IMG:3ADB` | 0 | 0 |  |
| `51` | `IMG:48B5` | 1 | 0 |  |
| `52` | `IMG:48BD` | 0 | 0 |  |
| `53` | `IMG:4A15` | 4 | 1 | coupe |
| `54` | `IMG:4AE1` | 4 | 1 | coupe |
| `55` | `IMG:4B17` | 5 | 1 | coupe |
| `56` | `IMG:4B59` | 5 | 1 | coupe |
| `57` | `IMG:4B8F` | 0 | 1 | coupe |
| `58` | `IMG:4BA4` | 0 | 1 | coupe |
| `59` | `IMG:551A` | 2 | 1 | coupe |
| `5A` | `IMG:5353` | 1 | 3 | coupe |
| `5B` | `IMG:5274` | 2 | 1 | coupe |
| `5C` | `IMG:55DC` | 3 | 1 | coupe |
| `5D` | `IMG:5594` | 2 | 3 | coupe |
| `5E` | `IMG:556B` | 3 | 1 | coupe |
| `5F` | `IMG:3C3B` | 1 | 0 ou 1 |  |
| `60` | `IMG:4BC4` | 0 | 1 | coupe |
| `61` | `IMG:57D9` | 2 | 1 |  |
| `62` | `IMG:58A1` | 0 | 0 |  |
| `63` | `IMG:5898` | 0 | 0 |  |
| `64` | `IMG:58AD` | 0 | 0 |  |
| `65` | `IMG:58A7` | 0 | 0 |  |
| `66` | `IMG:588A` | 0 | 0 |  |
| `67` | `IMG:570B` | 0 | 0 |  |
| `68` | `IMG:591E` | 1 | 0 |  |
| `69` | `IMG:5B6C` | 2 | 0 |  |
| `6A` | `IMG:58B3` | 1 | 0 |  |
| `6B` | `IMG:5DB8` | 4 ou 5 | 0 | **conditionnel** : depend d'une valeur d'execution |
| `6C` | `IMG:5DFF` | 4 | 0 |  |
| `6D` | `IMG:5EA7` | 4 | 0 |  |
| `6E` | `IMG:60D0` | 4 | 0 |  |
| `6F` | `IMG:58BC` | 0 | 4 |  |
| `70` | `IMG:637F` | 0 ou 2 | 0 ou 3 | **conditionnel** : depend d'une valeur d'execution |
| `71` | `IMG:63A8` | 0 | 0 |  |
| `72` | `IMG:63AB` | 0 | 3 |  |
| `73` | `IMG:63BA` | 0 | 1 |  |
| `74` | `IMG:63C5` | 0 | 1 | coupe |
| `75` | `IMG:63DE` | 1 | 0 |  |
| `76` | `IMG:63F8` | 0 | 1 |  |
| `77` | `IMG:6408` | 0 | 4 ou 6 ou 8 |  |
| `78` | `IMG:643C` | 0 | 4 ou 6 ou 8 ou 10 |  |
| `79` | `IMG:649A` | 2 | 0 |  |
| `7A` | `IMG:64C2` | 2 | 0 |  |
| `7B` | `IMG:64C9` | 2 | 0 |  |
| `7C` | `IMG:64D0` | 2 | 0 |  |
| `7D` | `IMG:65C6` | 1 | 0 |  |
| `7E` | `IMG:65D8` | 2 | 0 |  |
| `7F` | `IMG:65E9` | 2 | 0 |  |
| `80` | `IMG:65FA` | 1 | 0 |  |
| `81` | `IMG:6603` | 1 | 0 |  |
| `82` | `IMG:67AE` | 2 | 0 |  |
| `83` | `IMG:3678` | 1 | 0 |  |
| `84` | `IMG:660D` | 0 | 0 |  |
| `85` | `IMG:662E` | 0 | 0 |  |
| `86` | `IMG:6649` | 0 | 0 |  |
| `87` | `IMG:665C` | 1 | 0 |  |
| `88` | `IMG:675D` | 2 | 0 |  |
| `89` | `IMG:6789` | 0 | 1 |  |
| `8A` | `IMG:6797` | 0 | 2 |  |
| `8B` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `8C` | `IMG:68B6` | 1 | 0 |  |
| `8D` | `IMG:692A` | 1 | 0 |  |
| `8E` | `IMG:4A57` | 1 | 1 | coupe |
| `8F` | `IMG:4A9C` | 2 | 1 | coupe |
| `90` | `IMG:3BB2` | 0 | 0 |  |
| `91` | `IMG:679D` | 0 | 2 |  |
| `92` | `IMG:67A8` | 0 | 2 |  |
| `93` | `IMG:50BD` | 1 | 1 | coupe |
| `94` | `IMG:510F` | 0 | 3 | coupe |
| `95` | `IMG:6219` | 6 | 0 |  |
| `96` | `IMG:629B` | 1 | 0 |  |
| `97` | `IMG:60EB` | 1 | 0 |  |
| `98` | `IMG:60DD` | 1 | 0 |  |
| `99` | `IMG:3339` | 0 | 0 |  |
| `9A` | `IMG:332D` | 0 | 0 |  |
| `9B` | `IMG:3333` | 0 | 0 |  |
| `9C` | `IMG:51AF` | 0 | 1 | coupe |
| `9D` | `IMG:62BB` | 5 | 0 |  |
| `9E` | `IMG:6370` | 5 | 0 |  |
| `9F` | `IMG:368F` | 0 | 0 |  |
| `A0` | `IMG:3695` | 0 | 0 |  |
| `A1` | `IMG:6379` | 0 | 0 |  |
| `A2` | `IMG:3BCE` | 0 | 0 |  |
| `A3` | `IMG:4967` | 1 | 1 | coupe |
| `A4` | `IMG:49A2` | 2 | 1 | coupe |
| `A5` | `IMG:49DD` | 2 | 1 | coupe |
| `A6` | `IMG:33A3` | 1 | 0 ou 2 ou 3 |  |
| `A7` | `IMG:33B7` | 5 | 0 ou 2 ou 3 |  |
| `A8` | `IMG:33CB` | 1 | 0 ou 2 ou 3 |  |
| `A9` | `IMG:33DC` | 5 | 0 ou 2 ou 3 |  |
| `AA` | `IMG:3401` | 1 | 0 ou 2 ou 3 |  |
| `AB` | `IMG:33EC` | 5 | 0 ou 2 ou 3 |  |
| `AC` | `IMG:6210` | 6 | 0 |  |
| `AD` | `IMG:48C4` | 1 | 0 |  |
| `AE` | `IMG:2CA5` | 3 | 0 |  |
| `AF` | `IMG:2CBC` | 0 | 1 | coupe |
| `B0` | `IMG:29C4` | 0 | 0 |  |
| `B1` | `IMG:29B5` | 0 | 0 |  |
| `B2` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `B3` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `B4` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `B5` | `IMG:26F9` | — | — | entree inutilisee (`ret` nu) |
| `B6` | `IMG:2A6B` | 1 | 0 |  |
| `B7` | `IMG:2A5E` | 1 | 0 |  |
| `B8` | `IMG:2A85` | 1 | 0 |  |
| `B9` | `IMG:2A78` | 1 | 0 |  |
| `BA` | `IMG:296B` | 5 | 0 |  |
| `BB` | `IMG:65CF` | 1 | 0 |  |
| `BC` | `IMG:5C08` | 1 | 0 |  |
| `BD` | `IMG:5B8B` | 2 | 0 |  |
| `BE` | `IMG:5B92` | 2 | 0 ou 2 ou 3 |  |
| `BF` | `IMG:2994` | 4 | 0 |  |
| `C0` | `IMG:2EFF` | 2 | 0 |  |
| `C1` | `IMG:2F41` | 2 | 0 |  |
| `C2` | `IMG:2F21` | 2 | 0 |  |
| `C3` | `IMG:2F61` | 0 ou 3 | 0 | **conditionnel** : depend d'une valeur d'execution |
| `C4` | `IMG:2F8F` | 0 ou 3 | 0 | **conditionnel** : depend d'une valeur d'execution |
| `C5` | `IMG:3025` | 2 ou 3 | 0 | **conditionnel** : depend d'une valeur d'execution |
| `C6` | `IMG:3052` | 1 | 0 |  |
| `C7` | `IMG:3680` | 2 | 0 |  |
| `C8` | `IMG:31EB` | 0 | 0 |  |
| `C9` | `IMG:31EC` | 0 | 0 |  |
| `CA` | `IMG:515F` | 1 | 1 | coupe |
| `CB` | `IMG:543B` | 1 | 3 | coupe |
| `CC` | `IMG:55B8` | 2 | 3 | coupe |
| `CD` | `IMG:61A1` | 3 | 0 |  |
| `CE` | `IMG:6198` | 3 | 0 |  |
| `CF` | `IMG:36C8` | 1 | 0 |  |
| `D0` | `IMG:369B` | 2 | 0 |  |
| `D1` | `IMG:5D1C` | 6 | 0 |  |
| `D2` | `IMG:5D75` | 8 | 0 |  |
| `D3` | `IMG:5F00` | 0 | 0 |  |
| `D4` | `IMG:6DA5` | 0 | 0 |  |
| `D5` | `IMG:62B7` | 1 | 0 |  |
| `D6` | `IMG:36D0` | 4 | 0 |  |
| `D7` | `IMG:58D5` | 1 | 0 |  |
| `D8` | `IMG:58CE` | 2 | 0 |  |
| `D9` | `IMG:6DA6` | 1 | 0 |  |
| `DA` | `IMG:6DAA` | 1 | 0 |  |
| `DB` | `IMG:3AA4` | 0 | 0 |  |
| `DC` | `IMG:3AD1` | 0 | 0 |  |
| `DD` | `IMG:3A7A` | 0 | 0 |  |
| `DE` | `IMG:2D76` | 0 | 0 |  |
| `DF` | `IMG:3225` | 6 | 0 |  |
| `E0` | `IMG:31ED` | 4 | 0 |  |
| `E1` | `IMG:4BCD` | 0 | 1 | coupe |
| `E2` | `IMG:7D4E` | 2 | 0 |  |
| `E3` | `IMG:306E` | 7 | 2 ou 4 |  |
| `E4` | `IMG:30E5` | 6 | 2 ou 4 |  |
| `E5` | `IMG:3142` | 4 | 2 ou 4 |  |
| `E6` | `IMG:58E5` | 1 | 0 |  |

## Annexe B — Les 59 modes du decodeur d'operandes

Table `IMG:0x01F2`, indexee par l'octet de mode **non double** : les octets de mode sont donc pairs. Bornee par la table suivante, `IMG:0x0268`.

| mode | gestionnaire | nature | octets de flux |
|---|---|---|---|
| `00` | `IMG:69C7` | feuille | 1 |
| `02` | `IMG:69CC` | feuille | 2 |
| `04` | `IMG:69D0` | feuille | variable |
| `06` | `IMG:69E3` | feuille | 2 |
| `08` | `IMG:69ED` | feuille | 2 |
| `0A` | `IMG:69F4` | feuille | 2 |
| `0C` | `IMG:6A2D` | feuille | 2 |
| `0E` | `IMG:6A16` | feuille | 2 |
| `10` | `IMG:6A23` | feuille | 2 |
| `12` | `IMG:6A52` | feuille | 1 |
| `14` | `IMG:6A5E` | feuille | 1 |
| `16` | `IMG:6A67` | feuille | 1 |
| `18` | `IMG:6AA6` | feuille | 1 |
| `1A` | `IMG:6A8B` | feuille | 1 |
| `1C` | `IMG:6A9A` | feuille | 1 |
| `1E` | `IMG:6ACD` | feuille | 2 |
| `20` | `IMG:6ADC` | feuille | 2 |
| `22` | `IMG:6AE8` | feuille | 2 |
| `24` | `IMG:6B32` | feuille | 2 |
| `26` | `IMG:6B0B` | feuille | 2 |
| `28` | `IMG:6B20` | feuille | 2 |
| `2A` | `IMG:6B5C` | feuille | 4 |
| `2C` | `IMG:6B74` | feuille | 4 |
| `2E` | `IMG:6B89` | feuille | 4 |
| `30` | `IMG:6BF6` | feuille | 4 |
| `32` | `IMG:6BB7` | feuille | 4 |
| `34` | `IMG:6BD8` | feuille | 4 |
| `36` | `IMG:7147` | operateur unaire | 0 |
| `38` | `IMG:7150` | operateur unaire | 0 |
| `3A` | `IMG:7156` | feuille | 8 |
| `3C` | — | entree nulle | — |
| `3E` | — | entree nulle | — |
| `40` | `IMG:7140` | operateur unaire | 0 |
| `42` | `IMG:6CC5` | operateur binaire | 0 |
| `44` | `IMG:6CCB` | operateur binaire | 0 |
| `46` | `IMG:6CD1` | operateur binaire | 0 |
| `48` | `IMG:6CD7` | operateur binaire | 0 |
| `4A` | `IMG:6CDF` | operateur binaire | 0 |
| `4C` | `IMG:6CED` | operateur binaire | 0 |
| `4E` | `IMG:6CFB` | operateur binaire | 0 |
| `50` | `IMG:6D09` | operateur binaire | 0 |
| `52` | `IMG:6D17` | operateur binaire | 0 |
| `54` | `IMG:6D25` | operateur binaire | 0 |
| `56` | `IMG:6D33` | operateur binaire | 0 |
| `58` | `IMG:6D39` | operateur binaire | 0 |
| `5A` | `IMG:6D41` | operateur binaire | 0 |
| `5C` | `IMG:6D53` | operateur binaire | 0 |
| `5E` | `IMG:6D67` | operateur binaire | 0 |
| `60` | `IMG:6D71` | operateur unaire | 0 |
| `62` | `IMG:6D74` | operateur unaire | 0 |
| `64` | `IMG:6D7B` | operateur unaire | 0 |
| `66` | `IMG:6D94` | operateur unaire | 0 |
| `68` | `IMG:6DA2` | operateur binaire | 0 |
| `6A` | `IMG:6DB4` | operateur unaire | 0 |
| `6C` | `IMG:6DC7` | operateur unaire | 0 |
| `6E` | `IMG:6DD6` | operateur unaire | 0 |
| `70` | `IMG:6DE2` | operateur unaire | 0 |
| `72` | `IMG:5854` | operateur unaire | 0 |
| `74` | `IMG:6DC8` | operateur unaire | 0 |

## Annexe C — Desassemblage des routines pivots

### La boucle d'interpretation — `IMG:026C4`

```
IMG:026C4  19 0c              sbb     word ptr [si], cx
IMG:026C6  00 8d 70 06        add     byte ptr [di + 0x670], cl
IMG:026CA  26 8b 46 f6        mov     ax, word ptr es:[bp - 0xa]
IMG:026CE  36 a3 56 0c        mov     word ptr ss:[0xc56], ax
IMG:026D2  e8 16 00           call    0x26eb
IMG:026D5  36 a1 56 0c        mov     ax, word ptr ss:[0xc56]
IMG:026D9  26 89 46 f6        mov     word ptr es:[bp - 0xa], ax
IMG:026DD  e8 b7 15           call    0x3c97
IMG:026E0  26 8a 46 fe        mov     al, byte ptr es:[bp - 2]
IMG:026E4  26 88 46 ff        mov     byte ptr es:[bp - 1], al
IMG:026E8  e9 47 ff           jmp     0x2632
IMG:026EB  2a e4              sub     ah, ah
IMG:026ED  ac                 lodsb   al, byte ptr [si]
IMG:026EE  03 c0              add     ax, ax
IMG:026F0  8b d8              mov     bx, ax
IMG:026F2  2e ff 97 24 00     call    word ptr cs:[bx + 0x24]
IMG:026F7  eb f2              jmp     0x26eb
IMG:026F9  c3                 ret     
IMG:026FA  c3                 ret     
IMG:026FB  c3                 ret     
IMG:026FC  c3                 ret     
IMG:026FD  c3                 ret     
```

### Le decodeur d'operandes — `IMG:0699E`

```
IMG:0699E  52                 push    dx
IMG:0699F  e8 04 00           call    0x69a6
IMG:069A2  8b ca              mov     cx, dx
IMG:069A4  5a                 pop     dx
IMG:069A5  c3                 ret     
IMG:069A6  bb 7c 27           mov     bx, 0x277c
IMG:069A9  8b ca              mov     cx, dx
IMG:069AB  2b c0              sub     ax, ax
IMG:069AD  ac                 lodsb   al, byte ptr [si]
IMG:069AE  8b f8              mov     di, ax
IMG:069B0  2e ff a5 f2 01     jmp     word ptr cs:[di + 0x1f2]
IMG:069B5  bb 7c 27           mov     bx, 0x277c
IMG:069B8  36 a1 58 0c        mov     ax, word ptr ss:[0xc58]
IMG:069BC  36 87 06 5a 0c     xchg    word ptr ss:[0xc5a], ax
IMG:069C1  36 a3 58 0c        mov     word ptr ss:[0xc58], ax
IMG:069C5  eb e4              jmp     0x69ab
IMG:069C7  ac                 lodsb   al, byte ptr [si]
IMG:069C8  98                 cwde    
```

### Modes feuilles 00 a 0E — `IMG:069C7`

```
IMG:069C7  ac                 lodsb   al, byte ptr [si]
IMG:069C8  98                 cwde    
IMG:069C9  8b d0              mov     dx, ax
IMG:069CB  c3                 ret     
IMG:069CC  ad                 lodsw   ax, word ptr [si]
IMG:069CD  8b d0              mov     dx, ax
IMG:069CF  c3                 ret     
IMG:069D0  06                 push    es
IMG:069D1  36 8b 3e 58 0c     mov     di, word ptr ss:[0xc58]
IMG:069D6  8c d0              mov     ax, ss
IMG:069D8  8e c0              mov     es, ax
IMG:069DA  fc                 cld     
IMG:069DB  ac                 lodsb   al, byte ptr [si]
IMG:069DC  aa                 stosb   byte ptr es:[di], al
IMG:069DD  84 c0              test    al, al
IMG:069DF  75 fa              jne     0x69db
IMG:069E1  07                 pop     es
IMG:069E2  c3                 ret     
IMG:069E3  ad                 lodsw   ax, word ptr [si]
IMG:069E4  8b f8              mov     di, ax
IMG:069E6  26 8a 03           mov     al, byte ptr es:[bp + di]
IMG:069E9  98                 cwde    
IMG:069EA  8b d0              mov     dx, ax
IMG:069EC  c3                 ret     
IMG:069ED  ad                 lodsw   ax, word ptr [si]
IMG:069EE  8b f8              mov     di, ax
IMG:069F0  26 8b 13           mov     dx, word ptr es:[bp + di]
IMG:069F3  c3                 ret     
IMG:069F4  06                 push    es
IMG:069F5  1e                 push    ds
IMG:069F6  53                 push    bx
IMG:069F7  ad                 lodsw   ax, word ptr [si]
IMG:069F8  8c c3              mov     bx, es
IMG:069FA  8e db              mov     ds, bx
IMG:069FC  56                 push    si
IMG:069FD  8b f5              mov     si, bp
IMG:069FF  03 f0              add     si, ax
IMG:06A01  36 8b 3e 58 0c     mov     di, word ptr ss:[0xc58]
IMG:06A06  8c d0              mov     ax, ss
IMG:06A08  8e c0              mov     es, ax
IMG:06A0A  fc                 cld     
IMG:06A0B  ac                 lodsb   al, byte ptr [si]
IMG:06A0C  aa                 stosb   byte ptr es:[di], al
IMG:06A0D  84 c0              test    al, al
IMG:06A0F  75 fa              jne     0x6a0b
IMG:06A11  5e                 pop     si
IMG:06A12  5b                 pop     bx
IMG:06A13  1f                 pop     ds
IMG:06A14  07                 pop     es
IMG:06A15  c3                 ret     
IMG:06A16  ad                 lodsw   ax, word ptr [si]
IMG:06A17  e8 14 02           call    0x6c2e
IMG:06A1A  8b f8              mov     di, ax
IMG:06A1C  26 8a 03           mov     al, byte ptr es:[bp + di]
IMG:06A1F  98                 cwde    
IMG:06A20  8b d0              mov     dx, ax
IMG:06A22  c3                 ret     
IMG:06A23  ad                 lodsw   ax, word ptr [si]
IMG:06A24  e8 34 02           call    0x6c5b
IMG:06A27  8b f8              mov     di, ax
IMG:06A29  26 8b 13           mov     dx, word ptr es:[bp + di]
IMG:06A2C  c3                 ret     
IMG:06A2D  06                 push    es
IMG:06A2E  1e                 push    ds
IMG:06A2F  53                 push    bx
IMG:06A30  ad                 lodsw   ax, word ptr [si]
IMG:06A31  e8 56 02           call    0x6c8a
IMG:06A34  8c c3              mov     bx, es
```

### Routines d'indexation de tableaux — `IMG:06C2E`

```
IMG:06C2E  51                 push    cx
IMG:06C2F  8b f8              mov     di, ax
IMG:06C31  26 8a 4b ff        mov     cl, byte ptr es:[bp + di - 1]
IMG:06C35  2a ed              sub     ch, ch
IMG:06C37  8d 7b fe           lea     di, [bp + di - 2]
IMG:06C3A  03 c2              add     ax, dx
IMG:06C3C  e3 1b              jcxz    0x6c59
IMG:06C3E  36 a3 0a 0b        mov     word ptr ss:[0xb0a], ax
IMG:06C42  36 8b 07           mov     ax, word ptr ss:[bx]
IMG:06C45  83 c3 02           add     bx, 2
IMG:06C48  83 ef 02           sub     di, 2
IMG:06C4B  26 f7 25           mul     word ptr es:[di]
IMG:06C4E  36 01 06 0a 0b     add     word ptr ss:[0xb0a], ax
IMG:06C53  e2 ed              loop    0x6c42
IMG:06C55  36 a1 0a 0b        mov     ax, word ptr ss:[0xb0a]
IMG:06C59  59                 pop     cx
IMG:06C5A  c3                 ret     
IMG:06C5B  51                 push    cx
IMG:06C5C  8b f8              mov     di, ax
IMG:06C5E  26 8a 4b ff        mov     cl, byte ptr es:[bp + di - 1]
IMG:06C62  2a ed              sub     ch, ch
IMG:06C64  8d 7b fe           lea     di, [bp + di - 2]
IMG:06C67  03 d2              add     dx, dx
IMG:06C69  03 c2              add     ax, dx
IMG:06C6B  e3 1b              jcxz    0x6c88
IMG:06C6D  36 a3 0a 0b        mov     word ptr ss:[0xb0a], ax
IMG:06C71  36 8b 07           mov     ax, word ptr ss:[bx]
IMG:06C74  83 c3 02           add     bx, 2
IMG:06C77  83 ef 02           sub     di, 2
IMG:06C7A  26 f7 25           mul     word ptr es:[di]
IMG:06C7D  36 01 06 0a 0b     add     word ptr ss:[0xb0a], ax
IMG:06C82  e2 ed              loop    0x6c71
IMG:06C84  36 a1 0a 0b        mov     ax, word ptr ss:[0xb0a]
IMG:06C88  59                 pop     cx
IMG:06C89  c3                 ret     
IMG:06C8A  51                 push    cx
IMG:06C8B  8b f8              mov     di, ax
```

### Operateurs binaires, modes 42 a 4C — `IMG:06CC5`

```
IMG:06CC5  e8 e1 fc           call    0x69a9
IMG:06CC8  23 d1              and     dx, cx
IMG:06CCA  c3                 ret     
IMG:06CCB  e8 db fc           call    0x69a9
IMG:06CCE  0b d1              or      dx, cx
IMG:06CD0  c3                 ret     
IMG:06CD1  e8 d5 fc           call    0x69a9
IMG:06CD4  33 d1              xor     dx, cx
IMG:06CD6  c3                 ret     
IMG:06CD7  e8 cf fc           call    0x69a9
IMG:06CDA  33 d1              xor     dx, cx
IMG:06CDC  f7 d2              not     dx
IMG:06CDE  c3                 ret     
IMG:06CDF  e8 c7 fc           call    0x69a9
IMG:06CE2  3b d1              cmp     dx, cx
IMG:06CE4  74 03              je      0x6ce9
IMG:06CE6  2b d2              sub     dx, dx
IMG:06CE8  c3                 ret     
IMG:06CE9  ba ff ff           mov     dx, 0xffff
IMG:06CEC  c3                 ret     
IMG:06CED  e8 b9 fc           call    0x69a9
IMG:06CF0  3b d1              cmp     dx, cx
IMG:06CF2  75 03              jne     0x6cf7
IMG:06CF4  2b d2              sub     dx, dx
IMG:06CF6  c3                 ret     
IMG:06CF7  ba ff ff           mov     dx, 0xffff
IMG:06CFA  c3                 ret     
IMG:06CFB  e8 ab fc           call    0x69a9
IMG:06CFE  3b ca              cmp     cx, dx
IMG:06D00  7e 03              jle     0x6d05
IMG:06D02  2b d2              sub     dx, dx
IMG:06D04  c3                 ret     
IMG:06D05  ba ff ff           mov     dx, 0xffff
IMG:06D08  c3                 ret     
IMG:06D09  e8 9d fc           call    0x69a9
IMG:06D0C  3b ca              cmp     cx, dx
IMG:06D0E  7d 03              jge     0x6d13
IMG:06D10  2b d2              sub     dx, dx
IMG:06D12  c3                 ret     
```

### Operateurs unaires, modes 60 et 62 — `IMG:06D71`

```
IMG:06D71  f7 da              neg     dx
IMG:06D73  c3                 ret     
IMG:06D74  85 d2              test    dx, dx
IMG:06D76  79 02              jns     0x6d7a
IMG:06D78  f7 da              neg     dx
IMG:06D7A  c3                 ret     
IMG:06D7B  36 a1 4e 0c        mov     ax, word ptr ss:[0xc4e]
IMG:06D7F  e8 07 00           call    0x6d89
IMG:06D82  36 a3 4e 0c        mov     word ptr ss:[0xc4e], ax
IMG:06D86  f7 e2              mul     dx
IMG:06D88  c3                 ret     
IMG:06D89  52                 push    dx
IMG:06D8A  ba b7 7a           mov     dx, 0x7ab7
IMG:06D8D  f7 e2              mul     dx
```

### Depaquetage de START.EXE : extraction d'un bit — `IMG:0A7E3`

```
IMG:0A7E3  d1 ed              shr     bp, 1
IMG:0A7E5  fe ca              dec     dl
IMG:0A7E7  75 05              jne     0xa7ee
IMG:0A7E9  ad                 lodsw   ax, word ptr [si]
IMG:0A7EA  8b e8              mov     bp, ax
IMG:0A7EC  b2 10              mov     dl, 0x10
IMG:0A7EE  c3                 ret     
IMG:0A7EF  e8 f1 ff           call    0xa7e3
IMG:0A7F2  d0 d7              rcl     bh, 1
IMG:0A7F4  e8 ec ff           call    0xa7e3
IMG:0A7F7  72 14              jb      0xa80d
IMG:0A7F9  b6 02              mov     dh, 2
IMG:0A7FB  b1 03              mov     cl, 3
IMG:0A7FD  e8 e3 ff           call    0xa7e3
IMG:0A800  72 09              jb      0xa80b
IMG:0A802  e8 de ff           call    0xa7e3
IMG:0A805  d0 d7              rcl     bh, 1
IMG:0A807  d0 e6              shl     dh, 1
IMG:0A809  e2 f2              loop    0xa7fd
IMG:0A80B  2a fe              sub     bh, dh
IMG:0A80D  b6 02              mov     dh, 2
IMG:0A80F  b1 04              mov     cl, 4
IMG:0A811  fe c6              inc     dh
IMG:0A813  e8 cd ff           call    0xa7e3
IMG:0A816  72 10              jb      0xa828
IMG:0A818  e2 f7              loop    0xa811
IMG:0A81A  e8 c6 ff           call    0xa7e3
IMG:0A81D  73 0d              jae     0xa82c
IMG:0A81F  fe c6              inc     dh
```

### Chargement d'un fichier .IO — `IMG:078F9`

```
IMG:078F9  36 83 3e 04 0b 00  cmp     word ptr ss:[0xb04], 0
IMG:078FF  75 03              jne     0x7904
IMG:07901  e9 b8 fd           jmp     0x76bc
IMG:07904  36 a1 04 0b        mov     ax, word ptr ss:[0xb04]
IMG:07908  52                 push    dx
IMG:07909  e8 fa 07           call    0x8106
IMG:0790C  75 02              jne     0x7910
IMG:0790E  5a                 pop     dx
IMG:0790F  c3                 ret     
IMG:07910  5a                 pop     dx
IMG:07911  b9 06 00           mov     cx, 6
IMG:07914  b8 02 00           mov     ax, 2
IMG:07917  e8 7d a6           call    0x1f97
IMG:0791A  8c d0              mov     ax, ss
IMG:0791C  8e d8              mov     ds, ax
IMG:0791E  ba 80 24           mov     dx, 0x2480
IMG:07921  e8 09 a8           call    0x212d
IMG:07924  36 83 3e 84 24 00  cmp     word ptr ss:[0x2484], 0
IMG:0792A  75 03              jne     0x792f
IMG:0792C  e9 a0 fd           jmp     0x76cf
IMG:0792F  36 a1 ca 0b        mov     ax, word ptr ss:[0xbca]
IMG:07933  8e d8              mov     ds, ax
IMG:07935  36 8b 16 c8 0b     mov     dx, word ptr ss:[0xbc8]
IMG:0793A  36 a1 82 24        mov     ax, word ptr ss:[0x2482]
IMG:0793E  36 8b 0e 80 24     mov     cx, word ptr ss:[0x2480]
IMG:07943  80 e4 fe           and     ah, 0xfe
IMG:07946  36 88 26 57 0b     mov     byte ptr ss:[0xb57], ah
IMG:0794B  36 80 3e 57 0b 00  cmp     byte ptr ss:[0xb57], 0
IMG:07951  79 12              jns     0x7965
IMG:07953  25 ff 00           and     ax, 0xff
IMG:07956  83 e9 06           sub     cx, 6
IMG:07959  e8 8d 00           call    0x79e9
IMG:0795C  36 c6 06 4a 0c 01  mov     byte ptr ss:[0xc4a], 1
IMG:07962  eb 11              jmp     0x7975
IMG:07964  90                 nop     
IMG:07965  83 e9 06           sub     cx, 6
IMG:07968  1e                 push    ds
IMG:07969  52                 push    dx
IMG:0796A  e8 38 00           call    0x79a5
IMG:0796D  8c d8              mov     ax, ds
IMG:0796F  5a                 pop     dx
IMG:07970  1f                 pop     ds
IMG:07971  36 a3 14 0b        mov     word ptr ss:[0xb14], ax
IMG:07975  e8 3d a7           call    0x20b5
IMG:07978  e8 8a 07           call    0x8105
IMG:0797B  53                 push    bx
IMG:0797C  8b da              mov     bx, dx
IMG:0797E  8b 07              mov     ax, word ptr [bx]
IMG:07980  5b                 pop     bx
```

### Codec .IO : amorcage et table de largeurs — `IMG:07B85`

```
IMG:07B85  fc                 cld     
IMG:07B86  36 89 3e 1a 0b     mov     word ptr ss:[0xb1a], di
IMG:07B8B  36 c4 06 5a 0b     les     ax, ptr ss:[0xb5a]
IMG:07B90  05 40 1f           add     ax, 0x1f40
IMG:07B93  36 a3 3a 0b        mov     word ptr ss:[0xb3a], ax
IMG:07B97  8b f2              mov     si, dx
IMG:07B99  50                 push    ax
IMG:07B9A  53                 push    bx
IMG:07B9B  51                 push    cx
IMG:07B9C  52                 push    dx
IMG:07B9D  57                 push    di
IMG:07B9E  56                 push    si
IMG:07B9F  1e                 push    ds
IMG:07BA0  06                 push    es
IMG:07BA1  55                 push    bp
IMG:07BA2  8c c2              mov     dx, es
IMG:07BA4  8e da              mov     ds, dx
IMG:07BA6  36 c4 16 5a 0b     les     dx, ptr ss:[0xb5a]
IMG:07BAB  b9 40 1f           mov     cx, 0x1f40
IMG:07BAE  e8 7c a5           call    0x212d
IMG:07BB1  5d                 pop     bp
IMG:07BB2  07                 pop     es
IMG:07BB3  1f                 pop     ds
IMG:07BB4  5e                 pop     si
IMG:07BB5  5f                 pop     di
IMG:07BB6  5a                 pop     dx
IMG:07BB7  59                 pop     cx
IMG:07BB8  5b                 pop     bx
IMG:07BB9  58                 pop     ax
IMG:07BBA  36 c4 3e 5a 0b     les     di, ptr ss:[0xb5a]
IMG:07BBF  bd b7 7c           mov     bp, 0x7cb7
IMG:07BC2  26 8b 05           mov     ax, word ptr es:[di]
IMG:07BC5  2e 89 46 00        mov     word ptr cs:[bp], ax
IMG:07BC9  26 8b 45 02        mov     ax, word ptr es:[di + 2]
IMG:07BCD  2e 89 46 02        mov     word ptr cs:[bp + 2], ax
IMG:07BD1  26 8b 45 04        mov     ax, word ptr es:[di + 4]
IMG:07BD5  2e 89 46 04        mov     word ptr cs:[bp + 4], ax
IMG:07BD9  26 8b 45 06        mov     ax, word ptr es:[di + 6]
IMG:07BDD  2e 89 46 06        mov     word ptr cs:[bp + 6], ax
IMG:07BE1  83 c7 08           add     di, 8
IMG:07BE4  b5 00              mov     ch, 0
IMG:07BE6  e8 d6 00           call    0x7cbf
IMG:07BE9  75 03              jne     0x7bee
IMG:07BEB  e9 c3 00           jmp     0x7cb1
IMG:07BEE  b1 01              mov     cl, 1
IMG:07BF0  e8 f8 00           call    0x7ceb
IMG:07BF3  85 c0              test    ax, ax
```

### Codec .IO : fin de flux et lecture des bits — `IMG:07CBF`

```
IMG:07CBF  8c d8              mov     ax, ds
IMG:07CC1  8b d6              mov     dx, si
IMG:07CC3  d1 ea              shr     dx, 1
IMG:07CC5  d1 ea              shr     dx, 1
IMG:07CC7  d1 ea              shr     dx, 1
IMG:07CC9  d1 ea              shr     dx, 1
IMG:07CCB  03 c2              add     ax, dx
IMG:07CCD  2e 3b 06 e7 79     cmp     ax, word ptr cs:[0x79e7]
IMG:07CD2  72 11              jb      0x7ce5
IMG:07CD4  77 0c              ja      0x7ce2
IMG:07CD6  8b c6              mov     ax, si
IMG:07CD8  25 0f 00           and     ax, 0xf
IMG:07CDB  36 3b 06 1a 0b     cmp     ax, word ptr ss:[0xb1a]
IMG:07CE0  72 03              jb      0x7ce5
IMG:07CE2  3b c0              cmp     ax, ax
IMG:07CE4  c3                 ret     
IMG:07CE5  83 fc 01           cmp     sp, 1
IMG:07CE8  c3                 ret     
IMG:07CE9  b1 03              mov     cl, 3
IMG:07CEB  2b c0              sub     ax, ax
IMG:07CED  84 ed              test    ch, ch
IMG:07CEF  74 19              je      0x7d0a
IMG:07CF1  2a e9              sub     ch, cl
IMG:07CF3  78 09              js      0x7cfe
IMG:07CF5  d1 d3              rcl     bx, 1
IMG:07CF7  d1 d0              rcl     ax, 1
IMG:07CF9  fe c9              dec     cl
IMG:07CFB  75 f8              jne     0x7cf5
IMG:07CFD  c3                 ret     
IMG:07CFE  02 e9              add     ch, cl
IMG:07D00  2a cd              sub     cl, ch
IMG:07D02  d1 d3              rcl     bx, 1
IMG:07D04  d1 d0              rcl     ax, 1
IMG:07D06  fe cd              dec     ch
IMG:07D08  75 f8              jne     0x7d02
IMG:07D0A  36 3b 3e 3a 0b     cmp     di, word ptr ss:[0xb3a]
IMG:07D0F  7d 15              jge     0x7d26
IMG:07D11  26 8b 1d           mov     bx, word ptr es:[di]
IMG:07D14  86 fb              xchg    bl, bh
IMG:07D16  83 c7 02           add     di, 2
IMG:07D19  b5 10              mov     ch, 0x10
IMG:07D1B  2a e9              sub     ch, cl
IMG:07D1D  d1 d3              rcl     bx, 1
IMG:07D1F  d1 d0              rcl     ax, 1
IMG:07D21  fe c9              dec     cl
IMG:07D23  75 f8              jne     0x7d1d
IMG:07D25  c3                 ret     
IMG:07D26  50                 push    ax
```

