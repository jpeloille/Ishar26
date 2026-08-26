#!/usr/bin/env python3
"""Decompression des fichiers .IO d'Ishar 1 (Silmarils).

Algorithme lu dans START.EXE depaquete :
  IMG:078F9  chargement          -- lit l'en-tete de 6 octets, teste le drapeau
  IMG:079E9  aiguillage de codec -- (drapeau & 0xF0) == 0xA0  ->  sub_7B85
  IMG:07B85  le codec            -- table de largeurs, litteraux, correspondances
  IMG:07CBF  test de fin         -- pointeur de sortie contre la fin calculee
  IMG:07CE9  getbits(3)
  IMG:07CEB  getbits(cl)         -- MSB d'abord, mots de 16 bits gros-boutistes

Aucune execution : tout ce qui precede est lu dans le binaire.

En-tete, 6 octets (IMG:07911 lit exactement cx=6) :
    u16 taille_basse | u8 taille_haute | u8 drapeau | u16 variante
  taille = (haute << 16) | basse, **en-tete de 6 octets compris** (IMG:07956).
  drapeau : masque par AND 0xFE (IMG:07943), puis
      bit 7 a 1        -> compresse
      quartet haut 0xA0 -> codec sub_7B85
  variante == 0 -> tout autre chemin (IMG:07924), cas de MAIN.IO.
"""
import glob
import os
import sys


class BitsMSB:
    """Bits pris du poids fort au poids faible, mots de 16 bits gros-boutistes."""

    def __init__(self, data, pos):
        self.d, self.p = data, pos
        self.buf = 0        # bx
        self.n = 0          # ch : bits encore disponibles dans buf

    def _word(self):
        # L'original lit dans un tampon de 8000 octets recharge (IMG:07D26) : en fin
        # de fichier il consomme sans dommage un mot incomplet, le test de fin
        # l'arretant avant que le contenu n'importe. On complete donc par des zeros.
        hi = self.d[self.p] if self.p < len(self.d) else 0
        lo = self.d[self.p + 1] if self.p + 1 < len(self.d) else 0
        self.p += 2
        return (hi << 8) | lo                            # xchg bl,bh

    def get(self, k):
        v = 0
        while k:
            if self.n == 0:
                self.buf, self.n = self._word(), 16
            t = min(k, self.n)
            v = (v << t) | ((self.buf >> (self.n - t)) & ((1 << t) - 1))
            self.n -= t
            k -= t
        return v


def decompress(payload, target):
    """payload = fichier moins les 6 octets d'en-tete ; target = taille attendue."""
    W = payload[:8]                       # IMG:07BC2 : copiee vers cs:0x7CB7
    br = BitsMSB(payload, 8)
    out = bytearray()

    def match():                          # IMG:07C38
        sel = br.get(3)                   # IMG:07C38  call 7CE9
        width = W[sel]                    # IMG:07C3D  cs:[bp+0x7CB7]
        if sel & 3:                       # IMG:07C42/07C45
            length = (sel & 3) + 1        # IMG:07C47 + 07C4C
            off = br.get(width)
        else:                             # IMG:07C9B
            off = br.get(width)
            n = 0
            while True:
                v = br.get(3)
                n += v
                if v != 7:                # IMG:07CA7
                    break
            length = n + 5                # IMG:07CAB add dx,4 puis 07C4C inc dx
        src = len(out) - off - 1          # IMG:07C8C  ds:[bp+si-1]
        for _ in range(length):
            out.append(out[src])
            src += 1

    while len(out) < target:              # IMG:07BE6  call 7CBF
        if br.get(1):                     # IMG:07BF0  litteraux
            n = 0
            while True:
                v = br.get(2)
                n += v
                if v != 3:                # IMG:07C04
                    break
            for _ in range(n + 1):        # IMG:07C09 inc dx
                out.append(br.get(8))     # IMG:07C25
            if len(out) >= target:        # IMG:07C30
                break
            match()                       # une serie est toujours suivie d'une correspondance
        else:
            match()

    return bytes(out), br.p


def load(path):
    raw = open(path, "rb").read()
    size = int.from_bytes(raw[0:3], "little")
    flag = raw[3] & 0xFE                  # IMG:07943
    variant = int.from_bytes(raw[4:6], "little")

    # variante == 0 : script principal. IMG:07924 teste le mot et branche en
    # IMG:076CF, qui lit 16 octets de plus (mov cx,0x10 / dx=ss:0x2486).
    # L'en-tete total fait donc 22 octets. Ces 16 octets decrivent l'image
    # memoire de la VM : compteurs de tables et tailles d'entree (IMG:07710
    # multiplie par 6, IMG:07752 par 0x26).
    hdr = 22 if variant == 0 else 6
    target = size - hdr                   # IMG:07956

    if not (flag & 0x80):                 # IMG:07951 : stocke
        return raw[hdr:], target, variant, "stocke", 0
    if (flag & 0xF0) != 0xA0:             # IMG:07A30
        raise NotImplementedError(f"codec en ligne, drapeau {raw[3]:#04x}")
    out, consumed = decompress(raw[hdr:], target)
    # La derniere correspondance depasse la cible : sa boucle de copie ne
    # s'interrompt pas en cours (le test de fin n'est fait qu'en IMG:07BE6 et
    # IMG:07C30). L'original ecrit aussi ce debord dans son tampon ; la taille
    # utile du fichier reste celle declaree.
    return out[:target], target, variant, "compresse", consumed


if __name__ == "__main__":
    files = sorted(glob.glob("../Ishar/*.IO"))
    ok = bad = skipped = 0
    for f in files:
        name = os.path.basename(f)
        raw = open(f, "rb").read()
        try:
            out, target, variant, kind, consumed = load(f)
        except NotImplementedError as e:
            print(f"  {name:<14} IGNORE   {e}")
            skipped += 1
            continue
        except Exception as e:
            print(f"  {name:<14} ERREUR   {type(e).__name__}: {e}")
            bad += 1
            continue
        hdr = 22 if variant == 0 else 6
        exact = len(out) == target
        reste = len(raw) - hdr - consumed if kind == "compresse" else 0
        if exact and abs(reste) <= 8:
            ok += 1
            if "--quiet" not in sys.argv:
                print(f"  {name:<14} ok  {len(out):>7} o  var={variant}  reste={reste}")
        else:
            bad += 1
            print(f"  {name:<14} ECART    produit={len(out)} attendu={target} "
                  f"reste={reste} var={variant}")
        os.makedirs("out/io", exist_ok=True)
        open(f"out/io/{name}", "wb").write(out)

    print(f"\n{ok} conformes, {bad} en ecart, {skipped} ignores, sur {len(files)}")
