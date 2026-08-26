#!/usr/bin/env python3
"""Compare notre trace d'execution a celle d'un second interprete d'ALIS.

ALIS — *Actor Language Integrated System* — est la machine virtuelle de
Silmarils, dont `START.EXE` est le portage PC. Le projet `maestun/alis` en donne
une reimplementation en C avec un mode listing. Les deux interpretes lisent le
meme bytecode : la suite des opcodes franchis doit etre identique.

Ce qui n'est PAS comparable, c'est l'adresse : chaque interprete a sa
disposition memoire. On ne compare donc que la suite des opcodes, dans l'ordre.

  Produire les deux traces (voir FINDINGS-SUITE §W) :

    ALIS_SEED=4660 ALIS_KEYFRAME=400 SDL_VIDEODRIVER=dummy \
      alis -m -d <repertoire> > /tmp/alis-trace.txt

    ISHAR_SEED=4660 ISHAR_AUTOKEY=401 ISHAR_TRACE=/tmp/our-trace.txt \
      dotnet run --project Ishar -- --boot .../MAIN.IO --frames 9000

  Puis :  python3 tracediff.py /tmp/alis-trace.txt /tmp/our-trace.txt

Les deux graines doivent etre egales et les deux touches tomber sur la meme
image : ce sont des ENTREES, et une entree differente n'est pas un ecart de
la VM. `ALIS_KEYFRAME` compte les images, `ISHAR_AUTOKEY` les tics, et le tic 1
precede la premiere image — d'ou le decalage d'une unite.
"""
import collections
import re
import sys


def reference(chemin):
    """(script, decalage, opcode, nom) pour chaque pas du listing d'alis.

    Le format est `NOM [offset-fichier]pc: hh: nom ###`, ou `pc` est deja
    avance de l'octet d'opcode — d'ou le -1.

    Generateur : les traces se comptent maintenant en gigaoctets (le temoin en
    produit 770 Mo pour 6,7 millions de pas), et tout charger en memoire n'est
    plus tenable.
    """
    motif = re.compile(r'([\w.]+) \[[0-9a-f]+\]([0-9a-f]+): ([0-9a-f]{2}): (\w+)')
    for ligne in open(chemin, errors='replace'):
        m = motif.match(ligne)
        if m:
            yield (m.group(1).lower(), int(m.group(2), 16) - 1,
                   int(m.group(3), 16), m.group(4))


def notre(chemin):
    """(decalage, opcode, nom, texte) pour chaque pas de notre trace."""
    for ligne in open(chemin):
        champs = ligne.split(None, 3)
        yield (int(champs[0], 16), int(champs[1], 16), champs[2],
               champs[3].rstrip() if len(champs) > 3 else '')


class Gabarits:
    """Controle des gabarits, au fil de l'eau.

    Quand deux pas de suite sont dans le meme script, `pc[k+1] - pc[k]` est la
    LONGUEUR de l'instruction k — donc son gabarit de consommation. Comparer
    ces distances verifie d'un coup, et gratuitement, que chaque opcode franchi
    lit le bon nombre d'operandes et d'octets directs. C'est le controle que
    `gen_shapes.py` ne sait pas faire : il rate les sauts de queue vers
    IMG:291B et 37 gabarits sur 256 ont du etre repris a la main.
    """

    def __init__(self):
        self.vus, self.faux, self.compares = {}, {}, 0
        self._precedent = None

    def pas(self, k, r, o):
        avant = self._precedent
        self._precedent = (k, r, o)
        if avant is None:
            return

        kp, rp, op_ = avant
        if kp != k - 1 or rp[0] != r[0]:
            return                                     # changement de script

        dref, dnous = r[1] - rp[1], o[0] - op_[0]
        if dref <= 0 or dref > 64:
            return                                     # un saut, pas une longueur

        self.compares += 1
        self.vus[rp[2]] = self.vus.get(rp[2], 0) + 1
        if dref != dnous:
            self.faux.setdefault(rp[2], []).append((kp, dref, dnous))

    def rapport(self):
        lignes = [f"gabarits : {self.compares} longueur(s) comparee(s) sur "
                  f"{len(self.vus)} opcode(s) distinct(s)"]
        if not self.faux:
            lignes.append("           tous conformes.")
        else:
            for op, cas in sorted(self.faux.items()):
                k, dref, dnous = cas[0]
                lignes.append(f"           op {op:02X} : {len(cas)} ecart(s), "
                              f"d'abord au pas {k} — reference {dref} o, nous {dnous} o")
        return "\n".join(lignes)


def _reste(flux):
    """Compte ce qui reste d'un flux sans le retenir."""
    n = 0
    for _ in flux:
        n += 1
    return n


def comparer(chemin_ref, chemin_notre, contexte=8):
    fref, fnous = reference(chemin_ref), notre(chemin_notre)
    fenetre = collections.deque(maxlen=contexte)
    gabarits = Gabarits()
    scripts = set()
    ecart = None
    k = -1

    for k, (r, o) in enumerate(zip(fref, fnous)):
        scripts.add(r[0])
        if r[2] != o[1]:
            ecart = k
            break
        gabarits.pas(k, r, o)
        fenetre.append((k, r, o))
    else:
        k += 1                                         # les deux flux epuises

    n = k if ecart is not None else k
    total_ref = n + (1 if ecart is not None else 0) + _reste(fref)
    total_nous = n + (1 if ecart is not None else 0) + _reste(fnous)

    print(f"reference : {total_ref} pas, {len(scripts)} script(s)")
    print(f"nous      : {total_nous} pas")

    if ecart is None:
        print(f"\nAUCUN ECART d'opcode sur les {n} pas comparables.")
        print(gabarits.rapport())
        return 0

    print(f"\nPREMIER ECART au pas {ecart} :\n")
    suite = []
    for j, (r, o) in enumerate(zip(reference(chemin_ref), notre(chemin_notre))):
        if j < ecart:
            continue
        suite.append((j, r, o))
        if len(suite) > contexte + 1:
            break

    for j, r, o in list(fenetre) + suite:
        marque = '<<<' if j == ecart else '   '
        print(f"  {j:6d} {marque} ref {r[0]:<11}{r[1]:06x} {r[2]:02x} {r[3]:<12}"
              f" | nous {o[0]:06x} {o[1]:02x} {o[2]:<12} {o[3][:44]}")
    return 1


if __name__ == '__main__':
    args = sys.argv[1:]
    if len(args) != 2:
        print(__doc__)
        sys.exit(2)
    sys.exit(comparer(args[0], args[1]))
