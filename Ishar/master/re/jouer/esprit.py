#!/usr/bin/env python3
"""L'esprit : la couche qui choisit l'OBJECTIF, jamais le pas.

`pilote.py` est un jeu de réflexes mesurés — la géométrie d'un pas, la bande de
colonnes qui trahit un gardien, les cinq barres LIFE, la fuite sous 40 %.
Chacun est tiré d'un relevé au pixel, et aucun modèle ne ferait mieux ni plus
vite. Ce qui manquait est AU-DESSUS : le marcheur du 27 août a noté quatorze
fois le toit du village sans jamais marcher dessus, et poussait un cap parce
qu'un `objectif="S"` était écrit en dur dans la campagne.

Ici Claude regarde ce que le joueur voit — la vue, ce que le jeu a IMPRIMÉ, les
barres, l'horizon, la carte des expéditions passées — et rend un geste :
marcher vers tel cap, longer une façade, aborder quelqu'un, rompre. Le geste
retombe sur une méthode qui existe déjà, et le marcheur reprend la main jusqu'au
prochain événement digne d'une décision (`explorer(rendre_sur=...)`).

Une vingtaine à une quarantaine d'appels par campagne, donc, et pas un par pas :
un pas se juge en millisecondes sur des seuils mesurés, une route se juge sur ce
qu'on a vu et lu.

    ISHAR_ESPRIT=1            branche l'esprit sur la campagne
    ISHAR_ESPRIT_TOURS=40     nombre maximal de décisions
    ISHAR_ESPRIT_MODELE=...   claude-opus-5 par défaut
    ISHAR_ESPRIT_EFFORT=...   medium par défaut

Il faut `pip install anthropic` et une clé dans `ANTHROPIC_API_KEY`.
"""
import base64
import io
import json
import os
import sys

from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from boussole import ORDRE

ICI = os.path.dirname(os.path.abspath(__file__))
CARTE_JSON = os.path.join(ICI, "carte.json")

MODELE = os.environ.get("ISHAR_ESPRIT_MODELE", "claude-opus-5")
EFFORT = os.environ.get("ISHAR_ESPRIT_EFFORT", "medium")
TOURS = int(os.environ.get("ISHAR_ESPRIT_TOURS", "40"))

# Les événements sur lesquels le marcheur nous rend la main. Ce sont ceux où il
# y a réellement un choix : un mur devant, quelqu'un qui parle, une embuscade.
# Un simple pas n'en est pas un.
#
# « repere » n'y est PAS, et c'est une mesure, pas un goût : `_reperes_notes`
# est indexé par (x, y, cap), donc un toit à l'horizon en produit un par PAS.
# Relevé sur une course du banc : **40 repères** pour 174 pas, quand les murs
# n'en font que 13 et les menaces 11 — et `CARTE.md` montre le même chapelet,
# dix repères d'affilée de (16,5) à (16,14) cap S. L'esprit y brûlerait ses
# quarante décisions à répondre « continue » à un bâtiment qui ne bouge pas.
# Il le voit de toute façon : `horizon()` est dans CHAQUE paquet d'observation,
# et le réflexe `_bat_vu` va chercher la porte tout seul quand un mur l'arrête.
POINTS = frozenset({"mur", "dialogue", "menace", "encercle",
                    "enrolement", "attaque subie", "perte"})

# Ce sur quoi la partie s'arrête : il n'y a plus rien à décider.
TERMINAUX = frozenset({"MORT", "AGONIE", "ENTREE"})

GESTES = ["marcher", "pas", "entrer", "longer", "aborder", "parler", "fuir",
          "reculer", "attendre", "arreter"]

SCHEMA = {
    "type": "object",
    "properties": {
        "geste": {"type": "string", "enum": GESTES},
        "cap": {"type": "string", "enum": ORDRE},
        # L'API refuse `minimum`/`maximum` sur un entier en sortie structurée
        # (« For 'integer' type, properties maximum, minimum are not supported »,
        # relevé au premier appel réel). Les bornes sont donc dites dans les
        # RÈGLES et rabattues ci-dessous : une consigne de prompt n'engage à
        # rien, un clamp si.
        "budget": {"type": "integer"},
        "pourquoi": {"type": "string"},
    },
    "required": ["geste", "cap", "budget", "pourquoi"],
    "additionalProperties": False,
}

# Invariant d'un appel à l'autre, donc mis en tête et mis en cache : c'est la
# part du prompt qui ne doit jamais bouger d'un octet.
REGLES = """Tu conduis une équipe dans Ishar 1 (Silmarils, 1992), sur un portage
en cours du moteur d'origine. Tu ne joues pas au clavier : tu donnes un OBJECTIF
à un marcheur automatique qui, lui, sait marcher, se battre, fuir et soigner.

LE MONDE
- Repère : x vers l'EST, y vers le SUD, (0,0) le départ (la croix START de
  Kendoria). Les caps sont E, S, W, N.
- Un « mur » est une ARÊTE : le bord d'une case qu'on n'a pas pu franchir dans
  ce sens-là. Une haie, une falaise, une façade. Les murs sont vrais : ils ont
  été payés par des expéditions précédentes.
- Les monstres PATROUILLENT. Une case libre au premier passage peut être sous
  menace au second. Ne les traite jamais comme des murs.

CE QUE LES EXPÉDITIONS ONT ÉTABLI
- L'est du départ est ouvert sur une vingtaine de pas ; le nord bloque à 3,
  l'ouest à 5 (la mer), le sud à une trentaine (une haie).
- Deux gardiens à massue tiennent les abords sud vers (-1..1, 29..31). Trois
  équipes de niveau 1 y sont mortes ou ont fui. Le passage dans la haie est en
  x=1, mais la poche derrière s'est refermée : embuscade, pas géographie.
- Un couloir libre descend vers x≈16 jusqu'à y≈19 sans un seul mur.
- Le toit du village d'Angarahn (gris, pointu) se voit depuis l'approche sud.
  Un PNJ envoie le groupe au sud, en pays d'Angarahn, vers un village et sa
  taverne. C'est le but : la taverne recrute mieux que le fossé.

L'ÉQUIPE
- Cinq places, une par barre LIFE. On commence à deux (ARAMIR, puis BORMINA).
- File indienne : seule la tête se bat au corps à corps. Elle est déjà posée.
- Sous 40 % de vie sur la tête, on rompt. Un mort ne gagne pas le combat.
- Un blessé retouché ne se soigne pas deux fois (règle du livret).

LES GESTES QUE TU PEUX DEMANDER
- marcher   : le marcheur pousse vers `cap` pendant `budget` observations, en
              contournant ce qu'il rencontre. C'est le geste des TRAVERSÉES.
- pas       : une à trois cases vers `cap`, et on te redonne la main. C'est le
              geste des CORRECTIONS — se décaler d'un cran, sortir d'un creux,
              longer un obstacle sans le perdre de vue. `budget` compte ici des
              CASES, pas des observations : mets 1, 2 ou 3.

  Choisis « pas » dès que ton intention tient en « un cran », « me décaler »,
  « contourner par la gauche ». « marcher » ne s'arrête qu'au prochain
  événement : demander une petite correction avec lui, c'est en obtenir vingt
  cases et perdre ce qu'on avait trouvé. Cela s'est produit — le groupe avait
  atteint Angarahn, une correction d'« un cran au nord » l'en a éloigné de
  vingt et une cases, et le village a été perdu pour le reste de la partie.
- entrer    : tourner vers `cap` et pousser dessus — pour une porte devinée.
- longer    : suivre la façade qu'on a devant, à la recherche d'une porte.
              À demander quand un mur vient d'arrêter la marche APRÈS qu'un
              bâtiment a été vu ; sinon il ne trouvera rien.
- aborder   : tenter d'enrôler quelqu'un qui est en vue. Il faut que l'horizon
              montre une créature de taille humaine (8 à 45 px) et que l'écran
              soit calme.
- fuir      : demi-tour et trois pas. Coûteux, mais moins qu'une équipe morte.
- reculer   : un pas en arrière, pour laisser passer une ronde.
- parler    : tourner la page d'un échange, et lire ce qui s'affiche. Les
              dialogues d'Ishar se déroulent page à page : sans ce geste, tu ne
              lis que la première ligne de ce qu'un PNJ a à dire, et c'est
              souvent la dernière qui porte la route. Enchaîne-le tant que
              l'échange continue.
- attendre  : laisser le jeu se dérouler (un fondu, une animation).
- arreter   : la partie n'a plus rien à donner.

`cap` est toujours demandé ; il n'est lu que pour « marcher », « pas » et
« entrer ». Pour « marcher », `budget` compte des OBSERVATIONS et non des pas —
un combat en consomme plusieurs par tour : vise 20 à 40 pour une traversée,
5 à 10 pour une avance prudente. Pour « pas », il compte des CASES : 1 à 3.

QUAND UN MUR T'EST ANNONCÉ, C'EST À TOI DE CHOISIR LA NOUVELLE DIRECTION. Le
marcheur ne tourne plus tout seul : il te rend la main face à l'obstacle, avec
la vue et les murs connus de cette case. Le cap que tu donnes est celui qu'il
prendra.

`pourquoi` tient en une phrase et va au journal de la campagne. Écris-la comme
un joueur qui explique son coup, pas comme une machine : c'est ce qu'on relira
pour comprendre la partie.

Décide sur ce que tu VOIS et ce que tu LIS, pas sur ce que tu supposes. Si le
texte du jeu donne une direction, elle vaut mieux que ton estimation."""


def _png(chemin):
    """La capture PPM du jeu, en PNG base64 — 320x200, telle quelle."""
    tampon = io.BytesIO()
    Image.open(chemin).convert("RGB").save(tampon, format="PNG")
    return base64.standard_b64encode(tampon.getvalue()).decode("ascii")


def _voisinage(carte, x, y, rayon=5):
    """La carte accumulée autour d'ici, en toutes lettres.

    Pas le tableau de `CARTE.md` : un modèle lit mieux une liste de faits qu'un
    damier où les colonnes se décalent. On ne donne que ce qui est proche —
    au-delà, le détail encombre plus qu'il n'éclaire.
    """
    murs = {tuple(m) for m in carte.get("murs", [])}
    visites = carte.get("visites", {})
    lignes = []
    for cap in ORDRE:
        if (x, y, cap) in murs:
            lignes.append(f"  - infranchissable vers le {cap} depuis ici")
    for e in carte.get("evenements", []):
        d = abs(e["x"] - x) + abs(e["y"] - y)
        if d <= rayon and e["quoi"] in ("menace", "MORT", "AGONIE", "ENTREE", "dialogue"):
            lignes.append(f"  - ({e['x']}, {e['y']}), à {d} case(s) : {e['quoi']}")
    proches = [(cx, cy) for cx, cy, cap in murs
               if abs(cx - x) + abs(cy - y) <= rayon and (cx, cy) != (x, y)]
    if proches:
        lignes.append(f"  - {len(set(proches))} case(s) à mur connu dans un rayon de {rayon}")
    foulees = sum(1 for k in visites
                  if abs(int(k.split(",")[0]) - x) + abs(int(k.split(",")[1]) - y) <= rayon)
    lignes.append(f"  - {foulees} case(s) déjà foulées dans un rayon de {rayon}")
    # Les doublons abondent : un même mur revient d'une campagne à l'autre.
    vus, propres = set(), []
    for l in lignes:
        if l not in vus:
            vus.add(l)
            propres.append(l)
    return "\n".join(propres) or "  - rien de connu par ici"


def observation(j, textes, carte, passe):
    """Ce que le joueur voit, maintenant, mis en mots."""
    murs = [cap for cap in ORDRE if (j.x, j.y, cap) in j.murs]
    horizon = [f"colonne {(a + b) // 2} large de {b - a} : {g}"
               for a, b, g in j.horizon()]
    vies = [round(v, 2) for v in j.vies()]
    lignes = [
        f"TOUR {passe} — le marcheur vient de rendre la main sur « {j.dernier_verdict} ».",
        "",
        "OÙ",
        f"  - position tenue par estime : ({j.x}, {j.y}), cap {j.cap}",
        f"  - cette case a été foulée {j.visites.get((j.x, j.y), 0)} fois",
        f"  - murs connus depuis cette case : {', '.join(murs) if murs else 'aucun'}",
        f"  - {j.n} observations dépensées, {len(j.visites)} cases distinctes",
        "",
        "L'ÉQUIPE",
        f"  - {j.membres()} membre(s) debout, barres LIFE : {vies}",
        f"  - la tête (ARAMIR) est à {vies[0]:.2f}",
        "",
        "L'HORIZON (ce qui se découpe sur le ciel, classé par couleur)",
    ]
    lignes += [f"  - {h}" for h in horizon] or ["  - le ciel est vide"]
    # LES ÉCHANGES DE COUPS : ce que les barres disent depuis la dernière fois.
    # Un combat ne se lit pas sur la vue — le gardien au contact ne pèse que
    # 0,03 dans le ciel — mais toujours sur les barres LIFE.
    avant = getattr(j, "vies_precedentes", None)
    if avant:
        pertes = [f"{i + 1}" for i, (a, b) in enumerate(zip(avant, vies))
                  if b < a - 0.01]
        gains = [f"{i + 1}" for i, (a, b) in enumerate(zip(avant, vies))
                 if b > a + 0.01]
        lignes += ["", "LES COUPS, DEPUIS TA DERNIÈRE DÉCISION"]
        lignes.append(f"  - barres avant : {[round(v, 2) for v in avant]}")
        if pertes:
            lignes.append(f"  - ONT ENCAISSÉ : membre(s) {', '.join(pertes)}")
        if gains:
            lignes.append(f"  - ont regagné : membre(s) {', '.join(gains)}")
        if not pertes and not gains:
            lignes.append("  - personne n'a été touché")

    lignes += ["", "LES ÉCHANGES — CE QUE LE JEU A IMPRIMÉ"]
    # `op_B9` imprime le retour chariot comme une chaîne à part : une entrée sur
    # deux est un « \n » nu. Les garder noierait le peu de texte utile.
    dits = [t.strip() for t in textes if t.strip()]
    if dits:
        lignes.append("  depuis ta dernière décision :")
        lignes += [f"    « {t} »" for t in dits]
    else:
        lignes.append("  depuis ta dernière décision : rien")
    # Le canal ne rend chaque chaîne QU'UNE FOIS : sans mémoire, la première
    # page d'un échange serait perdue au moment de lire la seconde, et c'est
    # justement la suite qui porte la route.
    anciens = getattr(j, "echanges", [])
    if anciens:
        lignes.append("  plus tôt dans la partie (les 20 dernières) :")
        lignes += [f"    « {t} »" for t in anciens[-20:]]
    lignes += ["", "LA CARTE DES EXPÉDITIONS PASSÉES, AUTOUR D'ICI",
               _voisinage(carte, j.x, j.y)]
    if j.decisions:
        lignes += ["", "TES DÉCISIONS PRÉCÉDENTES, ET CE QU'ELLES ONT DONNÉ"]
        for d, verdict in j.decisions[-8:]:
            lignes.append(f"  - {d['geste']} {d['cap']} ({d['pourquoi']}) -> {verdict}")
    lignes += ["", "La vue du groupe est l'image ci-jointe (320x200 ; les 158",
               "premières lignes sont le monde, le bas est le panneau de commande).",
               "", "Quel est le prochain geste ?"]
    return "\n".join(lignes)


def decider(client, texte, image):
    """Un appel, une décision validée. Jamais du texte à parser."""
    r = client.beta.messages.create(
        model=MODELE,
        max_tokens=16000,
        thinking={"type": "adaptive"},
        # Un classificateur de sûreté peut décliner (HTTP 200, stop_reason
        # « refusal ») ; le repli côté serveur route alors vers un autre modèle
        # au lieu de rendre une partie muette. Ce n'est pas de la prudence
        # abstraite : une campagne est une heure de jeu, et l'appel qui tombe
        # est celui qu'on ne rejouera pas.
        betas=["server-side-fallback-2026-07-01"],
        fallbacks="default",
        system=[{"type": "text", "text": REGLES,
                 "cache_control": {"type": "ephemeral"}}],
        messages=[{"role": "user", "content": [
            {"type": "image", "source": {"type": "base64",
                                         "media_type": "image/png",
                                         "data": image}},
            {"type": "text", "text": texte},
        ]}],
        output_config={"effort": EFFORT,
                       "format": {"type": "json_schema", "schema": SCHEMA}},
    )
    if r.stop_reason == "refusal":
        raise RuntimeError(f"refus : {r.stop_details}")
    brut = next(b.text for b in r.content if b.type == "text")
    d = json.loads(brut)
    # Le schéma ne sait pas borner un entier, et « budget » ne compte pas la
    # même chose selon le geste : des CASES pour « pas », des OBSERVATIONS
    # pour « marcher ». Deux bornes, donc, et posées ici.
    b = int(d["budget"])
    d["budget"] = max(1, min(3, b)) if d["geste"] == "pas" else max(5, min(60, b))
    return d, r.usage


def executer(d, j):
    """Le geste demandé, rendu au marcheur. Rend le verdict de `_noter`."""
    geste, cap, budget = d["geste"], d["cap"], d["budget"]
    if geste == "marcher":
        return j.explorer(budget=j.n + budget, objectif=cap, rendre_sur=POINTS)
    if geste == "pas":
        # Une à trois cases, et on rend la main. Le geste des corrections : le
        # marcheur ne s'arrête qu'au prochain événement, si bien qu'une petite
        # rectification demandée avec « marcher » se paie en vingt cases.
        j.tourner_vers(cap)
        faits = 0
        for _ in range(budget):
            r = j.avancer()
            genre = j._classer(r)
            if genre == "mort":
                return j._noter(quoi="MORT")
            if genre == "interieur":
                return j._noter(quoi="ENTREE", par="pas")
            if not r["bouge"]:
                break
            faits += 1
        return j._noter(quoi="pas court", demandes=budget, faits=faits, vers=cap)
    if geste == "parler":
        # Tourner la page, et rendre la main : c'est l'esprit qui lit, donc
        # c'est lui qui décide s'il y a une suite à tourner.
        obs = j.parler()
        return j._noter(quoi="echange", remue=round(obs["d_bandeau"], 1))
    if geste == "entrer":
        j.tourner_vers(cap)
        r = j.avancer()
        genre = j._classer(r)
        if genre == "interieur":
            return j._noter(quoi="ENTREE", par="esprit")
        if genre == "mort":
            return j._noter(quoi="MORT")
        return j._noter(quoi="entree ratee", bouge=bool(r["bouge"]))
    if geste == "longer":
        # Le côté ne se demande pas : il se lit sur le bâtiment. C'est la règle
        # d'`explorer` — on longe du côté où le toit déborde, jamais l'autre.
        bat = j.batiment_en_vue() or (j._bat_vu[1:] if j._bat_vu else None)
        centre = bat[0] if bat else j.CENTRE_VUE
        porte = j.chercher_porte("G" if centre < j.CENTRE_VUE else "D")
        if porte == "mort":
            return j._noter(quoi="MORT")
        if porte == "entree":
            return j._noter(quoi="ENTREE", par="porte")
        return j._noter(quoi="facade", issue=porte or "finie")
    if geste == "aborder":
        cible = j.personne_en_vue()
        if cible is None:
            return j._noter(quoi="personne", vu=False)
        pris = j.enroler_en_vue(cible)
        return j._noter(quoi="recrue" if pris else "refus", membres=j.membres())
    if geste == "fuir":
        j.fuir()
        return j._noter(quoi="rompu", vies=[round(v, 2) for v in j.vies()])
    if geste == "reculer":
        r = j.reculer()
        return j._noter(quoi="recul", bouge=bool(r["bouge"]))
    if geste == "attendre":
        j.p.attendre(200)
        j.observer()
        return j._noter(quoi="attente")
    return j._noter(quoi="ARRET", par="esprit")


def conduire(j, tours=TOURS):
    """La boucle de décision. Rend le verdict final de la campagne."""
    import anthropic

    client = anthropic.Anthropic()
    carte = json.load(open(CARTE_JSON)) if os.path.exists(CARTE_JSON) else {}
    fichier_textes = os.path.join(j.travail, "textes.txt")

    j.decisions = []
    j.echanges = []                  # tout ce que le jeu a imprimé, en ordre
    j.vies_precedentes = None        # les barres à la décision d'avant
    j.dernier_verdict = "le départ"
    verdict = j._noter(quoi="budget")           # au cas où le premier tour échoue
    muets = 0
    for passe in range(1, tours + 1):
        textes = j.p.textes(fichier_textes)
        paquet = observation(j, textes, carte, passe)
        j.echanges += [t.strip() for t in textes if t.strip()]
        j.vies_precedentes = j.vies()
        try:
            d, usage = decider(client, paquet, _png(j.derniere_capture))
            muets = 0                            # une réponse efface la série
        except Exception as ex:
            # Un appel raté ne coûte pas la campagne : on pousse au sud, on le
            # dit, et le tour suivant réessaiera. Une partie perdue sur une
            # coupure réseau serait une heure de jeu jetée.
            muets += 1
            j._noter(quoi="esprit muet", erreur=f"{type(ex).__name__}: {ex}",
                     consecutifs=muets)
            # UN REPLI QUI NE CRIE PAS EST UN REPLI QUI MENT. Trois de suite,
            # ce n'est plus une coupure réseau : c'est la chaîne qui est
            # cassée, et la campagne n'est plus pilotée du tout — elle joue
            # les objectifs écrits sous un costume. Le premier essai réel l'a
            # payé : un `minimum` refusé par le schéma, et dix minutes de
            # « marcher S » qui avaient l'air d'une partie.
            if muets >= 3:
                print(f"ESPRIT MUET {muets} fois de suite : {ex}", file=sys.stderr)
                return j._noter(quoi="ESPRIT MUET", passes=passe,
                                erreur=f"{type(ex).__name__}: {ex}")
            d = {"geste": "marcher", "cap": "S", "budget": 25,
                 "pourquoi": "l'esprit n'a pas répondu ; on tient le cap du village"}
            usage = None
        j._noter(quoi="decision", passe=passe, geste=d["geste"],
                 vers=d["cap"], budget=d["budget"], pourquoi=d["pourquoi"],
                 jetons=[usage.input_tokens, usage.output_tokens] if usage else None,
                 cache=getattr(usage, "cache_read_input_tokens", None) if usage else None)
        verdict = executer(d, j)
        j.dernier_verdict = verdict["quoi"]
        j.decisions.append((d, verdict["quoi"]))
        if verdict["quoi"] in TERMINAUX or d["geste"] == "arreter":
            return verdict
    return j._noter(quoi="tours epuises", passes=tours)
