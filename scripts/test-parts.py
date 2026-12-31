#!/usr/bin/env python3
"""Divide uma suíte em partes equilibradas pela duração e prova que a divisão não perdeu teste (#1329). Só biblioteca padrão.

plan  <lista> <pesos> <k/N>             itens da parte k, um por linha (item = classe do .NET ou arquivo de teste do cliente)
filter <classes>                        filtro do `dotnet test` que roda exatamente essas classes
ran   <lista> <trx ou pasta>            a corrida executou exatamente os métodos da lista
union <N> <pasta>                       as N pastas `*-<k>` somam a lista inteira (all-tests.txt, igual em todas), sem buraco nem repetição
client <tests/> <N> <pasta>             o mesmo para o cliente: `func test_*` dos fontes contra as linhas ok/FAIL dos logs
weigh <saida.tsv> <trx, log ou pasta>…  regrava os pesos (segundos por item) a partir de corridas medidas
weigh-slow <saida.tsv> <trx ou pasta>…  só os métodos de 0,5 s ou mais, um por um (a seleção local, test-affected.py)

A lista do .NET vem de `test.sh --list` (métodos com o nome inteiro). A parte é função só da lista e dos pesos: todo runner chega à
mesma divisão. Item sem peso entra com a mediana dos pesos: teste novo nunca some, no máximo desequilibra até a próxima medida.
"""
import re
import statistics
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from datetime import datetime
from pathlib import Path

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
CLIENT_LINE = re.compile(r"^(?:(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,6})?)\S*\s+)?\s*(ok|FAIL)\s+(test_\w+)::(test_\w+)")


def fail(message):
    print(f"test-parts: {message}", file=sys.stderr)
    raise SystemExit(1)


def lines(path):
    return [line.strip() for line in Path(path).read_text(encoding="utf-8-sig").splitlines() if line.strip()]


def class_of(method):
    return method.rsplit(".", 1)[0]


def split(items, weights, count):
    """LPT: do mais pesado ao mais leve, sempre na parte mais vazia; empate pelo nome."""
    default = statistics.median(weights.values()) if weights else 1.0
    parts, load = [[] for _ in range(count)], [0.0] * count
    for item in sorted(set(items), key=lambda i: (-weights.get(i, default), i)):
        k = min(range(count), key=lambda p: (load[p], len(parts[p]), p))
        parts[k].append(item)
        load[k] += weights.get(item, default)
    return parts, load


def read_weights(path):
    if not Path(path).exists():
        print(f"test-parts: aviso: sem pesos em {path}; todos os itens pesam igual", file=sys.stderr)
        return {}
    pairs = (line.split("\t") for line in lines(path) if not line.startswith("#"))
    return {name: float(seconds) for seconds, name in pairs}


def parse_part(text):
    match = re.fullmatch(r"(\d+)/(\d+)", text)
    if not match or not 1 <= int(match[1]) <= int(match[2]):
        fail(f"parte inválida: {text} (use k/N, com k de 1 a N)")
    return int(match[1]), int(match[2])


def files(paths, suffix):
    found = []
    for path in map(Path, paths):
        found += sorted(path.rglob(f"*{suffix}")) if path.is_dir() else [path]
    return found


def read_trx(paths):
    """[(classe, método com o nome inteiro, segundos, resultado)] de cada caso."""
    cases = []
    for path in files(paths, ".trx"):
        root = ET.parse(path).getroot()
        names = {}
        for test in root.iter(NS + "UnitTest"):
            method = test.find(NS + "TestMethod")
            names[test.get("id")] = (method.get("className"), method.get("name").split("(")[0])
        for result in root.iter(NS + "UnitTestResult"):
            cls, method = names[result.get("testId")]
            hours, minutes, seconds = (result.get("duration") or "0:0:0").split(":")
            cases.append((cls, f"{cls}.{method}", int(hours) * 3600 + int(minutes) * 60 + float(seconds), result.get("outcome")))
    return cases


def compare(expected, ran, where):
    missing, extra = sorted(set(expected) - set(ran)), sorted(set(ran) - set(expected))
    if missing or extra:
        show = lambda title, names: f"{len(names)} {title}: {', '.join(names[:10])}{' …' if len(names) > 10 else ''}"
        fail(f"{where}: " + "; ".join(show(t, n) for t, n in (("sem rodar", missing), ("fora da lista", extra)) if n))


def cmd_plan(listing, weights, part):
    k, count = parse_part(part)
    items = lines(listing)
    if not items:
        fail("a lista de testes está vazia")
    parts, load = split(items, read_weights(weights), count)
    if not parts[k - 1]:
        fail(f"a parte {part} ficou vazia: há menos itens que partes")
    print("\n".join(sorted(parts[k - 1])))
    print(f"test-parts: parte {part}: {len(parts[k - 1])} de {len(set(items))} itens, {load[k - 1]:.0f} s de {sum(load):.0f} s", file=sys.stderr)


def cmd_filter(classes):
    print("|".join(f"FullyQualifiedName~{name}." for name in lines(classes)))


def cmd_ran(listing, *trx):
    cases = read_trx(trx)
    expected = lines(listing)
    if not expected or not cases:
        fail("nenhum teste rodou (filtro que não acha teste sai 0 no `dotnet test`)")
    compare(expected, [method for _, method, _, _ in cases], "corrida")
    print(f"test-parts: rodou a lista inteira ({len(set(expected))} métodos, {len(cases)} casos)")


def part_dirs(folder, count):
    found = sorted(path for path in Path(folder).iterdir() if path.is_dir())
    numbers = sorted(path.name.rsplit("-", 1)[-1] for path in found)
    if numbers != sorted(str(k) for k in range(1, int(count) + 1)):
        fail(f"esperava as partes 1 a {count}, vieram: {', '.join(p.name for p in found) or 'nenhuma'}")
    return found


def check_union(expected, by_part):
    seen = Counter()
    for name, methods in by_part:
        if not methods:
            fail(f"{name}: nenhum teste rodou")
        seen.update(set(methods))
    twice = sorted(name for name, times in seen.items() if times > 1)
    if twice:
        fail(f"{len(twice)} em mais de uma parte: {', '.join(twice[:10])}")
    compare(expected, seen, "união das partes")
    print(f"test-parts: a união das {len(by_part)} partes é a lista inteira: {len(seen)} testes, sem buraco nem repetição")


def cmd_union(count, folder):
    by_part, bad, expected = [], [], None
    for path in part_dirs(folder, count):
        listed = set(lines(path / "all-tests.txt"))
        if expected is not None and listed != expected:
            fail(f"{path.name}: a lista de testes dela não é a das outras partes")
        expected = listed
        cases = read_trx([path])
        by_part.append((path.name, [method for _, method, _, _ in cases]))
        bad += [method for _, method, _, outcome in cases if outcome not in ("Passed", "NotExecuted")]
    check_union(expected, by_part)
    if bad:
        fail(f"{len(bad)} casos reprovados: {', '.join(sorted(set(bad))[:10])}")


def client_cases(paths):
    """[(arquivo, teste, segundos desde a linha anterior ou 0, resultado)]; o tempo só existe em log com data em cada linha."""
    cases = []
    for path in files(paths, ".log"):
        before = None
        for line in path.read_text(encoding="utf-8", errors="replace").splitlines():
            match = CLIENT_LINE.match(line)
            if match:
                now = datetime.fromisoformat(match[1]) if match[1] else None
                cases.append((match[3], f"{match[3]}::{match[4]}", (now - before).total_seconds() if now and before else 0.0, match[2]))
                before = now
    return cases


def cmd_client(folder, count, logs):
    expected = [f"{path.stem}::{name}" for path in sorted(Path(folder).glob("test_*.gd")) if path.name != "test_base.gd"
                for name in re.findall(r"^func (test_\w+)", path.read_text(encoding="utf-8"), re.M)]
    by_part, bad = [], []
    for path in part_dirs(logs, count):
        cases = client_cases([path])
        by_part.append((path.name, [test for _, test, _, _ in cases]))
        bad += [test for _, test, _, outcome in cases if outcome != "ok"]
    check_union(expected, by_part)
    if bad:
        fail(f"{len(bad)} reprovados: {', '.join(bad[:10])}")


def clock_shares(path, by_method=False):
    """[(classe ou método, segundos)]: cada instante da corrida se divide entre os testes que rodavam nele. Quem roda sozinho com as próprias
    threads paga o runner inteiro; a soma das fatias é o relógio, então a soma dos pesos de uma parte prevê o tempo dela."""
    root = ET.parse(path).getroot()
    names = {}
    for test in root.iter(NS + "UnitTest"):
        method = test.find(NS + "TestMethod")
        names[test.get("id")] = method.get("className") + ("." + method.get("name").split("(")[0] if by_method else "")
    moment = lambda text: datetime.fromisoformat(re.sub(r"(\.\d{6})\d*", r"\1", text)).timestamp()
    events = []
    for i, result in enumerate(root.iter(NS + "UnitTestResult")):
        start, end = moment(result.get("startTime")), moment(result.get("endTime"))
        if end > start:
            events += [(start, 1, i, names[result.get("testId")]), (end, 0, i, "")]
    active, share, before = {}, Counter(), None
    for now, begins, i, cls in sorted(events):
        for name in active.values():
            share[name] += (now - before) / len(active)
        before = now
        if begins:
            active[i] = cls
        else:
            active.pop(i)
    return share


def cmd_weigh(out, *sources):
    total = Counter()
    for path in [p for p in files(sources, ".trx") if p.suffix == ".trx"]:
        total.update({name: 0.0 for name in {cls for cls, _, _, _ in read_trx([path])}})
        total.update(clock_shares(path))
    for name, _, seconds, _ in client_cases([p for p in files(sources, ".log") if p.suffix == ".log"]):
        total[name] += seconds
    write_weights(out, total)


def cmd_weigh_slow(out, *sources):
    total = Counter()
    for path in files(sources, ".trx"):
        total.update(clock_shares(path, by_method=True))
    write_weights(out, {name: seconds for name, seconds in total.items() if seconds >= 0.5})


def write_weights(out, total):
    if not total:
        fail("nenhuma duração nas fontes")
    rows = sorted(total.items(), key=lambda row: (-round(row[1], 2), row[0]))
    with open(out, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("# segundos<TAB>item. Gerado por scripts/test-parts.py weigh; não edite na mão.\n")
        fh.writelines(f"{max(seconds, 0.01):.2f}\t{name}\n" for name, seconds in rows)
    print(f"test-parts: {len(rows)} pesos em {out}")


COMMANDS = {"plan": (cmd_plan, 3), "filter": (cmd_filter, 1), "ran": (cmd_ran, 2), "union": (cmd_union, 2), "client": (cmd_client, 3), "weigh": (cmd_weigh, 2), "weigh-slow": (cmd_weigh_slow, 2)}

if __name__ == "__main__":
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", newline="\n")
    name, args = (sys.argv[1] if len(sys.argv) > 1 else ""), sys.argv[2:]
    if name not in COMMANDS or len(args) < COMMANDS[name][1]:
        print(__doc__, file=sys.stderr)
        raise SystemExit(2)
    COMMANDS[name][0](*args)
