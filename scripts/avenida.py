#!/usr/bin/env python3
"""#214: alarga ruas de uma cidade desenhada até a medida de avenida (12 m de pista e 3 m de calçada de cada lado), abrindo o mapa no lugar delas.
Uso: python3 scripts/avenida.py <cenário.json> <cidade> <oeste> --verticais 1756,1810 --horizontais 42,78,114
Tudo o que fica a leste de <oeste> e depois da rua anda junto (prédio, casa, emprego, rua, rio, chão); a oeste nada sai do lugar, e o mapa só ganha chão embaixo."""
import json, re, sys

LANE, AVENUE, WALK = 4, 8, 2  # células: a rua de hoje, a avenida e a calçada a mais de cada lado (há prédio rente ao meio-fio)
MORE = AVENUE - LANE + 2 * WALK
SIDE = 17  # na estrada que chega, a faixa de prédios de cada lado que anda junto com ela


def expand(row): return "".join(c * int(n or 1) for n, c in re.findall(r"(\d*)(\D)", row))
def shrink(row): return "".join((str(len(m.group(0))) if len(m.group(0)) > 1 else "") + m.group(1) for m in re.finditer(r"(\D)\1*", row))


def stretch(v, streets):
    """A coordenada nova de uma célula: a rua alargada começa uma célula de calçada depois."""
    out = v
    for s in streets:
        if v >= s + LANE: out += MORE
        elif v >= s: out += WALK + (v - s) * (AVENUE - 1) / (LANE - 1)
        else: break
        if s <= v < s + LANE: out = out - (v - s)
    return out


def line(length, streets):
    """De que célula velha vem cada célula nova."""
    out = []
    for v in range(length):
        if v in streets: out += [v - 1] * WALK + [v] * AVENUE
        elif any(s < v < s + LANE for s in streets): continue
        else:
            out += ([v] * WALK if v - LANE in streets else []) + [v]
    return out


def beside(y, streets):
    """Na beira da estrada que chega à avenida, a pista não alarga: ela e os prédios dos dois lados descem juntos até o meio da avenida, e o resto abre atrás deles."""
    return y + sum(MORE if y >= s + LANE + SIDE else MORE // 2 if y >= s - SIDE else 0 for s in streets)


def forward(data, edge):
    """O prédio que a avenida deixou a 3 células da calçada anda uma para a frente: mais longe que 2, a fachada não é mais dela (`urban_front.gd`)."""
    wide = {(x, y) for p in data["Settlements"] for s in p["Streets"] if s.get("Kind") == "Avenue" and s["X"] >= edge
            for x in range(s["X"], s["X"] + s["Width"]) for y in range(s["Y"], s["Y"] + s["Depth"])}
    for o in data["Buildings"] + data["Workplaces"]:
        shape = data["Rooms"]["shapes"].get(str(o.get("BuildingTypeId", o.get("LocationTypeId"))))
        if not shape or o.get("X", 0) < edge: continue
        turn, w, d = o.get("Orientation", 0), shape["width"], shape["depth"]
        if turn % 180: w, d = d, w
        dx, dy = {0: (0, 1), 90: (-1, 0), 180: (0, -1), 270: (1, 0)}[turn]
        face = [(o["X"] + (w - 1 if dx > 0 else 0 if dx else i), o["Y"] + (d - 1 if dy > 0 else 0 if dy else i)) for i in range(w if dy else d)]
        near = next((n for n in range(1, WALK + 5) if any((x + dx * n, y + dy * n) in wide for x, y in face)), 0)
        if near == WALK + 4: o["X"], o["Y"] = o["X"] + dx, o["Y"] + dy


def write(path, data):
    """Só as linhas que mudaram: o arquivo tem um item por linha, e o resto dele fica como a pessoa escreveu."""
    lines, key, at = open(path, encoding="utf-8", newline="").read().split("\n"), None, 0
    lists = {"  ": {k: data.get(k) or [] for k in ("Settlements", "AuthoredHouseholds", "Workplaces", "Cities", "Buildings")},
             "    ": {"highways": (data.get("Presentation") or {}).get("highways") or []}}
    out = []
    for raw in lines:
        opened = re.match(r'^( +)"(\w+)": \[(.*)$', raw)
        if opened and opened[2] in lists.get(opened[1], {}):
            key, at, pad = lists[opened[1]][opened[2]], 0, opened[1]
            head, raw = raw[:len(raw) - len(opened[3])], opened[3]
            if not raw: out.append(head); continue
        else: head = ""
        if key is not None and raw.strip().startswith("{"):
            item, comma = raw.strip(), ""
            if item.endswith(","): item, comma = item[:-1], ","
            old, new = json.loads(item), key[at]; at += 1
            lead = head or raw[:len(raw) - len(raw.lstrip())]
            out.append(raw if not head and old == new else lead + (item if old == new else json.dumps(new, ensure_ascii=False)) + comma)
            continue
        if key is not None and raw.strip() in ("]", "],"):
            assert at == len(key), (at, len(key)); key = None
        for name in ("Width", "Height"):
            raw = re.sub(rf'^  "{name}": \d+,', f'  "{name}": {data[name]},', raw)
        if raw.startswith('  "Emergencies": '): raw = '  "Emergencies": ' + json.dumps(data["Emergencies"], ensure_ascii=False) + ("," if raw.endswith(",") else "")
        out.append(raw)
    top = next(i for i, l in enumerate(out) if l.startswith('    "Rows": ['))
    end = next(i for i in range(top, len(out)) if out[i].strip() in ("]", "],"))
    rows = data["Cells"]["Rows"]
    out[top + 1:end] = [f'      "{r}"' + ("," if i < len(rows) - 1 else "") for i, r in enumerate(rows)]
    text = "\n".join(out)
    assert json.loads(text) == data, "o que se escreveu não é o que se calculou"
    open(path, "w", encoding="utf-8", newline="").write(text)


def main():
    a = sys.argv
    path, town, west = a[1], a[2], int(a[3])
    down = sorted(int(v) for v in a[a.index("--verticais") + 1].split(","))
    over = sorted(int(v) for v in a[a.index("--horizontais") + 1].split(","))
    data = json.load(open(path, encoding="utf-8"))
    edge = min(s["X"] for p in data["Settlements"] if p["Name"] == town for s in p["Streets"] if s.get("X", 0) >= west)
    fx = lambda x: int(round(stretch(x, down)))
    fy = lambda x, y: y if x < west else beside(y, over) if x < edge else int(round(stretch(y, over)))

    def box(o):
        """Um objeto com canto em X, Y."""
        x, y = o["X"], o["Y"]
        if x >= west: o["X"], o["Y"] = fx(x), fy(x, y)

    for key in ("Buildings", "Workplaces", "Cities"):
        for o in data.get(key) or []:
            if "X" in o: box(o)
    for family in data.get("AuthoredHouseholds") or []:
        if (family.get("Home") or {}).get("X") is not None: box(family["Home"])
    for flight in (data.get("Emergencies") or {}).get("Flights") or []:
        for end in ("From", "To"):
            x, y = flight[end]
            if x >= west: flight[end] = [fx(x), fy(x, y)]

    def bend(points):
        """A estrada que chega à avenida desce até o meio dela nos 150 m antes do primeiro prédio; a rua e a pista pintada passam pelos mesmos pontos."""
        if not any(x > west - 20 and any(s <= y <= s + LANE for s in over) for x, y in points): return points
        out = []
        for (ax, ay), (x, y) in zip([points[0]] + points, points):
            steps = max(1, int((x - ax) / 10)) if west - 120 < x and ax < west - 20 else 1
            for k in range(1, steps + 1):
                px, py = ax + (x - ax) * k / steps, ay + (y - ay) * k / steps
                t = min(1, max(0, (px - west + 120) / 100))
                out.append([round(px, 2), round(py + MORE / 2 * t * t * (3 - 2 * t), 2)] if t else [px, py] if k < steps else [x, y])
        return out

    for place in data["Settlements"]:
        mine = place["Name"] == town
        if place["X"] >= west: box(place)
        for street in place.get("Streets") or []:
            if "Path" in street: street["Path"] = bend(street["Path"]); continue
            x, y, w, h = street["X"], street["Y"], street.get("Width", 1), street.get("Depth", 1)
            if x < west: continue
            wide = mine and (w == LANE and x in down or h == LANE and y in over and w > h)
            first_x, last_x, first_y, last_y = fx(x), fx(x + w - 1), fy(x, y), fy(x, y + h - 1)
            street["X"], street["Y"], street["Width"], street["Depth"] = first_x, first_y, last_x - first_x + 1, last_y - first_y + 1
            if wide: street["Kind"] = "Avenue"
    for road in (data.get("Presentation") or {}).get("highways") or []:
        road["path"] = bend(road["path"])

    forward(data, edge)
    rows = [expand(r) for r in data["Cells"]["Rows"]]
    columns, lines = line(data["Width"], down), line(data["Height"], over)
    rows += [rows[-1]] * (len(lines) - len(rows))
    near = sorted((beside(y, over), y) for y in range(data["Height"]))
    strip = [max((v for n, v in near if n <= y), default=0) for y in range(len(lines))]
    data["Cells"]["Rows"] = [shrink(rows[y][:west] + rows[strip[y]][west:edge] + "".join(rows[lines[y]][x] for x in columns[edge:])) for y in range(len(lines))]
    data["Width"], data["Height"] = len(columns), len(lines)
    write(path, data)
    print(f"{path}: {len(columns)} x {len(lines)}")


if __name__ == "__main__":
    main()
