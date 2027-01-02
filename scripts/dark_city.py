#!/usr/bin/env python3
"""#1504: a cidade do vigilante (Goteira City, três ilhas de pedra velha na baía de Megalópolis) e a cidade irmã, Blefaven, no porto do sul.

Entra no mesmo mundo das outras cidades de heróis (#1503), `scenarios/periods/campina-do-poente.json`, depois das gêmeas: `python3 scripts/twin_cities.py` escreve as duas
partes, nesta ordem. Só dado: o motor não conhece nenhuma delas. Aqui as coordenadas já são as do mundo. Este arquivo é o chão; quem mora e em que trabalha: `dark_people.py`.
"""
import json
import math
import random
import sys

import dark_people as people
import dark_shops as shops
import twin_cities as twin
from twin_cities import BASE, OLD, ROOT, fold, span, unfold

SEED = 1504
W, TOP, SOUTH, BOTTOM = 2016, 220, twin.DY + twin.H, 640  # o pedaço novo começa onde o mapa das gêmeas acabava
EASTWARD, DOWN = 8, 30  # #214: quanto as ilhas andaram para o leste (com a rua de Megalópolis de onde sai a ponte) e a região toda para o sul, com as avenidas; a costa e as ruas têm o mesmo desenho
# a régua das ruas: (pista, calçada de cada lado), em células de 1,5 m
WIDTHS = {"avenue": (8, 2), "street": (4, 1), "alley": (2, 0)}
AVENUE, STREET, ALLEY = WIDTHS["avenue"], WIDTHS["street"], WIDTHS["alley"]

# id: (nome, largura, fundo, andares, de que tipo do mundo-modelo vêm os cômodos e a mobília)
KINDS = {
    # onde se trabalha em Goteira
    200: ("Prefeitura de Goteira City", 20, 13, 6, 41), 201: ("Central de Polícia de Goteira", 18, 13, 8, 43), 202: ("Hospital Geral de Goteira", 18, 13, 9, 40), 203: ("Colégio das Gárgulas", 18, 12, 4, 3),
    204: ("Mercado da Garoa", 13, 9, 3, 27), 205: ("Mercado do Beco das Pérolas", 11, 9, 2, 27), 206: ("Gazeta de Goteira", 13, 12, 16, 26), 207: ("Indústrias Uéine", 17, 16, 34, 25),
    208: ("Cantina do Falcão", 11, 9, 4, 50), 209: ("Salão Geleira", 18, 12, 3, 42), 210: ("Docas do Pinguço", 22, 12, 2, 54), 211: ("Construtora Maronita", 13, 12, 9, 35),
    216: ("Quartel dos bombeiros", 10, 5, 1, 30), 226: ("Quartel dos bombeiros", 10, 5, 1, 30),
    212: ("Bar Meia-Noite", 9, 9, 3, 50), 213: ("Química Ás de Espadas", 20, 15, 3, 87), 214: ("Asilo Arcano", 22, 14, 4, 40), 215: ("Presídio Tranca Dupla", 24, 16, 4, 43),
    # onde se trabalha em Blefaven
    220: ("Prefeitura de Blefaven", 14, 11, 4, 41), 221: ("Delegacia de Blefaven", 12, 9, 4, 43), 222: ("Mercado do Cais Velho", 11, 9, 2, 27), 223: ("Estaleiro Blefaven", 24, 14, 2, 87),
    224: ("Cassino Blefe Alto", 16, 12, 5, 42), 225: ("Ginásio do Trapézio", 14, 12, 2, 91), 227: ("Diário do Blefe", 11, 9, 4, 26), 228: ("Clínica do Cais", 9, 9, 3, 71),
    # a cidade velha: pedra, tijolo escuro, escada de incêndio
    230: ("Torre das Gárgulas", 14, 13, 22, 32), 231: ("Edifício Corvo", 13, 13, 18, 34), 232: ("Edifício Campanário", 13, 12, 14, 35), 233: ("Torre do Sino", 12, 13, 26, 33),
    234: ("Cortiço da Rua do Beco", 11, 9, 6, 36), 235: ("Cortiço dos Imigrantes", 13, 9, 7, 57), 236: ("Sobrado de pedra", 9, 9, 4, 37), 237: ("Casa de penhores", 8, 9, 3, 60),
    238: ("Farmácia da Madrugada", 8, 9, 3, 52), 239: ("Lanchonete 24 horas", 9, 9, 2, 62), 240: ("Hotel Decadência", 11, 9, 8, 39), 241: ("Cinema Cortina Velha", 13, 9, 3, 49),
    242: ("Loja fechada com tábuas", 9, 9, 3, 88), 243: ("Oficina do beco", 9, 9, 2, 53), 244: ("Armazém do cais 13", 18, 9, 2, 54), 245: ("Galpão abandonado", 18, 9, 2, 88),
    246: ("Catedral de Goteira", 14, 20, 9, 73), 247: ("Tribunal de Goteira", 20, 13, 5, 41), 248: ("Banco Nacional de Goteira", 14, 13, 10, 38), 249: ("Teatro Cortina Velha", 16, 13, 4, 42),
    250: ("Museu de Goteira", 18, 13, 4, 45), 251: ("Estação Central da Névoa", 22, 12, 4, 46), 252: ("Biblioteca da Torre do Relógio", 14, 13, 9, 44), 253: ("Faculdade de Goteira", 18, 13, 5, 47),
    254: ("Edifício dos Advogados", 13, 9, 11, 35), 255: ("Residencial Diamante", 13, 12, 19, 55), 256: ("Joalheria Diamante", 10, 9, 5, 60), 257: ("Restaurante Lua Alta", 11, 9, 5, 50),
    258: ("Parque de diversões fechado", 18, 12, 1, 91), 259: ("Usina do Narigão", 18, 13, 5, 87), 260: ("Igreja do lado leste", 9, 13, 3, 73), 261: ("Clínica da Doutora Lúcia", 9, 9, 3, 71),
    262: ("Hangar do dirigível", 24, 12, 3, 88), 263: ("Torre de vigia do presídio", 4, 4, 4, 83), 264: ("Farol da baía", 5, 5, 6, 83), 265: ("Terminal do aeródromo", 20, 10, 2, 46), 266: ("Torre do aeródromo", 5, 5, 6, 83),
    # a mansão e o que fica em volta
    270: ("Mansão Uéine", 24, 15, 3, 85), 271: ("Fundação Uéine", 11, 9, 2, 41), 272: ("Garagem da mansão", 12, 8, 1, 53), 273: ("Jazigo da família", 5, 7, 1, 67),
    # Blefaven
    280: ("Prédio dos estivadores", 13, 9, 5, 57), 281: ("Casa de pescador", 8, 7, 2, 68), 282: ("Galpão de peixe", 16, 9, 1, 88), 283: ("Bar do Leme", 9, 9, 2, 50), 284: ("Loja de apostas", 8, 9, 2, 60),
    285: ("Hotel Maré Baixa", 11, 9, 7, 39), 286: ("Igreja dos Marujos", 9, 13, 3, 73), 287: ("Posto do trevo", 8, 5, 1, 61), 288: ("Edifício Blefaven", 13, 9, 9, 35),
}
FIRE = {216: 0, 226: 1}  # o quartel de cada cidade: o prédio, os cargos e o turno são os que o mundo já tem
WORKPLACE = (*range(200, 217), *range(220, 229), 271)
TOWNS = (("Goteira City", "goteira"), ("Blefaven", "blefaven"))

rng = random.Random(SEED)
paved, road, walk, taken, land = set(), set(), set(), set(), set()
buildings, works, plots, fields = [], {}, [], []
streets = ([], [])  # as ruas de cada cidade


def path_cells(path, width):
    """As células de um caminho, no mapa do mundo (a conta das gêmeas corta no tamanho delas)."""
    half, out = width / 2, set()
    for (x0, y0), (x1, y1) in zip(path, path[1:]):
        dx, dy = x1 - x0, y1 - y0
        sq = dx * dx + dy * dy
        for x in range(int(min(x0, x1) - half) - 1, int(max(x0, x1) + half) + 2):
            for y in range(int(min(y0, y1) - half) - 1, int(max(y0, y1) + half) + 2):
                px, py = x + .5 - x0, y + .5 - y0
                t = min(1, max(0, (px * dx + py * dy) / sq)) if sq else 0
                if (px - dx * t) ** 2 + (py - dy * t) ** 2 <= half * half and 0 <= x < W and OLD - 20 <= y < BOTTOM:
                    out.add((x, y))
    return out


def street(city, q, side=1):
    """Uma rua: as células dela, a pista e a calçada de `side` células de cada lado."""
    streets[city].append(q)
    c = path_cells(q["Path"], q["Width"]) if "Path" in q else set(span(q["X"], q["Y"], q["Width"], q["Depth"]))
    paved.update(c)
    if q.get("Surface") != "Stone":
        road.update(c)
        walk.update((x + a, y + b) for x, y in c for a in range(-side, side + 1) for b in range(-side, side + 1))


# ---------- as ilhas
class Island:
    def __init__(self, name, x0, y0, x1, y1, power=5, rough=2.2):
        self.name, self.box, self.power, self.rough = name, (x0, y0, x1, y1), power, rough
        self.cx, self.cy, self.a, self.b = (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) / 2, (y1 - y0) / 2
        land.update(c for c in span(x0 - 4, y0 - 4, x1 - x0 + 8, y1 - y0 + 8) if self.holds(*c))

    def holds(self, x, y, less=0):
        wave = (x - EASTWARD) * .11 + (y - DOWN) * .07, (x - EASTWARD) * .31 - (y - DOWN) * .23
        a, b = self.a - less, self.b - less
        u, v = (x + .5 - self.cx) / a, (y + .5 - self.cy) / b
        edge = 1 + (self.rough * (math.sin(wave[0]) + .5 * math.sin(wave[1])) / max(a, b) if not less else 0)
        return abs(u) ** self.power + abs(v) ** self.power < edge ** self.power

    def ring(self, less):
        """A via que dá a volta na ilha."""
        out = []
        for k in range(73):
            t = 2 * math.pi * k / 72
            c, s = math.cos(t), math.sin(t)
            r = (abs(c) ** self.power + abs(s) ** self.power) ** (-1 / self.power)
            out.append([round(self.cx + (self.a - less) * r * c, 2), round(self.cy + (self.b - less) * r * s, 2)])
        return out


HIGH = Island("Cidade Alta", 1720, 252, 1986, 356)
MID = Island("Centro", 1698, 384, 1998, 492)
OLDTOWN = Island("Cidade Velha", 1714, 520, 1956, 628)
ASYLUM = Island("Ilha Arcana", 1670, 278, 1712, 342, 3.5, 1.5)
JAIL = Island("Ilha da Tranca", 1962, 550, 2005, 612, 3.5, 1.5)
BIG = (HIGH, MID, OLDTOWN)
ISLES = BIG + (ASYLUM, JAIL)  # Goteira inteira
coast = lambda y: 1648 + 7 * math.sin((y - DOWN) * .06) + 3 * math.sin((y - DOWN) * .19)
shore = lambda x: DOWN + 604 + 3 * math.sin(x * .07) if x < 1150 else DOWN + 586 + 3 * math.sin(x * .11) if x < 1452 else DOWN + 540 + 6 * math.sin(x * .08)
for y in range(SOUTH, BOTTOM):
    land.update((x, y) for x in range(W) if x < coast(y) and y < shore(x))
brook = lambda y: twin.wide(y - twin.DY)  # o rio largo atravessa Blefaven e chega ao mar
ponteiro = lambda y: twin.river(y - twin.DY)
stream = {(x, y) for y in range(SOUTH, BOTTOM) for x in range(1190, 1290) if abs(x - brook(y)) < 8} | {(x, y) for y in range(SOUTH, BOTTOM) for x in range(740, 860) if abs(x + .5 - ponteiro(y)) < twin.BANK}
land -= stream


# ---------- a malha: uma avenida a cada três ruas
def grid(start, blocks, first):
    """[(onde começa a pista, o tipo)] e, entre uma e outra, o vão útil da quadra (sem calçada)."""
    lines, gaps, at = [], [], start
    for i, wide in enumerate([*blocks, None]):
        kind = "avenue" if (i - first) % 3 == 0 else "street"
        road_, side = WIDTHS[kind]
        lines.append((at + side, kind))
        at += road_ + 2 * side
        if wide:
            gaps.append((at, wide))
            at += wide
    return lines, gaps


COLS, COL_GAPS = grid(1688, [18, 18, 20, 22, 18, 20, 22, 20, 18, 22, 18], 1)
CROSS = {}  # por ilha: as ruas de leste a oeste e o vão entre elas
for isle, rows in ((HIGH, [20, 20, 20]), (MID, [20, 20, 20]), (OLDTOWN, [20, 20, 20])):
    lines, gaps = grid(isle.box[1] + 10, rows, 1)
    CROSS[isle.name] = lines, gaps
CENTRAL = next(x for x, k in COLS if k == "avenue" and 1778 < x < 1838)


def clip(isle, axis, at, width):
    """De onde até onde a rua reta cabe por dentro da via da ilha."""
    lo, hi = (isle.box[1], isle.box[3]) if axis == "y" else (isle.box[0], isle.box[2])
    ok = [k for k in range(lo, hi) if all(isle.holds(*((at + e, k) if axis == "y" else (k, at + e)), 7) for e in (0, width - 1))]
    return (ok[0], ok[-1] + 1) if ok else None


for isle in BIG:
    street(0, {"Path": isle.ring(7), "Width": 4})
    for x, kind in COLS:
        wide, side = WIDTHS[kind]
        if isle.box[0] + 16 < x < isle.box[2] - 20 and (cut := clip(isle, "y", x, wide)) and cut[1] - cut[0] > 40:
            street(0, {"X": x, "Y": cut[0] - 1, "Width": wide, "Depth": cut[1] - cut[0] + 2}, side)
    for y, kind in CROSS[isle.name][0]:
        wide, side = WIDTHS[kind]
        if isle.box[1] + 12 < y < isle.box[3] - 16 and (cut := clip(isle, "x", y, wide)) and cut[1] - cut[0] > 40:
            street(0, {"X": cut[0] - 1, "Y": y, "Width": cut[1] - cut[0] + 2, "Depth": wide}, side)

avenues = [x for x, k in COLS if k == "avenue"]
# as pontes entre as ilhas, na linha das avenidas, e a da baía, que sobe até Megalópolis
for x in avenues:
    for a, b in ((HIGH, MID), (MID, OLDTOWN)):
        if all(i.box[0] + 16 < x < i.box[2] - 20 for i in (a, b)):
            street(0, {"X": x, "Y": a.box[3] - 10, "Width": 8, "Depth": b.box[1] + 10 - a.box[3] + 10})
BAY_X = 1798  # a avenida que continua a rua de Megalópolis
street(0, {"X": BAY_X, "Y": 192, "Width": 8, "Depth": HIGH.box[1] + 10 - 192})
MAINLAND_Y = CROSS["Centro"][0][1][0]  # a avenida do Centro atravessa para o continente
MAIN_ROAD = [[1502, 332]] + [[round(1502 + 60 * math.sin(a), 2), round(392 - 60 * math.cos(a), 2)] for a in (math.pi * k / 24 for k in range(1, 13))] + [[1562, MAINLAND_Y - 40]] + \
    [[round(1602 - 40 * math.cos(a), 2), round(MAINLAND_Y - 40 + 44 * math.sin(a), 2)] for a in (math.pi * k / 24 for k in range(1, 13))] + [[1712, MAINLAND_Y + 4]]
street(0, {"Path": MAIN_ROAD, "Width": 8})
street(0, {"X": 1704, "Y": 312, "Width": 26, "Depth": 4})  # a ponte do asilo
street(0, {"X": 1680, "Y": 312, "Width": 26, "Depth": 4})
street(0, {"X": 1946, "Y": 580, "Width": 28, "Depth": 4})  # a do presídio


# ---------- pôr prédio no chão
def free(x, y, w, d, gap=0):
    return all(c in land and c not in walk and c not in paved and c not in taken for c in span(x, y, w, d)) and not any(c in taken for c in span(x - gap, y - gap, w + 2 * gap, d + 2 * gap))


def put(kind, x, y, turn=0, city=0, gap=0):
    _, w, d, _, _ = KINDS[kind]
    w, d = (w, d) if turn in (0, 180) else (d, w)
    if not free(x, y, w, d, gap):
        return False
    taken.update(span(x, y, w, d))
    if kind in WORKPLACE:
        works[kind] = {"X": x, "Y": y, "Orientation": turn}
    else:
        buildings.append({"CityIndex": city, "BuildingTypeId": kind, "X": x, "Y": y, "Orientation": turn})
    return True


def must(kind, x, y, turn=0, city=0, gap=0):
    assert put(kind, x, y, turn, city, gap), f"{KINDS[kind][0]} não cabe em {x},{y}"


class Quarter:
    def __init__(self, city, x, y, w, d):
        self.city, self.x, self.y, self.w, self.d = city, x, y, w, d
        self.whole = all(c in land and c not in walk for c in span(x, y, w, d))

    def middle(self, kind, turn=0):
        _, w, d, _, _ = KINDS[kind]
        w, d = (w, d) if turn in (0, 180) else (d, w)
        x, y = self.x + (self.w - w) // 2, self.y + (self.d - d) // 2
        x, y = {0: (x, self.y + self.d - d), 180: (x, self.y), 90: (self.x, y), 270: (self.x + self.w - w, y)}[turn]
        return put(kind, x, y, turn, self.city)

    def rows(self, north, south):
        """Duas filas de prédios encostados, de costas uma para a outra; no meio, o beco."""
        for row, turn in ((north, 180), (south, 0)):
            x = self.x
            for kind in row:
                _, w, d, _, _ = KINDS[kind]
                if x + w <= self.x + self.w and put(kind, x, self.y if turn == 180 else self.y + self.d - d, turn, self.city):
                    x += w
        if self.d >= 20 and self.whole:
            street(self.city, {"X": self.x - WIDTHS["street"][1], "Y": self.y + 9, "Width": self.w + 2 * WIDTHS["street"][1], "Depth": ALLEY[0]}, 0)


Q = {}
for isle in BIG:
    for r, (y, d) in enumerate(CROSS[isle.name][1]):
        for c, (x, w) in enumerate(COL_GAPS):
            q = Quarter(0, x, y, w, d)
            if x >= isle.box[0] and x + w <= isle.box[2] and sum(t in land and t not in walk for t in span(x, y, w, d)) > .55 * w * d:
                Q[isle.name, c, r] = q


def fill(width, menu):
    """Uma fila que enche a frente da quadra sem repetir o vizinho."""
    row, left = [], width
    while fit := [k for k in menu if KINDS[k][1] <= left and k not in row[-2:]]:
        row.append(fit[rng.randrange(len(fit))])
        left -= KINDS[row[-1]][1]
    return row


SHOPS = [236, 237, 238, 239, 256, 257, 254]
POOR = [234, 235, 242, 234, 243, 237, 236, 239]
TOWERS = [230, 231, 232, 233, 255, 232, 230]
DOCKS = [244, 245]
PARK = {("Centro", 4, 0), ("Centro", 4, 1), ("Centro", 5, 0), ("Centro", 5, 1)}  # o parque no meio da ilha, de quatro quadras
LANDMARKS = {
    # o Centro: o dinheiro, a polícia e o jornal
    ("Centro", 3, 1): (207, 0), ("Centro", 6, 1): (201, 180), ("Centro", 3, 2): (251, 180), ("Centro", 6, 2): (248, 180), ("Centro", 4, 2): (206, 180), ("Centro", 7, 1): (255, 0), ("Centro", 5, 2): (250, 180),
    ("Centro", 2, 1): (202, 0), ("Centro", 2, 2): (211, 180), ("Centro", 7, 2): (230, 180), ("Centro", 8, 1): (249, 0),
    # a Cidade Alta: o colégio, a faculdade e o lado leste, que ninguém conserta
    ("Cidade Alta", 3, 1): (253, 0), ("Cidade Alta", 4, 1): (203, 0), ("Cidade Alta", 2, 1): (252, 180), ("Cidade Alta", 5, 1): (231, 0),
    # a Cidade Velha: a prefeitura, o tribunal, a catedral e o porto
    ("Cidade Velha", 4, 1): (246, 0), ("Cidade Velha", 5, 1): (247, 0), ("Cidade Velha", 3, 1): (200, 0), ("Cidade Velha", 6, 1): (209, 180), ("Cidade Velha", 2, 1): (213, 0), ("Cidade Velha", 1, 1): (259, 0), ("Cidade Velha", 3, 2): (210, 0),
}
# onde se trabalha em loja de rua: (a quadra, o prédio)
CORNERS = {("Centro", 8, 2): 208, ("Centro", 1, 1): 204, ("Cidade Alta", 7, 1): 205, ("Centro", 3, 0): 212, ("Cidade Alta", 8, 1): 261, ("Cidade Velha", 3, 0): 216}


def zone(key):
    name, c, r = key
    if name == "Cidade Velha":
        return "porto" if r == 2 or c <= 2 or c >= 7 else "velha"
    if name == "Cidade Alta":
        return "leste" if c >= 6 else "velha"
    return "rico" if c in (6, 7, 8) and r == 0 else "centro" if 2 <= c <= 7 else "velha"


for key, (kind, turn) in LANDMARKS.items():
    assert Q[key].middle(kind, turn), f"{KINDS[kind][0]} não cabe na quadra {key}"
for key, q in Q.items():
    if key in LANDMARKS or key in PARK:
        continue
    at, first = zone(key), [CORNERS.pop(key)] if key in CORNERS else []
    if at == "rico" and not first:
        q.middle(255 if key[1] % 2 else 233, 0)
    elif at == "centro" and not first and (key[1] + key[2]) % 2 == 0:
        q.middle(TOWERS[(key[1] * 3 + key[2]) % len(TOWERS)], 0 if key[2] else 180)
    elif at == "porto":
        q.rows(fill(q.w, DOCKS + [242, 234]), first + fill(q.w, DOCKS + [243, 242]))
    elif at == "leste":
        q.rows(fill(q.w, POOR), first + fill(q.w, POOR + [240]))
    else:
        q.rows(fill(q.w, SHOPS + [234, 241, 240]), first + fill(q.w, SHOPS + [235, 240]))
assert not CORNERS, CORNERS

must(214, 1680, 292, 0)  # o asilo, sozinho na ilha dele
must(215, 1972, 560, 0)
for x, y in ((1972, 588), (1992, 588)):
    must(263, x, y)

# ---------- a mansão, longe da cidade
MANOR = (1596, 512)
MANOR_ROAD = [[1562, MAINLAND_Y - 20]] + [[round(1562 + 5 * math.sin(k * .5), 2), MAINLAND_Y - 20 + k * 8] for k in range(1, int((530 - MAINLAND_Y + 20) / 8) + 1)] + [[1576, 538], [MANOR[0] + 12, 538]]
street(0, {"Path": MANOR_ROAD, "Width": 4})
must(270, *MANOR, 0)
must(272, MANOR[0] - 15, MANOR[1] + 12, 0)
must(271, MANOR[0] + 28, MANOR[1] + 4, 0)
must(273, MANOR[0] + 32, MANOR[1] + 18, 180)
must(264, 1634, 492)

# ---------- Blefaven: o porto dos dois lados do rio
B_COLS, B_GAPS = grid(1288, [18, 20, 18, 20, 18], 1)
B_LEFT, L_GAPS = grid(1150, [20, 18], 1)
B_ROWS, B_DOWN = grid(504, [20, 18, 20], 1)
B_X, B_END, B_BOTTOM = B_LEFT[0][0], B_COLS[-1][0] + 12, B_ROWS[-1][0] + 4
for x, kind in B_COLS + B_LEFT:
    wide, side = WIDTHS[kind]
    street(1, {"X": x, "Y": B_ROWS[0][0], "Width": wide, "Depth": B_BOTTOM - B_ROWS[0][0]}, side)
for i, (y, kind) in enumerate(B_ROWS):
    wide, side = WIDTHS[kind]
    end = B_COLS[-1][0] + WIDTHS[B_COLS[-1][1]][0]
    if i in (1, 2):
        street(1, {"X": B_X, "Y": y, "Width": end - B_X, "Depth": wide}, side)
    else:
        edge = [brook(k) for k in range(y, y + wide)]
        street(1, {"X": B_X, "Y": y, "Width": int(min(edge)) - 14 - B_X, "Depth": wide}, side)
        street(1, {"X": int(max(edge)) + 14, "Y": y, "Width": end - int(max(edge)) - 14, "Depth": wide}, side)
for s in (-1, 1):
    street(1, {"Path": [[round(brook(y) + s * 14, 2), y] for y in range(B_ROWS[0][0], B_BOTTOM + 1, 4)], "Width": 4})
B_LINK_Y = B_ROWS[1][0] + 4
LINK = [[B_COLS[-1][0] + 2, B_LINK_Y], [1470, B_LINK_Y]] + twin.ease(1470, B_LINK_Y, 1566, 482)
street(1, {"Path": LINK, "Width": 8})
for k, (x, w) in enumerate([*L_GAPS, *B_GAPS]):
    for r, (y, d) in enumerate(B_DOWN):
        Q["Blefaven", k, r] = Quarter(1, x, y, w, d)
for key, kind, turn in (((3, 1), 220, 0), ((4, 1), 221, 0), ((5, 0), 224, 0), ((5, 1), 225, 0), ((2, 0), 285, 0)):
    assert Q["Blefaven", *key].middle(kind, turn), (key, KINDS[kind][0])
BLEF = [280, 281, 283, 284, 280, 288, 281, 285]
for key, q in Q.items():
    if key[0] != "Blefaven" or key[1:] in ((3, 1), (4, 1), (5, 0), (5, 1), (2, 0)):
        continue
    _, c, r = key
    if r == 2:
        q.rows(fill(q.w, [282, 280]), fill(q.w, [282]))
    else:
        q.rows(fill(q.w, BLEF), ([222] if (c, r) == (4, 0) else [226] if (c, r) == (3, 0) else [227] if (c, r) == (2, 1) else [228] if (c, r) == (0, 1) else []) + fill(q.w, BLEF))
assert put(223, 1302, B_BOTTOM + 3, 180, 1) or put(223, 1330, B_BOTTOM + 3, 180, 1), "o estaleiro não cabe"
put(286, 1300, 490, 0, 1)
put(287, 1476, B_LINK_Y + 8, 180, 1)

# ---------- o aeródromo e o dirigível, no continente
field_ = {(x, y) for x in range(1340, 1646) for y in range(360, SOUTH)}
ours = {(x, y + twin.DY) for x, y in twin.taken | twin.water | twin.paved}
land |= {c for c in field_ if c not in ours}
AIR_Y = 470
RUNWAY = [[1348, AIR_Y], [1540, AIR_Y]]
TAXI = [[1348, AIR_Y - 18], [1540, AIR_Y - 18]]
for path, wide in ((RUNWAY, 10), (TAXI, 6), ([[1352, AIR_Y - 18], [1352, AIR_Y]], 6), ([[1536, AIR_Y - 18], [1536, AIR_Y]], 6)):
    street(0, {"Path": path, "Width": wide})
street(0, {"X": 1420, "Y": AIR_Y - 50, "Width": 144, "Depth": 4})  # da avenida da baía até o terminal
# o terminal e os hangares são de Blefaven, a cidade ao lado: a área de uma cidade não atravessa a de outra, e as duas sumiriam da tela
must(262, 1362, AIR_Y - 38, 0, 1)
must(262, 1390, AIR_Y - 38, 0, 1)
must(265, 1430, AIR_Y - 45, 180, 1)
must(266, 1460, AIR_Y - 42, 0, 1)

# ---------- os terrenos sem prédio
kerb = {(x + a, y + b) for x, y in road for a in (-1, 0, 1) for b in (-1, 0, 1)}


def use(key, w, d, turn):
    """O que cabe neste terreno, pela zona e pelo tamanho; na cidade escura quase tudo é pátio, obra parada ou estacionamento."""
    short, long = min(w, d), max(w, d)
    at = "blef" if key[0] == "Blefaven" else zone(key)
    kinds = {"centro": ["plaza", "parking", "plaza", "works"], "rico": ["garden", "plaza"], "porto": ["yard", "works", "yard", "parking"], "leste": ["works", "yard", "court", "parking"]}.get(at, ["parking", "yard", "court", "plaza", "works"])
    needs = {"court": (6, 9), "works": (8, 8), "parking": (5, 8), "yard": (4, 6), "garden": (5, 5)}
    for kind in kinds[turn % len(kinds):] + kinds[:turn % len(kinds)]:
        a, b = needs.get(kind, (4, 4))
        if short >= a and long >= b:
            return kind
    return "yard"


shut = lambda c: c in kerb or c in taken or c in paved or c not in land
for key, q in Q.items():
    for i, (x, y, w, d) in enumerate(twin.leftovers(q.x, q.y, q.x + q.w, q.y + q.d, 4, shut)):
        plots.append({"kind": "garden" if key in PARK else use(key, w, d, key[1] * 3 + key[2] * 5 + i), "x": x, "y": y, "width": w, "depth": d})
for x, y, w, d in ((MANOR[0], MANOR[1] + 17, 26, 7), (MANOR[0] - 14, MANOR[1] - 2, 12, 12), (1678, 320, 24, 14)):
    plots.append({"kind": "garden", "x": x, "y": y, "width": w, "depth": d})

# ---------- mato e lavoura no continente novo
keep = {(x + a, y + b) for x, y in taken | paved for a in range(-3, 4) for b in range(-3, 4)}
open_ = lambda c: c in land and c not in keep and not (B_X - 6 < c[0] < B_END + 4 and 494 < c[1]) and not any(p["x"] <= c[0] < p["x"] + p["width"] and p["y"] <= c[1] < p["y"] + p["depth"] for p in plots[-3:])
for y0 in range(SOUTH + 6, 620, 24):
    for x0 in range(20, 1130, 46):
        w, d = rng.randint(22, 40), rng.randint(14, 20)
        if rng.random() < .55 and all(open_(c) for c in span(x0, y0, w, d)):
            fields.append({"crop": twin.CROPS[rng.randrange(len(twin.CROPS))], "x": x0, "y": y0, "width": w, "depth": d, "along": "xy"[rng.randrange(2)], "soil": 2})
sown = {c for f in fields for c in span(f["x"], f["y"], f["width"], f["depth"])}
wood = set()
for k in range(150):
    x, y, r = (rng.randrange(1446, 1640), rng.randrange(SOUTH, 566), rng.randint(4, 9)) if k < 40 else (rng.randrange(1150), rng.randrange(SOUTH, BOTTOM), rng.randint(4, 12))
    wood |= {c for c in span(x - r, y - r, 2 * r, 2 * r) if (c[0] - x) ** 2 + ((c[1] - y) * 1.3) ** 2 < r * r and c[1] >= SOUTH and open_(c) and c not in sown}

# ---------- quem mora
SLUGS = [t[1] for t in TOWNS]
households = []


CURVE = {(1918, 268), (1942, 268)}  # a porta dá para a curva da via da ilha: sem meio-fio reto, o carro da casa não teria onde parar


def homes(city, families):
    """Cada família numa casa da sua cidade, espalhadas: o prédio de rua vira o endereço dela."""
    mine = [b for b in buildings if b["CityIndex"] == city and b["BuildingTypeId"] in (234, 236, 235, 242, 255, 280, 281) and (b["X"], b["Y"]) not in CURVE]
    assert len(mine) >= len(families), (city, len(mine), len(families))
    step = max(1, len(mine) / (len(families) + 1))
    fronts = {members[0]: fronts[0] for _, members, _, fronts in people.FAMILIES if fronts}
    picked = {i: mine[int((i + 1) * step) - 1] for i in range(len(families))}
    for i, family in enumerate(families):  # quem manda numa família mora na rua do negócio dela
        front = next((f for f in buildings if f["BuildingTypeId"] == fronts.get(family[0]["Name"])), None)
        if front:
            near = min(mine, key=lambda b: (abs(b["X"] - front["X"]) + abs(b["Y"] - front["Y"]), b["X"], b["Y"]))
            swap = next((k for k, b in picked.items() if b is near), None)
            if swap is not None:
                picked[swap] = picked[i]
            picked[i] = near
    for i, family in enumerate(families):
        b = picked[i]
        buildings.remove(b)
        _, w, d, _, _ = KINDS[b["BuildingTypeId"]]
        households.append({"Settlement": SLUGS[city], "Members": family, "Home": {"X": b["X"], "Y": b["Y"], "Orientation": b["Orientation"], "Width": w, "Depth": d, "Floors": 2 if b["BuildingTypeId"] == 281 else 3}})


def sign(at, toward, kind, *text, arrow="none"):
    return twin.sign(at, toward, kind, *text, arrow=arrow)


highways = [
    {"name": "Avenida da Baía", "style": "highway", "width": 8, "speed": 90, "path": MAIN_ROAD, "signs": [
        sign(20, "end", "guide", "Goteira City  0,3 km", "Blefaven  0,4 km"), sign(60, "end", "billboard", "Visite Blefaven", "a casa sempre ganha"), sign(126, "end", "warning", "NEBLINA"), sign(190, "end", "speed", "60"),
        sign(214, "end", "welcome", "Bem-vindo a Goteira City", "volte antes de escurecer"), sign(230, "start", "guide", "Aeródromo", "Centrolândia"), sign(120, "start", "guide", "Centrolândia  1,2 km", "Megalópolis  0,5 km")]},
    {"name": "Estrada do Leme", "style": "highway", "width": 8, "speed": 90, "path": LINK, "signs": [
        sign(30, "start", "welcome", "Bem-vindo a Blefaven", "aposte na gente"), sign(60, "start", "speed", "60"), sign(40, "end", "guide", "Goteira City  0,4 km"), sign(90, "end", "service", "Posto do trevo", "50 m")]},
    {"name": "Pista 08-26", "style": "runway", "width": 10, "path": RUNWAY, "signs": []},
    {"name": "Pista de manobra do aeródromo", "style": "taxiway", "width": 6, "path": TAXI, "signs": []},
]

# ---------- juntar ao mundo
TABLE = {200: 20, 201: 8, 202: 8, 203: 6, 204: 10, 205: 8, 206: 14, 207: 30, 208: 8, 209: 12, 210: 30, 211: 20, 212: 8, 213: 20, 214: 16, 215: 4, 220: 14, 221: 5, 222: 8, 223: 30, 224: 12, 225: 6, 227: 8, 228: 3, 216: 4, 226: 4, 271: 4}  # vagas de cada lugar; as do serviço público são o teto do que a cidade paga (#1426)
MARKETS, MEALS = (204, 205, 222), (208, 212)
OPENS = {"goteira": (Q["Centro", 4, 1].x - 4, Q["Centro", 4, 1].y - 4), "blefaven": (Q["Blefaven", 3, 0].x + 18, Q["Blefaven", 3, 0].y + 9)}


def no_wild():
    """Onde o mato não nasce além dos terrenos: a pista, a calçada, o cais e o gramado da mansão. Cada um [x, y, largura, fundo], com as linhas iguais juntas."""
    grounds = {(x, y) for y in range(MANOR[1] - 8, MANOR[1] + 34) for x in range(MANOR[0] - 24, MANOR[0] + 50)}
    runs, done = {}, []
    cells = (paved | grounds) & land
    for y in sorted({c[1] for c in cells}):
        row, now = sorted(x for x, at in cells if at == y), {}
        for x in row:
            if now and last[0] + last[1] == x:
                last[1] += 1
            else:
                last = now[x] = [x, 1]
        now = {(x, n): runs.pop((x, n), [x, y, n, 0]) for x, n in now.values()}
        done += runs.values()
        runs = now
        for area in runs.values():
            area[3] += 1
    return sorted(done + list(runs.values()), key=lambda a: (a[1], a[0]))


def workplaces():
    stock = {"1": 2400, "2": 2400, "4": 480, "47": 80, "60": 160, "62": 40}
    prices = {"1": 4, "2": 2, "4": 2, "47": 35, "60": 2, "62": 2}
    shop = lambda k: (60000, stock, prices) if k in MARKETS else (300000, {"3": 60}, {"3": 11}) if k in MEALS else (TABLE[k] * 90000, {}, {})
    return [{"LocationTypeId": 30 if k in FIRE else k, **works[k], "MaxVacancies": TABLE[k], "Treasury": shop(k)[0], "Stock": shop(k)[1], "Prices": shop(k)[2]} for k in sorted(TABLE)]


PACK = "noite-de-goteira"
# o esconderijo: atrás das bancadas da garagem da mansão, sem placa (o motor ainda não tem andar debaixo da terra)
HIDEOUT = {"": (["oficina", "base-oculta"], ["workbench", "tool-shelf", "tool-shelf", "hero-console", "hero-table", "city-board", "suit-spare", "suit-spare", "suit-spare", "med-pod", "servers", "servers", "armor"])}
LIVES = [
    {"Id": "breno", "Person": "Breno Uéine", "Phase": "34 anos, o herdeiro que não dorme", "Text": "De dia, você é o dono distraído das Indústrias Uéine. De noite, anda pelos telhados de Goteira City. Você não tem poder nenhum: tem treino, um cinto e Alfredo.",
     "Secret": "atrás das bancadas da garagem fica tudo o que o Corujão usa.", "Dilemmas": ["Deixar Tito ir com você, ou proibir?", "Confiar em Haroldo Dente, que promete limpar a cidade pela lei?"]},
    {"Id": "barbara", "Person": "Bárbara Jordão", "Phase": "23 anos, a filha do comissário", "Text": "Você trabalha na prefeitura e mora com o seu pai, que caça mascarados. À noite, você é um deles.",
     "Secret": "a Corujinha janta com o comissário todos os dias.", "Dilemmas": ["Contar ao seu pai?", "Entregar o que achou no arquivo da prefeitura, e perder o emprego?"]},
    {"Id": "ricardo", "Person": "Ricardo Graúna", "Phase": "25 anos, sozinho em Blefaven", "Text": "Você cresceu na mansão Uéine e saiu para ter a própria cidade. De dia, é guarda numa delegacia que se vende. De noite, resolve o que ela não resolve.",
     "Secret": "o Graúna usa a mesma farda que persegue.", "Dilemmas": ["Denunciar os colegas, ou usar o que eles sabem?", "Voltar a Goteira quando Breno chamar?"]},
    {"Id": "celina", "Person": "Celina Quilha", "Phase": "30 anos, a ladra do Beco das Pérolas", "Text": "Você serve mesas no Bar Meia-Noite e conhece cada telhado da cidade. Rouba de quem tem demais.",
     "Secret": "de máscara, você é a Gatuna.", "Dilemmas": ["Mais um cofre, ou ajudar o Corujão uma vez?", "Dividir o que levou com o beco?"]},
]
def district(ident, box, walls, glass, grime, gargoyles):
    x, y, far, low = box
    return {"id": ident, "x": x, "y": y, "width": far - x, "depth": low - y, "walls": walls.split(), "glass": glass, "grime": grime, "gargoyles": gargoyles}


# a cara de cada bairro: o rico é de pedra clara e lavada; o centro, escuro; a cidade velha, tomada de fuligem; Blefaven, de tijolo e tinta desbotada
DISTRICTS = [
    district("cidade-alta", (1714, 248, 1992, 362), "8b8778 777b80 9a9382 6c6a66 7f8a8c", "2a3a44", 0.15, True),
    district("centro", (1692, 378, 2004, 498), "4c4f53 5d564d 3e4246 675f57 53595c 494440", "27323a", 0.4, True),
    district("cidade-velha", (1708, 514, 1960, 634), "4a3f39 3b3a38 5a4638 443c3a 4f4a40", "2a2c2a", 0.85, True),
    district("ilha-arcana", (1664, 272, 1716, 346), "56595a 484c4b", "2c3a36", 0.7, True),
    district("tranca-dupla", (1958, 546, 2007, 618), "3c3e40 4b4b48", "20262a", 0.7, False),
    district("blefaven", (min(q.x for k, q in Q.items() if k[0] == "Blefaven") - 12, B_ROWS[0][0] - 12, 1480, B_BOTTOM + 8), "8a5a48 7b6a58 9c8a6c 5f6f74 86705f 6d4d46 a08f7c", "33424a", 0.45, False),
]
FLIGHTS = [
    {"Id": "dirigivel-de-goteira", "Name": "O dirigível de Goteira", "From": [1500, 460], "To": [1908, 500], "HeightM": 130, "Mps": 3, "Hours": [7, 11, 15, 18, 21], "Aboard": 9, "ServicePrice": 40, "ServiceDays": 60, "Workshop": 207, "MassKg": 9000, "Craft": "airship"},
    {"Id": "dirigivel-de-volta", "Name": "O dirigível da volta", "From": [1908, 330], "To": [1500, 460], "HeightM": 130, "Mps": 3, "Hours": [9, 13, 17, 20, 23], "Aboard": 9, "ServicePrice": 40, "ServiceDays": 60, "Workshop": 207, "MassKg": 9000, "Craft": "airship"},
    {"Id": "ponte-da-garoa", "Name": "O avião de Goteira", "From": [RUNWAY[0][0], AIR_Y], "To": [1976, 70], "HeightM": 180, "Mps": 70, "Hours": [7, 12, 20], "Aboard": 40, "ServicePrice": 40, "ServiceDays": 45, "Workshop": 207, "MassKg": 18000},
]


def clear(d):
    """Tira do mundo o que este programa pôs da última vez; o resto sai com o das gêmeas, que apaga tudo abaixo da linha delas."""
    ids = {str(k) for k in KINDS}
    gone = {m["Name"] for h in d["AuthoredHouseholds"] if h["Settlement"] in SLUGS for m in h["Members"]}
    d["Settlements"] = [q for q in d["Settlements"] if q["Name"] not in SLUGS]
    d["Cities"] = [q for q in d["Cities"] if q["Name"] not in [t[0] for t in TOWNS]]
    d["AuthoredHouseholds"] = [h for h in d["AuthoredHouseholds"] if h["Settlement"] not in SLUGS]
    d["CareerStart"] = [c for c in d["CareerStart"] if c["Member"] not in gone]
    for key in ("LocationType", "BuildingType"):
        d["Descriptors"][key] = [t for t in d["Descriptors"][key] if str(t["Id"]) not in ids]
    d["Presentation"]["highways"] = [h for h in d["Presentation"]["highways"] if h["name"] not in {q["name"] for q in highways}]
    for table in (d["Rooms"]["plans"], d["Furnishings"], d["Rooms"]["shapes"], d["Recipes"]):
        for k in [k for k in table if k.split("@")[0] in ids]:
            del table[k]
    d["CapacityByResourceLocation"] = {k: v for k, v in d["CapacityByResourceLocation"].items() if k.split(",")[1] not in ids}
    d["MarketLocationTypeIds"] = [k for k in d["MarketLocationTypeIds"] if str(k) not in ids]
    jobs = d["Careers"]
    jobs["careers"] = [c for c in jobs["careers"] if c["id"] not in people.JOBS]
    jobs["outsideSales"] = [c for c in jobs["outsideSales"] if c["career"] not in people.JOBS]
    jobs["publicServices"] = [c for c in jobs["publicServices"] if str(c["employerType"]) not in ids]
    d.pop("Organizations", None)
    d.pop("Owners", None)
    d["Climate"]["Weather"].pop("Places", None)
    d["Crime"]["Court"].pop("GuardPlaces", None)
    d["Presentation"].pop("districts", None)
    d["Packs"] = [k for k in d["Packs"] if k != PACK]
    d["Presentation"]["Lives"] = [v for v in d["Presentation"]["Lives"] if v["Id"] not in {k["Id"] for k in LIVES}]
    d["Emergencies"]["Flights"] = [f for f in d["Emergencies"]["Flights"] if f["Id"] not in {k["Id"] for k in FLIGHTS}]


def rain():
    """Goteira é a cidade da garoa: chove nela mais do que no resto do mapa. O retângulo cobre as ilhas e o que é dela em terra firme (a mansão), e anda com a cidade."""
    houses = [(b["X"], b["Y"]) for b in buildings if b["CityIndex"] == 0]
    edges = [i.box[:2] for i in ISLES] + [i.box[2:] for i in ISLES] + [(x - 16, y - 16) for x, y in houses] + [(x + 16, y + 16) for x, y in houses]
    (x0, x1), (y0, y1) = ((min(e[k] for e in edges), max(e[k] for e in edges)) for k in (0, 1))
    return {"X": x0, "Y": y0, "Width": x1 - x0, "Depth": y1 - y0, "WetDays": 1.6, "Rain": 1.9}


def put_in_the_world(d):
    first_job, first_city = len(d["Workplaces"]), len(d["Cities"])
    there = {m["Name"] for h in d["AuthoredHouseholds"] for m in h["Members"]}
    people.townsfolk(there)
    households.append({"Settlement": "goteira", "Members": people.MANSION, "Home": {"X": MANOR[0] + 4, "Y": MANOR[1], "Orientation": 0, "Width": 16, "Depth": 15, "Floors": 3}})
    homes(0, people.goteira)
    homes(1, people.blefaven)
    names = [m["Name"] for h in households for m in h["Members"]]
    twice = there & set(names) | {n for n in names if names.count(n) > 1}
    assert not twice, f"nome repetido no mundo: {sorted(twice)}"
    d["AuthoredHouseholds"] += households
    kinds = [{"Id": k, "Name": v[0]} for k, v in KINDS.items() if k != 270 and k not in FIRE]
    d["Descriptors"]["LocationType"] += [n for n in kinds if n["Id"] in WORKPLACE]
    d["Descriptors"]["BuildingType"] += kinds
    plans, things = d["Rooms"]["plans"], d["Furnishings"]
    for kind, (_, wide, deep, floors, source) in KINDS.items():
        if kind == 270 or kind in FIRE:
            continue
        d["Rooms"]["shapes"][str(kind)] = {"width": wide, "depth": deep, "floors": floors}
        for end in ("", "@each", "@up", "@top"):
            for table in (plans, things):
                if f"{source}{end}" in table:
                    table[f"{kind}{end}"] = table[f"{source}{end}"]
    for end, (rooms, inside) in HIDEOUT.items():
        plans[f"272{end}"], things[f"272{end}"] = rooms, inside
    asphalt = {"Street": "Asphalt", "Sidewalk": "Stone", "SidewalkWidth": 1}
    for (name, slug), ways in zip(TOWNS, streets):
        x, y = OPENS[slug]
        assert (x, y) in road, (slug, "o centro fica na rua: o motor só conhece a rua que se liga a ele")
        d["Settlements"].append({"Name": slug, "X": x, "Y": y, "Pavement": asphalt, "Streets": ways})
        d["Cities"].append({"Name": name, "X": x, "Y": y, "FoundedAtTick": 0, "Treasury": 4000000, "AggregatePool": {"Count": 0, "WealthSum": 0, "HealthSum": 0}})
    d["Workplaces"] += workplaces()
    d["Buildings"] += [b | {"CityIndex": b["CityIndex"] + first_city} for b in buildings if b["BuildingTypeId"] != 270]

    known = {c["id"]: c for c in json.loads((ROOT / "catalog" / "careers.json").read_text(encoding="utf-8"))["Careers"]["careers"]} | {c["id"]: c for c in d["Careers"]["careers"]}
    jobs, ladder = d["Careers"], {}
    for career, (base, kind, name, titles, markup) in people.JOBS.items():
        job = json.loads(twin.ONE(known[base])) | {"id": career, "name": name, "employerType": kind}
        if titles:
            job["levels"] = [level | {"title": him, "titleFemale": her} for level, (him, her) in zip(job["levels"], titles)]
        jobs["careers"].append(job)
        ladder[career] = job
        if markup:
            jobs["outsideSales"].append({"career": career, "markup": markup, "fundsShare": 0.02})
    everyone = {m["Name"]: m for h in households for m in h["Members"]}
    places = sorted(TABLE)
    ladder |= {c["id"]: c for c in json.loads((ROOT / "catalog" / "firefighters.json").read_text(encoding="utf-8"))["Careers"]["careers"]}
    lives = {m["Name"]: SLUGS.index(h["Settlement"]) for h in households for m in h["Members"]}
    for c in people.careers:
        job = ladder[c["Career"]]
        level = min(c["Level"], len(job["levels"]) - 1)
        if least := job["levels"][level].get("minSkill"):
            skills = everyone[c["Member"]].setdefault("Skills", {})
            skills[str(job["skillId"])] = max(skills.get(str(job["skillId"]), 0), least + 4)
        d["CareerStart"].append({"Member": c["Member"], "Career": c["Career"], "Level": level, "Employer": first_job + places.index(people.JOBS[c["Career"]][1] if c["Career"] in people.JOBS else next(k for k, city in FIRE.items() if city == lives[c["Member"]]))})
    d["Crime"]["Court"]["GuardPlaces"] = [201, 221]
    tills = d["Emergencies"]["Tills"]
    tills["Types"] = [t for t in tills["Types"] if t["LocationType"] not in (201, 221)] + [{"LocationType": k, "Days": 0, "Guard": True} for k in (201, 221)]
    d["Owners"] = [{"Member": who, "Workplace": first_job + places.index(kind), "Purse": coins} for who, kind, coins in people.OWNERS]
    for kind, price, ages in people.PUBLIC:
        jobs["publicServices"].append({"employerType": kind, "perPerson": price, "everyDays": 7, "keepDays": 360, "firstDay": 5, "minAgeYears": ages[0], "maxAgeYears": ages[1]})
    for k in MARKETS:
        d["MarketLocationTypeIds"].append(k)
        d["Recipes"][str(k)] = d["Recipes"]["5"]
        for a in (1, 2):
            d["CapacityByResourceLocation"][f"{a},{k}"] = 12000
    d["Organizations"] = {"Types": people.TYPES, "Founded": [{"Type": t, "Members": who, "Treasury": coins} | ({"Businesses": own} if own else {}) for t, who, coins, own in people.FAMILIES]}
    rows = [list(unfold(q)) for q in d["Cells"]["Rows"]]
    wide = d["Width"]
    rows += [["."] * wide for _ in range(BOTTOM - len(rows))]
    for y in range(OLD, BOTTOM):
        row = rows[y]
        for x in range(wide):
            c = (x, y)
            if c in paved:
                row[x] = "."
            elif y >= SOUTH:
                row[x] = "#" if c in wood else "=" if c in sown else "." if c in land else "~"
            elif c in land and c not in field_:
                row[x] = "."
    for x, y in road:  # o pé da ponte, no pedaço que já existia
        if y < OLD:
            rows[y][x] = "."
    d["Cells"]["Rows"] = d["Cells"]["Rows"][:OLD - 20] + [fold("".join(q)) for q in rows[OLD - 20:]]
    d["Height"] = BOTTOM
    d["Packs"].append(PACK)
    d["Presentation"]["Lives"] += LIVES
    d["Emergencies"]["Flights"] += FLIGHTS
    hit = paved | taken
    lost = [f for f in d["Presentation"]["fields"] if f["y"] >= OLD and any(c in hit for c in span(f["x"], f["y"], f["width"], f["depth"]))]
    d["Presentation"]["fields"] = [f for f in d["Presentation"]["fields"] if f not in lost] + fields
    d["Presentation"]["plots"] += plots
    if "Press" in d:  # #1566: cada cidade da noite tem o seu jornal: o de Goteira é sério e mal pago, o de Blefaven vive de escândalo
        d["Press"]["Outlets"] = [o for o in d["Press"]["Outlets"] if o["Id"] not in ("gazeta-goteira", "diario-blefe")] + [
            {"Id": "gazeta-goteira", "Name": "Gazeta de Goteira", "Style": "somber", "Career": "gazeta-goteira", "Channels": ["paper", "tv", "computer", "phone"], "Hour": 6, "Slots": 5, "PerStaff": 1, "Price": 2, "Readers": 0.5, "AwayReaders": 0.1, "Sensation": 0.45, "TipPay": 80, "Look": {"Paper": {"Back": "b4b2ab", "Ink": "14120f", "Name": "080706"}, "Screen": {"Back": "17171a", "Ink": "d9d5cc", "Name": "efe9da"}, "Serif": True, "Heavy": True, "Rule": "double", "Motto": "O que a noite esconde, a manhã conta", "MottoEn": "What the night hides, the morning tells"}},
            {"Id": "diario-blefe", "Name": "Diário do Blefe", "Career": "diario-blefaven", "Channels": ["paper", "phone"], "Hour": 7, "Slots": 3, "PerStaff": 1, "Price": 1, "Readers": 0.5, "AwayReaders": 0.06, "Sensation": 0.7, "TipPay": 110, "Look": {"Paper": {"Back": "efd98f", "Ink": "33240b", "Name": "8a1c12"}, "Screen": {"Back": "f3e2a6", "Ink": "33240b", "Name": "8a1c12"}, "Heavy": True, "Motto": "Uma moeda, todos os escândalos", "MottoEn": "One coin, every scandal"}}]
    d["CityLayout"]["Streets"]["ClearAreas"] = [[p["x"], p["y"], p["width"], p["depth"]] for p in d["Presentation"]["plots"]] + no_wild()  # o mato não nasce na quadra
    d["Presentation"]["districts"] = DISTRICTS
    d["Climate"]["Weather"]["Places"] = [rain()]
    d["Presentation"]["highways"] += highways
    shops.put_in_the_world(d, first_city, KINDS, SLUGS)


def main():
    before = BASE.read_text(encoding="utf-8")
    world = json.loads(before)
    clear(world)
    shops.clear(world)
    twin.put_in_the_world(world)
    put_in_the_world(world)
    done = twin.write(before, world)
    if "--check" in sys.argv:  # o arquivo do repositório é mesmo o que este programa escreve
        sys.exit(0 if before == done else f"{BASE.name} está diferente do que scripts/twin_cities.py escreve")
    BASE.write_text(done, encoding="utf-8")
    print(BASE.name, len(done) // 1024, "KB,", world["Width"] * world["Height"], "células;", len(buildings), "prédios e", sum(len(h["Members"]) for h in households), "pessoas nas cidades do vigilante")
