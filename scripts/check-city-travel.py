#!/usr/bin/env python3
"""Compara trechos de locomoção e de troca de escopo da mesma cena."""
import os
import re
import statistics
import sys
from pathlib import Path

FRAME = re.compile(r"^meter\[([^]]+)\]: .*pior_a_vista=([\d.]+)ms .*p50=([\d.]+)ms p99=([\d.]+)ms >33ms=(\d+) heap_mib=([\d.]+)", re.M)


def load(path: Path) -> dict:
    text = path.read_text(encoding="utf-8", errors="replace")
    result = {label: tuple(map(float, values)) for label, *values in FRAME.findall(text)}
    height = re.search(r"^barra voo: .* ar=([\d.]+)", text, re.M)
    if "voar" in result and (height is None or float(height[1]) <= 1.0):
        del result["voar"]
    return result


def compare(folder: Path, mode: str) -> bool:
    labels = ["andar", "correr", "sair", "entrar", "visitar", "voltar"]
    if mode == "hero":
        labels[2:2] = ["veloz", "voar"]
    pairs = [(load(base), load(cur)) for base in sorted(folder.glob("city-base-*.log"))
             if (cur := folder / base.name.replace("city-base-", "city-cur-", 1)).exists()]
    failed = False
    for label in labels:
        rows = [(a[label], b[label]) for a, b in pairs if label in a and label in b]
        if len(rows) < min(3, len(pairs)) or not rows:
            print(f"{label} sem amostras pareadas suficientes")
            failed = True
            continue
        first, second = zip(*rows)
        before = tuple(map(statistics.median, zip(*first)))
        after = tuple(map(statistics.median, zip(*second)))
        print(f"{label} ({len(rows)} pares), medianas p50 {before[1]:.2f} → {after[1]:.2f} ms, "
              f"p99 {before[2]:.2f} → {after[2]:.2f} ms, pior {before[0]:.1f} → {after[0]:.1f} ms, "
              f"quadros >33 ms {before[3]:g} → {after[3]:g}, heap {before[4]:.1f} → {after[4]:.1f} MiB")
        slow = sum(b[2] > max(33, a[2] * 1.05) for a, b in rows)
        if slow * 2 > len(rows):
            print(f"{label} p99 piorou mais de 5% e ultrapassou 33 ms na maioria dos pares")
            failed = True
        if os.environ.get("LW_CITY_STRICT") == "1" and any(b[0] > 33 for _, b in rows):
            print(f"{label} houve quadro acima de 33 ms")
            failed = True
    return not failed


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    raise SystemExit(0 if compare(Path(sys.argv[1]), sys.argv[2]) else 1)
