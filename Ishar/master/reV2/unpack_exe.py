#!/usr/bin/env python3
"""Depaquetage statique de START.EXE (Ishar 1, Silmarils).

Algorithme redecouvert par lecture du stub, IMG:A7E3..A8E1 (259 octets).
Aucune execution : tout ce qui suit est lu dans le binaire.

Modele a plat
-------------
Le stub recopie l'image 0xB64 paragraphes plus haut, puis decompresse vers le
bas, dans l'emplacement libere. A la sortie du stub :

    ds:si = (cs+0xB63):0x4A  -> image relogee + 0x3A  : debut du flux compresse
    es:di = (cs-1):0x0010    -> cs:0000               : debut de la sortie

di vaut 16 et non 0 : c'est le reliquat du dernier `rep movsw` (cx=8).
Les deux renormalisations de segment (IMG:A87C..A8A1) sont neutres sur
l'adresse lineaire -- verifie : es*16+di et ds*16+si sont inchanges -- donc
sans objet dans un modele a plat.

Codage
------
  bit 1              -> litteral : un octet copie tel quel depuis le flux
  bit 0              -> reference arriere ; l'octet de poids faible du
                        deplacement vient toujours d'un lodsb, le poids fort
                        est bati a partir de 0xFF (deplacement negatif).

Trois formes, selon les deux bits suivants :
  0,0 + al!=0xFF     -> longueur 2, deplacement [-256..-1]
  0,1                -> 3 bits de poids fort en plus, longueur 2
  1                  -> forme longue : poids fort variable, longueur 3..272
  0,0 + al==0xFF     -> code de controle : bit 0 = fin de flux,
                        bit 1 = renormalisation de segment
"""
import sys

HDR = 0x20          # taille de l'en-tete MZ (cparhdr=2)
STREAM = 0x3A       # debut du flux compresse, en offset image


class Bits:
    """Flux de bits 16 bits, consomme du poids faible vers le poids fort."""

    def __init__(self, data, pos):
        self.d, self.p = data, pos
        self.buf = self._word()
        self.n = 16

    def _word(self):
        w = int.from_bytes(self.d[self.p:self.p + 2], "little")
        self.p += 2
        return w

    def byte(self):
        b = self.d[self.p]
        self.p += 1
        return b

    def bit(self):
        cf = self.buf & 1
        self.buf >>= 1
        self.n -= 1
        if self.n == 0:                 # DEC dl ne touche pas CF : le bit survit
            self.buf = self._word()
            self.n = 16
        return cf


def unpack(body):
    br = Bits(body, STREAM)
    out = bytearray()
    stats = {"lit": 0, "m2a": 0, "m2b": 0, "long": 0, "renorm": 0}

    while True:
        if br.bit():                                    # IMG:A85F/A861
            out.append(br.byte())
            stats["lit"] += 1
            continue

        longform = br.bit()                             # IMG:A864
        lo = br.byte()                                  # IMG:A867  lodsb
        hi = 0xFF                                       # IMG:A868  mov bh,0xff

        if longform:                                    # IMG:A7EF
            hi = ((hi << 1) | br.bit()) & 0xFF
            if not br.bit():                            # IMG:A7F7  jb -> A80D
                dh, cl = 2, 3                           # IMG:A7F9
                while True:
                    if br.bit():
                        break
                    hi = ((hi << 1) | br.bit()) & 0xFF
                    dh = (dh << 1) & 0xFF
                    cl -= 1
                    if cl == 0:
                        break
                hi = (hi - dh) & 0xFF                   # IMG:A80B  sub bh,dh

            dh, cl, length = 2, 4, None                 # IMG:A80D  longueur
            while cl:
                dh += 1
                if br.bit():
                    length = dh
                    break
                cl -= 1
            if length is None:                          # IMG:A81A
                if br.bit():
                    dh += 1
                    if br.bit():
                        dh += 1
                    length = dh
                elif br.bit():                          # IMG:A82F -> A841
                    length = br.byte() + 0x11
                else:                                   # IMG:A831
                    v = 0
                    for _ in range(3):
                        v = ((v << 1) | br.bit()) & 0xFF
                    length = v + 9
            stats["long"] += 1

        elif br.bit():                                  # IMG:A871 -> A849
            for _ in range(3):
                hi = ((hi << 1) | br.bit()) & 0xFF
            hi = (hi - 1) & 0xFF
            length = 2
            stats["m2b"] += 1

        elif hi != lo:                                  # IMG:A873  cmp bh,bl
            length = 2
            stats["m2a"] += 1

        else:                                           # code de controle
            if br.bit():                                # IMG:A87A
                stats["renorm"] += 1
                continue                                # renormalisation : neutre
            break                                       # fin de flux -> IMG:A8A3

        off = ((hi << 8) | lo) - 0x10000                # deplacement negatif
        for _ in range(length):
            out.append(out[len(out) + off])

    return bytes(out), br.p, stats


if __name__ == "__main__":
    raw = open("START.EXE", "rb").read()
    body = raw[HDR:]
    out, consumed, stats = unpack(body)

    print(f"image packee    : {len(body)} octets (fichier {len(raw)})")
    print(f"flux consomme   : {STREAM} .. {consumed}  ({consumed - STREAM} octets)")
    print(f"reste en fin    : {len(body) - consumed} octets "
          f"(le decompresseur en occupe {len(body) - 0xA7E3})")
    print(f"image depaquetee: {len(out)} octets  (x{len(out)/len(body):.2f})")
    print(f"jetons          : {stats}")

    open("out/START.unpacked.bin", "wb").write(out)
    print("-> out/START.unpacked.bin")
