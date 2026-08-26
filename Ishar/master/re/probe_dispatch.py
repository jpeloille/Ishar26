#!/usr/bin/env python3
"""Recherche de la boucle d'interpretation et de sa table de dispatch.

On cherche les sauts indirects `jmp r/m16` (FF /4) et `jmp far m16:16` (FF /5),
puis on desassemble en amont pour voir comment l'index est fabrique.
Une boucle de VM a une signature nette : lecture d'un octet d'opcode, mise a
l'echelle (x2 ou x4), saut indirect sur une table.
"""
import re
from capstone import *

U = open("out/START.unpacked.bin", "rb").read()
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL


def back(addr, span=40, fwd=8):
    """Desassemble en amont en retenant l'alignement qui tombe pile sur addr."""
    best = None
    for start in range(max(0, addr - span), addr):
        seq, a = [], start
        for i in md.disasm(U[start:addr + fwd], start):
            seq.append(i)
            a = i.address + i.size
            if i.address == addr:
                break
        if seq and any(i.address == addr for i in seq):
            if best is None or len(seq) > len(best):
                best = seq
    return best or list(md.disasm(U[addr:addr + fwd], addr))


hits = []
for m in re.finditer(rb'\xff', U):
    a = m.start()
    if a + 1 >= len(U):
        continue
    modrm = U[a + 1]
    reg = (modrm >> 3) & 7
    if reg not in (4, 5):                 # /4 = jmp near, /5 = jmp far
        continue
    mod, rm = modrm >> 6, modrm & 7
    if mod == 3 and reg == 4:             # jmp reg : indirect mais sans table
        kind = "jmp reg"
    elif mod == 3:
        continue
    else:
        kind = "jmp mem"
    hits.append((a, kind))

print(f"=== {len(hits)} sauts indirects candidats ===\n")
for a, kind in hits:
    seq = back(a)
    ins = [i for i in seq if i.address <= a]
    if not ins or ins[-1].address != a:
        continue
    tail = ins[-6:]
    txt = "  ".join(f"{i.mnemonic} {i.op_str}".strip() for i in tail)
    print(f"IMG:{a:05X}  [{kind}]")
    print(f"     {txt}")
