#!/usr/bin/env python3
"""Gera as metrópoles prontas do menu (#1367): scenarios/periods/<id>.json. Uso: python3 scripts/metropole.py [--out pasta]

O arquivo gerado é dado comum de cenário: quem quiser edita à mão ou copia para fazer a cidade dele. O script só poupa escrever
centenas de moradores. Mesma cidade, mesmo arquivo: o sorteio é semeado. Parte de `bairro-das-horas` (a vida em casa de hoje) e
de `bairro` (tábua de vida, família, crime e doença de hoje)."""
import argparse
import itertools
import json
import pathlib
import random

ROOT = pathlib.Path(__file__).resolve().parent.parent
PERIODS = ROOT / "scenarios" / "periods"
WOMEN = """Adélia Alana Alice Aline Amanda Ana Anita Antônia Aurora Bárbara Beatriz Bianca Camila Carla Carolina Cecília Clara Clarice Cristina Dalva Daniela
Diana Dora Elaine Elisa Elza Emília Ester Eva Fabiana Fernanda Flávia Gilda Glória Heloísa Ilda Inês Iolanda Isabel Isadora Ivone Jamila Janaína Joelma Júlia
Juliana Lara Larissa Laura Leila Lídia Lívia Luana Lúcia Luísa Luzia Magali Maíra Manuela Mara Marcela Mariana Marina Marlene Marta Melissa Mirela Mônica Nádia
Natália Neusa Nina Noemi Olga Paloma Patrícia Paula Priscila Rafaela Raquel Regina Renata Rita Roberta Rosa Sabrina Sandra Sara Selma Sílvia Simone Sofia Sônia
Tainá Tatiana Tereza Valéria Vânia Vera Vitória Yara Zilda""".split()
MEN = """Abel Adão Adriano Alberto Alex Anderson André Ângelo Antônio Artur Augusto Benedito Benjamim Bernardo Bruno Caetano Caio Carlos Célio César Cícero
Dário Davi Diego Diogo Durval Edgar Edson Eduardo Elias Emanuel Enzo Érico Evandro Fábio Felipe Fernando Flávio Francisco Gabriel Geraldo Gilberto Guilherme
Heitor Hélio Hugo Igor Ícaro Isaías Ismael Ivan Jair Jaime João Joaquim Jonas Jorge José Júlio Lauro Leandro Leonardo Luan Lucas Luciano Luís Marcelo Márcio Marcos
Mário Mateus Mauro Miguel Milton Moacir Murilo Natan Nelson Nestor Nicolas Osvaldo Otávio Paulo Rafael Raimundo Raul Renan Renato Ricardo Roberto Rodrigo Rogério
Ronaldo Rubens Samir Sérgio Sidnei Silas Tadeu Tiago Tomás Valdir Vicente Vinícius Vítor Wagner Wilson Zeca""".split()
FAMILIES = """Abreu Aguiar Alencar Amaral Amorim Andrade Antunes Araújo Arruda Assis Azevedo Barbosa Barros Bastos Batista Bezerra Borges Braga Brito Bueno Cabral
Caldas Camargo Cardoso Carvalho Castro Cordeiro Correia Costa Coutinho Cunha Dantas Dias Duarte Esteves Falcão Farias Fonseca Freitas Furtado Garcia Gomes
Gouveia Guedes Guerra Lacerda Leal Leite Lemos Lima Lopes Macedo Machado Magalhães Maia Malta Marinho Marques Martins Medeiros Meireles Melo Mendes Menezes
Miranda Monteiro Moraes Moreira Moura Muniz Nascimento Neves Nogueira Novaes Nunes Pacheco Paiva Peixoto Pereira Pimentel Pinheiro Pinto Pires Porto Prado Prates
Queiroz Ramos Rangel Reis Rezende Ribeiro Rocha Rosário Sales Sampaio Santana Saraiva Serra Siqueira Soares Tavares Teixeira Toledo Torres Valença Vargas
Vasconcelos Veiga Viana Vieira Vilela Xavier""".split()
TRAITS = ["Extroversion", "Agreeableness", "Conscientiousness", "EmotionalStability", "Openness", "Ambition", "Loyalty", "Altruism", "Impulsivity", "RiskAversion"]
OFFICE, SCHOOL, FURNITURE, MARKET, SUPER, FAIR, SNACK, BISTRO, HOSPITAL, POLICE, SALON, FLATS, TENEMENT, CLOTHES, BOUTIQUE, THRIFT, SHOES, SPORTS, BAR, GARAGE = 2, 3, 4, 5, 6, 7, 8, 9, 33, 31, 32, 40, 41, 310, 311, 312, 313, 314, 315, 316  # de 10 a 24 são do pacote de magia; 30 é o quartel dos bombeiros
KITCHEN = ["fridge", "stove", "sink"]
BATH = ["shower", "toilet"]

# jobs e flats: o lugar de cada item de JOBS e FLATS_PLAN, (dx, dy) a partir do centro, em células, fora das ruas que a semente traça; o motor leva o prédio ao lote livre mais perto se o chão estiver tomado
CITIES = [
    dict(id="porto-aurora", seed=1367, size=112, width=160, lat=-23.0, name="Porto Aurora", era="Cidade grande, hoje",
         description="Uma cidade grande à beira-mar que não para. Tem prédio de apartamento, casa térrea e cortiço onde o aluguel cabe no bolso. Escolha uma vida e descubra quanto ela custa.",
         technology="Celular no bolso, hospital, delegacia, supermercado e conta para pagar todo mês.",
         temps=[24, 24.3, 23.6, 21.8, 19.2, 17.8, 17.3, 18.2, 19, 20.4, 21.8, 23.2],
         patches=[dict(X=0, Y=100, Width=160, Depth=12, Terrain=1, Water=True), dict(X=0, Y=96, Width=160, Depth=4, Terrain=3), dict(X=62, Y=30, Width=16, Depth=12, Terrain=1, Round=True)],
         names=dict(market="Mercado da Orla", market2="Mercadinho da Vila", office="Torre Aurora", office2="Escritórios do Cais", school="Escola do Farol", furniture="Loja Casa Clara",
                    super="Supermercado Maré Alta", snack="Lanchonete do Porto", bistro="Restaurante Vista Mar", hospital="Hospital da Baía", police="Delegacia do Centro", salon="Salão Espelho d'Água", clothes="Maré de Roupa", boutique="Ateliê do Mirante", thrift="Brechó do Mangue", shoes="Calçados Cais", sports="Esportes Brisa", bar="Bar Maré Cheia", fair="Feira da Praça"),
         districts=dict(centro="Centro", rico="Alto do Mirante", medio="Jardim das Palmas", pobre="Vila do Mangue"),
         jobs=[(-17, -11), (-51, 23), (7, -12), (8, 4), (-18, 22), (10, -42), (-9, -27), (-18, 8), (39, -25), (-18, -44), (-1, 23), (13, 25), (-16, 2, 180), (38, -31, 180), (-30, 17, 180), (-3, 17, 180), (24, -47, 180), (-35, -9, 90)],
         flats=[(-3, -42), (-51, -26), (39, -44), (39, 3), (-51, 6), (-34, 6), (-34, 23), (39, -12)], buildings=["Estrela do Mar", "Araucária", "Boa Vista", "Coqueiral"],
         east=111, streets=[(0, 55, 111, 3), (34, 0, 3, 100), (77, 0, 3, 100), (91, 0, 3, 100), (18, 0, 3, 100), (108, 0, 3, 100), (1, 0, 3, 100), (0, 41, 80, 2), (0, 71, 80, 2), (0, 24, 80, 2), (0, 89, 80, 2), (0, 8, 80, 2), (80, 70, 31, 2), (80, 40, 31, 2), (80, 23, 31, 2), (80, 88, 31, 2), (80, 7, 31, 2)],
         areas=[("pobre", 0, 42, 37, 48), ("pobre", 0, 90, 91, 10), ("rico", 77, 0, 83, 53), ("medio", 77, 53, 83, 47), ("centro", 0, 0, 160, 112)],
         poor=[(9, 92, 180), (23, 92, 180), (38, 92, 180), (47, 92, 180), (56, 92, 180), (65, 92, 180), (9, 44, 180), (81, 92, 180)]),
    dict(id="serra-clara", seed=2718, size=112, width=160, lat=-19.9, name="Serra Clara", era="Cidade grande, hoje",
         description="Capital no pé da serra, com parque no meio e rua cheia o dia todo. Tem quem more no prédio novo e quem divida um cortiço na baixada. Comece onde quiser e suba como puder.",
         technology="Celular no bolso, hospital, delegacia, supermercado e conta para pagar todo mês.",
         temps=[23.2, 23.4, 23, 21.8, 19.8, 18.6, 18.4, 20, 21.6, 22.6, 22.7, 22.8],
         patches=[dict(X=30, Y=66, Width=22, Depth=16, Terrain=1, Round=True), dict(X=37, Y=71, Width=8, Depth=6, Terrain=1, Water=True, Round=True)],
         names=dict(market="Mercado Central", market2="Mercearia da Baixada", office="Edifício Horizonte", office2="Escritórios da Serra", school="Escola Monte Verde", furniture="Móveis Bom Lar",
                    super="Supermercado Boa Colheita", snack="Lanchonete da Esquina", bistro="Restaurante Fogo Manso", hospital="Hospital da Serra", police="Delegacia da Praça", salon="Salão Bela Vista", clothes="Ponto da Serra", boutique="Ateliê Colina", thrift="Brechó da Baixada", shoes="Calçados Trilha", sports="Esportes Horizonte", bar="Bar do Trilho", fair="Feira do Parque"),
         districts=dict(centro="Centro", rico="Colina do Sol", medio="Bairro das Flores", pobre="Baixada"),
         jobs=[(-15, -30), (-46, 26), (17, -32), (17, 9), (-47, 11), (19, -48), (-47, -33), (-14, 28), (37, -29), (-47, -50), (3, 26), (18, 28), (-7, 24, 270), (32, -36, 180), (-15, 47), (-48, -17, 90), (-26, -36, 180), (-9, -36, 180)],
         flats=[(-15, -49), (-14, -17), (33, -49), (17, -17), (-47, 2), (-28, 27), (-28, 43), (34, -17)], buildings=["Manacá", "Horto", "Ipê Amarelo", "Quaresmeira"],
         east=106, streets=[(0, 35, 106, 3), (0, 77, 106, 3), (0, 92, 106, 3), (0, 17, 106, 3), (0, 2, 106, 3), (0, 109, 106, 3), (55, 0, 3, 112), (70, 0, 2, 80), (24, 0, 2, 80), (86, 0, 2, 80), (103, 0, 2, 80), (6, 0, 2, 80), (39, 38, 2, 33), (38, 0, 2, 38), (71, 80, 2, 32), (39, 80, 2, 32), (87, 80, 2, 32), (25, 80, 2, 32), (104, 80, 2, 32), (7, 80, 2, 32), (36, 72, 1, 8), (38, 70, 1, 2), (37, 71, 1, 2), (37, 75, 1, 5)],
         areas=[("pobre", 0, 38, 26, 54), ("pobre", 26, 80, 14, 14), ("pobre", 88, 80, 17, 14), ("pobre", 0, 94, 106, 18), ("rico", 72, 0, 88, 51), ("medio", 72, 51, 88, 61), ("centro", 0, 0, 160, 112)],
         poor=[(9, 96, 180), (17, 101, 0), (46, 96, 180), (59, 96, 180), (75, 96, 180), (90, 96, 180), (9, 49, 90), (90, 81, 180)]),
]
# a leste da cidade velha ficam os dois bairros de casas próprias: a mesma grade de quatro quadras por duas, a partir da coluna `east`. Cada quadra tem 20 por 20
BLOCK, ROAD, ROWS = 20, 3, [8, 31, 54, 77]


def east_streets(city):
    """As ruas dos bairros novos: uma entre cada fileira de quadras e uma de cada lado, todas ligadas à rua velha."""
    across = 2 * (BLOCK + ROAD)
    return [(city["east"], y - ROAD, across, ROAD) for y in [*ROWS, ROWS[-1] + BLOCK + ROAD]] + [(city["east"] + BLOCK + i * (BLOCK + ROAD), ROWS[0] - ROAD, ROAD, ROWS[-1] + BLOCK + 2 * ROAD - ROWS[0]) for i in range(2)]


def sites(city):
    """O lote de cada casa própria, por bairro: (x, y, virada). O rico tem terreno largo, um por lado da quadra; o médio, dois; o pobre ocupa as sobras perto da beira."""
    corners = [(city["east"] + i * (BLOCK + ROAD), y) for y in ROWS for i in range(2)]
    rich = [lot for x, y in corners[:4] for lot in ((x + 6, y + 2, 180), (x + 6, y + 10, 0))]
    middle = [lot for x, y in corners[4:] for dx in (1, 11) for lot in ((x + dx, y + 2, 180), (x + dx, y + 10, 0))]
    return dict(rico=rich, medio=middle, pobre=city["poor"])


# quanto a cidade cuida de cada bairro: a ronda que passa, o preço das lojas e a rua que se conserta
CARE = dict(rico=dict(Patrol=1, Prices=1.3, Upkeep=1), medio=dict(Patrol=0.7, Prices=1, Upkeep=0.9), pobre=dict(Patrol=0.3, Prices=0.9, Upkeep=0.5), centro=dict(Patrol=1, Prices=1, Upkeep=1))


# os locais de trabalho: (nome, tipo, vagas, caixa, estoque, preços)
FOOD = {"1": 6000, "2": 6000, "4": 900, "47": 160, "60": 320, "62": 90}
FOOD_PRICES = {"1": 4, "2": 2, "4": 2, "47": 35, "60": 2, "62": 2}
JOBS = [
    ("market", MARKET, 12, 90000, FOOD, FOOD_PRICES), ("market2", MARKET, 8, 50000, FOOD, FOOD_PRICES),
    ("office", OFFICE, 40, 5200000, {}, {}), ("office2", OFFICE, 30, 3600000, {}, {}), ("school", SCHOOL, 16, 1400000, {}, {}),
    ("furniture", FURNITURE, 10, 600000, None, {}), ("super", SUPER, 14, 1500000, {"1": 1200}, {"1": 2}),
    ("snack", SNACK, 6, 300000, {"3": 60}, {"3": 9}), ("bistro", BISTRO, 8, 450000, {"3": 60}, {"3": 15}),
    ("hospital", HOSPITAL, 20, 3200000, {}, {}), ("police", POLICE, 12, 1700000, {}, {}), ("salon", SALON, 6, 300000, {}, {}),
    ("clothes", CLOTHES, 5, 500000, {"47": 90}, {}), ("boutique", BOUTIQUE, 3, 500000, {"47": 60}, {}), ("thrift", THRIFT, 2, 120000, {"47": 70}, {}),  # #1534
    ("shoes", SHOES, 3, 300000, {"47": 40}, {}), ("sports", SPORTS, 3, 300000, {"47": 40}, {}), ("bar", BAR, 4, 300000, {"120": 70, "121": 30}, {}),  # #1281
]
FURNITURE_STOCK = {str(i): n for i, n in {20: 4, 21: 3, 22: 8, 23: 4, 24: 6, 25: 3, 26: 3, 27: 4, 28: 3, 29: 3, 30: 3, 31: 4, 32: 3, 33: 6, 34: 5, 35: 5, 36: 5, 37: 3, 38: 4, 39: 5, 41: 2, 42: 2, 43: 3,
                                          44: 2, 45: 2, 46: 2, 48: 3, 49: 3, 50: 2, 40: 300, 61: 30}.items()}
# (bairro, tipo, largura, fundo, andares, vagas, aluguel)
FLATS_PLAN = [
    ("centro", FLATS, 12, 9, 3, 420), ("centro", FLATS, 12, 9, 3, 440), ("centro", FLATS, 12, 9, 3, 460), ("centro", FLATS, 12, 9, 3, 380),
    ("pobre", TENEMENT, 10, 8, 2, 130), ("pobre", TENEMENT, 10, 8, 2, 130), ("pobre", TENEMENT, 10, 8, 2, 120),
    ("rico", FLATS, 12, 10, 3, 720),
]
HOUSE = dict(rico=dict(Width=9, Depth=8, Floors=2), medio=dict(Width=8, Depth=7, Floors=1), pobre=dict(Width=8, Depth=7, Floors=1))
CAPACITY = {FLATS: 6, TENEMENT: 4}


def people(rng, city):
    """As famílias: (bairro, moradia de aluguel ou nada, membros). Gente de todo jeito: casal, mãe sozinha, avó com neto, amigos que dividem."""
    used, out = set(), []

    def person(age, sex, family):
        while True:
            name = f"{rng.choice(WOMEN if sex == 'Female' else MEN)} {family}"
            if name not in used:
                break
        used.add(name)
        base = {t: max(8, min(94, round(rng.gauss(52, 17)))) for t in TRAITS}
        old = max(0, min(100, 10 + (age - 30) * 2 + rng.randint(-8, 8)))
        look = dict(SkinTone=tone + rng.randint(-6, 6), HairTone=old if age > 45 else rng.randint(4, 60), HairCurl=curl + rng.randint(-8, 8), Build=rng.randint(28, 74), EyeTone=rng.randint(20, 85),
                    FaceShape=rng.randint(25, 75), Outfit=rng.randint(0, 5), BodyFrame=rng.randint(30, 72))
        p = dict(Name=name, Sex=sex, AgeYears=age)
        if age >= 16:
            p["ProfessionId"] = 1
        return p | dict(Personality=base, Appearance=look)

    homes = []
    for i, (district, kind, *_rest, rent) in enumerate(FLATS_PLAN):
        homes += [(district, i)] * (CAPACITY[kind] - 1)  # sobra uma vaga anunciada em cada prédio
    homes += [("medio", None)] * 14 + [("rico", None)] * 7 + [("pobre", None)] * 7
    for district, flat in homes:
        family = rng.choice(FAMILIES)
        tone, curl = rng.randint(14, 86), rng.randint(12, 86)
        kind = rng.choices(["casal", "filhos", "mae", "avos", "so", "irmaos"], weights=dict(centro=[4, 3, 1, 1, 4, 2], rico=[3, 6, 1, 2, 1, 0], medio=[2, 7, 2, 2, 0, 1], pobre=[1, 6, 4, 3, 1, 2])[district])[0]
        members = []
        if kind in ("casal", "filhos"):
            age = rng.randint(27, 52)
            members = [person(age, "Female", family), person(min(63, max(24, age + rng.randint(-3, 6))), "Male", family)]
            members[0]["Spouse"], members[1]["Spouse"] = 1, 0
            if kind == "filhos":
                for _ in range(rng.randint(1, 3 if district == "pobre" else 2)):
                    child = person(rng.randint(1, max(2, min(17, age - 23))), rng.choice(["Female", "Male"]), family)
                    members.append(child | dict(Mother=0, Father=1))
        elif kind == "mae":
            age = rng.randint(28, 48)
            members = [person(age, "Female", family)]
            for _ in range(rng.randint(1, 2)):
                members.append(person(rng.randint(2, min(17, age - 20)), rng.choice(["Female", "Male"]), family) | dict(Mother=0))
        elif kind == "avos":
            age = rng.randint(66, 79)
            members = [person(age, "Female", family), person(rng.randint(30, age - 25), rng.choice(["Female", "Male"]), family) | dict(Mother=0)]
        elif kind == "so":
            members = [person(rng.randint(23, 60), rng.choice(["Female", "Male"]), family)]
        else:
            members = [person(rng.randint(20, 34), "Female", family), person(rng.randint(20, 34), "Male", family)]
        out.append((district, flat, members))
    return out


def hire(rng, families):
    """Quem já começa empregado. Os cargos bons vão mais para quem mora bem; uma parte começa sem emprego, e mais na periferia."""
    careers = {c["id"]: c for file in ("careers", "fashion", "nightlife", "transit") for c in json.loads((ROOT / f"scenarios/catalog/{file}.json").read_text("utf-8-sig"))["Careers"]["careers"]}
    seats = [("escritorio", 2, 22), ("escritorio", 3, 14), ("vigia", 2, 2), ("ensino", 4, 9), ("comercio", 0, 2), ("caixa", 0, 4), ("comercio", 1, 1), ("caixa", 1, 3), ("vendas", 5, 3), ("marcenaria", 5, 1),
             ("reparos", 5, 1), ("supermercado", 6, 8), ("lanchonete", 7, 3), ("cozinha", 8, 4), ("enfermagem", 9, 11), ("seguranca-publica", 10, 7), ("beleza", 11, 3),
             ("moda", 12, 3), ("butique", 13, 2), ("brecho", 14, 1), ("calcados", 15, 1), ("esportes", 16, 1), ("bar", 17, 2)]
    jobs = [(c, e) for c, e, n in seats for _ in range(n)]
    pay = {c: max(level.get("wagePerHour", 0) for level in careers[c]["levels"]) for c, _, _ in seats}
    luck = dict(rico=0.0, medio=0.35, centro=0.4, pobre=0.8)
    workers = [(luck[d] + rng.random() * 0.6, d, p) for d, _, ms in families for p in ms if 20 <= p["AgeYears"] <= 62]
    workers = [w for w in workers if rng.random() < dict(rico=0.9, medio=0.93, centro=0.93, pobre=0.8)[w[1]]]
    workers.sort(key=lambda w: (w[0], w[2]["Name"]))
    while len(jobs) > len(workers):  # falta gente: quem tem a folha maior começa com vaga aberta, e nenhum lugar abre vazio
        staff = {}
        for _, employer in jobs:
            staff[employer] = staff.get(employer, 0) + 1
        largest = max(staff, key=lambda e: (staff[e], -e))
        jobs.pop(max(i for i, (_, employer) in enumerate(jobs) if employer == largest))
    jobs.sort(key=lambda j: (-pay[j[0]] + rng.random() * 8, j))
    start = []
    for (_, district, p), (career, employer) in zip(workers, jobs):
        levels = careers[career]["levels"]
        top = dict(rico=2, medio=1, centro=1, pobre=0)[district] if p["AgeYears"] >= 28 else 0
        level = min(rng.randint(top // 2, top), len(levels) - 1)
        need = levels[level].get("minSkill", 0)
        p["Skills"] = {str(careers[career]["skillId"]): min(95, need + rng.randint(6, 22))}
        start.append(dict(Member=p["Name"], Career=career, Level=level, Employer=employer))
    # quem ficou sem vaga nos bairros dirige o ônibus (a garagem é o lugar 19) ou trabalha no escritório do centro (o 20), fora do mapa, e vai nele
    hired = {job["Member"] for job in start}
    left = [p for _, _, ms in families for p in ms if 21 <= p["AgeYears"] <= 60 and p["Name"] not in hired]
    for p, (career, employer) in zip(left, [("onibus", 19), ("onibus-tarde", 19)] + [("escritorio", 20)] * 6):
        p["Skills"] = {str(careers[career]["skillId"]): 30}
        start.append(dict(Member=p["Name"], Career=career, Level=0, Employer=employer))
    return start


def build(city):
    rng = random.Random(city["seed"])
    base = json.loads((PERIODS / "bairro-das-horas.json").read_text("utf-8-sig"))
    today = json.loads((PERIODS / "bairro.json").read_text("utf-8-sig"))
    mid = city["size"] // 2
    names, districts = city["names"], city["districts"]
    for gone in ("Packs", "Tenancies", "FurnishingsLeftOut"):
        base.pop(gone, None)
    for key in ("LifeTableBrackets", "MaxLongevityYears", "ConditionalInitialMortality", "Reproduction", "Family", "Unions", "Crime", "Theft", "Naming", "HouseholdCare", "Cosmos", "Known", "Invention", "Dearth", "NaturalWater"):
        base[key] = today[key]
    # os crimes contra a pessoa valem como nos outros mundos, mas a violência sexual e o sequestro «por posse» são só entre adultos; sem pena de morte; só casal adulto tem filho e ninguém é levado a casar
    base["Crime"] |= dict(Domestic=dict(Enabled=True), Kidnapping=dict(Enabled=True, PossessionMinVictimAgeYears=18, ExecutionShare=0),
                          SexualViolence=dict(Enabled=True, MinAgeYears=18, MinVictimAgeYears=18, ExecutionShare=0))
    base["Unions"]["Intimacy"] = dict(Enabled=False)
    base["FertilityMinAge"] = 18
    base["Dynamics"]["ProfessionBiases"].append(dict(ProfessionId=3, Weight=0.01, Name="Marceneiro", NameFemale="Marceneira"))
    base["Presentation"] = dict(Wardrobe="modern", Name=city["name"], Era=city["era"], Description=city["description"], Technology=city["technology"])
    base["Climate"]["Weather"] |= dict(LatitudeDeg=city["lat"], MeanTempC=city["temps"])
    labels = {MARKET: names["market"], OFFICE: "Escritórios", SCHOOL: names["school"], FURNITURE: names["furniture"], SUPER: names["super"], FAIR: names["fair"], SNACK: names["snack"], BISTRO: names["bistro"],
              HOSPITAL: names["hospital"], POLICE: names["police"], SALON: names["salon"],
              CLOTHES: names["clothes"], BOUTIQUE: names["boutique"], THRIFT: names["thrift"], SHOES: names["shoes"], SPORTS: names["sports"], BAR: names["bar"], GARAGE: "Garagem de ônibus"}
    base["Descriptors"]["LocationType"] = [dict(Id=i, Name=n) for i, n in labels.items()]
    base["Descriptors"]["BuildingType"] = [dict(Id=i, Name=n) for i, n in labels.items() if i not in (FAIR, GARAGE)] + [dict(Id=FLATS, Name="Prédio de apartamentos"), dict(Id=TENEMENT, Name="Cortiço")]
    base |= dict(Width=city["width"], Height=city["size"], Seed=city["seed"], VillageX=mid, VillageY=mid, Settlements=[dict(Name="cidade", X=mid, Y=mid, Streets=[dict(X=x, Y=y, Width=w, Depth=d) for x, y, w, d in city["streets"] + east_streets(city)])], TerrainIds=[1, 3, 4])
    base["Cells"] = dict(Terrain=4, Biome=1, Altitude=0, Patches=city["patches"])
    base["Neighborhoods"] = dict(Areas=[dict(Name=districts[d], X=x, Y=y, Width=w, Depth=h, **CARE[d]) for d, x, y, w, h in city["areas"]])
    base["Cities"] = [dict(Name=city["name"], X=mid, Y=mid, FoundedAtTick=0, Treasury=20000000, AggregatePool=dict(Count=0, WealthSum=0, HealthSum=0))]
    base["CityLayout"] |= dict(MaxStreetCells=100)
    base["Workplaces"] = [dict(LocationTypeId=t, X=mid + dx, Y=mid + dy, Orientation=turn[0] if turn else 0, **({"Late": True} if t >= CLOTHES else {}), MaxVacancies=n, Treasury=cash, Stock=FURNITURE_STOCK if stock is None else stock, Prices=prices)
                          for (_, t, n, cash, stock, prices), (dx, dy, *turn) in zip(JOBS, city["jobs"])]
    base["Workplaces"].append(dict(LocationTypeId=FAIR, NoBuilding=True, X=mid, Y=mid + 3, MaxVacancies=0, Treasury=3000, Stock={"1": 300}, Prices={"1": 2}))
    base["Workplaces"] += [dict(LocationTypeId=t, NoBuilding=True, OffMap=True, X=mid, Y=mid + 3, MaxVacancies=n, Treasury=cash, Stock={}, Prices={}) for t, n, cash in [(GARAGE, 2, 60000), (OFFICE, 8, 900000)]]
    base["CapacityByResourceLocation"] = {"1,5": 24000, "2,5": 24000, "1,6": 24000}
    base["Recipes"]["5"] |= dict(MaxWorkersPerCycle=6)
    base["Rooms"]["plans"] |= {str(FLATS): ["sala", "cozinha", "quarto", "quarto", "banheiro"], f"{FLATS}@up": ["quarto", "quarto", "cozinha", "banheiro"],
                              str(TENEMENT): ["cozinha", "quarto", "quarto", "banheiro"], f"{TENEMENT}@up": ["quarto", "quarto", "banheiro"]}
    base["Rooms"]["plans"]["-1"] = ["sala", "cozinha", "quarto", "quarto", "banheiro"]
    base["Rooms"]["shapes"]["-1"] = dict(width=8, depth=7, floors=1)  # cabe a família de quatro, cada um na sua cama
    base["Rooms"]["shapes"] |= {str(t): dict(width=w, depth=d, floors=f) for t, w, d, f in [
        (MARKET, 10, 8, 1), (OFFICE, 12, 10, 3), (SCHOOL, 14, 9, 2), (FURNITURE, 10, 8, 1), (SUPER, 14, 11, 1), (SNACK, 7, 6, 1), (BISTRO, 9, 7, 1), (HOSPITAL, 14, 10, 3), (POLICE, 10, 8, 2), (SALON, 7, 6, 1),
        (FLATS, 12, 9, 3), (TENEMENT, 10, 8, 2)]}
    base["BuildingRecipes"] = {str(FLATS): dict(Inputs={"40": 60}, TicksToBuild=2880, HousingCapacityProvided=CAPACITY[FLATS]),
                               str(TENEMENT): dict(Inputs={"40": 25}, TicksToBuild=1440, HousingCapacityProvided=CAPACITY[TENEMENT])}
    flat = ["bed", "bed", *KITCHEN, "table", "chair", "chair", "sofa", "tv", *BATH, "lamp", "newspaper", "wardrobe"]
    base["Furnishings"] |= {
        str(FLATS): [*flat, "washer"], f"{FLATS}@up": ["bed", "bed", "bed", "bed", *BATH, "sink", "wardrobe", "stove", "fridge", "table", "chair", "chair", "tv", "lamp"],
        str(TENEMENT): ["bed", "bed", *KITCHEN, *BATH, "table", "chair", "chair", "newspaper", "lamp"], f"{TENEMENT}@up": ["bed", "bed", "bed", *BATH, "sink", "chair", "chair", "lamp"],
        str(MARKET): ["counter", *["shop-shelf"] * 6, "freezer", "fridge"], str(SUPER): ["counter", "counter", *["shop-shelf"] * 12, "freezer", "freezer", "fridge", "fridge"],
        str(OFFICE): ["counter", *["desk", "chair"] * 5, "locker", "plant"], f"{OFFICE}@up": [*["desk", "chair"] * 7, "locker", "locker", "bookshelf", "plant"],
        str(SCHOOL): ["blackboard", *["school-desk"] * 10, "bookshelf", "desk", "chair"], f"{SCHOOL}@up": ["blackboard", *["school-desk"] * 10, "bookshelf", "bookshelf"],
        str(FURNITURE): ["counter", "sofa", "armchair", "table", "chair", "bookshelf", "floorlamp", "plant", "painting", "wardrobe"],
        str(SNACK): ["counter", "stove", "fridge", "table", "chair", "chair", "table", "chair", "chair"], str(BISTRO): ["counter", "stove-pro", "stove", "fridge", "sink", *["table", "chair", "chair"] * 4],
        str(HOSPITAL): ["counter", "chair", "chair", "chair", "sofa", "desk", "locker", "toilet", "sink"], f"{HOSPITAL}@up": [*["hospital-bed"] * 7, "locker", "desk", "chair", "sink", "toilet"],
        str(POLICE): ["counter", "chair", "chair", "desk", "chair", "locker"], f"{POLICE}@up": [*["desk", "chair"] * 3, "locker", "locker", "bookshelf"],
        str(SALON): ["counter", "salon-chair", "salon-chair", "salon-chair", "sink", "sofa"]}
    # cada família tem a cama de casal dela e cada um dos outros a sua: ninguém divide cama com o vizinho de prédio
    base["FamilyBeds"] = {str(t): dict(object="single-bed", max=m, floorRest=0.8) for t, m in [(-1, 5), (FLATS, 14), (TENEMENT, 10)]}
    house = base["Furnishings"]["-1"]
    house[len(house) - 1 - house[::-1].index("bed")] = "single-bed"  # o segundo quarto é dos filhos
    # sem quartel na cidade, os bombeiros vêm de fora, como antes
    for local in ("Station", "Crew", "TurnoutSeconds"):
        base["Fire"]["Brigade"].pop(local, None)
    base["Careers"]["publicServices"] = [s for s in base["Careers"]["publicServices"] if s["employerType"] == SCHOOL]
    base["CatalogExtends"] = [*(c for c in base["CatalogExtends"] if c != "firefighters"), "city"]
    base["Careers"]["publicServices"] += [dict(employerType=HOSPITAL, perPerson=20, everyDays=7, firstDay=5, minAgeYears=0, maxAgeYears=120), dict(employerType=POLICE, perPerson=75, everyDays=7, firstDay=5, minAgeYears=0, maxAgeYears=120)]

    # quem vem de fora também se trata, come, compra e se arruma na cidade grande: quem paga é o caixa da cidade, que guarda a moeda de fora (ADR-0090); o imposto e o aluguel do cortiço voltam para ele
    base["Careers"]["outsideSales"] = [dict(career=c, markup=m, fundsShare=0.02) for c, m in [("escritorio", 1.1), ("enfermagem", 1.0), ("supermercado", 1.1), ("lanchonete", 1.1), ("cozinha", 1.1), ("beleza", 1.1)]]
    base["WageTaxRate"] = 0.3

    families = people(rng, city)
    base["CareerStart"] = hire(rng, families)
    owners = itertools.cycle([p["Name"] for d, flat_, ms in families if d == "rico" and flat_ is None for p in ms[:1]])
    base["Rentals"], count = [], {}
    for (district, kind, w, d, floors, rent), (dx, dy) in zip(FLATS_PLAN, city["flats"]):
        count[district] = count.get(district, 0) + 1
        name = f"Edifício {city['buildings'][count[district] - 1]}" if district == "centro" else f"{'Edifício' if kind == FLATS else 'Cortiço'} {districts[district]} {count[district]}"
        base["Rentals"].append(dict(Name=name, X=mid + dx, Y=mid + dy, Rent=rent, BuildingTypeId=kind, Width=w, Depth=d, Floors=floors, **(dict(Landlord=next(owners)) if kind == FLATS else {})))
    lots = sites(city)
    for district, rent in [("medio", 330), ("medio", 350), ("pobre", 190), ("rico", 900)]:
        count[f"casa-{district}"] = count.get(f"casa-{district}", 0) + 1
        x, y, turn = lots[district].pop()
        base["Rentals"].append(dict(Name=f"Casa {districts[district]} {count[f'casa-{district}']}", X=x, Y=y, Orientation=turn, Rent=rent, **HOUSE[district]))
    base["AuthoredHouseholds"] = []
    for district, flat_, ms in families:
        if flat_ is None:
            x, y, turn = lots[district].pop(0)
            where = dict(Home=dict(X=x, Y=y, Orientation=turn, **HOUSE[district]))
        else:
            where = dict(Rental=base["Rentals"][flat_]["Name"])
        base["AuthoredHouseholds"].append(dict(Settlement="cidade", **where, Members=ms))
    return base


def dump(world):
    """Um campo por linha, e um item por linha nas listas de pessoas e lugares: dá para ler e comparar."""
    lines = []
    for key, value in world.items():
        if isinstance(value, list) and value and isinstance(value[0], dict):
            text = "[\n" + ",\n".join("    " + json.dumps(v, ensure_ascii=False) for v in value) + "\n  ]"
        else:
            text = json.dumps(value, ensure_ascii=False)
        lines.append(f"  {json.dumps(key)}: {text}")
    return "{\n" + ",\n".join(lines) + "\n}\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=pathlib.Path, default=PERIODS)
    out = parser.parse_args().out
    for city in CITIES:
        world = build(city)
        (out / f"{city['id']}.json").write_text(dump(world), encoding="utf-8", newline="\n")
        print(city["id"], len(world["AuthoredHouseholds"]), "famílias,", sum(len(h["Members"]) for h in world["AuthoredHouseholds"]), "pessoas,", len(world["CareerStart"]), "empregadas")


if __name__ == "__main__":
    main()
