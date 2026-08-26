#!/usr/bin/env python3
"""Planche-contact des blocs graphiques d'un .IO decompresse.

Le format est celui etabli au §S de FINDINGS-SUITE :

  table des blocs : T = mot[0x0E] ; T2 = T + mot[T] ; entree i = T2 + 4i ;
                    bloc = entree + mot[entree]
  bloc            : en-tete — [0] type, [2] largeur-1, [4] hauteur-1,
                    [6] base de palette — puis les pixels
  type 0xFE       : palette — 4 octets d'en-tete puis 256 x (R,G,B)

Les formats de pixels, lus dans le repartiteur du blitter (IMG:EBE5) :

  type  bits  transparent  base       en-tete  handler
  0x00   4    oui          0          6        IMG:EEA1
  0x02   4    non          0          6        IMG:EF74
  0x10   4    oui          [+6]       8        IMG:EEC3
  0x12   4    non          [+6]       8        IMG:EF96
  0x14   8    oui          --         8        IMG:EDF2
  0x16   8    non          --         8        IMG:EE70
  0x01   --   remplissage plein de la couleur [+1]  IMG:F032

Les types 0x00 et 0x02 font `sub si,2` apres la mise en place commune, d'ou
leur en-tete de 6 octets.

Usage :  python3 blocs.py out/io/LOGO.IO [sortie.png] [--palette FICHIER.IO]
"""
import sys

from PIL import Image, ImageDraw


def mot(d, o):
    return int.from_bytes(d[o:o + 2], "little")


def entrees(d):
    """Les adresses des blocs, dans l'ordre de la table."""
    t = mot(d, 0x0E)
    if t == 0 or t + 2 > len(d):
        return []
    t2 = t + mot(d, t)
    out = []
    i = 0
    while True:
        e = t2 + 4 * i
        if e + 4 > len(d):
            break
        # Le deplacement d'une entree tient sur 32 bits : mot bas puis mot
        # haut (IMG:45DC). Le mot haut porte les ressources de plus de 64 ko.
        rel = mot(d, e) + mot(d, e + 2) * 0x10000
        blk = e + rel
        if rel == 0 or blk + 8 > len(d):
            break
        out.append(blk)
        i += 1
        if i > 400:
            break
    return out


def palette(d):
    """La premiere palette du fichier, sinon une rampe grise."""
    for blk in entrees(d):
        if d[blk] == 0xFE:
            return d[blk + 4:blk + 4 + 768]
    return bytes(v for i in range(256) for v in (i, i, i))


# type : (bits par pixel, en-tete, base prise en [+6])
FORMATS = {0x00: (4, 6, False), 0x02: (4, 6, False),
           0x10: (4, 8, True), 0x12: (4, 8, True),
           0x14: (8, 8, False), 0x16: (8, 8, False)}


def image(d, blk, pal):
    """Le bloc rendu, ou None s'il n'est pas graphique."""
    type_, w, h = d[blk], mot(d, blk + 2) + 1, mot(d, blk + 4) + 1
    if type_ not in FORMATS or not 0 < w <= 640 or not 0 < h <= 480:
        return None

    bits, entete, avec_base = FORMATS[type_]
    base = d[blk + 6] if avec_base else 0
    debut = blk + entete
    px = bytearray(w * h)

    if bits == 8:
        src = d[debut:debut + w * h]
        px[:len(src)] = src
    else:
        pas = (w + 1) // 2
        for y in range(h):
            ligne = d[debut + y * pas:debut + (y + 1) * pas]
            for x in range(min(w, 2 * len(ligne))):
                paire = ligne[x // 2]
                q = paire >> 4 if x % 2 == 0 else paire & 0x0F
                px[y * w + x] = q + base if q else 0

    im = Image.frombytes("P", (w, h), bytes(px))
    im.putpalette(pal)
    return im.convert("RGB")


def planche(chemin, sortie, pal_source=None):
    d = open(chemin, "rb").read()
    pal = palette(open(pal_source, "rb").read() if pal_source else d)
    blocs = entrees(d)

    tuiles = []
    for i, blk in enumerate(blocs):
        im = image(d, blk, pal)
        tuiles.append((i, d[blk], im if im else Image.new("RGB", (56, 14), (56, 0, 0))))

    if not tuiles:
        print(f"{chemin} : aucun bloc")
        return

    cols = max(1, min(6, len(tuiles)))
    cw = max(t[2].width for t in tuiles) + 8
    ch = max(t[2].height for t in tuiles) + 18
    lignes = (len(tuiles) + cols - 1) // cols
    planche = Image.new("RGB", (cols * cw, lignes * ch), (20, 20, 26))
    dessin = ImageDraw.Draw(planche)
    for k, (i, type_, im) in enumerate(tuiles):
        x, y = (k % cols) * cw, (k // cols) * ch
        planche.paste(im, (x + 4, y + 14))
        dessin.text((x + 4, y + 2), f"{i}:{type_:02X} {im.width}x{im.height}",
                    fill=(255, 255, 120))
    planche.save(sortie)
    print(f"{chemin} : {len(blocs)} blocs -> {sortie}")


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    pal_src = None
    if "--palette" in sys.argv:
        pal_src = sys.argv[sys.argv.index("--palette") + 1]
        args = [a for a in args if a != pal_src]
    planche(args[0], args[1] if len(args) > 1 else "/tmp/blocs.png", pal_src)
