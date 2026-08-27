#!/usr/bin/env python3
"""Harnais de partie : joue Ishar au CLAVIER, comme sur le PC d'origine.

Le jeu vise le PC et rien d'autre. Le manuel PC donne le pavé numérique pour
tout le déplacement, sans modificateur ; CONTROL n'entre que pour les deux
panneaux et la sortie. La souris n'est gardée que pour les menus qui n'ont pas
d'équivalent clavier (les lignes du menu de sauvegarde, les icônes de fiche).

`ISHAR_AUTOKEY` attend le CARACTÈRE de la touche, pas son code d'analyse — la
VM le retrouve par `Clavier.CodeAnalysePour`. Les chiffres du pavé numérique
sont donc '1'..'9', et ils y gagnent sur ceux de la rangée du haut, qu'un
clavier AZERTY laisse à '&é"...'. Le troisième champ est l'état des touches de
modification, au format `INT 16h AH=02h` : 0x04 pour CONTROL.
"""
import os, subprocess, json

# -- déplacements : pavé numérique, SANS modificateur ------------------------
#
# RELEVÉ, pas recopié. Les six touches répondent toutes, et c'est la BOUSSOLE
# qui dit laquelle tourne : après trois « 1 » elle passe de E-en-haut à
# S-en-haut, après trois « 4 » elle ne bouge pas d'un pixel. Le décor, lui,
# change dans les deux cas. Chaque touche et son opposée rendent la même suite
# d'écarts à l'envers — 8/2, 1/3 et 4/6 vont donc bien par paires.
#
#   8 : avancer          2 : reculer
#   1 : quart de tour    3 : quart de tour (l'autre sens)
#   4 : pas latéral      6 : pas latéral (l'autre sens)
#
# Une liste de commandes qui circule donne 4/6 pour les quarts de tour et 1/3
# pour les pas latéraux. Le jeu fait l'inverse ; ce sont ses pixels qui
# tranchent.
AVANCER   = 0x38   # 8
RECULER   = 0x32   # 2
TOURNER_G = 0x31   # 1  quart de tour
TOURNER_D = 0x33   # 3  quart de tour, l'autre sens
PAS_G     = 0x34   # 4  pas latéral
PAS_D     = 0x36   # 6  pas latéral, l'autre sens

# -- panneaux : CONTROL + pavé numérique -------------------------------------
CTRL      = 0x04
TACTIQUE  = (0x37, CTRL)   # Ctrl+7
SAUVEGARDE= (0x39, CTRL)   # Ctrl+9

# -- équipe : F1..F5 ACTION, F6..F10 ATTAQUE ---------------------------------
def action(i):  return 0xBB + i          # i de 0 à 4  -> F1..F5
def attaque(i): return 0xC0 + i          # i de 0 à 4  -> F6..F10

ECHAP = 0x1B
RETOUR = 0x0D

MOUVEMENTS = {"avancer":AVANCER, "reculer":RECULER,
              "tourner_g":TOURNER_G, "tourner_d":TOURNER_D,
              "pas_g":PAS_G, "pas_d":PAS_D}

# L'introduction : quatre écrans à franchir, puis « 2 » pour FRANÇAIS.
PROLOGUE = ["150", "300", "450", "600", "750", "900:0x32", "1050:0x32"]
DEBUT = 1400          # le monde répond à partir d'ici (le fondu d'entrée finit vers 1350)

def touches(actions, pas=45, t0=DEBUT):
    """actions : noms de MOUVEMENTS, ou (caractere, modificateurs), ou caractere."""
    k = list(PROLOGUE)
    t = t0
    for a in actions:
        if isinstance(a, str):  car, mod = MOUVEMENTS[a], 0
        elif isinstance(a, tuple): car, mod = a
        else: car, mod = a, 0
        k.append(f"{t}:0x{car:02X}" + (f":{mod}" if mod else ""))
        t += pas
    return ",".join(k), t

def jouer(actions, sortie, pas=45, frames=None, seed=4660, clics=None,
          shots=None, ecran=False, extra=None):
    k, fin = touches(actions, pas)
    frames = frames or fin + 400
    os.makedirs(sortie, exist_ok=True)
    env = dict(os.environ, ISHAR_SEED=str(seed), ISHAR_AUTOKEY=k,
               ISHAR_SHOTS=f"{sortie}/p:{shots or pas}")
    if clics: env["ISHAR_CLICS"] = clics
    if not ecran:
        env.update(SDL_VIDEODRIVER="dummy", SDL_AUDIODRIVER="dummy")
    if extra: env.update(extra)
    r = subprocess.run(["dotnet","run","--project","Ishar","--no-build","--",
                        "--frames", str(frames)],
                       env=env, capture_output=True, text=True, timeout=3600)
    json.dump({"actions":[a if isinstance(a,str) else list(a) if isinstance(a,tuple) else a
                          for a in actions],
               "pas":pas, "frames":frames, "seed":seed},
              open(f"{sortie}/scenario.json","w"), indent=1)
    open(f"{sortie}/sortie.txt","w").write(r.stdout)
    open(f"{sortie}/erreur.txt","w").write(r.stderr)
    return r
