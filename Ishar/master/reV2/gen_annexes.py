#!/usr/bin/env python3
"""Genere les annexes exhaustives de FINDINGS.md.

  Annexe A : les 231 opcodes de la VM
  Annexe B : les 59 modes du decodeur d'operandes
  Annexe C : desassemblage des routines pivots

Sortie : out/ANNEXES.md, a concatener a FINDINGS.md.
"""
import json
from collections import Counter
from capstone import *

U = open("out/START.unpacked.bin", "rb").read()
# Le stub et le decompresseur n'existent que dans le fichier packe : les lire
# dans l'image depaquetee donne des donnees desassemblees comme du code.
PACKE = open("START.EXE", "rb").read()[0x20:]
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

word = lambda o: U[o] | (U[o + 1] << 8)
# La table des modes du decodeur occupe 0x01F2..0x0267 (lu dans IMG:69B0) : la
# table des opcodes ne peut pas depasser 0x01F2, soit 231 entrees. Voir §17.
NB = (0x01F2 - 0x0024) // 2
TBL = [word(0x0024 + 2 * i) for i in range(NB)]
MODES = list(range(0, 0x76, 2))
ENT = {m: word(0x01F2 + m) for m in MODES}
RES = json.load(open("out/opcode_operands.json"))

INVAL = Counter(TBL).most_common(1)[0][0]
out = []
W = out.append


def dis(a, n, titre, src=None):
    W(f"### {titre}\n")
    W("```")
    for i in md.disasm((U if src is None else src)[a:a + n], a):
        W(f"IMG:{i.address:05X}  {' '.join(f'{b:02x}' for b in i.bytes):<18} "
          f"{i.mnemonic:<7} {i.op_str}")
    W("```\n")


# ---------------------------------------------------------------- Annexe A
W("## Annexe A — Les 231 opcodes de la machine virtuelle\n")
W("Table de dispatch `IMG:0x0024`, indexee par `opcode * 2`"
  " (boucle `IMG:026EB`). Elle s'arrete a `0x01F1` : les mots suivants"
  " appartiennent a la table des modes du decodeur d'operandes (§17).\n")
W("`operandes` = nombre d'appels au decodeur `IMG:69A6` / `IMG:699E` /"
  " `IMG:69A9` sur les chemins allant de l'entree du gestionnaire a sa"
  " sortie. `octets directs` = octets lus dans le flux par le gestionnaire"
  " lui-meme (`lodsb`, `lodsw`, `inc si`), hors decodeur.\n")
W("| op | gestionnaire | operandes | octets directs | remarque |")
W("|---|---|---|---|---|")
for op in range(NB):
    r = RES[str(op)]
    a = r["handler"]
    if a == INVAL:
        W(f"| `{op:02X}` | `IMG:{a:04X}` | — | — | entree inutilisee (`ret` nu) |")
        continue
    ops, nb = r["operandes"], r["octets_directs"]
    so = str(ops[0]) if len(ops) == 1 else " ou ".join(map(str, ops))
    sb = str(nb[0]) if len(nb) == 1 else " ou ".join(map(str, nb))
    rem = ""
    if len(ops) > 1:
        rem = "**conditionnel** : depend d'une valeur d'execution"
    elif r["note"]:
        rem = r["note"]
    W(f"| `{op:02X}` | `IMG:{a:04X}` | {so} | {sb} | {rem} |")
W("")

# ---------------------------------------------------------------- Annexe B
NATURE = {}
addrs = sorted({a for a in ENT.values() if a})
ext = {a: (addrs[i + 1] if i + 1 < len(addrs) else a + 0x30)
       for i, a in enumerate(addrs)}
DEC = ("0x69a6", "0x69a9", "0x699e")
for m in MODES:
    a = ENT[m]
    if not a:
        NATURE[m] = ("entree nulle", "—")
        continue
    seq = list(md.disasm(U[a:min(ext[a], a + 0x40)], a))
    rec = any(i.mnemonic == "call" and i.op_str in DEC for i in seq)
    det, n, var, last = False, 0, False, None
    for i in seq:
        mn, o = i.mnemonic, i.op_str
        if mn == "push" and o == "si":
            det = True
        elif mn == "pop" and o == "si":
            det = False
        elif det:
            continue
        elif mn == "lodsb":
            n += 1
            last = i.address
        elif mn == "lodsw":
            n += 2
            last = i.address
        elif mn == "inc" and o == "si":
            n += 1
        elif (mn == "jne" and o.startswith("0x") and last is not None
              and int(o, 16) <= last):
            var = True
    nat = ("operateur binaire" if rec
           else ("feuille" if (n or var) else "operateur unaire"))
    NATURE[m] = (nat, "variable" if var else str(n))

W("## Annexe B — Les 59 modes du decodeur d'operandes\n")
W("Table `IMG:0x01F2`, indexee par l'octet de mode **non double** : les octets"
  " de mode sont donc pairs. Bornee par la table suivante, `IMG:0x0268`.\n")
W("| mode | gestionnaire | nature | octets de flux |")
W("|---|---|---|---|")
for m in MODES:
    a = ENT[m]
    nat, n = NATURE[m]
    W(f"| `{m:02X}` | {f'`IMG:{a:04X}`' if a else '—'} | {nat} | {n} |")
W("")

# ---------------------------------------------------------------- Annexe C
W("## Annexe C — Desassemblage des routines pivots\n")
dis(0x026C4, 0x3A, "La boucle d'interpretation — `IMG:026C4`")
dis(0x0699E, 0x2C, "Le decodeur d'operandes — `IMG:0699E`")
dis(0x069C7, 0x70, "Modes feuilles 00 a 0E — `IMG:069C7`")
dis(0x06C2E, 0x60, "Routines d'indexation de tableaux — `IMG:06C2E`")
dis(0x06CC5, 0x50, "Operateurs binaires, modes 42 a 4C — `IMG:06CC5`")
dis(0x06D71, 0x20, "Operateurs unaires, modes 60 et 62 — `IMG:06D71`")
dis(0x0A7E3, 0x40, "Depaquetage de START.EXE : extraction d'un bit — `IMG:0A7E3`",
    src=PACKE)
dis(0x078F9, 0x88, "Chargement d'un fichier .IO — `IMG:078F9`")
dis(0x07B85, 0x70, "Codec .IO : amorcage et table de largeurs — `IMG:07B85`")
dis(0x07CBF, 0x68, "Codec .IO : fin de flux et lecture des bits — `IMG:07CBF`")

open("out/ANNEXES.md", "w").write("\n".join(out) + "\n")
print(f"-> out/ANNEXES.md  ({len(out)} lignes)")
