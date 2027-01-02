#!/usr/bin/env python3
"""#1505: as cidades gêmeas do velocista (Centrolândia e Pedra-Chave), cada uma numa margem do Rio Ponteiro.

Põe as duas ao sul do mapa de `scenarios/periods/campina-do-poente.json`, o mundo que junta as cidades dos heróis (#1503), ligadas por rodovia a Megalópolis e à
Miudópolis. Só escreve dado: o motor não conhece nenhuma delas. O que já está no arquivo não muda de lugar; o que este programa pôs antes é trocado inteiro.
Mesma lista, mesmo arquivo: o sorteio é semeado. Rode de novo depois de mudar qualquer tabela: `python3 scripts/twin_cities.py`.
Daqui até `put_in_the_world`, as coordenadas são as do pedaço: o mundo soma `DY` ao y.
"""
import json
import math
import random
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "scenarios"
BASE = ROOT / "periods" / "campina-do-poente.json"
SEED = 1505
W, H = 1660, 268
DY = 220  # onde o pedaço começa no mapa do mundo; acima disto, 204 linhas são das cidades que já estavam lá
OLD = 204
ONE = lambda o: json.dumps(o, ensure_ascii=False)

# id: (nome, largura, fundo, andares, de que tipo do mundo-modelo vêm os cômodos e a mobília)
KINDS = {
    # onde se trabalha (o número é o do emprego)
    2: ("Centro Administrativo", 14, 11, 6, 41), 3: ("Colégio Ponte Nova", 22, 13, 3, 3), 4: ("Móveis Duas Margens", 13, 9, 2, 4), 5: ("Mercado Central", 20, 12, 2, 27),
    8: ("Café Tremelique", 10, 7, 2, 62), 9: ("Restaurante do Cais", 12, 8, 2, 50), 25: ("Laboratórios A.S.T.R.O.", 24, 20, 5, 25), 26: ("Centrolândia Já", 13, 12, 10, 26),
    27: ("Mercado da Ladeira", 11, 9, 2, 27), 28: ("Mercado dos Operários", 11, 9, 2, 27), 30: ("Quartel dos bombeiros", 10, 5, 1, 30), 31: ("Central de Polícia de Centrolândia", 20, 13, 5, 43),
    33: ("Hospital das Duas Margens", 22, 14, 8, 40),
    # o centro de Centrolândia
    100: ("Museu do Lampejo", 24, 14, 3, 45), 101: ("Prefeitura de Centrolândia", 22, 13, 5, 41), 102: ("Tribunal das Margens", 20, 13, 4, 41), 103: ("Banco Ponteiro", 13, 13, 9, 38),
    104: ("Teatro Ampulheta", 14, 13, 3, 42), 105: ("Biblioteca do Rio", 14, 12, 3, 44), 106: ("Hotel Meio-Dia", 12, 13, 14, 39), 107: ("Torre Zênite", 13, 13, 18, 56),
    108: ("Edifício Solstício", 12, 13, 15, 33), 109: ("Edifício Equador", 13, 12, 12, 34), 110: ("Prédio de escritórios", 13, 12, 8, 35), 111: ("Prédio de apartamentos", 11, 12, 6, 36),
    112: ("Sobrado da rua larga", 12, 9, 4, 37), 113: ("Galeria de lojas", 13, 9, 3, 48), 114: ("Cinema Relâmpago", 11, 9, 2, 49), 115: ("Padaria da Esquina", 7, 6, 2, 51),
    116: ("Farmácia Boa Hora", 7, 6, 2, 52), 117: ("Loja de roupas", 8, 6, 2, 60), 118: ("Restaurante Massa Fina", 9, 6, 2, 50), 119: ("Lanchonete Passo Largo", 9, 6, 1, 62),
    120: ("Oficina mecânica", 9, 6, 1, 53), 121: ("Estação das Margens", 22, 10, 2, 46), 122: ("Universidade do Meridiano", 24, 14, 5, 47), 123: ("Estádio das Duas Margens", 24, 20, 3, 91),
    124: ("Centro de treino da pista", 14, 12, 2, 91), 125: ("Casa geminada", 6, 6, 2, 68), 126: ("Vila de casas", 13, 6, 2, 69), 127: ("Casa da ladeira", 7, 6, 2, 68),
    128: ("Igreja do Relógio", 9, 13, 3, 73), 129: ("Escola Primeiro Passo", 14, 10, 2, 59), 130: ("Clínica da Ladeira", 10, 8, 2, 71), 131: ("Arquibancada da pista", 24, 5, 2, 91), 132: ("Quiosque do cais", 5, 4, 1, 62),
    133: ("Clube de remo", 13, 8, 2, 91), 134: ("Mirante do Ponteiro", 6, 6, 5, 83),
    # a margem operária
    140: ("Montadora Andorinha", 28, 20, 2, 87), 141: ("Siderúrgica Pedra-Chave", 26, 18, 3, 87), 142: ("Usina do Rio", 20, 14, 4, 87), 143: ("Armazém do cais", 16, 10, 2, 54),
    144: ("Galpão da fábrica", 16, 12, 1, 88), 145: ("Conjunto dos operários", 13, 8, 7, 57), 146: ("Bar do Zinco", 9, 6, 2, 50), 147: ("Sindicato dos Metalúrgicos", 13, 9, 3, 41),
    148: ("Prefeitura de Pedra-Chave", 14, 11, 4, 41), 149: ("Delegacia de Pedra-Chave", 12, 9, 3, 43), 150: ("Fábrica de espelhos", 16, 12, 2, 87), 151: ("Loja de brinquedos Pirueta", 9, 7, 2, 60),
    152: ("Câmara fria do porto", 14, 10, 1, 88), 153: ("Depósito de trens", 24, 10, 1, 54),
    # em volta
    160: ("Terminal do aeroporto", 28, 12, 2, 46), 161: ("Torre de controle", 5, 5, 8, 83), 162: ("Hangar", 18, 16, 1, 88), 163: ("Penitenciária Ferro Alto", 28, 20, 4, 43),
    164: ("Torre de vigia", 4, 4, 3, 83), 165: ("Posto da rodovia", 8, 5, 1, 61), 166: ("Lanchonete da estrada", 9, 6, 1, 62), 167: ("Pousada do Trevo", 12, 7, 2, 63),
    168: ("Casa de sítio", 8, 7, 1, 66), 169: ("Celeiro", 8, 10, 2, 65), 170: ("Silo de grãos", 5, 5, 3, 84), 171: ("Observatório do clima", 9, 9, 2, 44),
}
WORKPLACE = (2, 3, 4, 5, 8, 9, 25, 26, 27, 28, 30, 31, 33, 140, 141, 146, 148, 149, 150, 151)

rng = random.Random(SEED)
paved, taken, walk = set(), set(), set()  # o que já é rua, o que já tem dono, a calçada
buildings, works, lots, fields = [], {}, [], []


def span(x, y, w, d):
    return ((a, b) for a in range(x, x + w) for b in range(y, y + d))


# ---------- o rio e as ruas
BANK = 14  # meia largura do rio, em células


def line(widths, start, broad=()):
    """Onde começa cada rua de uma malha de quadras destas larguras; as de `broad` são avenidas (#214), com uma célula de calçada a mais de cada lado."""
    out = [start]
    for i, w in enumerate(widths):
        out.append(out[-1] + (9 if i in broad else 4) + w + (i + 1 in broad))
    return out


def road(i, broad):
    """A largura da rua i, e o tipo dela quando é avenida."""
    return (8, {"Kind": "Avenue"}) if i in broad else (4, {})


A_COLS, A_X = [16, 16, 16, 24, 16, 16, 16, 26, 16, 16, 26, 16, 16, 16], 440
B_COLS = [16, 16, 24, 16, 16, 30, 16, 16]
ROWS, Y0 = [16, 16, 16, 22, 16, 22, 16, 16, 16, 22, 16], 6
MAIN = 5  # a rua que vira avenida, ponte central e rodovia
BROAD = {"a": (8,), "b": (), "row": (MAIN,)}  # quais ruas de cada cidade são avenida
ax, ys = line(A_COLS, A_X, BROAD["a"]), line(ROWS, Y0, BROAD["row"])
A_END = ax[-1] + 4
RIVER = A_END + BANK + 24
bx = line(B_COLS, RIVER + BANK + 22, BROAD["b"])
B_END, BOTTOM = bx[-1] + 4, ys[-1] + 4
BRIDGES = (1, 3, MAIN, 7, 10)


def river(y):
    return RIVER + 11 * math.sin(y * 0.024 + 0.5) + 3 * math.sin(y * 0.08)


def quay(side):
    """A via beira-rio, que acompanha a margem."""
    return [[round(river(y) + side * (BANK + 5), 2), y] for y in range(Y0, BOTTOM + 1, 4)]


streets_a = [{"X": x, "Y": Y0, "Width": wide, "Depth": BOTTOM - Y0, **kind} for i, x in enumerate(ax) for wide, kind in [road(i, BROAD["a"])]] + [{"Path": quay(-1), "Width": 4}]
streets_b = [{"X": x, "Y": Y0, "Width": wide, "Depth": BOTTOM - Y0, **kind} for i, x in enumerate(bx) for wide, kind in [road(i, BROAD["b"])]] + [{"Path": quay(1), "Width": 4}]
for i, y in enumerate(ys):
    deep, kind = road(i, BROAD["row"])
    if i in BRIDGES:
        streets_a.append({"X": ax[0], "Y": y, "Width": B_END - ax[0], "Depth": deep, **kind})
    else:
        streets_a.append({"X": ax[0], "Y": y, "Width": int(river(y)) - BANK - 4 - ax[0], "Depth": 4})
        left = int(river(y)) + BANK + 5
        streets_b.append({"X": left, "Y": y, "Width": B_END - left, "Depth": 4})
PLAZA = ("a", 7, 5)  # a praça do Relógio de Sol, no meio do centro cívico
DIAGONAL = [[ax[7] + 2, ys[6] + 2], [ax[1] + 2, ys[10] + 2]]  # a avenida do Raio desce do centro para o sul
ROAD_Y = ys[MAIN] + 4


def ease(x0, y0, x1, y1):
    n = max(4, int((x1 - x0) / 5))
    return [[round(x0 + (x1 - x0) * k / n, 2), round(y0 + (y1 - y0) * (k / n - math.sin(2 * math.pi * k / n) / (2 * math.pi)), 2)] for k in range(1, n + 1)]


WEST = [[2, 158], [70, 158]] + ease(70, 158, 240, 124) + ease(240, 124, 410, ROAD_Y) + [[ax[0] + 1, ROAD_Y]]
EAST = [[B_END - 1, ROAD_Y], [B_END + 30, ROAD_Y]] + ease(B_END + 30, ROAD_Y, B_END + 190, 150) + ease(B_END + 190, 150, 1430, 112) + [[1540, 112]] + \
       [[round(1540 + 92 * math.sin(a), 2), round(20 + 92 * math.cos(a), 2)] for a in (math.pi * k / 24 for k in range(1, 13))] + [[1632, OLD - 8 - DY]]
# a estrada que desce de Miudópolis e encontra a rodovia do oeste
DOWN = [[120, 153 - DY]] + [[round(77 + 43 * math.cos(math.pi * k / 20) , 2), round(-43 + 43 * math.sin(math.pi * k / 20), 2)] for k in range(1, 11)] + \
       [[round(77 - 43 * math.sin(math.pi * k / 20), 2), round(43 - 43 * math.cos(math.pi * k / 20), 2)] for k in range(1, 11)] + [[34, 158]]


def way_y(x, way):
    for (a, b), (c, d) in zip(way, way[1:]):
        if a <= x <= c:
            return b + (d - b) * (x - a) / (c - a) if c > a else b
    return way[0][1] if x < way[0][0] else way[-1][1]


def path_cells(path, width):
    half, out = width / 2, set()
    for (x0, y0), (x1, y1) in zip(path, path[1:]):
        dx, dy = x1 - x0, y1 - y0
        sq = dx * dx + dy * dy
        for x in range(int(min(x0, x1) - half) - 1, int(max(x0, x1) + half) + 2):
            for y in range(int(min(y0, y1) - half) - 1, int(max(y0, y1) + half) + 2):
                px, py = x + .5 - x0, y + .5 - y0
                t = min(1, max(0, (px * dx + py * dy) / sq)) if sq else 0
                if (px - dx * t) ** 2 + (py - dy * t) ** 2 <= half * half and 0 <= x < W and -DY <= y < H:
                    out.add((x, y))
    return out


# o aeroporto: a pista de pouso, a de manobra, as ligações e a rua que sobe da rodovia
AIR = (60, 20)
RUNWAY = [[AIR[0], AIR[1] + 5], [AIR[0] + 300, AIR[1] + 5]]
TAXI = [[AIR[0], AIR[1] + 24], [AIR[0] + 300, AIR[1] + 24]]
LINKS = [[[AIR[0] + x, AIR[1] + 5], [AIR[0] + x, AIR[1] + 24]] for x in (3, 150, 297)]
AIR_ROAD = {"X": AIR[0] + 246, "Y": AIR[1] + 52, "Width": 4, "Depth": int(way_y(AIR[0] + 248, WEST)) - AIR[1] - 52}
AIR_FRONT = {"X": AIR[0] + 80, "Y": AIR[1] + 52, "Width": 170, "Depth": 4}
# a pista de atletismo no tamanho de verdade: 400 m na raia de dentro
TRACK = (300, 206)  # o meio do gramado
TR, TS = 24.3, 28.1  # raio das curvas e meia reta, em células
OVAL = [[TRACK[0] - TS + k * TS / 2, TRACK[1] - TR] for k in range(5)] + \
       [[round(TRACK[0] + TS + TR * math.sin(a), 2), round(TRACK[1] - TR * math.cos(a), 2)] for a in (math.pi * k / 16 for k in range(1, 17))] + \
       [[TRACK[0] + TS - k * TS / 2, TRACK[1] + TR] for k in range(1, 5)] + \
       [[round(TRACK[0] - TS - TR * math.sin(a), 2), round(TRACK[1] + TR * math.cos(a), 2)] for a in (math.pi * k / 16 for k in range(1, 17))]
TRACK_ROAD = {"X": TRACK[0] + 66, "Y": int(way_y(TRACK[0] + 68, WEST)), "Width": 4, "Depth": 242 - int(way_y(TRACK[0] + 68, WEST))}
TRACK_FRONT = {"X": TRACK[0] + 66, "Y": ys[10], "Width": ax[0] - TRACK[0] - 66, "Depth": 4}
# o presídio, longe da margem operária
PRISON = (B_END + 190, 40)
PRISON_ROAD = {"X": PRISON[0] + 12, "Y": PRISON[1] + 30, "Width": 4, "Depth": int(way_y(PRISON[0] + 14, EAST)) - PRISON[1] - 30}
PRISON_YARD = {"X": PRISON[0] - 10, "Y": PRISON[1] + 26, "Width": 48, "Depth": 4}
streets_a += [{"Path": DIAGONAL, "Width": 6}, {"Path": WEST, "Width": 10}, {"Path": RUNWAY, "Width": 10}, {"Path": TAXI, "Width": 6}] + [{"Path": k, "Width": 6} for k in LINKS]
streets_a += [{"Path": DOWN, "Width": 6}, AIR_ROAD, AIR_FRONT, {"Path": OVAL, "Width": 7}, TRACK_ROAD, TRACK_FRONT]
streets_b += [{"Path": EAST, "Width": 10}, PRISON_ROAD, PRISON_YARD]
# o trem-bala: sai do aeroporto, cruza as duas cidades por cima da rua da estação, salta o rio e sobe até a avenida do norte de Megalópolis
streets_a.append({"X": 248, "Y": AIR[1] + 56, "Width": 4, "Depth": int(way_y(250, WEST)) - AIR[1] - 56})
LINE_Y, TURN, INTO, NORTH = ys[7] + 2, 1600, 30, 92 - DY  # NORTH: o meio da avenida do norte


def round_(cx, cy, r, a, b):
    return [[round(cx + r * math.cos(math.radians(a + (b - a) * k / 12)), 2), round(cy + r * math.sin(math.radians(a + (b - a) * k / 12)), 2)] for k in range(1, 13)]


RAIL = [[215, 96], [245, 96]] + ease(245, 96, 365, LINE_Y) + [[1020, LINE_Y]] + ease(1020, LINE_Y, 1130, 178) + [[TURN - 70, 178]] + round_(TURN - 70, 108, 70, 90, 0) + [[TURN, INTO + NORTH]] + \
    round_(TURN + INTO, INTO + NORTH, INTO, 180, 270) + [[1882, NORTH]]
STOPS = [("Aeroporto", 250, 94, 6.4), ("Centrolândia", 676, LINE_Y + 2, 6.4), ("Pedra-Chave", 896, LINE_Y + 2, 6.4), ("Megalópolis", 1866, NORTH + 5, 8.2)]
under = {c for _, x, y, _ in STOPS[1:3] for c in span(x - 29, y - 7, 58, 10)}
taken |= under  # a plataforma passa por cima: ali não há fachada


def cells_of(q):
    return path_cells(q["Path"], q["Width"]) if "Path" in q else set(span(q["X"], q["Y"], q["Width"], q["Depth"]))


def edge(q):
    """A rua com a calçada dela: uma célula, e duas na avenida."""
    side = range(-2, 3) if "Kind" in q else range(-1, 2)
    return {(x + a, y + b) for x, y in cells_of(q) for a in side for b in side}


def pave(q):
    paved.update(cells_of(q))
    walk.update(edge(q))


# o passeio de pedra entre a via beira-rio e a água
PIER = BANK + 1.6
tops = [Y0] + [ys[i] + road(i, BROAD["row"])[0] + 2 for i in BRIDGES]
for top, end in zip(tops, [ys[i] - 2 for i in BRIDGES] + [BOTTOM]):  # para no meio-fio das pontes: por cima da rua, a pista viraria calçadão
    for streets, side in ((streets_a, -1), (streets_b, 1)):
        streets.append({"Path": [[round(river(y) + side * PIER, 2), y] for y in [*range(top, end, 4), end]], "Width": 3, "Surface": "Stone"})
for q in streets_a + streets_b:
    pave(q)
water = {(x, y) for y in range(H) for x in range(RIVER - 40, RIVER + 40) if abs(x + .5 - river(y)) < BANK}


def creek(x):  # o riacho das lavouras, que a rodovia do oeste cruza de ponte
    return 196 + 7 * math.sin(x * .021) + 2 * math.sin(x * .09)


water |= {(x, y) for x in range(0, 232) for y in range(150, 240) if abs(y - creek(x)) < 2.6}
def wide(y):  # o rio largo que já passa a oeste de Megalópolis segue para o sul
    return 1240 + 26 * math.sin((y + 196) * .028 + 1)


water |= {(x, y) for y in range(OLD - DY, H) for x in range(1200, 1280) if abs(x - wide(y)) < 8}
water |= {(x, y) for y in range(OLD - DY, 0) for x in range(320, RIVER + 30) if abs(y + 8 - 1.5 * math.sin(x * .05)) < 5 and x < river(y) + BANK}  # o ribeirão do campo vira canal e enche o Ponteiro
water |= {(x, y) for y in range(OLD - DY, 0) for x in range(RIVER - 40, RIVER + 40) if abs(x + .5 - river(y)) < BANK and y > -8}
water |= {(x, y) for y in range(0, H) for x in range(1560, W) if y > 40 and x > 1652 + 5 * math.sin(y * .07)}  # a baía
water |= {(x, y) for x in range(1180, 1340) for y in range(170, 250) if ((x - 1262) / 52) ** 2 + ((y - 214) / 21) ** 2 < 1 + .14 * math.sin(x * .3)}


# ---------- pôr prédio no chão
def free(x, y, w, d, gap=1):
    if x < 1 or y < 1 or x + w > W - 1 or y + d > H - 1:
        return False
    return not any(c in walk or c in taken or c in water for c in span(x, y, w, d)) and not any(c in taken for c in span(x - gap, y - gap, w + 2 * gap, d + 2 * gap))


def put(kind, x, y, turn=0, city=0, gap=1):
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


def must(kind, x, y, turn=0, city=0, gap=1):
    assert put(kind, x, y, turn, city, gap), f"{KINDS[kind][0]} não cabe em {x},{y}"


class Quarter:
    """Uma quadra: o chão entre quatro ruas. A calçada come uma célula de cada lado."""

    def __init__(self, side, c, r):
        xs, cols = (ax, A_COLS) if side == "a" else (bx, B_COLS)
        self.c, self.r, self.city = c, r, 0 if side == "a" else 1
        self.x, self.y, self.w, self.d = xs[c] + 5 + 5 * (c in BROAD[side]), ys[r] + 5 + 5 * (r in BROAD["row"]), cols[c] - 2, ROWS[r] - 2

    def middle(self, kind, turn=0):
        """O prédio sozinho na quadra, no meio, encostado na rua para onde olha."""
        _, w, d, _, _ = KINDS[kind]
        w, d = (w, d) if turn in (0, 180) else (d, w)
        x, y = self.x + (self.w - w) // 2, self.y + (self.d - d) // 2
        x, y = {0: (x, self.y + self.d - d), 180: (x, self.y), 90: (self.x, y), 270: (self.x + self.w - w, y)}[turn]
        return put(kind, x, y, turn, self.city)

    def faces(self, north, south):
        """Uma fila de prédios de frente para a rua de cima e outra para a de baixo, encostados como numa rua de comércio."""
        for row, turn in ((south, 0), (north, 180)):
            x = self.x
            for kind in row:
                _, w, d, _, _ = KINDS[kind]
                if x + w > self.x + self.w:
                    continue
                if put(kind, x, self.y if turn == 180 else self.y + self.d - d, turn, self.city, 0):
                    x += w

    def houses(self, kinds, lot=7):
        """Casas de família, cada uma com o seu pedaço de quintal atrás. Devolve-as como lotes: quem mora ali vem da lista de moradores."""
        for turn in (180, 0):
            for x in range(self.x, self.x + self.w - lot + 1, lot):
                kind = kinds[rng.randrange(len(kinds))]
                _, w, d, floors, _ = KINDS[kind]
                y = self.y if turn == 180 else self.y + self.d - d
                if free(x, y, w, d, 0):
                    taken.update(span(x, y, w, d))
                    lots.append({"kind": kind, "city": self.city, "X": x, "Y": y, "Orientation": turn, "Width": w, "Depth": d, "Floors": floors})


Q = {(s, c, r): Quarter(s, c, r) for s, cols in (("a", A_COLS), ("b", B_COLS)) for c in range(len(cols)) for r in range(len(ROWS))}
PARKS = {PLAZA, ("a", 10, 3), ("a", 3, 1), ("a", 12, 8), ("b", 2, 3), ("b", 0, 7)}
used = set(PARKS)


def landmark(key, kind, turn=0):
    used.add(key)
    assert Q[key].middle(kind, turn), f"{KINDS[kind][0]} não cabe na quadra {key}"


for key, kind, turn in (
        # o centro cívico, em volta da praça
        (("a", 7, 4), 101, 0), (("a", 7, 6), 100, 180), (("a", 8, 5), 102, 90), (("a", 6, 5), 31, 270), (("a", 8, 4), 26, 0), (("a", 6, 4), 103, 0), (("a", 8, 6), 105, 180),
        (("a", 7, 3), 122, 0), (("a", 6, 3), 104, 270), (("a", 5, 5), 106, 0), (("a", 9, 4), 107, 0), (("a", 9, 5), 108, 90), (("a", 5, 4), 109, 0),
        # o laboratório, o hospital, o mercado, a estação e a escola
        (("a", 10, 5), 25, 0), (("a", 10, 9), 123, 180), (("a", 3, 3), 33, 0), (("a", 3, 5), 5, 180), (("a", 10, 7), 121, 0), (("a", 3, 7), 3, 180), (("a", 12, 4), 30, 0),
        (("a", 9, 2), 128, 0), (("a", 1, 3), 129, 0), (("a", 1, 7), 130, 0), (("a", 4, 4), 2, 0), (("a", 4, 5), 4, 180),
        # a margem operária
        (("b", 5, 3), 140, 0), (("b", 5, 5), 141, 180), (("b", 2, 5), 142, 180), (("b", 3, 4), 148, 0), (("b", 3, 5), 149, 180), (("b", 5, 7), 150, 180), (("b", 4, 4), 147, 0),
        (("b", 5, 9), 153, 180), (("b", 2, 9), 144, 180), (("b", 7, 5), 144, 90), (("b", 7, 3), 144, 90), (("b", 0, 9), 152, 180), (("b", 0, 3), 143, 90)):
    landmark(key, kind, turn)

SHOPS = [115, 116, 117, 114, 118, 119, 113, 112]
TOWERS = [110, 107, 108, 109, 110, 111, 103]
special_a = [8, 9, 27]  # o café, o restaurante e o mercado em que alguém trabalha
special_b = [28, 151, 146]


def shops(width):
    """Uma fila de lojas que enche a frente da quadra, sem repetir a vizinha."""
    row, left = [], width
    while True:
        fit = [k for k in SHOPS if KINDS[k][1] <= left and k not in row[-2:]]
        if not fit:
            return row
        row.append(fit[rng.randrange(len(fit))])
        left -= KINDS[row[-1]][1]


for key, q in Q.items():
    if key in used:
        continue
    side, c, r = key
    if side == "a":
        far = max(abs(c - 7.2) / 1.25, abs(r - 4.6))
        if far < 1.9 or (c == 13 and r in (3, 4, 5, 6)):  # o centro: torre sozinha na quadra
            q.middle(TOWERS[(c * 3 + r * 5) % len(TOWERS)], 0 if r % 2 else 180)
        elif far < 3.3 or c == 13:  # a rua larga: loja embaixo, casa em cima
            north, south = shops(q.w), shops(q.w)
            if special_a and c >= 8:
                south = [special_a.pop(0)] + south
            q.faces(north, south)
        elif (c + r) % 5 == 0:
            q.middle(111, 0)
        else:
            q.houses([125, 125, 127])
    else:
        if c >= 5:  # o lado das fábricas
            q.middle(144, 0 if r % 2 else 180) if c == 5 else q.middle(152, 0 if r % 2 else 180)
        elif r in (4, 5, 6) or c == 1 and r == 2:
            row = [special_b.pop(0)] if special_b else [120]
            q.faces(shops(q.w), row + shops(q.w))
        elif (c * 2 + r) % 3 == 0:
            q.middle(145, 0)
        else:
            q.houses([125, 127])
assert not special_a and not special_b, (special_a, special_b)

# a beira do rio: restaurantes, quiosques, o clube de remo e o mirante, de frente para a água
RIVERSIDE = {"a": [118, 132, 133, 119, 134, 132, 118, 9999, 132, 119, 118], "b": [143, 132, 152, 118, 134, 119, 133, 132, 143, 132, 118]}
for side, kinds in RIVERSIDE.items():
    for row, kind in enumerate(kinds):
        if kind not in KINDS:
            continue
        _, w, d, _, _ = KINDS[kind]
        y = ys[row] + 5 + (ROWS[row] - 2 - w) // 2
        shore = [river(k) for k in range(y, y + w)]
        x = int(min(shore)) - BANK - 9 - d if side == "a" else int(max(shore)) + BANK + 9
        put(kind, x, y, 270 if side == "a" else 90, 0 if side == "a" else 1)
# a última fila de casas, depois da rua de baixo: a cidade não acaba de repente
for cols, city in ((ax, 0), (bx, 1)):
    for i, x in enumerate(cols[:-1]):
        put((126, 145, 126, 143, 126)[i % 5] if city else (126, 126, 111, 126, 129)[i % 5], x + 6, BOTTOM + 1, 180, city)

# o centro não tem capim: o que sobra da quadra do prédio sozinho é calçadão
for (side, c, r), q in Q.items():
    own = [b for b in [*buildings, *({"BuildingTypeId": k, **v} for k, v in works.items())] if q.x <= b["X"] < q.x + q.w and q.y <= b["Y"] < q.y + q.d]
    civic = (side, c, r) == PLAZA
    if civic or len(own) == 1 and (side == "b" and c >= 2 and r in (3, 4, 5) or side == "a" and max(abs(c - 7.2) / 1.25, abs(r - 4.6)) < 2.6):
        (streets_a if side == "a" else streets_b).append({"X": q.x, "Y": q.y, "Width": q.w, "Depth": q.d, "Surface": "Stone"})

# em volta: aeroporto, pista de atletismo, presídio, posto da rodovia
must(160, AIR[0] + 150, AIR[1] + 36, 0)
must(161, AIR[0] + 132, AIR[1] + 40, 0)
must(162, AIR[0] + 40, AIR[1] + 30, 180)
must(162, AIR[0] + 64, AIR[1] + 30, 180)
must(162, AIR[0] + 88, AIR[1] + 30, 180)
must(131, TRACK[0] - 12, TRACK[1] - 38, 0)
must(124, TRACK[0] + 72, TRACK[1] - 30, 90)
must(163, PRISON[0], PRISON[1], 0, 1)
for x, y in ((-10, -8), (34, -8), (-10, 16), (34, 16)):
    must(164, PRISON[0] + x, PRISON[1] + y, 0, 1)


def beside(kind, x, way, side, back=8, city=0):
    """Um prédio à beira da rodovia, com a entrada dele."""
    _, w, d, _, _ = KINDS[kind]
    y = int(way_y(x + w / 2, way))
    top = y - 5 - back - d if side < 0 else y + 5 + back
    if not free(x - 1, top - 1, w + 2, d + 2):
        return None
    assert put(kind, x, top, 0 if side < 0 else 180, city), (kind, x)
    lane = {"X": x + w // 2 - 1, "Y": top + d if side < 0 else y, "Width": 3, "Depth": back + 5, "Surface": "Dirt" if kind == 168 else None}
    lane = {k: v for k, v in lane.items() if v}
    (streets_a if city == 0 else streets_b).append(lane)
    pave(lane) if kind != 168 else paved.update(cells_of(lane))
    return top


taken |= path_cells(RAIL, 5) - walk  # ninguém constrói embaixo do trilho
for x, kind in ((372, 165), (388, 166), (352, 167)):
    assert beside(kind, x, WEST, 1, 6) is not None, kind
for x, kind in ((B_END + 60, 165), (B_END + 76, 166)):
    assert beside(kind, x, EAST, 1, 7, 1) is not None, kind
must(171, 24, 226)

# ---------- o campo
CROPS = ["corn", "grain", "soy", "sunflower", "hay", "corn", "soy"]
for way, xs, city in ((WEST, range(20, 330, 78), 0), (EAST, range(B_END + 110, 1480, 74), 1)):
    for i, x in enumerate(xs):
        for side in (-1, 1):
            at = x + (34 if side > 0 else 0)
            if (top := beside(168, at, way, side, 9, city)) is None:
                continue
            put(169, at + 13, top - 1, 0 if side < 0 else 180, city)
            put(170, at + 23, top + 1, 0, city)
keep = {(x + a, y + b) for x, y in taken for a in range(-3, 4) for b in range(-3, 4)}
town = [(A_X - 4, 0, B_END + 4, H), (AIR[0] - 6, AIR[1] - 6, AIR[0] + 310, AIR[1] + 50), (TRACK[0] - 62, TRACK[1] - 44, A_X, H), (PRISON[0] - 14, PRISON[1] - 12, PRISON[0] + 42, PRISON[1] + 30)]
inside = lambda x, y: any(a <= x < c and b <= y < d for a, b, c, d in town)


def good(x, y, w, d):
    return not any(c in walk or c in keep or c in water or c in paved or inside(*c) for c in span(x, y, w, d))


def tract(x0, y0, x1, y1):
    """Reparte um pedaço de campo em talhões; entre um e outro sobra a passagem do trator."""
    y = y0
    while y < y1 - 10:
        d = rng.randint(14, 22)
        x = x0 + rng.randint(0, 6)
        while x < x1 - 12:
            w = rng.randint(22, 42)
            for cut in (0, 6, 12, 18):
                if w - cut >= 14 and y + d < H - 1 and x + w - cut < x1 and good(x, y, w - cut, d):
                    fields.append({"crop": CROPS[rng.randrange(len(CROPS))], "x": x, "y": y, "width": w - cut, "depth": d, "along": "xy"[rng.randrange(2)], "soil": 2})
                    break
            x += w + 2
        y += d + 2


tract(2, 2, A_X - 6, H - 2)
tract(B_END + 8, 2, 1640, H - 2)
field = {c for f in fields for c in span(f["x"], f["y"], f["width"], f["depth"])}
wood = set()
for _ in range(190):
    x, y, r = rng.randrange(W), rng.randrange(H), rng.randint(4, 12)
    wood |= {(a, b) for a in range(x - r, x + r + 1) for b in range(y - r, y + r + 1)
             if b >= OLD - DY + 12 and (a - x) ** 2 + ((b - y) * 1.3) ** 2 < r * r * (.7 + .3 * math.sin(a * 1.3 + b)) and not inside(a, b)}
wood -= field | walk | keep | paved | path_cells(RAIL, 9)  # nenhuma copa no caminho do trem


def rows():
    for y in range(OLD - DY, H):
        row = "".join("." if (x, y) in paved else "~" if (x, y) in water else "=" if (x, y) in field else "#" if (x, y) in wood else "." for x in range(W))
        yield row



# ---------- os terrenos sem prédio: praça, jardim, estacionamento, quadra, parquinho, horta, pátio e obra
PX, PY = Q[PLAZA].x + 12, ys[PLAZA[2] + 1] - 6
plots = [{"kind": "sundial", "x": PX - 5, "y": PY - 13, "width": 11, "depth": 11}]
kerb = {c for q in streets_a + streets_b if q.get("Surface") != "Stone" for c in edge(q)}
built = (taken - under) | set(span(PX - 7, PY - 14, 15, 20))


def leftovers(x0, y0, x1, y1, least=4, shut=None):
    """Os maiores retângulos livres de uma quadra, do maior para o menor."""
    shut = shut or (lambda c: c in kerb or c in built or c in water)
    open_ = {c for c in span(x0, y0, x1 - x0, y1 - y0) if not shut(c)}
    while True:
        best, tall = None, dict.fromkeys(range(x0, x1), 0)
        for y in range(y0, y1):
            for x in range(x0, x1):
                tall[x] = tall[x] + 1 if (x, y) in open_ else 0
            for x in range(x0, x1):
                low = 99
                for k in range(x, x1):
                    low = min(low, tall[k])
                    if low < least:
                        break
                    if k - x + 1 >= least and (best is None or (k - x + 1) * low > best[0]):
                        best = ((k - x + 1) * low, x, y - low + 1, k - x + 1, low)
        if best is None or best[0] < 24:
            return
        yield best[1:]
        open_ -= set(span(*best[1:]))


def use(side, c, r, w, d, turn):
    """O que cabe neste terreno, pela zona e pelo tamanho; vizinhos não repetem."""
    short, long = min(w, d), max(w, d)
    far = max(abs(c - 7.2) / 1.25, abs(r - 4.6)) if side == "a" else 9
    if far < 3.3:
        kinds = ["plaza", "garden", "plaza", "parking"]
    elif side == "b" and c >= 5:
        kinds = ["yard", "parking", "works", "yard"]
    elif side == "b" and r in (4, 5, 6):
        kinds = ["parking", "court", "plaza", "works"]
    else:
        kinds = ["garden", "playground", "court", "allotment", "parking", "garden", "works", "playground"]
    needs = {"court": (6, 9), "playground": (6, 8), "works": (8, 8), "parking": (5, 8), "yard": (4, 6), "garden": (5, 5)}
    for kind in kinds[turn % len(kinds):] + kinds[:turn % len(kinds)]:
        a, b = needs.get(kind, (4, 4))
        if short >= a and long >= b:
            return kind
    return "yard" if side == "b" and c >= 5 else "allotment" if far >= 3.3 else "plaza"


for (side, c, r), q in Q.items():
    for i, (x, y, w, d) in enumerate(leftovers(q.x - 1, q.y - 1, q.x + q.w + 1, q.y + q.d + 1)):
        kind = "garden" if (side, c, r) in PARKS and i == 0 and (side, c, r) != PLAZA else use(side, c, r, w, d, c * 3 + r * 5 + i)
        plots.append({"kind": kind, "x": x, "y": y, "width": w, "depth": d})

# ---------- quem mora
ORDER = [5, 2, 3, 4, 26, 25, 30, 31, 33, 8, 9, 27, 28, 140, 141, 146, 148, 149, 150, 151]  # a ordem dos empregos: o índice é o que o morador cita
JOB = {k: i for i, k in enumerate(ORDER)}
F, M = "Female", "Male"
TRAITS = ["Extroversion", "Agreeableness", "Conscientiousness", "EmotionalStability", "Openness", "Ambition", "Loyalty", "Altruism", "Impulsivity", "RiskAversion"]
LOOK = {"SkinTone": (10, 80), "HairTone": (8, 90), "HairCurl": (5, 80), "Build": (35, 65), "EyeTone": (20, 85), "FaceShape": (20, 80), "Outfit": (0, 5), "BodyFrame": (35, 65)}
careers = []  # quem trabalha em quê


def person(name, sex, age, career=None, level=0, traits=None, look=None, **more):
    r = random.Random(f"{SEED}-{name}")
    o = {"Name": name, "Sex": sex, "AgeYears": age}
    if age >= 16:
        o["ProfessionId"] = 1
    o.update(more)
    o["Personality"] = {t: r.randint(34, 72) for t in TRAITS} | dict(traits or {})
    o["Appearance"] = {k: r.randint(*v) for k, v in LOOK.items()} | dict(look or {})
    if career:
        careers.append({"Member": name, "Career": career[0], "Level": level, "Employer": JOB[career[1]]})
    return o


# os empregos de Pedra-Chave: (de que carreira do mundo saem, o lugar, o nome, os títulos de cada degrau, quanto o freguês de fora paga sobre o salário)
EAST_JOBS = {
    "montadora": ("corporacao", 140, "Montadora Andorinha", [("Montador", "Montadora"), ("Ferramenteiro", "Ferramenteira"), ("Mestre de linha", "Mestra de linha")], 1.2),
    "siderurgia": ("corporacao", 141, "Siderúrgica Pedra-Chave", [("Forneiro", "Forneira"), ("Fundidor", "Fundidora"), ("Mestre de forno", "Mestra de forno")], 1.2),
    "vidraria": ("corporacao", 150, "Fábrica de espelhos", [("Vidraceiro", "Vidraceira"), ("Lapidador", "Lapidadora"), ("Mestre vidraceiro", "Mestra vidraceira")], 1.2),
    "bar": ("lanchonete", 146, "Bar do Zinco", None, 1.0), "prefeitura": ("escritorio", 148, "Prefeitura de Pedra-Chave", None, 1.5), "delegacia": ("seguranca-publica", 149, "Delegacia de Pedra-Chave", None, 0),
    "mercado": ("comercio", 28, "Mercado dos Operários", None, 0), "brinquedos": ("vendas", 151, "Loja de brinquedos Pirueta", None, 1.0),
}
# quem mora em Pedra-Chave trabalha lá: a vaga que lhe caberia na outra margem vira a parecida desta
ACROSS = {"escritorio": "prefeitura", "seguranca-publica": "delegacia", "vigia": "delegacia", "lanchonete": "bar", "cozinha": "bar", "caixa": "mercado", "comercio": "mercado", "vendas": "brinquedos", "reparos": "vidraria", "marcenaria": "montadora"}


def at_home(family):
    """Troca o emprego de cada um desta família pelo da margem em que ela mora."""
    for m in family:
        for c in careers:
            if c["Member"] == m["Name"]:
                new = c["Career"] if c["Career"] in EAST_JOBS else ACROSS.get(c["Career"], ("montadora", "siderurgia")[len(m["Name"]) % 2])
                c["Career"], c["Employer"] = new, JOB[EAST_JOBS[new][1]]


def couple(a, b, *children):
    a["Spouse"], b["Spouse"] = 1, 0
    return [a, b, *children]


EXPERT = ("pericia", 31)
LAB, NEWS, COP, DESK, SCHOOL, CARE = ("corporacao", 25), ("redacao", 26), ("seguranca-publica", 31), ("escritorio", 2), ("ensino", 3), ("enfermagem", 33)
west = [
    [person("Beto Alencar", M, 24, EXPERT, traits={"Altruism": 90, "Conscientiousness": 44, "Agreeableness": 82, "Openness": 86, "Impulsivity": 62, "RiskAversion": 28, "Loyalty": 88}, look={"SkinTone": 34, "HairTone": 40, "Build": 44, "BodyFrame": 44}, Skills={"1": 30}, Holds=["frasco-do-raio?"])],
    [person("Zé Oeste", M, 56, COP, 0, {"Loyalty": 90, "Conscientiousness": 86}, {"HairTone": 84}), person("Irene Oeste", F, 25, NEWS, 1, {"Openness": 88, "Ambition": 80, "RiskAversion": 20}, Father=0)],
    [person("Haroldo Poços", M, 47, LAB, 2, {"Ambition": 94, "Openness": 90, "Agreeableness": 30, "Altruism": 12}, Powers=["pe-de-raio-avesso?", "raio-rubro?"])],
    couple(person("Jair Garrido", M, 74, traits={"Altruism": 92, "Conscientiousness": 84, "EmotionalStability": 88, "RiskAversion": 40, "Loyalty": 90}, look={"SkinTone": 30, "HairTone": 90, "Build": 42}, Skills={"1": 70}, Powers=["pe-de-raio-veterano?"]),
           person("Joana Garrido", F, 71, traits={"Loyalty": 92, "EmotionalStability": 80}, look={"HairTone": 90}), person("Judite Garrido", F, 42, CARE, 1, Mother=1, Father=0)),
    couple(person("Dora Meireles", F, 31, LAB, 1, {"Openness": 92}), person("Nilo Meireles", M, 33, NEWS)),
]
# #1426: nem todo fora da lei mata. Com estes números vai-se até o fim (Geada, Fornalha, Ventania, Volteio, e o Poços lá em cima); quem rouba por vaidade, por graça ou por desespero tem os seus mais altos e para antes
ROGUE = {"Altruism": 14, "RiskAversion": 16, "Ambition": 78, "Conscientiousness": 40, "Agreeableness": 24}


def outlaw(name, sex, age, mask, tool, career, traits=None, look=None):
    """Um do bando: o segundo nome, e a ferramenta que lhe dá o poder; tomada, o poder vai com ela. O `?` diz que ela só existe com o pacote dos heróis ligado."""
    return person(name, sex, age, career, 0, ROGUE | (traits or {}), look, Persona={"Side": "outlaw", "Name": mask}, Holds=[f"{tool}?"])


east = [
    [person("Francine Oeste", F, 45, ("caixa", 5), traits={"Loyalty": 84}), person("Valter Oeste", M, 18, ("lanchonete", 8), traits={"Impulsivity": 84, "Altruism": 86, "RiskAversion": 12}, look={"HairTone": 30, "Build": 46}, Mother=0, Powers=["pe-de-raio-novato?"])],
    [outlaw("Leonardo Neves", M, 41, "o Capitão Geada", "canhao-de-geada", ("montadora", 140), {"Conscientiousness": 82, "Loyalty": 76, "Impulsivity": 14}), outlaw("Lisa Neves", F, 33, "a Patinadora Dourada", "luva-de-ouro", ("caixa", 5), {"Agreeableness": 52, "Altruism": 46})],
    [outlaw("Mico Rocha", M, 44, "o Fornalha", "lanca-fornalha", ("siderurgia", 141), {"Impulsivity": 92, "EmotionalStability": 16}, {"Build": 64})],
    [outlaw("Marcos Ventura", M, 37, "o Senhor Ventania", "bastao-do-tempo", DESK)],
    [outlaw("Samuel Prata", M, 34, "o Mestre do Reflexo", "espelho-de-reflexo", ("reparos", 4), {"Openness": 88, "Agreeableness": 42, "Altruism": 40})],
    [outlaw("Tiago Jessé", M, 27, "o Pegadinha", "caixa-de-pegadinhas", ("vendas", 4), {"Extroversion": 94, "Openness": 84, "Agreeableness": 60, "Altruism": 52})],
    [outlaw("Jorge Garoa", M, 39, "o Capitão Volteio", "bumerangue-volteio", ("comercio", 5))],
    [outlaw("Franca Canedo", F, 22, "a Fúcsia", "luvas-de-ima", ("lanchonete", 8), {"EmotionalStability": 20, "Agreeableness": 50, "Altruism": 60})],
]
SIR = "Bruno Davi Elói Fábio Gael Hugo Igor Joel Kauã Lino Murilo Nélio Orlando Plínio Quirino Raul Sandro Túlio Ubirajara Vicente Wagner Xavier Yuri Zeno Aldo Bento Ciro Danilo Edson Flávio Gilberto Humberto".split()
MISS = "Adélia Berta Carmem Dulce Elza Fátima Gilda Heloísa Irene Janete Kátia Lúcia Mônica Neide Odete Penha Queila Rosa Sueli Tânia Uiara Vera Wilma Xênia Yara Zilda Aurora Beatriz Cecília Diana Elisa Filomena".split()
KIDS = "Nando Pipa Cacá Duda Enzo Fifi Guga Isa Léo Mimi Nico Olga Pedrinho Rafa Sofia Tiago Ulisses Vivi".split()
NEED = [DESK, CARE, ("caixa", 5), SCHOOL, NEWS, LAB, COP, ("lanchonete", 8), ("cozinha", 9), ("vendas", 4), ("bombeiro-dia-a", 30), CARE, LAB, ("bombeiro-noite-a", 30), SCHOOL, ("comercio", 5), DESK, ("bombeiro-dia-b", 30),
        COP, ("bombeiro-noite-b", 30), ("marcenaria", 4), CARE, ("lanchonete", 8), ("vigia", 2), ("bombeiro-dia-a", 30), LAB, NEWS, ("cozinha", 9), SCHOOL, ("bombeiro-dia-b", 30), ("reparos", 4), COP, ("bombeiro-noite-a", 30), CARE,
        ("caixa", 5), DESK, ("bombeiro-noite-b", 30), LAB, NEWS, DESK, CARE, COP, SCHOOL, ("vendas", 4)]


def towns_people():
    """As outras famílias das duas margens, com o emprego que falta preencher."""
    r, jobs, kids = random.Random(SEED + 1), list(NEED), list(KIDS)
    for i, (him, her) in enumerate(zip(SIR, MISS)):
        home = east if i % 5 in (1, 3) else west
        age = r.randint(24, 54)
        job = lambda: jobs.pop(0) if jobs else None
        if i % 6 == 4:
            home.append([person(her, F, age, job())])
            home.append([person(him, M, r.randint(24, 66), job())])
            continue
        his = max(24, age + r.randint(-3, 5))
        family = couple(person(her, F, age, job()), person(him, M, his, job() if i % 3 else None))
        for _ in range(r.randint(0, 2) if age < 44 else 0):
            if kids:
                family.append(person(kids.pop(0), F if r.random() < .5 else M, r.randint(3, min(15, min(age, his) - 20)), Mother=0, Father=1))
        home.append(family)


towns_people()
for family in east:
    at_home(family)


def settle():
    """Cada família numa casa da sua cidade, espalhadas; a casa que sobra é prédio de ninguém conhecido."""
    left = {c: [q for q in lots if q["city"] == c] for c in (0, 1)}
    out = []
    for c, name, people in ((0, "centrolandia", west), (1, "pedra-chave", east)):
        step = len(left[c]) // (len(people) + 1)
        picked = [left[c][(i + 1) * step - 1] for i in range(len(people))]
        for q, family in zip(picked, people):
            lots.remove(q)
            out.append({"Settlement": name, "Members": family, "Home": {k: q[k] for k in ("X", "Y", "Orientation", "Width", "Depth", "Floors")}})
    return out


households = settle()
rentals = []
for q, name, rent in ((lots[11], "Casa da ladeira", 260), (lots[90], "Sobrado do meio-dia", 340), (lots[-9], "Casa do cais", 190)):
    rentals.append({"Name": name, "X": q["X"], "Y": q["Y"], "Orientation": q["Orientation"], "Rent": rent})
    q["kind"] = None
buildings += [{"CityIndex": q["city"], "BuildingTypeId": q["kind"], "X": q["X"], "Y": q["Y"], "Orientation": q["Orientation"]} for q in lots if q["kind"]]


# ---------- as placas
def along(x, way):
    """Quantas células se andou desde o começo da estrada até a coluna x."""
    total = 0
    for (a, b), (c, d) in zip(way, way[1:]):
        if c >= x:
            return round(total + math.hypot(c - a, d - b) * (x - a) / (c - a), 1)
        total += math.hypot(c - a, d - b)
    return round(total, 1)


def sign(at, toward, kind, *text, arrow="none"):
    return {"at": at, "toward": toward, "kind": kind, "text": list(text), "arrow": arrow}


km = lambda cells: f"{cells * 1.5 / 1000:.1f}".replace(".", ",") + " km"
w = lambda x: along(x, WEST)
e = lambda x: along(x, EAST)
highways = [
    {"name": "Estrada de Miudópolis", "style": "highway", "width": 6, "speed": 80, "path": DOWN, "signs": [
        sign(6, "end", "guide", "Centrolândia  " + km(640), "Aeroporto"), sign(30, "end", "speed", "80"), sign(70, "end", "warning", arrow="curve-left"),
        sign(190, "start", "guide", "Miudópolis  " + km(250)), sign(170, "start", "speed", "80"), sign(110, "start", "warning", arrow="curve-right")]},
    {"name": "Rodovia dos Ventos", "style": "highway", "width": 10, "speed": 110, "path": WEST, "signs": [
        sign(w(14), "end", "speed", "110"), sign(w(58), "end", "guide", "Centrolândia  " + km(390), "Aeroporto  " + km(250)), sign(w(96), "end", "warning", arrow="curve-left"),
        sign(w(150), "end", "billboard", "Café Tremelique", "para quem corre o dia todo"), sign(w(236), "end", "guide", "Aeroporto  100 m", arrow="left"), sign(w(296), "end", "service", "Posto · Comida · Pousada", "100 m"),
        sign(w(340), "end", "guide", "Pista de atletismo", arrow="right"), sign(w(404), "end", "speed", "60"), sign(w(424), "end", "welcome", "Bem-vindo a Centrolândia", "a cidade que não espera"),
        sign(w(400), "start", "guide", "Aeroporto  " + km(90), "Miudópolis  " + km(590)), sign(w(380), "start", "speed", "110"), sign(w(326), "start", "guide", "Aeroporto", arrow="right"),
        sign(w(230), "start", "warning", arrow="curve-left"), sign(w(60), "start", "guide", "Miudópolis", arrow="right")]},
    {"name": "Rodovia do Ferro", "style": "highway", "width": 10, "to": 4, "speed": 110, "path": EAST, "signs": [
        sign(e(B_END + 16), "end", "speed", "110"), sign(e(B_END + 34), "end", "guide", "Megalópolis  " + km(820), "Ferro Alto  " + km(170)), sign(e(B_END + 46), "end", "service", "Posto · Comida", "50 m"),
        sign(e(B_END + 110), "end", "warning", arrow="curve-left"), sign(e(B_END + 186), "end", "guide", "Penitenciária", "Ferro Alto", arrow="left"), sign(e(B_END + 196), "end", "warning", "NÃO PARE"),
        sign(e(1310), "end", "billboard", "Centrolândia Já", "a notícia chega antes"), sign(e(1470), "end", "guide", "Megalópolis  " + km(330)), sign(e(1520), "end", "warning", arrow="curve-left"),
        sign(e(1540) + 190, "end", "speed", "60"), sign(e(1540) + 215, "end", "welcome", "Bem-vindo a Megalópolis", "a cidade das torres"),
        sign(e(1540) + 200, "start", "guide", "Pedra-Chave  " + km(800), "Centrolândia  " + km(1090)), sign(e(1540) + 180, "start", "speed", "110"), sign(e(1300), "start", "warning", arrow="curve-right"),
        sign(e(B_END + 90), "start", "speed", "60"), sign(e(B_END + 18), "start", "welcome", "Bem-vindo a Pedra-Chave", "a cidade que faz")]},
    {"name": "Avenida do Lampejo", "style": "boulevard", "width": 6, "speed": 50, "path": DIAGONAL, "signs": [sign(12, "end", "guide", "Pista de atletismo", "Zona sul", arrow="ahead"), sign(40, "start", "guide", "Centro cívico", "Museu do Lampejo", arrow="ahead")]},
    {"name": "Pista 09-27", "style": "runway", "width": 10, "path": RUNWAY, "signs": []},
    {"name": "Pista de manobra", "style": "taxiway", "width": 6, "path": TAXI, "signs": []},
    {"name": "Pista de atletismo", "style": "track", "width": 7, "path": OVAL, "signs": []},
]


# ---------- juntar ao mundo
# o número de cada emprego no mundo: o do quartel é o mesmo em toda parte, os outros são destas cidades
NUMBER = {2: 172, 3: 173, 4: 174, 5: 175, 8: 176, 9: 177, 25: 178, 26: 179, 27: 180, 28: 181, 30: 30, 31: 182, 33: 183, 140: 184, 141: 185, 146: 186, 148: 187, 149: 188, 150: 189, 151: 190}
MINE, TAG, EAST_TAG = ("centrolandia", "pedra-chave"), "-margens", "-pedra"
TOWNS = (("Centrolândia", "centrolandia"), ("Pedra-Chave", "pedra-chave"))
TITLES = {"escritorio": "Repartição de Centrolândia", "ensino": "Colégio Ponte Nova", "caixa": "Mercado Central (tarde)", "vigia": "Repartição (noite)", "vendas": "Móveis Duas Margens", "comercio": "Mercado Central",
          "marcenaria": "Marcenaria Duas Margens", "reparos": "Consertos Duas Margens", "cozinha": "Restaurante do Cais", "lanchonete": "Café Tremelique", "enfermagem": "Hospital das Duas Margens",
          "seguranca-publica": "Polícia de Centrolândia", "redacao": "Centrolândia Já", "corporacao": "Laboratórios A.S.T.R.O."}


def down(o):
    """A mesma coisa, no lugar dela no mapa do mundo."""
    o = dict(o)
    for k in ("Y", "y"):
        if k in o:
            o[k] += DY
    for k in ("Path", "path"):
        if k in o:
            o[k] = [[x, round(y + DY, 2)] for x, y in o[k]]
    return o


def workplaces():
    stock = {"1": 2400, "2": 2400, "4": 480, "47": 80, "60": 160, "62": 40}
    prices = {"1": 4, "2": 2, "4": 2, "47": 35, "60": 2, "62": 2}
    table = {5: (12, 90000, stock, prices), 27: (6, 60000, stock, prices), 28: (6, 60000, stock, prices), 2: (30, 3600000, {}, {}), 3: (16, 1400000, {}, {}), 26: (16, 1200000, {}, {}), 25: (24, 6000000, {}, {}),
             30: (10, 900000, {}, {}), 31: (8, 1700000, {}, {}), 33: (10, 3200000, {}, {}), 8: (6, 300000, {"3": 60}, {"3": 9}), 9: (8, 450000, {"3": 60}, {"3": 15}),
             140: (40, 5000000, {}, {}), 141: (40, 5000000, {}, {}), 150: (20, 2000000, {}, {}), 148: (16, 1600000, {}, {}), 149: (7, 900000, {}, {}), 146: (8, 300000, {"3": 60}, {"3": 9}), 151: (4, 200000, {}, {}),
             4: (10, 600000, {str(k): 3 for k in range(20, 51) if k not in (40, 47)} | {"40": 200, "61": 20}, {})}
    return [{"LocationTypeId": NUMBER[k], **down(works[k]), "MaxVacancies": table[k][0], "Treasury": table[k][1], "Stock": table[k][2], "Prices": table[k][3]} for k in ORDER]


def clear(d):
    """Tira do mundo o que este programa pôs da última vez."""
    north = lambda o: o["Y"] < OLD
    names = {m["Name"] for h in d["AuthoredHouseholds"] if h["Settlement"] in MINE for m in h["Members"]}
    ids = {str(NUMBER.get(k, k)) for k in KINDS} - {"30"}
    d["Settlements"] = [q for q in d["Settlements"] if q["Name"] not in MINE]
    d["Cities"] = [q for q in d["Cities"] if q["Name"] not in [t[0] for t in TOWNS]]
    d["AuthoredHouseholds"] = [h for h in d["AuthoredHouseholds"] if h["Settlement"] not in MINE]
    d["CareerStart"] = [c for c in d["CareerStart"] if c["Member"] not in names]
    for key in ("Workplaces", "Buildings", "Rentals"):
        d[key] = list(filter(north, d[key]))
    for key in ("LocationType", "BuildingType"):
        d["Descriptors"][key] = [t for t in d["Descriptors"][key] if str(t["Id"]) not in ids]
    d["Presentation"]["fields"] = [f for f in d["Presentation"]["fields"] if f["y"] < OLD]
    d["Presentation"]["highways"] = [h for h in d["Presentation"]["highways"] if h["name"] not in {q["name"] for q in highways}]
    for table in (d["Rooms"]["plans"], d["Furnishings"], d["Rooms"]["shapes"], d["Recipes"]):
        for k in [k for k in table if k.split("@")[0] in ids]:
            del table[k]
    d["CapacityByResourceLocation"] = {k: v for k, v in d["CapacityByResourceLocation"].items() if k.split(",")[1] not in ids}
    d["MarketLocationTypeIds"] = [k for k in d["MarketLocationTypeIds"] if str(k) not in ids]
    jobs = d["Careers"]
    jobs["careers"] = [c for c in jobs["careers"] if not c["id"].endswith((TAG, EAST_TAG))]
    jobs["outsideSales"] = [c for c in jobs["outsideSales"] if not c["career"].endswith((TAG, EAST_TAG))]
    jobs["publicServices"] = [c for c in jobs["publicServices"] if str(c["employerType"]) not in ids]
    d.pop("Railways", None)
    d["Packs"] = [k for k in d["Packs"] if k != PACK]
    d["Presentation"]["Lives"] = [v for v in d["Presentation"]["Lives"] if v["Person"] not in names]
    d["Emergencies"]["Flights"] = [f for f in d["Emergencies"]["Flights"] if f["Id"] != "ponte-do-sul"]
    d["Cells"]["Rows"] = d["Cells"]["Rows"][:OLD]


def unfold(row):
    return re.sub(r"(\d+)(.)", lambda m: m.group(2) * int(m.group(1)), row)


def fold(row):
    return re.sub(r"(.)\1{2,}", lambda m: f"{len(m.group(0))}{m.group(1)}", row)


PACK = "noite-do-raio"
LIVES = [
    {"Id": "beto", "Person": "Beto Alencar", "Phase": "24 anos, o mais rápido do mundo", "Text": "Você é perito da polícia de Centrolândia e chega sempre atrasado. Desde a noite do raio, corre mais que o som.",
     "Secret": "o herói do museu é você, e a sua base fica no último andar dele.", "Dilemmas": ["Contar a Irene quem você é?", "Confiar em Haroldo, que sabe demais sobre você?"]},
    {"Id": "valter", "Person": "Valter Oeste", "Phase": "18 anos, o aprendiz", "Text": "Você mora com a mãe em Pedra-Chave, serve mesas e acabou de descobrir que corre como o seu ídolo.",
     "Secret": "a onda daquela noite também passou por você.", "Dilemmas": ["Correr escondido da sua mãe?", "Enfrentar o bando sozinho, ou pedir ajuda?"]},
    {"Id": "jair", "Person": "Jair Garrido", "Phase": "74 anos, o que correu primeiro", "Text": "Você foi o mais rápido muito antes do museu. Aposentou-se da perícia, da mesa que hoje é de Beto, e mora com a esposa e a filha.",
     "Secret": "de capacete de aço, você era o Primeiro Lampejo, e as pernas ainda obedecem.", "Dilemmas": ["Ensinar a Beto o que só você sabe?", "Correr mais uma vez, ou poupar o fôlego, que hoje acaba cedo?"]},
    {"Id": "leonardo", "Person": "Leonardo Neves", "Phase": "41 anos, o chefe do bando", "Text": "Você tem uma irmã, um bando e uma ferramenta que congela o que toca. Nada de poder no corpo: só um plano.",
     "Secret": "de máscara, você é o Capitão Geada.", "Dilemmas": ["Mais um assalto, ou parar enquanto dá?", "Entregar quem corre, agora que você sabe quem ele é?"]},
]
HERO_ROOMS = [
    {"id": "exposicao", "uses": [], "weight": 7, "minCells": 20, "minSide": 4, "floor": {"kind": "tiles", "color": "d8cfc0"}},
    {"id": "base-oculta", "uses": [], "weight": 8, "minCells": 24, "minSide": 4, "floor": {"kind": "tiles", "color": "4a525a"}},
    {"id": "sala-do-amanha", "uses": [], "weight": 3, "minCells": 9, "minSide": 3, "floor": {"kind": "tiles", "color": "eef3f5"}},
]
MUSEUM = {
    "": (["recepcao", "exposicao"], ["reception", "lounge-sofa", "lounge-sofa", "planter", "planter", "hero-statue", "gang-case-cold", "gang-case-glass", "gang-case-cold", "gang-case-glass", "hero-mural", "hero-mural", "front-pages", "front-pages", "hero-mural", "planter", "planter"]),
    "@each": (["exposicao", "acervo", "lavabo"], ["gang-case-glass", "gang-case-cold", "gang-case-glass", "gang-case-cold", "gang-case-glass", "gang-case-cold", "hero-mural", "hero-mural", "front-pages", "front-pages", "book-shelf", "book-shelf", "book-shelf", "book-shelf", "armor", "planter", "washbasins", "stalls", "stalls"]),
    "@top": (["base-oculta", "laboratorio", "oficina", "sala-do-amanha"], ["hero-console", "speed-track", "hero-table", "suit-hero", "suit-kid", "suit-spare", "suit-hero", "suit-spare", "city-board", "med-pod", "lab-bench", "lab-bench", "lab-bench", "servers", "servers", "servers", "tool-shelf", "tool-shelf", "workbench", "time-ring"]),
}


# #1534, #1281, #1541: fachadas que são loja de verdade, com a mesma planta, e a garagem do ônibus: (cidade, tipo da fachada, x, y) -> (tipo, vagas, caixa, estoque, quem já trabalha lá)
REAL_SHOPS = [
    (0, 117, 533, 279, 310, 4, 300000, {"47": 90}, {"Beatriz": "moda", "Diana": "moda"}), (0, 117, 699, 305, 311, 3, 400000, {"47": 60}, {"Elisa": "butique"}),
    (0, 117, 553, 279, 312, 2, 90000, {"47": 70}, {"Lino": "brecho"}), (0, 117, 699, 343, 313, 2, 160000, {"47": 40}, {"Raul": "calcados"}),
    (0, 117, 699, 369, 314, 2, 200000, {"47": 40}, {"Danilo": "esportes"}), (0, 119, 606, 397, 315, 3, 200000, {"120": 70, "121": 30}, {"Bruno": "bar", "Orlando": "bar"}),
    (1, 117, 877, 369, 310, 2, 90000, {"47": 90}, {"Cecília": "moda"}), (1, 113, 886, 322, 312, 1, 40000, {"47": 70}, {"Filomena": "brecho"}),
    (1, 119, 885, 369, 315, 3, 200000, {"120": 70, "121": 30}, {"Fábio": "bar", "Igor": "bar"}),
]
GARAGES = [(0, {"Aldo": "onibus", "Flávio": "onibus-tarde"}), (1, {"Ubirajara": "onibus", "Xavier": "onibus-tarde"})]


def open_real_shops(d, first_city):
    def add(place, staff):
        d["Workplaces"].append(place)
        d["CareerStart"] += [{"Member": who, "Career": career, "Level": 0, "Employer": len(d["Workplaces"]) - 1} for who, career in staff.items()]

    for city, front, x, y, kind, jobs, cash, stock, staff in REAL_SHOPS:
        house = next(b for b in d["Buildings"] if (b["CityIndex"], b["BuildingTypeId"], b["X"], b["Y"]) == (city + first_city, front, x, y))
        d["Buildings"].remove(house)
        back = 0 if house["Orientation"] == 180 else d["Rooms"]["shapes"][str(front)]["depth"] - 6  # a loja é mais rasa que a fachada: encosta na mesma calçada
        add({"LocationTypeId": kind, "X": x, "Y": y + back, "Orientation": house["Orientation"], "Late": True, "MaxVacancies": jobs, "Treasury": cash, "Stock": stock, "Prices": {}}, staff)
    for city, staff in GARAGES:
        home = d["Cities"][city + first_city]
        add({"LocationTypeId": 316, "NoBuilding": True, "OffMap": True, "X": home["X"], "Y": home["Y"], "MaxVacancies": 2, "Treasury": 60000, "Stock": {}, "Prices": {}}, staff)


def put_in_the_world(d):
    clear(d)
    assert len(d["Cells"]["Rows"]) == OLD and len(unfold(d["Cells"]["Rows"][0])) == d["Width"]
    first_job, first_city = len(d["Workplaces"]), len(d["Cities"])
    there = {m["Name"] for h in d["AuthoredHouseholds"] for m in h["Members"]}
    twice = there & {m["Name"] for h in households for m in h["Members"]}
    assert not twice, f"nome repetido no mundo: {sorted(twice)}"
    names = [{"Id": NUMBER.get(k, k), "Name": v[0]} for k, v in KINDS.items() if k != 30]
    d["Descriptors"]["LocationType"] += [n for n in names if n["Id"] in NUMBER.values()]
    d["Descriptors"]["BuildingType"] += names
    plans, things = d["Rooms"]["plans"], d["Furnishings"]
    for kind, (_, wide_, deep, floors, source) in KINDS.items():
        if kind == 30:
            continue
        mine = NUMBER.get(kind, kind)
        d["Rooms"]["shapes"][str(mine)] = {"width": wide_, "depth": deep, "floors": floors}
        for end in ("", "@each", "@up", "@top"):  # os cômodos e a mobília do parente dele
            for table in (plans, things):
                if f"{source}{end}" in table:
                    table[f"{mine}{end}"] = table[f"{source}{end}"]
    # o museu do herói: as salas do povo embaixo e, no último andar, o que o folheto não mostra
    for room in HERO_ROOMS:
        if all(k["id"] != room["id"] for k in d["Rooms"]["kinds"]):
            d["Rooms"]["kinds"].append(room)
    if "hero-places" not in d["CatalogExtends"]:
        d["CatalogExtends"].append("hero-places")
    for end, (rooms, inside) in MUSEUM.items():
        plans[f"100{end}"], things[f"100{end}"] = rooms, inside
    labs = str(NUMBER[25])
    things[labs] = ["particle-ring"] + things[labs]
    d["Packs"].append(PACK)
    d["Presentation"]["Lives"] += LIVES
    asphalt = {"Street": "Asphalt", "Sidewalk": "Stone", "SidewalkWidth": 1}
    pool = {"Count": 0, "WealthSum": 0, "HealthSum": 0}
    for (name, slug), x, y, streets in zip(TOWNS, (PX, EX), (PY, EY), (streets_a, streets_b)):
        d["Settlements"].append({"Name": slug, "X": x, "Y": y + DY, "Pavement": asphalt, "Streets": [down(q) for q in streets]})
        d["Cities"].append({"Name": name, "X": x, "Y": y + DY, "FoundedAtTick": 0, "Treasury": 4000000, "AggregatePool": pool})
    d["AuthoredHouseholds"] += [h | {"Home": down(h["Home"])} for h in households]
    d["Workplaces"] += workplaces()
    d["Buildings"] += [down(b) | {"CityIndex": b["CityIndex"] + first_city} for b in buildings]
    d["Rentals"] += [down(q) for q in rentals]

    known = {c["id"]: c for f in ("careers", "firefighters") for c in json.loads((ROOT / "catalog" / f"{f}.json").read_text(encoding="utf-8"))["Careers"]["careers"]} | {c["id"]: c for c in d["Careers"]["careers"]}
    own = lambda c: c if c.startswith("bombeiro") else c + (EAST_TAG if c in EAST_JOBS else TAG)
    jobs, sells = d["Careers"], {}
    for period in ("porto-aurora",):
        sells = {c["career"]: c for c in json.loads((ROOT / "periods" / f"{period}.json").read_text(encoding="utf-8"))["Careers"]["outsideSales"]}
    sells |= {c["career"]: c for c in jobs["outsideSales"]}
    for career, kind in sorted(set(NEED)):
        if career.startswith("bombeiro"):
            continue
        jobs["careers"].append(known[career] | {"id": career + TAG, "name": TITLES[career], "employerType": NUMBER[kind]})
        if career in sells:
            # o hospital abre com anos de folha no caixa: a nota de fora paga metade das horas, e o resto sai do caixa dele, não da bolsa da cidade (#1426)
            jobs["outsideSales"].append(sells[career] | {"career": career + TAG} | ({"markup": 0.5} if career == CARE[0] else {}))
    for career, (base, kind, name, titles, markup) in EAST_JOBS.items():
        job = json.loads(ONE(known[base])) | {"id": career + EAST_TAG, "name": name, "employerType": NUMBER[kind]}
        if titles:
            job |= {"skillId": 7, "skillName": "Reparos"}
            for level, (him, her) in zip(job["levels"], titles, strict=True):
                level |= {"title": him, "titleFemale": her}
        jobs["careers"].append(job)
        if markup:
            jobs["outsideSales"].append({"career": career + EAST_TAG, "markup": markup, "fundsShare": 0.02})
    ladder = {c["id"]: c for c in jobs["careers"]}
    for c in careers:  # quem já começa no cargo sabe o que ele pede
        if own(c["Career"]) in ladder and (least := ladder[own(c["Career"])]["levels"][c["Level"]].get("minSkill")):
            skills = next(m for h in households for m in h["Members"] if m["Name"] == c["Member"]).setdefault("Skills", {})
            skill = str(ladder[own(c["Career"])]["skillId"])
            skills[skill] = max(skills.get(skill, 0), least + 4)
    police = known["seguranca-publica"]
    jobs["careers"].append(police | {"id": "pericia" + TAG, "name": "Perícia de Centrolândia", "employerType": NUMBER[31], "levels": [
        police["levels"][0] | {"id": "perito", "title": "Perito criminal", "titleFemale": "Perita criminal", "wagePerHour": 17, "startHour": 11, "days": [0, 1, 2, 3, 4], "promoteAt": 101, "demoteBelow": 0}]})
    for kind, price, ages in ((3, 40, (6, 17)), (31, 60, (0, 150)), (149, 60, (0, 150)), (33, 30, (0, 150))):
        jobs["publicServices"].append({"employerType": NUMBER[kind], "perPerson": price, "everyDays": 7, "keepDays": 360, "firstDay": 5, "minAgeYears": ages[0], "maxAgeYears": ages[1]})
    d["CareerStart"] += [c | {"Career": own(c["Career"]), "Employer": c["Employer"] + first_job} for c in careers]
    open_real_shops(d, first_city)
    for k in (5, 27, 28):
        d["MarketLocationTypeIds"].append(NUMBER[k])
        d["Recipes"][str(NUMBER[k])] = d["Recipes"]["5"]
        for a in (1, 2):
            d["CapacityByResourceLocation"][f"{a},{NUMBER[k]}"] = 12000
    d["Emergencies"]["Flights"].append({"Id": "ponte-do-sul", "Name": "O avião de Centrolândia", "From": [int(RUNWAY[1][0]), int(RUNWAY[1][1]) + DY], "To": [1976, 70], "HeightM": 180, "Mps": 70, "Hours": [8, 14, 19], "Aboard": 42,
                                        "ServicePrice": 40, "ServiceDays": 45, "Workshop": 120, "MassKg": 18000})
    d["Railways"] = {"TripsPerYear": 14, "StayHours": 3, "Spend": 8, "WorthCells": 260, "Lines": [
        {"Id": "trem-bala", "Name": "Trem-bala", "Mps": 90, "Accel": 2.2, "HeightM": 8, "DwellSeconds": 18, "Trains": 2, "Price": 3, "ReachCells": 9, "Colors": ["f3f5f6", "c8321e"],
         "Path": [[x, round(y + DY, 2)] for x, y in RAIL], "Stops": [{"Name": n, "At": [x, y + DY], "EdgeM": far} for n, x, y, far in STOPS]}]}
    d["Presentation"]["fields"] += [down(f) for f in fields]
    d["Presentation"]["plots"] = [down(p) for p in plots]
    d["Presentation"]["highways"] += [down(h) for h in highways]
    old = [list(unfold(q)) for q in d["Cells"]["Rows"]]
    for x, y in paved:  # a ponta das ligações, no pedaço que já existia
        if y + DY < OLD:
            old[y + DY][x] = "."
    full = d["Width"]
    south = [(q + "~" * full)[:full] if y > 40 else q + "".join("~" if x > 1668 + 6 * math.sin(y * .09) and y > -13 else "." for x in range(W, full)) for y, q in zip(range(OLD - DY, H), rows())]
    d["Cells"]["Rows"] = [fold("".join(q)) for q in old] + [fold(q) for q in south]
    d["Height"] = DY + H


def write(before, d):
    """Troca no arquivo só o valor dos campos que mudaram; o resto fica como estava escrito."""
    was, text = json.loads(before), before
    for key, value in d.items():
        if was.get(key) == value:
            continue
        if key not in was:
            end = text.rindex("\n}")
            text = text[:end] + f',\n  "{key}": ' + lay(value) + text[end:]
            continue
        at = text.index(f'\n  "{key}": ') + len(f'\n  "{key}": ')
        _, size = json.JSONDecoder().raw_decode(text[at:])
        text = text[:at] + lay(value) + text[at + size:]
    return text


def lay(v, pad="  "):
    """Uma linha por item das listas compridas e por campo dos blocos grandes."""
    if len(ONE(v)) < 300 or not isinstance(v, (dict, list)):
        return ONE(v)
    if isinstance(v, list):
        return "[\n" + ",\n".join(f"{pad}  {ONE(i)}" for i in v) + f"\n{pad}]"
    return "{\n" + ",\n".join(f"{pad}  {ONE(k)}: " + (lay(i, pad + "  ") if pad == "  " else ONE(i)) for k, i in v.items()) + f"\n{pad}}}"


# o largo encosta na rua de baixo: o motor só liga as ruas que chegam a ele
EX, EY = Q["b", 2, 3].x + 11, ys[4] - 6

if __name__ == "__main__":
    from dark_city import main  # a cidade do vigilante entra depois destas, no mesmo arquivo
    main()
