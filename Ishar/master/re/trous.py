#!/usr/bin/env python3
"""Seconde passe : recuperer le code des trous de `map.py`.

La descente de `map.py` part du point d'entree, des tables et des vecteurs
installes, et atteint 47,8 % de l'image. Les 52,2 % restants ne sont designes
par AUCUN transfert resoluble statiquement -- verifie : zero `call`/`jmp`
direct, zero pointeur lointain rejete, et les deux seuls sauts lointains
indirects (`IMG:00D68`, `IMG:010C7`) vont a un vecteur DOS sauvegarde a
l'execution, hors de l'image.

Mais ces plages contiennent leur PROPRE graphe d'appel. Une lecture lineaire
d'un trou expose ses `call`/`jmp` directs internes ; les cibles qui restent
dans le trou et passent le test `plausible()` de `map.py` sont des entrees
candidates. La descente REELLE repart de la, et ce qu'elle couvre est du flot,
plus une lecture lineaire.

    47,8 %  ->  67,0 %   (+17 047 octets, 246 fonctions hors carte)

Le controle de forme : 276 des 287 fonctions explorees atteignent un
`ret`/`retf`/`iret` ou un saut indirect, et 87 sont la cible d'un `call` d'une
autre fonction neuve. Un decoupage lineaire fautif ne produit pas un graphe
d'appel coherent.

**Ce que ca ne prouve pas.** Les graines viennent d'une lecture lineaire, qui
peut partir sur un mauvais pied. C'est un cran en dessous de la descente
d'origine, et `listing.py` les marque `+` pour cette raison. Elles ne sont pas
versees dans `out/map.json` : les 669 fonctions que le dossier cite ne bougent
pas d'une passe heuristique.

Usage :  python3 trous.py          # la mesure
"""
import contextlib
import io
import sys

from capstone import *

sys.argv = ["map.py"]
with contextlib.redirect_stdout(io.StringIO()):
    import map as M

U, N = M.U, M.N
md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL

TROU_MIN = 32          # en dessous, c'est du bourrage entre deux fonctions


def plages_vides(octets, mini=TROU_MIN):
    out, i = [], 0
    while i < N:
        v, j = octets[i], i
        while j < N and octets[j] == v:
            j += 1
        if not v and j - i >= mini:
            out.append((i, j))
        i = j
    return out


def graines(octets):
    """Cibles de `call`/`jmp` direct qui restent dans leur propre trou."""
    trous = plages_vides(octets)
    dedans = lambda a: any(x <= a < y for x, y in trous)
    out = set()
    for a, b in trous:
        for i in md.disasm(U[a:b], a):
            if i.mnemonic in ("call", "jmp") and i.op_str.startswith("0x"):
                t = int(i.op_str, 16)
                if dedans(t) and M.plausible(t):
                    out.add(t)
    return out


def carte_etendue():
    """Une `Carte` partant de la couverture de `map.py`, prolongee par la passe.

    Rend (carte, graines) ; `carte.fonctions` ne contient QUE les fonctions
    neuves, `carte.octets` la couverture cumulee.
    """
    c = M.Carte()
    c.octets = bytearray(M.carte.octets)
    g = graines(c.octets)
    for t in sorted(g):
        c.ajoute(t)
    while c.file:
        a = c.file.pop()
        if a not in c.fonctions:
            c.fonctions[a] = c.parcours(a)
    return c, g


if __name__ == "__main__":
    avant = sum(M.carte.octets)
    c, g = carte_etendue()
    apres = sum(c.octets)
    neuves = set(c.fonctions) - set(M.carte.fonctions)
    print(f"graines           : {len(g)}")
    print(f"fonctions         : {len(c.fonctions)} explorees, dont "
          f"{len(neuves)} hors de la carte d'origine")
    print(f"couverture        : {avant} -> {apres} o sur {N}  "
          f"({100 * avant / N:.1f} % -> {100 * apres / N:.1f} %)")

    FIN = {"ret", "retf", "iret"}
    bonnes = 0
    for a in c.fonctions:
        pc = a
        for _ in range(400):
            i = next(md.disasm(U[pc:pc + 16], pc), None)
            if i is None or pc >= N:
                break
            if i.mnemonic in FIN or (i.mnemonic == "jmp"
                                     and not i.op_str.startswith("0x")):
                bonnes += 1
                break
            pc += i.size
    lies = sum(1 for a in c.fonctions if c.appelants.get(a))
    print(f"forme             : {bonnes}/{len(c.fonctions)} atteignent "
          f"ret/iret/jmp indirect")
    print(f"graphe            : {lies} ont un appelant parmi les neuves")

    reste = [(a, b - a) for a, b in plages_vides(c.octets, 1)]
    tot = sum(n for _, n in reste)
    nuls = sum(U[a:a + n].count(0) for a, n in reste)
    asc = sum(sum(32 <= x < 127 for x in U[a:a + n]) for a, n in reste)
    print(f"\nreste             : {tot} o ({100 * tot / N:.1f} %), "
          f"dont {100 * nuls / tot:.0f} % de nuls et "
          f"{100 * asc / tot:.0f} % d'imprimables")
    for a, n in sorted(reste, key=lambda x: -x[1])[:6]:
        b = U[a:a + n]
        print(f"   IMG:{a:05X}  {n:6d} o   nuls {b.count(0) / n:3.0%}  "
              f"imprimables {sum(32 <= x < 127 for x in b) / n:3.0%}")
