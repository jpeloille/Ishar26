#!/usr/bin/env python3
"""Repérer ce qui n'est pas de l'herbe : une silhouette dans le ciel.

Marcher en capturant chaque pas donne des dizaines d'images qu'on ne peut pas
toutes regarder. Le ciel d'Ishar est lisse — bleu et nuages — et tout ce qui
compte (un mur, une porte, un arbre, quelqu'un) y découpe une silhouette. On
compte donc, dans la bande haute de la vue, les pixels qui ne sont ni ciel ni
nuage, et on remonte les images où il y en a le plus.
"""
import glob, os, sys
import numpy as np
from PIL import Image

VUE = (0, 0, 250, 158)      # la vue du monde, sans le panneau de commandes
CIEL = (0, 0, 250, 80)      # sa moitié haute

def silhouette(chemin):
    a = np.asarray(Image.open(chemin).convert("RGB"), dtype=int)
    ciel = a[CIEL[1]:CIEL[3], CIEL[0]:CIEL[2]]
    r, v, b = ciel[:, :, 0], ciel[:, :, 1], ciel[:, :, 2]
    # ciel : bleu franc ou nuage clair. Tout le reste est une silhouette.
    est_ciel = (b > r + 20) | ((r > 150) & (v > 150) & (b > 150))
    return float((~est_ciel).mean())

def parcourir(rep, garde=12):
    fs = sorted(glob.glob(os.path.join(rep, "*.ppm")))
    mesures = [(silhouette(f), f) for f in fs
               if int(os.path.basename(f)[3:8]) >= 1400]
    mesures.sort(reverse=True)
    return mesures[:garde], mesures

def planche(chemins, sortie, cols=3):
    ims = [Image.open(f).convert("RGB") for f in chemins]
    if not ims:
        return None
    w, h = ims[0].size
    rows = (len(ims) + cols - 1) // cols
    s = Image.new("RGB", (w * cols, h * rows), (0, 0, 0))
    for i, im in enumerate(ims):
        s.paste(im, ((i % cols) * w, (i // cols) * h))
    s.save(sortie)
    return sortie

if __name__ == "__main__":
    rep = sys.argv[1]
    tete, toutes = parcourir(rep, int(sys.argv[2]) if len(sys.argv) > 2 else 12)
    for v, f in tete:
        print(f"{v:6.3f}  {os.path.basename(f)}")
    planche([f for _, f in tete], os.path.join(rep, "..", "silhouettes.png"))
