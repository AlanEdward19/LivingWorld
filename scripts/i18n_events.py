"""As frases de acontecimento (#1465) abertas em chaves (#1373): cada `[trecho]` presente ou ausente, cada escolha e cada forma por sexo.

A linguagem das frases está em docs/domain/event-sentences.md. Quem usa é o scripts/i18n.py.
"""
import itertools
import json
import os
import re

PATH = "src/LivingWorld.Api/Visual/Events/sentences.json"
PIECE = re.compile(r"\{([^}]*)\}|\[([^\]]*)\]")
PLACE = "em %s"


def _options(slot):
    """[(qual escolha, texto, lacuna)] do que `{slot}` pode virar."""
    equals, colon = slot.find("="), slot.find(":")
    if equals > 0 and (colon < 0 or equals < colon):
        return [((slot[:equals], option.split(":", 1)[0]), option.split(":", 1)[1], None) for option in slot[equals + 1:].split(";")]
    if colon > 0:
        forms = slot[colon + 1:].split("|")
        return [((slot[:colon], index), forms[index], None) for index in range(len(forms))]
    slot = slot.split("~")[0]
    if slot.startswith("oficina "):
        return [((slot, article), article + " %s", slot) for article in ("na", "no")]
    return [(None, "%d" if slot == "n" else PLACE if slot == "onde" else "%s", slot)]


def opened(template):
    """[(escolhas, texto com buracos, lacunas na ordem)] de uma frase com lacunas."""
    parts = [[({}, "", ())]]
    at = 0
    for hit in PIECE.finditer(template):
        parts.append([({}, template[at:hit.start()], ())])
        at = hit.end()
        if hit.group(2) is not None:
            inside = [({**chosen, hit.group(2): True}, text, slots) for chosen, text, slots in opened(hit.group(2))]
            parts.append([({hit.group(2): False}, "", ())] + inside)
        else:
            parts.append([({pick[0]: pick[1]} if pick else {}, text, (slot,) if slot else ()) for pick, text, slot in _options(hit.group(1))])
    parts.append([({}, template[at:], ())])
    found = []
    for way in itertools.product(*parts):
        chosen, fits = {}, True
        for picks, _, _ in way:
            fits = fits and all(chosen.get(key, value) == value for key, value in picks.items())
            chosen.update(picks)
        if fits:
            found.append((chosen, "".join(text for _, text, _ in way), sum((slots for _, _, slots in way), ())))
    return found


def templates(root="."):
    """(onde, frase com lacunas) de sentences.json."""
    def walk(node, trail):
        if isinstance(node, dict):
            for key, value in node.items():
                if key in ("one", "many") and isinstance(value, str):
                    yield trail, value
                else:
                    yield from walk(value, trail + "." + key if trail else key)
        elif isinstance(node, list):
            for value in node:
                yield from walk(value, trail)
    path = os.path.join(root, PATH)
    if os.path.exists(path):
        with open(path, encoding="utf-8") as file:
            yield from walk(json.load(file), "")


def event_texts(root="."):
    """(caminho, onde, chave) de tudo o que as frases podem dizer, com o que entra numa lacuna sem ninguém («uma criança»)."""
    for trail, template in templates(root):
        for _, text, _ in opened(template):
            yield PATH, trail, text
        for instead in re.findall(r"~([^}]*)\}", template):
            yield PATH, trail, instead
