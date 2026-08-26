#!/usr/bin/env python3
"""Recherche ciblee de la routine de chargement .IO dans l'image depaquetee.

Trois pistes, par ordre de rendement :
  1. les sites INT 21h et la fonction DOS demandee (AH)
  2. les references aux chaines "main.io" / "blancpc.io"
  3. les comparaisons immediates a 0xA1, le marqueur de compression
"""
import re
from capstone import *

U = open("out/START.unpacked.bin", "rb").read()

md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL


def ctx(addr, back=24, fwd=6):
    """Desassemble en arriere depuis addr en cherchant l'alignement qui tombe pile."""
    for start in range(addr - back, addr):
        out, a = [], start
        for i in md.disasm(U[start:addr + fwd], start):
            out.append(i)
            a = i.address + i.size
            if i.address == addr:
                return out
        if a != addr:
            continue
    return list(md.disasm(U[addr:addr + fwd], addr))


print("=== 1. sites INT 21h ===")
for m in re.finditer(rb'\xcd\x21', U):
    a = m.start()
    ins = ctx(a)
    txt = " ; ".join(f"{i.mnemonic} {i.op_str}".strip() for i in ins[-5:])
    print(f"  IMG:{a:05X}  {txt}")

print("\n=== 2. chaines et leurs references ===")
for name in (b"main.io", b"blancpc.io"):
    for m in re.finditer(re.escape(name) + rb'\x00', U):
        off = m.start()
        print(f"  \"{name.decode()}\" a IMG:{off:05X}")
        lo, hi = off & 0xFF, off >> 8
        pat = bytes([lo, hi])
        refs = [x.start() for x in re.finditer(re.escape(pat), U)]
        print(f"     mot {off:04X} present {len(refs)} fois : "
              + ", ".join(f"{r:05X}" for r in refs[:12]))

print("\n=== 3. comparaisons immediates a 0xA1 ===")
# cmp al,A1 (3c a1) | cmp ah,A1 (80 fc a1) | cmp byte[..],A1 | mov al,A1 (b0 a1)
for pat, desc in ((rb'\x3c\xa1', 'cmp al,0A1'),
                  (rb'\x80\xfc\xa1', 'cmp ah,0A1'),
                  (rb'\xb0\xa1', 'mov al,0A1'),
                  (rb'\x3d\xa1', 'cmp ax,..A1')):
    for m in re.finditer(pat, U):
        a = m.start()
        ins = ctx(a, back=16, fwd=8)
        txt = " ; ".join(f"{i.mnemonic} {i.op_str}".strip() for i in ins[-4:])
        print(f"  IMG:{a:05X}  [{desc}]  {txt}")
