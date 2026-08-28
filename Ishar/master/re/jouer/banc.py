#!/usr/bin/env python3
"""Le banc : une partie figée, et ce qu'elle dit de la santé de la machine.

Jouer est le banc d'essai que le projet n'avait pas (§0 bis du `PLAN.md`) :
trois pannes majeures sont sorties d'une seule partie, et la première n'avait
rien à voir avec ce qui venait d'être écrit. Mais une campagne qui APPREND
n'est pas une mesure : elle relit `carte.json` au départ et le réécrit à
l'arrivée, si bien que la course 2 ne part jamais de l'état de la course 1.

Ici tout est figé — la graine, les pilotes muets, les objectifs écrits, et une
carte de départ à part (`banc/carte-banc.json`) que rien ne réécrit. Ce qui en
sort se compare à `banc/reference.json`, versionné à côté du code, comme la
sortie du codec `.IO` se compare à son témoin.

    python3 banc.py [travail]             mesure et compare      -> 0 ou 1
    python3 banc.py --refaire-reference   réécrit la référence   -> 0

LE VERDICT PORTE SUR L'ENSEMBLE DES CLASSES, PAS SUR LEURS COMPTES. Le
`PLAN.md` relève qu'à graine et touches identiques, une passe sur onze s'est
écartée au chiffre près (9 décharges / 16 837 pris / 241 lutins contre
7 / 514 / 187 dix fois), cause inconnue à ce jour — et dit lui-même que les
passes stables « ne prouvent rien ». Un banc qui échouerait sur un écart de
compte crierait au loup une fois sur dix, et un banc qu'on apprend à ignorer
est pire que pas de banc. Les comptes sont donc imprimés, jamais jugés.
"""
import json
import os
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

ICI = os.path.dirname(os.path.abspath(__file__))
BANC = os.path.join(ICI, "banc")
REFERENCE = os.path.join(BANC, "reference.json")
CARTE_BANC = os.path.join(BANC, "carte-banc.json")
CARTE_VIVE = os.path.join(ICI, "carte.json")

GRAINE = 4660

# Les marqueurs que la machine écrit déjà sur sa sortie d'erreur. Chacun est un
# instrument posé par une enquête passée ; les relever ensemble, c'est demander
# à la partie ce qu'aucun banc sans jeu ne sait demander.
CLASSES = {
    "GEL": "GEL :",                        # IsharView.cs, le chien de garde
    "TAS SATURE": "TAS SATURE",            # Machine.cs, la zone des tâches
    "POINTEUR PENDU": "POINTEUR PENDU",    # Machine.cs, après compactage
    "MAILLON ABERRANT": "MAILLON ABERRANT",# Machine.cs, hors réservoir
    "CHAINE ABIMEE": "CHAINE ABIMEE",      # Machine.cs, chaîne d'affichage
    "RESERVOIR A SEC": "RESERVOIR A SEC",  # Machine.cs, les 500 enregistrements
}

# Les jalons de JEU. On ne compte pas les « pas » : `j.n` compte des
# OBSERVATIONS, et `riposter`, `soigner`, `tourner_vers`, `enroler_en_vue`
# l'incrémentent tous. L'étendue de la carte, elle, ne ment pas.
JALONS = ("ENTREE", "MORT", "AGONIE", "dialogue", "menace", "encercle",
          "attaque subie", "mur")


def relever(travail):
    """Ce que la course a laissé derrière elle : classes, comptes, jalons."""
    comptes = {c: 0 for c in CLASSES}
    erreur = os.path.join(travail, "erreur.txt")
    if os.path.exists(erreur):
        for ligne in open(erreur, errors="replace"):
            for classe, marqueur in CLASSES.items():
                if marqueur in ligne:
                    comptes[classe] += 1

    # Un rapport d'arrêt sur le disque est une classe à lui seul : la machine
    # est tombée, ou s'est figée, et elle a eu le temps de le dire. Les deux ne
    # tombent pas au même endroit — voir `courir()`.
    rapports = [n for n, ou in (("arret.txt", travail),
                                ("gel.txt", os.path.join(travail, "sauvegardes")))
                if os.path.exists(os.path.join(ou, n))]

    jeu = {j: 0 for j in JALONS}
    cases, murs, verdict, membres = 0, 0, "?", 0
    journal = os.path.join(travail, "journal.jsonl")
    if os.path.exists(journal):
        for ligne in open(journal, errors="replace"):
            try:
                e = json.loads(ligne)
            except json.JSONDecodeError:
                continue
            if e.get("quoi") in jeu:
                jeu[e["quoi"]] += 1
            if e.get("quoi") == "bilan":
                cases, murs = e.get("cases", 0), e.get("murs", 0)
                membres = e.get("membres", 0)
            if e.get("quoi") == "fin":
                verdict = e.get("verdict", "?")

    classes = sorted([c for c, n in comptes.items() if n] +
                     [f"rapport:{r}" for r in rapports])
    return {"classes": classes, "comptes": comptes, "jalons": jeu,
            "cases": cases, "murs": murs, "membres": membres,
            "verdict": verdict}


def courir(travail):
    """La course figée. Rien ici ne doit dépendre de l'heure ni du hasard."""
    os.makedirs(travail, exist_ok=True)
    # `ISHAR_RAPPORT` est un CHEMIN DE FICHIER, pas un répertoire
    # (`Machine.cs:70` le passe tel quel à `StreamWriter`) — et il ne vaut que
    # pour `arret.txt` : `gel.txt` part toujours dans le répertoire des
    # sauvegardes. On déplace donc les deux, chacun par sa poignée, sinon le
    # banc chercherait un rapport là où il n'atterrit jamais et le déclarerait
    # absent quelle que soit la santé de la machine.
    os.environ["ISHAR_RAPPORT"] = os.path.join(travail, "arret.txt")
    os.environ["ISHAR_SAUVEGARDES"] = os.path.join(travail, "sauvegardes")
    # La carte du banc est à part, et en LECTURE seule. `carte.json` bouge à
    # chaque campagne qui apprend ; si le banc partait de là, sa mesure
    # dériverait avec elle sans que personne ne s'en aperçoive.
    if not os.path.exists(CARTE_BANC):
        os.makedirs(BANC, exist_ok=True)
        if os.path.exists(CARTE_VIVE):
            shutil.copy(CARTE_VIVE, CARTE_BANC)   # un instantané, pris une fois
        else:
            json.dump({"visites": {}, "murs": [], "evenements": [],
                       "reperes": []}, open(CARTE_BANC, "w"), indent=1)

    import campagne as _campagne
    # `ecran=False` pose SDL_VIDEODRIVER=dummy ET SDL_AUDIODRIVER=dummy : le
    # §0 bis désigne leur omission comme la piste de la passe divergente.
    # `esprit=None` : les objectifs écrits, seuls reproductibles.
    _campagne.campagne(travail, ecran=False, apprendre=False, esprit=None,
                       seed=GRAINE, carte=CARTE_BANC)
    return relever(travail)


def comparer(releve, reference):
    """Classe nouvelle : le banc échoue. Classe disparue : c'est un progrès."""
    vues, connues = set(releve["classes"]), set(reference.get("classes", []))
    return sorted(vues - connues), sorted(connues - vues)


def rendre(releve, nouvelles, disparues):
    n = len(CLASSES) + 1                       # + la classe « rapport d'arrêt »
    if nouvelles:
        print(f"banc : {len(nouvelles)} ANOMALIE(S) NOUVELLE(S) sur {n} classes suivies")
        for c in nouvelles:
            print(f"       + {c}   ({releve['comptes'].get(c, '—')} fois)")
    else:
        print(f"banc : 0 anomalie nouvelle sur {n} classes suivies")
    for c in disparues:
        print(f"       - {c} a disparu depuis la référence")
    if releve["classes"]:
        print("       classes présentes : " + ", ".join(
            f"{c}×{releve['comptes'][c]}" if c in releve["comptes"] else c
            for c in releve["classes"]))
    j = releve["jalons"]
    print(f"       {releve['cases']} cases, {releve['murs']} murs, "
          f"{releve['membres']} membre(s), verdict={releve['verdict']}")
    print(f"       {j['dialogue']} dialogue(s), {j['ENTREE']} entrée(s), "
          f"{j['menace']} menace(s), {j['attaque subie']} combat(s) subi(s)")


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    refaire = "--refaire-reference" in sys.argv
    travail = args[0] if args else "/tmp/banc"

    releve = courir(travail)
    if refaire:
        os.makedirs(BANC, exist_ok=True)
        json.dump(releve, open(REFERENCE, "w"), indent=1, ensure_ascii=False)
        print(f"référence réécrite : {REFERENCE}")
        rendre(releve, [], [])
        raise SystemExit(0)

    if not os.path.exists(REFERENCE):
        raise SystemExit(f"pas de référence : lancer d'abord "
                         f"« python3 banc.py --refaire-reference »")
    reference = json.load(open(REFERENCE))
    nouvelles, disparues = comparer(releve, reference)
    json.dump(releve, open(os.path.join(travail, "releve.json"), "w"),
              indent=1, ensure_ascii=False)
    rendre(releve, nouvelles, disparues)
    raise SystemExit(1 if nouvelles else 0)
