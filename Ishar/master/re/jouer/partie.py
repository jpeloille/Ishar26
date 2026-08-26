#!/usr/bin/env python3
"""Harnais de partie : construit un scenario ISHAR_CLICS/ISHAR_AUTOKEY et lance le jeu.

Le jeu ne se pilote qu'a la souris (livret, ERGONOMIE) et la VM ne garde rien
entre deux lancements : chaque iteration REJOUE le prefixe complet puis ajoute
la suite. C'est pour cela que le scenario est une donnee, pas une suite de
frappes.
"""
import os, subprocess, sys, json

# -- reperes du panneau de commandes, en pixels de l'ecran 320x200 -----------
# Releves sur une capture agrandie x8 (voir cmd.png). Le livret numerote :
# 5 lateral gauche, 6 avant, 7 lateral droit, 8 quart de tour gauche,
# 9 reculer, 10 quart de tour droit.
BOUTONS = {
    "avant":    (289, 82),
    "gauche":   (267, 79),    # pas lateral
    "droite":   (310, 79),
    "tgauche":  (267, 104),   # quart de tour
    "tdroite":  (310, 104),
    "reculer":  (289, 114),
    "tactique": (267, 58),
    "disque":   (311, 58),
    "boussole": (289, 34),
}

# Panneau d'equipe : cinq colonnes de 64 px. ACTION a gauche, ATTACK a droite.
def action(i):  return (6 + 64 * i, 163)
def attack(i):  return (38 + 64 * i, 163)
def nom(i):     return (32 + 64 * i, 196)     # le nom, ouvre la fiche
def medaillon(i): return (16 + 64 * i, 178)

PROLOGUE_KEYS = "150,300,450,600,750,900:0x32,1050:0x32"
DEBUT = 1150          # premier tic ou le monde du jeu repond

def scenario(actions, pas=24):
    """actions : liste de (nom_de_bouton_ou_(x,y)). Un clic tous les `pas` tics."""
    clics, t = [], DEBUT
    for a in actions:
        x, y = BOUTONS[a] if isinstance(a, str) else a
        clics.append(f"{t}:{x}:{y}:0")        # amener la souris
        clics.append(f"{t + 4}:{x}:{y}:1")    # appuyer
        clics.append(f"{t + 8}:{x}:{y}:0")    # relacher
        t += pas
    return ",".join(clics), t

def jouer(actions, sortie, frames=None, pas=24, seed=4660, extra=None):
    clics, fin = scenario(actions, pas)
    frames = frames or fin + 400
    os.makedirs(sortie, exist_ok=True)
    env = dict(os.environ,
               ISHAR_SEED=str(seed),
               ISHAR_AUTOKEY=PROLOGUE_KEYS,
               ISHAR_CLICS=clics,
               ISHAR_SHOTS=f"{sortie}/p:{pas}")
    if extra: env.update(extra)
    r = subprocess.run(
        ["dotnet", "run", "--project", "Ishar", "--no-build", "--",
         "--frames", str(frames)],
        env=env, capture_output=True, text=True, timeout=1800)
    json.dump({"actions": [a if isinstance(a, str) else list(a) for a in actions],
               "pas": pas, "frames": frames, "seed": seed},
              open(f"{sortie}/scenario.json", "w"), indent=1)
    return r

if __name__ == "__main__":
    acts = sys.argv[2].split(",") if len(sys.argv) > 2 else ["avant"] * 8
    r = jouer(acts, sys.argv[1])
    for l in (r.stdout + r.stderr).splitlines():
        if any(k in l for k in ("compactage", "GEL", "VM :", "A SEC", "MAILLON")):
            print(l)
