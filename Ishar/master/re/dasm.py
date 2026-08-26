#!/usr/bin/env python3
"""Desassemble une routine x86 16 bits de START.EXE depaquete.

Les adresses `IMG:` du dossier sont des offsets directs dans
`out/START.unpacked.bin` (`cs` vaut zero dans l'image a plat, cf. `ssdata.py`).
Les bornes viennent de `out/map.json` quand la routine y figure -- 669 fonctions
relevees par `map.py` -- sinon d'une longueur donnee a la main.

    python3 dasm.py 837D              # bornes de map.json
    python3 dasm.py 837D 0x120        # longueur imposee
    python3 dasm.py 837D -c           # + les appelants connus
    python3 dasm.py 837D -t           # tout le domaine, sans couper au retour

Ecrit apres avoir constate que `stub.py` desassemble l'EXE *empaquete* et
`bcdasm.py` le *bytecode* : aucun des deux ne sort une routine de la VM.
"""
import json
import sys

from capstone import *

U = open("out/START.unpacked.bin", "rb").read()
MAP = json.load(open("out/map.json"))

md = Cs(CS_ARCH_X86, CS_MODE_16)
md.detail = True
md.syntax = CS_OPT_SYNTAX_INTEL


def bornes(adr):
    """(debut, longueur) : map.json si la routine y est, sinon 0x80 octets."""
    f = MAP["fonctions"].get(f"{adr:05X}")
    if f:
        return adr, f["hi"] - f["lo"] + 1
    return adr, 0x80


def appelants(adr):
    cle = f"{adr:05X}"
    return sorted(a for a, cibles in MAP["appels"].items() if cle in cibles)


def dump(adr, longueur, jusquau_bout=False):
    """Balayage lineaire. S'arrete au `ret`/`jmp` qu'aucun saut ne depasse.

    Les bornes de `map.json` couvrent une composante entiere -- toutes les
    queues partagees par `jmp` --, ce qui donne 24 ko pour `IMG:837D`. Pour
    LIRE une routine on veut son corps : on tient la cible de saut la plus
    lointaine et on coupe au premier retour qui n'a plus rien devant lui.
    """
    connues = MAP["fonctions"]
    plus_loin = adr
    for i in md.disasm(U[adr:adr + longueur], adr):
        brut = " ".join(f"{b:02x}" for b in i.bytes)
        note = ""
        if i.op_str.startswith("0x") and i.mnemonic[0] == "j" or i.mnemonic == "call":
            try:
                cible = int(i.op_str, 16)
            except ValueError:
                cible = None
            if cible is not None:
                if f"{cible:05X}" in connues:
                    note = f"   ; IMG:{cible:05X}"
                if i.mnemonic != "call" and cible > plus_loin:
                    plus_loin = cible
        print(f"{i.address:05X}  {brut:<18} {i.mnemonic:<7} {i.op_str}{note}")
        if not jusquau_bout and i.mnemonic in ("ret", "retf", "jmp") \
                and i.address >= plus_loin:
            print(f"; --- fin du corps a IMG:{i.address:05X} "
                  f"(aucun saut ne va au-dela ; -t pour continuer)")
            return


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit(__doc__)
    adr = int(sys.argv[1], 16)
    longueur = None
    for a in sys.argv[2:]:
        if not a.startswith("-"):
            longueur = int(a, 0)
    debut, defaut = bornes(adr)
    longueur = longueur or defaut
    dans_carte = f"{adr:05X}" in MAP["fonctions"]
    print(f"; IMG:{adr:05X} .. IMG:{adr + longueur:05X}  ({longueur} o"
          f"{', map.json' if dans_carte else ', longueur par defaut'})")
    if "-c" in sys.argv:
        ap = appelants(adr)
        print(f"; appelants : {', '.join('IMG:' + a for a in ap) if ap else 'aucun'}")
    try:
        dump(adr, longueur, "-t" in sys.argv)
    except BrokenPipeError:
        pass
