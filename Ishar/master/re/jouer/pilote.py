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
from partie import (AVANCER, RECULER, TOURNER_G, TOURNER_D, PROLOGUE, TACTIQUE,
                    action, attaque)
from repere import silhouette

PAS_MONDE = {"E": (1, 0), "S": (0, 1), "W": (-1, 0), "N": (0, -1)}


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
            env=env,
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
    SEUIL_PAS = 3.0     # en dessous, la vue n'a pas changé : pas de pas.
                        # Un PNJ qui remue dans la plaine fait moins de 3 ;
                        # un vrai pas en fait 10 à 50.
    SEUIL_EVENEMENT = 12  # le bandeau d'équipe bascule : quelque chose se joue
    SEUIL_NOIR = 20     # l'écran s'éteint : le groupe est mort
    SEUIL_MENACE = 0.45   # le ciel se remplit : quelqu'un est devant, et grand.
                          # Les gardiens d'Angarahn font 0,93, le toit du
                          # village 0,14, la plaine moins de 0,1.

    def __init__(self, pilote, travail):
        self.p = pilote
        self.travail = travail
        self.n = 0
        self.x, self.y, self.cap = 0, 0, None
        self.visites = {(0, 0): 1}
        self.murs = set()                     # arêtes (x, y, cap) bloquées
        self.journal = open(os.path.join(travail, "journal.jsonl"), "w")
        self._vue = self._bandeau = None
        self.derniere_capture = None
        self.vie = 1.0                        # la barre LIFE du premier personnage
        self.recruter = True                  # tenter d'enrôler qui l'on croise
        self._dernier_abord = -99             # dernier essai d'enrôlement (en n)
        self._sans_objectif = 0               # le biais de cap, suspendu jusqu'à n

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

        # La barre LIFE du premier personnage : lignes 186..189, colonnes
        # 21..59, orange tant qu'il vit. C'est le seul endroit où le jeu dit
        # qu'ON NOUS FRAPPE — un monstre au contact ne se voit pas toujours,
        # la barre qui descend se voit toujours.
        barre = a[186:190, 21:60]
        self.vie = float(((barre[:, :, 0] > 120)
                          & (barre[:, :, 0] > barre[:, :, 2] + 40)).mean())
        if avant[0] is None:
            return dict(d_vue=0.0, d_bandeau=0.0, noir=False)
        return dict(
            d_vue=float(np.abs(self._vue - avant[0]).mean()),
            d_bandeau=float(np.abs(self._bandeau - avant[1]).mean()),
            noir=float(self._vue.mean()) < self.SEUIL_NOIR)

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

    def _pas_de(self, touche, sens):
        """Un pas vérifié : la touche, l'attente, et ce que l'écran en dit."""
        self.p.toucher(touche)
        self.p.attendre(self.ATTENTE)
        obs = self.observer()
        obs["bouge"] = obs["d_vue"] > self.SEUIL_PAS
        if obs["bouge"] and obs["d_bandeau"] <= self.SEUIL_EVENEMENT and not obs["noir"]:
            dx, dy = PAS_MONDE[self.cap]
            self.x, self.y = self.x + sens * dx, self.y + sens * dy
            self.visites[(self.x, self.y)] = self.visites.get((self.x, self.y), 0) + 1
        return obs

    def avancer(self):
        return self._pas_de(AVANCER, +1)

    def reculer(self):
        return self._pas_de(RECULER, -1)

    def _classer(self, obs):
        """Ce que l'écran vient de dire — dans l'ordre où ça presse."""
        if obs["noir"]:
            return "mort"
        if obs["d_bandeau"] > self.SEUIL_EVENEMENT:
            # Un dialogue est une boîte NOIRE à texte clair posée sur le
            # bandeau ; un intérieur redessine le bandeau, il ne l'éteint pas.
            sombre = float((self._bandeau.sum(axis=2) < 120).mean())
            return "dialogue" if sombre > 0.45 else "interieur"
        if silhouette(self.derniere_capture) > self.SEUIL_MENACE:
            return "menace"
        return None

    # -- l'équipe et les rencontres ------------------------------------------

    def vies(self):
        """Les cinq barres LIFE, de gauche à droite — 0 pour un cadre vide."""
        a = np.asarray(Image.open(self.derniere_capture).convert("RGB"), dtype=int)
        mesures = []
        for i in range(5):
            barre = a[186:190, 21 + 64 * i:60 + 64 * i]
            mesures.append(float(((barre[:, :, 0] > 120)
                                  & (barre[:, :, 0] > barre[:, :, 2] + 40)).mean()))
        return mesures

    def membres(self):
        return sum(1 for v in self.vies() if v > 0.05)

    def personne_en_vue(self):
        """Une silhouette de taille humaine dans le ciel : son x, ou None.

        Les gardiens remplissent l'écran (0,93), les arbres collent aux bords ;
        un errant fait une colonne étroite quelque part au milieu. On prend la
        plus longue suite de colonnes marquées : entre 6 et 80 pixels de large,
        c'est quelqu'un.
        """
        a = np.asarray(Image.open(self.derniere_capture).convert("RGB"), dtype=int)
        ciel = a[0:110, 10:240]
        r, v, b = ciel[:, :, 0], ciel[:, :, 1], ciel[:, :, 2]
        masse = ~((b > r + 20) | ((r > 150) & (v > 150) & (b > 150)))
        colonnes = masse.mean(axis=0) > 0.22
        meilleure, debut = (0, 0), None
        for x, m in enumerate(list(colonnes) + [False]):
            if m and debut is None:
                debut = x
            elif not m and debut is not None:
                if x - debut > meilleure[0]:
                    meilleure = (x - debut, debut)
                debut = None
        largeur, x0 = meilleure
        if 6 <= largeur <= 80:
            return 10 + x0 + largeur // 2
        return None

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
        return apres > avant

    def soigner(self, membre=0):
        """PREMIERS SOINS d'ARAMIR sur un médaillon. Un essai, sans garantie :
        la réussite dépend de sa compétence, et un blessé retouché ne se
        soigne pas deux fois (livret)."""
        self.p.toucher(action(0)); self.p.attendre(30)
        self.p.cliquer(175, 164); self.p.attendre(30)         # PREMIERS SOINS
        self.p.cliquer(16 + 64 * membre, 178); self.p.attendre(60)
        self.p.cliquer(160, 100, 2); self.p.attendre(20)      # referme au besoin
        self.observer()
        self._noter(quoi="soins", membre=membre, vie=round(self.vie, 2))

    def riposter(self, coups=8):
        """F6 — la case ATTACK du premier personnage, au rythme de l'arme.

        Le livret : la case change de couleur pendant l'attaque et il faut
        attendre qu'elle revienne pour refrapper. Quarante tics entre deux
        coups suffisent. On s'arrête quand la vie ne baisse plus et que le
        ciel s'est vidé — l'ennemi est mort ou parti.
        """
        for _ in range(coups):
            avant = self.vie
            for i in range(self.membres()):
                self.p.toucher(attaque(i))
                self.p.attendre(12)
            self.p.attendre(28)
            self.observer()
            self._noter(quoi="coup", vie=round(self.vie, 2))
            if self.vie < 0.35:
                break                          # un mort ne gagne pas le combat
            if self.vie >= avant - 0.005 and silhouette(self.derniere_capture) < 0.30:
                break
        return self.vie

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

    def explorer(self, budget=80, objectif=None):
        """Marche jusqu'à un intérieur, la mort, ou le budget.

        `objectif` est un cap préféré : dès qu'un pas a réussi, le marcheur
        s'y remet si rien ne l'en a encore empêché ICI. Contre une haie, cela
        donne la main sur le mur : un pas de côté, un nouvel essai vers le
        but, et ainsi de suite jusqu'à l'ouverture.
        """
        self.observer()
        echecs = 0
        while self.n < budget:
            vie_avant = self.vie
            r = self.avancer()

            # On nous frappe ? La barre a baissé : on rend les coups AVANT de
            # continuer à marcher — fuir en tournant le dos a déjà tué.
            if self.vie < vie_avant - 0.02:
                self._noter(quoi="attaque subie", vie=round(self.vie, 2))
                self.riposter()
                if self.vie < 0.05:
                    return self._noter(quoi="AGONIE")
                if self.vie < 0.40:
                    self.fuir()
                # Le combat fini, on panse : un blessé qui repart sans soins
                # meurt à l'escarmouche suivante — BORMINA l'a montré à 0,05.
                for i, v in enumerate(self.vies()):
                    if 0.05 < v < 0.5:
                        self.soigner(i)
                echecs = 0
                continue

            genre = self._classer(r)
            if genre == "mort":
                return self._noter(quoi="MORT")
            if genre == "interieur":
                return self._noter(quoi="ENTREE", d_vue=round(r["d_vue"], 1),
                                   d_bandeau=round(r["d_bandeau"], 1))
            if genre == "dialogue":
                # On lit, on laisse le texte s'effacer, on reprend.
                self._noter(quoi="dialogue")
                self.p.attendre(200)
                self.observer()
                echecs = 0
                continue
            if genre == "menace":
                # Un monstre n'est PAS un mur : il patrouille. Le noter comme
                # mur empoisonnait la carte — la v3 a tourné en rond entre un
                # faux mur et un vrai. On recule, on laisse passer la ronde,
                # et on regarde à nouveau.
                self._noter(quoi="menace", sil=round(silhouette(self.derniere_capture), 2))
                self.reculer()
                self.p.attendre(150)
                self.observer()
                if silhouette(self.derniere_capture) > self.SEUIL_MENACE:
                    self.tourner_vers(self._candidates()[0])
                echecs = 0
                continue

            if r["bouge"]:
                echecs = 0
                self._noter(quoi="pas", d_vue=round(r["d_vue"], 1))
                # On n'aborde que ce qui a une taille d'homme, l'écran calme
                # et l'équipe entière : la campagne a déjà vu le marcheur
                # tendre la main à un gardien à massue, et le payer.
                if (self.recruter and self.membres() < 5
                        and self.n - self._dernier_abord > 8
                        and silhouette(self.derniere_capture) < 0.25
                        and min(v for v in self.vies() if v > 0.05) > 0.6
                        and self.personne_en_vue() is not None):
                    self._dernier_abord = self.n
                    self.enroler_en_vue(self.personne_en_vue())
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

            # Un mur. On le note pour ne plus y revenir, et on tourne.
            echecs = 0
            self.murs.add((self.x, self.y, self.cap))
            prochain = self._candidates()[0]
            if (self.x, self.y, prochain) in self.murs:
                # Bloqué des quatre côtés : une haie ne se referme pas derrière
                # soi, ces « murs »-là sont des monstres. On se bat, et on
                # oublie les murs d'ici — ils bougent.
                self._noter(quoi="encercle")
                self.riposter()
                self.murs = {m for m in self.murs if (m[0], m[1]) != (self.x, self.y)}
                continue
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
