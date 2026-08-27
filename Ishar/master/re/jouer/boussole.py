#!/usr/bin/env python3
"""Lire l'orientation du groupe dans une capture : la lettre du haut de la boussole.

Sans elle on marche en aveugle — et c'est ce qui a fait manquer le village :
partant face à l'EST, deux quarts de tour à droite mènent à l'OUEST, pas au SUD.

Les quatre lettres sont relevées en faisant tourner le groupe huit fois d'un
quart : le haut parcourt **E, S, W, N** et recommence. Un quart de tour à droite
(touche « 3 ») avance d'un cran dans cette suite.
"""
import numpy as np
from PIL import Image

HAUT = (286, 17, 293, 23)          # le glyphe seul, 7x6 ; la pastille dilue trop

# Relevés au tic 1710/1440/1530/1620 d'une rotation complète.
GLYPHES = {
    "E": ["#####..", ".#..#..", ".###..#", ".#.....", ".#..#..", "#####.."],
    "S": ["####...", "##..#..", "###...#", "..###..", "#..##..", ".####.."],
    "W": [".......", "#...#..", "#...#.#", "#...#..", "#.#.#..", "#####.."],
    "N": ["##..#..", "###.#..", "#####.#", "#.###..", "#..##..", "#...#.."],
}
ORDRE = ["E", "S", "W", "N"]       # sens des aiguilles ; « 3 » avance d'un cran

def _lire(chemin):
    a = np.asarray(Image.open(chemin).convert("RGB"))
    x0, y0, x1, y1 = HAUT
    return [ "".join("#" if a[y, x].sum() > 430 else "." for x in range(x0, x1))
             for y in range(y0, y1) ]

def direction(chemin):
    """La direction regardée, et la part de pixels qui concordent."""
    vu = _lire(chemin)
    def score(g):
        return sum(a == b for l1, l2 in zip(vu, g) for a, b in zip(l1, l2)) / 42
    scores = {k: score(v) for k, v in GLYPHES.items()}
    d = max(scores, key=scores.get)
    return d, scores[d], scores

def quarts_pour(depuis, vers):
    """Combien de quarts de tour à DROITE pour passer de l'une à l'autre."""
    return (ORDRE.index(vers) - ORDRE.index(depuis)) % 4

if __name__ == "__main__":
    import sys
    for f in sys.argv[1:]:
        d, s, tous = direction(f)
        print(f"{f}  ->  {d}  ({s:.2f})   " +
              " ".join(f"{k}:{v:.2f}" for k, v in sorted(tous.items())))
