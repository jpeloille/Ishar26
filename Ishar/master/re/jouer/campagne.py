#!/usr/bin/env python3
"""La campagne : jouer la partie phase par phase, et relever les défauts.

Chaque phase est un objectif de JOUEUR — recruter, franchir, entrer — confiée
au marcheur de `pilote.py`. Le journal dit ce qui s'est joué ; les anomalies de
la machine (compactage, réservoir, maillons) sont moissonnées dans la sortie
d'erreur à la fin et versées au registre. Un défaut qui n'est pas écrit le jour
où on le voit est un défaut perdu.
"""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pilote import Pilote, Joueur, ouverture, formation
import cartemd

ICI = os.path.dirname(os.path.abspath(__file__))
CARTE_JSON = os.path.join(ICI, "carte.json")
CARTE_MD = os.path.join(ICI, "CARTE.md")


def campagne(travail, ecran=True):
    """Un seul objectif : LE VILLAGE. La taverne recrute mieux que le fossé.

    L'errance de la première campagne est ce qui l'a tuée : soixante mains
    tendues aux buissons, une à un gardien, et personne au village. Ici
    l'équipe se met en file indienne dès le départ et marche au sud jusqu'à
    entrer quelque part — chaque porte se tente en marchant dessus.
    """
    p = Pilote(travail, ecran=ecran)
    j = None
    try:
        ouverture(p)                          # l'intro, puis BORMINA
        formation(p)                          # BORMINA derrière ARAMIR
        j = Joueur(p, travail, carte=CARTE_JSON)
        j.recruter = False                    # la taverne d'abord
        j.observer()
        j._noter(quoi="phase", nom="vers le village",
                 membres=j.membres(), vies=[round(v, 2) for v in j.vies()])

        # Le passage plein sud est gardé — deux campagnes y sont mortes.
        # On décale vers l'est d'abord : la plaine y est ouverte sur vingt
        # pas, et le village doit bien avoir une entrée qui ne soit pas une
        # brèche à gardiens.
        j.explorer(budget=j.n + 16, objectif="E")
        fin = j.explorer(budget=j.n + 240, objectif="S")
        j._noter(quoi="fin", verdict=fin["quoi"])
        return fin
    finally:
        if j is not None:
            j._noter(quoi="bilan", membres=j.membres(),
                     vies=[round(v, 2) for v in j.vies()],
                     cases=len(j.visites), murs=len(j.murs))
        p.fermer()
        moissonner(travail)
        # La carte s'enrichit de ce que CETTE campagne a payé pour apprendre.
        journal = os.path.join(travail, "journal.jsonl")
        if os.path.exists(journal):
            carte = cartemd.charger(CARTE_JSON)
            cartemd.verser(carte, journal)
            json.dump(carte, open(CARTE_JSON, "w"), indent=1)
            cartemd.rendre(carte, CARTE_MD)


def moissonner(travail):
    """Les anomalies de la VM, versées au registre des défauts."""
    interessant = ("compactage", "MAILLON", "RESERVOIR", "POINTEUR",
                   "CHAINE", "SATURE", "GEL")
    graines = []
    try:
        for l in open(os.path.join(travail, "erreur.txt")):
            if any(m in l for m in interessant):
                graines.append(l.strip())
    except FileNotFoundError:
        pass
    if graines:
        with open(os.path.join(travail, "anomalies.txt"), "w") as f:
            f.write("\n".join(graines) + "\n")
    return graines


if __name__ == "__main__":
    travail = sys.argv[1] if len(sys.argv) > 1 else "/tmp/campagne"
    fin = campagne(travail, ecran=os.environ.get("ISHAR_ECRAN", "1") == "1")
    print(json.dumps(fin))
