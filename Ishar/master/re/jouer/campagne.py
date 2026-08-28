#!/usr/bin/env python3
"""La campagne : jouer la partie phase par phase, et relever les défauts.

Chaque phase est un objectif de JOUEUR — recruter, franchir, entrer — confiée
au marcheur de `pilote.py`. Le journal dit ce qui s'est joué ; les anomalies de
la machine (compactage, réservoir, maillons) sont moissonnées dans la sortie
d'erreur à la fin et versées au registre. Un défaut qui n'est pas écrit le jour
où on le voit est un défaut perdu.

Deux campagnes, un seul chemin :

  - **celle qui apprend** (`apprendre=True`, le défaut) verse ce qu'elle a payé
    pour découvrir dans `carte.json`, et la suivante en profite ;
  - **celle du banc** (`apprendre=False`) lit la même carte et n'y touche pas.
    Une course qui modifie son propre point de départ ne se compare à rien —
    c'est tout ce qui sépare une expédition d'une mesure.

Et deux façons de choisir le cap :

  - **les objectifs écrits** (le défaut) : est à fond, puis sud. Reproductible,
    donc c'est le chemin du banc ;
  - **l'esprit** (`ISHAR_ESPRIT=1`) : Claude regarde la vue et le texte du jeu
    et choisit le prochain objectif. Voir `esprit.py`.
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


def campagne(travail, ecran=True, apprendre=True, esprit=None, seed=4660,
             carte=CARTE_JSON):
    """Un seul objectif : LE VILLAGE. La taverne recrute mieux que le fossé.

    L'errance de la première campagne est ce qui l'a tuée : soixante mains
    tendues aux buissons, une à un gardien, et personne au village. Ici
    l'équipe se met en file indienne dès le départ et marche au sud jusqu'à
    entrer quelque part — chaque porte se tente en marchant dessus.

    `esprit` est une fonction `esprit(joueur) -> verdict` qui prend la conduite
    à la place des objectifs écrits ; `None` garde ceux-ci.
    """
    p = Pilote(travail, seed=seed, ecran=ecran)
    j = None
    try:
        ouverture(p)                          # l'intro, puis BORMINA
        formation(p)                          # BORMINA derrière ARAMIR
        j = Joueur(p, travail, carte=carte)
        j.recruter = False                    # la taverne d'abord
        j.observer()
        j._noter(quoi="phase", nom="vers le village", conduite="esprit" if esprit else "ecrit",
                 membres=j.membres(), vies=[round(v, 2) for v in j.vies()])

        if esprit is not None:
            fin = esprit(j)
        else:
            # Les brèches proches (x=-6..5) sont gardées — cinq campagnes y sont
            # mortes ou ont fui. La carte montre un couloir LIBRE en x~16,
            # descendu jusqu'à y~19 sans un seul mur : on pousse l'est à fond
            # d'abord, et on ne tourne au sud qu'une fois le couloir atteint.
            j.explorer(budget=j.n + 40, objectif="E")
            fin = j.explorer(budget=j.n + 260, objectif="S")
        j._noter(quoi="fin", verdict=fin["quoi"])
        return fin
    finally:
        if j is not None:
            j._noter(quoi="bilan", membres=j.membres(),
                     vies=[round(v, 2) for v in j.vies()],
                     cases=len(j.visites), murs=len(j.murs))
        p.fermer()
        moissonner(travail)
        # La carte s'enrichit de ce que CETTE campagne a payé pour apprendre —
        # sauf quand on mesure : le banc doit repartir chaque fois du même
        # monde, et une carte qui grossit d'une course à l'autre déplacerait
        # le point de départ sous la mesure.
        journal = os.path.join(travail, "journal.jsonl")
        if apprendre and carte and os.path.exists(journal):
            accumulee = cartemd.charger(carte)
            cartemd.verser(accumulee, journal)
            json.dump(accumulee, open(carte, "w"), indent=1)
            cartemd.rendre(accumulee, CARTE_MD)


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
    conduite = None
    if os.environ.get("ISHAR_ESPRIT") == "1":
        # La clé se vérifie ICI, avant d'allumer le jeu. `conduire` ne construit
        # son client qu'après `ouverture()` et `formation()` : sans ce contrôle,
        # on démarre la VM, on joue l'introduction, on enrôle — et on tombe sur
        # « pas de clé » deux minutes plus tard, pour rien.
        if not (os.environ.get("ANTHROPIC_API_KEY")
                or os.environ.get("ANTHROPIC_AUTH_TOKEN")):
            raise SystemExit("ISHAR_ESPRIT=1 demande ANTHROPIC_API_KEY "
                             "(et « pip install anthropic »).")
        import esprit as _esprit
        conduite = _esprit.conduire
    fin = campagne(travail, ecran=os.environ.get("ISHAR_ECRAN", "1") == "1",
                   esprit=conduite)
    print(json.dumps(fin))
