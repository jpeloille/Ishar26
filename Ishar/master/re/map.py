#!/usr/bin/env python3
"""Cartographie de START.EXE depaquete.

Descente recursive depuis tous les points d'entree connus, inventaire des
fonctions avec leurs bornes, graphe d'appels, metriques de couverture.

Points d'entree (FINDINGS.md §11, §16) :
  IMG:25E5    prologue du programme
  IMG:0x0024  table de dispatch de la VM, 256 entrees indexees op*2
  IMG:0x01F2  table des modes du decodeur, indexee par l'octet non double
  9 autres tables byte-indexees, chacune designee par un saut indirect unique
  les gestionnaires d'interruption installes, jamais cibles d'un `call`

Un `call` est une arete du graphe, pas une continuation : on ne l'inline pas.
Un `jmp` direct est suivi -- les gestionnaires partagent leurs queues (§13).
Les sauts et appels indirects sont comptes mais non suivis ; leurs cibles
viennent des tables amorcees ci-dessus.
"""
import json
import sys
from collections import defaultdict, Counter

from capstone import *
from capstone.x86 import X86_OP_IMM

U = open("out/START.unpacked.bin", "rb").read()
N = len(U)
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

word = lambda o: U[o] | (U[o + 1] << 8)

# --------------------------------------------------------------------------
# Points d'entree
# --------------------------------------------------------------------------
ENTREE = 0x25E5
T_OPCODES = 0x0024
T_MODES = 0x01F2
AUTRES_TABLES = [0x0268, 0x0274, 0x0284, 0x0294, 0x029C,
                 0x02A4, 0x02D8, 0x0460, 0x0487]

CODE_MIN, CODE_MAX = 0x0020, N          # plage plausible pour une adresse de code


def vecteurs_installes():
    """Repere les appels DOS 25h (set interrupt vector) et leur gestionnaire.

    AL = numero du vecteur, DS:DX = gestionnaire. Deux formes d'amorcage de AX :
        B8 nn 25        mov ax, 25nnh
        B4 25 / B0 nn   mov ah,25h  puis  mov al,nn   (ordre indifferent)
    On remonte ensuite au dernier `mov dx, imm16` (BA lo hi) qui precede.

    Les gestionnaires installes ne sont jamais la cible d'un `call` et
    resteraient invisibles a une descente partie du seul point d'entree.
    """
    trouves = {}

    def dx_precedent(i):
        for back in range(3, 48):
            j = i - back
            if j < 0:
                return None
            if U[j] == 0xBA:                            # mov dx, imm16
                v = word(j + 1)
                return v if CODE_MIN <= v < CODE_MAX else None
        return None

    for i in range(N - 2):
        if not (U[i] == 0xCD and U[i + 1] == 0x21):
            continue
        num = None
        # remonte a la recherche de l'amorcage de AH=25h et de AL
        for back in range(2, 24):
            j = i - back
            if j < 0:
                break
            if U[j] == 0xB8 and U[j + 2] == 0x25:       # mov ax,25nnh
                num = U[j + 1]
                break
            if U[j] == 0xB4 and U[j + 1] == 0x25:       # mov ah,25h
                for k in range(max(0, j - 12), min(N - 1, j + 14)):
                    if U[k] == 0xB0:                    # mov al,nn
                        num = U[k + 1]
                        break
                break
        if num is None:
            continue
        cible = dx_precedent(i)
        if cible is not None:
            trouves.setdefault(num, []).append((i, cible))
    return trouves


def entrees_table(base, fin, pas):
    """Lit une table d'adresses et ne garde que les cibles plausibles."""
    out = []
    o = base
    while o + 1 < fin:
        v = word(o)
        if CODE_MIN <= v < CODE_MAX:
            out.append(v)
        o += pas
    return out


# --------------------------------------------------------------------------
# Descente recursive
# --------------------------------------------------------------------------
_cache = {}


def une(pc):
    if pc not in _cache:
        seq = list(md.disasm(U[pc:pc + 16], pc))
        _cache[pc] = seq[0] if seq else None
    return _cache[pc]


FIN = {"ret", "retf", "iret", "iretd", "hlt"}
COND = {"je", "jne", "jz", "jnz", "jb", "jae", "ja", "jbe", "jl", "jge",
        "jg", "jle", "js", "jns", "jo", "jno", "jp", "jnp", "jcxz",
        "loop", "loope", "loopne"}


LOINTAINS_REJETES = []


def pointeurs_globaux():
    """Pointeurs de fonction ranges dans un global, puis appeles indirectement.

    Motif : `mov ax, imm16` suivi de peu de `mov [cs|ss]:[imm16], ax`. C'est
    ainsi que les pilotes sont selectionnes a l'initialisation (cf. IMG:008E7,
    `mov ss:[0B5C], ax`), et un `call word ptr ss:[0B5C]` n'a pas de
    deplacement `+ 0x` : il echappe a la detection des tables.
    """
    out = {}
    for i in range(N - 8):
        if U[i] != 0xB8:                       # mov ax, imm16
            continue
        v = word(i + 1)
        if not (CODE_MIN <= v < CODE_MAX) or not plausible(v):
            continue
        for k in range(i + 3, min(i + 14, N - 4)):
            # 36/2E a3 lo hi  =  mov [ss|cs]:[imm16], ax
            if U[k] in (0x36, 0x2E) and U[k + 1] == 0xA3:
                out.setdefault(v, []).append((i, word(k + 2)))
                break
            if U[k] == 0xA3:                   # mov [imm16], ax
                out.setdefault(v, []).append((i, word(k + 1)))
                break
    return out


def cible_directe(i):
    """Cible immediate d'un saut ou d'un appel, en offset lineaire dans l'image.

    L'image depaquetee fait 88 614 octets : elle deborde d'un segment de 64 Ko.
    Le code atteint donc sa moitie haute par des pointeurs lointains
    `seg:off`, ou `seg` est relatif a la base de chargement (les relocations de
    IMG:A8AC y ajoutent le segment reel). L'adresse lineaire dans l'image vaut
    donc `seg * 16 + off`.
    """
    if i.mnemonic in ("ljmp", "lcall"):
        # capstone rend le pointeur lointain « seg, off » (virgule) ; d'autres
        # sorties utilisent « seg:off ». On accepte les deux.
        txt = i.op_str.replace(":", ", ")
        parts = [p.strip() for p in txt.split(",")]
        if len(parts) == 2 and all(p and not p.startswith("[") for p in parts):
            try:
                t = int(parts[0], 16) * 16 + int(parts[1], 16)
            except ValueError:
                return None
            # Meme garde que pour les entrees de table : un `9A` tombant dans
            # des donnees produit un pointeur lointain fantaisiste, et sa cible
            # injecterait une fonction fantome.
            if CODE_MIN <= t < CODE_MAX and plausible(t):
                return t
            LOINTAINS_REJETES.append((i.address, t))
            return None
        return None
    if i.operands and i.operands[0].type == X86_OP_IMM:
        t = i.operands[0].imm
        if CODE_MIN <= t < CODE_MAX:
            return t
    return None


ZERO = "add byte ptr [bx + si], al"     # ce que decodent deux octets nuls


def plausible(a, mini=6):
    """Une adresse est plausible comme entree si elle decode `mini` instructions
    d'affilee sans opcode invalide et sans sortir de l'image.

    Deux octets nuls decodent en `add byte ptr [bx+si], al` : une plage de
    zeros se laisse desassembler indefiniment. Une entree dont les premieres
    instructions ne sont que ce motif tombe dans une zone de donnees, pas dans
    du code -- c'est ce qui produisait des « fonctions » de 2 700 instructions
    sans aucun appelant dans la plage 0x0C000, nulle a 99 %.
    """
    if a + 4 <= N and U[a:a + 4] == b"\0\0\0\0":
        return False
    pc, vrai = a, 0
    for _ in range(mini):
        if not (0 <= pc < N):
            return False
        i = une(pc)
        if i is None or i.mnemonic == "(bad)":
            return False
        if f"{i.mnemonic} {i.op_str}" != ZERO:
            vrai += 1
        if i.mnemonic in FIN:
            return vrai > 0
        pc = i.address + i.size
    return vrai >= mini // 2


DERNIERE_TABLE = 0x0500     # au-dela, la descente ne trouve que du code


def borne_table(base, fin=None, pas=2, trous_max=3):
    """Lit une table de pointeurs entre `base` et `fin`.

    Les tables sont contigues et rangees par adresse croissante (§11) : la
    borne naturelle d'une table est la base de la suivante. Sans cette borne,
    la lecture continue dans le code qui suit et injecte des centaines
    d'adresses fausses.
    """
    if fin is None:
        fin = DERNIERE_TABLE
    out, o, ratés = [], base, 0
    while o + 1 < min(fin, N) and ratés <= trous_max:
        v = word(o)
        if CODE_MIN <= v < CODE_MAX and plausible(v):
            out.append(v)
            ratés = 0
        else:
            ratés += 1
        o += pas
    return out


def bornes_des_tables(bases):
    """Associe a chaque base la base suivante comme borne de fin."""
    tri = sorted(b for b in bases if CODE_MIN <= b < DERNIERE_TABLE)
    return {b: (tri[k + 1] if k + 1 < len(tri) else DERNIERE_TABLE)
            for k, b in enumerate(tri)}


def vecteurs_directs():
    """Ecritures directes dans la table des vecteurs : `mov ds,0` puis
    `mov [bx],dx` / `mov [bx+2],cx` avec bx = numero*4 (cf. IMG:08F6A)."""
    trouves = {}
    for i in range(N - 6):
        # mov bx, imm16 ; mov [bx], dx
        if U[i] == 0xBB and U[i + 3] == 0x89 and U[i + 4] == 0x17:
            v = word(i + 1)
            if v % 4 == 0 and v < 0x400:
                trouves.setdefault(v // 4, []).append(i)
    return trouves


class Carte:
    def __init__(self):
        self.octets = bytearray(N)      # 1 = octet appartenant a une instruction
        self.fonctions = {}             # entree -> {instr, octets, sorties, ...}
        self.appels = defaultdict(set)  # appelant -> {appeles}
        self.appelants = defaultdict(set)
        self.indirects = Counter()      # entree -> nb de call/jmp indirects
        self.bases = Counter()          # base de table -> nb de sites indirects
        self.interruptions = Counter()  # numero -> nb de sites
        self.ports = defaultdict(set)   # port -> {adresses}
        self.file = []
        self.vus = set()
        self.debuts = {}                # adresse -> taille de l'instruction
                                        # (les frontieres VRAIES du flot, dont
                                        # `listing.py` a besoin : un balayage
                                        # lineaire n'est en phase que par chance)

    def ajoute(self, a, origine=None):
        if a is None or not (CODE_MIN <= a < CODE_MAX):
            return
        if a not in self.vus:
            self.vus.add(a)
            self.file.append(a)
        if origine is not None:
            self.appels[origine].add(a)
            self.appelants[a].add(origine)

    def parcours(self, entree):
        """Flot d'une fonction : suit jmp/jcc, s'arrete sur ret, note les call."""
        vus, pile = set(), [entree]
        n_instr = 0
        indirects = 0
        lo, hi = entree, entree
        while pile:
            pc = pile.pop()
            dx_imm = None           # dernier `mov dx, imm16` vu sur ce chemin
            while True:
                if pc in vus or not (0 <= pc < N):
                    break
                i = une(pc)
                if i is None:
                    break
                vus.add(pc)
                self.debuts[pc] = i.size
                n_instr += 1
                lo, hi = min(lo, pc), max(hi, pc + i.size)
                for k in range(i.size):
                    if pc + k < N:
                        self.octets[pc + k] = 1

                m = i.mnemonic
                if m == "int" and i.operands and i.operands[0].type == X86_OP_IMM:
                    self.interruptions[i.operands[0].imm] += 1
                if m == "mov" and i.op_str.startswith("dx, 0x"):
                    dx_imm = int(i.op_str.split(", ")[1], 16)
                if m in ("out", "in"):
                    op = i.op_str
                    if op.startswith("dx, ") or op.endswith(", dx"):
                        p = dx_imm            # port resolu par le dernier mov dx
                    else:
                        t = op.split(", ")[0] if m == "out" else op.split(", ")[1]
                        p = int(t, 16) if t.startswith("0x") else None
                    self.ports[p].add(pc)

                if m in FIN:
                    break
                t = cible_directe(i)
                if m in ("call", "lcall", "jmp", "ljmp") and t is None:
                    # `call word ptr cs:[bx + 0x24]` -> base de table 0x24
                    txt = i.op_str
                    if "+ 0x" in txt and "]" in txt:
                        try:
                            self.bases[int(txt.split("+ 0x")[1].split("]")[0], 16)] += 1
                        except ValueError:
                            pass
                if m == "call" or m == "lcall":
                    if t is not None:
                        self.ajoute(t, origine=entree)
                    else:
                        indirects += 1
                elif m in ("jmp", "ljmp"):
                    if t is None:
                        indirects += 1
                        break
                    pc = t
                    continue
                elif m in COND:
                    if t is not None:
                        pile.append(t)
                    else:
                        indirects += 1
                pc = i.address + i.size
        self.indirects[entree] = indirects
        return {"instr": n_instr, "lo": lo, "hi": hi, "octets": len(vus)}

    def tourne(self, graines):
        for g, _ in graines:
            self.ajoute(g)
        while self.file:
            a = self.file.pop()
            if a in self.fonctions:
                continue
            self.fonctions[a] = self.parcours(a)


# --------------------------------------------------------------------------
# Amorcage
# --------------------------------------------------------------------------
graines = [(ENTREE, "prologue IMG:25E5")]

op_tbl = [word(T_OPCODES + 2 * i) for i in range(256)]
for a in sorted(set(op_tbl)):
    graines.append((a, "gestionnaire d'opcode"))

mode_tbl = [word(T_MODES + m) for m in range(0, 0x76, 2)]
for a in sorted(set(mode_tbl)):
    graines.append((a, "gestionnaire de mode"))

# Les 9 autres tables byte-indexees n'ont pas de borne etablie (§11) : les
# amorcer sur une borne devinee injecte des adresses fausses, qui decodent des
# donnees sur des milliers d'instructions. Desactivees par defaut ; `--tables`
# les rajoute pour mesurer ce qu'elles apportent.
TABLES_INCERTAINES = "--tables" in sys.argv
if TABLES_INCERTAINES:
    bornes = AUTRES_TABLES + [0x0500]
    for k, base in enumerate(AUTRES_TABLES):
        for a in entrees_table(base, bornes[k + 1], 2):
            graines.append((a, f"table {base:#06x}"))

vecs = vecteurs_installes()
for num, sites in sorted(vecs.items()):
    for _, cible in sites:
        graines.append((cible, f"vecteur INT {num:02X}h"))

carte = Carte()
carte.tourne(graines)

# --------------------------------------------------------------------------
# Point fixe : les sauts et appels indirects designent des tables de
# pointeurs. On les borne par plausibilite, on reinjecte leurs entrees comme
# graines, et on recommence tant que la couverture progresse.
# --------------------------------------------------------------------------
TABLES_CONNUES = {T_OPCODES, T_MODES}
tables_vues = set(TABLES_CONNUES)
tours = []
for _ in range(12):
    avant = sum(carte.octets)
    nouvelles = []
    fins = bornes_des_tables(set(carte.bases) | TABLES_CONNUES)
    for base in sorted(carte.bases):
        if base in tables_vues or base not in fins:
            continue
        ent = borne_table(base, fins[base])
        if len(ent) < 2:
            tables_vues.add(base)
            continue
        tables_vues.add(base)
        nouvelles.append((base, len(ent)))
        for a in ent:
            graines.append((a, f"table {base:#06x}"))
            carte.ajoute(a)
    if not carte.file:
        break
    while carte.file:
        a = carte.file.pop()
        if a in carte.fonctions:
            continue
        carte.fonctions[a] = carte.parcours(a)
    apres = sum(carte.octets)
    tours.append((nouvelles, apres - avant))
    if apres == avant and not nouvelles:
        break

# --------------------------------------------------------------------------
# Regions de donnees connues (a exclure de la couverture attendue)
# --------------------------------------------------------------------------
def zones_nulles(mini=256):
    """Plages d'au moins `mini` octets nuls : donnees non initialisees."""
    out, i = [], 0
    while i < N:
        if U[i] == 0:
            j = i
            while j < N and U[j] == 0:
                j += 1
            if j - i >= mini:
                out.append((i, j))
            i = j
        else:
            i += 1
    return out


DONNEES = [(0x0000, 0x0500, "tables de dispatch")]
NULLES = zones_nulles()

# Union, pour ne pas soustraire deux fois une plage nulle situee dans les
# 0x500 premiers octets.
_exclus = bytearray(N)
for a, b, _ in DONNEES:
    for k in range(a, min(b, N)):
        _exclus[k] = 1
for a, b in NULLES:
    for k in range(a, min(b, N)):
        _exclus[k] = 1
oct_donnees = sum(_exclus)

couverts = sum(carte.octets)
total_code = N - oct_donnees

# --------------------------------------------------------------------------
# Trous : plages non atteintes, par taille decroissante
# --------------------------------------------------------------------------
trous = []
i = 0
while i < N:
    if carte.octets[i] == 0:
        j = i
        while j < N and carte.octets[j] == 0:
            j += 1
        trous.append((i, j - i))
        i = j
    else:
        i += 1
trous_gros = sorted((t for t in trous if t[1] >= 64), key=lambda t: -t[1])

# --------------------------------------------------------------------------
# Sous-systemes : ancrages etablis par le dossier
# --------------------------------------------------------------------------
ANCRES = [
    (0x0F550, "pilote VGA — palette / DAC"),
    (0x0F639, "pilote VGA — mode 13h"),
    (0x0FDD5, "pilote EGA — mode 0Dh"),
    (0x0FFA1, "pilote EGA — DAC 16 couleurs"),
    (0x078F9, "chargeur .IO"),
    (0x07B85, "codec .IO"),
    (0x01F97, "DOS open()"),
    (0x0212D, "DOS read()"),
    (0x020B5, "DOS close()"),
    (0x026EB, "VM — boucle d'interpretation"),
    (0x069A6, "VM — decodeur d'operandes"),
    (0x05B1A, "conversion palette ST -> VGA"),
    (0x025E5, "prologue"),
]

if __name__ == "__main__":
    print(f"image depaquetee : {N} octets\n")

    print("=== POINTS D'ENTREE ===")
    par_type = Counter(t for _, t in graines)
    for t, n in par_type.most_common():
        print(f"  {n:>4}  {t}")
    print(f"  {len(graines):>4}  TOTAL ({len(set(g for g, _ in graines))} adresses distinctes)")
    print()

    print("=== VECTEURS D'INTERRUPTION INSTALLES ===")
    for num, sites in sorted(vecs.items()):
        cibles = ", ".join(f"IMG:{c:05X}" for _, c in sites)
        print(f"  INT {num:02X}h  -> {cibles}   (via DOS 25h)")
    for num, sites in sorted(vecteurs_directs().items()):
        print(f"  INT {num:02X}h  -> ecriture directe en 0000:{num*4:04X}, "
              f"{len(sites)} site(s) : {', '.join(f'IMG:{s:05X}' for s in sites[:3])}")
    print()

    print("=== TABLES DE POINTEURS DECOUVERTES ===")
    fins = bornes_des_tables(set(carte.bases) | TABLES_CONNUES)
    for base, n in sorted(carte.bases.items()):
        if base not in fins:
            continue
        ent = borne_table(base, fins[base])
        etiq = {T_OPCODES: "  <- table de dispatch de la VM",
                T_MODES: "  <- table des modes du decodeur"}.get(base, "")
        print(f"  base {base:#06x}  {len(ent):>4} entrees plausibles, "
              f"{n} site(s) indirect(s){etiq}")
    print(f"  ({len(tours)} tours de point fixe, "
          f"gains : {[g for _, g in tours]} octets)")
    print()

    print("=== COUVERTURE ===")
    print(f"  fonctions atteintes        : {len(carte.fonctions)}")
    print(f"  octets couverts            : {couverts} / {N}  ({100*couverts/N:.1f} %)")
    print(f"  zones nulles (>= 256 o)    : {sum(b-a for a,b in NULLES)} o "
          f"en {len(NULLES)} plages — donnees non initialisees")
    print(f"  couverture du code candidat: {couverts} / {total_code}  "
          f"({100*couverts/total_code:.1f} %)")
    print(f"  sauts/appels indirects     : {sum(carte.indirects.values())}")
    print()

    print("=== PLUS GROS TROUS (>= 64 octets, 25 premiers) ===")
    for a, n in trous_gros[:25]:
        print(f"  IMG:{a:05X}..{a+n:05X}  {n:>6} o")
    print(f"  ({len(trous_gros)} trous >= 64 o, {sum(n for _, n in trous_gros)} octets au total)")
    print()

    print("=== INTERRUPTIONS APPELEES ===")
    for num, n in sorted(carte.interruptions.items()):
        print(f"  INT {num:02X}h : {n} sites")
    print()

    print("=== PORTS D'E/S (resolus) ===")
    NOM_PORT = {0x20: "PIC — fin d'interruption", 0x21: "PIC — masque d'IRQ",
                0x40: "PIT canal 0", 0x42: "PIT canal 2 (haut-parleur)",
                0x43: "PIT — mot de commande", 0x61: "haut-parleur — porte",
                0x201: "port jeu", 0x388: "AdLib — adresse", 0x389: "AdLib — donnee",
                0x3C0: "VGA — controleur d'attributs", 0x3C2: "VGA — sortie diverse",
                0x3C4: "VGA — sequenceur", 0x3C5: "VGA — sequenceur (donnee)",
                0x3C8: "VGA — index DAC", 0x3C9: "VGA — donnee DAC",
                0x3CE: "VGA — controleur graphique", 0x3CF: "VGA — ctrl graphique (donnee)",
                0x3D4: "VGA — CRTC", 0x3D5: "VGA — CRTC (donnee)",
                0x3DA: "VGA — statut / retour vertical"}
    for p, s in sorted(carte.ports.items(), key=lambda kv: -len(kv[1])):
        if p is None:
            print(f"  {'(dx non resolu)':<26} {len(s):>4} sites")
        else:
            print(f"  {p:#06x} {NOM_PORT.get(p,''):<20} {len(s):>4} sites")
    print()

    print("=== 20 PLUS GROSSES FONCTIONS ===")
    gros = sorted(carte.fonctions.items(), key=lambda kv: -kv[1]["instr"])[:20]
    for a, f in gros:
        etiq = ""
        for adr, nom in ANCRES:
            if adr == a:
                etiq = "  <- " + nom
        print(f"  IMG:{a:05X}  {f['instr']:>5} instr  "
              f"[{f['lo']:05X}..{f['hi']:05X}]  "
              f"{len(carte.appelants[a]):>3} appelants{etiq}")
    print()

    print("=== REPARTITION PAR SOUS-SYSTEME ===")
    BANDES = [(0x00000, 0x00500, "tables de dispatch"),
              (0x00500, 0x01F00, "noyau : interruptions, minuterie, clavier"),
              (0x01F00, 0x02600, "primitives DOS, amorcage"),
              (0x02600, 0x06900, "VM — 249 gestionnaires d'opcodes"),
              (0x06900, 0x07100, "VM — decodeur d'operandes, 59 modes"),
              (0x07100, 0x07E00, "chargeur .IO + codec"),
              (0x07E00, 0x09A00, "memoire, EMS (INT 67h), disque"),
              (0x09A00, 0x0BAB0, "non identifie (bloc bas)"),
              (0x0BAB0, 0x0E970, "donnees / non atteint"),
              (0x0E970, 0x0FA50, "pilote VGA (mode 13h, DAC, CRTC)"),
              (0x0FA50, 0x10120, "pilote EGA (mode 0Dh)"),
              (0x10120, 0x12560, "blitter planaire EGA"),
              (0x12560, 0x14910, "non identifie (bloc haut)"),
              (0x14910, N, "BIOS video, souris (INT 33h), divers")]
    print(f"  {'plage':<16} {'taille':>7} {'fn':>4} {'o. couverts':>12} {'%':>5}  sous-systeme")
    for a, b, nom in BANDES:
        fn = sum(1 for k in carte.fonctions if a <= k < b)
        oc = sum(carte.octets[a:b])
        util = sum(1 for k in range(a, min(b, N)) if not _exclus[k])
        pct = 100 * oc / util if util else 0
        print(f"  {a:05X}..{b:05X}  {b-a:>7} {fn:>4} {oc:>12} {pct:>4.0f}%  {nom}")
    print("  (« octets couverts » = octets distincts atteints ; contrairement a un"
          " cumul par fonction,\n   les queues partagees ne sont pas comptees"
          " plusieurs fois.)")
    print()

    print("=== PISTES POUR LE RESTE ===")
    print(f"  pointeurs lointains rejetes par plausibilite : {len(LOINTAINS_REJETES)}")
    pg = pointeurs_globaux()
    neufs = [v for v in pg if not carte.octets[v]]
    print(f"  pointeurs de fonction ranges dans un global  : {len(pg)} candidats, "
          f"dont {len(neufs)} hors couverture actuelle")
    for v in sorted(neufs)[:10]:
        gl = pg[v][0][1]
        print(f"    IMG:{v:05X}  range dans le global {gl:#06x}")
    print()

    print("=== ANCRES CONNUES : ATTEINTES ? ===")
    for adr, nom in ANCRES:
        etat = "OUI" if carte.octets[adr] else "non"
        f = carte.fonctions.get(adr)
        extra = f"  ({f['instr']} instr)" if f else ""
        print(f"  IMG:{adr:05X}  {etat:<4} {nom}{extra}")

    json.dump(
        {"fonctions": {f"{a:05X}": v for a, v in carte.fonctions.items()},
         "appels": {f"{a:05X}": sorted(f"{b:05X}" for b in s)
                    for a, s in carte.appels.items()},
         "couverture": {"octets": couverts, "total": N},
         "trous": [{"debut": a, "taille": n} for a, n in trous_gros]},
        open("out/map.json", "w"), indent=1)
    print("\n-> out/map.json")
