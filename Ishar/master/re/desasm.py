#!/usr/bin/env python3
"""Desassemble un fragment de l'image depaquetee. `dis.py <IMG> [n]`."""
import os, sys, capstone
d = open(os.path.join(os.path.dirname(__file__), 'out/START.unpacked.bin'), 'rb').read()
a = int(sys.argv[1], 16); n = int(sys.argv[2]) if len(sys.argv) > 2 else 40
for i in capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_16).disasm(d[a:a + n * 4], a):
    print("IMG:%05X  %-20s %s %s" % (i.address, i.bytes.hex(' '), i.mnemonic, i.op_str))
    n -= 1
    if n <= 0: break
