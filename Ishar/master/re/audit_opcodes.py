#!/usr/bin/env python3
"""Audit des gabarits d'opcodes : ce que consomme vraiment chaque gestionnaire.

Le generateur `gen_shapes.py` compte les lectures du flux (`lodsb`/`lodsw`) et
les appels au decodeur d'operandes, mais il ne suit pas les sauts de queue. Deux
familles lui echappent :

  * les gestionnaires qui finissent par `jmp 0x291B` — l'octet de **destination**
    (ou ranger le resultat) est alors oublie ;
  * les operandes **transitifs** — `op_DE` appelle IMG:2D80, qui appelle le
    decodeur.

Ce script suit le flot lineaire depuis chaque gestionnaire, entre dans les
appels courts et suit les `jmp` directs, et resume la consommation. A comparer
avec Vm/OpcodeTable.cs.
"""
from capstone import *
from capstone.x86 import X86_OP_IMM

U = open("out/START.unpacked.bin", "rb").read()
mot = lambda o: U[o] | (U[o + 1] << 8)
TBL = [mot(0x0024 + 2 * i) for i in range(256)]

md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

DECODEUR = {0x69A6, 0x699E, 0x69A9, 0x69B5, 0x69AB, 0x69B8}
DESTINATION = {0x291B, 0x2943}


def suivre(depart, budget=400):
    """Le flot lineaire depuis `depart`, sauts directs et appels courts inclus."""
    consomme = []
    vus = set()
    pile = [depart]
    pc = depart
    n = 0
    while n < budget:
        n += 1
        g = list(md.disasm(U[pc:pc + 16], pc))
        if not g:
            break
        i = g[0]
        if i.address in vus:
            consomme.append("boucle")
            break
        vus.add(i.address)

        cible = i.operands[0].imm if i.operands and i.operands[0].type == X86_OP_IMM else None

        if i.mnemonic == "call" and cible is not None:
            if cible in DECODEUR:
                consomme.append("o")
            elif cible in DESTINATION:
                consomme.append("dest")
            elif len(pile) < 4:
                # Un appel court peut porter la consommation (operande transitif).
                sous = suivre(cible, 60)
                consomme += [c for c in sous if c in ("o", "dest") or c.startswith("d")]
        elif i.mnemonic in ("lodsb", "lodsw"):
            consomme.append("d1" if i.mnemonic == "lodsb" else "d2")
        elif i.mnemonic == "jmp" and cible is not None:
            if cible in DESTINATION:
                consomme.append("dest")
                break
            if cible in DECODEUR:
                consomme.append("o")
                break
            pc = cible
            continue
        elif i.mnemonic in ("ret", "retf"):
            break
        pc += i.size
    return consomme


def resume(seq):
    return ",".join(seq) if seq else "-"


if __name__ == "__main__":
    import re
    src = open("../../Vm/OpcodeTable.cs", encoding="utf-8").read()
    table = dict()
    for m in re.finditer(r"new\((0x[0-9A-Fa-f]{4}), (\d+), (\d+), OpcodeKind\.(\w+), \"([^\"]*)\"\)", src):
        table.setdefault(int(m.group(1), 16), []).append(m.group(5))

    ecarts = 0
    for op in range(256):
        h = TBL[op]
        vrai = suivre(h)
        nb_o = vrai.count("o")
        dest = "dest" in vrai
        gabarit = table.get(h, ["?"])[0]
        nb_gab = gabarit.count("o")
        # Le gabarit genere ne connait pas les destinations.
        if dest or nb_o != nb_gab:
            ecarts += 1
            print(f"op_{op:02X} IMG:{h:04X}  genere « {gabarit} »"
                  f"  reel « {resume(vrai)} »"
                  f"{'  <- DESTINATION oubliee' if dest else ''}")
    print(f"\n{ecarts} opcode(s) en ecart sur 256")
