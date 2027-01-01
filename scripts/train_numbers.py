# -*- coding: utf-8 -*-
"""#1329: o que o trem de merge sabe dos números gravados do mundo. Usado por merge_train.py.

NUMBERS diz, por arquivo, só os campos que `refresh-world-hashes.sh` regrava. Conflito num desses campos não precisa de escolha (a
regravação do conjunto passa por cima); em qualquer outro campo do mesmo arquivo é conflito de gente. O que não está aqui
(`world-without-gossip`, o bloco `Reference`, tetos e catracas) o trem não regrava, e reprova se a regravação mexer nele.
"""
import json
import re

HASH = r"\[\]/[^/]+/CanonicalHash"
NUMBERS = {
    "tests/golden/world-hashes.json": HASH,
    "tests/golden/rule-off-hashes.json": HASH,  # só com `--rule-off`
    "tests/baselines/civilization-diversity.json": r"Gate/(Index|ByMetric/[^/]+)",
    "tests/baselines/action-switches.json": r"\d+",
    "tests/baselines/history-people.json": r"\d+/[^/]+/[^/]+",
    "tests/baselines/conversation-ties.json": r"\d+/[^/]+",
    "tests/baselines/episodic-memory.json": r"\d+/[^/]+",
    "tests/baselines/scale-sensor.json": r"\d+/BytesPerAliveNpcPerYear",
    "tests/LivingWorld.Tests.Unit/Performance/OptimizationEquivalenceTests.cs": None,  # os dois pins de 90 dias, por PIN
}
RULE_OFF = "tests/golden/rule-off-hashes.json"
PIN = re.compile(r'\[InlineData\(([12])UL, "([a-f0-9]{64})", "([a-f0-9]{64})"\)\]')
MISSING = object()


class Conflict(Exception):
    """Dois lados mudaram, de formas diferentes, algo que a regravação não refaz."""


def _load(text):
    """O JSON como dicionários aninhados; lista de registros com hash vira dicionário pela identidade do registro."""
    data = json.loads(text)
    if isinstance(data, list) and all(isinstance(e, dict) for e in data):
        rows = {}
        for entry in data:
            key = " ".join(str(v).replace("/", "_") for k, v in entry.items() if k != "CanonicalHash")
            if key in rows:
                raise Conflict("registro repetido: " + key)
            rows[key] = entry
        return {"[]": rows}
    return data if isinstance(data, dict) else {"": data}


def _dump(tree):
    data = list(tree["[]"].values()) if list(tree) == ["[]"] else tree
    return json.dumps(data, indent=2) + "\n"


def _merge(base, ours, theirs, path, pattern):
    if ours is not MISSING and theirs is not MISSING and re.fullmatch(pattern, path):
        return ours
    if ours == theirs or theirs == base:
        return ours
    if ours == base:
        return theirs
    if isinstance(ours, dict) and isinstance(theirs, dict):
        old, out = base if isinstance(base, dict) else {}, {}
        for key in list(ours) + [k for k in theirs if k not in ours]:
            got = _merge(old.get(key, MISSING), ours.get(key, MISSING), theirs.get(key, MISSING), (path + "/" + key).lstrip("/"), pattern)
            if got is not MISSING:
                out[key] = got
        return out
    raise Conflict(path)


def merge(path, base, ours, theirs, merge_text):
    """O arquivo juntado, com os campos regraváveis no valor de `ours` (provisório), ou Conflict. `merge_text(a, b, c)` junta texto."""
    if path.endswith(".json"):
        try:
            trees = [_load(t) for t in (base, ours, theirs)]
        except ValueError:
            raise Conflict("JSON inválido")
        return _dump(_merge(*trees, "", NUMBERS[path]))
    pins = {m.group(1): m.group(0) for m in PIN.finditer(ours)}
    masked = [PIN.sub(lambda m: "[PIN %s]" % m.group(1), t) for t in (base, ours, theirs)]
    merged = merge_text(*masked)
    if merged is None:
        raise Conflict("fora dos dois pins")
    return re.sub(r"\[PIN ([12])\]", lambda m: pins.get(m.group(1), m.group(0)), merged)


def leaves(path, text):
    """{campo: valor} de um arquivo de números (vazio se não existe). Do .cs, só os pins."""
    if text is None:
        return {}
    if not path.endswith(".json"):
        return {"pin %s/%s" % (m.group(1), k): m.group(i) for m in PIN.finditer(text) for i, k in ((2, "canônico"), (3, "volátil"))}
    out = {}

    def walk(node, where):
        if isinstance(node, dict):
            for k, v in node.items():
                walk(v, (where + "/" + str(k)).lstrip("/"))
        elif isinstance(node, list):
            for i, v in enumerate(node):
                walk(v, "%s/%d" % (where, i))
        else:
            out[where] = node
    try:
        walk(_load(text), "")
    except (ValueError, Conflict):
        return {"": "JSON inválido"}
    return out


def regenerable(path, field):
    if path not in NUMBERS:
        return False
    return field.startswith("pin ") if NUMBERS[path] is None else re.fullmatch(NUMBERS[path], field) is not None


def diff(path, before, after):
    """[(campo, antes, depois)] do que mudou entre dois textos do mesmo arquivo."""
    a, b = leaves(path, before), leaves(path, after)
    return [(k, a.get(k), b.get(k)) for k in list(a) + [k for k in b if k not in a] if a.get(k) != b.get(k)]


def outside(path, before, after):
    """O que a regravação mudou e não podia: arquivo ou campo fora da tabela, JSON ilegível, ou texto do .cs além dos pins."""
    if path not in NUMBERS:
        return ["o arquivo"]
    if path.endswith(".json"):
        try:
            _load(before or ""), _load(after or "")
        except (ValueError, Conflict):
            return ["JSON ilegível"]
        return [k for k, old, new in diff(path, before, after) if not regenerable(path, k) or old is None or new is None]
    if before is None or after is None or PIN.sub(r"\1", before) != PIN.sub(r"\1", after):
        return ["o arquivo"]
    return []
