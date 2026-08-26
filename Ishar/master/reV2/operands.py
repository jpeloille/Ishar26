#!/usr/bin/env python3
"""Analyse du decodeur d'operandes de la VM d'Ishar.

Point d'entree IMG:69A6, appele par 233 des 256 gestionnaires d'opcodes :

    69A6  mov bx, 277C
    69A9  mov cx, dx            <- point d'entree secondaire
    69AB  sub ax, ax
    69AD  lodsb                 <- octet de mode, lu dans le bytecode
    69AE  mov di, ax
    69B0  jmp word ptr cs:[di + 01F2]

`di` recoit l'octet brut, sans doublement : la table est indexee en octets,
donc les octets de mode sont pairs. Elle s'etend de 0x01F2 a 0x0268 (base de
la table suivante), soit les modes 0x00 a 0x74.

Ce script desassemble chaque gestionnaire de mode et compte ce qu'il consomme
dans le flux de bytecode. Les bornes sont donnees par la contiguite.
"""
import sys
from capstone import *

U = open("out/START.unpacked.bin", "rb").read()
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

word = lambda o: U[o] | (U[o + 1] << 8)
TAB = 0x01F2
MODES = list(range(0, 0x76, 2))
ENT = {m: word(TAB + m) for m in MODES}

# bornes : gestionnaires contigus, la fin de l'un est le debut du suivant
addrs = sorted({a for a in ENT.values() if a})
extent = {a: (addrs[i + 1] if i + 1 < len(addrs) else a + 0x30)
          for i, a in enumerate(addrs)}
owner = {}
for m, a in ENT.items():
    owner.setdefault(a, []).append(m)


def consumed(seq):
    """Octets de bytecode lus par ce gestionnaire.

    Deux precautions, imposees par ce qu'on lit dans les gestionnaires :

    - `si` est detourne le temps d'une copie : mode 0A fait `push si /
      mov si,bp / add si,ax / ... lodsb ... / pop si`. Le `lodsb` interne lit
      **la variable**, pas le flux de bytecode. On ignore donc tout entre
      `push si` et `pop si`.
    - une boucle de copie de chaine (mode 04) consomme un nombre d'octets
      **variable**, termine par un zero. On le signale au lieu de compter.
    """
    n, sortant, detourne, chaine = 0, False, False, False
    for i in seq:
        m, ops = i.mnemonic, i.op_str
        if m == "push" and ops == "si":
            detourne = True
            continue
        if m == "pop" and ops == "si":
            detourne = False
            continue
        if m in ("lodsb", "lodsw", "inc") and detourne:
            continue
        if m == "lodsb":
            n += 1
        elif m == "lodsw":
            n += 2
        elif m == "inc" and ops == "si":
            n += 1
        elif m == "jne" and not detourne:
            # boucle de copie : le lodsb precedent se repete jusqu'au zero
            tgt = int(ops, 16) if ops.startswith("0x") else None
            if tgt is not None and tgt < i.address:
                chaine = True
        elif m in ("call", "jmp"):
            if not ops.startswith("0x"):
                sortant = True
            elif m == "call":
                sortant = True
    return ("variable" if chaine else n), sortant


def touche_si(a, vus=None, prof=0):
    """Un sous-programme lit-il le flux de bytecode ? Suivi transitif des appels.

    Les routines d'indexation (IMG:6C2E, 6C5B, 6C8A) lisent `ss:[bx]`, la pile
    d'indices, et jamais `si` : elles ne consomment aucun octet de bytecode.
    Un appel sortant n'implique donc pas une consommation inconnue.
    """
    if vus is None:
        vus = set()
    if a in vus or prof > 4:
        return False
    vus.add(a)
    detourne = False
    for i in md.disasm(U[a:a + 0x80], a):
        m, ops = i.mnemonic, i.op_str
        if m == "push" and ops == "si":
            detourne = True
        elif m == "pop" and ops == "si":
            detourne = False
        elif m in ("lodsb", "lodsw") and not detourne:
            return True
        elif m == "call" and ops.startswith("0x"):
            if touche_si(int(ops, 16), vus, prof + 1):
                return True
        elif m in ("ret", "retf"):
            break
    return False


av = [a for a in sys.argv[1:] if not a.startswith("--")]
lo = int(av[0], 0) if len(av) > 0 else 0x0000
hi = int(av[1], 0) if len(av) > 1 else 0x0036

if "--table" in sys.argv:
    print("mode  gestionnaire  octets de bytecode consommes")
    for m in MODES:
        a = ENT[m]
        if not a:
            print(f"  {m:02X}   ---           entree nulle")
            continue
        seq = list(md.disasm(U[a:min(extent[a], a + 0x40)], a))
        n, sortant = consumed(seq)
        note = ""
        if sortant:
            cibles = [int(i.op_str, 16) for i in seq
                      if i.mnemonic == "call" and i.op_str.startswith("0x")]
            if any(touche_si(c) for c in cibles):
                note = "  + appel qui lit le flux : A VERIFIER"
            else:
                note = "  (appels sans lecture du flux)"
        print(f"  {m:02X}   IMG:{a:04X}      {str(n):<8}{note}")
    sys.exit(0)

for a in addrs:
    ms = [m for m in owner[a] if lo <= m < hi]
    if not ms:
        continue
    end = min(extent[a], a + 0x40)
    seq = list(md.disasm(U[a:end], a))
    n, sortant = consumed(seq)
    tag = f"{n} o" + (" + sortant" if sortant else "")
    print(f"--- mode {' '.join(f'{m:02X}' for m in ms)}  ->  IMG:{a:04X}"
          f"  [{tag}] ---")
    for i in seq:
        print(f"   {i.address:05X}  {' '.join(f'{b:02x}' for b in i.bytes):<14} "
              f"{i.mnemonic:<7} {i.op_str}")
