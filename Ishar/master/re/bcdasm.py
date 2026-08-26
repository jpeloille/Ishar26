#!/usr/bin/env python3
"""Desassembleur du bytecode de la machine virtuelle d'Ishar 1.

Tout ce qui suit est lu dans START.EXE depaquete (voir FINDINGS.md) :

  IMG:026EB   boucle d'interpretation : lodsb / add ax,ax / call cs:[bx+0x24]
  IMG:0x0024  table de dispatch, 256 entrees
  IMG:69A6    decodeur d'operandes, lui-meme dispatch sur cs:[di+0x01F2]
  IMG:0x01F2  table des 59 modes, indexee par l'octet **non double**

Modele de consommation
----------------------
Un opcode consomme : 1 octet d'opcode, N octets lus directement par son
gestionnaire (`lodsb` / `lodsw` / `inc si`), puis K operandes, K etant le
nombre d'appels au decodeur sur les chemins du gestionnaire. N et K viennent
de out/opcode_operands.json, produit par count_operands.py.

Un operande est un arbre :
  - feuille           : 1 octet de mode + n octets (n dans la table des modes) ;
                        le mode 04 est une chaine en ligne, terminee par zero.
  - operateur unaire  : 1 octet de mode, rien de plus.
  - operateur binaire : 1 octet de mode + **un** operande imbrique. Le
                        gestionnaire appelle le decodeur une seule fois
                        (`call 69A9`), donc il ne consomme qu'un sous-arbre.

Reserve honnete
---------------
La **semantique** des operateurs binaires n'est pas etablie : `and dx,cx` en
IMG:6CC8 combine l'operande fraichement decode avec le contenu anterieur de
`dx`, dont l'origine n'a pas ete demontree par lecture statique. Cela n'affecte
pas la synchronisation du flux, qui ne depend que du nombre d'octets consommes,
mais le rendu note l'operateur sans presumer de l'ordre de ses operandes.
"""
import json
import sys
from collections import Counter

U = open("out/START.unpacked.bin", "rb").read()
word = lambda o: U[o] | (U[o + 1] << 8)

TBL = [word(0x0024 + 2 * i) for i in range(256)]
INVAL = Counter(TBL).most_common(1)[0][0]
RES = json.load(open("out/opcode_operands.json"))

# --- table des modes, reconstruite comme dans operands.py -------------------
MODES = list(range(0, 0x76, 2))
ENT = {m: word(0x01F2 + m) for m in MODES}

# Chaque mode est decrit par (recursions, octets lus dans le flux).
#
# « recursions » = nombre d'appels ou de sauts du gestionnaire vers un point
# d'entree du decodeur. Ces points sont au nombre de six -- IMG:69A6, 699E,
# 69A9, 69AB, 69B5, 69B8 -- et non trois : 69B5/69B8 se terminent par
# `jmp 69AB`, et le mode 38 appelle 69AB directement. N'avoir retenu que
# 69A6/69A9/699E classait a tort le mode 38 comme unaire et manquait la
# seconde recursion du mode 68.
MODE = {
    0x00: (0, 1), 0x02: (0, 2), 0x04: (0, "str"),
    0x06: (0, 2), 0x08: (0, 2), 0x0A: (0, 2),
    0x0C: (0, 2), 0x0E: (0, 2), 0x10: (0, 2),
    0x12: (0, 1), 0x14: (0, 1), 0x16: (0, 1),
    0x18: (0, 1), 0x1A: (0, 1), 0x1C: (0, 1),
    0x1E: (0, 2), 0x20: (0, 2), 0x22: (0, 2),
    0x24: (0, 2), 0x26: (0, 2), 0x28: (0, 2),
    0x2A: (0, 4), 0x2C: (0, 4), 0x2E: (0, 4),
    0x30: (0, 4), 0x32: (0, 4), 0x34: (0, 4),
    0x36: (0, 0), 0x38: (1, 0), 0x3A: (0, 8), 0x40: (0, 0),
    0x42: (1, 0), 0x44: (1, 0), 0x46: (1, 0), 0x48: (1, 0),
    0x4A: (1, 0), 0x4C: (1, 0), 0x4E: (1, 0), 0x50: (1, 0),
    0x52: (1, 0), 0x54: (1, 0), 0x56: (1, 0), 0x58: (1, 0),
    0x5A: (1, 0), 0x5C: (1, 0), 0x5E: (1, 0),
    0x60: (0, 0), 0x62: (0, 0), 0x64: (0, 0), 0x66: (0, 0),
    0x68: (2, 0),
    0x6A: (0, 0), 0x6C: (0, 0), 0x6E: (0, 0), 0x70: (0, 0),
    0x72: (0, 0), 0x74: (0, 0),
}
NULLE = {0x3C, 0x3E}

NOM = {0x42: "et", 0x44: "ou", 0x46: "ouex", 0x48: "ouex_non",
       0x4A: "egal", 0x4C: "diff", 0x60: "neg", 0x62: "abs"}


class Desync(Exception):
    pass


class Desasm:
    def __init__(self, data):
        self.d = data

    # -- operandes ---------------------------------------------------------
    def operande(self, p, prof=0):
        if prof > 24:
            raise Desync(f"imbrication > 24 en {p:#x}")
        if p >= len(self.d):
            raise Desync(f"fin de donnees en {p:#x}")
        m = self.d[p]
        p += 1
        if m & 1 or m > 0x74:
            raise Desync(f"mode impair ou hors table : {m:#04x} en {p-1:#x}")
        if m in NULLE:
            raise Desync(f"mode a entree nulle : {m:#04x} en {p-1:#x}")

        if m not in MODE:
            raise Desync(f"mode inconnu : {m:#04x} en {p-1:#x}")
        rec, n = MODE[m]

        if n == "str":
            fin = self.d.find(b"\0", p)
            if fin < 0:
                raise Desync(f"chaine non terminee en {p:#x}")
            return '"' + self.d[p:fin].decode("latin-1") + '"', fin + 1

        arg = ""
        if n:
            if p + n > len(self.d):
                raise Desync(f"operande tronque en {p:#x}")
            v = int.from_bytes(self.d[p:p + n], "little")
            p += n
            if m == 0x00:
                arg = f"#{v - 0x100 if v > 0x7F else v}"
            elif m == 0x02:
                arg = f"#{v:#06x}"
            else:
                arg = f"{v:#x}"

        sous = []
        for _ in range(rec):
            s, p = self.operande(p, prof + 1)
            sous.append(s)

        nom = NOM.get(m, f"m{m:02X}")
        if not rec:
            return f"{nom}[{arg}]" if arg else f"{nom}()", p
        return f"{nom}({', '.join(([arg] if arg else []) + sous)})", p

    # -- instructions ------------------------------------------------------
    def instr(self, p):
        depart = p
        op = self.d[p]
        p += 1
        r = RES[str(op)]
        # Un gestionnaire reduit a un `ret` n'est pas invalide : c'est une
        # non-operation, parfaitement legale dans le flux. Les traiter comme
        # des erreurs desynchronisait le decodage presque partout, l'opcode 00
        # etant de ceux-la alors qu'un cinquieme des octets du fichier sont nuls.
        if r["handler"] == INVAL:
            return depart, p, "nop"
        if len(r["operandes"]) != 1 or len(r["octets_directs"]) != 1:
            raise Desync(f"opcode conditionnel : {op:#04x} en {depart:#x}")

        nd = r["octets_directs"][0]
        if p + nd > len(self.d):
            raise Desync(f"octets directs tronques en {p:#x}")
        directs = self.d[p:p + nd]
        p += nd

        args = []
        for _ in range(r["operandes"][0]):
            a, p = self.operande(p)
            args.append(a)

        txt = f"op_{op:02X}"
        if nd:
            txt += " <" + " ".join(f"{b:02x}" for b in directs) + ">"
        if args:
            txt += " " + ", ".join(args)
        return depart, p, txt

    def suite(self, p, maxi=100000):
        """Desassemble lineairement jusqu'a desynchronisation."""
        lignes = []
        while p < len(self.d) and len(lignes) < maxi:
            try:
                a, np_, txt = self.instr(p)
            except Desync as e:
                return lignes, p, str(e)
            lignes.append((a, self.d[a:np_], txt))
            p = np_
        return lignes, p, None


def scan(d, seuil=200):
    """Cherche les points d'entree : ceux qui decodent le plus loin.

    ATTENTION AU SEUIL. Le bytecode est dense et sans alignement : partir d'un
    octet quelconque produit volontiers quarante instructions plausibles, dont
    l'une finit par tomber sur l'opcode qu'on cherchait. Avec `seuil=40`, un
    releve donnait douze `cboxf` dans LOGO.IO et trente-neuf dans OBJET.IO ; a
    200, il n'en reste zero et deux. Les comptes du seuil bas sont du BRUIT.
    Seule la presence confirmee par un decodage long tient — et encore, comme
    presence, pas comme compte.

    D'ou le defaut a 200. Le passer plus bas est possible, mais alors il faut
    dire lequel a cote du chiffre.
    """
    dz = Desasm(d)
    res = []
    for p in range(0, min(len(d), 0x8000)):
        lignes, fin, err = dz.suite(p, maxi=4000)
        if len(lignes) >= seuil:
            res.append((len(lignes), p, fin, err))
    res.sort(reverse=True)
    return res


if __name__ == "__main__":
    chemin = sys.argv[1] if len(sys.argv) > 1 else "out/io/MAIN.IO"
    d = open(chemin, "rb").read()
    dz = Desasm(d)

    if "--scan" in sys.argv:
        i = sys.argv.index("--scan")
        seuil = int(sys.argv[i + 1]) if len(sys.argv) > i + 1 \
            and sys.argv[i + 1].isdigit() else 200
        r = scan(d, seuil)
        print(f"{len(r)} points d'entree decodant >= {seuil} instructions\n")
        for n, p, fin, err in r[:25]:
            print(f"  offset {p:#07x}  {n:>5} instructions, "
                  f"jusqu'a {fin:#07x}   ({err})")
        sys.exit(0)

    p = int(sys.argv[2], 0) if len(sys.argv) > 2 else 0
    lignes, fin, err = dz.suite(p)
    for a, raw, txt in lignes:
        h = " ".join(f"{b:02x}" for b in raw)
        if len(h) > 32:
            h = h[:29] + "..."
        print(f"{a:06X}  {h:<34} {txt}")
    print(f"\n{len(lignes)} instructions, {p:#x}..{fin:#x}")
    if err:
        print(f"arret : {err}")
