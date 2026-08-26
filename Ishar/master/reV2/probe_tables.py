#!/usr/bin/env python3
"""Recherche des tables d'adresses (dispatch) dans l'image depaquetee.

Une table de dispatch de VM est une longue serie de mots de 16 bits qui sont
tous des offsets de code plausibles. On balaie l'image et on retient les series
les plus longues, puis on regarde si un saut ou un appel indirect les designe.
"""
import re
import sys
from collections import Counter

U = open("out/START.unpacked.bin", "rb").read()
N = len(U)

LO, HI = 0x0100, 0xC0B0      # segment 0 : au-dessus du prologue, sous la pile SS=0x0C0B
MINRUN = int(sys.argv[1]) if len(sys.argv) > 1 else 48


def w(o):
    return U[o] | (U[o + 1] << 8)


runs = []
o = 0
while o + 2 <= N - 2:
    if LO <= w(o) <= HI:
        s = o
        while o + 2 <= N - 2 and LO <= w(o) <= HI:
            o += 2
        n = (o - s) // 2
        if n >= MINRUN:
            runs.append((s, n))
    else:
        o += 2

print(f"=== series de >= {MINRUN} mots dans [{LO:#06x}..{HI:#06x}] ===\n")
runs.sort(key=lambda r: -r[1])
for s, n in runs[:14]:
    vals = [w(s + 2 * i) for i in range(n)]
    uniq = len(set(vals))
    # une table de dispatch a beaucoup de doublons (opcodes non implementes
    # renvoyes sur un meme gestionnaire) mais reste dispersee
    print(f"IMG:{s:05X}  {n:>4} mots  {uniq:>4} distincts  "
          f"min={min(vals):#06x} max={max(vals):#06x}")
    print(f"     debut : {' '.join(f'{v:04X}' for v in vals[:12])}")
    c = Counter(vals).most_common(2)
    print(f"     plus frequents : {[(f'{v:04X}', k) for v, k in c]}")
