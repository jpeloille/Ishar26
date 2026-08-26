#!/usr/bin/env python3
"""Compte, dans un gestionnaire d'opcode, ce qu'il prend au flux de bytecode.

Parcours lineaire depuis l'entree, en suivant les sauts inconditionnels et en
explorant les deux cotes d'un saut conditionnel (profondeur bornee). Rend le
MINIMUM et le MAXIMUM d'operandes et d'octets directs sur les chemins vus.

  operande        call 69A6 / 699E / 69B5 / 69B8 / 69A9  (le decodeur)
  octet direct    lodsb / lodsw / inc si / add si, imm   sur le flux
  destination     call 291B / jmp 291B                   (la table 0x29C)

Usage : compte_ops.py <op hex> [...]
"""
import os, sys, capstone

BASE = os.path.dirname(os.path.abspath(__file__))
d = open(os.path.join(BASE, 'out/START.unpacked.bin'), 'rb').read()
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_16)
DECODEUR = {0x69A6, 0x699E, 0x69B5, 0x69B8, 0x69A9, 0x69AB}
DEST = {0x291B}


def handler(op):
    return int.from_bytes(d[0x24 + 2 * op:0x26 + 2 * op], 'little')


BUDGET = [0]


def parcours(a, vus, prof=0):
    """-> ensemble de triplets (operandes, octets, destinations) des chemins.

    Le parcours est borne : profondeur, blocs deja vus, et un budget global de
    blocs. Un gestionnaire a boucle ferait sinon exploser l'exploration, et un
    compteur qui ne rend jamais ne vaut pas mieux qu'un compteur faux.
    """
    BUDGET[0] += 1
    if prof > 24 or a in vus or BUDGET[0] > 4000:
        return {(0, 0, 0)}
    vus = vus | {a}
    o = b = t = 0
    for i in md.disasm(d[a:a + 256], a):
        m, s = i.mnemonic, i.op_str
        if m == 'lodsb':
            b += 1
        elif m == 'lodsw':
            b += 2
        elif m == 'inc' and s == 'si':
            b += 1
        elif m == 'add' and s.startswith('si, 0x'):
            b += int(s.split('0x')[1], 16)
        elif m == 'call' and s.startswith('0x'):
            c = int(s, 16)
            if c in DECODEUR:
                o += 1
            elif c in DEST:
                t += 1
            else:
                sous = parcours(c, vus, prof + 1)
                mo = min(sous)
                o, b, t = o + mo[0], b + mo[1], t + mo[2]
        elif m == 'jmp' and s.startswith('0x'):
            c = int(s, 16)
            if c in DEST:
                t += 1
                return {(o, b, t)}
            return {(o + x, b + y, t + z) for x, y, z in parcours(c, vus, prof + 1)}
        elif m.startswith('j') and s.startswith('0x'):        # saut conditionnel
            pris = parcours(int(s, 16), vus, prof + 1)
            suite = parcours(i.address + i.size, vus, prof + 1)
            return {(o + x, b + y, t + z) for x, y, z in (pris | suite)}
        elif m in ('ret', 'retf', 'iret'):
            return {(o, b, t)}
    return {(o, b, t)}


for arg in sys.argv[1:]:
    op = int(arg, 16)
    h = handler(op)
    BUDGET[0] = 0
    ch = parcours(h, frozenset())
    borne = BUDGET[0] > 4000
    lo = min(ch); hi = max(ch)
    print('%02X IMG:%04X  operandes %d..%d  octets %d..%d  dest %d..%d  (%d chemin(s))%s'
          % (op, h, lo[0], hi[0], lo[1], hi[1], lo[2], hi[2], len(ch),
             '  [BORNE — incomplet]' if borne else ''))
