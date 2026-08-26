#!/usr/bin/env python3
"""Etat de couverture des 256 opcodes de la VM.

Trois choses differentes se cachent derriere « couvert », et les confondre
donne une fausse assurance :

  GABARIT   ce que l'opcode prend au flux de bytecode. S'y tromper desynchronise
            tout ce qui suit, sans que rien ne plante : le programme continue
            sur des octets qui ne sont plus les siens. C'est la propriete
            critique, et elle peut atteindre 256/256.

  EFFET     ce que l'opcode fait. Un opcode au repli consomme juste, mais son
            effet est perdu. Ca ne derive pas, ca manque.

  PREUVE    le gabarit est-il VERIFIE, ou seulement lu ? Le differentiel
            (tracediff.py) compare les longueurs d'instruction a celles d'un
            second interprete : c'est la seule preuve sans interpretation, et
            elle ne porte que sur ce qui s'execute.

  TEMOIN    ... encore faut-il que le second interprete ait, LUI, quelque chose
            a cet endroit. Il en laisse vingt-trois creux (un avertissement
            « MISSING » et un retour immediat) : sur ceux-la le differentiel ne
            dit rien, et pire, il se desynchronise des qu'ils sont franchis,
            parce qu'un creux ne consomme pas ses operandes. Un opcode porte
            dont le temoin est creux est donc VERIFIE PAR PERSONNE, quelle que
            soit la longueur du differentiel.

Usage :  python3 couverture.py [trace-normalisee]

Sans trace, la colonne « verifie » reste vide. Avec, elle marque les opcodes
que cette execution a franchis — donc dont le gabarit est prouve.
"""
import os
import re
import sys

import csutil

VM = '../../Vm'


def lire(nom):
    return open(f'{VM}/{nom}').read()


def table():
    """(handler, kind, gabarit) pour chaque opcode, depuis OpcodeTable.cs."""
    src = lire('OpcodeTable.cs')
    corps = src.split('All =\n    [', 1)[1]
    lignes = re.findall(
        r'new\(0x([0-9A-Fa-f]{4}), *(\d+), *(\d+), *OpcodeKind\.(\w+), *"([^"]*)"\)',
        corps)
    noms = re.findall(r'"(\w+)"',
                      src.split('public static readonly string[] Names =', 1)[1])
    return lignes, noms


def portes():
    """Les opcodes qui ont un traitement explicite dans Advance.

    Presque tous sont des `case`. Deux formes s'y ajoutent : `cfopen` (0x70) est
    branche AVANT le switch sur `if (op == 0x70 ...)`, et les trois ecritures de
    fichier sur `op is 0x72 or 0x73 or 0x76`. La lecture des etiquettes vit dans
    `csutil.py` — voir la-bas pourquoi.
    """
    adv = lire('Machine.cs').split('private int Advance(', 1)[1] \
        .split('private static readonly Dictionary<byte, string>', 1)[0]
    return csutil.octets_des_case(adv) | csutil.octets_des_egalites(adv)


def repris():
    """Les gabarits repris a la main dans ShapeAudit."""
    return {int(a, 16) for a in re.findall(r'\[0x([0-9A-Fa-f]{2})\] = "', lire('Machine.cs'))}


def temoin_creux():
    """Les opcodes que le second interprete laisse en `MISSING`.

    Ishar 1 est une version ANTERIEURE a celle de `newalis.c` : c'est
    `opcodes.c` qui sert, et il ne laisse creux que vingt-trois entrees. La
    difference compte : dans `newalis.c` la moitie de la table est creuse, et
    s'y fier ferait declarer aveugle un differentiel qui voit tres bien.
    """
    chemin = os.path.expanduser('~/Builds/alis-temoin/src/opcodes.c')
    if not os.path.exists(chemin):
        return None

    t = open(chemin, encoding='utf-8', errors='replace').read()
    creuses = {m.group(1)
               for m in re.finditer(r'(?:static )?void (\w+)\(void\)\s*\{(.*?)\n\}', t, re.S)
               if 'MISSING' in m.group(2)}
    lignes = t.splitlines()
    debut = next(i for i, l in enumerate(lignes) if 'DECL_OPCODE(0x00' in l)
    creux = set()
    for l in lignes[debut:debut + 300]:
        m = re.search(r'DECL_OPCODE\(0x([0-9a-f]{2}),\s*(\w+)', l)
        if m and m.group(2) in creuses:
            creux.add(int(m.group(1), 16))
    return creux


def franchis(chemin):
    if not chemin:
        return set()
    return {int(l.split()[1], 16) for l in open(chemin) if l.strip()}


def etat(op, lignes, exp, aud, vus):
    kind = lignes[op][3]
    if kind == 'Unused':
        return 'inutilise', 'ret nu'
    effet = 'porte' if op in exp else 'repli'
    if op in vus:
        preuve = 'verifie'
    elif op in exp or op in aud:
        preuve = 'lu'
    else:
        preuve = 'genere'
    return effet, preuve


if __name__ == '__main__':
    lignes, noms = table()
    exp, aud = portes(), repris()
    vus = franchis(sys.argv[1] if len(sys.argv) > 1 else None)

    compte = {}
    detail = []
    for op in range(256):
        e, p = etat(op, lignes, exp, aud, vus)
        compte[(e, p)] = compte.get((e, p), 0) + 1
        detail.append((op, noms[op], e, p))

    print(f"{'':4s}{'effet':12s}{'preuve du gabarit':20s}compte")
    for (e, p), n in sorted(compte.items()):
        print(f"    {e:12s}{p:20s}{n:4d}")

    inut = sum(1 for _, _, e, _ in detail if e == 'inutilise')
    porte = sum(1 for _, _, e, _ in detail if e == 'porte')
    verif = sum(1 for _, _, _, p in detail if p == 'verifie')
    print(f"\n  effet   : {porte} portes, {256 - porte - inut} au repli, {inut} inutilises")
    print(f"  gabarit : {verif} verifies par execution, {256 - verif} lus ou generes")

    creux = temoin_creux()
    if creux is None:
        print("  temoin  : introuvable (~/Builds/alis-temoin/src/opcodes.c)")
    else:
        aveugles = sorted(op for op, _, e, _ in detail if e == 'porte' and op in creux)
        print(f"  temoin  : {len(creux)} opcodes creux chez lui, dont {len(aveugles)} que"
              f" nous portons —\n            le differentiel n'en dit rien :"
              f" {' '.join(f'{o:02X}' for o in aveugles)}")

    if '-v' in sys.argv:
        print("\nopcodes au repli ET jamais franchis :")
        for op, nom, e, p in detail:
            if e == 'repli' and p != 'verifie':
                print(f"    {op:02X} {nom}")
