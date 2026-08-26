#!/usr/bin/env python3
"""Listing complet de START.EXE depaquete -> out/START.asm.

`dasm.py` sort UNE routine ; celui-ci sort l'image entiere, en distinguant ce
qui est prouve de ce qui ne l'est pas. La descente de `map.py` atteint 47,8 %
des 88 614 octets ; le reste n'est pas forcement du code, et le presenter comme
tel serait mentir. Trois traitements, donc :

  CODE          plage atteinte par la descente : desassemblee, avec le nom de
                la fonction et ses appelants quand l'adresse en est une entree.
  NON ATTEINT   plage jamais atteinte mais qui ressemble a du code : desassemblee
                en lecture LINEAIRE et marquee comme telle. Une lecture lineaire
                se resynchronise toute seule mais peut partir sur un mauvais pied.
  DONNEES       plage majoritairement nulle ou imprimable : vidage hexadecimal.

Les plages de moins de huit octets entre deux fonctions sont du bourrage
d'alignement : elles sortent en `db` sur une ligne.

Usage :  python3 listing.py            # -> out/START.asm
"""
import contextlib
import io
import sys

from capstone import *

sys.argv = ["map.py"]
with contextlib.redirect_stdout(io.StringIO()):
    import map as M                      # la descente, sans son rapport
    import trous as T                    # la seconde passe (voir son en-tete)

U, N = M.U, M.N
CARTE = M.carte
CARTE2, GRAINES2 = T.carte_etendue()     # 47,8 % -> 67,0 %
DONNEES_CONNUES = set()
for a, b in M.NULLES:                    # zones nulles >= 256 o
    DONNEES_CONNUES.update(range(a, min(b, N)))

# Les tables de pointeurs decouvertes par le point fixe de map.py : ce sont des
# DONNEES, meme si une lecture lineaire y trouve des instructions plausibles.
# Sans ca, le listing presente la table de dispatch de la VM comme du code.
try:
    _fins = M.bornes_des_tables(set(M.tables_vues))
    for _base in M.tables_vues:
        _fin = _fins.get(_base)
        if _fin and _base < _fin <= N:
            DONNEES_CONNUES.update(range(_base, _fin))
except Exception:                        # la carte a change de forme : tant pis
    pass
DONNEES_CONNUES.update(range(0x0003, M.T_OPCODES))   # entre le `jmp` d'entree
                                                     # et la table de dispatch

md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

ENTREES = set(CARTE.fonctions)
# Les entrees qu'un `call` designe vraiment. Les autres viennent du point fixe
# sur les tables, dont les bornes sont des plausibilites : vingt-quatre d'entre
# elles tombent DANS une instruction du flot et sont des fantomes (voir la
# section CONFLITS a la fin du listing).
APPELEES = {a for a in ENTREES if CARTE.appelants.get(a)}
DEBUTS = CARTE.debuts            # adresse -> taille, frontieres vraies du flot
ENTREES2 = set(CARTE2.fonctions) - ENTREES
APPELEES2 = {a for a in ENTREES2 if CARTE2.appelants.get(a)} | GRAINES2
DEBUTS2 = CARTE2.debuts
SEUIL_BOURRAGE = 8
CONFLITS = []                    # entrees avalees par l'instruction precedente


def etat(k):
    """1 = descente de map.py, 2 = seconde passe, 0 = jamais atteint."""
    return 1 if CARTE.octets[k] else (2 if CARTE2.octets[k] else 0)


def profil(a, n):
    b = U[a:a + n]
    return b.count(0) / n, sum(32 <= c < 127 for c in b) / n


NUL_MIN, TEXTE_MIN, CODE_MIN = 16, 24, 8


def decoupe(a, n):
    """Coupe une plage non atteinte en morceaux « donnees » et « code ».

    Classer la plage ENTIERE etait faux : `IMG:12559` porte 14 % de motifs x86
    ET une chaine imprimable de 303 octets — c'est du code avec sa table de
    textes dedans. On classe donc octet par octet, puis on recolle :

      donnees  : un octet d'une table de pointeurs connue de `map.py`, ou d'une
                 suite d'au moins 16 zeros, ou d'au moins 24 imprimables ;
      code     : tout le reste.

    Un ilot de « code » de moins de huit octets entre deux blocs de donnees est
    du remplissage, pas une instruction : il rejoint les donnees.
    """
    def suites(predicat, mini):
        marque = bytearray(n)
        i = 0
        while i < n:
            if predicat(U[a + i]):
                j = i
                while j < n and predicat(U[a + j]):
                    j += 1
                if j - i >= mini:
                    marque[i:j] = b"\1" * (j - i)
                i = j
            else:
                i += 1
        return marque

    zeros = suites(lambda c: c == 0, NUL_MIN)
    texte = suites(lambda c: 32 <= c < 127, TEXTE_MIN)
    est = [bool(zeros[k] or texte[k] or (a + k) in DONNEES_CONNUES) for k in range(n)]

    morceaux, i = [], 0
    while i < n:
        v, j = est[i], i
        while j < n and est[j] == v:
            j += 1
        morceaux.append([i, j - i, v])
        i = j
    for m in morceaux:                       # les ilots de code trop courts
        if not m[2] and m[1] < CODE_MIN:
            m[2] = True
    fusionne = []
    for d, l, v in morceaux:
        if fusionne and fusionne[-1][2] == v:
            fusionne[-1][1] += l
        else:
            fusionne.append([d, l, v])
    for d, l, v in fusionne:
        yield a + d, l, v


def plages():
    """Les plages de meme etat de couverture, dans l'ordre des adresses."""
    i = 0
    while i < N:
        v, j = etat(i), i
        while j < N and etat(j) == v:
            j += 1
        yield i, j - i, v
        i = j


def ligne(i, marque):
    brut = " ".join(f"{b:02x}" for b in i.bytes)
    note = ""
    if i.op_str.startswith("0x") and (i.mnemonic[0] == "j" or i.mnemonic == "call"):
        try:
            cible = int(i.op_str, 16)
        except ValueError:
            cible = None
        if cible in ENTREES:
            note = f"   ; IMG:{cible:05X}"
    return f"{i.address:05X} {marque} {brut:<20} {i.mnemonic:<7} {i.op_str}{note}"


def etiquette(sortie, adr, carte, seconde=False):
    f = carte.fonctions[adr]
    ap = sorted(carte.appelants.get(adr, ()))
    sortie.write(f"\n{'; ' + '-' * 74}\n")
    sortie.write(f"; IMG:{adr:05X}  {f['instr']} instructions"
                 f"{'   [seconde passe]' if seconde else ''}\n")
    if seconde and not ap:
        origine = "graine de la seconde passe (`call` interne au trou)"
    elif ap:
        origine = ", ".join(f"IMG:{x:05X}" for x in ap)
    else:
        origine = "aucun — entree de table, a se mefier"
    sortie.write(f"; appelants : {origine}\n")
    sortie.write(f"{'; ' + '-' * 74}\n")


def desassemble_prouve(sortie, a, n, niveau=1):
    """Une plage atteinte, decoupee sur les frontieres VRAIES du flot.

    Un balayage lineaire depuis le debut de la plage n'est en phase que par
    chance : `IMG:086EC` — une routine que deux `call` designent — tombait au
    milieu d'un `add byte ptr [0x3e80], ch` fabrique par des octets de
    bourrage. On suit donc `carte.debuts`, que `map.py` remplit en suivant le
    flot, et on ne laisse jamais une instruction avaler une entree APPELEE.
    """
    debuts = DEBUTS if niveau == 1 else DEBUTS2
    entrees = ENTREES if niveau == 1 else ENTREES2
    appelees = APPELEES if niveau == 1 else APPELEES2
    carte = CARTE if niveau == 1 else CARTE2
    marque = " " if niveau == 1 else "+"
    pc = a
    fin = a + n
    while pc < fin:
        taille = debuts.get(pc)
        if taille is None:                       # octet hors de toute instruction
            j = pc
            while j < fin and j not in debuts:
                j += 1
            vidage(sortie, pc, j - pc)
            pc = j
            continue
        coupure = next((e for e in range(pc + 1, min(pc + taille, fin))
                        if e in appelees), None)
        if coupure is not None:                  # bourrage devant une routine
            vidage(sortie, pc, coupure - pc)
            pc = coupure
            continue
        if niveau == 1:
            CONFLITS.extend(e for e in range(pc + 1, pc + taille) if e in ENTREES)
        if pc in entrees:
            etiquette(sortie, pc, carte, seconde=(niveau == 2))
        i = next(md.disasm(U[pc:pc + taille], pc), None)
        if i is None or i.size != taille:
            vidage(sortie, pc, taille)
        else:
            sortie.write(ligne(i, marque) + "\n")
        pc += taille


def desassemble(sortie, a, n, prouve=False):
    """Lecture LINEAIRE — reservee aux plages jamais atteintes."""
    pc = a
    for i in md.disasm(U[a:a + n], a):
        sortie.write(ligne(i, "?") + "\n")
        pc = i.address + i.size
    if pc < a + n:                      # octets que capstone refuse
        vidage(sortie, pc, a + n - pc)


def vidage(sortie, a, n):
    for o in range(a, a + n, 16):
        p = U[o:min(o + 16, a + n)]
        hexa = " ".join(f"{b:02x}" for b in p)
        txt = "".join(chr(b) if 32 <= b < 127 else "." for b in p)
        sortie.write(f"{o:05X} .  {hexa:<47}  |{txt}|\n")


def ecrire(chemin="out/START.asm"):
    c1 = sum(CARTE.octets)
    c2 = sum(CARTE2.octets)
    with open(chemin, "w") as s:
        s.write(f"""; START.EXE depaquete — listing complet
;
; {N} octets. Les adresses sont les `IMG:` du dossier : dans l'image a plat
; `cs` vaut zero, donc l'adresse EST l'offset dans out/START.unpacked.bin.
; Le segment de donnees, `ss:0`, est a l'offset 0xC0B0 (voir re/ssdata.py).
;
; La colonne 2 dit D'OU vient la ligne, et il y a trois degres de certitude :
;
;   (vide)  flot suivi depuis le point d'entree, les tables et les vecteurs
;           installes — la descente de map.py. {c1} o, {100 * c1 / N:.1f} %,
;           {len(CARTE.fonctions)} entrees.
;   +       flot suivi depuis une graine de la SECONDE PASSE (re/trous.py) :
;           une cible de `call` interne a un trou, trouvee par lecture lineaire.
;           C'est du flot, mais amorce par une lecture qui peut etre en
;           mauvaise phase. +{c2 - c1} o, cumul {100 * c2 / N:.1f} %,
;           {len(CARTE2.fonctions)} entrees neuves.
;   ?       jamais atteint : lecture LINEAIRE, non verifiee.
;   .       vidage hexadecimal : donnees, bourrage, ou octets refuses.
;
; Genere par re/listing.py. Ne pas editer.
""")
        for a, n, prouve in plages():
            if prouve:                       # 1 = map.py, 2 = seconde passe
                desassemble_prouve(s, a, n, niveau=prouve)
                continue
            if n < SEUIL_BOURRAGE:
                octets = ", ".join(f"0x{b:02x}" for b in U[a:a + n])
                s.write(f"{a:05X} .  db {octets}"
                        f"{'' if n > 2 else '     ; alignement'}\n")
                continue
            nuls, ascii_ = profil(a, n)
            parts = list(decoupe(a, n))
            octets_code = sum(l for _, l, v in parts if not v)
            s.write(f"\n{'; ' + '=' * 74}\n")
            s.write(f"; IMG:{a:05X}..IMG:{a + n:05X}  {n} o  NON ATTEINT  "
                    f"(nuls {nuls:.0%}, imprimables {ascii_:.0%})  "
                    f"-> {octets_code} o lus lineairement, "
                    f"{n - octets_code} o en donnees\n")
            s.write(f"{'; ' + '=' * 74}\n")
            for d, l, v in parts:
                if v:
                    vidage(s, d, l)
                else:
                    desassemble(s, d, l, False)

        s.write(f"\n\n{'; ' + '=' * 74}\n; CONFLITS — entrees avalees par "
                f"l'instruction qui les precede\n{'; ' + '=' * 74}\n")
        s.write(""";
; Ces adresses figurent dans `map.json` comme entrees de fonction, mais elles
; tombent DANS une instruction du flot. Aucune n'est la cible d'un `call` : ce
; sont des graines du point fixe sur les tables, dont les bornes ne sont que
; des plausibilites. Le listing suit le flot et les ignore. Ne pas les citer
; comme fonctions — chercher plutot la vraie entree qui les contient.
;
""")
        for adr in sorted(set(CONFLITS)):
            s.write(f"; IMG:{adr:05X}  ({CARTE.fonctions[adr]['instr']} instructions "
                    f"annoncees)\n")
        s.write(f"; total : {len(set(CONFLITS))} sur {len(ENTREES)} entrees\n")

        s.write(f"\n\n{'; ' + '=' * 74}\n; INDEX DES FONCTIONS\n{'; ' + '=' * 74}\n")
        fantomes = set(CONFLITS)
        for adr in sorted(CARTE.fonctions):
            f = CARTE.fonctions[adr]
            ap = len(CARTE.appelants.get(adr, ()))
            s.write(f"; IMG:{adr:05X}  {f['instr']:>5} instr.  {ap:>3} appelant(s)"
                    f"{'   FANTOME' if adr in fantomes else ''}\n")
    return chemin


if __name__ == "__main__":
    p = ecrire(sys.argv[1] if len(sys.argv) > 1 else "out/START.asm")
    import os
    print(f"-> {p}  ({os.path.getsize(p)} o, "
          f"{sum(1 for _ in open(p))} lignes)")
