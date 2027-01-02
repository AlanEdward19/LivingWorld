#!/usr/bin/env python3
"""Roteiro de perfil no mundo descartável do comparador do Godot."""
import json
import os
import sys


def visit_ids(payload: dict) -> list[str]:
    cities = sorted(payload["cities"], key=lambda row: (-row["population"], row["name"]))
    return [str(city["id"]["value"] if isinstance(city["id"], dict) else city["id"]) for city in cities[:3]]


def route(cities: list[str], hero: bool, soak: int) -> str:
    if len(cities) < 3:
        raise SystemExit("o percurso de visita exige três cidades disponíveis")
    first, second, third = cities
    steps = [
        "wait:5", "city", "wait:5", "player:0", "guide:close",
    ]
    if hero:
        steps += ["clickgo:place=Venda de Miudópolis"]
    steps += ["closeall", "cam:third", "novsync", "wait:4", "meter", "camtrail:go,walk,6", "meter:andar", "camtrail:go,run,6", "meter:correr",
    ]
    if hero:
        steps += ["camtrail:go,fast,6", "meter:veloz", "key:Space=0.08", "key:Space=2", "barra:voo",
                  "camtrail:go,walk,6", "meter:voar"]
    steps += [
        "unplayer", f"city:{first}", "wait:5", "meter:preparo",
        "world", "wait:5", "meter:sair",
        f"city:{first}", "wait:5", "meter:entrar",
        f"city:{second}", "wait:5", f"city:{third}", "wait:5", "meter:visitar",
        f"city:{second}", "wait:5", "meter:voltar",
    ]
    if soak > 0:
        steps += [f"wait:{soak}", "meter:memoria"]
    return ";".join(steps + ["perf:6,cidade", "quit"])


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    snapshot = json.loads(sys.stdin.buffer.read().decode("utf-8"))
    print(route(visit_ids(snapshot["payload"]), os.environ.get("LW_CITY_PROFILE") == "hero",
                int(os.environ.get("LW_CITY_SOAK_SECONDS", "0"))))
