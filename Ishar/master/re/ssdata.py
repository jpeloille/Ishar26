#!/usr/bin/env python3
"""Lit l'image STATIQUE du segment de donnees de START.EXE depaquete.

Le programme depaquete pose son propre segment de pile/donnees :

    IMG:025E5   mov ax, 0x0C0B
    IMG:025E8   mov ss, ax
    IMG:025EA   mov sp, 0x0800

`cs` valant zero dans l'image a plat (verifie : `cs:0x6866` y donne bien la
table des vingt-six directions de `capproach`), `ss:0` tombe a l'offset
0x0C0B * 16 = 0xC0B0. Toute variable `ss:[XXXX]` du desassemblage se lit donc
directement dans le fichier.

L'immense majorite de la zone est vide -- 841 octets non nuls sur les 10496
premiers : c'est une BSS. Ce sont les quelques constantes qui comptent, et
qu'aucune instruction n'ecrit. Exemple, le descripteur de `cboxf` :

    ss:0B60 : 04 00 00 00   un deplacement de 32 bits valant 4
    ss:0B64 : 01            type de lutin 0x01 -- le rectangle plein
    ss:0B65 : 00            couleur, que cboxf ecrit
    ss:0B66 : 00 00         largeur - 1, idem
    ss:0B68 : 00 00         hauteur - 1, idem

Usage :  python3 ssdata.py <offset-ss-en-hexa> [nombre-d-octets]
         python3 ssdata.py --dur           (ce qui n'est PAS a zero)
"""
import sys

BASE = 0x0C0B * 16
U = open("out/START.unpacked.bin", "rb").read()


def lire(offset, n=16):
    a = BASE + offset
    if not 0 <= a < len(U):
        return None
    return U[a:a + n]


def constantes(fin=0x2900, minimum=1):
    """Les plages non nulles : les seules valeurs qu'un binaire fige ici."""
    plages, debut = [], None
    for o in range(fin):
        dur = U[BASE + o] != 0
        if dur and debut is None:
            debut = o
        elif not dur and debut is not None:
            if o - debut >= minimum:
                plages.append((debut, o))
            debut = None
    if debut is not None:
        plages.append((debut, fin))
    return plages


if __name__ == "__main__":
    if "--dur" in sys.argv:
        p = constantes()
        print(f"segment de donnees a l'offset image {BASE:#07x}")
        print(f"{len(p)} plage(s) non nulle(s) dans ss:0000..2900 :\n")
        for a, b in p:
            print(f"  ss:{a:04X}..{b - 1:04X}  ({b - a:3d} o)  "
                  f"{U[BASE + a:BASE + min(b, a + 16)].hex(' ')}"
                  + ("..." if b - a > 16 else ""))
        sys.exit(0)

    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(1)

    off = int(sys.argv[1], 16)
    n = int(sys.argv[2]) if len(sys.argv) > 2 else 16
    d = lire(off, n)
    if d is None:
        print("hors image")
        sys.exit(1)
    print(f"ss:{off:04X} = image {BASE + off:#07x} : {d.hex(' ')}")
