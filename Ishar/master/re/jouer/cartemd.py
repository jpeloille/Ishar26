#!/usr/bin/env python3
"""La carte accumulée des campagnes : un JSON qui se relit, un Markdown qui se lit.

Chaque campagne repart de zéro dans le jeu — même graine, même monde — mais
rien n'oblige le JOUEUR à repartir de zéro : ce qu'une expédition a payé pour
apprendre (un mur, une menace, un passage, un repère à l'horizon) se verse ici
et sert à la suivante. `carte.json` est l'état ; `CARTE.md` est sa lecture.

Le repère : x vers l'EST, y vers le SUD, (0,0) au départ (la croix START de la
carte de Kendoria). Les murs sont des ARÊTES (x, y, cap) : le bord de la case
qu'on n'a pas pu franchir dans ce sens-là.
"""
import json
import os
import sys
from collections import Counter


def vide():
    return {"visites": {}, "murs": [], "evenements": [], "reperes": []}


def charger(chemin):
    if os.path.exists(chemin):
        return json.load(open(chemin))
    return vide()


def verser(carte, journal):
    """Un journal de campagne entre dans la carte."""
    murs = {tuple(m) for m in carte["murs"]}
    for ligne in open(journal):
        e = json.loads(ligne)
        cle = f'{e["x"]},{e["y"]}'
        q = e["quoi"]
        if q == "pas":
            carte["visites"][cle] = carte["visites"].get(cle, 0) + 1
        elif q == "mur":
            murs.add((e["x"], e["y"], e["cap"]))
        elif q in ("menace", "dialogue", "ENTREE", "MORT", "AGONIE",
                   "encercle", "attaque subie"):
            carte["evenements"].append(
                {"x": e["x"], "y": e["y"], "quoi": q,
                 **({"cap": e["cap"]} if "cap" in e else {})})
        elif q == "repere":
            carte["reperes"].append(e)
    carte["murs"] = sorted(murs)
    return carte


SYMBOLES = {"MORT": "†", "AGONIE": "†", "menace": "M", "dialogue": "D",
            "ENTREE": "E", "encercle": "M", "attaque subie": "!"}


def rendre(carte, sortie):
    """Le tableau Markdown : une case du monde par case du tableau."""
    cases = {(int(k.split(",")[0]), int(k.split(",")[1]))
             for k in carte["visites"]}
    cases.add((0, 0))
    for m in carte["murs"]:
        cases.add((m[0], m[1]))
    evs = {}
    for e in carte["evenements"]:
        evs.setdefault((e["x"], e["y"]), Counter())[e["quoi"]] += 1

    xs = range(min(x for x, _ in cases), max(x for x, _ in cases) + 1)
    ys = range(min(y for _, y in cases), max(y for _, y in cases) + 1)
    murs = {tuple(m) for m in carte["murs"]}

    def case(x, y):
        if (x, y) == (0, 0):
            c = "S"
        elif (x, y) in evs:
            grave = max(evs[(x, y)], key=lambda q: ("!", "D", "M", "E", "†").index(SYMBOLES.get(q, "!")) if SYMBOLES.get(q) in ("!", "D", "M", "E", "†") else 0)
            c = SYMBOLES.get(grave, "·")
        elif f"{x},{y}" in carte["visites"]:
            c = "·"
        else:
            c = " "
        bloc = "".join(cap.lower() for cap in "NSEW" if (x, y, cap) in murs)
        return c + (f"⊘{bloc}" if bloc else "")

    lignes = ["# La carte des campagnes — autour du départ (START de Kendoria)",
              "",
              "x vers l'**est**, y vers le **sud**, `S` le départ. `·` foulé,",
              "`M` menace vue, `D` dialogue, `†` mort d'équipe, `E` entrée,",
              "`!` combat subi ; `⊘nsew` : bord infranchissable dans ce sens.",
              "", ""]
    entete = "| y\\x | " + " | ".join(str(x) for x in xs) + " |"
    lignes.append(entete)
    lignes.append("|" + "---|" * (len(list(xs)) + 1))
    for y in ys:
        lignes.append(f"| **{y}** | " + " | ".join(case(x, y) for x in xs) + " |")

    lignes += ["", "## Ce que les expéditions ont établi", ""]
    for note in carte.get("notes", []):
        lignes.append(f"- {note}")
    if carte["reperes"]:
        lignes += ["", "## Repères vus à l'horizon", ""]
        for r in carte["reperes"]:
            lignes.append(f"- depuis ({r['x']}, {r['y']}) cap {r['cap']} : "
                          f"{r.get('genre', '?')} (colonne écran {r.get('x_ecran', '?')})")
    open(sortie, "w").write("\n".join(lignes) + "\n")


if __name__ == "__main__":
    etat, md = sys.argv[1], sys.argv[2]
    carte = charger(etat)
    for journal in sys.argv[3:]:
        verser(carte, journal)
    json.dump(carte, open(etat, "w"), indent=1)
    rendre(carte, md)
    print(f"{len(carte['visites'])} cases, {len(carte['murs'])} murs, "
          f"{len(carte['evenements'])} evenements -> {md}")
