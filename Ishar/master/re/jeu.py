"""Genere un ISHAR_AUTOKEY depuis une notation de trajet.

Pave numerique -> ASCII (table cs:[0x4BE]) : 8 avance, 2 recule,
4 tourne a gauche, 6 tourne a droite. Depart : face au SUD.
  a<n>  avancer n pas      r<n>  reculer n pas
  g     quart a gauche     d     quart a droite
"""
import sys

PAS = 25          # tics entre deux frappes de marche
TOUR = 30         # tics apres un quart de tour
DEBUT = 1000      # le monde est ouvert vers le tic 800

def genere(trajet, debut=DEBUT):
    s, t = [], debut
    # cap : sud=0, ouest=1, nord=2, est=3 (un quart a droite fait +1)
    cap, jalons = 0, []
    for mot in trajet.split():
        if mot[0] in 'ar':
            n = int(mot[1:])
            code = '0x38' if mot[0] == 'a' else '0x32'
            for _ in range(n):
                s.append(f'{t}:{code}'); t += PAS
        elif mot == 'g':
            s.append(f'{t}:0x34'); t += TOUR; cap = (cap - 1) % 4
        elif mot == 'd':
            s.append(f'{t}:0x36'); t += TOUR; cap = (cap + 1) % 4
        else:
            raise SystemExit(f'mot inconnu : {mot}')
        jalons.append((t, mot, 'SONE'[cap]))
    return ','.join(s), t, jalons

if __name__ == '__main__':
    intro = ','.join(f'{k}:0x31' for k in range(50, 1000, 40))
    keys, fin, jalons = genere(sys.argv[1])
    if len(sys.argv) > 2 and sys.argv[2] == '-j':
        for t, mot, cap in jalons:
            print(f'  tic {t:6d}  {mot:5s} cap {cap}', file=sys.stderr)
        print(f'  FIN au tic {fin}', file=sys.stderr)
    print(f'{intro},{keys}')
