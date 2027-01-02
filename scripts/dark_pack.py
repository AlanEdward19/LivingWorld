#!/usr/bin/env python3
"""#1504: escreve `scenarios/packs/noite-de-goteira`: o equipamento de quem protege e de quem domina a cidade do vigilante, os trajes e o filme da origem.

Ninguém aqui nasce com poder de herói: o que há é ferramenta, que se perde, se toma e se fabrica no criador com os mesmos tokens. `--check` diz se o arquivo é o que sai daqui."""
import json
import sys
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "scenarios/packs/noite-de-goteira/pack.json"
TEXTS, powers, artifacts, effects, forms = {"Breno Uéine": "Breno Uéine"}, [], [], [], []
TOOL, NIGHT = "ferramenta de quem domina a noite", "vulto com capa no telhado"


def t(pt, en):
    TEXTS[pt] = en
    return pt



def effect(ident, kind, colors, ms, wave="noise", hz=240, **more):
    effects.append({"id": ident, "kind": kind, "colors": colors, "scale": more.pop("scale", 1), "intensity": more.pop("intensity", 1.8), "noise": 0.5, "light": more.pop("light", 1.5), "durationMs": ms,
                    "sound": {"wave": wave, "baseHz": hz, "sweep": more.pop("sweep", 0.4), "noise": 0.7, "gain": 0.5}, **more})
    return ident


def power(ident, name, source, tokens, cost=0, cast=None, form=None, seen=TOOL, reserve=False):
    """Um poder do dado. Sem `cast` age sozinho; `reserve` traz o fôlego da pessoa, que os outros gastam."""
    o = {"Id": ident, "Name": name, "Source": source, "Effects": tokens, "Mode": "Active" if cast else "Passive", "Reliability": "Guaranteed"}
    if cost:
        o["Costs"] = [f"energy.spend:{cost}"]
    if seen and cast:
        o["Manifestations"] = [seen]
    if cast:
        look, windup, lasts, wait = cast
        o["Cast"] = {"EffectId": look, "WindupMs": windup, "DurationMs": lasts, "CooldownMs": wait}
    if reserve:
        o["Energy"] = {"Max": 90, "Regen": ["base:1200"]}
    elif cost:
        o["Energy"] = {"Max": 1, "MasteryPerUse": 1}
    if form:
        o["Forms"] = [form]
    powers.append(o)
    return ident


def suit(ident, known_as, look, *tokens, **more):
    return {"Id": ident, "EffectId": look, "Persona": known_as, "Effects": list(tokens) or ["combat.resist:all:15"], "Loss": ["asleep"], "CooldownMs": 1500, **more}


def item(ident, parts, *ids, value=900):
    """A primeira vai para a primeira pessoa do mundo que não diz de quem ela é; as outras, sem dono, ficam perdidas perto da vila."""
    o = {"Id": ident, "Parts": parts, "Powers": list(ids), "Bond": "touch", "LifeHours": 876000, "Value": value}
    artifacts.append(o | {"At": f"near:town:{24 + 6 * len(artifacts)}"} if artifacts else o)


def solid(shape, length, width, height, wall=3, material=1, x=0, y=0, z=0):
    o = {"Shape": shape, "LengthMm": length, "WidthMm": width, "HeightMm": height, "WallMm": wall, "Material": material}
    return {**o, "XMm": x, "YMm": y, "ZMm": z} if x or y or z else o


def part(shape, anchor, size, at, color, rot=None, glow=0, mirror=False):
    o = {"shape": shape, "anchor": anchor, "size": size, "at": at, "color": color}
    for key, value in (("rot", rot), ("glow", glow), ("mirror", mirror)):
        if value:
            o[key] = value
    return o


def wear(ident, name, color, *parts, eyes=None, glow=0):
    o = {"id": ident, "name": name, "scale": 1, "outfit": {"color": color, **({"glow": glow} if glow else {})}}
    if eyes:
        o["eyes"] = eyes
    forms.append({**o, "parts": list(parts)})


def hood(color, ear, height):
    return [part("sphere", "head", [0.25, 0.24, 0.25], [0, 0.07, -0.01], color), part("cone", "head", [0.07, height, 0.07], [0.085, 0.2, 0], ear, [0, 0, -12], mirror=True)]


def domino(color):
    return part("box", "head", [0.2, 0.045, 0.06], [0, 0.03, 0.095], color)


def belt(color, glow=0.0):
    return part("ring", "waist", [0.3, 0.05, 0.24], [0, 0, 0], color, glow=glow)


def boots(color):
    return part("cylinder", "footR", [0.13, 0.16, 0.16], [0, 0.07, 0], color, mirror=True)


def gloves(color):
    return part("cylinder", "handR", [0.1, 0.13, 0.1], [0, 0.09, 0], color, mirror=True)


def heroes():
    dark = ["2a2f3a", "0c0e14", "8fa4c8"]
    veste = effect("noite-veste", "transform", dark, 450, hz=120, scale=1.1, light=0.4)
    fio = effect("gancho-voa", "tether", ["9aa4b0", "3a4048", "e8eef4"], 800, "saw", 520, width=0.05, sweep=1.2, light=0.3, intensity=1)
    capa = effect("capa-abre", "trail", dark, 900, hz=140, width=0.8, light=0.2, intensity=0.9)
    sombra = effect("sombra-fecha", "ground", ["12141c", "05060a", "3a4458"], 900, hz=70, light=0, intensity=1)  # névoa escura nos pés: o círculo de luz do «transform» denunciava
    fumo = effect("fumaca-abre", "burst", ["8a8f98", "4a4e56", "c8ccd2"], 3000, hz=160, scale=2, light=0, intensity=0.3)  # três segundos: mais que isso o clarão e o chão queimado do estouro esticam junto
    asa = effect("lamina-gira", "projectile", ["c8d2e0", "3a4458", "ffffff"], 500, "saw", 700, width=0.16, light=0.6)
    cinto, source = t("cinto de ferramentas", "tool belt"), "cinto de ferramentas"
    t(NIGHT, "caped shape on the rooftop")
    gancho = power("gancho-de-telhado", t("Gancho de telhado", "Rooftop grapple"), cinto, ["movement.tether:45:4:17"], 5, (fio, 120, 800, 500), seen=NIGHT)
    cabo = power("subir-pelo-cabo", t("Subir pelo cabo", "Climb the line"), source, ["movement.climb:5"], 2, (fio, 100, 500, 400), seen=NIGHT)
    planar = power("planar-com-a-capa", t("Planar com a capa", "Glide on the cape"), source, ["movement.glide:3:14"], 2, (capa, 80, 900, 400), seen=NIGHT)
    sumir = power("sumir-na-sombra", t("Sumir na sombra", "Vanish into the shadow"), source, ["stealth.shadow:40"], 8, (sombra, 300, 200, 4000), seen=None)
    fumaca = power("bomba-de-fumaca", t("Bomba de fumaça", "Smoke bomb"), source, ["stealth.smoke:6:10"], 12, (fumo, 200, 300, 6000), seen=NIGHT)
    lamina = power("coruja-de-aco", t("Coruja de aço", "Steel owl"), source, ["combat.projectile:impact:34:30:12"], 5, (asa, 150, 500, 900), seen=NIGHT)
    algema = power("algema-de-cabo", t("Algema de cabo", "Cable cuffs"), source, ["combat.grab:8:6000"], 9, (fio, 250, 800, 4000), seen=NIGHT)
    fit = ["attribute.reaction-speed:1.4", "attribute.perception:2", "attribute.strength:1.3", "combat.danger-sense:10"]
    a = power("treino-do-corujao", t("Anos de treino", "Years of training"), t("anos de treino", "years of training"), fit, form=suit("traje-do-corujao", t("o Corujão", "the Great Owl"), veste, "combat.resist:all:30"), reserve=True)
    b = power("treino-do-tico-tico", t("Anos de circo", "Years at the circus"), "anos de treino", fit, form=suit("traje-do-tico-tico", t("o Tico-Tico", "the Sparrow"), veste, "combat.resist:all:20"), reserve=True)
    c = power("treino-da-corujinha", t("Treino de biblioteca e ginásio", "Library and gym training"), "anos de treino", fit, form=suit("traje-da-corujinha", t("a Corujinha", "the Owlet"), veste, "combat.resist:all:20"), reserve=True)
    d = power("treino-do-grauna", t("O trapézio no sangue", "Trapeze in the blood"), "anos de treino", fit, form=suit("traje-do-grauna", t("o Graúna", "the Blackbird"), veste, "combat.resist:all:20"), reserve=True)
    bastao = power("bastao-que-volta", t("Bastão que volta", "Returning baton"), source, ["combat.projectile:impact:26:28:11"], 5, (asa, 150, 500, 900), seen=NIGHT)
    case = [solid("Box", 300, 90, 60, 3, 1), solid("Box", 90, 40, 70, 2, 1, x=170)]
    item("cinto-do-corujao", case, a, lamina, algema, fumaca, gancho, planar, cabo, sumir, value=4000)
    item("cinto-do-tico-tico", case, b, bastao, fumaca, gancho, planar, cabo, value=2500)
    item("cinto-da-corujinha", case, c, lamina, fumaca, gancho, planar, cabo, sumir, value=2500)
    item("bastoes-do-grauna", [solid("Cylinder", 36, 36, 560, 4, 1), solid("Cylinder", 36, 36, 560, 4, 1, x=60)], d, bastao, algema, gancho, cabo, sumir, value=2500)
    wear("traje-do-corujao", t("Traje do Corujão", "The Great Owl's suit"), "3a3f49", *hood("15171d", "15171d", 0.17), part("cape", "back", [0.62, 1.15, 0.03], [0, -0.02, -0.1], "101218"),
         part("sphere", "torso", [0.1, 0.1, 0.03], [0.055, 0.1, 0.115], "c9a24a", mirror=True), part("sphere", "torso", [0.04, 0.04, 0.03], [0.055, 0.1, 0.13], "15171d", mirror=True),
         part("cone", "torso", [0.05, 0.09, 0.03], [0, 0.055, 0.125], "c9a24a", [180, 0, 0]), part("box", "torso", [0.3, 0.2, 0.06], [0, 0.08, 0.075], "2a2e37"), belt("b08a34"), gloves("15171d"), boots("15171d"),
         part("cone", "handR", [0.03, 0.09, 0.06], [0.06, 0.12, 0], "15171d", [0, 0, -60], mirror=True), eyes="e8eef4")
    wear("traje-do-tico-tico", t("Traje do Tico-Tico", "The Sparrow's suit"), "8a3a24", domino("20242c"), part("cape", "back", [0.46, 0.72, 0.03], [0, -0.03, -0.1], "d8b45a"), part("box", "torso", [0.27, 0.2, 0.05], [0, 0.07, 0.08], "5a2418"),
         part("sphere", "torso", [0.07, 0.07, 0.03], [0.07, 0.11, 0.115], "d8b45a"), belt("d8b45a"), gloves("3a4a34"), boots("20242c"), part("box", "torso", [0.34, 0.05, 0.16], [0, 0.17, 0], "d8b45a"), eyes="e8eef4")
    wear("traje-da-corujinha", t("Traje da Corujinha", "The Owlet's suit"), "4a3f63", *hood("2b2440", "2b2440", 0.13), part("cape", "back", [0.5, 0.95, 0.03], [0, -0.03, -0.1], "2b2440"), part("sphere", "torso", [0.08, 0.08, 0.03], [0.045, 0.1, 0.11], "d8a83a", mirror=True),
         part("cone", "torso", [0.04, 0.07, 0.03], [0, 0.06, 0.115], "d8a83a", [180, 0, 0]), belt("d8a83a"), gloves("d8a83a"), boots("d8a83a"), eyes="e8eef4")
    wear("traje-do-grauna", t("Traje do Graúna", "The Blackbird's suit"), "14161e", domino("2f7fd0"), part("box", "torso", [0.34, 0.06, 0.05], [0, 0.13, 0.09], "2f7fd0", [0, 0, 0], 0.3), part("cone", "torso", [0.16, 0.14, 0.04], [0, 0.07, 0.1], "2f7fd0", [180, 0, 0], 0.3),
         part("cylinder", "back", [0.035, 0.5, 0.035], [0.06, 0.04, -0.13], "8a929c", [0, 0, 32]), part("cylinder", "back", [0.035, 0.5, 0.035], [-0.06, 0.04, -0.13], "8a929c", [0, 0, -32]), gloves("2f7fd0"), boots("14161e"), belt("2a2e37"), eyes="e8eef4")


def rogues():
    """Cada um domina um pedaço da noite com a própria ferramenta; só dois têm o corpo mudado."""
    t(TOOL, "tool of someone who rules the night")
    gas = effect("gas-espalha", "burst", ["8fd45a", "3a7a2a", "e8ffd0"], 1400, hz=190, scale=3, light=1)
    medo = effect("medo-sopra", "breath", ["d8a84a", "6a3a1a", "fff0c0"], 900, hz=110, width=1.8)
    tiro = effect("tiro-risca", "projectile", ["ffd9a0", "c88a3a", "ffffff"], 400, "saw", 480, width=0.1, light=2)
    prende = effect("laco-prende", "tether", ["a8b0b8", "4a5058", "ffffff"], 900, "saw", 360, width=0.06, light=0.5)
    cipo = effect("cipo-cresce", "tether", ["4fae4a", "1f5a24", "b8f0a0"], 1100, hz=150, width=0.12, light=0.8)
    raio = effect("pergunta-acende", "beam", ["6affb0", "1a9a5a", "ffffff"], 500, "saw", 600, width=0.08, light=3)
    sobe = effect("disfarce-veste", "transform", ["6a6470", "2a2630", "d8d0e0"], 450, hz=150, scale=1.1, light=0.6)
    cresce = effect("corpo-cresce", "transform", ["5a8a4a", "24401f", "c8f0a8"], 900, hz=60, scale=1.5, light=1)
    capa = effect("guarda-chuva-abre", "trail", ["2a2a34", "101018", "c8c8d8"], 900, hz=180, width=0.5, light=0.2, intensity=0.8)
    some = effect("noite-engole", "ground", ["12141c", "05060a", "4a3a58"], 900, hz=70, light=0, intensity=1)

    def own(tool, name, en, tokens, cost, cast, known, known_en, also=()):
        source = t(tool.replace("-", " "), en[1])
        ident = power(name[0], t(name[1], en[0]), source, tokens, cost, cast, suit("roupa-" + tool, t(known, known_en), sobe), reserve=True)
        return [ident, *also]

    item("flor-de-gas", [solid("Sphere", 70, 70, 50, 2, 3), solid("Cylinder", 20, 20, 90, 2, 3, z=-60)], *own("flor-de-gas", ("gas-da-gargalhada", "Gás da gargalhada"), ("Laughing gas", "gas flower"), ["combat.burst:veneno:4:12:9"], 10, (gas, 300, 1400, 3500), "o Engraçadão", "the Funnyman",
         [power("carta-de-aco", t("Carta de aço", "Steel card"), "flor de gas", ["combat.projectile:impact:40:22:9"], 4, (tiro, 120, 400, 700))]))
    item("guarda-chuva-de-tiro", [solid("Cylinder", 30, 30, 820, 2, 1), solid("Sphere", 60, 60, 60, 3, 3, z=430)], *own("guarda-chuva-de-tiro", ("tiro-de-guarda-chuva", "Tiro de guarda-chuva"), ("Umbrella shot", "gun umbrella"), ["combat.projectile:impact:60:40:16"], 8, (tiro, 250, 400, 1500), "o Pinguço", "the Tippler",
         [power("descer-de-guarda-chuva", t("Descer de guarda-chuva", "Umbrella drop"), "guarda chuva de tiro", ["movement.glide:2:6"], 2, (capa, 150, 900, 800))]))
    item("bengala-da-pergunta", [solid("Cylinder", 26, 26, 900, 3, 1), solid("Sphere", 70, 70, 70, 3, 3, z=470)], *own("bengala-da-pergunta", ("raio-da-pergunta", "Raio da pergunta"), ("Question ray", "question cane"), ["combat.beam:choque:30:13"], 9, (raio, 250, 500, 1800), "o Adivinha", "the Guesser",
         [power("enigma-que-prende", t("Enigma que prende", "Riddle trap"), "bengala da pergunta", ["combat.grab:12:6000"], 10, (prende, 300, 900, 5000))]))
    item("garras-da-gatuna", [solid("Cylinder", 90, 90, 110, 2, 3), solid("Capsule", 20, 20, 60, 0, 1, z=80)], *own("garras-da-gatuna", ("garras-na-parede", "Garras na parede"), ("Claws on the wall", "cat thief claws"), ["movement.climb:5"], 2, (prende, 80, 500, 400), "a Gatuna", "the Cat Thief",
         [power("chicote-que-enrola", t("Chicote que enrola", "Coiling whip"), "garras da gatuna", ["combat.grab:7:4000"], 7, (prende, 200, 900, 3000)),
          power("pulo-de-gato", t("Pulo de gato", "Cat leap"), "garras da gatuna", ["movement.leap:10:4"], 4, (capa, 80, 700, 600)),
          power("passo-de-veludo", t("Passo de veludo", "Velvet step"), "garras da gatuna", ["stealth.shadow:30"], 8, (some, 250, 200, 5000), seen=None)]))
    item("gas-do-medo", [solid("Cylinder", 80, 80, 200, 2, 1), solid("Cylinder", 30, 30, 50, 2, 1, z=120)], *own("gas-do-medo", ("sopro-do-medo", "Sopro do medo"), ("Breath of fear", "fear gas"), ["spell.torment:9:4"], 12, (medo, 300, 900, 3500), "o Espanta-Gente", "the Crowd Scarer"))
    item("sementes-da-urtiga", [solid("Box", 120, 90, 60, 2, 3)], *own("sementes-da-urtiga", ("cipo-que-prende", "Cipó que prende"), ("Binding vine", "nettle seeds"), ["combat.grab:14:7000"], 10, (cipo, 250, 1100, 5000), "a Urtiga", "the Nettle",
         [power("polen-que-arde", t("Pólen que arde", "Stinging pollen"), "sementes da urtiga", ["combat.burst:veneno:4:14:10"], 11, (gas, 300, 1400, 3500))]))
    item("lamina-da-liga", [solid("Box", 50, 8, 780, 0, 1), solid("Cylinder", 34, 34, 180, 0, 3, z=-480)], *own("lamina-da-liga", ("adaga-da-liga", "Adaga da liga"), ("League dagger", "league blade"), ["combat.projectile:corte:22:32:13"], 6, (tiro, 120, 400, 900), "a Cabeça da Liga", "the Head of the League",
         [power("manto-da-liga", t("Manto da liga", "League shroud"), "lamina da liga", ["stealth.shadow:60"], 8, (some, 250, 200, 4000), seen=None)]))
    veneno = power("veneno-nas-veias", t("Veneno nas veias", "Venom in the veins"), t("bomba de veneno", "venom pump"), ["attribute.strength:1.5"], reserve=True, form={
        "Id": "corpo-de-veneno", "EffectId": cresce, "Persona": t("o Quebra-Costas", "the Backsnapper"), "Effects": ["attribute.strength:5", "combat.resist:all:45"], "Costs": ["energy.spend:30"], "Loss": ["asleep"], "Scale": 1.25, "DurationMs": 240000, "CooldownMs": 120000})
    item("bomba-de-veneno", [solid("Box", 200, 90, 260, 3, 1), solid("Cylinder", 24, 24, 420, 2, 3, x=90)], veneno)
    power("pele-de-jacare", t("Pele de jacaré", "Alligator hide"), t("doença de pele", "skin disease"), ["attribute.strength:2.5", "combat.resist:all:40"], form=suit("corpo-de-jacare", t("o Jacaré", "the Gator"), cresce, "combat.resist:all:50", Scale=1.15), reserve=True)
    power("corpo-de-tanque", t("Corpo de tanque", "Tank body"), t("soro de quartel", "barracks serum"), ["attribute.strength:3", "combat.resist:impact:50"], form=suit("terno-do-arrasa-quarteirao", t("o Arrasa-Quarteirão", "the Block Wrecker"), sobe, "combat.resist:all:40"), reserve=True)

    wear("roupa-flor-de-gas", "o Engraçadão", "5a2a78", part("box", "head", [0.13, 0.03, 0.04], [0, -0.035, 0.11], "c8202a"), part("sphere", "head", [0.26, 0.16, 0.26], [0, 0.13, -0.02], "4aa83a"), part("sphere", "torso", [0.07, 0.07, 0.05], [0.1, 0.13, 0.12], "f0d030", glow=0.4),
         part("box", "torso", [0.14, 0.24, 0.03], [0, 0.04, 0.115], "e88a2a"), part("box", "torso", [0.05, 0.16, 0.03], [0, 0.07, 0.135], "3a8a3a"), gloves("e8e4f0"), boots("241a2a"))
    wear("roupa-guarda-chuva-de-tiro", "o Pinguço", "1c1c24", part("cylinder", "head", [0.2, 0.22, 0.2], [0, 0.26, 0], "121218"), part("cylinder", "head", [0.3, 0.02, 0.3], [0, 0.15, 0], "121218"), part("cone", "head", [0.05, 0.13, 0.05], [0, 0.01, 0.15], "d8a070", [90, 0, 0]),
         part("box", "torso", [0.18, 0.26, 0.04], [0, 0.03, 0.11], "f0ece0"), part("box", "torso", [0.1, 0.04, 0.04], [0, 0.14, 0.135], "7a2a8a"), part("cylinder", "handR", [0.03, 0.8, 0.03], [0, -0.2, 0.05], "2a2a34"), part("cone", "handR", [0.1, 0.5, 0.1], [0, -0.28, 0.05], "3a2a4a", [180, 0, 0]))
    wear("roupa-bengala-da-pergunta", "o Adivinha", "1f7a3a", domino("5a2a7a"), part("sphere", "head", [0.27, 0.13, 0.27], [0, 0.15, 0], "1f7a3a"), part("cylinder", "head", [0.36, 0.02, 0.36], [0, 0.12, 0], "1f7a3a"), part("ring", "torso", [0.1, 0.03, 0.1], [0, 0.1, 0.12], "d8f0a0", [90, 0, 0], 0.5),
         part("box", "torso", [0.03, 0.06, 0.02], [0, 0.03, 0.125], "d8f0a0", glow=0.5), part("sphere", "torso", [0.03, 0.03, 0.02], [0, -0.02, 0.125], "d8f0a0", glow=0.5), gloves("5a2a7a"), part("cylinder", "handR", [0.03, 0.85, 0.03], [0, -0.2, 0.05], "c9a24a"))
    wear("roupa-garras-da-gatuna", "a Gatuna", "16161c", *hood("16161c", "16161c", 0.09), part("sphere", "head", [0.07, 0.05, 0.03], [0.05, 0.04, 0.115], "8a929c", mirror=True), belt("8a929c"), gloves("16161c"), boots("16161c"),
         part("cone", "handR", [0.015, 0.06, 0.015], [0.02, -0.03, 0.03], "d8dce2", [180, 0, 0], mirror=True), part("ring", "waist", [0.1, 0.03, 0.1], [0.17, -0.05, 0], "3a2a20", [0, 0, 90]), eyes="9fe08a")
    wear("roupa-gas-do-medo", "o Espanta-Gente", "6a5232", part("sphere", "head", [0.26, 0.27, 0.26], [0, 0.03, 0], "a8884e"), part("sphere", "head", [0.055, 0.055, 0.03], [0.055, 0.05, 0.12], "ff9a2a", glow=1.2, mirror=True), part("box", "head", [0.15, 0.015, 0.03], [0, -0.05, 0.125], "3a2a18"),
         part("cone", "head", [0.24, 0.26, 0.24], [0, 0.26, -0.01], "4a3820"), part("cylinder", "head", [0.44, 0.02, 0.44], [0, 0.15, 0], "4a3820"), part("ring", "head", [0.24, 0.05, 0.24], [0, -0.11, 0], "8a6a3a"), part("ring", "handR", [0.14, 0.06, 0.14], [0, 0.1, 0], "d8b45a", mirror=True), belt("8a6a3a"))
    wear("roupa-sementes-da-urtiga", "a Urtiga", "2f6a34", part("ring", "head", [0.28, 0.06, 0.28], [0, 0.1, 0], "4fae4a"), part("cone", "torso", [0.12, 0.16, 0.05], [0.1, 0.17, 0.02], "4fae4a", [0, 0, -50], mirror=True), part("ring", "handR", [0.11, 0.05, 0.11], [0, 0.16, 0], "4fae4a", mirror=True),
         part("ring", "footR", [0.13, 0.05, 0.13], [0, 0.16, 0], "4fae4a", mirror=True), part("ring", "waist", [0.31, 0.06, 0.25], [0, 0, 0], "4fae4a"), part("sphere", "head", [0.07, 0.07, 0.07], [0.11, 0.13, 0.05], "d8305a"), eyes="a8f080")
    wear("roupa-lamina-da-liga", "a Cabeça da Liga", "1f3a30", part("cape", "back", [0.6, 1.1, 0.03], [0, -0.02, -0.1], "123024"), part("cone", "torso", [0.16, 0.22, 0.08], [0.15, 0.16, 0], "c9a24a", [0, 0, -70], mirror=True), belt("c9a24a"), part("box", "torso", [0.06, 0.3, 0.03], [0, 0.04, 0.115], "c9a24a"),
         part("box", "handR", [0.02, 0.05, 0.85], [0, 0.0, 0.42], "d8dce2"), part("box", "handR", [0.14, 0.03, 0.04], [0, 0, 0.05], "c9a24a"), gloves("10201a"), boots("10201a"), eyes="a0f0c0")
    wear("corpo-de-veneno", t("Corpo de veneno", "Venom body"), "2a2a2e", part("sphere", "head", [0.27, 0.28, 0.27], [0, 0.04, 0], "1c1c20"), part("sphere", "head", [0.06, 0.05, 0.03], [0.055, 0.05, 0.125], "e83a3a", glow=0.8, mirror=True), part("box", "head", [0.05, 0.2, 0.03], [0, 0.07, 0.125], "e8e4e0"),
         part("cylinder", "back", [0.04, 0.4, 0.04], [0.08, 0.14, -0.12], "6adf4a", [20, 0, 0], 0.8, True), part("box", "back", [0.22, 0.26, 0.1], [0, 0, -0.14], "4a4a52"), part("ring", "handR", [0.14, 0.05, 0.14], [0, 0.14, 0], "6adf4a", glow=0.6, mirror=True), belt("4a4a52"))
    forms[-1]["scale"] = 1.25
    wear("corpo-de-jacare", t("Corpo de jacaré", "Alligator body"), "4f6a3a", part("box", "head", [0.18, 0.1, 0.2], [0, -0.02, 0.14], "5a7842"), part("cone", "head", [0.02, 0.05, 0.02], [0.06, -0.08, 0.2], "f0ecd8", [180, 0, 0], mirror=True), part("cone", "back", [0.07, 0.12, 0.07], [0, 0.14, -0.13], "3a5028", [-90, 0, 0]),
         part("cone", "back", [0.07, 0.12, 0.07], [0, 0, -0.14], "3a5028", [-90, 0, 0]), part("cone", "waist", [0.16, 0.7, 0.16], [0, -0.1, -0.35], "4f6a3a", [-110, 0, 0]), part("cone", "handR", [0.03, 0.08, 0.03], [0.02, -0.05, 0.03], "e8e0c8", [180, 0, 0], mirror=True), eyes="ffd040")
    forms[-1]["scale"] = 1.15
    wear("terno-do-arrasa-quarteirao", t("Terno do chefe", "The boss's suit"), "e4e0d8", part("box", "torso", [0.14, 0.26, 0.03], [0, 0.03, 0.115], "2a2a30"), part("box", "torso", [0.045, 0.2, 0.03], [0, 0.05, 0.13], "a8202a"), part("sphere", "torso", [0.04, 0.04, 0.03], [0.1, 0.13, 0.12], "a8202a"),
         part("ring", "handR", [0.06, 0.025, 0.06], [0, 0, 0.02], "d8b45a", glow=0.3, mirror=True), boots("2a2a30"))


def box(at, size, color, **more):
    return {"shape": "box", "at": at, "size": size, "color": color, **more}


def rain(area, seed, color="9fb0c8"):
    return {"shape": "box", "at": [0, 5, 0], "to": [0, -4, 0], "size": [0.012, 0.5, 0.012], "color": color, "alpha": 0.4, "copies": {"count": 260, "area": area, "vary": 0.7, "seed": seed}}


def film():
    """A origem em dez planos, sem mostrar violência: a criança, a chuva, os anos fora, o vulto na janela e o telhado."""
    dusk, lamp = {"top": "0a0d18", "low": "232838", "stars": 0}, {"color": "a8b8d8", "energy": 0.8, "from": [-4, 8, 5], "ambient": 0.45}
    boy = {"age": 8, "sex": "Male", "skin": "e0b898", "hair": "1a1614", "top": "2a3040", "pants": "20242c"}
    father = {"age": 38, "sex": "Male", "skin": "dcb090", "hair": "1a1614", "top": "1a1c22", "pants": "16181c"}
    mother = {"age": 35, "sex": "Female", "skin": "e4bea0", "hair": "3a2418", "top": "4a3a5a", "dress": True}
    brick, wet = "3a302c", "20242c"
    alley = [box([0, -0.05, 0], [30, 0.1, 40], wet), box([-3.4, 5, -4], [0.4, 10, 30], brick, second="241e1c"), box([3.4, 5, -4], [0.4, 10, 30], "352c2a"), box([0, 5, -18], [8, 10, 0.4], "2a2422"),
             box([-2.6, 0.6, -3], [1, 1.2, 1.8], "2c4438"), {"shape": "cylinder", "at": [2.7, 1.9, 1], "size": [0.09, 3.8, 0.09], "color": "1c1e22"}, {"shape": "sphere", "at": [2.5, 3.9, 1], "size": [0.35, 0.35, 0.35], "color": "ffe0a8", "glow": 2.6}]
    skyline = [{"shape": "box", "skin": "windows", "at": [0, 9, -60], "size": [7, 30, 7], "color": "181b24", "second": "ffcf80", "copies": {"count": 46, "area": [130, 6, 36], "vary": 0.6, "seed": 15}}, box([0, -6, -60], [300, 2, 200], "0e1016")]
    shots = [
        {"seconds": 6, "fade": 1, "text": t("Goteira City. Naquela noite, a família Uéine saiu do cinema pela porta dos fundos.", "Dripham City. That night the Uéine family left the movies through the back door."), "sky": dusk, "light": lamp, "fog": 0.02,
         "camera": {"from": [0, 2.3, 9], "to": [0, 1.7, 6.4], "look": [0, 1.2, 0], "lookTo": [0, 1.1, -1], "fov": 48}, "pieces": [*alley, rain([7, 5, 16], 3)],
         "people": [{**father, "at": [-0.7, 0, -5], "to": [-0.7, 0, -0.6], "pose": "walk"}, {**boy, "at": [0, 0, -5], "to": [0, 0, -0.6], "pose": "walk"}, {**mother, "at": [0.7, 0, -5], "to": [0.7, 0, -0.6], "pose": "walk"}]},
        {"seconds": 5, "text": t("Alguém esperava no escuro. Queria o colar.", "Someone was waiting in the dark. He wanted the necklace."), "sky": dusk, "light": {**lamp, "energy": 0.5}, "fog": 0.03,
         "camera": {"from": [1.6, 1.5, 2.6], "to": [1.1, 1.4, 1.9], "look": [-0.6, 1.3, -5], "lookTo": [-0.4, 1.3, -5], "fov": 44, "shake": 0.1}, "pieces": [*alley, rain([7, 5, 16], 4)],
         "people": [{"age": 30, "sex": "Male", "skin": "1a1a1e", "hair": "0e0e10", "top": "0e0f13", "pants": "0c0d10", "at": [-0.4, 0, -6.5], "to": [-0.4, 0, -4.6], "pose": "walk"}]},
        {"seconds": 5, "flash": 0.3, "text": t("As pérolas rolaram até o bueiro.", "The pearls rolled down to the drain."), "sky": dusk, "light": lamp, "fog": 0.02, "camera": {"from": [0.6, 0.5, 2.2], "to": [0.3, 0.3, 1.5], "look": [0, 0.05, 0], "lookTo": [0, 0.02, 0], "fov": 40, "blur": 0.5},
         "pieces": [*alley, {"shape": "sphere", "at": [0, 0.5, 0], "to": [0.5, 0.04, 0.5], "size": [0.05, 0.05, 0.05], "color": "f4efe6", "glow": 0.3, "copies": {"count": 22, "area": [1.6, 0.3, 1.2], "vary": 0.3, "seed": 9}}, rain([6, 4, 6], 5)]},
        {"seconds": 6, "text": t("Ele tinha oito anos. Um guarda pôs o casaco nos ombros dele e ficou ali, calado.", "He was eight. A policeman put his coat around him and stayed there, silent."), "sky": dusk, "light": {"color": "90a8e0", "energy": 0.9, "from": [5, 5, 4], "ambient": 0.5}, "fog": 0.02,
         "camera": {"from": [2.4, 1.3, 4.6], "to": [1.6, 1.2, 3.7], "look": [0, 0.8, 0], "lookTo": [0, 0.8, 0], "fov": 42}, "pieces": [*alley, box([-2.2, 2.3, -9], [1.4, 0.2, 0.5], "3a6aff", glow=3), rain([7, 5, 10], 6)],
         "people": [{**boy, "at": [0, 0, 0], "pose": "ground", "top": "4a4030"}, {"age": 31, "sex": "Male", "skin": "dcb090", "hair": "6a4a2c", "top": "24345a", "pants": "1a2440", "at": [0.75, 0, -0.35], "yaw": -35, "pose": "stand"}]},
        {"seconds": 6, "text": t("Alfredo o criou naquela casa grande demais. O menino não dormia: fazia perguntas.", "Alfredo raised him in that oversized house. The boy did not sleep: he asked questions."), "sky": {"top": "12182a", "low": "3a4460", "stars": 0.3}, "light": {"color": "ffc890", "energy": 0.9, "from": [-3, 2, 3], "ambient": 0.4},
         "camera": {"from": [-3.6, 1.9, 5], "to": [-2.6, 1.7, 4.2], "look": [0, 1, -1], "lookTo": [0, 1, -1], "fov": 48},
         "pieces": [box([0, -0.05, 0], [16, 0.1, 14], "3a2618"), box([0, 3, -4], [14, 6, 0.3], "4a3a30"), box([0, 2.6, -3.8], [3, 4.2, 0.1], "26344e", glow=0.5), box([4.4, 1.5, -2.4], [0.8, 3, 2.4], "2c1c12"), box([4, 1.4, -2.4], [0.1, 0.4, 2.2], "7a3a2a"),
                    box([-4.4, 1, -3.4], [2.6, 2, 0.7], "5a5450"), box([-4.4, 0.55, -3.05], [1.5, 0.9, 0.1], "ff8a3a", glow=2.4), box([0, 0.01, 0], [4, 0.02, 3], "6a1f24")],
         "people": [{**boy, "at": [0.2, 0, -2.4], "yaw": 180, "pose": "stand"}, {"age": 42, "sex": "Male", "skin": "e4c0a4", "hair": "4a4240", "top": "16181c", "pants": "16181c", "at": [-1.4, 0, -1.2], "yaw": 130, "pose": "hold"}]},
        {"seconds": 6, "text": t("Aos dezoito foi embora. Aprendeu a cair, a seguir rastro, a esperar e a não matar.", "At eighteen he left. He learned to fall, to track, to wait, and never to kill."), "sky": {"top": "6a86a8", "low": "dce4ea", "stars": 0}, "light": {"color": "fff0dc", "energy": 1.2, "from": [5, 7, 4], "ambient": 0.7}, "fog": 0.008,
         "camera": {"from": [-6, 2.2, 9], "to": [-3.5, 1.9, 7], "look": [0, 1.2, -2], "lookTo": [0, 1.2, -2], "fov": 50},
         "pieces": [box([0, -0.05, 0], [80, 0.1, 60], "e4eaf0"), {"shape": "cone", "skin": "rock", "at": [0, 9, -46], "size": [34, 26, 34], "color": "8a96a4", "second": "eef4fa", "copies": {"count": 9, "area": [120, 2, 22], "vary": 0.5, "seed": 2}}, box([0, 2.4, -7], [9, 0.4, 3], "6a2a20"), box([-3.6, 1.2, -7], [0.4, 2.4, 0.4], "5a2018"), box([3.6, 1.2, -7], [0.4, 2.4, 0.4], "5a2018"),
                    {"shape": "sphere", "at": [0, 4, 0], "to": [0.5, 0, 1], "size": [0.05, 0.05, 0.05], "color": "ffffff", "copies": {"count": 160, "area": [18, 6, 14], "vary": 0.5, "seed": 7}}],
         "people": [{"age": 22, "sex": "Male", "skin": "dcb090", "hair": "1a1614", "top": "3a3a40", "pants": "26262a", "at": [-0.9, 0, 0], "yaw": 90, "pose": "hold"}, {"age": 55, "sex": "Male", "skin": "c89a74", "hair": "9a9a98", "top": "1f3a30", "pants": "16241e", "at": [0.9, 0, 0], "yaw": -90, "pose": "hold"}]},
        {"seconds": 6, "text": t("Voltou com tudo, menos com um jeito de meter medo em quem não tinha medo de nada.", "He came back with everything but a way to frighten those who feared nothing."), "sky": dusk, "light": {"color": "ffb870", "energy": 0.8, "from": [-3, 3, 2], "ambient": 0.35},
         "camera": {"from": [2.8, 1.7, 4.2], "to": [1.9, 1.5, 3.2], "look": [0, 1, 0], "lookTo": [0, 1, 0], "fov": 44},
         "pieces": [box([0, -0.05, 0], [14, 0.1, 12], "3a2618"), box([0, 3, -3.6], [12, 6, 0.2], "40342c"), box([0, 2.7, -3.45], [3, 4.4, 0.1], "1c2840", glow=0.4), box([1.5, 0.4, 0.2], [1, 0.1, 0.6], "4a2e1c"), {"shape": "sphere", "at": [1.5, 1, 0.2], "size": [0.24, 0.24, 0.24], "color": "ffdc9a", "glow": 2.4}],
         "people": [{"age": 27, "sex": "Male", "skin": "dcb090", "hair": "1a1614", "top": "24262e", "pants": "1a1c20", "at": [0, 0, 0], "yaw": 25, "pose": "sit"}]},
        {"seconds": 5, "flash": 0.2, "text": t("Então uma coruja quebrou a vidraça.", "Then an owl crashed through the window."), "sky": dusk, "light": {"color": "c8d8ff", "energy": 1.1, "from": [0, 4, -6], "ambient": 0.35},
         "camera": {"from": [0, 1.6, 4], "to": [0, 1.8, 3.2], "look": [0, 2.4, -3], "lookTo": [0, 2.2, -2], "fov": 50, "shake": 0.5},
         "pieces": [box([0, -0.05, 0], [14, 0.1, 12], "3a2618"), box([-4, 3, -3.6], [5, 6, 0.2], "40342c"), box([4, 3, -3.6], [5, 6, 0.2], "40342c"), box([0, 2.6, -8], [5, 7, 0.1], "1c2840", glow=0.5),
                    {"shape": "sphere", "at": [0, 3, -4], "to": [0, 2, 1.6], "size": [0.34, 0.4, 0.34], "color": "8a7452"}, {"shape": "sphere", "at": [0, 3.24, -3.86], "to": [0, 2.24, 1.74], "size": [0.3, 0.26, 0.26], "color": "a89068"},
                    {"shape": "sphere", "at": [-0.08, 3.27, -3.7], "to": [-0.08, 2.27, 1.88], "size": [0.1, 0.1, 0.05], "color": "ffc830", "glow": 2}, {"shape": "sphere", "at": [0.08, 3.27, -3.7], "to": [0.08, 2.27, 1.88], "size": [0.1, 0.1, 0.05], "color": "ffc830", "glow": 2},
                    box([-0.75, 3.05, -4], [1.3, 0.05, 0.45], "7a6446", to=[-0.75, 2.05, 1.6], rot=[0, 0, -14]), box([0.75, 3.05, -4], [1.3, 0.05, 0.45], "7a6446", to=[0.75, 2.05, 1.6], rot=[0, 0, 14]),
                    box([0, 2.6, -3.4], [0.16, 0.22, 0.01], "b8d0f0", alpha=0.7, turn=[200, 90, 160], copies={"count": 70, "area": [2.6, 2.4, 0.6], "fly": 2, "vary": 0.7, "seed": 11})]},
        {"seconds": 6, "text": t("Poder nenhum. Só um cabo, uma capa, uma garagem secreta e a noite inteira.", "No powers. Just a cable, a cape, a secret garage and the whole night."), "sky": {"top": "05060a", "low": "10141e", "stars": 0}, "light": {"color": "8fb0e8", "energy": 0.9, "from": [3, 6, 4], "ambient": 0.3}, "fog": 0.02,
         "camera": {"from": [-4, 1.4, 6], "to": [-1.8, 1.6, 4.4], "look": [0, 1.3, 0], "lookTo": [0, 1.4, 0], "fov": 46},
         "pieces": [{"shape": "dome", "skin": "rock", "at": [0, -1, -4], "size": [26, 12, 26], "color": "2a2c32", "second": "15161a"}, box([0, -0.05, 0], [14, 0.1, 10], "24262c"), {"shape": "cylinder", "at": [0, 1.3, -2.6], "size": [1.5, 2.6, 1.5], "color": "a8c8f0", "alpha": 0.25, "glow": 0.5},
                    {"shape": "capsule", "at": [0, 1.15, -2.6], "size": [0.5, 1.7, 0.4], "color": "15171d"}, box([0, 1.1, -2.72], [0.9, 1.7, 0.06], "0c0e14"), box([4, 1.1, -2], [2.4, 1.5, 0.1], "4a9ad8", glow=1.4), box([4, 0.4, -1.6], [2.8, 0.1, 0.9], "3a3e46")],
         "people": [{"age": 28, "sex": "Male", "skin": "dcb090", "hair": "1a1614", "top": "24262e", "pants": "1a1c20", "at": [0, 0, -0.6], "yaw": 180, "pose": "stand"}]},
        {"seconds": 7, "fade": 1, "text": t("Quem domina a cidade não tem medo da lei. Vai ter medo de você.", "Those who rule the city do not fear the law. They will fear you."), "sky": {"top": "0a0c16", "low": "3a3040", "stars": 0}, "light": {"color": "b8c8f0", "energy": 0.9, "from": [-5, 7, 3], "ambient": 0.4}, "fog": 0.006,
         "camera": {"from": [-5, 3.2, 7], "to": [-2.4, 2.4, 9], "look": [0, 1.6, -4], "lookTo": [0.6, 1.7, -10], "fov": 52},
         "pieces": [*skyline, box([0, -0.4, 0], [5, 0.8, 5], "3a3c42"), box([0, 0.3, -2.3], [5, 0.6, 0.4], "4a4c54"), {"shape": "cone", "at": [2, 1.1, -2.4], "size": [0.6, 1.2, 0.9], "color": "54565e"}, {"shape": "capsule", "at": [0, 1, -1.2], "size": [0.55, 1.9, 0.42], "color": "15171d"}, {"shape": "sphere", "at": [0, 1.98, -1.2], "size": [0.28, 0.3, 0.28], "color": "15171d"},
                    {"shape": "cone", "at": [-0.1, 2.2, -1.2], "size": [0.08, 0.2, 0.08], "color": "15171d"}, {"shape": "cone", "at": [0.1, 2.2, -1.2], "size": [0.08, 0.2, 0.08], "color": "15171d"}, {"shape": "cone", "at": [0, 0.85, -1.05], "size": [1.5, 1.8, 0.5], "color": "0c0e14"}, rain([16, 6, 14], 8)]},
    ]
    return [{"id": "a-noite-de-goteira", "title": t("A noite de Goteira", "The night of Dripham City"), "order": 0, "people": ["Breno Uéine"], "shots": shots}]


def build():
    heroes(), rogues()
    films = film()
    blocks = {
        "Invention": {"Enabled": True}, "Crime": {"Enabled": True}, "Players": {"Impact": {}},
        "Extraordinary": {"Enabled": True, "Descriptors": powers, "CulturalResponses": [
            {"CultureId": 1, "Manifestation": NIGHT, "Response": t("olham para os telhados e falam baixo", "look up at the rooftops and lower their voices"), "Reaction": "awe:35"},
            {"CultureId": 1, "Manifestation": TOOL, "Response": t("correm para dentro e trancam a porta", "run inside and lock the door"), "Reaction": "hostility:55"}], "Origins": {"Artifacts": artifacts}},
        "Presentation": {"effects": effects, "forms": forms, "films": films}}
    name = t("A noite de Goteira", "The night of Dripham City")
    about = t("Ninguém tem poder: há quem tenha um cinto, uma capa e uma promessa. E há quem domine a noite, cada um com a sua ferramenta.", "Nobody has powers: some have a belt, a cape and a promise. Others rule the night, each with a tool of their own.")
    return {"format": 1, "id": "noite-de-goteira", "version": 1, "name": name, "description": about, "blocks": blocks, "texts": {"en_US": [[pt, TEXTS[pt]] for pt in sorted(TEXTS)]}}


if __name__ == "__main__":
    text = json.dumps(build(), ensure_ascii=False, indent=1) + "\n"
    if "--check" in sys.argv:
        sys.exit(0 if OUT.exists() and OUT.read_text(encoding="utf-8") == text else "scenarios/packs/noite-de-goteira/pack.json: rode python3 scripts/dark_pack.py")
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(text, encoding="utf-8")
    print(f"{len(powers)} poderes, {len(artifacts)} peças, {len(forms)} trajes, {len(effects)} efeitos, {len(text) // 1024} KB")
