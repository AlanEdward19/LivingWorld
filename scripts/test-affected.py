#!/usr/bin/env python3
"""Escolhe os testes que uma mudança alcança, dentro de um orçamento de tempo (#1329). Só biblioteca padrão; quem roda é test-affected.sh.

test-affected.py <commit base> <segundos> <pasta de saída> [<raiz do repositório>]
  grava na saída: unit.filter (filtro do `dotnet test`), unit.items (o que ele pede), client.files (arquivos de teste do cliente) e left.txt
  (o que ficou de fora). Todo arquivo mudado que não leva a teste nenhum sai pelo nome num aviso; só texto não.
test-affected.py ran <unit.items> <pasta dos .trx>   diz o que foi pedido e não rodou caso nenhum; sai 1 se faltou algo

A nota de um teste soma, para cada tipo declarado nos arquivos mudados, cada membro citado nas linhas mudadas e cada chave de dado mudada
que o fonte dele cita, 1/raiz(quantos testes citam o mesmo nome): nome raro diz muito, nome que todos usam diz pouco. Mesma área soma mais
um pouco. Entra primeiro o arquivo de teste mudado, depois as sentinelas (tests/weights/sentinels.txt) e então a maior nota por segundo.
O tempo de cada um vem de tests/weights/ (unit.tsv por classe, unit-slow.tsv por método de 0,5 s ou mais); sem peso, a mediana.
"""
import re
import statistics
import subprocess
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

UNIT, CLIENT = "tests/LivingWorld.Tests.Unit/", "client/godot/"
TYPE = re.compile(r"\b(?:class|record struct|record|struct|enum|interface)\s+([A-Z]\w+)")
MEMBER = re.compile(r"\b([A-Z]\w+)\s*(?:\(|\{|=>|=|;)")
WORD = re.compile(r"[A-Za-z_]\w+")
# Mudou algo daqui: qualquer teste pode quebrar, e nenhuma escolha por referência vê isso.
CENTRAL = re.compile(r"(^|/)(Directory\.Build\.props|NuGet\.config|BannedSymbols\.txt|[^/]+\.csproj|[^/]+\.sln)$|^tests/LivingWorld\.Tests\.Shared/|^client/godot/(project\.godot|tests/(?!test_)[^/]+\.gd|tests/test_base\.gd)$")
CENTRAL_USERS = 80  # tipo citado por mais arquivos de teste que isto é central
TEXT = re.compile(r"\.md$|^docs/|^site/|^\.specs/")
IN_WORLDS = re.compile(r"^scenarios/(default\.json|periods/[^/]+\.json)$")  # os que o world-diff.sh roda
SCENARIO = re.compile(r'Trait\("Category", *"Scenario"\)')  # o test.sh sempre os tira
CLASS = re.compile(r"^((?:\[.*\n)*)public (?:sealed |partial )*class (\w+)", re.M)
TEST = re.compile(r"^((?:[ \t]*\[.*\n)*[ \t]*\[(?:Fact|Theory)\b.*\n?(?:[ \t]*\[.*\n)*)", re.M)


def read(path):
    return path.read_text(encoding="utf-8-sig", errors="replace")


def weights(path):
    pairs = [line.split("\t") for line in read(path).splitlines() if line and line[0] != "#"] if path.exists() else []
    return {name: float(seconds) for seconds, name in pairs}


def area(path):
    parts = path.split("/")
    return parts[2] if len(parts) > 3 else ""


def rarity(names, words):
    """nota de cada fonte de teste: soma de 1/raiz(uso) dos nomes que ele cita."""
    used = Counter(word for found in words.values() for word in found & names)
    return {path: sum(used[word] ** -0.5 for word in found & names) for path, found in words.items()}, used


def fill(items, first, score, budget):
    """[(nome, segundos)] escolhidos e deixados: `first` do mais barato ao mais caro, depois a maior nota por segundo."""
    order = sorted((i for i in items if i in first), key=lambda i: (first[i], items[i], i))
    order += sorted((i for i in items if i not in first and score.get(i, 0) > 0), key=lambda i: (-score[i] / (items[i] + 0.05), i))
    chosen, left, spent = [], [], 0.0
    for item in order:
        if spent + items[item] <= budget:
            chosen.append(item)
            spent += items[item]
        else:
            left.append(item)
    return chosen, left, spent


def unit_items(root, sources):
    """{item: segundos}, {item: arquivos}; item é um método lento ou `Classe.`, que são os métodos rápidos dela. Classe `partial` tem vários
    arquivos, e mudar qualquer um deles é mudar a classe. Classe só de testes `Category=Scenario` fica de fora: aqui eles nunca rodam."""
    by_class, slow = weights(root / "tests/weights/unit.tsv"), weights(root / "tests/weights/unit-slow.tsv")
    default = statistics.median(by_class.values()) if by_class else 1.0
    items, where, inside = {}, {}, Counter()
    classes, tests, heavy = {}, Counter(), Counter()
    for path, text in sources.items():
        space = re.search(r"^namespace ([\w.]+)", text, re.M)
        heads = list(CLASS.finditer(text)) if space else []
        for head, after in zip(heads, [*heads[1:], None]):  # o teste é da última classe do arquivo aberta antes dele
            traits, cls = head[1], f"{space[1]}.{head[2]}"
            found = TEST.findall(text, head.end(), after.start() if after else len(text))
            classes.setdefault(cls, set()).add(path)
            tests[cls] += len(found)
            heavy[cls] += len(found) if SCENARIO.search(traits) else sum(bool(SCENARIO.search(t)) for t in found)
    classes = {cls: paths for cls, paths in classes.items() if tests[cls] > heavy[cls]}
    for method, seconds in slow.items():
        cls, name = method.rsplit(".", 1)
        at = {path for path in classes.get(cls, ()) if re.search(rf"\b{name}\s*\(", sources[path])}
        if at:
            items[method], where[method] = seconds, at
            inside[cls] += seconds
    for cls, paths in classes.items():
        items[cls + "."], where[cls + "."] = max(by_class.get(cls, default) - inside[cls], 0.01), paths
    return items, where


def unit_filter(chosen, items):
    slow = [item for item in items if not item.endswith(".")]
    clauses = []
    for item in chosen:
        skip = [m for m in slow if m.startswith(item)] if item.endswith(".") else []
        # O método termina o nome ou abre os argumentos da teoria: `~` pega os dois, e o prefixo comum só roda a mais.
        clauses.append(f"(FullyQualifiedName~{item}{''.join(f'&FullyQualifiedName!~{m}' for m in skip)})" if skip else f"FullyQualifiedName~{item}")
    return "|".join(clauses)


def main(base, budget, out, root="."):
    root, out, budget = Path(root), Path(out), float(budget)
    git = lambda *args: subprocess.run(["git", "-C", str(root), "-c", "core.quotepath=off", *args], capture_output=True, check=True).stdout.decode("utf-8", "replace")
    fresh = git("ls-files", "--others", "--exclude-standard").splitlines()
    changed = set(git("diff", "--name-only", "--no-renames", base).splitlines()) | set(fresh)
    edited, path = {}, ""
    for line in git("diff", "--no-renames", "-U0", base, "--", "src", "scenarios", "client").splitlines():
        if line.startswith(("--- a/", "+++ b/")):
            path = line[6:].rstrip("\t")
        elif line[:1] in ("+", "-") and not line.startswith(("+++ ", "--- ")):
            edited.setdefault(path, []).append(line[1:])
    for name in fresh:
        if name.startswith(("src/", "scenarios/", "client/")) and Path(name).suffix in (".cs", ".json", ".gd"):
            edited[name] = read(root / name).splitlines()
    warn = {}  # motivo: arquivos
    tell = lambda why, name: warn.setdefault(why, []).append(name)
    for name in sorted(changed):
        if CENTRAL.search(name):
            tell("arquivo central, qualquer teste pode quebrar", name)
    left = []

    both = any(n.startswith(("src/", "scenarios/", UNIT)) for n in changed) and any(n.startswith(CLIENT) and not n.endswith(".md") for n in changed)

    # .NET
    unit, unit_spent = [], 0.0
    sources = {p.relative_to(root).as_posix(): read(p) for p in (root / UNIT).rglob("*.cs") if not {"obj", "bin"} & set(p.parts)}
    items, where = unit_items(root, sources)
    engine = [name for name in changed if name.startswith(("src/", "scenarios/")) or CENTRAL.search(name) and not name.startswith("client/")]
    tests = {name for name in changed if name in sources}
    direct = set().union(*where.values()) & tests  # os que têm teste próprio; os outros (apoio) valem pelos tipos que declaram
    # Quem lê o arquivo pelo nome (documento, json, linha de base). Na raiz do repositório o nome só serve para achar a raiz.
    readers = {name: {path for path, text in sources.items() if f'{Path(name).name}"' in text} for name in changed if "/" in name and not name.endswith(".cs")}
    if engine or tests or any(readers.values()):
        words = {path: set(WORD.findall(text)) for path, text in sources.items()}
        code = {name: read(root / name) for name in {*engine, *tests} - direct if name.endswith(".cs") and (root / name).exists()}
        types = {name: set(TYPE.findall(text)) for name, text in code.items()}
        declared = {member for p in (root / "src").rglob("*.cs") if not {"obj", "bin"} & set(p.parts) for member in MEMBER.findall(read(p))}
        members = {word for name, body in edited.items() if name.endswith(".cs") for word in re.findall(r"\b[A-Z]\w+", " ".join(body))} & declared
        by_file = {name: {re.sub(r"\W", "_", Path(name).stem), *re.findall(r'"([A-Za-z]\w+)"\s*:', " ".join(edited.get(name, [])))}
                   for name in engine if name.startswith("scenarios/")}
        keys = set().union(*by_file.values())
        by_type, used = rarity(set().union(*types.values()) if types else set(), words)
        by_member, _ = rarity(members, words)
        by_key, key_used = rarity(keys, words)
        areas = {area(name) for name in engine if name.startswith("src/")} - {""}
        note = {path: by_type[path] + by_member[path] + by_key[path] + (0.15 if area(path) in areas else 0) for path in words}
        for name, users in readers.items():
            for path in users:
                note[path] += 3 * len(users) ** -0.5
        for name, found in sorted(types.items()):
            top = max(found, key=lambda t: used[t], default=None)
            if top and used[top] > CENTRAL_USERS:
                tell(f"{used[top]} arquivos de teste usam {top}; a seleção vê só parte deles", name)
            elif name in tests and not any(found & cited for path, cited in words.items() if path != name):
                tell("nenhum teste do Unit cita os tipos dele", name)
            elif name not in tests and not any(used[t] for t in found):
                tell("nenhum teste do Unit cita os tipos dele", name)
        for name in sorted(engine):
            if name.startswith("src/") and name not in types and not CENTRAL.search(name) and not readers.get(name):
                own = set(re.findall(r"\b[A-Z]\w+", " ".join(edited.get(name, [])))) & declared if name.endswith(".cs") else set()
                if not any(own & cited for cited in words.values()):
                    tell("nenhum teste do Unit o cita", name)
            elif name.startswith("scenarios/") and not IN_WORLDS.search(name):
                known = readers.get(name) or any(key_used[key] for key in by_file[name])
                tell("a comparação de mundos não garante passar por ele (só default.json e periods/)" + ("" if known else ", e nenhum teste do Unit o cita"), name)
        guard = {line.strip() for line in read(root / "tests/weights/sentinels.txt").splitlines() if line.strip() and line[0] != "#"} if engine else set()
        first = {item: 0 if where[item] & tests else 1 for item in items if where[item] & tests or item in guard}
        unit, unit_left, unit_spent = fill(items, first, {item: max(note[path] for path in paths) for item, paths in where.items()}, budget * (0.6 if both else 1))
        left += [f"{items[item]:.1f} s\t{item.rstrip('.')}{' (testes rápidos)' if item.endswith('.') else ''}" for item in unit_left]
    (out / "unit.filter").write_bytes((unit_filter(unit, items)).encode())
    (out / "unit.items").write_bytes("".join(item + "\n" for item in unit).encode())
    for name in sorted(changed):
        if name in tests and SCENARIO.search(sources[name]):
            tell("tem teste Category=Scenario, que aqui nunca roda: `test.sh --scenarios --filter <classe>` ou a CI", name)
        elif name.startswith(UNIT) and name not in sources and not readers.get(name) and not CENTRAL.search(name):
            tell("apagado, ou lido por nenhum teste do Unit", name)
        elif not name.startswith(("src/", "scenarios/", UNIT, CLIENT)) and not CENTRAL.search(name) and not TEXT.search(name):
            tell("fora do que esta seleção testa, " + ("e só alguns testes do Unit o leem" if readers.get(name) else "só o PR o confere"), name)

    # Cliente
    files, client_spent = [], 0.0
    scene = {name for name in changed if name.startswith(CLIENT) and not name.endswith(".md")}
    if scene:
        gd = {p.stem: read(p) for p in (root / CLIENT / "tests").glob("test_*.gd") if p.name != "test_base.gd"}
        cost = weights(root / "tests/weights/client.tsv")
        default = statistics.median(cost.values()) if cost else 1.0
        words = {name: set(WORD.findall(text)) for name, text in gd.items()}
        names = {word for path in scene for word in WORD.findall(" ".join(edited.get(path, []))) if len(word) > 4}
        note, used = rarity(names, words)
        common = {word for word in names if used[word] > len(gd) / 5}  # palavra de meio cliente não aponta teste nenhum
        note, _ = rarity(names - common, words)
        for path in scene:
            users = [name for name, text in gd.items() if path[len(CLIENT):] in text]
            known = re.findall(r"^class_name (\w+)", read(root / path), re.M) if path.endswith(".gd") and (root / path).exists() else []
            if not users and Path(path).stem not in gd and not any(set(known) & cited for cited in words.values()) and not CENTRAL.search(path):
                tell("nenhum teste do cliente o carrega pelo nome", path)
            for name in users:
                note[name] += 3 * len(users) ** -0.5  # o teste carrega o próprio arquivo mudado
        first = {Path(path).stem: 0 for path in scene if path.startswith(CLIENT + "tests/")}
        costs = {name: cost.get(name, default) for name in gd}
        files, files_left, client_spent = fill(costs, first, note, budget * (0.4 if both else 1))
        left += [f"{costs[name]:.1f} s\tcliente {name}" for name in files_left]
    (out / "client.files").write_bytes((",".join(sorted(files))).encode())
    (out / "left.txt").write_bytes(("".join(line + "\n" for line in left)).encode())

    slow = sum(not item.endswith(".") for item in unit)
    print(f"test-affected: {len(changed)} arquivos mudados; Unit: {len(unit) - slow} classes e {slow} testes lentos (~{unit_spent:.0f} s em 4 núcleos); "
          f"cliente: {len(files)} arquivos (~{client_spent:.0f} s); {len(left)} grupos relacionados não cabem no orçamento")
    for why, names in warn.items():
        print(f"test-affected: atenção: {why}: {', '.join(names)}")


def ran(listing, folder):
    """O filtro pediu e nenhum caso rodou: nome trocado, filtro cortado ou teste que o test.sh sempre tira."""
    methods = set()
    for path in Path(folder).rglob("*.trx"):
        for test in ET.parse(path).getroot().iter("{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}TestMethod"):
            methods.add(f"{test.get('className')}.{test.get('name').split('(')[0]}")
    lost = [item for item in read(Path(listing)).split() if not any(method.startswith(item) for method in methods)]
    if lost:
        print(f"test-affected: {len(lost)} escolhidos não rodaram caso nenhum: {', '.join(lost)}")
    return 1 if lost else 0


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", newline="\n")
    if sys.argv[1:2] == ["ran"] and len(sys.argv) == 4:
        raise SystemExit(ran(*sys.argv[2:]))
    if len(sys.argv) not in (4, 5):
        print(__doc__, file=sys.stderr)
        raise SystemExit(2)
    main(*sys.argv[1:])
