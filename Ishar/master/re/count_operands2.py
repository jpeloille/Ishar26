#!/usr/bin/env python3
"""Comptage des operandes de chaque opcode de la VM d'Ishar.

Un opcode consomme un operande chaque fois que son gestionnaire appelle le
decodeur (IMG:69A6, IMG:699E) ou son point d'entree recursif (IMG:69A9).

Le comptage n'est pas un simple denombrement d'appels : un gestionnaire peut
n'appeler le decodeur que sur une branche. On construit donc le graphe de flot
du gestionnaire, on enumere les chemins de l'entree jusqu'a chaque `ret`, et on
compare les comptes. S'ils coincident, le nombre d'operandes est **etabli** ;
sinon il est **conditionnel** et signale comme tel.

Bornes des gestionnaires : ils sont contigus et ranges dans l'ordre des
adresses, la fin de l'un est le debut du suivant (voir FINDINGS.md §11).
"""
import json
import re as _re

_ADD_SI = _re.compile(r"^si, (0x[0-9a-fA-F]+|[0-9]+)$")
import sys
from capstone import *

U = open("out/START.unpacked.bin", "rb").read()
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

TABLE = 0x0024
word = lambda o: U[o] | (U[o + 1] << 8)
TBL = [word(TABLE + 2 * i) for i in range(256)]

DECODEURS = {0x69A6, 0x699E, 0x69A9, 0x69AB, 0x69B5, 0x69B8}

addrs = sorted(set(TBL))
extent = {a: (addrs[i + 1] if i + 1 < len(addrs) else a + 0x60)
          for i, a in enumerate(addrs)}

COND = {"je", "jne", "jz", "jnz", "jb", "jae", "ja", "jbe", "jl", "jge",
        "jg", "jle", "js", "jns", "jo", "jno", "jp", "jnp", "jcxz",
        "loop", "loope", "loopne"}
FIN = {"ret", "retf", "iret"}

# Atteindre la boucle d'interpretation ou l'ordonnanceur equivaut a sortir du
# gestionnaire. Sans cela, le `lodsb` de IMG:026ED -- qui lit l'octet d'opcode
# SUIVANT -- serait compte comme un octet direct du gestionnaire courant, et
# tout gestionnaire finissant par un saut vers la boucle gagnerait un octet
# fantome.
SORTIES = {0x26EB, 0x26F7, 0x2632, 0x264C, 0x26E8}


_cache = {}


def une(pc):
    """Decode une instruction a n'importe quelle adresse de l'image.

    Les gestionnaires ne sont pas des blocs clos : beaucoup se terminent par un
    `jmp` vers du code partage, sautent dans le gestionnaire voisin, ou
    enjambent le suivant (opcodes 1F, 21, 30, 32...). Borner le decodage a
    l'etendue du gestionnaire coupait les chemins avant tout `ret`.
    """
    if pc not in _cache:
        seq = list(md.disasm(U[pc:pc + 16], pc))
        _cache[pc] = seq[0] if seq else None
    return _cache[pc]


def parcours(a):
    """Rend (comptes distincts d'appels au decodeur, octets lus directement).

    Enumere les chemins entree -> sortie en suivant le flot sans borne. Les
    boucles sont coupees : on ne repasse pas deux fois par la meme instruction
    sur un meme chemin.
    """
    comptes, directs = set(), set()
    pile = [(a, 0, 0, frozenset())]
    coupe = False
    vus_total = 0

    while pile:
        if vus_total > 40000:
            coupe = True
            break
        pc, nops, nby, chemin = pile.pop()
        vus_total += 1
        while True:
            i = une(pc)
            if i is None or pc in chemin:
                break
            chemin = chemin | {pc}
            m, ops = i.mnemonic, i.op_str
            # cible directe : un unique jeton hexadecimal. Exclut les formes a
            # deux operandes et les sauts lointains « 0xseg, 0xoff ».
            direct = (ops.startswith("0x") and "," not in ops
                      and ":" not in ops and " " not in ops)
            cible = int(ops, 16) if direct else None

            if m == "lodsb":
                nby += 1
            elif m == "lodsw":
                nby += 2
            elif m == "inc" and ops == "si":
                nby += 1
            # `add si, imm` saute un deplacement deja lu dans le flux : c'est le
            # chemin « branchement non pris » des opcodes 12/13/14 et de leurs
            # familles (IMG:0288E `inc si`, IMG:02898 `add si,2`, IMG:028A5
            # `add si,3`). Ne pas le compter rendait ces opcodes faussement
            # ambigus -- a eux seuls 58 % des abandons du desassembleur.
            # `add si, ax` en revanche est le saut lui-meme, pas une lecture.
            elif m == "add" and (mm := _ADD_SI.match(ops)):
                v = mm.group(1)
                nby += int(v, 16) if v.startswith("0x") else int(v)

            if pc in SORTIES:
                comptes.add(nops)
                directs.add(nby)
                break

            if m == "call" and direct:
                if cible in DECODEURS:
                    nops += 1
            elif m in FIN:
                comptes.add(nops)
                directs.add(nby)
                break
            elif m == "jmp" and direct:
                if cible in DECODEURS:
                    # saut terminal dans le decodeur : il consomme un operande
                    # puis rend la main directement a la boucle d'interpretation
                    comptes.add(nops + 1)
                    directs.add(nby)
                    break
                pc = cible
                continue
            elif m == "jmp":
                comptes.add(nops)          # saut indirect : chemin non suivi
                directs.add(nby)
                coupe = True
                break
            elif m in COND and direct:
                pile.append((cible, nops, nby, chemin))

            pc = i.address + i.size

    note = "coupe" if coupe else ""
    return comptes, directs, note


res = {}
for op in range(256):
    a = TBL[op]
    comptes, directs, note = parcours(a)
    res[op] = {
        "handler": a,
        "operandes": sorted(comptes),
        "octets_directs": sorted(directs),
        "note": note,
    }

# --- restitution ---------------------------------------------------------
etabli = [o for o in range(256) if len(res[o]["operandes"]) == 1]
condit = [o for o in range(256) if len(res[o]["operandes"]) > 1]
vide = [o for o in range(256) if not res[o]["operandes"]]

print(f"{len(etabli)} opcodes a nombre d'operandes etabli")
print(f"{len(condit)} opcodes a nombre conditionnel")
print(f"{len(vide)} opcodes non conclus\n")

from collections import defaultdict
par_n = defaultdict(list)
for o in etabli:
    par_n[res[o]["operandes"][0]].append(o)
for n in sorted(par_n):
    ops = par_n[n]
    print(f"  {n} operande(s) : {len(ops):>3} opcodes")

if condit:
    print("\n  conditionnels :")
    for o in condit:
        print(f"    {o:02X} -> IMG:{res[o]['handler']:04X}  "
              f"comptes possibles {res[o]['operandes']}  {res[o]['note']}")

json.dump(res, open("out/opcode_operands2.json", "w"), indent=1)
print("\n-> out/opcode_operands.json")
