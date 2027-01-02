"""#1534, #1281, #1541, #1367: a loja de roupa, o bar, o ônibus e os bairros de Goteira City e de Blefaven. Entra por último em `dark_city.py`: troca fachada por lugar que atende, põe quem falta para
atender e diz como cada bairro é tratado. Só dado: os lugares, os ofícios e as roupas são os do catálogo."""
from dark_people import F, M, couple, person

GOTEIRA, BLEFAVEN = 0, 1
# a fachada que sai: (cidade, tipo, x, y) -> (tipo do lugar, vagas, caixa, estoque, quem atende). A loja é mais rasa que a fachada: encosta na mesma calçada.
FRONTS = [
    (GOTEIRA, 237, 1724, 428, 310, 3, 300000, {"47": 90}, {"Ambrósio": "moda"}),
    (GOTEIRA, 237, 1884, 296, 311, 2, 400000, {"47": 60}, {"Jerônimo": "butique"}),
    (GOTEIRA, 239, 1808, 517, 312, 2, 90000, {"47": 70}, {"Romualdo": "brecho"}),
    (GOTEIRA, 239, 1716, 381, 315, 3, 200000, {"120": 70, "121": 30}, {"Narciso": "bar"}),
    (BLEFAVEN, 284, 1196, 512, 310, 2, 90000, {"47": 90}, {"Zuleide Ramalho": "moda"}),
    (BLEFAVEN, 283, 1294, 512, 315, 3, 200000, {"120": 70, "121": 30}, {"Genaro": "bar"}),
]
GARAGES = {GOTEIRA: {"Ubaldo Bonfim": "onibus", "Úrsula Bonfim": "onibus-tarde"}, BLEFAVEN: {"Zeferino Ramalho": "onibus"}}
# quem chega para atender: (cidade, a família); mora numa fachada de moradia
NEWCOMERS = [
    (GOTEIRA, couple(person("Úrsula Bonfim", F, 33), person("Ubaldo Bonfim", M, 36))),
    (BLEFAVEN, couple(person("Zuleide Ramalho", F, 38), person("Zeferino Ramalho", M, 42))),
]
# #1367: a polícia passa menos e a calçada é menos cuidada onde a renda é baixa; no bairro rico tudo custa mais. Vale a primeira área que contém o lugar.
AREAS = [
    {"Name": "Cidade Alta", "X": 1706, "Y": 218, "Width": 278, "Depth": 114, "Patrol": 1, "Prices": 1.25, "Upkeep": 1},
    {"Name": "Cidade Velha", "X": 1700, "Y": 484, "Width": 252, "Depth": 120, "Patrol": 0.4, "Prices": 0.85, "Upkeep": 0.5},
    {"Name": "Blefaven", "X": 1140, "Y": 462, "Width": 340, "Depth": 148, "Patrol": 0.5, "Prices": 0.9, "Upkeep": 0.6},
]


def clear(d):
    """As pessoas, os lugares e as casas saem com o resto da cidade; daqui são só os bairros."""
    d["Neighborhoods"]["Areas"] = [a for a in d["Neighborhoods"]["Areas"] if a["Name"] not in {b["Name"] for b in AREAS}]


def put_in_the_world(d, first_city, kinds, slugs):
    def leave(kind, city, **at):
        """Tira a fachada do chão e devolve onde ela estava."""
        gone = next(b for b in d["Buildings"] if (b["CityIndex"], b["BuildingTypeId"]) == (city + first_city, kind) and all(b[k] == v for k, v in at.items()))
        d["Buildings"].remove(gone)
        return gone

    def hire(place, staff):
        d["Workplaces"].append(place)
        d["CareerStart"] += [{"Member": who, "Career": career, "Level": 0, "Employer": len(d["Workplaces"]) - 1} for who, career in staff.items()]

    known = {m["Name"] for h in d["AuthoredHouseholds"] for m in h["Members"]}
    for city, family in NEWCOMERS:
        assert not known & {m["Name"] for m in family}, [m["Name"] for m in family]
        kind, at = (240, {"X": 1850, "Y": 517}) if city == GOTEIRA else (288, {})  # o hotel barato da cidade velha vira cortiço; em Blefaven, um edifício
        home = leave(kind, city, **at)
        _, wide, deep, _, _ = kinds[kind]
        d["AuthoredHouseholds"].append({"Settlement": slugs[city], "Members": family, "Home": {"X": home["X"], "Y": home["Y"], "Orientation": home["Orientation"], "Width": wide, "Depth": deep, "Floors": 3}})
    for city, front, x, y, kind, jobs, cash, stock, staff in FRONTS:
        was = leave(front, city, X=x, Y=y)
        deep = kinds[front][2]
        hire({"LocationTypeId": kind, "X": x, "Y": y if was["Orientation"] == 180 else y + deep - 6, "Orientation": was["Orientation"], "Late": True, "MaxVacancies": jobs, "Treasury": cash, "Stock": stock, "Prices": {}}, staff)
    for city, staff in GARAGES.items():
        home = d["Cities"][city + first_city]
        hire({"LocationTypeId": 316, "NoBuilding": True, "OffMap": True, "X": home["X"], "Y": home["Y"], "MaxVacancies": 2, "Treasury": 60000, "Stock": {}, "Prices": {}}, staff)
    d["Neighborhoods"]["Areas"] += AREAS
    for family in d["Organizations"]["Types"]:
        if spared := family.get("Racket", {}).get("Spares"):
            spared.append(316)  # a garagem fica fora do mapa: não há porta para cobrar
