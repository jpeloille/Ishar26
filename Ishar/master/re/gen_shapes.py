#!/usr/bin/env python3
"""Sequence ordonnee de consommation du flux pour chaque opcode.

count_operands2.py etablit COMBIEN un gestionnaire consomme (operandes, octets
directs) mais pas DANS QUEL ORDRE. Or l'ordre compte : l'opcode 5A appelle le
decodeur PUIS lit deux octets (IMG:05359 call 69A6, IMG:05369 lodsw), quand les
opcodes 05..0A lisent leurs octets d'abord. Un franchisseur qui suppose
« octets directs puis operandes » se desynchronise sur 5A.

Ce script suit le chemin principal de chaque gestionnaire (fall-through
prioritaire, sauts directs suivis, arret sur ret / retour boucle / saut
terminal dans le decodeur) et emet la sequence d'evenements :

    d<N>  N octets lus directement (lodsb, lodsw, inc si, add si,imm)
    o     un appel au decodeur d'operandes

Sortie : out/opcode_shapes.json  { "90": {"shape": ["o","d2"], "paths_agree": true} }

Les chemins alternatifs sont explores aussi ; si leurs sequences different,
paths_agree vaut false et le franchisseur doit traiter l'opcode comme ambigu.
"""
import json
from capstone import *

U = open("out/START.unpacked.bin", "rb").read()
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

word = lambda o: U[o] | (U[o + 1] << 8)
TBL = [word(0x0024 + 2 * i) for i in range(256)]
DEC = {0x69A6, 0x699E, 0x69A9, 0x69AB, 0x69B5, 0x69B8}
SORTIES = {0x26EB, 0x26F7, 0x2632, 0x264C, 0x26E8}
FIN = {"ret", "retf", "iret"}
COND = {"je", "jne", "jz", "jnz", "jb", "jae", "ja", "jbe", "jl", "jge",
        "jg", "jle", "js", "jns", "jo", "jno", "jp", "jnp", "jcxz",
        "loop", "loope", "loopne"}

_cache = {}


def une(pc):
    if pc not in _cache:
        seq = list(md.disasm(U[pc:pc + 16], pc))
        _cache[pc] = seq[0] if seq else None
    return _cache[pc]


def chemins(entree, maxi=4000):
    """Enumere les sequences d'evenements des chemins entree -> sortie."""
    resultats = set()
    pile = [(entree, (), frozenset(), None)]
    vus = 0
    incertain = False
    while pile and vus < maxi:
        pc, seq, chemin, cx_imm = pile.pop()
        while True:
            vus += 1
            i = une(pc)
            if i is None or pc in chemin or vus >= maxi:
                break
            chemin = chemin | {pc}
            m, ops = i.mnemonic, i.op_str
            direct = (ops.startswith("0x") and "," not in ops
                      and ":" not in ops and " " not in ops)
            cible = int(ops, 16) if direct else None

            if m == "lodsb":
                seq = seq + (("d", 1),)
            elif m == "lodsw":
                seq = seq + (("d", 2),)
            elif m.endswith("movsb"):
                # rep movsb copie depuis ds:si : consommation du flux. cx vient
                # d'un `mov cx, imm` anterieur — l'op 46 copie ainsi ses 32
                # octets de charge (IMG:02E00 mov cx,0x20 / IMG:02E08 rep movsb).
                # capstone rend le mnemonique « rep movsb », prefixe compris.
                rep = 0xF3 in i.prefix
                n = cx_imm if rep else 1
                seq = seq + (("d", n if n is not None else 1),)
                if rep and cx_imm is None:
                    incertain = True
            elif m.endswith("movsw"):
                rep = 0xF3 in i.prefix
                n = (cx_imm * 2 if cx_imm is not None else None) if rep else 2
                seq = seq + (("d", n if n is not None else 2),)
                if rep and cx_imm is None:
                    incertain = True
            elif m == "mov" and ops.startswith("cx, 0x"):
                cx_imm = int(ops[4:], 16)
            elif m == "mov" and ops.startswith("cx, ") and ops[4:].isdigit():
                cx_imm = int(ops[4:])
            elif m == "mov" and ops.startswith("cx, ") or m in ("loop",):
                cx_imm = None
            elif m == "inc" and ops == "si":
                seq = seq + (("d", 1),)
            elif m == "add" and ops.startswith("si, "):
                v = ops[4:]
                if v.startswith("0x"):
                    seq = seq + (("d", int(v, 16)),)
                elif v.isdigit():
                    seq = seq + (("d", int(v)),)
                # add si, ax : le saut lui-meme, pas une lecture

            if pc in SORTIES:
                resultats.add(seq)
                break
            if m == "call" and direct and cible in DEC:
                seq = seq + (("o",),)
            elif m in FIN:
                resultats.add(seq)
                break
            elif m == "jmp" and direct:
                if cible in DEC:
                    resultats.add(seq + (("o",),))
                    break
                pc = cible
                continue
            elif m == "jmp":
                resultats.add(seq)      # saut indirect : chemin non suivi
                break
            elif m in COND and direct:
                pile.append((cible, seq, chemin, cx_imm))
            pc = i.address + i.size
    return resultats, incertain


def compresse(seq):
    """Fusionne les octets directs consecutifs : d1 d2 -> d3."""
    out = []
    for ev in seq:
        if ev[0] == "d" and out and out[-1][0] == "d":
            out[-1] = ("d", out[-1][1] + ev[1])
        else:
            out.append(list(ev))
    return ["o" if e[0] == "o" else f"d{e[1]}" for e in out]


res = {}
for op in range(256):
    bruts, incertain = chemins(TBL[op])
    seqs = {tuple(compresse(s)) for s in bruts}
    non_vides = sorted(seqs, key=lambda s: (-len(s), s))
    principal = list(non_vides[0]) if non_vides else []
    res[op] = {"handler": TBL[op],
               "shape": principal,
               "paths_agree": len(seqs) <= 1 and not incertain}

json.dump(res, open("out/opcode_shapes.json", "w"), indent=0)

accord = sum(1 for v in res.values() if v["paths_agree"])
ordre_mixte = [op for op, v in res.items()
               if any(e == "o" for e in v["shape"])
               and any(e.startswith("d") for e in v["shape"])]
inverse = [op for op in ordre_mixte if res[op]["shape"][0] == "o"]
print(f"{accord} opcodes a chemins concordants sur 256")
print(f"{len(ordre_mixte)} opcodes melant operandes et octets directs, "
      f"dont {len(inverse)} en ordre « operande d'abord » :")
print("  " + " ".join(f"{op:02X}" for op in sorted(inverse)))
