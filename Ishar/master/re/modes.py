#!/usr/bin/env python3
"""Etat de couverture des modes du decodeur d'operandes.

Le pendant de `couverture.py` pour l'autre table. Meme decoupage :

  ATTEINTE  le mode existe-t-il ? `IMG:69AE` fait `sub ax,ax ; lodsb al ;
            mov di,ax ; jmp cs:[di+0x1F2]` — l'octet indexe la table SANS etre
            double, donc les octets de mode sont pairs. Mais la table ne va
            que jusqu'a 0xA8 : QUATRE tables se suivent sans separation dans
            `cs`, chacune commencant ou la precedente finit.

                0x024  opcodes            231 entrees  -> 0x1F2
                0x1F2  modes               85 entrees  -> 0x29C
                0x29C  destinations        30 entrees  -> 0x2D8
                0x2D8  destinations « += » 30 entrees  -> 0x314

            `IMG:2932` saute sur `cs:[di+0x29C]`, `IMG:295A` sur
            `cs:[di+0x2D8]` : c'est la MEME table de destinations, lue depuis
            deux bases distantes de 0x3C. Le « += » n'est pas un drapeau sur le
            code, c'est une autre base. Un octet de mode superieur a 0xA8 tombe
            donc dans les destinations, et un octet IMPAIR lit un mot a cheval
            sur deux entrees ; le portage leve plutot que de sauter.

  GABARIT   combien d'octets le mode prend au flux, et combien de sous-arbres
            il decode. S'y tromper desynchronise tout ce qui suit.

  EFFET     ce que le mode calcule. `EvalMode` leve sur un mode sans cas :
            l'execution s'arrete net plutot que de deriver en silence.

  ALIAS     deux entrees peuvent partager un gestionnaire. Le compter deux fois
            gonfle le reste-a-faire, comme les 25 alias d'opcodes du §1.

Usage :  python3 modes.py [recensement] [-v]

Le recensement est le fichier qu'ecrit `ISHAR_MODES=<fichier>` : « octet de
mode, nombre de franchissements ». Sans lui, la colonne « vu » reste vide.
"""
import os
import re
import sys

import csutil

VM = '../../Vm'
BASE = 0x01F2
FIN = 0x00AA            # 0x1F2 + 0xAA = 0x29C : la table des DESTINATIONS
DEST = 0x029C           # `IMG:2932` : jmp cs:[di + 0x29C]
DESTPLUS = 0x02D8       # `IMG:295A` : jmp cs:[di + 0x2D8] — la meme, decalee


def lire(nom):
    return open(f'{VM}/{nom}').read()


def image():
    return open('out/START.unpacked.bin', 'rb').read()


def table(u):
    """handler pour chaque octet de mode pair de 0x00 a 0xFE."""
    return {m: u[BASE + m] | (u[BASE + m + 1] << 8) for m in range(0, FIN, 2)}


def destinations(u):
    """Les deux moities de la table des destinations, et leur appariement."""
    w = lambda o: u[o] | (u[o + 1] << 8)
    n = (DESTPLUS - DEST) // 2
    return [(c * 2, w(DEST + c * 2), w(DESTPLUS + c * 2)) for c in range(n)]


def portes():
    """Les modes qui ont un `case` dans EvalMode.

    Il faut lire l'etiquette ENTIERE, pas son premier terme : `case 0x8A or
    0x8C or 0x8E:` en porte trois. Voir `csutil.py`.
    """
    src = lire('Machine.cs')
    corps = src.split('private short EvalMode(', 1)[1] \
               .split('sans semantique portee', 1)[0]
    return csutil.octets_des_case(corps)


def franchis(chemin):
    """Ce qu'une execution a reellement traverse — la seule preuve d'effet."""
    if not chemin or not os.path.exists(chemin):
        return {}
    out = {}
    for l in open(chemin):
        if l.strip():
            a, n = l.split()
            out[int(a, 16)] = int(n)
    return out


def ret_nu(u, h):
    """Un gestionnaire reduit a `ret` — l'entree existe, l'effet non."""
    return u[h] == 0xC3


if __name__ == '__main__':
    u = image()
    t = table(u)
    exp = portes()
    dest = destinations(u)
    args = [a for a in sys.argv[1:] if not a.startswith('-')]
    vus = franchis(args[0] if args else None)

    # un gestionnaire deja porte, atteint par une SECONDE entree : un alias.
    portes_h = {t[m] for m in t if m in exp}

    etat = {}
    for m, h in t.items():
        if h == 0:
            # Entree NULLE : `jmp cs:[..]` sauterait a cs:0000, c'est-a-dire
            # dans la table de dispatch elle-meme. Le mode n'existe pas.
            etat[m] = 'inexistant'
        elif m in exp:
            etat[m] = 'porte'
        elif ret_nu(u, h):
            etat[m] = 'ret nu'
        elif h in portes_h:
            etat[m] = 'alias'
        else:
            etat[m] = 'a ecrire'

    compte = {}
    for e in etat.values():
        compte[e] = compte.get(e, 0) + 1

    print(f"table des modes : {len(t)} entrees (octet pair, 0x00..{FIN - 2:02X})")
    for e in ('porte', 'alias', 'ret nu', 'inexistant', 'a ecrire'):
        if e in compte:
            print(f"    {e:10s} {compte[e]:4d}")

    if vus:
        pv = sorted(m for m in t if etat[m] == 'porte' and vus.get(m))
        print(f"\n  franchis par l'execution : {len(pv)} mode(s) sur "
              f"{compte.get('porte', 0)} portes, "
              f"{sum(vus.values()):,} evaluation(s)".replace(',', ' '))
        print("    " + ' '.join(f"{m:02X}" for m in pv))
        muets = sorted(m for m in t if etat[m] == 'porte' and not vus.get(m))
        print(f"\n  portes mais JAMAIS franchis : {len(muets)}")
        print("    " + ' '.join(f"{m:02X}" for m in muets))
    nuls = sum(1 for _, a, _ in dest if a == 0)
    print(f"\ntable des destinations : {len(dest)} entrees, dont {nuls} nulle(s)")
    print(f"  base « := » cs:[{DEST:#05X}], base « += » cs:[{DESTPLUS:#05X}] — "
          f"ecart {DESTPLUS - DEST:#04X}")
    memes = [c for c, a, b in dest if a and a == b]
    print(f"  {len(memes)} code(s) ou les deux bases donnent le MEME "
          f"gestionnaire : {' '.join(f'{c:02X}' for c in memes)}")

    if '-v' in sys.argv:
        print("\nmodes a ecrire :")
        for m in sorted(t):
            if etat[m] == 'a ecrire':
                print(f"    {m:02X}  IMG:{t[m]:05X}")
        if compte.get('alias'):
            print("\nalias (gestionnaire deja porte par un autre mode) :")
            for m in sorted(t):
                if etat[m] == 'alias':
                    jum = [k for k in sorted(t) if t[k] == t[m] and k in exp]
                    print(f"    {m:02X}  IMG:{t[m]:05X}  = mode "
                          f"{', '.join(f'{k:02X}' for k in jum)}")
        if compte.get('inexistant'):
            print("\nentrees nulles — le mode n'existe pas :")
            print("    " + ' '.join(f"{m:02X}" for m in sorted(t)
                                    if etat[m] == 'inexistant'))
        if compte.get('ret nu'):
            print("\nret nus :")
            print("    " + ' '.join(f"{m:02X}" for m in sorted(t)
                                    if etat[m] == 'ret nu'))
