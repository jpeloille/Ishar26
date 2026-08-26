#!/usr/bin/env python3
"""Desassembleur 16 bits en descente recursive pour l'image depaquetee d'Ishar 1.

Le balayage lineaire se desynchronise sur les donnees ; on ne suit donc que les
chemins reellement atteignables. Particularite d'Ishar : on n'entre dans les
gestionnaires de la VM que par `call word ptr cs:[bx + 0x24]`, et dans les
gestionnaires de mode que par `jmp word ptr cs:[di + 0x1F2]`. Sans amorcage
explicite sur ces tables, toute la machine virtuelle reste invisible.

Adressage : image relative a la base de chargement, notation IMG:xxxx (FINDINGS
§1). L'image tient dans un seul segment.

Entree : IMG:25E5, prologue canonique (FINDINGS §4d).
"""
import collections
import json
import sys

from capstone import *
from capstone.x86 import *

IMG = open(sys.argv[1] if len(sys.argv) > 1 else "out/START.unpacked.bin", "rb").read()
END = len(IMG)

ENTRY      = 0x25E5   # prologue                       (§4d)
VM_LOOP    = 0x26EB   # boucle d'interpretation        (§11)
DISPATCH   = 0x0024   # table des opcodes, indexee x2  (§11)
MODES      = 0x01F2   # table des modes, indexee x1    (§12)
MODE_MAX   = 0x74     # dernier mode classe            (§12)
DECODEURS  = [0x699E, 0x69A6, 0x69A9, 0x69AB, 0x69B5, 0x69B8]   # (§12)

# Les tables byte-indexees relevees au §12, chacune designee par un unique saut
# indirect. Leur seule borne lisible est la base de la table suivante.
#
# Deux des dix bases citees au §12 sont ecartees : 0x0460 et 0x0487 tombent dans
# le bloc de dispositions de clavier qui commence vers 0x039A (§6) et leurs
# "entrees" sont des paires d'octets ASCII ("JH", "LK", "%:"), pas des adresses.
TABLES = [0x0024, 0x01F2, 0x0268, 0x0274, 0x0284, 0x0294, 0x029C,
          0x02A4, 0x02D8, 0x039A]
AMORCABLES = [0x0268, 0x0274, 0x0284, 0x0294, 0x029C, 0x02A4, 0x02D8]

word = lambda o: IMG[o] | (IMG[o + 1] << 8)

# --- les deux tables se chevauchent -----------------------------------------
# La table des modes occupe 0x01F2..0x0266 : c'est lu dans `jmp word ptr
# cs:[di + 0x1F2]` (IMG:69B0), di valant l'octet de mode sans doublement.
# La table des opcodes ne peut donc pas depasser 0x01F2, soit
# (0x1F2 - 0x24) / 2 = 231 entrees : opcodes 0x00..0xE6.
NB_OPCODES = (MODES - DISPATCH) // 2

OPCODES = [word(DISPATCH + 2 * i) for i in range(NB_OPCODES)]
MODE_TGT = {m: word(MODES + m) for m in range(0, MODE_MAX + 2, 2)}

md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

STOP = {"ret", "retf", "iret", "iretd", "hlt"}
UNCOND = {"jmp"}
COND = ("j", "loop")

insns = {}                                  # addr -> (mnemonic, op_str, size)
xrefs = collections.defaultdict(set)        # cible -> {source}
calls = collections.defaultdict(set)        # appele -> {appelant}
unresolved = []                             # (addr, texte) indirects non resolus
ints = collections.defaultdict(set)         # numero d'int -> {addr}
ports = collections.defaultdict(set)
imm_words = collections.defaultdict(set)
mem_disp = collections.defaultdict(set)
jumptables = {}                             # addr du jmp -> (base, [cibles])


def resolve_jumptable(a, base):
    """Table byte-indexee designee par `jmp word ptr cs:[reg + base]`.

    Faute de borne lue dans le code, on s'arrete a la base de la table suivante
    (§12) et sur la premiere entree qui ne designe pas du code plausible.
    """
    tg = lire_table(base)
    jumptables[a] = (base, tg)
    return tg


def lire_table(base):
    """Entrees d'une table byte-indexee, de `base` a la table suivante.

    Une table se termine sur quatre entrees nulles consecutives apres au moins
    une entree valide : c'est ainsi que 0x02D8 s'arrete avant les dispositions
    de clavier. Les entrees nulles de tete (indices inutilises) sont ignorees
    sans arreter la lecture.
    """
    fin = min([t for t in TABLES if t > base] or [base + 0x100])
    tg, zeros, o = [], 0, base
    while o + 1 < fin:
        t = word(o)
        if t == 0:
            zeros += 1
            if tg and zeros >= 4:
                break
        elif 0x20 <= t < END:
            tg.append(t)
            zeros = 0
        else:
            break
        o += 2
    return tg


def scan(entries):
    work = list(entries)
    seen = set()
    while work:
        a = work.pop()
        while True:
            if a in seen or not (0 <= a < END):
                break
            try:
                i = next(md.disasm(IMG[a:a + 16], a))
            except StopIteration:
                break
            seen.add(a)
            insns[a] = (i.mnemonic, i.op_str, i.size)
            m = i.mnemonic

            for op in i.operands:
                if op.type == X86_OP_IMM:
                    if m not in ("call", "jmp") and not m.startswith("j"):
                        imm_words[op.imm & 0xFFFF].add(a)
                elif op.type == X86_OP_MEM and op.mem.disp:
                    mem_disp[op.mem.disp & 0xFFFF].add(a)
            if m in ("in", "out"):
                for op in i.operands:
                    if op.type == X86_OP_IMM:
                        ports[op.imm].add(a)
            if m == "int":
                ints[i.operands[0].imm].add(a)

            nxt = a + i.size

            if m == "call":
                op = i.operands[0]
                if op.type == X86_OP_IMM:
                    t = op.imm & 0xFFFF
                    calls[t].add(a)
                    xrefs[t].add(a)
                    if 0 <= t < END:
                        work.append(t)
                else:
                    unresolved.append((a, f"{m} {i.op_str}"))
                a = nxt
                continue

            if m.startswith(COND) or m in ("jcxz",):
                op = i.operands[0]
                if op.type == X86_OP_IMM:
                    t = op.imm & 0xFFFF
                    xrefs[t].add(a)
                    if 0 <= t < END:
                        work.append(t)
                elif m == "jmp" and op.type == X86_OP_MEM and op.mem.disp:
                    for t in resolve_jumptable(a, op.mem.disp & 0xFFFF):
                        xrefs[t].add(a)
                        work.append(t)
                else:
                    unresolved.append((a, f"{m} {i.op_str}"))
                if m in UNCOND:
                    break
                a = nxt
                continue

            if m in STOP:
                break
            a = nxt
    return seen


def vecteurs_installes():
    """Gestionnaires poses par int 21h AH=25h (Set Interrupt Vector, DS:DX).

    Deuxieme passe sur le desassemblage : pour chaque site `int 0x21`, on
    remonte les instructions decodees qui precedent, a la recherche du couple
    (AH = 0x25, DX = adresse). Le programme tenant dans un seul segment, DX
    porte l'offset du gestionnaire.

    `lea dx, [imm]` precede de `mov ax, cs / mov ds, ax` pose un gestionnaire du
    programme. `lds dx, ptr ss:[...]` recharge un vecteur sauvegarde : c'est une
    restauration a la sortie, pas une installation, et il n'y a rien a amorcer.
    """
    trouves, restaures = {}, set()
    ordre = sorted(insns)
    pos = {a: k for k, a in enumerate(ordre)}

    def imm(txt):
        """Immediat capstone : hexa prefixe ou decimal nu."""
        try:
            return int(txt.strip(), 0)
        except ValueError:
            return None

    for a in sorted(ints.get(0x21, ())):
        vec = dx = None
        restaure = False
        for k in range(pos[a] - 1, max(pos[a] - 16, -1), -1):
            mn, ops, _ = insns[ordre[k]]
            if mn == "int":
                break
            reg, _, val = ops.partition(", ")
            if mn == "lds" and reg == "dx" and dx is None:
                restaure, dx = True, -1
            elif mn == "lea" and reg == "dx" and dx is None:
                dx = imm(val.strip("[]"))
            elif mn != "mov":
                continue
            elif reg == "dx" and dx is None:
                dx = imm(val)
                if dx is None:          # `mov dx, word ptr cs:[...]` : restauration
                    restaure, dx = True, -1
            elif reg == "ah" and vec is None:
                if imm(val) != 0x25:
                    break
                vec = -1
            elif reg == "ax" and vec is None:
                v = imm(val)
                if v is None or v >> 8 != 0x25:
                    break
                vec = v & 0xFF
            elif reg == "al" and vec == -1:
                vec = imm(val)
        if vec is None or vec is True or vec < 0:
            continue
        if restaure:
            restaures.add(vec)
        elif dx is not None and 0 < dx < END:
            trouves[vec] = dx
    return trouves, restaures


# --- passe 1 ----------------------------------------------------------------
amorces = [ENTRY, VM_LOOP]
amorces += [t for t in OPCODES if 0 < t < END]
amorces += DECODEURS
amorces += [t for t in MODE_TGT.values() if 0 < t < END]
scan(amorces)

# --- passe 1 bis : tables byte-indexees du §12 ------------------------------
# Les sept tables listees plus haut designent du code (IMG:6DF4..762B) que la
# descente ne peut pas atteindre autrement : les sauts indirects qui les
# utilisent vivent eux-memes dans ce code. On amorce donc depuis les tables.
for base in AMORCABLES:
    cibles = lire_table(base)
    jumptables.setdefault(f"table {base:#06x}", (base, cibles))
    scan(cibles)

# --- passe 2 : gestionnaires d'interruption, jusqu'au point fixe -------------
vecteurs, restaures = {}, set()
while True:
    v, r = vecteurs_installes()
    restaures |= r
    neufs = {k: t for k, t in v.items() if t not in insns}
    vecteurs.update(v)
    if not neufs:
        break
    scan(list(neufs.values()))

# --- extents mesures des gestionnaires d'opcode -----------------------------
bornes = sorted(set(t for t in OPCODES if 0 < t < END))
suivant = {a: (bornes[k + 1] if k + 1 < len(bornes) else END)
           for k, a in enumerate(bornes)}


def flot(entree, limite):
    """Adresses atteintes depuis `entree` sans suivre les `call`."""
    vus, work = set(), [entree]
    while work:
        a = work.pop()
        while a in insns and a not in vus:
            vus.add(a)
            mn, ops, sz = insns[a]
            if mn in STOP:
                break
            if mn == "call":
                a += sz
                continue
            if mn.startswith(COND):
                op = ops.split(",")[0].strip()
                if op.startswith("0x"):
                    t = int(op, 16)
                    if t in insns and t not in vus:
                        work.append(t)
                if mn in UNCOND:
                    break
            a += sz
    return vus


extents = {}
for h in bornes:
    if h not in insns:
        continue
    vus = flot(h, suivant[h])
    propres = {x for x in vus if h <= x < suivant[h]}
    etrangers = sorted(vus - propres)
    fin = max(propres) + insns[max(propres)][2] if propres else h
    extents[h] = {
        "fin_mesuree": fin,
        "debut_suivant": suivant[h],
        "contigu": fin == suivant[h],
        "queues_externes": [[t, len(xrefs.get(t, ()))] for t in etrangers[:8]],
    }

# --- couverture -------------------------------------------------------------
cov = bytearray(END)
for a, (mn, ops, sz) in insns.items():
    for k in range(sz):
        if a + k < END:
            cov[a + k] = 1

runs, cur = [], None
for off in range(END + 1):
    v = cov[off] if off < END else -1
    if cur is None or v != cur[0]:
        if cur is not None:
            runs.append((cur[0], cur[1], off))
        cur = (v, off)
gaps = [(s, e) for v, s, e in runs if v == 0 and e - s >= 32]

# --- rapport ----------------------------------------------------------------
code_bytes = sum(cov)
CODE_END = max(a + insns[a][2] for a in insns)
code_region = sum(cov[:CODE_END])
sortie = []
P = sortie.append
P(f"image                 : {END} octets ({END:#07x})")
P(f"opcodes de la VM      : {NB_OPCODES} (0x00..{NB_OPCODES-1:#04x}), "
  f"{len(set(OPCODES))} gestionnaires distincts")
P(f"instructions          : {len(insns)}")
P(f"octets code           : {code_bytes} / {END}  ({100*code_bytes/END:.1f}%) sur l'image")
P(f"                        {code_region} / {CODE_END}  "
  f"({100*code_region/CODE_END:.1f}%) sur IMG:0000..{CODE_END:04X}, "
  f"derniere instruction decodee")
P(f"indirects non resolus : {len(unresolved)}")
P(f"tables de saut lues   : {len(jumptables)} "
  f"({sum(len(v[1]) for v in jumptables.values())} cibles)")
P("vecteurs installes    : " + (", ".join(f"{k:02X}h->{t:#06x}"
                                          for k, t in sorted(vecteurs.items())) or "aucun"))
P("vecteurs restaures    : " + (", ".join(f"{k:02X}h" for k in sorted(restaures)) or "aucun"))
P("interruptions         : " + ", ".join(f"int {k:#x} x{len(v)}"
                                         for k, v in sorted(ints.items())))
P("ports E/S             : " + ", ".join(f"{k:#x} x{len(v)}"
                                         for k, v in sorted(ports.items())))

nc = [h for h, e in extents.items() if not e["contigu"]]
P(f"\ncontiguite des gestionnaires : {len(extents)-len(nc)}/{len(extents)} contigus, "
  f"{len(nc)} en ecart")
for h in nc[:20]:
    e = extents[h]
    P(f"  IMG:{h:04X}  fin mesuree {e['fin_mesuree']:#06x}  "
      f"suivant {e['debut_suivant']:#06x}  ecart {e['debut_suivant']-e['fin_mesuree']:+d}")

# --- verifications ----------------------------------------------------------
INUTILISES = [0x00, 0x36, 0x37, 0x8B, 0xB2, 0xB3, 0xB4, 0xB5]
P("\n--- verifications ---")
ret_nu = {OPCODES[i] for i in INUTILISES}
P(f"  8 opcodes inutilises -> IMG:26F9 : "
  f"{'oui' if ret_nu == {0x26F9} else 'NON, ' + str(sorted(hex(x) for x in ret_nu))}")
P(f"  entree 4 de la table = 0x0022    : "
  f"{'oui' if OPCODES[4] == 0x0022 else f'NON, {OPCODES[4]:#06x}'}")
P(f"  modes non nuls                   : {sum(1 for t in MODE_TGT.values() if t)}"
  f"/{len(MODE_TGT)} (3C et 3E nulles, §12)")
P(f"  chevauchement des deux tables    : la table des modes occupe "
  f"{MODES:#06x}..{MODES + MODE_MAX + 1:#06x}, celle des opcodes s'arrete a "
  f"{DISPATCH + 2 * NB_OPCODES - 1:#06x}")

# blocs de code jamais atteints : un trou qui se desassemble en entier
orphelins = []
for s_, e_ in gaps:
    if e_ > CODE_END or e_ <= DISPATCH:
        # en dessous de 0x0024 rien n'est ni table ni code : 34 octets quelconques
        # se desassemblent toujours, c'est un artefact du filtre.
        continue
    couvre = sum(i.size for i in md.disasm(IMG[s_:e_], s_))
    if e_ - s_ >= 32 and couvre >= 0.98 * (e_ - s_) and IMG[s_:e_].count(0) < (e_ - s_) // 4:
        orphelins.append((s_, e_, len(xrefs.get(s_, ()))))
P(f"  blocs de code sans xref          : {len(orphelins)}")
for s_, e_, n in orphelins:
    P(f"      IMG:{s_:05X}-{e_:05X}  {e_-s_:4d} o, {n} xref")

P("\n--- zones NON couvertes, >= 32 octets ---")
for s, e in gaps[:40]:
    P(f"  IMG:{s:05X}-{e:05X}  ({e-s:6d} o)")
P(f"  total : {sum(e-s for s, e in gaps)} octets dans {len(gaps)} zones")

rapport = "\n".join(sortie)
print(rapport)
open("out/coverage.txt", "w").write(rapport + "\n")

# --- listing ----------------------------------------------------------------
noms = {ENTRY: "entree", VM_LOOP: "vm_loop"}
for i, t in enumerate(OPCODES):
    noms.setdefault(t, f"op_{i:02X}")
for m, t in MODE_TGT.items():
    if t:
        noms.setdefault(t, f"mode_{m:02X}")
for k, t in vecteurs.items():
    noms[t] = f"isr_{k:02X}"

with open("out/disasm.txt", "w") as f:
    prec = None
    for a in sorted(insns):
        if prec is not None and a != prec:
            f.write(f"\n; ---- {prec:#06x}..{a:#06x} : {a-prec} octets non decodes ----\n\n")
        mn, ops, sz = insns[a]
        if a in noms or a in calls:
            src = sorted(xrefs.get(a, ()))
            f.write(f"\n{noms.get(a, f'sub_{a:04X}')}:"
                    f"   ; xrefs {', '.join(f'{x:#06x}' for x in src[:6])}"
                    f"{' ...' if len(src) > 6 else ''}\n")
        elif a in xrefs:
            f.write(f"loc_{a:04X}:\n")
        f.write(f"IMG:{a:04X}  {IMG[a:a+sz].hex():<14s}  {mn} {ops}\n")
        prec = a + sz

json.dump({
    "image": END,
    "nb_opcodes": NB_OPCODES,
    "opcodes": OPCODES,
    "modes": {f"{m:02X}": t for m, t in MODE_TGT.items()},
    "insns": {str(a): list(v) for a, v in insns.items()},
    "xrefs": {str(k): sorted(v) for k, v in xrefs.items()},
    "calls": {str(k): sorted(v) for k, v in calls.items()},
    "extents": {str(k): v for k, v in extents.items()},
    "vecteurs": {f"{k:02X}": t for k, t in vecteurs.items()},
    "vecteurs_restaures": sorted(restaures),
    "code_end": CODE_END,
    "gaps": gaps,
    "orphelins": orphelins,
    "unresolved": unresolved,
    "jumptables": {str(k): [v[0], v[1]] for k, v in jumptables.items()},
    "ints": {str(k): sorted(v) for k, v in ints.items()},
    "ports": {str(k): sorted(v) for k, v in ports.items()},
    "imm_words": {str(k): sorted(v) for k, v in imm_words.items()},
    "mem_disp": {str(k): sorted(v) for k, v in mem_disp.items()},
}, open("out/disasm.json", "w"))
print("\n-> out/disasm.txt, out/disasm.json, out/coverage.txt")
