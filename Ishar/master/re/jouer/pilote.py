#!/usr/bin/env python3
"""Un joueur pas à pas : le jeu montre, on observe, on décide.

`partie.py` fige la séquence de touches AU LANCEMENT : chaque erreur de plan se
paie d'une partie rejouée entière, et marteler « avancer » contre une haie a
déjà coûté un groupe — les deux gardiens d'Angarahn ne pardonnent pas à qui ne
regarde pas l'écran. Ici deux tubes nommés relient le jeu (`ISHAR_PILOTE`) à ce
module : une touche, une attente, une capture, et la décision suivante se prend
sur ce que l'écran vient de montrer.

La règle du marcheur est celle d'un joueur attentif :

  - trois « avancer » sans effet ne sont pas un retard, c'est un MUR — on le
    note, on tourne d'un quart, on regarde, on essaie ailleurs ;
  - entre les directions restantes, on préfère la case la moins visitée, à
    droite d'abord — la main sur la haie trouve la porte, tourner sur place ne
    la trouve pas ;
  - et si l'écran bascule — un intérieur qui s'ouvre, un combat, la mort — on
    S'ARRÊTE : c'est un événement, pas un pas, et il se joue autrement.

La position est tenue par estime : le jeu ne rend pas ses coordonnées (le bloc
que la sauvegarde écrit depuis 0x1622 est un tampon d'écriture, pas l'état
vivant), mais la boussole donne le cap et l'image dit si le pas a EU LIEU.
"""
import json
import os
import subprocess
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from boussole import direction, ORDRE
from partie import (AVANCER, RECULER, TOURNER_G, TOURNER_D, PAS_G, PAS_D,
                    PROLOGUE, TACTIQUE, action, attaque)
from repere import silhouette

PAS_MONDE = {"E": (1, 0), "S": (0, 1), "W": (-1, 0), "N": (0, -1)}

# `dotnet run --project Ishar` veut la racine du dépôt. La déduire d'ici plutôt
# que de l'attendre de l'appelant : le banc se lance depuis n'importe où, et un
# « projet introuvable » ressemble trop à une partie qui refuse de démarrer.
RACINE = os.path.dirname(os.path.dirname(os.path.dirname(
    os.path.dirname(os.path.dirname(os.path.abspath(__file__))))))


class Pilote:
    """Le canal : un ordre, une réponse, dans cet ordre et sans course."""

    def __init__(self, travail, seed=4660, ecran=True, frames=400_000):
        os.makedirs(travail, exist_ok=True)
        self.canal = os.path.join(travail, "canal")
        os.makedirs(self.canal, exist_ok=True)
        for n in ("ordres", "etat"):
            chemin = os.path.join(self.canal, n)
            if not os.path.exists(chemin):
                os.mkfifo(chemin)

        env = dict(os.environ, ISHAR_SEED=str(seed), ISHAR_PILOTE=self.canal,
                   ISHAR_AUTOKEY=",".join(PROLOGUE))
        if not ecran:
            env.update(SDL_VIDEODRIVER="dummy", SDL_AUDIODRIVER="dummy")
        self.proc = subprocess.Popen(
            ["dotnet", "run", "--project", "Ishar", "--no-build", "--",
             "--frames", str(frames)],
            env=env, cwd=RACINE,
            stdout=open(os.path.join(travail, "sortie.txt"), "w"),
            stderr=open(os.path.join(travail, "erreur.txt"), "w"))

        # ordres puis etat, comme le fil lecteur du jeu : l'ouverture d'un tube
        # nommé bloque jusqu'à l'autre bout.
        self.ordres = open(os.path.join(self.canal, "ordres"), "w", buffering=1)
        self.etat = open(os.path.join(self.canal, "etat"))

    def _cmd(self, ligne):
        self.ordres.write(ligne + "\n")
        reponse = self.etat.readline().strip()
        if not reponse:
            raise RuntimeError(f"le jeu s'est tu sur « {ligne} »")
        return int(reponse.split("tic=")[1])

    def tic(self):
        return self._cmd("attends 1")

    def attendre(self, n):
        return self._cmd(f"attends {n}")

    def toucher(self, car, mod=0):
        return self._cmd(f"touche 0x{car:02X}" + (f" {mod}" if mod else ""))

    def cliquer(self, x, y, bouton=1):
        return self._cmd(f"souris {x} {y} {bouton}")

    def capture(self, chemin):
        self._cmd(f"capture {chemin}")
        return chemin

    def textes(self, chemin):
        """Ce que le jeu a IMPRIMÉ depuis le dernier appel, ligne par ligne.

        `op_B9` n'a pas de moteur de texte — chaque caractère est un sprite de
        plus — mais la machine retient les chaînes qu'il compose (`Machine.Texts`).
        Les lire ici, c'est lire les dialogues, les noms d'objets et les
        libellés de menu SANS reconnaître un seul pixel de caractère. Le jeu
        tient le curseur de son côté : deux appels ne rendent jamais deux fois
        la même chaîne.
        """
        self._cmd(f"textes {chemin}")
        try:
            lignes = open(chemin, encoding="utf-8", errors="replace").read().splitlines()
        except FileNotFoundError:
            return []
        return [l.replace("\\r", "\r").replace("\\n", "\n").replace("\\\\", "\\")
                for l in lignes]

    def fermer(self):
        try:
            self.ordres.write("fin\n")
        except (BrokenPipeError, ValueError):
            pass
        try:
            self.proc.wait(timeout=30)
        except subprocess.TimeoutExpired:
            self.proc.kill()


class Joueur:
    """Le marcheur : essaie, constate, et n'insiste jamais contre un mur."""

    ESSAIS = 3          # trois « avancer » sans effet = un mur
    ATTENTE = 24        # tics laissés au jeu pour jouer le pas

    # Un pas se reconnaît à la GÉOMÉTRIE du changement, pas à sa moyenne.
    # Relevé sur les 298 vues de la campagne du 27 août : un vrai pas
    # redessine le sol d'un bord à l'autre — 100 % des colonnes touchées, la
    # moyenne allant de 3,3 (plaine rase, seul le sol bouge, lignes 82..125)
    # à 49 (un mur qui se rapproche, lignes 0..125). Un monstre qui s'anime
    # devant nous ne touche que 27 % des colonnes, toujours les mêmes
    # (96..163), pour une moyenne de 5. L'ancien seuil sur la moyenne (3,0)
    # prenait l'un pour l'autre. Reclassement des 100 « pas » du journal :
    # 95 étaient de vrais pas, 5 le gardien d'Angarahn levant sa masse — et
    # aucun vrai pas n'est perdu au passage. Cinq suffisent : une position
    # tenue par estime ne se rattrape jamais d'un pas inventé.
    SEUIL_LARGEUR = 0.90  # au-delà, le monde entier a bougé : c'est un pas
    SEUIL_BLOC = 0.60     # en deçà, le changement est LOCAL : quelqu'un devant
    SEUIL_BRUIT = 1.0     # en dessous, rien n'a changé du tout

    SEUIL_EVENEMENT = 12  # le bandeau d'équipe bascule : quelque chose se joue
    SEUIL_NOIR = 20     # l'écran s'éteint : le groupe est mort
    SEUIL_MENACE = 0.45   # le ciel se remplit : quelqu'un est devant, et grand.
                          # Filet de second rang seulement : mesurée sur le
                          # gardien au contact, la silhouette ne fait que 0,03
                          # — c'est la bande de colonnes qui le débusque.
    SEUIL_BLESSE = 0.60   # sous ce niveau de barre LIFE, on tente les soins
    LARGEUR_ERRANT = 45   # au-delà, ce n'est pas un errant : c'est un colosse
    CALME = 2             # tours sans coup reçu ni mouvement : le combat est fini

    def __init__(self, pilote, travail, carte=None):
        """`carte` : le chemin d'un `carte.json` des campagnes passées. Le
        monde ne change pas d'une graine à l'autre — ses murs non plus, et
        les payer une seule fois est toute la raison d'être de la carte."""
        self.p = pilote
        self.travail = travail
        self.n = 0
        self.x, self.y, self.cap = 0, 0, None
        self.visites = {(0, 0): 1}
        self.murs = set()                     # arêtes (x, y, cap) bloquées
        if carte and os.path.exists(carte):
            deja = json.load(open(carte))
            self.murs = {tuple(m) for m in deja.get("murs", [])}
        self.journal = open(os.path.join(travail, "journal.jsonl"), "w")
        self._vue = self._bandeau = None
        self.derniere_capture = None
        self._vies = [0.0] * 5                # les cinq barres LIFE, à la dernière vue
        self.vie = 1.0                        # celle du premier personnage (ARAMIR)
        self.vitalite = 0.0                   # leur somme : la santé du GROUPE
        self.soignes = {}                     # membre -> niveau au dernier soin
        self.recruter = True                  # tenter d'enrôler qui l'on croise
        self.tentes = set()                   # cases où l'on a déjà tenté sa chance
        self.echecs_enrolement = 0
        self.recruter_apres = 0               # rang avant lequel on ne recrute plus
        self._dernier_abord = -99             # dernier essai d'enrôlement (en n)
        self._sans_objectif = 0               # le biais de cap, suspendu jusqu'à n
        self._refrains = {}                   # (x, y, cap, quoi) -> combien de fois
        self._reperes_notes = set()           # (x, y, cap) déjà signalés
        self._bat_vu = None                   # (n, centre, largeur) du dernier bâtiment
        self._vises = set()                   # cases d'où l'on a déjà réaligné la vue
        self._facades = {}                    # (x, y, cap) -> côtés déjà longés

    # -- l'observation ------------------------------------------------------

    def _noter(self, **e):
        e.update(x=self.x, y=self.y, cap=self.cap, n=self.n)
        self.journal.write(json.dumps(e) + "\n")
        self.journal.flush()
        return e

    def observer(self):
        """Une capture : cap, vue, bandeau. C'est l'unique source de vérité."""
        self.n += 1
        f = os.path.join(self.travail, f"pas{self.n:04d}.ppm")
        self.p.capture(f)
        self.derniere_capture = f
        im = Image.open(f).convert("RGB")
        a = np.asarray(im, dtype=int)
        avant = (self._vue, self._bandeau)
        self._vue, self._bandeau = a[:158, :250], a[160:200, :250]
        self.cap, _, _ = direction(f)

        # Les cinq barres LIFE : lignes 186..189, colonnes 21..59 pour le
        # premier, puis de 64 en 64. Orange tant que le personnage vit. C'est
        # le seul endroit où le jeu dit qu'ON NOUS FRAPPE — un monstre au
        # contact ne se voit pas toujours, la barre qui descend se voit
        # toujours. Le GROUPE entier, pas ARAMIR seul : une campagne s'est
        # déclarée à l'agonie avec BORMINA encore à mi-vie.
        self._vies = [
            float(((a[186:190, 21 + 64 * i:60 + 64 * i, 0] > 120)
                   & (a[186:190, 21 + 64 * i:60 + 64 * i, 0]
                      > a[186:190, 21 + 64 * i:60 + 64 * i, 2] + 40)).mean())
            for i in range(5)]
        self.vie = self._vies[0]
        self.vitalite = sum(self._vies)

        if avant[0] is None:
            return dict(d_vue=0.0, d_bandeau=0.0, noir=False,
                        col=0.0, lig=0.0, col_bandeau=0.0, boite=None)

        ecart = np.abs(self._vue - avant[0])
        # Le masque des pixels VRAIMENT changés (au-delà du tramage), et son
        # étendue : c'est elle, et non la moyenne, qui sépare un déplacement
        # d'une silhouette qui remue sur place.
        masque = ecart.max(axis=2) > 10
        colonnes, lignes = masque.any(axis=0), masque.any(axis=1)
        xs, ys = np.where(colonnes)[0], np.where(lignes)[0]
        ecart_b = np.abs(self._bandeau - avant[1])
        return dict(
            d_vue=float(ecart.mean()),
            d_bandeau=float(ecart_b.mean()),
            noir=float(self._vue.mean()) < self.SEUIL_NOIR,
            col=float(colonnes.mean()), lig=float(lignes.mean()),
            # La même géométrie que pour les pas, appliquée au bandeau : une
            # entrée le redessine d'un bord à l'autre, un portrait qui bascule
            # (le crâne d'un mort) n'en touche que sa colonne.
            col_bandeau=float((ecart_b.max(axis=2) > 10).any(axis=0).mean()),
            boite=[int(xs[0]), int(xs[-1]), int(ys[0]), int(ys[-1])] if len(xs) else None)

    # -- les gestes ---------------------------------------------------------

    def tourner_vers(self, cap):
        quarts = (ORDRE.index(cap) - ORDRE.index(self.cap)) % 4
        gestes = [TOURNER_G] if quarts == 3 else [TOURNER_D] * quarts
        for g in gestes:
            self.p.toucher(g)
            self.p.attendre(self.ATTENTE)
        self.observer()
        if self.cap != cap:                   # la boussole fait foi, pas le plan
            self._noter(quoi="tour rate", voulu=cap)

    def _pas_de(self, touche, sens, vers=None):
        """Un pas vérifié : la touche, l'attente, et ce que l'écran en dit.

        Un pas redessine le sol d'un bord à l'autre de la vue ; une silhouette
        qui s'anime ne noircit qu'une bande de colonnes, toujours la même.
        C'est la LARGEUR du changement qui tranche, jamais sa moyenne.
        `vers` est le cap du DÉPLACEMENT quand il diffère du regard : un pas
        latéral marche de côté sans tourner la tête.
        """
        self.p.toucher(touche)
        self.p.attendre(self.ATTENTE)
        obs = self.observer()
        obs["bouge"] = (obs["col"] > self.SEUIL_LARGEUR
                        and obs["d_vue"] > self.SEUIL_BRUIT)
        if obs["bouge"] and obs["d_bandeau"] <= self.SEUIL_EVENEMENT and not obs["noir"]:
            dx, dy = PAS_MONDE[vers or self.cap]
            self.x, self.y = self.x + sens * dx, self.y + sens * dy
            self.visites[(self.x, self.y)] = self.visites.get((self.x, self.y), 0) + 1
        return obs

    def avancer(self):
        return self._pas_de(AVANCER, +1)

    def reculer(self):
        return self._pas_de(RECULER, -1)

    def pas_lateral(self, cote):
        """Un pas de côté, cap inchangé : la case voisine à gauche ou à droite.

        Les touches 4 et 6 du pavé, relevées par paires dans `partie.py` mais
        jamais employées jusqu'ici. Le côté suit le pavé — 4 à gauche, 6 à
        droite ; si le jeu les inverse, la façade se longe quand même, dans
        l'autre sens, et l'estime seule s'en ressentira.
        """
        i = ORDRE.index(self.cap)
        if cote == "G":
            return self._pas_de(PAS_G, +1, ORDRE[(i - 1) % 4])
        return self._pas_de(PAS_D, +1, ORDRE[(i + 1) % 4])

    def _classer(self, obs):
        """Ce que l'écran vient de dire — dans l'ordre où ça presse."""
        if obs["noir"]:
            return "mort"
        if obs["d_bandeau"] > self.SEUIL_EVENEMENT:
            # La campagne du 27 août s'est crue ENTRÉE sur la mort d'ARAMIR :
            # son portrait devenu crâne pesait 13,9 au bandeau, autant qu'une
            # porte. Mais un portrait ne bascule que sa colonne — une entrée,
            # un dialogue, redessinent le bandeau d'un bord à l'autre.
            if obs.get("col_bandeau", 1.0) < 0.60:
                return "perte"
            # Un dialogue est une boîte NOIRE à texte clair posée sur le
            # bandeau ; un intérieur redessine le bandeau, il ne l'éteint pas.
            sombre = float((self._bandeau.sum(axis=2) < 120).mean())
            return "dialogue" if sombre > 0.45 else "interieur"
        if self._bloc_devant(obs) or silhouette(self.derniere_capture) > self.SEUIL_MENACE:
            return "menace"
        return None

    def _bloc_devant(self, obs):
        """Le pas a échoué et quelque chose remue devant : c'est QUELQU'UN.

        Un mur ne s'anime pas. Le gardien d'Angarahn, lui, ne noircit qu'une
        bande de colonnes — 96..163, toujours la même — pendant que le reste
        de la vue ne bouge pas d'un pixel. C'est ce qui le distingue à la fois
        d'un pas (pleine largeur) et d'une haie (rien du tout), là où sa
        silhouette dans le ciel ne vaut que 0,03 et passe sous tous les seuils.
        """
        return (obs.get("boite") is not None
                and obs.get("col", 1.0) < self.SEUIL_BLOC
                and obs.get("d_vue", 0.0) > self.SEUIL_BRUIT)

    # -- l'équipe et les rencontres ------------------------------------------

    def vies(self):
        """Les cinq barres LIFE, de gauche à droite — 0 pour un cadre vide.

        Relevées par `observer()` sur la capture, pas relues du disque : toute
        décision doit porter sur la MÊME image que celle qu'on vient de voir.
        """
        return list(self._vies)

    def membres(self):
        return sum(1 for v in self.vies() if v > 0.05)

    def horizon(self):
        """Ce qui se découpe sur le ciel, classé par couleur.

        La silhouette globale dit « quelque chose est là » ; elle ne dit pas
        QUOI. Le toit du village est gris pierre, la végétation verte, les
        gardiens bruns : la couleur moyenne de chaque massif suffit à les
        séparer, et un bâtiment vu de loin vaut mieux qu'une estime juste.
        Rend une liste de (x_debut, x_fin, genre) en colonnes d'écran.
        """
        a = np.asarray(Image.open(self.derniere_capture).convert("RGB"), dtype=int)
        ciel = a[0:100, 0:250]
        r, v, b = ciel[:, :, 0], ciel[:, :, 1], ciel[:, :, 2]
        masse = ~((b > r + 20) | ((r > 150) & (v > 150) & (b > 150)))
        colonnes = masse.mean(axis=0) > 0.10
        massifs, debut = [], None
        for x, m in enumerate(list(colonnes) + [False]):
            if m and debut is None:
                debut = x
            elif not m and debut is not None:
                if x - debut >= 5:
                    zone = masse[:, debut:x]
                    rr = float(r[:, debut:x][zone].mean())
                    vv = float(v[:, debut:x][zone].mean())
                    bb = float(b[:, debut:x][zone].mean())
                    if vv > rr + 12 and vv > bb + 12:
                        genre = "vegetation"
                    elif abs(rr - vv) < 28 and abs(vv - bb) < 28 and rr > 90:
                        genre = "batiment"          # gris pierre
                    else:
                        genre = "creature"
                    massifs.append((debut, x, genre))
                debut = None
        return massifs

    CENTRE_VUE = 125    # la colonne où regarde le groupe, sur les 250 de la vue

    def batiment_en_vue(self):
        """Le bâtiment le plus proche dans le ciel : (centre, largeur), ou None.

        Le plus LARGE est le plus proche — c'est lui qu'on peut atteindre
        avant que l'estime ne dérive, et sa porte qu'on ira chercher.
        """
        bats = [(x0, x1) for x0, x1, g in self.horizon() if g == "batiment"]
        if not bats:
            return None
        x0, x1 = max(bats, key=lambda b: b[1] - b[0])
        return ((x0 + x1) // 2, x1 - x0)

    def chercher_porte(self, cote, essais=5):
        """La main sur la façade : un pas de côté, un essai d'entrer, et ainsi
        de suite le long du mur.

        La porte ne se voit pas dans le ciel — elle se trouve au toucher,
        comme l'ouverture d'une haie, mais on la CHERCHE au lieu de tourner le
        dos au bâtiment qu'on est venu voir. Rend « entree », « marche » (une
        case libre : ruelle ou porche traversé), « mort », ou None si la
        façade s'est finie sans porte.
        """
        self._noter(quoi="porte cherchee", cote=cote)
        for _ in range(essais):
            if not self.pas_lateral(cote)["bouge"]:
                return None                   # l'angle du bâtiment, ou un mur
            r = self.avancer()
            genre = self._classer(r)
            if genre == "mort":
                return "mort"
            if genre == "interieur":
                self._noter(quoi="porte", cote=cote)
                return "entree"
            if r["bouge"]:
                return "marche"
        return None

    def personne_en_vue(self):
        """Un errant abordable dans le ciel : son x d'écran, ou None.

        Trois relevés tranchent, et `horizon()` les rend déjà tels quels :

            BORMINA à trois pas    x=115..146    31 px   « creature »
            le gardien d'Angarahn  x=107..167    60 px   « creature »
            l'arbre du bord gauche x=  0..101   101 px   « vegetation »

        L'ancienne règle prenait la bande la PLUS LARGE du ciel : c'était donc
        toujours l'arbre, et jamais l'errante. Les soixante enrôlements de la
        campagne du 27 août visaient le décor ou le gardien, aucun une recrue.
        On choisit désormais, parmi les massifs de chair, celui qui a la taille
        d'un homme et se tient le plus près du centre de la vue — la végétation
        s'écarte par la couleur, le colosse par la largeur, et les deux tests
        sont indépendants.

        Sa limite, mesurée elle aussi : à sept pas, l'errante ne fait plus que
        dix pixels et sa couleur se noie dans l'herbe ; `horizon()` la classe
        alors « vegetation » et on ne la voit pas. On ne recrute donc qu'à
        portée de marche — ce que fait déjà `ouverture()`, qui avance de trois
        pas avant de tendre la main.
        """
        candidats = [(x0, x1) for x0, x1, genre in self.horizon()
                     if genre == "creature" and 8 <= x1 - x0 <= self.LARGEUR_ERRANT]
        if not candidats:
            return None
        x0, x1 = min(candidats,
                     key=lambda b: abs((b[0] + b[1]) // 2 - self.CENTRE_VUE))
        return (x0 + x1) // 2

    def enroler_en_vue(self, cible_x):
        """Tente d'enrôler la personne en vue. Vrai si l'équipe a grandi."""
        avant = self.membres()
        self.p.toucher(action(0)); self.p.attendre(30)
        self.p.cliquer(30, 184); self.p.attendre(30)          # ENROLER
        self.p.cliquer(cible_x, 85); self.p.attendre(50)      # la personne
        self.observer()
        centre = self._vue[55:145, 90:230]
        fiche = float((centre.sum(axis=2) < 120).mean()) > 0.5
        if fiche:
            self.p.cliquer(124, 136); self.p.attendre(50)     # OK sur la fiche
            self.p.cliquer(127, 135); self.p.attendre(80)     # OK sur le vote
        else:
            # Pas de fiche : c'était un conteur, ou le clic est tombé à côté.
            # Le bouton droit referme ce qui s'est ouvert (livret, ERGONOMIE).
            self.p.cliquer(160, 100, 2); self.p.attendre(20)
            self.p.cliquer(160, 100, 2); self.p.attendre(20)
        self.observer()
        apres = self.membres()
        self._noter(quoi="enrolement", cible=cible_x, fiche=fiche,
                    avant=avant, apres=apres)
        # Un vote peut échouer sans erreur de visée : le livret veut que les
        # caractères s'accordent, et un groupe désuni refuse la recrue. Mais
        # trois refus d'affilée, c'est qu'on s'acharne sur du décor ou sur un
        # monstre — on suspend, et on marche.
        if apres > avant:
            self.echecs_enrolement = 0
        else:
            self.echecs_enrolement += 1
            if self.echecs_enrolement >= 3:
                self.recruter_apres = self.n + 40
                self.echecs_enrolement = 0
                self._noter(quoi="recrutement suspendu", jusqu_a=self.recruter_apres)
        return apres > avant

    def _tenter_enrolement(self):
        """Un essai d'enrôlement, si c'est le moment et le lieu. Vrai s'il prend.

        Une seule tentative par case : c'est ce qui manquait le 27 août, où le
        marcheur a rejoué soixante fois le même clic sur le même gardien.
        """
        if not self.recruter or self.n < self.recruter_apres:
            return False
        if self.membres() >= 5 or (self.x, self.y) in self.tentes:
            return False
        if self.n - self._dernier_abord <= 8:
            return False
        if silhouette(self.derniere_capture) >= 0.25:
            return False                      # l'écran n'est pas calme
        vivants = [v for v in self.vies() if v > 0.05]
        if not vivants or min(vivants) <= 0.6:
            return False                      # on soigne avant de recruter
        cible = self.personne_en_vue()
        if cible is None:
            return False
        self.tentes.add((self.x, self.y))
        self._dernier_abord = self.n
        return self.enroler_en_vue(cible)

    def soigner(self, membre=0):
        """PREMIERS SOINS d'ARAMIR sur un médaillon. Un essai, sans garantie :
        la réussite dépend de sa compétence, et un blessé retouché ne se
        soigne pas deux fois (livret)."""
        self.p.toucher(action(0)); self.p.attendre(30)
        self.p.cliquer(175, 164); self.p.attendre(30)         # PREMIERS SOINS
        self.p.cliquer(16 + 64 * membre, 178); self.p.attendre(60)
        self.p.cliquer(160, 100, 2); self.p.attendre(20)      # referme au besoin
        self.observer()
        self._noter(quoi="soins", membre=membre,
                    vie=round(self.vies()[membre], 2))

    def _veiller_aux_blesses(self):
        """Panser les blessés — une fois par blessure, pas une de plus.

        Le livret est formel : un blessé retouché ne se soigne pas deux fois.
        Sans mémoire, le pansement d'après-combat rejoue le même geste inutile
        à chaque escarmouche et paie chaque fois ses 170 tics. On retient donc
        le niveau auquel on a traité chacun, et on n'y revient que s'il a
        rebaissé depuis. Un refus — groupe désuni, compétence trop faible — est
        noté, pas réessayé.
        """
        for i, v in enumerate(self.vies()):
            if not 0.05 < v < self.SEUIL_BLESSE:
                continue
            if v >= self.soignes.get(i, 1.01) - 0.05:
                continue                       # déjà pansé à ce niveau-là
            self.soigner(i)
            # On retient le niveau APRÈS le geste, pas avant. Soin réussi
            # (0,45 -> 0,80), une blessure ultérieure à 0,55 est une blessure
            # NEUVE et se panse ; soin refusé (le niveau ne bouge pas), on ne
            # revient qu'après une vraie rechute. Retenir le niveau d'avant
            # aurait interdit tout second pansement de la partie.
            self.soignes[i] = self.vies()[i]

    def parler(self):
        """Faire avancer un échange d'une page, et regarder ce qui s'affiche.

        Les dialogues d'Ishar se déroulent page à page. Sans geste pour tourner
        la page, on ne lit que la PREMIÈRE ligne de ce qu'un PNJ a à dire — et
        le longplay montre que c'est la dernière qui porte la route du village
        (`DEFAUTS.md`, sources extérieures). Le clic gauche au centre de la vue
        est le geste du livret ; le droit referme, et on ne s'en sert pas ici.
        """
        self.p.cliquer(self.CENTRE_VUE + 35, 100)
        self.p.attendre(60)
        obs = self.observer()
        self._noter(quoi="page", d_bandeau=round(obs["d_bandeau"], 1))
        return obs

    def riposter(self, coups=10):
        """Les cases ATTACK de tous ceux qui tiennent debout, au rythme des armes.

        Le livret : la case change de couleur pendant l'attaque et il faut
        attendre qu'elle revienne pour refrapper. Quarante tics entre deux
        coups suffisent.

        On rompt à trois choses : ARAMIR sous 0,35 (`fuir()` prend le relais),
        plus personne debout, ou DEUX tours sans coup reçu ni rien qui remue
        devant — l'ennemi est alors mort ou parti. C'est cette dernière sortie
        qui manquait : elle interrogeait `silhouette()` contre un seuil de
        0,30, or mesurée sur le gardien d'Angarahn au contact elle ne vaut que
        0,03. Le combat s'arrêtait donc TOUJOURS au premier tour, et le
        journal du 27 août montre le groupe encaissant 0,77 puis 0,69, 0,51,
        0,41, 0,31 en ne rendant qu'un seul coup à chaque fois.

        Et l'on frappe avec les vivants, à leur rang réel : `membres()` rend un
        COMPTE, si bien qu'ARAMIR tombé, c'est sa case vide qu'on martelait
        pendant que BORMINA regardait.
        """
        calme = 0
        for _ in range(coups):
            avant = self.vitalite
            for i, v in enumerate(self.vies()):
                if v > 0.05:
                    self.p.toucher(attaque(i))
                    self.p.attendre(12)
            self.p.attendre(28)
            obs = self.observer()
            frappe = self.vitalite < avant - 0.005
            # « Quelque chose remue devant » se lit sur la BANDE de colonnes,
            # pas sur la moyenne : relevé sur les six tours du combat de la
            # campagne 2, l'ennemi vivant tient col=0,27 tour après tour.
            # La moyenne seule prendrait n'importe quel scintillement pour
            # l'adversaire et ferait frapper dix tours contre un cadavre.
            remue = self._bloc_devant(obs)
            self._noter(quoi="coup", vies=[round(v, 2) for v in self.vies()],
                        frappe=frappe, remue=round(obs["d_vue"], 1))
            if self.membres() == 0:
                break                          # plus personne debout
            if self.vie < 0.35:
                break                          # un mort ne gagne pas le combat
            calme = 0 if (frappe or remue) else calme + 1
            if calme >= self.CALME:
                break
        return self.vitalite

    def fuir(self):
        """Rompre le combat : demi-tour et trois pas de course.

        La campagne 2 a payé pour l'apprendre — six coups rendus, la vie de
        0,87 à zéro, et l'ennemi debout. Sous 40 %, continuer à frapper n'est
        plus du courage, c'est la mort d'ARAMIR ; on décroche.
        """
        self._noter(quoi="fuite", vie=round(self.vie, 2))
        self.tourner_vers(ORDRE[(ORDRE.index(self.cap) + 2) % 4])
        for _ in range(3):
            if not self.avancer()["bouge"]:
                break

    # -- la règle du marcheur -----------------------------------------------

    def _candidates(self):
        """Droite, gauche, demi-tour — la case la moins visitée d'abord,
        les arêtes déjà connues comme murs en dernier."""
        i = ORDRE.index(self.cap)
        caps = [ORDRE[(i + 1) % 4], ORDRE[(i - 1) % 4], ORDRE[(i + 2) % 4]]

        def cout(cap):
            dx, dy = PAS_MONDE[cap]
            cible = (self.x + dx, self.y + dy)
            return ((self.x, self.y, cap) in self.murs,
                    self.visites.get(cible, 0),
                    caps.index(cap))
        return sorted(caps, key=cout)

    def explorer(self, budget=80, objectif=None, rendre_sur=frozenset()):
        """Marche jusqu'à un intérieur, la mort, ou le budget.

        `objectif` est un cap préféré : dès qu'un pas a réussi, le marcheur
        s'y remet si rien ne l'en a encore empêché ICI. Contre une haie, cela
        donne la main sur le mur : un pas de côté, un nouvel essai vers le
        but, et ainsi de suite jusqu'à l'ouverture.

        `rendre_sur` est l'ensemble des événements sur lesquels on RETOURNE au
        lieu de poursuivre — « mur », « repere », « dialogue », « menace »,
        « encercle », « enrolement », « attaque subie », « perte ». Sans lui le
        marcheur ne rend la main qu'à quatre endroits (MORT, AGONIE, ENTREE,
        budget) : quiconque décide au-dessus de lui déciderait une fois, puis
        n'entendrait plus parler du jeu pendant tout le budget. Vide, ce
        paramètre ne change rien — c'est le marcheur d'avant, au caractère près.
        """
        self.observer()
        echecs = 0
        while self.n < budget:
            vitalite_avant = self.vitalite
            r = self.avancer()

            # On nous frappe ? Une barre a baissé — n'IMPORTE laquelle, pas
            # seulement celle d'ARAMIR : on rend les coups AVANT de continuer
            # à marcher, fuir en tournant le dos a déjà tué.
            if self.vitalite < vitalite_avant - 0.02:
                e = self._noter(quoi="attaque subie",
                                vies=[round(v, 2) for v in self.vies()])
                self.riposter()
                # L'agonie, c'est quand plus PERSONNE ne tient debout. La
                # campagne 2 s'est déclarée perdue sur la seule barre d'ARAMIR
                # alors que BORMINA était encore à 0,51 : un groupe amputé
                # n'est pas un groupe mort.
                if self.membres() == 0:
                    return self._noter(quoi="AGONIE")
                if self.vie < 0.40:
                    self.fuir()
                # Le combat fini, on panse : un blessé qui repart sans soins
                # meurt à l'escarmouche suivante — BORMINA l'a montré à 0,05.
                self._veiller_aux_blesses()
                echecs = 0
                if "attaque subie" in rendre_sur:
                    return e
                continue

            genre = self._classer(r)
            if genre == "mort":
                return self._noter(quoi="MORT")
            if genre == "perte":
                # Un portrait a basculé : quelqu'un est tombé. On riposte, et
                # la règle des 40 % décide ensuite — comme pour un coup reçu.
                e = self._noter(quoi="perte", vies=[round(v, 2) for v in self.vies()])
                if self.membres() == 0:
                    return self._noter(quoi="AGONIE")
                self.riposter()
                if self.membres() == 0:
                    return self._noter(quoi="AGONIE")
                if self.vie < 0.40:
                    self.fuir()
                self._veiller_aux_blesses()
                echecs = 0
                if "perte" in rendre_sur:
                    return e
                continue
            if genre == "interieur":
                return self._noter(quoi="ENTREE", d_vue=round(r["d_vue"], 1),
                                   d_bandeau=round(r["d_bandeau"], 1))
            if genre == "dialogue":
                # Qui lit les échanges doit les voir : on rend la main avec la
                # boîte ENCORE À L'ÉCRAN. Attendre 200 tics d'abord, c'était
                # faire décider sur une vue déjà vide — et c'est justement
                # dans ces lignes-là qu'un PNJ donne la route du village.
                if "dialogue" in rendre_sur:
                    return self._noter(quoi="dialogue")
                self._noter(quoi="dialogue")
                self.p.attendre(200)          # sans lecteur, on laisse passer
                self.observer()
                echecs = 0
                continue
            if genre == "menace":
                # Un monstre n'est PAS un mur : il patrouille — on recule, on
                # laisse passer la ronde, on regarde à nouveau. MAIS une
                # menace qui ne bouge pas au troisième passage n'est pas une
                # ronde : c'est un obstacle mal classé, et il devient un mur.
                # La v4 a répété trente-quatre fois la même reculade au même
                # endroit ; ce refrain-là est désormais compté.
                e = self._noter(quoi="menace", sil=round(silhouette(self.derniere_capture), 2))
                cle = (self.x, self.y, self.cap, "menace")
                self._refrains[cle] = self._refrains.get(cle, 0) + 1
                if self._refrains[cle] >= 3:
                    self.murs.add((self.x, self.y, self.cap))
                    self._sans_objectif = self.n + 20
                    e = self._noter(quoi="refrain", devient="mur")
                    self.tourner_vers(self._candidates()[0])
                    echecs = 0
                    if "menace" in rendre_sur:
                        return e
                    continue
                self.reculer()
                self.p.attendre(150)
                o = self.observer()
                # Toujours là après la reculade et l'attente ? Alors ce n'était
                # pas une ronde. La silhouette seule ne suffit pas à le dire :
                # le gardien au contact ne pèse que 0,03 dans le ciel.
                if self._bloc_devant(o) or silhouette(self.derniere_capture) > self.SEUIL_MENACE:
                    self.tourner_vers(self._candidates()[0])
                echecs = 0
                if "menace" in rendre_sur:
                    return e
                continue

            if r["bouge"]:
                echecs = 0
                self._noter(quoi="pas", d_vue=round(r["d_vue"], 1))
                bat = self.batiment_en_vue()
                if bat:
                    centre, largeur = bat
                    self._bat_vu = (self.n, centre, largeur)
                    if (self.x, self.y, self.cap) not in self._reperes_notes:
                        self._reperes_notes.add((self.x, self.y, self.cap))
                        e = self._noter(quoi="repere", genre="batiment",
                                        x_ecran=centre, largeur=largeur)
                        if "repere" in rendre_sur:
                            return e
                    # Un bâtiment vu devient le but : le biais de cap se tait
                    # tant qu'il est en vue. La campagne du 27 août l'a noté
                    # quatorze fois sans jamais marcher dessus. Et s'il déborde
                    # franchement de l'axe, un pas de côté le recentre — pas un
                    # quart de tour, qui le jetterait hors du champ.
                    self._sans_objectif = max(self._sans_objectif, self.n + 3)
                    if largeur >= 25 and (self.x, self.y) not in self._vises:
                        if centre < 85 or centre > 165:
                            self._vises.add((self.x, self.y))
                            self.pas_lateral("G" if centre < 85 else "D")
                            continue
                # On n'aborde que ce qui a une taille d'homme, l'écran calme
                # et l'équipe entière : la campagne a déjà vu le marcheur
                # tendre la main à un gardien à massue, et le payer.
                if self._tenter_enrolement() and "enrolement" in rendre_sur:
                    return self._noter(quoi="recrue", membres=self.membres())
                # Le biais vers l'objectif se suspend quand il fait tourner
                # en rond : une case foulée cinq fois n'a plus rien à donner.
                if self.visites.get((self.x, self.y), 0) > 5 and self.n >= self._sans_objectif:
                    self._sans_objectif = self.n + 15
                    self._noter(quoi="pause objectif")
                dx, dy = PAS_MONDE.get(objectif, (0, 0)) if objectif else (0, 0)
                if (objectif and self.cap != objectif
                        and self.n >= self._sans_objectif
                        and (self.x, self.y, objectif) not in self.murs
                        and self.visites.get((self.x + dx, self.y + dy), 0) < 3):
                    self.tourner_vers(objectif)
                continue

            echecs += 1
            if echecs < self.ESSAIS:
                continue

            echecs = 0
            # Un bâtiment était en vue il y a peu ? Alors ce « mur » est sa
            # FAÇADE, et la porte se cherche en la longeant — jamais en lui
            # tournant le dos.
            if self._bat_vu and self.n - self._bat_vu[0] <= 10:
                _, centre, _ = self._bat_vu
                self._bat_vu = None
                # Une façade par côté, pas une de plus : la campagne 7 a longé
                # deux fois la même, du même côté, et payé deux fois le même
                # couloir vide. Au second passage on part de l'autre main ; les
                # deux mains jouées, c'est un mur comme un autre.
                cle = (self.x, self.y, self.cap)
                prefere = "G" if centre < self.CENTRE_VUE else "D"
                cotes = [c for c in (prefere, "D" if prefere == "G" else "G")
                         if c not in self._facades.get(cle, set())]
                if cotes:
                    self._facades.setdefault(cle, set()).add(cotes[0])
                    porte = self.chercher_porte(cotes[0])
                    if porte == "mort":
                        return self._noter(quoi="MORT")
                    if porte == "entree":
                        return self._noter(quoi="ENTREE", par="porte")
                    if porte == "marche":
                        continue
                # None : la façade est finie et l'« avancer » du bout vient
                # d'échouer ICI — le mur se note à la case où l'on se tient.
            # Un mur. On le note pour ne plus y revenir, et on tourne.
            self.murs.add((self.x, self.y, self.cap))
            prochain = self._candidates()[0]
            if (self.x, self.y, prochain) in self.murs:
                # Bloqué des quatre côtés : une haie ne se referme pas derrière
                # soi, ces « murs »-là sont des monstres. On se bat, et on
                # oublie les murs d'ici — ils bougent.
                e = self._noter(quoi="encercle")
                self.riposter()
                self.murs = {m for m in self.murs if (m[0], m[1]) != (self.x, self.y)}
                if "encercle" in rendre_sur:
                    return e
                continue
            # Quand quelqu'un décide au-dessus de nous, le choix de la
            # NOUVELLE DIRECTION lui revient : on rend la main sans avoir
            # tourné. `_candidates()` reste le meilleur choix aveugle — la
            # case la moins foulée, à droite d'abord — mais il ne sait ni ce
            # qu'il y a dans le ciel ni ce qu'un PNJ vient de dire. Tourner
            # d'abord, c'était présenter à l'esprit une vue déjà choisie.
            if "mur" in rendre_sur:
                return self._noter(quoi="mur", candidat=prochain)
            self._noter(quoi="mur", puis=prochain)
            self.tourner_vers(prochain)
        return self._noter(quoi="budget")


def formation(p):
    """File indienne : BORMINA derrière ARAMIR (Ctrl+7, damier 5x5).

    En ligne, tout le monde encaisse ; en colonne, seule la tête se bat au
    corps à corps et les autres sont à l'abri (livret, TACTIQUE). Les cases
    du damier font 11 pixels : le symbole se prend, se pose, et le bouton
    droit referme.
    """
    p.toucher(*TACTIQUE)
    p.attendre(50)
    p.cliquer(279, 75)                    # le symbole de BORMINA
    p.attendre(20)
    p.cliquer(268, 86)                    # la case sous ARAMIR
    p.attendre(30)
    p.cliquer(160, 100, 2)                # refermer
    p.attendre(20)


def ouverture(p):
    """L'ouverture de partie : l'errante de l'est rejoint l'équipe.

    Trois pas à l'est du départ marche une voleuse, BORMINA — niveau 1,
    force 7, agilité 8. Le menu ACTION d'ARAMIR (F1) porte ENRÔLER, le clic
    sur elle ouvre sa fiche, et le vote passe : un homme seul vote pour.
    Les coordonnées ne valent que sous la graine 4660 : c'est une OUVERTURE,
    au sens des échecs — une suite connue qui mène à une position saine.
    """
    while p.tic() < 1400:
        p.attendre(50)
    for _ in range(3):
        p.toucher(AVANCER)
        p.attendre(24)
    p.toucher(action(0))
    p.attendre(40)
    p.cliquer(30, 184)                    # ENROLER
    p.attendre(30)
    p.cliquer(128, 85)                    # l'errante, dans la vue
    p.attendre(60)
    p.cliquer(124, 136)                   # OK sur sa fiche
    p.attendre(60)
    p.cliquer(127, 135)                   # OK sur le vote
    p.attendre(80)


if __name__ == "__main__":
    travail = sys.argv[1] if len(sys.argv) > 1 else "/tmp/joueur"
    budget = int(sys.argv[2]) if len(sys.argv) > 2 else 60
    p = Pilote(travail, ecran=os.environ.get("ISHAR_ECRAN", "1") == "1")
    try:
        ouverture(p)                          # l'intro, puis BORMINA
        j = Joueur(p, travail)
        fin = j.explorer(budget, objectif=os.environ.get("ISHAR_OBJECTIF") or None)
        print(json.dumps(fin))
        print(f"cases visitées : {len(j.visites)}, murs notés : {len(j.murs)}")
    finally:
        p.fermer()
