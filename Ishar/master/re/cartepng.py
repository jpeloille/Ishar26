#!/usr/bin/env python3
"""Les six continents de Kendoria, tires des `CONT*.FIC` et rendus en PNG.

Ce que le jeu livre : six fichiers de 4860 octets, sans en-tete. 4860 = 54 x 90,
et l'autocorrelation le confirme (le pas 90 est le seul maximum franc). Un octet
par case de terrain.

Le sens des deux axes n'etait pas donne ; il a ete MESURE. La carte accumulee des
campagnes (`jouer/carte.json`) tient 353 cases foulees et 60 aretes que le JOUEUR
n'a pas pu franchir, dans un repere ou x va a l'EST et y au SUD depuis le depart.
On a cherche, sur les six continents et les huit orientations possibles, le
calage qui separe le mieux « ce qu'on a foule » de « ce qu'il y avait derriere un
mur ». Un seul sort du lot -- recouvrement 0.130 contre 0.267 pour le suivant :

    CONT1, octet (x, y) a l'offset  x * 90 + y   x EST sur 54 cases
                                                 y SUD sur 90 cases
    le depart (croix START de Kendoria) tombe en (13, 29)

Le monde est donc en portrait : 54 cases d'est en ouest, 90 du nord au sud, et
l'axe rapide du fichier est le SUD, pas l'est. Aucune lecture naive du fichier
n'aurait donne cette transposition ; c'est le calage qui la tranche.

Le meme calage donne gratuitement la lecture des octets. Sous les 353 cases
foulees : 0 (139 fois) puis toute la plage 2..37. Derriere les murs releves :
204-206 et 229-230. Le sol est donc l'octet 0, la vegetation se traverse, la
falaise et le massif arretent. Trois familles de neuf valeurs consecutives
(2-9, 10-18, 19-27) se partagent le decor vegetal sans se melanger d'un
continent a l'autre : ce sont des jeux de sprites, on les teinte separement.

Une erosion tranche le dernier doute. Les 157 n'ont presque aucun interieur
plein (0 a 14 % selon le continent) : ce sont des traits d'une case d'epaisseur,
donc des MURS, pas de l'eau -- et le labyrinthe qu'ils dessinent sur CONT2 a
CONT5 est un plan de rues. Les 204-206 et les 223-231, eux, sont pleins a 44-78 %
: des masses, littoral et massifs. Les 46-110 sont eux aussi des traits fermes,
les remparts qui ceignent les cites.

Sortie : Ishar/master/png/carte/ (ignore par git, comme tout derive des donnees
d'origine).
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

LARG, HAUT = 54, 90          # est-ouest, nord-sud
PAS = 90                     # foulee d'une colonne a l'autre dans le fichier
DEPART = (13, 29)            # la croix START, sur CONT1

RACINE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
JEU = os.path.join(RACINE, "Ishar")
SORTIE = os.path.join(RACINE, "png", "carte")
CARTE_JSON = os.path.join(RACINE, "re", "jouer", "carte.json")

POLICE = "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
POLICE_G = "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"


def police(taille, gras=False):
    chemin = POLICE_G if gras else POLICE
    try:
        return ImageFont.truetype(chemin, taille)
    except OSError:
        return ImageFont.load_default()


# --------------------------------------------------------------------------
# Les couleurs. On lit un terrain, pas un camembert : terre, feuille et pierre.
# --------------------------------------------------------------------------
FOND = (17, 18, 21)          # le papier
VIDE = FOND                  # l'octet 0 que le bord de la grille atteint : rien
SOL = (190, 174, 128)        # l'octet 0 a l'interieur : la plaine ou l'on marche
REMARQUABLE = (238, 206, 84)  # les valeurs rares et isolees

FAMILLES = [
    (range(2, 10), (156, 178, 112), "buissons (2-9)"),
    (range(10, 19), (98, 142, 82), "bois clair (10-18)"),
    (range(19, 28), (52, 100, 62), "bois dense (19-27)"),
    (range(28, 46), (132, 138, 76), "autre decor (28-45)"),
    (range(46, 111), (166, 92, 58), "rempart, bati (46-110)"),
    ([157], (62, 55, 64), "bati de cite (157)"),
    (range(204, 207), (72, 92, 104), "littoral, bord infranchissable (204-206)"),
    (range(223, 232), (100, 82, 64), "massif : montagne, rocher (223-231)"),
]

TEINTE = {}
for _plage, _couleur, _ in FAMILLES:
    for _v in _plage:
        TEINTE[_v] = _couleur

RARES = [v for v in range(1, 256) if v not in TEINTE and v != 0]


def teinte(octet, dehors):
    if octet == 0:
        return VIDE if dehors else SOL
    return TEINTE.get(octet, REMARQUABLE)


# --------------------------------------------------------------------------
# Lecture
# --------------------------------------------------------------------------
def continent(n):
    """Le continent n sous la forme case(x, y), x a l'est, y au sud."""
    with open(os.path.join(JEU, f"CONT{n}.FIC"), "rb") as f:
        octets = f.read()
    if len(octets) != LARG * HAUT:
        sys.exit(f"CONT{n}.FIC fait {len(octets)} octets, 4860 attendus")
    return lambda x, y: octets[x * PAS + y]


def hors_cadre(case):
    """Le 0 que le bord de la grille atteint sans franchir d'obstacle.

    Chaque continent est cercle d'un liseré de littoral ; ce qui deborde de ce
    liseré n'est pas de la plaine, c'est du remplissage. On l'isole par une
    inondation depuis les quatre bords, qui ne traverse que des 0. Si
    l'inondation avale presque tous les 0, c'est qu'il n'y a pas de liseré
    (CONT6 est une plaine nue) : on ne marque alors rien.
    """
    zeros = sum(1 for x in range(LARG) for y in range(HAUT) if case(x, y) == 0)
    pile = [(x, y) for x in range(LARG) for y in (0, HAUT - 1)]
    pile += [(x, y) for y in range(HAUT) for x in (0, LARG - 1)]
    pile = [p for p in pile if case(*p) == 0]
    vus = set(pile)
    while pile:
        x, y = pile.pop()
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            v = (x + dx, y + dy)
            if 0 <= v[0] < LARG and 0 <= v[1] < HAUT and v not in vus and case(*v) == 0:
                vus.add(v)
                pile.append(v)
    if zeros and len(vus) > 0.9 * zeros:
        return set()
    return ouvrir(vus)


def ouvrir(zone):
    """Une ouverture morphologique : le dehors est epais, ses infiltrations non.

    La cote n'est pas toujours etanche ; par une breche d'une case, l'inondation
    se repand a l'interieur des terres et y seme des trous noirs. On ne garde
    donc que les cases dont les quatre voisines sont dehors elles aussi, puis on
    laisse ce noyau regagner le reste de la zone. Une infiltration d'une case de
    large n'a pas de noyau : elle disparait, et la case redevient du sol.
    """
    def dehors(p):
        x, y = p
        return not (0 <= x < LARG and 0 <= y < HAUT) or p in zone

    noyau = [p for p in zone
             if all(dehors((p[0] + dx, p[1] + dy))
                    for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)))]
    garde = set(noyau)
    pile = list(noyau)
    while pile:
        x, y = pile.pop()
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            v = (x + dx, y + dy)
            if v in zone and v not in garde:
                garde.add(v)
                pile.append(v)
    return garde


def rares(case):
    """Les octets qui n'appartiennent a aucune famille : des points singuliers."""
    return [(x, y, case(x, y)) for x in range(LARG) for y in range(HAUT)
            if case(x, y) in RARES]


# --------------------------------------------------------------------------
# Le trace des campagnes, pose sur CONT1
# --------------------------------------------------------------------------
CAPS = {"N": (0, -1), "S": (0, 1), "E": (1, 0), "W": (-1, 0)}


def trace():
    """Ce que les campagnes ont foule, ramene en coordonnees de grille."""
    if not os.path.exists(CARTE_JSON):
        return None
    c = json.load(open(CARTE_JSON))
    dx, dy = DEPART

    def g(x, y):
        return x + dx, y + dy

    return {
        "pas": {g(*map(int, k.split(","))): v for k, v in c["visites"].items()},
        "murs": [(*g(m[0], m[1]), m[2]) for m in c["murs"]],
        "morts": [g(e["x"], e["y"]) for e in c["evenements"]
                  if e["quoi"] in ("MORT", "AGONIE")],
        "menaces": [g(e["x"], e["y"]) for e in c["evenements"]
                    if e["quoi"] in ("menace", "encercle", "attaque subie")],
    }


# --------------------------------------------------------------------------
# Rendu
# --------------------------------------------------------------------------
FOULE = (255, 248, 220)
ARETE = (228, 76, 62)
MENACE = (240, 146, 40)


def rendre(n, cote=14, avec_trace=False):
    case = continent(n)
    dehors = hors_cadre(case)
    f_titre, f_petit = police(15, True), police(12)

    mg, mh = 40, 46
    larg = max(mg + LARG * cote + 16, mg + 3 * 268 + 16)
    img = Image.new("RGB", (larg, mh + HAUT * cote + 116), FOND)
    d = ImageDraw.Draw(img)

    for x in range(LARG):
        for y in range(HAUT):
            px, py = mg + x * cote, mh + y * cote
            d.rectangle([px, py, px + cote - 1, py + cote - 1],
                        fill=teinte(case(x, y), (x, y) in dehors))

    for x, y, v in rares(case):
        px, py = mg + x * cote, mh + y * cote
        d.ellipse([px + 1, py + 1, px + cote - 2, py + cote - 2],
                  outline=(20, 20, 20), width=1)

    for x in range(0, LARG, 10):
        d.text((mg + x * cote + 2, mh - 15), str(x), font=f_petit, fill=(150, 150, 150))
    for y in range(0, HAUT, 10):
        d.text((8, mh + y * cote - 1), str(y), font=f_petit, fill=(150, 150, 150))
    d.text((mg, 10), f"CONT{n}.FIC — {LARG} × {HAUT} cases — x vers l'EST, "
                    f"y vers le SUD", font=f_titre, fill=(214, 209, 194))

    boussole(d, mg + LARG * cote - 30, 12, f_petit)

    if avec_trace:
        t = trace()
        if t:
            poser_trace(d, t, mg, mh, cote, f_petit)

    legende(d, mg, mh + HAUT * cote + 16, avec_trace, f_petit)
    chemin = os.path.join(SORTIE, f"cont{n}.png")
    img.save(chemin)
    return chemin


def boussole(d, x, y, f):
    """Le nord est en haut : c'est le calage qui le dit, autant l'ecrire."""
    d.line([x + 10, y + 3, x + 10, y + 21], fill=(190, 186, 176), width=2)
    d.polygon([(x + 10, y), (x + 5, y + 9), (x + 15, y + 9)], fill=(228, 224, 212))
    d.text((x + 16, y + 8), "N", font=f, fill=(190, 186, 176))


def poser_trace(d, t, mg, mh, cote, f):
    """Le chemin des campagnes : un liseré, pas un aplat -- le sol reste lisible."""
    def boite(x, y):
        px, py = mg + x * cote, mh + y * cote
        return px, py, px + cote - 1, py + cote - 1

    for (x, y), n in t["pas"].items():
        a, b, c, e = boite(x, y)
        d.rectangle([a + 3, b + 3, c - 3, e - 3],
                    fill=FOULE if n > 4 else None, outline=FOULE, width=1)

    for x, y, cap in t["murs"]:
        a, b, c, e = boite(x, y)
        dx, dy = CAPS[cap]
        if dx:
            u = c if dx > 0 else a
            d.line([u, b, u, e], fill=ARETE, width=2)
        else:
            u = e if dy > 0 else b
            d.line([a, u, c, u], fill=ARETE, width=2)

    for x, y in t["menaces"]:
        a, b, c, e = boite(x, y)
        d.ellipse([a + 4, b + 4, c - 4, e - 4], fill=MENACE)
    for x, y in t["morts"]:
        a, b, c, e = boite(x, y)
        d.line([a + 2, b + 2, c - 2, e - 2], fill=(232, 44, 44), width=2)
        d.line([a + 2, e - 2, c - 2, b + 2], fill=(232, 44, 44), width=2)

    a, b, c, e = boite(*DEPART)
    d.rectangle([a - 2, b - 2, c + 2, e + 2], outline=(255, 255, 255), width=2)
    d.text((c + 7, b - 1), "START", font=f, fill=(255, 255, 255))


def legende(d, x0, y0, avec_trace, f):
    entrees = [(SOL, "sol praticable (0)"),
               (VIDE, "hors du monde (0 au-dela du liseré)")]
    entrees += [(c, nom) for _, c, nom in FAMILLES]
    entrees += [(REMARQUABLE, "octet rare, isole (cercle) : repere")]
    if avec_trace:
        entrees += [(FOULE, "foule par les campagnes"),
                    (ARETE, "arete infranchissable relevee"),
                    (MENACE, "menace vue"), ((232, 44, 44), "mort d'equipe")]
    x, y = x0, y0
    for couleur, nom in entrees:
        d.rectangle([x, y, x + 11, y + 11], fill=couleur, outline=(72, 72, 72))
        d.text((x + 18, y - 1), nom, font=f, fill=(198, 196, 188))
        y += 16
        if y > y0 + 64:
            y, x = y0, x + 268


def planche(cote=7):
    """Les six continents cote a cote, a la meme echelle."""
    f_t, f_p = police(15, True), police(12)
    ecart, haut_t = 20, 36
    img = Image.new("RGB", (6 * (LARG * cote + ecart) + ecart,
                            HAUT * cote + haut_t + 92), FOND)
    d = ImageDraw.Draw(img)
    for i, n in enumerate(range(1, 7)):
        case = continent(n)
        dehors = hors_cadre(case)
        ox = ecart + i * (LARG * cote + ecart)
        d.text((ox, 10), f"CONT{n}.FIC", font=f_t, fill=(214, 209, 194))
        for x in range(LARG):
            for y in range(HAUT):
                px, py = ox + x * cote, haut_t + y * cote
                d.rectangle([px, py, px + cote - 1, py + cote - 1],
                            fill=teinte(case(x, y), (x, y) in dehors))
        if n == 1:
            dx, dy = DEPART
            a, b = ox + dx * cote, haut_t + dy * cote
            d.rectangle([a - 3, b - 3, a + cote + 2, b + cote + 2],
                        outline=(255, 255, 255), width=2)
            d.text((a + cote + 6, b - 2), "START", font=f_p, fill=(255, 255, 255))
    legende(d, ecart, haut_t + HAUT * cote + 16, False, f_p)
    chemin = os.path.join(SORTIE, "monde.png")
    img.save(chemin)
    return chemin


if __name__ == "__main__":
    os.makedirs(SORTIE, exist_ok=True)
    for n in range(1, 7):
        print(rendre(n, avec_trace=(n == 1)))
    print(planche())
