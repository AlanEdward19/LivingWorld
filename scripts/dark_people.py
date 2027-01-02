"""#1504: quem mora em Goteira City e em Blefaven, em que trabalha e a que família do crime pertence. Só tabela e sorteio semeado; quem junta ao mundo é `dark_city.py`."""
import random

import twin_cities as twin

SEED = 1504
F, M = "Female", "Male"
# o emprego: (de que carreira do mundo sai, o lugar, o nome, os títulos de cada degrau, quanto o freguês de fora paga sobre o salário)
JOBS = {
    "prefeitura-goteira": ("escritorio", 200, "Prefeitura de Goteira City", None, 1.5),
    "promotoria-goteira": ("escritorio", 200, "Promotoria de Goteira City", [("Estagiário da promotoria", "Estagiária da promotoria"), ("Promotor", "Promotora"), ("Promotor-chefe", "Promotora-chefe")], 1.5),
    "policia-goteira": ("seguranca-publica", 201, "Polícia de Goteira", [("Guarda", "Guarda"), ("Detetive", "Detetive"), ("Comissário", "Comissária")], 0),
    "hospital-goteira": ("enfermagem", 202, "Hospital Geral de Goteira", None, 0),
    "ensino-goteira": ("ensino", 203, "Colégio das Gárgulas", None, 1.2),
    "mercado-goteira": ("comercio", 204, "Mercado da Garoa", None, 0), "beco-goteira": ("comercio", 205, "Mercado do Beco das Pérolas", None, 0),
    "gazeta-goteira": ("redacao", 206, "Gazeta de Goteira", None, 0.45), "ueine-goteira": ("corporacao", 207, "Indústrias Uéine", None, 0.1),
    "cantina-goteira": ("cozinha", 208, "Cantina do Falcão", None, 0.7),
    "salao-goteira": ("vendas", 209, "Salão Geleira", [("Crupiê", "Crupiê")], 0.8),
    "docas-goteira": ("corporacao", 210, "Docas do Pinguço", [("Estivador", "Estivadora"), ("Operador de guindaste", "Operadora de guindaste"), ("Mestre de cais", "Mestra de cais")], 0.3),
    "obra-goteira": ("corporacao", 211, "Construtora Maronita", [("Servente de obra", "Servente de obra"), ("Pedreiro", "Pedreira"), ("Mestre de obras", "Mestra de obras")], 0.3),
    "bar-goteira": ("lanchonete", 212, "Bar Meia-Noite", None, 0.65),
    "quimica-goteira": ("corporacao", 213, "Química Ás de Espadas", [("Operador de tanque", "Operadora de tanque"), ("Químico", "Química"), ("Mestre de produção", "Mestra de produção")], 0.3),
    "asilo-goteira": ("corporacao", 214, "Asilo Arcano", [("Atendente do asilo", "Atendente do asilo"), ("Psiquiatra", "Psiquiatra"), ("Diretor do asilo", "Diretora do asilo")], 1.4),
    "presidio-goteira": ("seguranca-publica", 215, "Presídio Tranca Dupla", [("Carcereiro", "Carcereira"), ("Chefe de ala", "Chefe de ala"), ("Diretor do presídio", "Diretora do presídio")], 1.4),
    "fundacao-goteira": ("escritorio", 271, "Fundação Uéine", [("Mordomo", "Governanta"), ("Secretário da fundação", "Secretária da fundação"), ("Presidente da fundação", "Presidente da fundação")], 0.5),
    "diario-blefaven": ("redacao", 227, "Diário do Blefe", None, 0.45),
    "prefeitura-blefaven": ("escritorio", 220, "Prefeitura de Blefaven", None, 1.5), "policia-blefaven": ("seguranca-publica", 221, "Delegacia de Blefaven", None, 0),
    "clinica-blefaven": ("enfermagem", 228, "Clínica do Cais", None, 0),
    "mercado-blefaven": ("comercio", 222, "Mercado do Cais Velho", None, 0),
    "estaleiro-blefaven": ("corporacao", 223, "Estaleiro Blefaven", [("Soldador naval", "Soldadora naval"), ("Carpinteiro naval", "Carpinteira naval"), ("Mestre de estaleiro", "Mestra de estaleiro")], 0.3),
    "cassino-blefaven": ("vendas", 224, "Cassino Blefe Alto", [("Crupiê", "Crupiê")], 0.8),
    "ginasio-blefaven": ("vendas", 225, "Ginásio do Trapézio", [("Instrutor de ginástica", "Instrutora de ginástica")], 1.2),
}
# o que a cidade paga por quem mora nela: (o lugar, moedas por pessoa e semana, idades)
PUBLIC = ((203, 40, (6, 17)), (201, 60, (0, 150)), (202, 30, (0, 150)), (221, 60, (0, 150)), (228, 30, (0, 150)))
careers = []  # quem trabalha em quê
ROGUE = {"Altruism": 14, "RiskAversion": 16, "Ambition": 78, "Conscientiousness": 40, "Agreeableness": 24}


def person(name, sex, age, job=None, level=0, traits=None, look=None, **more):
    o = twin.person(name, sex, age, None, 0, traits, look, **more)
    if job:
        careers.append({"Member": name, "Career": job, "Level": level})
    return o


def mask(name, side="outlaw"):
    return {"Side": side, "Name": name}


def owl(name):
    """A família do Corujão prometeu não matar (#1426)."""
    return mask(name, "vigilant") | {"Spares": True}


def rogue(name, sex, age, known_as, job=None, tool=None, traits=None, look=None, **more):
    """Quem já vive fora da lei: o segundo nome e, às vezes, a ferramenta. O `?` diz que ela só existe com o pacote ligado."""
    if tool:
        more["Holds"] = [f"{tool}?"]
    return person(name, sex, age, job, 0, ROGUE | (traits or {}), look, Persona=mask(known_as), **more)


def couple(a, b, *children):
    return twin.couple(a, b, *children)


GOOD = {"Altruism": 90, "Conscientiousness": 90, "RiskAversion": 20, "Loyalty": 88}
MANSION = [  # na mansão, longe da cidade
    person("Breno Uéine", M, 34, "fundacao-goteira", 2, traits=GOOD | {"Extroversion": 30, "EmotionalStability": 62, "Openness": 70, "Agreeableness": 42}, look={"SkinTone": 24, "HairTone": 10, "HairCurl": 12, "Build": 62, "BodyFrame": 60},
           Persona=owl("o Corujão"), Holds=["cinto-do-corujao?"]),
    person("Alfredo Pena", M, 62, "fundacao-goteira", 0, traits={"Loyalty": 96, "Conscientiousness": 94, "EmotionalStability": 90}, look={"SkinTone": 20, "HairTone": 80, "Build": 40}),
    person("Tito Dracco", M, 18, "ueine-goteira", 0, traits=GOOD | {"Openness": 90, "Extroversion": 58}, look={"SkinTone": 26, "HairTone": 12, "Build": 42}, Persona=owl("o Tico-Tico"), Holds=["cinto-do-tico-tico?"]),
]
goteira = [
    [person("Jaime Jordão", M, 55, "policia-goteira", 2, {"Conscientiousness": 94, "Loyalty": 88, "Altruism": 82}, {"HairTone": 70}), person("Bárbara Jordão", F, 23, "prefeitura-goteira", 0, GOOD | {"Openness": 92}, {"HairTone": 46, "Build": 46}, Father=0, Persona=owl("a Corujinha"), Holds=["cinto-da-corujinha?"])],
    [person("Hélio Boaventura", M, 46, "policia-goteira", 1, {"Conscientiousness": 34, "Altruism": 46, "Agreeableness": 30}, {"Build": 70})],
    [person("Renata Montoia", F, 32, "policia-goteira", 1, {"Conscientiousness": 84, "Altruism": 76})],
    [person("Vando Flores", M, 41, "policia-goteira", 0, {"Conscientiousness": 22, "Altruism": 20, "Ambition": 80})],
    couple(person("Haroldo Dente", M, 37, "promotoria-goteira", 2, {"Conscientiousness": 88, "Ambition": 84, "EmotionalStability": 34, "Altruism": 74}), person("Gildete Dente", F, 35, "gazeta-goteira", 1)),  # ainda é o promotor honesto
    [person("Arlete Quintela", F, 27, "asilo-goteira", 1, {"Agreeableness": 84, "EmotionalStability": 24, "Openness": 90, "Loyalty": 92, "Impulsivity": 78}, {"HairTone": 30})],  # a psiquiatra, antes de mudar de lado
    [person("Jeremias Arcano", M, 58, "asilo-goteira", 2, {"Conscientiousness": 46, "Ambition": 76, "EmotionalStability": 40})],
    [person("Lúcio Raposo", M, 54, "ueine-goteira", 2, {"Conscientiousness": 92, "Openness": 88}, {"SkinTone": 74})],
    [person("Leila Tomaz", F, 61, "hospital-goteira", 3, {"Altruism": 96})],
    # os que já vivem de máscara
    [rogue("João Ninguém", M, 42, "o Engraçadão", "quimica-goteira", "flor-de-gas", {"EmotionalStability": 4, "Extroversion": 92, "Openness": 94, "Impulsivity": 90, "Altruism": 2}, {"SkinTone": 10, "HairTone": 52, "Build": 36})],
    [rogue("Osvaldo Copa-Pote", M, 48, "o Pinguço", "salao-goteira", "guarda-chuva-de-tiro", {"Ambition": 94}, {"Build": 65, "BodyFrame": 36})],
    [rogue("Eduardo Nigmão", M, 35, "o Adivinha", "gazeta-goteira", "bengala-da-pergunta", {"Openness": 96, "Conscientiousness": 76})],
    [rogue("Celina Quilha", F, 30, "a Gatuna", "bar-goteira", "garras-da-gatuna", {"Altruism": 58, "Agreeableness": 46})],
    [rogue("Jonas Grou", M, 43, "o Espanta-Gente", "ensino-goteira", "gas-do-medo", {"Openness": 84, "Altruism": 4}, {"Build": 35})],
    [rogue("Pamela Raiz", F, 33, "a Urtiga", "quimica-goteira", "sementes-da-urtiga", {"Openness": 90}, {"HairTone": 46})],
    [rogue("Valdir Jacarandá", M, 38, "o Jacaré", "docas-goteira", None, {"Agreeableness": 10, "Extroversion": 20}, {"Build": 65, "BodyFrame": 65}, Powers=["pele-de-jacare?"])],
    [rogue("Dorival Penha", M, 36, "o Quebra-Costas", "docas-goteira", "bomba-de-veneno", {"Conscientiousness": 86, "EmotionalStability": 70}, {"Build": 65, "BodyFrame": 65})],
    [rogue("Razal Gulão", M, 63, "a Cabeça da Liga", "quimica-goteira", "lamina-da-liga", {"Conscientiousness": 94, "EmotionalStability": 90, "Loyalty": 60}, {"HairTone": 74}), rogue("Tália Gulão", F, 31, "a Filha da Liga", "hospital-goteira", None, {"Loyalty": 90, "Altruism": 50}, {"HairTone": 14}, Father=0)],
    [rogue("Otaviano Lâmina", M, 40, "o Mestre da Liga", "obra-goteira", None, {"Loyalty": 96})],
    [rogue("Micaela Dune", F, 29, "a Sombra da Liga", "bar-goteira", None, {"Loyalty": 92})],
    # as duas famílias do crime, que são patrões de muita gente
    couple(person("Carmino Falcão", M, 64, None, 0, ROGUE | {"Loyalty": 80, "Conscientiousness": 76}, {"HairTone": 78}), person("Lucrécia Falcão", F, 59, None), person("Alberto Falcão", M, 29, "cantina-goteira", 0, ROGUE, None, Father=0, Mother=1), person("Sofia Falcão", F, 32, None, 0, ROGUE | {"Conscientiousness": 80}, None, Father=0, Mother=1)),
    [person("Vitor Zázaro", M, 39, "cantina-goteira", 1, ROGUE | {"Altruism": 2, "EmotionalStability": 10})],
    [person("Nicola Brasa", M, 34, "cantina-goteira", 0, ROGUE)],
    couple(person("Salvador Maronita", M, 51, None, 0, ROGUE | {"Ambition": 92}), person("Pia Maronita", F, 47, "obra-goteira", 1)),
    [person("Tonino Zuco", M, 36, "obra-goteira", 1, ROGUE)],
    [person("Ângelo Maronita", M, 27, "obra-goteira", 0, ROGUE)],
    # a imprensa: quem corre atrás do vulto de capa
    [person("Viviane Valle", F, 31, "gazeta-goteira", 1, {"Openness": 90, "Extroversion": 82, "Ambition": 84, "Conscientiousness": 74, "RiskAversion": 22})],
    [person("Alexandre Nocaute", M, 38, "gazeta-goteira", 0, {"Openness": 78, "Extroversion": 70, "Ambition": 76, "Agreeableness": 62, "RiskAversion": 30})],
]
blefaven = [
    [person("Ricardo Graúna", M, 25, "policia-blefaven", 0, GOOD | {"Extroversion": 84, "Agreeableness": 80}, {"HairTone": 10, "Build": 56}, Persona=owl("o Graúna"), Holds=["bastoes-do-grauna?"])],
    [person("Rolando Demonte", M, 44, None, 0, ROGUE | {"Conscientiousness": 82, "Ambition": 96}, {"Build": 65, "BodyFrame": 65}, Persona=mask("o Arrasa-Quarteirão"), Powers=["corpo-de-tanque?"])],
    [person("Dadá Redondo", M, 50, "policia-blefaven", 1, {"Conscientiousness": 16, "Altruism": 18, "Ambition": 88})],
    [person("Gílson Roldão", M, 33, "cassino-blefaven", 0, ROGUE)], [person("Nádia Vesga", F, 30, "cassino-blefaven", 0, ROGUE)],
    [person("Amélia Rolim", F, 28, "policia-blefaven", 0, {"Conscientiousness": 88, "Altruism": 80})],
    [person("Marlene Pauta", F, 46, "diario-blefaven", 1, {"Conscientiousness": 86, "Openness": 74, "Ambition": 60}), person("Beto Pauta", M, 24, "diario-blefaven", 0, {"Openness": 84, "Extroversion": 80, "Impulsivity": 70, "RiskAversion": 24}, None, Mother=0)],  # mãe e filho no mesmo jornal
]
# de quem é o lugar, e a bolsa dessa pessoa
OWNERS = (("Breno Uéine", 207, 400000),)
# as famílias que já existem quando o mundo abre: (tipo, quem são — o primeiro manda —, a caixa, os negócios dela)
FAMILIES = (
    ("familia-do-crime", ["Carmino Falcão", "Sofia Falcão", "Alberto Falcão", "Lucrécia Falcão", "Vitor Zázaro", "Nicola Brasa"], 42000, [208, 212]),
    ("familia-do-crime", ["Salvador Maronita", "Tonino Zuco", "Ângelo Maronita", "Pia Maronita"], 30000, [211]),
    ("familia-do-crime", ["Osvaldo Copa-Pote", "Valdir Jacarandá", "Dorival Penha"], 36000, [209, 210]),
    ("liga-da-meia-noite", ["Razal Gulão", "Tália Gulão", "Otaviano Lâmina", "Micaela Dune"], 60000, []),
    ("familia-do-crime", ["Rolando Demonte", "Gílson Roldão", "Nádia Vesga"], 28000, [224]),
)
RACKET = {"ProtectionShare": 0.12, "MinTill": 400, "RefuseChance": 0.35, "SmashShare": 0.25, "WageShare": 0.5, "LeaderParts": 3, "BribeShare": 0.2, "HushPower": 0.8, "BribeBelow": 40, "RecruitWalletDays": 15, "Spares": [200, 214, 215, 220]}
TYPES = [
    {"Id": "familia-do-crime", "Name": "Família do crime", "FoundingMembers": 4, "FoundingTrust": 70, "MinMembers": 2, "AdmissionTrust": 30, "JoinPerMonth": 0.15, "Succession": "trusted", "Places": 4, "MinAge": 18, "Cities": ["Goteira City", "Blefaven"], "Racket": RACKET},
    {"Id": "liga-da-meia-noite", "Name": "Liga da Meia-Noite", "FoundingMembers": 4, "FoundingTrust": 90, "MinMembers": 2, "AdmissionTrust": 70, "JoinPerMonth": 0.02, "Succession": "trusted", "MinAge": 18, "Side": "outlaw", "Cities": ["Goteira City"]},
]
SIR = "Ambrósio Baltazar Casimiro Donato Estevão Felício Genaro Horácio Inácio Jerônimo Leopoldo Maximiliano Narciso Oswaldo Pascoal Romualdo Silvestre Teobaldo".split()
MISS = "Adelaide Benedita Conceição Doralice Eulália Filó Genoveva Hortência Iolanda Jordana Leonor Magnólia Natércia Ofélia Perpétua Rosalina Serafina Teodora".split()
KIDS = "Aninha Binho Caíto Didi Edu Fabinho Gabi Huguinho Ique Juju Kiko Lalá Malu Neco Otto Pepê Quim Rita Susi Téo Vavá Zizi".split()
NEED = ["bombeiro-dia-a", "bombeiro-noite-a", "policia-goteira", "hospital-goteira", "bombeiro-dia-b", "bombeiro-noite-b", "mercado-goteira", "prefeitura-goteira", "docas-goteira", "ueine-goteira", "beco-goteira", "presidio-goteira", "ensino-goteira", "obra-goteira", "quimica-goteira", "bar-goteira", "hospital-goteira",
        "cantina-goteira", "gazeta-goteira", "asilo-goteira", "salao-goteira", "policia-goteira", "docas-goteira", "mercado-goteira", "ueine-goteira", "presidio-goteira", "hospital-goteira", "beco-goteira", "ensino-goteira", "obra-goteira",
        "ueine-goteira", "docas-goteira", "prefeitura-goteira", "salao-goteira", "quimica-goteira", "asilo-goteira", "gazeta-goteira", "policia-goteira"]
NEED_B = ["bombeiro-dia-a", "bombeiro-noite-a", "clinica-blefaven", "mercado-blefaven", "bombeiro-dia-b", "bombeiro-noite-b", "estaleiro-blefaven", "prefeitura-blefaven", "policia-blefaven", "ginasio-blefaven", "estaleiro-blefaven", "cassino-blefaven", "estaleiro-blefaven", "mercado-blefaven", "prefeitura-blefaven", "estaleiro-blefaven", "policia-blefaven"]


def townsfolk(taken):
    """As outras famílias. Quem tem nome já usado no mundo ganha o da cidade: o nome é a chave de quem trabalha em quê."""
    r, kids = random.Random(SEED + 1), list(KIDS)
    jobs = {0: list(NEED), 1: list(NEED_B)}
    for i, (him, her) in enumerate(zip(SIR, MISS)):
        him, her = (n if n not in taken else n + " Garoa" for n in (him, her))
        city = 1 if i % 4 == 2 else 0
        home, job = (goteira, blefaven)[city], lambda: jobs[city].pop(0) if jobs[city] else None
        age = r.randint(24, 54)
        if i % 5 == 3:
            home.append([person(her, F, age, job())])
            home.append([person(him, M, r.randint(24, 64), job())])
            continue
        his = max(24, age + r.randint(-3, 5))
        family = couple(person(her, F, age, job()), person(him, M, his, job() if i % 3 else None))
        for _ in range(r.randint(0, 2) if age < 44 else 0):
            if kids:
                kid = kids.pop(0)
                family.append(person(kid if kid not in taken else kid + " Garoa", F if r.random() < .5 else M, r.randint(3, min(15, min(age, his) - 20)), Mother=0, Father=1))
        home.append(family)
