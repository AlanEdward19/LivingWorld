#!/usr/bin/env python3
"""Solidão por pessoa, dois braços pareados por semente (#489, AD-358).

Lê as linhas `solidao <rótulo> grupo=so|acomp chave=valor...` que `demography-report` (vila de código) e
`MenuWorldsYearsReport` com `LW_MENU_LONELY=1` (mundos do menu) escrevem. Por grupo (quem mora só, quem mora acompanhado)
e medida: a média entre sementes (ponderada pelas pessoas do grupo em cada semente) de A e de B, em quantas sementes B > A e
B < A, e o intervalo de 90% da diferença B - A por bootstrap das sementes (o par inteiro).
Uso: python3 scripts/paired-loneliness.py A.txt[,A2.txt] B.txt[,B2.txt] [--boot 5000]
"""
import random
import sys

KEYS = ["media_med", "media_p90", "frac02_med", "frac02_p90", "pessoas02", "pessoas_dia05", "dias02", "dias05", "falta_convivio_med"]


def read(paths):
    rows = {}
    for path in paths.split(","):
        with open(path, encoding="utf-8", errors="replace") as fh:
            for line in fh:
                if not line.startswith("solidao "):
                    continue
                toks = line.split()[1:]
                label = " ".join(t for t in toks if t.split("=", 1)[0] in ("periodo", "seed"))
                kv = dict(t.split("=", 1) for t in toks if "=" in t)
                rows[(kv["grupo"], label)] = {k: float(v) for k, v in kv.items() if k not in ("grupo", "periodo", "seed")}
    return rows


def weighted(rows, pairs, key, side):
    w = sum(rows[side][p]["pessoas"] for p in pairs)
    if w == 0:
        return 0.0
    return sum(rows[side][p][key] * rows[side][p]["pessoas"] for p in pairs) / w


def main(argv):
    boot = int(argv[argv.index("--boot") + 1]) if "--boot" in argv else 5000
    args = [a for a in argv if not a.startswith("--") and not a.isdigit()]
    rows = {"A": read(args[0]), "B": read(args[1])}
    rnd = random.Random(489)
    for group in ("so", "acomp"):
        pairs = sorted(p for p in rows["A"] if p[0] == group and p in rows["B"])
        if not pairs:
            continue
        people = (sum(rows["A"][p]["pessoas"] for p in pairs), sum(rows["B"][p]["pessoas"] for p in pairs))
        days = (sum(rows["A"][p]["pessoa_dias"] for p in pairs), sum(rows["B"][p]["pessoa_dias"] for p in pairs))
        print(f"grupo={group} sementes={len(pairs)} pessoas {people[0]:.0f} -> {people[1]:.0f} pessoa_dias {days[0]:.0f} -> {days[1]:.0f}")
        for key in KEYS:
            a, b = weighted(rows, pairs, key, "A"), weighted(rows, pairs, key, "B")
            up = sum(rows["B"][p][key] > rows["A"][p][key] for p in pairs)
            down = sum(rows["B"][p][key] < rows["A"][p][key] for p in pairs)
            diffs = []
            for _ in range(boot):
                s = [rnd.choice(pairs) for _ in pairs]
                diffs.append(weighted(rows, s, key, "B") - weighted(rows, s, key, "A"))
            diffs.sort()
            lo, hi = diffs[int(0.05 * boot)], diffs[int(0.95 * boot) - 1]
            print(f"  {key:20s} {a:9.4f} -> {b:9.4f}  maior {up:2d} menor {down:2d}  dif90% [{lo:+.4f}, {hi:+.4f}]")


if __name__ == "__main__":
    main(sys.argv[1:])
