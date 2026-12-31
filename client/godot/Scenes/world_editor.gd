extends RefCounted
## Edição do cenário de um novo mundo, sempre em TEXTO (ver JsonRaw): só os membros do topo que o usuário
## personaliza são trocados; o resto do período segue byte a byte. Nada aqui decide simulação: o servidor
## valida o cenário final em /worlds/preview e /worlds/create e devolve o erro.

const JsonRaw := preload("res://Contract/json_raw.gd")

const MIN_SIDE := 8
const MAX_SIDE := 180 ## #225: cabe a maior população (1000 pessoas pedem ~175 células pela regra do motor); antes 64 cortava o mapa de 70 do servidor
const MAX_POPULATION := 1000


## Valores atuais do rascunho para preencher os controles (leitura apenas; nada é reescrito a partir daqui).
static func read(text: String) -> Dictionary:
	var settlements: Array = []
	var parsed = _parse(text, "Settlements")
	for item in parsed if parsed is Array else []:
		settlements.append({"name": String(item.get("Name", "")), "x": int(item.get("X", 0)), "y": int(item.get("Y", 0))})
	return {
		"width": int(JsonRaw.member(text, "Width")), "height": int(JsonRaw.member(text, "Height")),
		"population": int(JsonRaw.member(text, "InitialPopulation")),
		"conception": float(JsonRaw.member(text, "AnnualConceptionChance")),
		"longevity": int(JsonRaw.member(text, "MaxLongevityYears")),
		"settlements": settlements,
	}


## Membro do topo lido como valor Godot (só leitura); null se ausente.
static func _parse(text: String, key: String) -> Variant:
	var raw := JsonRaw.member(text, key)
	return null if raw == "" else JSON.parse_string(raw)


static func with_seed(text: String, seed_value: int) -> String:
	return JsonRaw.replace_member(text, "Seed", str(seed_value))


## Mapa novo tamanho: assentamentos que ficariam fora voltam para dentro (o servidor recusaria o cenário).
static func with_size(text: String, width: int, height: int) -> String:
	width = clampi(width, MIN_SIDE, MAX_SIDE)
	height = clampi(height, MIN_SIDE, MAX_SIDE)
	var out := JsonRaw.replace_member(text, "Width", str(width))
	out = JsonRaw.replace_member(out, "Height", str(height))
	var settlements: Array = read(out).settlements
	for s in settlements:
		s.x = clampi(s.x, 0, width - 1)
		s.y = clampi(s.y, 0, height - 1)
	return with_settlements(out, settlements)


## #695: liga o multiverso (voltar no tempo e mudar de linha) com as regras do motor; quem já o traz fica com as suas.
static func with_timelines(text: String) -> String:
	return text if JsonRaw.member(text, "Multiverse") not in ["", "null"] else JsonRaw.set_member(text, "Multiverse", "{}")


static func with_population(text: String, count: int) -> String:
	return JsonRaw.replace_member(text, "InitialPopulation", str(clampi(count, 1, MAX_POPULATION)))


static func with_conception(text: String, chance: float) -> String:
	return JsonRaw.replace_member(text, "AnnualConceptionChance", "%.3f" % clampf(chance, 0.0, 1.0))


static func with_longevity(text: String, years: int) -> String:
	return JsonRaw.replace_member(text, "MaxLongevityYears", str(clampi(years, 30, 150)))


## Troca a lista de assentamentos; o primeiro é também a aldeia inicial (VillageX/VillageY).
static func with_settlements(text: String, settlements: Array) -> String:
	var items: Array[String] = []
	for s in settlements:
		items.append('{"Name":%s,"X":%d,"Y":%d}' % [JSON.stringify(String(s.name)), int(s.x), int(s.y)])
	var out := JsonRaw.replace_member(text, "Settlements", "[" + ",".join(items) + "]")
	if not settlements.is_empty():
		out = JsonRaw.replace_member(out, "VillageX", str(int(settlements[0].x)))
		out = JsonRaw.replace_member(out, "VillageY", str(int(settlements[0].y)))
	return out


# --- famílias autoradas (ADR-0024) ------------------------------------------------

const TRAITS: Array[String] = [
	"Extroversion", "Agreeableness", "Conscientiousness", "EmotionalStability", "Openness",
	"Ambition", "Loyalty", "Altruism", "Impulsivity", "RiskAversion",
]


const GENES: Array[String] = ["SkinTone", "HairTone", "HairCurl", "Build"]
## Herdabilidade do bloco `Appearance` que o editor acrescenta quando alguém tem aparência própria (a dos presets).
const APPEARANCE_BLOCK := '{"Heritability":0.6}'


## `families`: [{settlement: String, members: [{name, sex: "Female"|"Male", age, profession, personality: Dictionary|null,
## spouse: int, mother: int, father: int, appearance: Dictionary|null, skills: Dictionary id->nível}]}]; -1 = sem vínculo.
## Vazio remove o bloco do efeito (lista vazia). Aparência própria exige o bloco `Appearance` no período: é acrescentado se faltar.
static func with_households(text: String, families: Array) -> String:
	var family_items: Array[String] = []
	var wants_appearance := false
	for family in families:
		var members: Array[String] = []
		for member in family.members:
			var fields: Array[String] = [
				'"Name":%s' % JSON.stringify(String(member.name)), '"Sex":"%s"' % member.sex,
				'"AgeYears":%d' % int(member.age), '"ProfessionId":%d' % int(member.profession),
			]
			if member.get("personality") is Dictionary:
				var traits: Array[String] = []
				for trait_name in TRAITS:
					traits.append('"%s":%d' % [trait_name, int(member.personality.get(trait_name, 50))])
				fields.append('"Personality":{%s}' % ",".join(traits))
			if member.get("appearance") is Dictionary:
				var genes: Array[String] = []
				for gene in GENES:
					genes.append('"%s":%d' % [gene, int(member.appearance.get(gene, 50))])
				fields.append('"Appearance":{%s}' % ",".join(genes))
				wants_appearance = true
			if member.get("skills") is Dictionary and not member.skills.is_empty():
				var levels: Array[String] = []
				var ids: Array = member.skills.keys()
				ids.sort()
				for skill_id in ids:
					levels.append('"%d":%d' % [int(skill_id), int(member.skills[skill_id])])
				fields.append('"Skills":{%s}' % ",".join(levels))
			for link in [["Spouse", "spouse"], ["Mother", "mother"], ["Father", "father"]]:
				if int(member.get(link[1], -1)) >= 0:
					fields.append('"%s":%d' % [link[0], int(member[link[1]])])
			members.append("{" + ",".join(fields) + "}")
		var head := '"Members":[%s]' % ",".join(members)
		if String(family.get("settlement", "")) != "":
			head = '"Settlement":%s,%s' % [JSON.stringify(String(family.settlement)), head]
		if family.get("plan") is Dictionary: # #46: a casa desenhada
			head += ',"Plan":' + emit(family.plan)
		family_items.append("{" + head + "}")
	var out := JsonRaw.set_member(text, "AuthoredHouseholds", "[" + ",".join(family_items) + "]")
	if wants_appearance and JsonRaw.member(out, "Appearance") == "":
		out = JsonRaw.set_member(out, "Appearance", APPEARANCE_BLOCK)
	return out


## Corpo de `POST /authoring/households` (ADR-0033): um item de `AuthoredHouseholds` do cenário, com os inteiros como inteiros.
## `family` é o mesmo formato de `with_households`; o assentamento vazio vira "vila inicial" (a cidade mais antiga).
static func household_body(family: Dictionary) -> Dictionary:
	var members: Array = []
	for member in family.members:
		var item := {"Name": String(member.name), "Sex": String(member.sex), "AgeYears": int(member.age), "ProfessionId": int(member.profession)}
		if member.get("personality") is Dictionary:
			var traits := {}
			for trait_name in TRAITS:
				traits[trait_name] = int(member.personality.get(trait_name, 50))
			item["Personality"] = traits
		if member.get("appearance") is Dictionary:
			var genes := {}
			for gene in GENES:
				genes[gene] = int(member.appearance.get(gene, 50))
			item["Appearance"] = genes
		if member.get("skills") is Dictionary and not member.skills.is_empty():
			var levels := {}
			for skill_id in member.skills:
				levels[str(int(skill_id))] = int(member.skills[skill_id])
			item["Skills"] = levels
		for link in [["Spouse", "spouse"], ["Mother", "mother"], ["Father", "father"]]:
			if int(member.get(link[1], -1)) >= 0:
				item[link[0]] = int(member[link[1]])
		members.append(item)
	var body := {"Members": members}
	if String(family.get("settlement", "")) != "":
		body["Settlement"] = String(family.settlement)
	if family.get("plan") is Dictionary:
		body["Plan"] = family.plan
	return body


## Corpo de `POST /authoring/workplaces`: um item de `Workplaces` do cenário (estoque e preços vazios).
static func workplace_body(location_type: int, cell: Vector2i, vacancies: int, treasury: int) -> Dictionary:
	return {"LocationTypeId": location_type, "X": cell.x, "Y": cell.y, "MaxVacancies": vacancies, "Treasury": treasury, "Stock": {}, "Prices": {}}


## Famílias já presentes no rascunho, no mesmo formato de `with_households`.
static func read_households(text: String) -> Array:
	var families: Array = []
	var parsed = _parse(text, "AuthoredHouseholds")
	for item in parsed if parsed is Array else []:
		var members: Array = []
		for person in item.get("Members", []):
			var personality = null
			if person.get("Personality") is Dictionary:
				personality = {}
				for trait_name in TRAITS:
					personality[trait_name] = int(person.Personality.get(trait_name, 50))
			var appearance = null
			if person.get("Appearance") is Dictionary:
				appearance = {}
				for gene in GENES:
					appearance[gene] = int(person.Appearance.get(gene, 50))
			var skills := {}
			if person.get("Skills") is Dictionary:
				for skill_id in person.Skills:
					skills[int(skill_id)] = int(person.Skills[skill_id])
			members.append({
				"appearance": appearance, "skills": skills,
				"name": String(person.get("Name", "")), "sex": String(person.get("Sex", "Female")),
				"age": int(person.get("AgeYears", 20)), "profession": int(person.get("ProfessionId", 0)),
				"personality": personality, "spouse": int(person.get("Spouse", -1)),
				"mother": int(person.get("Mother", -1)), "father": int(person.get("Father", -1)),
			})
		var family := {"settlement": String(item.get("Settlement", "")), "members": members}
		if item.get("Plan") is Dictionary:
			family["plan"] = item.Plan
		families.append(family)
	return families


# --- prédios (locais de trabalho do catálogo) -------------------------------------

## JSON com inteiros como inteiros (o parser do Godot devolve todo número como float).
static func emit(value: Variant) -> String:
	if value is Dictionary:
		var parts: Array[String] = []
		for key in value:
			parts.append("%s:%s" % [JSON.stringify(String(key)), emit(value[key])])
		return "{" + ",".join(parts) + "}"
	if value is Array:
		var parts: Array[String] = []
		for item in value:
			parts.append(emit(item))
		return "[" + ",".join(parts) + "]"
	if value is float and value == floorf(value) and absf(value) < 9.0e15:
		return str(int(value))
	return JSON.stringify(value)


static func read_workplaces(text: String) -> Array:
	var parsed = _parse(text, "Workplaces")
	return parsed if parsed is Array else []


## Tipos de local que o cenário já usa (LocationTypeIds e os dos locais de trabalho).
static func building_types(text: String) -> Array[int]:
	var ids := {}
	var declared = _parse(text, "LocationTypeIds")
	for id in declared if declared is Array else []:
		ids[int(id)] = true
	for workplace in read_workplaces(text):
		ids[int(workplace.get("LocationTypeId", 0))] = true
	var out: Array[int] = []
	for id in ids:
		out.append(id)
	out.sort()
	return out


## Troca os locais de trabalho; os campos não editados (estoque, preços, tesouro) seguem como vieram.
static func with_workplaces(text: String, workplaces: Array) -> String:
	return JsonRaw.replace_member(text, "Workplaces", emit(workplaces))


# --- ofícios e habilidades próprios (#96) -----------------------------------------

const NEW_SKILL := -1 ## habilidade própria do ofício, criada junto com ele
const FIRST_OWN_SKILL := 21 ## acima dos ids que o motor usa nas regras de fábrica


## Os ofícios que o autor criou: os do cenário que dizem a própria habilidade (`Dynamics.ProfessionBiases[].SkillId`).
## [{id, name, name_female, location, wage, skill, skill_name, physical, learn_rate}]
static func read_trades(text: String) -> Array:
	var dynamics = _parse(text, "Dynamics")
	if not (dynamics is Dictionary):
		return []
	var skills := {}
	for bias in dynamics.get("SkillBiases", []):
		skills[int(bias.get("SkillId", -1))] = bias
	var places = _parse(text, "LocationTypeByProfession")
	var wages = _parse(text, "WageByProfession")
	var out: Array = []
	for bias in dynamics.get("ProfessionBiases", []):
		if not bias.has("SkillId"):
			continue
		var id := int(bias.ProfessionId)
		var skill: Dictionary = skills.get(int(bias.SkillId), {})
		out.append({
			"id": id, "name": String(bias.get("Name", "")), "name_female": String(bias.get("NameFemale", "")),
			"location": int(places.get(str(id), 0)) if places is Dictionary else 0,
			"wage": int(wages.get(str(id), 0)) if wages is Dictionary else 0,
			"skill": int(bias.SkillId), "skill_name": String(skill.get("Name", "")),
			"physical": bool(skill.get("Physical", true)), "learn_rate": float(skill.get("LearnRate", 1.0)),
		})
	return out


## Põe ou troca um ofício (o mesmo `id`; `id` < 0 = novo). `skill` NEW_SKILL cria a habilidade; `known_skills` são os ids que o lugar já usa.
static func with_trade(text: String, trade: Dictionary, known_skills: Array = []) -> String:
	var dynamics = _parse(text, "Dynamics")
	if not (dynamics is Dictionary):
		dynamics = {}
	for key in ["ProfessionBiases", "SkillBiases", "TransformationRules"]:
		if not (dynamics.get(key) is Array):
			dynamics[key] = []
	var ids: Array = _whole_numbers(text, "ProfessionIds")
	var id := int(trade.get("id", -1))
	if id < 0:
		id = 1
		for other in ids + dynamics.ProfessionBiases.map(func(b): return int(b.get("ProfessionId", 0))):
			id = maxi(id, int(other) + 1)
	var skill := int(trade.get("skill", NEW_SKILL))
	if skill < 0:
		skill = FIRST_OWN_SKILL
		for other in known_skills + dynamics.SkillBiases.map(func(b): return int(b.get("SkillId", 0))):
			skill = maxi(skill, int(other) + 1)

	var bias := _bias_of(dynamics.ProfessionBiases, "ProfessionId", id)
	bias.merge({"Name": String(trade.name), "SkillId": skill}, true)
	if String(trade.get("name_female", "")) != "":
		bias.NameFemale = String(trade.name_female)
	else:
		bias.erase("NameFemale")
	if String(trade.get("skill_name", "")) != "":
		_bias_of(dynamics.SkillBiases, "SkillId", skill).merge({"Name": String(trade.skill_name), "Physical": bool(trade.get("physical", true)),
			"LearnRate": float(trade.get("learn_rate", 1.0))}, true)
	if not ids.has(id):
		ids.append(id)
	var out := JsonRaw.set_member(text, "ProfessionIds", emit(ids))
	out = JsonRaw.set_member(out, "Dynamics", emit(dynamics))
	if int(trade.get("location", 0)) > 0:
		out = _with_number(out, "LocationTypeByProfession", id, int(trade.location))
	return _with_number(out, "WageByProfession", id, int(trade.get("wage", 0)))


## Tira um ofício próprio e a habilidade dele, se nenhum outro ofício a usa.
static func without_trade(text: String, id: int) -> String:
	var dynamics = _parse(text, "Dynamics")
	if not (dynamics is Dictionary):
		return text
	var skill := -1
	for bias in dynamics.get("ProfessionBiases", []):
		if int(bias.ProfessionId) == id:
			skill = int(bias.get("SkillId", -1))
	dynamics.ProfessionBiases = dynamics.get("ProfessionBiases", []).filter(func(b): return int(b.ProfessionId) != id)
	if not dynamics.ProfessionBiases.any(func(b): return int(b.get("SkillId", -1)) == skill):
		dynamics.SkillBiases = dynamics.get("SkillBiases", []).filter(func(b): return int(b.SkillId) != skill or not b.has("LearnRate"))
	var out := JsonRaw.set_member(text, "ProfessionIds", emit(_whole_numbers(text, "ProfessionIds").filter(func(i): return i != id)))
	out = JsonRaw.set_member(out, "Dynamics", emit(dynamics))
	for key in ["LocationTypeByProfession", "WageByProfession"]:
		var map = _parse(out, key)
		if map is Dictionary and map.erase(str(id)):
			out = JsonRaw.set_member(out, key, emit(map))
	return out


## Podem nascer ofícios novos da prática? (bloco `EmergentTrades`; ausente = não)
static func trades_emerge(text: String) -> bool:
	var block = _parse(text, "EmergentTrades")
	return block is Dictionary and bool(block.get("Enabled", true))


## Liga ou desliga, guardando os outros campos do bloco; desligar onde ele não existe não mexe no texto.
static func with_emergent_trades(text: String, on: bool) -> String:
	var block = _parse(text, "EmergentTrades")
	if not on and not (block is Dictionary):
		return text
	if not (block is Dictionary):
		block = {}
	block.Enabled = on
	return JsonRaw.set_member(text, "EmergentTrades", emit(block))


const NEW_BUILDING_SIDE := 8 ## o lado que se guarda para o prédio novo: cabe a planta em branco e folga para crescer


## O canto de um lugar para um prédio novo: perto da primeira vila, fora do largo dela (#659: a praça não recebe prédio) e longe dos outros locais.
## Água e rua quem confere é o servidor. Num mapa apertado demais, o canto do mapa.
static func free_spot(text: String) -> Vector2i:
	var values := read(text)
	var layout = _parse(text, "CityLayout")
	var square := int(layout.get("SquareRadiusCells", 5)) if layout is Dictionary else 5
	var towns: Array = values.settlements.map(func(s): return Vector2i(int(s.x), int(s.y)))
	var center: Vector2i = towns[0] if not towns.is_empty() else Vector2i(values.width, values.height) / 2
	var taken: Array = read_workplaces(text).map(func(w): return Rect2i(int(w.get("X", 0)), int(w.get("Y", 0)), NEW_BUILDING_SIDE, NEW_BUILDING_SIDE))
	for town in towns:
		taken.append(Rect2i(town, Vector2i.ONE).grow(square + 1))
	for distance in range(square + 2, maxi(values.width, values.height)):
		for step in [Vector2i(1, 0), Vector2i(0, 1), Vector2i(-1, 0), Vector2i(0, -1), Vector2i(1, 1), Vector2i(-1, 1), Vector2i(1, -1), Vector2i(-1, -1)]:
			var spot := Rect2i(center + step * distance, Vector2i(NEW_BUILDING_SIDE, NEW_BUILDING_SIDE))
			if Rect2i(1, 1, values.width - 2, values.height - 2).encloses(spot) and not taken.any(func(other): return other.intersects(spot)):
				return spot.position
	return Vector2i.ZERO


# --- modelos do criador (#46) ------------------------------------------------------

## O bloco de uma família, o mesmo texto que `with_households` põe no cenário (é o que o modelo guarda). Sem o assentamento: ele é do mundo, não da família.
static func family_block(family: Dictionary) -> String:
	var alone := family.duplicate()
	alone["settlement"] = ""
	var list := JsonRaw.member(with_households("{}", [alone]), "AuthoredHouseholds")
	return list.substr(1, list.length() - 2)


## A família de um modelo, no formato de `with_households`; vazio se o texto não é uma família.
static func family_from_block(block: String) -> Dictionary:
	var families := read_households('{"AuthoredHouseholds":[%s]}' % block)
	return families[0] if families.size() == 1 else {}


# --- poderes próprios (#46): `Extraordinary.Descriptors` do cenário -----------------

## Os poderes que a pessoa pode mexer: os de fábrica (`factory_powers`) ficam de fora.
static func read_powers(text: String) -> Array:
	return _powers(text).own


## Os poderes que o próprio mundo usa: as origens (`Extraordinary.Origins`: corpo, exposição, objeto, treino) os citam pelo nome. Tirar ou renomear um
## deixaria a origem apontando para o vazio, e o mundo não abriria.
static func factory_powers(text: String) -> Array:
	return _powers(text).factory


static func _powers(text: String) -> Dictionary:
	var block = _parse(text, "Extraordinary")
	var out := {"factory": [], "own": []}
	if block is Dictionary:
		var cited := {}
		_cited(block.get("Origins"), cited)
		for power in block.get("Descriptors", []):
			out["factory" if cited.has(String(power.Id)) else "own"].append(power)
	return out


## Todo nome sob "Power" ou "Powers", em qualquer profundidade.
static func _cited(node: Variant, into: Dictionary) -> void:
	if node is Array:
		for item in node:
			_cited(item, into)
	elif node is Dictionary:
		for key in node:
			if key == "Power":
				into[String(node[key])] = true
			elif key == "Powers":
				for id in node[key]:
					into[String(id)] = true
			else:
				_cited(node[key], into)


## Troca os poderes da pessoa; os de fábrica e o resto do bloco ficam como estavam, no texto em que vieram. O bloco nasce ligado com o primeiro poder
## e sai com o último: `Enabled: false` escrito aqui brigaria com um pacote que traz poderes. Sem mudança, o texto volta igual.
static func with_powers(text: String, powers: Array) -> String:
	var now := _powers(text)
	if emit(powers) == emit(now.own):
		return text
	var all: Array = now.factory + powers
	var raw := JsonRaw.member(text, "Extraordinary")
	if raw == "":
		return JsonRaw.set_member(text, "Extraordinary", emit({"Enabled": true, "Descriptors": all}))
	if all.is_empty() and _parse(text, "Extraordinary").keys().all(func(key): return key in ["Enabled", "Descriptors"]):
		return JsonRaw.remove_member(text, "Extraordinary")
	raw = JsonRaw.set_member(raw, "Descriptors", emit(all))
	if not all.is_empty():
		raw = JsonRaw.set_member(raw, "Enabled", "true")
	return JsonRaw.replace_member(text, "Extraordinary", raw)


## De onde vêm os poderes que não são da pessoa, para a tela: "fábrica", os pacotes escolhidos, ou vazio.
static func powers_from(text: String, packs: String) -> String:
	return ", ".join(PackedStringArray((["fábrica"] if not factory_powers(text).is_empty() else []) + ([packs] if packs != "" else [])))


# --- tipos de prédio próprios (#46) -------------------------------------------------

const FIRST_OWN_TYPE := 100 ## acima dos tipos que os cenários de fábrica usam


## [{id, name, furnishings: [móvel], rooms: [cômodo], recipe: {o que produz}}]
static func read_building_types(text: String) -> Array:
	var own: Array = _place_names(text).filter(func(item): return int(item.Id) >= FIRST_OWN_TYPE)
	var furnishings = _parse(text, "Furnishings")
	var rooms = _parse(text, "Rooms")
	var plans: Dictionary = rooms.get("plans", {}) if rooms is Dictionary else {}
	var recipes := read_recipes(text)
	var out: Array = []
	for item in own:
		var key := str(int(item.Id))
		out.append({"id": int(item.Id), "name": String(item.Name),
			"furnishings": furnishings.get(key, []) if furnishings is Dictionary else [], "rooms": plans.get(key, []), "recipe": recipes.get(key, {})})
	return out


## O que cada tipo de local produz (`Recipes`), pelo número do tipo em texto. Local sem receita não dá renda, e ninguém o prefere a outro emprego.
static func read_recipes(text: String) -> Dictionary:
	var parsed = _parse(text, "Recipes")
	return parsed if parsed is Dictionary else {}


## Os nomes de tipo de local que o cenário declara (`Descriptors.LocationType`), os de fábrica e os da pessoa.
static func _place_names(text: String) -> Array:
	var names = _parse(text, "Descriptors")
	var places = names.get("LocationType") if names is Dictionary else null
	return places if places is Array else []


static func _with_place_names(text: String, places: Array) -> String:
	var names := JsonRaw.member(text, "Descriptors")
	if names == "":
		return JsonRaw.set_member(text, "Descriptors", emit({"LocationType": places}))
	return JsonRaw.replace_member(text, "Descriptors", JsonRaw.set_member(names, "LocationType", emit(places)))


## Põe ou troca um tipo (`id` < 0 = novo): o nome em `Descriptors.LocationType`, a mobília em `Furnishings` e os cômodos em `Rooms.plans`, os blocos que o motor já lê.
static func with_building_type(text: String, type: Dictionary) -> String:
	var ids: Array = _whole_numbers(text, "LocationTypeIds")
	var id := int(type.get("id", -1))
	if id < 0:
		id = FIRST_OWN_TYPE
		for other in Array(building_types(text)) + read_building_types(text).map(func(t): return t.id):
			id = maxi(id, int(other) + 1)
	# lista vazia quer dizer "qualquer tipo": pôr só este nela proibiria todos os outros
	if not ids.is_empty() and not (id in ids):
		ids.append(id)
	var out := JsonRaw.set_member(text, "LocationTypeIds", emit(ids))
	var places: Array = _place_names(text)
	var at := places.find_custom(func(item): return int(item.Id) == id)
	if at < 0:
		places.append({"Id": id, "Name": String(type.name)})
	else:
		places[at].Name = String(type.name)
	out = _with_place_names(out, places)
	out = _with_entry(out, "Furnishings", "", str(id), type.get("furnishings", []))
	out = _with_entry(out, "Recipes", "", str(id), type.get("recipe", {}))
	return _with_entry(out, "Rooms", "plans", str(id), type.get("rooms", []))


static func without_building_type(text: String, id: int) -> String:
	var ids: Array = _whole_numbers(text, "LocationTypeIds")
	var kept := ids.filter(func(other): return int(other) != id)
	var out := JsonRaw.set_member(text, "LocationTypeIds", emit(ids if kept.is_empty() else kept)) # vazia passaria a valer "qualquer tipo"
	out = _with_place_names(out, _place_names(text).filter(func(item): return int(item.Id) != id))
	out = _with_entry(out, "Furnishings", "", str(id), null)
	out = _with_entry(out, "Recipes", "", str(id), null)
	return _with_entry(out, "Rooms", "plans", str(id), null)


## O bloco de um tipo de prédio, como o modelo o guarda.
static func building_type_block(type: Dictionary) -> String:
	var block := {"Name": String(type.name), "Furnishings": type.get("furnishings", []), "Rooms": type.get("rooms", [])}
	if not type.get("recipe", {}).is_empty():
		block["Recipe"] = type.recipe
	return emit(block)


## Uma entrada de tabela do cenário (`Furnishings["100"]`, `Rooms.plans["100"]`); lista vazia ou nula tira a entrada (vale a padrão do lugar).
static func _with_entry(text: String, block: String, table: String, key: String, value: Variant) -> String:
	var root = _parse(text, block)
	if not (root is Dictionary):
		root = {}
	var entries: Dictionary = root if table == "" else root.get(table, {})
	if (value is Array or value is Dictionary) and not value.is_empty():
		entries[key] = value
	elif entries.has(key):
		entries.erase(key)
	else:
		return text
	if table != "":
		root[table] = entries
	return JsonRaw.set_member(text, block, emit(root))


static func _whole_numbers(text: String, key: String) -> Array:
	var parsed = _parse(text, key)
	return parsed.map(func(v): return int(v)) if parsed is Array else []


static func _bias_of(list: Array, key: String, id: int) -> Dictionary:
	for item in list:
		if int(item.get(key, -1)) == id:
			return item
	var fresh := {key: id, "Weight": 1.0}
	list.append(fresh)
	return fresh


static func _with_number(text: String, key: String, id: int, value: int) -> String:
	var map = _parse(text, key)
	if not (map is Dictionary):
		map = {}
	map[str(id)] = value
	return JsonRaw.set_member(text, key, emit(map))


# --- catálogo do lugar, para os editores (#46) ---------------------------------------

## Quem trabalha num tipo de prédio: os ofícios de `LocationTypeByProfession`.
static func trades_at(text: String, type_id: int) -> Array[int]:
	var out: Array[int] = []
	var by_trade = _parse(text, "LocationTypeByProfession")
	for id in by_trade if by_trade is Dictionary else {}:
		if int(by_trade[id]) == type_id:
			out.append(int(id))
	return out


static func trade_place(text: String, profession: int) -> int:
	var by_trade = _parse(text, "LocationTypeByProfession")
	return int(by_trade.get(str(profession), -1)) if by_trade is Dictionary else -1


static func with_trade_place(text: String, profession: int, type_id: int) -> String:
	var by_trade = _parse(text, "LocationTypeByProfession")
	if not (by_trade is Dictionary):
		return text
	by_trade[str(profession)] = type_id
	return JsonRaw.set_member(text, "LocationTypeByProfession", emit(by_trade))


## Os móveis do rascunho: id -> descritor. Só o que se põe numa casa (o que tem ponto de uso ou aparece na mobília de algum tipo).
static func furniture(text: String) -> Dictionary:
	var placed := {}
	var furnishings = _parse(text, "Furnishings")
	if furnishings is Dictionary:
		for list in furnishings.values():
			for id in list if list is Array else []:
				placed[String(id)] = true
	var out := {}
	var objects = _parse(text, "Objects")
	for descriptor in objects if objects is Array else []:
		if placed.has(String(descriptor.get("id", ""))) or not (descriptor.get("usePoints", []) as Array).is_empty():
			out[String(descriptor.id)] = descriptor
	return out


const OBJECT_TEXT := {"table": "Mesa", "bench": "Banco", "crate": "Caixote", "barrel": "Barril", "counter": "Balcão", "shelf": "Prateleira",
	"bed": "Cama", "chest": "Baú", "anvil": "Bigorna"} ## os do catálogo mais simples, que não trazem nome


static func piece_name(catalog: Dictionary, id: String) -> String:
	return String(catalog.get(id, {}).get("name", OBJECT_TEXT.get(id, id)))


## Os tipos de cômodo do rascunho.
static func room_kinds(text: String) -> Array[String]:
	var out: Array[String] = []
	var rooms = _parse(text, "Rooms")
	for kind in rooms.get("kinds", []) if rooms is Dictionary else []:
		out.append(String(kind.id))
	return out
