## Annexe A — Les 256 opcodes de la machine virtuelle

Table de dispatch `IMG:0x0024`, indexee par `opcode * 2` (boucle `IMG:026EB`).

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
| `2A` | `IMG:2AFC` | 0 | 0 |  |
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
| `45` | `IMG:2DBD` | 0 | 3 |  |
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
| `70` | `IMG:637F` | 0 ou 1 | 0 ou 3 | **conditionnel** : depend d'une valeur d'execution |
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
| `B7` | `IMG:2A5E` | 0 | 0 |  |
| `B8` | `IMG:2A85` | 1 | 0 |  |
| `B9` | `IMG:2A78` | 0 | 0 |  |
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
| `DA` | `IMG:6DAA` | 0 | 0 |  |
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
| `E7` | `IMG:69C7` | 0 | 1 |  |
| `E8` | `IMG:69CC` | 0 | 2 |  |
| `E9` | `IMG:69D0` | 0 | 1 |  |
| `EA` | `IMG:69E3` | 0 | 2 |  |
| `EB` | `IMG:69ED` | 0 | 2 |  |
| `EC` | `IMG:69F4` | 0 | 3 |  |
| `ED` | `IMG:6A2D` | 0 | 3 |  |
| `EE` | `IMG:6A16` | 0 | 2 |  |
| `EF` | `IMG:6A23` | 0 | 2 |  |
| `F0` | `IMG:6A52` | 0 | 1 |  |
| `F1` | `IMG:6A5E` | 0 | 1 |  |
| `F2` | `IMG:6A67` | 0 | 2 |  |
| `F3` | `IMG:6AA6` | 0 | 2 |  |
| `F4` | `IMG:6A8B` | 0 | 1 |  |
| `F5` | `IMG:6A9A` | 0 | 1 |  |
| `F6` | `IMG:6ACD` | 0 | 2 |  |
| `F7` | `IMG:6ADC` | 0 | 2 |  |
| `F8` | `IMG:6AE8` | 0 | 3 |  |
| `F9` | `IMG:6B32` | 0 | 3 |  |
| `FA` | `IMG:6B0B` | 0 | 2 |  |
| `FB` | `IMG:6B20` | 0 | 2 |  |
| `FC` | `IMG:6B5C` | 0 | 4 |  |
| `FD` | `IMG:6B74` | 0 | 4 |  |
| `FE` | `IMG:6B89` | 0 | 5 |  |
| `FF` | `IMG:6BF6` | 0 | 5 |  |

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
IMG:0A7E3  00 f8              add     al, bh
IMG:0A7E5  c3                 ret     
IMG:0A7E6  c3                 ret     
IMG:0A7E7  60                 pushaw  
IMG:0A7E8  1e                 push    ds
IMG:0A7E9  06                 push    es
IMG:0A7EA  ba 34 12           mov     dx, 0x1234
IMG:0A7ED  2e a0 08 14        mov     al, byte ptr cs:[0x1408]
IMG:0A7F1  ee                 out     dx, al
IMG:0A7F2  1e                 push    ds
IMG:0A7F3  06                 push    es
IMG:0A7F4  8c c8              mov     ax, cs
IMG:0A7F6  8e d8              mov     ds, ax
IMG:0A7F8  8e c0              mov     es, ax
IMG:0A7FA  f3 a4              rep movsb byte ptr es:[di], byte ptr [si]
IMG:0A7FC  07                 pop     es
IMG:0A7FD  1f                 pop     ds
IMG:0A7FE  c3                 ret     
IMG:0A7FF  06                 push    es
IMG:0A800  00 00              add     byte ptr [bx + si], al
IMG:0A802  00 00              add     byte ptr [bx + si], al
IMG:0A804  00 00              add     byte ptr [bx + si], al
IMG:0A806  ff 00              inc     word ptr [bx + si]
IMG:0A808  00 00              add     byte ptr [bx + si], al
IMG:0A80A  00 00              add     byte ptr [bx + si], al
IMG:0A80C  00 00              add     byte ptr [bx + si], al
IMG:0A80E  00 00              add     byte ptr [bx + si], al
IMG:0A810  00 00              add     byte ptr [bx + si], al
IMG:0A812  00 00              add     byte ptr [bx + si], al
IMG:0A814  00 00              add     byte ptr [bx + si], al
IMG:0A816  00 00              add     byte ptr [bx + si], al
IMG:0A818  00 00              add     byte ptr [bx + si], al
IMG:0A81A  05 06 07           add     ax, 0x706
IMG:0A81D  08 0a              or      byte ptr [bp + si], cl
IMG:0A81F  0b 0d              or      cx, word ptr [di]
IMG:0A821  10 13              adc     byte ptr [bp + di], dl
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

