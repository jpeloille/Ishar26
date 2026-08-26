#!/usr/bin/env python3
"""Recensement croise C# <-> temoin C, opcode par opcode.

Sert a savoir OU l'audit a un arbitre. Trois etats de chaque cote :

  cote C#   porte / repli / inutilise (`ret nu` dans OpcodeTable)
  cote C    implemente (n lignes) / creux (MISSING ou [N/I]) / absent

Seules les lignes ou les DEUX cotes ont du code portent une comparaison. Le
reste se range tout seul en « pas d'arbitre ».

Usage : python3 audit_c.py [--tsv]
"""
import os
import re
import sys

import csutil
import couverture

TEMOIN = os.path.expanduser('~/Builds/alis-temoin/src/opcodes.c')


def corps_c():
    """opcode -> (nom, etat, lignes) lu dans opcodes.c."""
    t = open(TEMOIN, encoding='utf-8', errors='replace').read()
    corps = {m.group(1): m.group(2)
             for m in re.finditer(r'(?:static )?void (\w+)\(void\)\s*\{(.*?)\n\}', t, re.S)}
    out = {}
    for m in re.finditer(r'DECL_OPCODE\(0x([0-9a-f]{2}),\s*(\w+)', t):
        op, nom = int(m.group(1), 16), m.group(2)
        b = corps.get(nom)
        if b is None:
            out[op] = (nom, 'absent', 0)
        elif 'MISSING' in b or '[N/I]' in b:
            out[op] = (nom, 'creux', 0)
        else:
            out[op] = (nom, 'implemente', len([l for l in b.splitlines() if l.strip()]))
    return out


def lignes_cs():
    """opcode -> nombre de lignes du `case` dans Advance (0 si aucun)."""
    src = couverture.lire('Machine.cs')
    adv = src.split('private int Advance(', 1)[1] \
             .split('private static readonly Dictionary<byte, string>', 1)[0]
    lignes = adv.splitlines()
    # Une etiquette peut porter plusieurs opcodes (`case 0x2B or 0x2C or 0x2D:`) :
    # on groupe PAR LIGNE, sinon les deux premiers du groupe mesurent zero.
    marques = []
    for i, l in enumerate(lignes):
        ops = csutil.octets_des_case(l) | csutil.octets_des_egalites(l)
        if ops:
            marques.append((i, ops))
    out = {}
    for k, (i, ops) in enumerate(marques):
        fin = marques[k + 1][0] if k + 1 < len(marques) else len(lignes)
        for op in ops:
            out[op] = max(out.get(op, 0), fin - i)
    return out


if __name__ == '__main__':
    tab, noms = couverture.table()
    exp, aud = couverture.portes(), couverture.repris()
    c = corps_c()
    nl = lignes_cs()

    rows = []
    for op in range(256):
        kind = tab[op][3]
        cs = 'inutilise' if kind == 'Unused' else ('porte' if op in exp else 'repli')
        cnom, cetat, clig = c.get(op, ('?', 'absent', 0))
        if op >= 0xE7:
            # §AF : la table PC s'arrete a 0xE6 ; au-dela l'entree EST celle du
            # mode 2*(op-0xE7). Le nom du temoin y designe un AUTRE opcode.
            cnom, cetat, clig = '(mode %02X)' % (2 * (op - 0xE7)), 'hors-table', 0
        rows.append((op, noms[op], cnom, cs, nl.get(op, 0), cetat, clig))

    if '--tsv' in sys.argv:
        for r in rows:
            print('%02X\t%s\t%s\t%s\t%d\t%s\t%d' % r)
        sys.exit()

    print(f"{'op':>3} {'nom C#':<12} {'nom C':<12} {'C#':<10} {'l.':>4}  {'C':<11} {'l.':>4}")
    for r in rows:
        print('%3X %-12s %-12s %-10s %4d  %-11s %4d' % r)

    def n(**kw):
        return sum(1 for r in rows
                   if all(r[{'cs': 3, 'c': 5}[k]] == v for k, v in kw.items()))
    print()
    print(f"  arbitrable (C# porte ET C implemente) : {n(cs='porte', c='implemente')}")
    print(f"  C# porte, C creux                     : {n(cs='porte', c='creux')}")
    print(f"  C# porte, C absent                    : {n(cs='porte', c='absent')}")
    print(f"  C# inutilise, C implemente            : {n(cs='inutilise', c='implemente')}")
    print(f"  C# inutilise, C creux/absent          : "
          f"{n(cs='inutilise', c='creux') + n(cs='inutilise', c='absent')}")


# ============================================================================
# Comparaison mecanique des gabarits : combien d'operandes de chaque cote ?
# ============================================================================
# Le temoin lit un operande par `readexec_opername*()`, un octet direct par
# `script_read8/16/32()`, et une destination par `cstore_continue()`. Le gabarit
# C# dit la meme chose en `o` / `d<N>` / `dest`. Quand les deux comptes different,
# l'un des deux desynchronise le flux — et c'est le genre de faute que le
# differentiel voit, mais seulement sur ce qui s'execute.

def gabarit_c(op, corps_par_op):
    nom, etat, _ = corps_par_op[op]
    return nom, etat


def compte_c():
    """opcode -> (operandes, lectures directes, destinations) lu dans opcodes.c."""
    t = open(TEMOIN, encoding='utf-8', errors='replace').read()
    corps = {m.group(1): m.group(2)
             for m in re.finditer(r'(?:static )?void (\w+)\(void\)\s*\{(.*?)\n\}', t, re.S)}
    out = {}
    for m in re.finditer(r'DECL_OPCODE\(0x([0-9a-f]{2}),\s*(\w+)', t):
        op, nom = int(m.group(1), 16), m.group(2)
        b = corps.get(nom, '')
        # on ignore les branches reservees aux versions >= 30 (Atari tardif)
        out[op] = (len(re.findall(r'readexec_opername\w*\(\)', b)),
                   len(re.findall(r'script_read(?:8|16|32)\(\)', b)),
                   len(re.findall(r'cstore_continue\(\)', b)))
    return out


def compte_cs(shape, audit):
    """(operandes, lectures directes, destinations) d'un gabarit C#."""
    s = audit or shape
    o = len(re.findall(r'(?<![a-z])o(?![a-z0-9])', s))
    d = len(re.findall(r'd\d+', s))
    dest = len(re.findall(r'dest', s))
    return o, d, dest
