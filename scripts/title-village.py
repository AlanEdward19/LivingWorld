#!/usr/bin/env python3
"""#575: refaz `client/godot/Scenes/menu/title_village.json`, a vila que o fundo do título mostra: o retrato de um mundo de verdade.

Uso: python3 scripts/title-village.py [URL da API, padrão http://localhost:5214]   (o mundo aberto na API é o retratado)
Só leitura (GET). Guarda o que o desenho usa: terreno e rio (uma letra por célula, "~" = água), a maior cidade (prédios, função,
ruas e lotes), as medidas do motor e as zonas sem árvore. Nenhuma pessoa entra. As casas saem com luz: a cena é um fim de tarde.
"""
import json
import pathlib
import sys
import urllib.parse
import urllib.request

sys.stdout.reconfigure(encoding="utf-8")
OUT = pathlib.Path(__file__).resolve().parent.parent / "client/godot/Scenes/menu/title_village.json"
BUILDING = ("id", "buildingTypeId", "location", "orientation", "floors", "groundFootprint", "groundWalls", "groundDoors", "lot")
ROAD = ("city", "cell", "surface", "users", "main", "square", "useBand", "planned")


def get(base: str, path: str):
    with urllib.request.urlopen(base + path, timeout=60) as reply:
        return json.loads(reply.read().decode("utf-8"))


def main() -> None:
    base = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:5214"
    world = get(base, "/visual/subscribe?scope=World&mode=Spectator")["payload"]
    marker = max(world["cities"], key=lambda c: c["population"])
    ref = urllib.parse.quote(marker["id"]["value"])
    city = get(base, f"/visual/subscribe?scope=City&refId={ref}&mode=Spectator")["payload"]
    rows = [["1"] * world["width"] for _ in range(world["height"])]
    for entry in world["layers"]["Terrain"]["payload"]:
        rows[entry["key"]["y"]][entry["key"]["x"]] = str(entry["value"]["id"])
    for cell in world["layers"]["Rivers"]["payload"] or []:
        rows[cell["y"]][cell["x"]] = "~"
    living = city["livingState"]
    states = [{"buildingId": s["buildingId"], "buildingTypeId": s["buildingTypeId"], "function": s["function"],
               "residentIds": [0] if s["residentIds"] else [], "workerIds": [0] if s["workerIds"] else [],
               "lit": bool(s["residentIds"])} for s in living["buildingStates"]]
    data = {
        "scale": get(base, "/world/info")["scale"],
        "rows": ["".join(row) for row in rows],
        "clear": get(base, "/world/trees").get("clear", []),
        "city": {
            "id": city["id"], "name": "", "location": city["location"], "bounds": city["bounds"], "indicators": {}, "residents": [],
            "buildings": [{key: b[key] for key in BUILDING if b.get(key) is not None} for b in city["buildings"]],
            "livingState": {"npcs": [], "buildingStates": states,
                            "roads": [{key: r[key] for key in ROAD if key in r} for r in living["roads"]]},
        },
    }
    text = json.dumps(data, ensure_ascii=False, separators=(",", ":"))
    OUT.write_text(text + "\n", encoding="utf-8", newline="\n")
    print(f"{OUT.name}: {len(data['city']['buildings'])} prédios, {world['width']}x{world['height']}, {len(text)} bytes")


if __name__ == "__main__":
    main()
