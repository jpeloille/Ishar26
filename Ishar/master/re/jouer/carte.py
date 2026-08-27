#!/usr/bin/env python3
"""Relire une marche : cap, pas effectifs, blocages — et en tirer une carte.

Le jeu ne rend pas les coordonnées du groupe (le bloc que la sauvegarde écrit
en 0x1622 est un tampon rempli au moment d'écrire, pas l'état vivant). On les
tient donc soi-même : la boussole donne le cap à chaque capture, et l'image dit
si le pas a EU LIEU — une vue inchangée, c'est un mur. Une marche devient alors
une suite de cases visitées, et on sait ce qui reste à balayer.
"""
import glob, os, sys, json
import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from boussole import direction, ORDRE

# Le repère : x vers l'EST, y vers le SUD.
PAS = {"E": (1, 0), "S": (0, 1), "W": (-1, 0), "N": (0, -1)}
GAUCHE = {"E": "N", "N": "W", "W": "S", "S": "E"}

def vue(chemin):
    return np.asarray(Image.open(chemin).convert("RGB").crop((0, 0, 250, 158)), dtype=int)

def relire(rep, actions, t0=1400, pas=40):
    """Une ligne par action : cap avant, ce qu'on a demandé, si ça a bougé."""
    fs = {int(os.path.basename(f)[3:8]): f for f in glob.glob(os.path.join(rep, "*.ppm"))}
    lignes, x, y = [], 0, 0
    precedente = None
    for i, a in enumerate(actions):
        t = t0 + i * pas
        f = fs.get(t) or fs.get(t + pas)
        if f is None:
            continue
        cap, sur, _ = direction(f)
        v = vue(f)
        bouge = precedente is not None and np.abs(v - precedente).mean() > 0.5
        precedente = v
        if bouge and isinstance(a, str) and a in ("avancer", "reculer"):
            dx, dy = PAS[cap]
            if a == "reculer":
                dx, dy = -dx, -dy
            x, y = x + dx, y + dy
        lignes.append({"i": i, "tic": t, "action": a if isinstance(a, str) else f"0x{a:02X}",
                       "cap": cap, "sur": round(sur, 2), "bouge": bool(bouge),
                       "x": x, "y": y})
    return lignes

def resume(lignes):
    murs = [l for l in lignes if not l["bouge"] and l["action"] in ("avancer", "reculer")]
    return {
        "pas_demandes": sum(1 for l in lignes if l["action"] in ("avancer", "reculer")),
        "pas_effectifs": sum(1 for l in lignes if l["bouge"] and l["action"] in ("avancer", "reculer")),
        "murs": len(murs),
        "premier_mur": murs[0] if murs else None,
        "arrivee": (lignes[-1]["x"], lignes[-1]["y"], lignes[-1]["cap"]) if lignes else None,
    }

if __name__ == "__main__":
    rep = sys.argv[1]
    sc = json.load(open(os.path.join(rep, "..", "scenario.json")))
    lignes = relire(os.path.join(rep), sc["actions"], pas=sc["pas"])
    print(json.dumps(resume(lignes), indent=1))
