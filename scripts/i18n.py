#!/usr/bin/env python3
"""#1373: confere e completa a tradução do jogo. O texto em português do código é a chave; a tradução mora em client/godot/lang/<idioma>/*.json
e, a dos pacotes, no `texts` do próprio pack.json. Uso (da raiz do repositório), detalhes em client/godot/docs/idiomas.md:

  python3 scripts/i18n.py                 confere os catálogos e lista o texto novo sem tradução (sai 1 só se um catálogo está errado)
  python3 scripts/i18n.py --strict        idem, e sai 1 também se falta tradução
  python3 scripts/i18n.py --new novos.json    grava o que falta, por catálogo, para preencher (vazio = ainda falta; null = não é texto)
  python3 scripts/i18n.py --add novos.json    põe no catálogo o que foi preenchido e em scripts/i18n/ignore.json o que é null
"""
import argparse
import glob
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import i18n_events as events  # noqa: E402
import i18n_texts as texts  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANGUAGES = ("en_US",)
CATALOGS = ("words", "client", "engine", "worlds", "fixes")
IGNORE = os.path.join(ROOT, "scripts/i18n/ignore.json")
HOLE = re.compile(r"%[sd]")
SLOT = re.compile(r"%[sd%]|\{(\d)(?:\|[^|{}]*\|[^{}]*)?\}")


def read(path, empty):
    if not os.path.exists(path):
        return empty
    with open(path, encoding="utf-8") as file:
        return json.load(file)


def write(path, data):
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        json.dump(data, file, ensure_ascii=False, indent=0)
        file.write("\n")


def catalog_path(language, name):
    return os.path.join(ROOT, "client/godot/lang", language, name + ".json")


def packs():
    """{caminho: (chaves, {idioma: {pt: tradução}})} dos pacotes que vêm no jogo."""
    found = {}
    for path in sorted(glob.glob(os.path.join(ROOT, "scenarios/packs/*/pack.json"))):
        said = read(path, {}).get("texts", {})
        found[os.path.relpath(path, ROOT).replace(os.sep, "/")] = {language: dict(pairs) for language, pairs in said.items()}
    return found


def wrong(key, said):
    """O que há de errado nesta tradução, ou nada."""
    if not isinstance(said, str) or not said.strip():
        return "vazia"
    holes = len(HOLE.findall(key.replace("%%", "")))
    if key[:1] == "…" or "{9}" in said: # prazo dentro de outra frase; resto que o código cola no fim
        return "" if said.count("%d") == holes else "buraco diferente"
    in_order, named = 0, []
    for slot in SLOT.finditer(said):
        if slot.group(1):
            named.append(int(slot.group(1)))
        elif slot.group(0) != "%%":
            in_order += 1
    if named and in_order:
        return "mistura %s com {1}"
    if named and not all(1 <= index <= holes for index in named):
        return f"usa o buraco {{{max(named)}}} e a chave tem {holes}"
    if not named and in_order != holes:
        return f"tem {in_order} buracos e a chave tem {holes}"
    if re.search(r"[{}]", SLOT.sub("", said)) and not re.search(r"[{}]", key):
        return "chave { } solta"
    if key[:1].isspace() != said[:1].isspace() or key[-1:].isspace() != said[-1:].isspace():
        return "espaço da ponta diferente"
    return ""


def wanted():
    """(catálogo, chave, onde) de todo texto de tela do código e dos dados."""
    for path, line, text, _, _ in texts.client_texts(ROOT):
        yield from (("client", key, f"{os.path.relpath(path, ROOT)}:{line}") for key in texts.keys(text) if texts.looks_text(key))
    for path, line, text, before, _ in texts.server_texts(ROOT):
        if texts.visible_server(path, text, before):
            yield from (("engine", key, f"{os.path.relpath(path, ROOT)}:{line}") for key in texts.keys(text) if texts.looks_text(key))
    yield from (("engine", text, f"{path} {trail}") for path, trail, text in events.event_texts(ROOT))
    for path, trail, text in texts.data_texts(ROOT):
        where = os.path.relpath(path, ROOT).replace(os.sep, "/")
        if texts.visible_data(trail, text):
            yield from ((where if "/packs/" in where else "worlds", key, f"{where} {trail}") for key in texts.keys(text))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--strict", action="store_true")
    parser.add_argument("--new", metavar="ARQUIVO")
    parser.add_argument("--add", metavar="ARQUIVO")
    options = parser.parse_args()
    if options.add:
        add(read(options.add, {}))
    bad, missing = [], {}
    ignored = set(read(IGNORE, []))
    asked = list(dict.fromkeys(wanted()))
    of_packs = packs()
    for language in LANGUAGES:
        known = {}
        for name in CATALOGS:
            for key, said in read(catalog_path(language, name), {}).items():
                reason = wrong(key, said)
                if reason:
                    bad.append(f"{language}/{name}: {key!r}: {reason}")
                known[key] = said
        for path, said in of_packs.items():
            for key, value in said.get(language, {}).items():
                if wrong(key, value):
                    bad.append(f"{path} {language}: {key!r}: {wrong(key, value)}")
        for name, key, where in asked:
            if key not in known and key not in ignored and key not in of_packs.get(name, {}).get(language, {}):
                missing.setdefault(language, {}).setdefault(name, {}).setdefault(key, where)
    for line in bad:
        print("errado:", line)
    count = 0
    for language, by_name in missing.items():
        for name, keys in by_name.items():
            for key, where in keys.items():
                count += 1
                print(f"sem tradução ({language}/{name}) {where}: {key!r}")
    print(f"i18n: {len(bad)} erros, {count} textos sem tradução")
    if options.new:
        write(options.new, {language: {name: dict.fromkeys(keys, "") for name, keys in by_name.items()} for language, by_name in missing.items()})
    return 1 if bad or (options.strict and count) else 0


def add(filled):
    ignored = set(read(IGNORE, []))
    for language, by_name in filled.items():
        for name, pairs in by_name.items():
            ignored |= {key for key, said in pairs.items() if said is None}
            done = {key: said for key, said in pairs.items() if said}
            if name.endswith(".json"):
                add_to_pack(os.path.join(ROOT, name), language, done)
            elif done:
                path = catalog_path(language, name)
                write(path, dict(sorted({**read(path, {}), **done}.items())))
    write(IGNORE, sorted(ignored))


def add_to_pack(path, language, done):
    """Só o bloco `texts`, no fim do arquivo: o resto do pacote fica como o autor o escreveu."""
    with open(path, encoding="utf-8") as file:
        source = file.read()
    said = json.loads(source).get("texts", {})
    said[language] = [list(pair) for pair in {**dict(said.get(language, [])), **done}.items()]
    head = re.split(r',\s*"texts": \{', source)[0].rstrip()
    head = head if '"texts"' in source else head.removesuffix("}").rstrip()
    blocks = ",\n".join(f'    "{name}": [\n' + ",\n".join("      " + json.dumps(pair, ensure_ascii=False) for pair in pairs) + "\n    ]" for name, pairs in said.items())
    made = head + ',\n  "texts": {\n' + blocks + "\n  }\n}\n"
    before = json.loads(source)
    try:
        kept = {**json.loads(made), "texts": None} == {**before, "texts": None}
    except ValueError:
        kept = False
    if not kept:
        sys.exit(f"{path}: `texts` precisa ser o último campo do pacote; nada foi gravado")
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        file.write(made)


if __name__ == "__main__":
    sys.exit(main())
