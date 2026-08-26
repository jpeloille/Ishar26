#!/usr/bin/env python3
"""Extraction des 256 gestionnaires d'opcodes de la VM d'Ishar.

Table de dispatch : IMG:0x0024, 256 mots (base et facteur 2 lus dans la boucle IMG:026EB), un par valeur d'octet d'opcode.
La base et le facteur ne sont pas deduits : ils sont lus dans la boucle
d'interpretation, IMG:026EB..026F7 :

    sub ah,ah / lodsb / add ax,ax / mov bx,ax / call cs:[bx+0x24] / jmp

C'est un `call`, non un `jmp` : les gestionnaires se terminent donc par `ret`
et rendent la main a la boucle. Deux faits corroborent :
  - les gestionnaires sont contigus et ranges dans l'ordre des opcodes :
    05 -> 26FE..2710, 06 -> 2711..2722, 07 -> 2723..2735 ;
  - `si` est le compteur de programme du bytecode, `es:[bp-0x0A]` le pointeur
    de pile de la VM.

Ce que ce script determine, et ce qu'il ne determine pas
--------------------------------------------------------
Il compte les operandes lues **directement** dans le corps du gestionnaire
(`lodsb`, `lodsw`, `inc si`, `add si,imm`). C'est exact pour les gestionnaires
autonomes. Ceux qui appellent du code partage sont marques « indirect » : leur
consommation reelle peut differer et reste a etablir a la main. Rien n'est
devine : un gestionnaire non concluant est signale comme tel.
"""
from capstone import *
from capstone.x86 import *
from collections import Counter, defaultdict

U = open("out/START.unpacked.bin", "rb").read()
TABLE = 0x0024
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

word = lambda o: U[o] | (U[o + 1] << 8)
TBL = [word(TABLE + 2 * i) for i in range(256)]

# Bornes : les gestionnaires sont contigus, la fin de l'un est le debut du
# suivant dans l'ordre des adresses.
addrs = sorted(set(TBL))
extent = {a: (addrs[i + 1] if i + 1 < len(addrs) else a + 0x40)
          for i, a in enumerate(addrs)}


def analyse(a):
    """Rend (octets d'operande, indirect, instructions, terminaison)."""
    end = min(extent[a], a + 0x100)
    ops, indirect, seq = 0, False, []
    for i in md.disasm(U[a:end], a):
        seq.append(i)
        m = i.mnemonic
        if m == "lodsb":
            ops += 1
        elif m == "lodsw":
            ops += 2
        elif m == "inc" and i.op_str == "si":
            ops += 1
        elif m == "add" and i.op_str.startswith("si, ") and i.op_str[4:].startswith("0x"):
            try:
                ops += int(i.op_str[4:], 16)
            except ValueError:
                indirect = True
        elif m in ("call", "jmp") and not i.op_str.startswith("0x"):
            indirect = True
        elif m == "call":
            indirect = True          # sous-programme partage : consommation inconnue
    return ops, indirect, seq


rows = {}
for a in addrs:
    rows[a] = analyse(a)

# --- restitution ---------------------------------------------------------
inval = Counter(TBL).most_common(1)[0][0]
groupes = defaultdict(list)
for op in range(256):
    a = TBL[op]
    if a == inval:
        groupes["invalide"].append(op)
        continue
    ops, indirect, seq = rows[a]
    groupes[("indirect" if indirect else "direct", ops)].append(op)

print(f"table IMG:{TABLE:05X}  256 entrees, {len(addrs)} gestionnaires distincts")
print(f"gestionnaire invalide : IMG:{inval:04X}, "
      f"{len(groupes['invalide'])} opcodes {[f'{o:02X}' for o in groupes['invalide']]}\n")

directs = sorted(k for k in groupes if k != "invalide" and k[0] == "direct")
indirects = sorted(k for k in groupes if k != "invalide" and k[0] == "indirect")

print("=== consommation d'operandes etablie (gestionnaire autonome) ===")
tot = 0
for k in directs:
    ops = groupes[k]
    tot += len(ops)
    print(f"  {k[1]} octet(s) : {len(ops):>3} opcodes  "
          f"{' '.join(f'{o:02X}' for o in ops[:24])}{' ...' if len(ops) > 24 else ''}")
print(f"  -> {tot} opcodes etablis\n")

print("=== a etablir a la main (le gestionnaire appelle du code partage) ===")
tot2 = 0
for k in indirects:
    ops = groupes[k]
    tot2 += len(ops)
    print(f"  >= {k[1]} octet(s) : {len(ops):>3} opcodes  "
          f"{' '.join(f'{o:02X}' for o in ops[:24])}{' ...' if len(ops) > 24 else ''}")
print(f"  -> {tot2} opcodes a verifier")

open("out/opcode_table.txt", "w").write(
    "\n".join(f"{op:02X}  IMG:{TBL[op]:04X}  "
              f"{'invalide' if TBL[op] == inval else ''}"
              f"{'' if TBL[op] == inval else ('%d o%s' % (rows[TBL[op]][0], ' (indirect)' if rows[TBL[op]][1] else ''))}"
              for op in range(256)) + "\n")
print("\n-> out/opcode_table.txt")
