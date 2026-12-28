#!/usr/bin/env python3
"""Escolhe os testes que uma mudança alcança, dentro de um orçamento de tempo (#1329). Só biblioteca padrão; quem roda é test-affected.sh.

test-affected.py <commit base> <segundos> <pasta de saída> [<raiz do repositório>]
  grava na saída: unit.filter (filtro do `dotnet test`), client.files (arquivos de teste do cliente) e left.txt (o que ficou de fora)

A nota de um teste soma, para cada tipo declarado nos arquivos mudados, cada membro citado nas linhas mudadas e cada chave de dado mudada
que o fonte dele cita, 1/raiz(quantos testes citam o mesmo nome): nome raro diz muito, nome que todos usam diz pouco. Mesma área soma mais
um pouco. Entra primeiro o arquivo de teste mudado, depois as sentinelas (tests/weights/sentinels.txt) e então a maior nota por segundo.
O tempo de cada um vem de tests/weights/ (unit.tsv por classe, unit-slow.tsv por método de 0,5 s ou mais); sem peso, a mediana.
"""
import re
import statistics
import subprocess
import sys
from collections import Counter
from pathlib import Path

UNIT, CLIENT = "tests/LivingWorld.Tests.Unit/", "client/godot/"
TYPE = re.compile(r"\b(?:class|record struct|record|struct|enum|interface)\s+([A-Z]\w+)")
MEMBER = re.compile(r"\b([A-Z]\w+)\s*(?:\(|\{|=>|=|;)")
WORD = re.compile(r"[A-Za-z_]\w+")
# Mudou algo daqui: qualquer teste pode quebrar, e nenhuma escolha por referência vê isso.
CENTRAL = re.compile(r"(^|/)(Directory\.Build\.props|NuGet\.config|BannedSymbols\.txt|[^/]+\.csproj|[^/]+\.sln)$|^tests/LivingWorld\.Tests\.Shared/|^client/godot/(project\.godot|tests/(?!test_)[^/]+\.gd|tests/test_base\.gd)$")
CENTRAL_USERS = 80  # tipo citado por mais arquivos de teste que isto é central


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
    """{item: segundos}, {item: arquivo}; item é um método lento ou `Classe.`, que são os métodos rápidos dela."""
    by_class, slow = weights(root / "tests/weights/unit.tsv"), weights(root / "tests/weights/unit-slow.tsv")
    default = statistics.median(by_class.values()) if by_class else 1.0
    items, where, inside = {}, {}, Counter()
    classes = {}
    for path, text in sources.items():
        space = re.search(r"^namespace ([\w.]+)", text, re.M)
        if space and re.search(r"\[(Fact|Theory)\b", text):
            for name in re.findall(r"^\s*public (?:sealed |partial )*class (\w+)", text, re.M):
                classes[f"{space[1]}.{name}"] = path
    for method, seconds in slow.items():
        cls, name = method.rsplit(".", 1)
        if cls in classes and re.search(rf"\b{name}\s*\(", sources[classes[cls]]):
            items[method], where[method] = seconds, classes[cls]
            inside[cls] += seconds
    for cls, path in classes.items():
        items[cls + "."], where[cls + "."] = max(by_class.get(cls, default) - inside[cls], 0.01), path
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
    warn = [f"{name}: arquivo central, qualquer teste pode quebrar" for name in sorted(changed) if CENTRAL.search(name)]
    left = []

    both = any(n.startswith(("src/", "scenarios/", UNIT)) for n in changed) and any(n.startswith(CLIENT) and not n.endswith(".md") for n in changed)

    # .NET
    unit, unit_spent = [], 0.0
    sources = {p.relative_to(root).as_posix(): read(p) for p in (root / UNIT).rglob("*.cs") if not {"obj", "bin"} & set(p.parts)}
    items, where = unit_items(root, sources)
    engine = [name for name in changed if name.startswith(("src/", "scenarios/")) or CENTRAL.search(name) and not name.startswith("client/")]
    tests = {name for name in changed if name in sources}
    if engine or tests:
        words = {path: set(WORD.findall(text)) for path, text in sources.items()}
        code = {name: read(root / name) for name in engine if name.endswith(".cs") and (root / name).exists()}
        types = {name: set(TYPE.findall(text)) for name, text in code.items()}
        declared = {member for p in (root / "src").rglob("*.cs") if not {"obj", "bin"} & set(p.parts) for member in MEMBER.findall(read(p))}
        members = {word for name, body in edited.items() if name.endswith(".cs") for word in re.findall(r"\b[A-Z]\w+", " ".join(body))} & declared
        keys = {key for name, body in edited.items() if name.startswith("scenarios/") for key in re.findall(r'"([A-Za-z]\w+)"\s*:', " ".join(body))}
        keys |= {re.sub(r"\W", "_", Path(name).stem) for name in engine if name.startswith("scenarios/")}
        by_type, used = rarity(set().union(*types.values()) if types else set(), words)
        by_member, _ = rarity(members, words)
        by_key, _ = rarity(keys, words)
        areas = {area(name) for name in engine if name.startswith("src/")} - {""}
        note = {path: by_type[path] + by_member[path] + by_key[path] + (0.15 if area(path) in areas else 0) for path in words}
        for name, found in sorted(types.items()):
            top = max(found, key=lambda t: used[t], default=None)
            if top and used[top] > CENTRAL_USERS:
                warn.append(f"{name}: {used[top]} arquivos de teste usam {top}; a seleção vê só parte deles")
            elif found and not any(used[t] for t in found):
                warn.append(f"{name}: nenhum teste do Unit cita os tipos dele")
        guard = {line.strip() for line in read(root / "tests/weights/sentinels.txt").splitlines() if line.strip() and line[0] != "#"} if engine else set()
        first = {item: 0 if where[item] in tests else 1 for item in items if where[item] in tests or item in guard}
        unit, unit_left, unit_spent = fill(items, first, {item: note[path] for item, path in where.items()}, budget * (0.6 if both else 1))
        left += [f"{items[item]:.1f} s\t{item.rstrip('.')}{' (testes rápidos)' if item.endswith('.') else ''}" for item in unit_left]
    (out / "unit.filter").write_bytes((unit_filter(unit, items)).encode())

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
    for line in warn[:10]:
        print(f"test-affected: atenção: {line}")
    if len(warn) > 10:
        print(f"test-affected: atenção: e mais {len(warn) - 10} arquivos assim")


if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", newline="\n")
    if len(sys.argv) not in (4, 5):
        print(__doc__, file=sys.stderr)
        raise SystemExit(2)
    main(*sys.argv[1:])
