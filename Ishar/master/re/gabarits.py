#!/usr/bin/env python3
"""Gabarit de consommation d'un gestionnaire d'opcode, lu dans START.EXE.

Le gabarit d'un opcode est la suite ORDONNEE de ce qu'il prend au flux de
bytecode. S'y tromper desynchronise tout ce qui suit, et le defaut ne se voit
pas : le programme continue de tourner, sur des octets qui ne sont plus les
siens.

Ce que compte l'analyseur, et pourquoi :

  call 69A6 / 699E / 69A9 / 69AB / 69B5 / 69B8   un OPERANDE
      Les six points d'entree du decodeur d'expressions (FINDINGS §12). Un
      operande est un arbre prefixe, de longueur variable : on ne peut pas le
      compter en octets, seulement en appels.

  lodsb / lodsw                                  1 ou 2 octets DIRECTS
  add si, N                                      N octets directs
      `si` est le pointeur de bytecode.

  jmp / call 291B                                une DESTINATION
      Le lecteur d'octet de destination. `gen_shapes.py` ne suivait pas ces
      sauts de queue : d'ou 37 gabarits faux sur 256, repris a la main.

L'analyse suit les sauts inconditionnels et s'arrete au premier `ret`. Un
branchement conditionnel est signale : le gestionnaire a plusieurs chemins, et
le gabarit rendu est celui de la chute, donc un minorant.

Usage :  python3 gabarits.py 0x5B 0x70 ...
         python3 gabarits.py --tous
"""
import re
import sys

import capstone

IMAGE = 'out/START.unpacked.bin'
DISPATCH = 0x24                     # IMG:026EB — table indexee par opcode * 2
OPERANDE = {0x69A6, 0x699E, 0x69A9, 0x69AB, 0x69B5, 0x69B8}
DESTINATION = 0x291B

# Sous-routines dont on sait qu'elles lisent le flux pour le compte de leur
# appelant. Ne recurser QUE sur celles-la : dans une sous-routine quelconque,
# `si` sert a tout autre chose, et suivre ses `lodsb` sur-compte le gabarit.
DELEGUES = {0x48CC}                 # lit un vecteur : un operande (cwlive, cwmov)


def lire_image(chemin=IMAGE):
    return open(chemin, 'rb').read()


def gestionnaire(d, op):
    return int.from_bytes(d[DISPATCH + op * 2:DISPATCH + op * 2 + 2], 'little')


def gabarit(d, depart, limite=400, profondeur=0, vus_appels=None):
    """Rend (suite, branche, raison) pour le gestionnaire a `depart`.

    Les appels sont SUIVIS : un gestionnaire delegue volontiers sa lecture a une
    sous-routine (IMG:48CC lit un operande pour `cwlive` et `cwmov`), et ne pas
    y entrer donne un gabarit trop court. La recursion est bornee.
    """
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_16)
    suite, vus, branche = [], set(), False
    vus_appels = vus_appels or set()
    a = depart
    cx = None                       # dernier `mov cx, imm`, pour les `rep movsb`

    def direct(n):
        if suite and suite[-1].startswith('d'):
            suite[-1] = 'd' + str(int(suite[-1][1:]) + n)
        else:
            suite.append('d' + str(n))

    for _ in range(limite):
        if a in vus:
            return suite, branche, 'boucle'
        vus.add(a)
        ins = list(md.disasm(d[a:a + 16], a))
        if not ins:
            return suite, branche, 'indecodable'
        i = ins[0]

        if i.mnemonic == 'mov' and re.match(r'cx, (0x[0-9a-f]+|\d+)$', i.op_str):
            cx = int(i.op_str.split(', ')[1], 0)
        elif i.mnemonic == 'call' and i.op_str.startswith('0x'):
            cible = int(i.op_str, 16)
            if cible in OPERANDE:
                suite.append('o')
            elif cible == DESTINATION:
                suite.append('dest')
            elif cible in DELEGUES and profondeur < 2 and cible not in vus_appels:
                sous, sb, _ = gabarit(d, cible, limite, profondeur + 1,
                                      vus_appels | {cible})
                for x in sous:
                    if x.startswith('d') and x != 'dest' and suite \
                            and suite[-1].startswith('d') and suite[-1] != 'dest':
                        suite[-1] = 'd' + str(int(suite[-1][1:]) + int(x[1:]))
                    else:
                        suite.append(x)
                branche = branche or sb
        elif i.mnemonic == 'jmp' and i.op_str.startswith('0x'):
            cible = int(i.op_str, 16)
            if cible == DESTINATION:
                suite.append('dest')
                return suite, branche, 'destination en queue'
            a = cible
            continue
        elif i.mnemonic == 'lodsb':
            direct(1)
        elif i.mnemonic == 'lodsw':
            direct(2)
        elif i.mnemonic == 'add' and i.op_str.startswith('si, 0x'):
            direct(int(i.op_str.split(', ')[1], 16))
        elif i.mnemonic in ('rep movsb', 'rep movsw') and cx:
            # `rep movsb` copie cx octets DEPUIS si : le pointeur de bytecode
            # avance d'autant. C'est ainsi que `cdefworld` prend sept octets —
            # un mot puis cinq — la ou un compte naif n'en voit que deux.
            direct(cx * (2 if i.mnemonic.endswith('w') else 1))
            cx = None
        elif i.mnemonic in ('ret', 'retf'):
            return suite, branche, 'ret'
        elif i.mnemonic.startswith('j'):
            branche = True

        a += i.size

    return suite, branche, 'limite'


if __name__ == '__main__':
    d = lire_image()
    args = sys.argv[1:]
    ops = range(256) if '--tous' in args else [int(a, 0) for a in args]
    for op in ops:
        h = gestionnaire(d, op)
        s, b, r = gabarit(d, h)
        print(f"{op:02X} IMG:{h:04X} {','.join(s) or '-':24s} "
              f"{'(branches)' if b else '':11s} {r}")
