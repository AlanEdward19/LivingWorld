#!/usr/bin/env python3
"""#214: alarga ruas de uma cidade desenhada até a medida de avenida (12 m de pista e 3 m de calçada de cada lado), abrindo o mapa no lugar delas.
Uso: python3 scripts/avenida.py <cenário.json> <cidade> <oeste> --verticais 1756,1810 --horizontais 42,78,114
Tudo o que fica a leste de <oeste> e depois da rua anda junto (prédio, casa, emprego, rua, rio, chão); a oeste nada sai do lugar, e o mapa só ganha chão embaixo."""
import json, re, sys

LANE, AVENUE, WALK = 4, 8, 2  # células: a rua de hoje, a avenida e a calçada a mais de cada lado (há prédio rente ao meio-fio)
MORE = AVENUE - LANE + 2 * WALK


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
    fx = lambda x: int(round(stretch(x, down)))
    fy = lambda x, y: int(round(stretch(y, over))) if x >= west else y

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
        """A estrada que chega à avenida: o desvio se faz nos 100 m antes dela."""
        out, (ax, ay) = [], points[0]
        out.append([ax, ay])
        for x, y in points[1:]:
            if x > west and x <= max(down[0], west) and ax >= west - 40 and x - ax > 60:
                end = centre(y)
                for k in range(1, 11):
                    t = k / 10
                    out.append([round(ax + 100 * t, 2), round(y + (end - y) * t * t * (3 - 2 * t), 2)])
                out.append([x, end])
            else: out.append([x, y])
            ax, ay = x, y
        return out

    def centre(y):
        for s in over:
            if s <= y <= s + LANE: return fy(west, s) + AVENUE / 2
        return y + (fy(west, int(y)) - int(y))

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

    rows = [expand(r) for r in data["Cells"]["Rows"]]
    columns, lines = line(data["Width"], down), line(data["Height"], over)
    rows += [rows[-1]] * (len(lines) - len(rows))
    data["Cells"]["Rows"] = [shrink(rows[y][:west] + "".join(rows[lines[y]][x] for x in columns[west:])) for y in range(len(lines))]
    data["Width"], data["Height"] = len(columns), len(lines)
    write(path, data)
    print(f"{path}: {len(columns)} x {len(lines)}")


if __name__ == "__main__":
    main()
