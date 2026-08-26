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
import sys
from capstone import *

FROM_DISASM = "--from-disasm" in sys.argv

U = open("out/START.unpacked.bin", "rb").read()
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

TABLE = 0x0024
word = lambda o: U[o] | (U[o + 1] << 8)
TBL = [word(TABLE + 2 * i) for i in range(256)]

DECODEURS = {0x69A6, 0x699E, 0x69A9, 0x69AB, 0x69B5, 0x69B8}

MODES = 0x01F2

# La table des modes du decodeur d'operandes occupe 0x01F2..0x0267 : elle est
# lue dans `jmp word ptr cs:[di + 0x1F2]` (IMG:69B0). La table des opcodes ne
# peut donc pas depasser 0x01F2, soit 231 entrees. Les 25 "opcodes" 0xE7..0xFF
# d'un comptage sur 256 sont les gestionnaires de mode lus par erreur.
NB = (MODES - TABLE) // 2

addrs = sorted(set(TBL[:NB]))
suivant = {a: (addrs[i + 1] if i + 1 < len(addrs) else a + 0x60)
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

if FROM_DISASM:
    import collections as _c

    _D = json.load(open("out/disasm.json"))
    _INS = {int(k): v for k, v in _D["insns"].items()}
    _XREFS = {int(k): len(v) for k, v in _D["xrefs"].items()}
    _I = _c.namedtuple("I", "mnemonic op_str address size")


def une(pc):
    """Decode une instruction a n'importe quelle adresse de l'image.

    Les gestionnaires ne sont pas des blocs clos : beaucoup se terminent par un
    `jmp` vers du code partage, sautent dans le gestionnaire voisin, ou
    enjambent le suivant (opcodes 1F, 21, 30, 32...). Borner le decodage a
    l'etendue du gestionnaire coupait les chemins avant tout `ret`.

    Avec --from-disasm, on ne rend que ce que la descente recursive a
    reellement decode : un chemin qui sort du desassemblage s'arrete au lieu de
    lire des donnees comme du code.
    """
    if FROM_DISASM:
        v = _INS.get(pc)
        return _I(v[0], v[1], pc, v[2]) if v else None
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
    comptes, directs, visites = set(), set(), set()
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
            visites.add(pc)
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
    return comptes, directs, note, visites


res = {}
for op in range(NB):
    a = TBL[op]
    comptes, directs, note, visites = parcours(a)
    res[op] = {
        "handler": a,
        "operandes": sorted(comptes),
        "octets_directs": sorted(directs),
        "note": note,
    }
    if FROM_DISASM:
        # queue partagee : instruction hors de l'etendue du gestionnaire et
        # designee par plus d'une xref.
        fin = suivant.get(a, a)
        res[op]["queues"] = sorted(
            p for p in visites
            if not (a <= p < fin) and _XREFS.get(p, 0) > 1)[:6]

# --- restitution ---------------------------------------------------------
etabli = [o for o in range(NB) if len(res[o]["operandes"]) == 1]
condit = [o for o in range(NB) if len(res[o]["operandes"]) > 1]
vide = [o for o in range(NB) if not res[o]["operandes"]]

print(f"table des opcodes : {NB} entrees (0x00..{NB-1:#04x})\n")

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

SORTIE = "out/opcode_operands_disasm.json" if FROM_DISASM else "out/opcode_operands.json"
json.dump(res, open(SORTIE, "w"), indent=1)
print(f"\n-> {SORTIE}")

# --- diff contre le comptage sur 256 entrees --------------------------------
try:
    ref = json.load(open("out/opcode_operands.256.json"))
except FileNotFoundError:
    ref = None
if ref:
    ecarts = [o for o in range(NB)
              if ref[str(o)]["operandes"] != res[o]["operandes"]]
    print(f"\ndiff contre out/opcode_operands.256.json : "
          f"{len(ecarts)} opcodes changent sur {NB}")
    for o in ecarts[:25]:
        print(f"    {o:02X} IMG:{res[o]['handler']:04X}  "
              f"{ref[str(o)]['operandes']} -> {res[o]['operandes']}")
    print(f"    (les 25 entrees 0xE7..0xFF du comptage sur 256 sont supprimees : "
          f"ce sont les gestionnaires de mode)")
