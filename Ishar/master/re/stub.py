#!/usr/bin/env python3
"""Desassemblage du stub de depaquetage de START.EXE (Ishar 1, Silmarils).

Adressage
---------
EXE au format MZ, en-tete de 32 octets (cparhdr=2).
  offset_fichier = offset_image + 0x20
L'image tient dans un seul segment (0xA8E1 octets), on note donc les adresses
IMG:xxxx, relatives a la base de chargement.

Entree : CS:IP = 0000:0003  ->  IMG:0003  ->  fichier 0x23.
"""
import sys
from capstone import *

HDR = 0x20
IMG = open("START.EXE", "rb").read()
BODY = IMG[HDR:]

md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL


def dump(start, length, title):
    print(f"\n; ---- {title} ---- IMG:{start:04X} .. IMG:{start+length:04X} "
          f"(fichier 0x{start+HDR:04X})")
    for i in md.disasm(BODY[start:start + length], start):
        raw = " ".join(f"{b:02x}" for b in i.bytes)
        print(f"IMG:{i.address:04X}  {raw:<20} {i.mnemonic:<7} {i.op_str}")


if __name__ == "__main__":
    # 1. stub d'entree
    dump(0x0003, 0x60, "stub d'entree (CS:IP)")
    # 2. decompresseur : cible du jmp far 158C:05DC
    #    image recopiee vers le haut de 0xB64 paragraphes,
    #    donc  IMG = (0x158C - 0xB64) * 16 + 0x05DC = 0xA85C
    #    Le bloc appelle en arriere (0xA7E3, 0xA7EF, 0xA849) : on remonte.
    start = int(sys.argv[1], 0) if len(sys.argv) > 1 else 0xA7C0
    dump(start, len(BODY) - start, f"decompresseur, depuis IMG:{start:04X}")
