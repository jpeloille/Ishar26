#!/usr/bin/env python3
"""Lecture des etiquettes `case` d'un switch C#.

Ecrit apres avoir commis DEUX FOIS la meme erreur. `couverture.py` puis
`modes.py` ont tous deux cherche `case 0x([0-9A-F]{2})` — un motif qui ne voit
que le PREMIER terme d'une etiquette. Or

    case 0x8A or 0x8C or 0x8E or 0x90 or 0x92 or 0x94:

en porte six. Le premier compteur donnait des opcodes pour non portes alors
qu'ils l'etaient ; le second annoncait onze modes a ecrire quand il y en avait
quatre. Un compteur qui se trompe est pire qu'un compteur muet, et deux
compteurs qui se trompent pareil sont pires encore.

Cette lecture-la vit donc en un seul endroit.
"""
import re

# `case <etiquette>:` — l'etiquette s'arrete au deux-points, jamais avant.
_CASE = re.compile(r'case\s+([^\n:]+?):')
# un octet hexadecimal isole, pas le prefixe d'un plus long
_OCTET = re.compile(r'0x([0-9A-Fa-f]{2})(?![0-9A-Fa-f])')


def octets_des_case(corps):
    """Tous les octets nommes par les etiquettes `case` de ce fragment.

    Reconnait `case 0x12:`, `case 0x12 or 0x14:`, `case 0x12 or 0x14 or ...:`,
    et les intervalles `case >= 0xNN and <= 0xNN:` / `case >= 0xNN:`.
    """
    out = set()
    for m in _CASE.finditer(corps):
        t = m.group(1).strip()

        r = re.match(r'>=\s*0x([0-9A-Fa-f]{2})\s+and\s+<=\s*0x([0-9A-Fa-f]{2})', t)
        if r:
            out |= set(range(int(r.group(1), 16), int(r.group(2), 16) + 1))
            continue

        # `case >= 0xNN:` sans borne haute — les alias de modes (E7..FF).
        r = re.match(r'>=\s*0x([0-9A-Fa-f]{2})\s*$', t)
        if r:
            out |= set(range(int(r.group(1), 16), 256))
            continue

        out |= {int(a, 16) for a in _OCTET.findall(t)}
    return out


def octets_des_egalites(corps):
    """Les `op == 0xNN` et `op is 0xNN or 0xNN` — le traitement hors switch."""
    out = {int(a, 16) for a in re.findall(r'op == 0x([0-9A-Fa-f]{2})', corps)}
    for m in re.finditer(r'op is ((?:0x[0-9A-Fa-f]{2}(?:\s+or\s+)?)+)', corps):
        out |= {int(a, 16) for a in _OCTET.findall(m.group(1))}
    return out
