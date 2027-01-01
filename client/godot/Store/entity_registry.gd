extends RefCounted
## Registro local de entidades observáveis (ADR-0047, etapa 1): toda coisa clicável tem uma referência {kind, id} e um
## nome legível. Só junta o que já chegou (store, catálogo do período, fichas lidas); nunca pergunta ao servidor.
## Parentesco e moradia que o contrato não lista (filhos, moradores) são aprendidos das fichas já abertas: "conhecidos".

const PERSON := "person"
const BUILDING := "building"
const CITY := "city"
const PROCESS := "process"
const OBJECT := "object"
const WORKPLACE := "workplace"
const HOUSEHOLD := "household"
const EVENT := "event"
const CROP := "crop"
const ANIMAL := "animal"
const FAUNA := "fauna" ## bando agregado do mapa-múndi (id = "espécie:região")
const LEAVING := "leaving"
const ITEM := "item" ## peça inventada (objeto da projeção, id numérico); OBJECT é a mobília do interior (id do catálogo)
const STREET := "street" ## célula de rua da camada `Roads` (id = "x,y"; AD-177)
const WORK := "work" ## obra em andamento (AD-193; id da obra do motor)
const WELL := "well" ## poço ou chafariz (#194; id do motor)
const KINDS := [PERSON, BUILDING, CITY, PROCESS, OBJECT, WORKPLACE, HOUSEHOLD, EVENT, CROP, ANIMAL, FAUNA, LEAVING, ITEM, STREET, WORK, WELL]
## Tipo local -> tipo da rota `GET /entities/{kind}/{id}` (AD-170); ausente = sem rota (evento, processo, mobília, bando).
const SERVER_KINDS := {PERSON: "npc", BUILDING: "building", CITY: "city", CROP: "crop", ANIMAL: "animal", LEAVING: "leaving",
	ITEM: "object", WORKPLACE: "workplace", HOUSEHOLD: "household", WORK: "work", WELL: "well"}
const LOCAL_KINDS := {"npc": PERSON, "pessoa": PERSON, "building": BUILDING, "predio": BUILDING, "city": CITY, "cidade": CITY,
	"crop": CROP, "lavoura": CROP, "animal": ANIMAL, "object": ITEM, "objeto": ITEM, "leaving": LEAVING, "espolio": LEAVING,
	"household": HOUSEHOLD, "casa": HOUSEHOLD, "workplace": WORKPLACE, "oficina": WORKPLACE, "work": WORK, "obra": WORK,
	"well": WELL, "poco": WELL}
const STAGE_NAMES := {"unsown": "sem semear", "planted": "plantado", "growing": "crescendo", "mature": "maduro",
	"harvested": "colhido", "fallow": "pousio"}
const SPECIES_NAMES := {"rabbit": "Coelho", "wolf": "Lobo", "deer": "Cervo", "fox": "Raposa", "sheep": "Ovelha", "cow": "Vaca",
	"pig": "Porco", "chicken": "Galinha", "boar": "Javali", "bear": "Urso", "horse": "Cavalo", "dog": "Cão", "goat": "Cabra",
	"cat": "Gato", "squirrel": "Esquilo", "turtle": "Tartaruga", "beaver": "Castor", "seagull": "Gaivota", "songbird": "Passarinho", "crow": "Corvo",
	"hawk": "Gavião", "duck": "Pato", "heron": "Garça", "parrot": "Arara", "fish": "Peixe", "dolphin": "Golfinho",
	"lebre-de-lume": "Lebre-de-lume", "potro-de-neblina": "Potro-de-neblina", "serpe-do-telhado": "Serpe-do-telhado"}

const PROCESS_NAMES := {
	"rest": "Descanso", "food": "Refeição", "cook-food": "Cozinhar", "collect-water": "Buscar água",
	"deliver-water": "Entregar água", "carry-water": "Carregar água", "plant-crop": "Plantio", "water-crop": "Rega",
	"harvest-crop": "Colheita", "construction": "Obra", "build-work": "Obra", "process": "Trabalho",
}
const KIND_NAMES := {"rest": "Descanso", "food": "Refeição", "cook": "Cozinha", "water": "Água", "crop": "Lavoura",
	"construction": "Obra", "build-work": "Obra", "extraordinary-construct": "Construto extraordinário", "process": "Trabalho"}

var store
var professions: Dictionary = {} ## id -> nome (catálogo do período)
var skills: Dictionary = {}
var resources: Dictionary = {}
var building_types: Dictionary = {} ## id -> nome (descritores BuildingType do período)
var location_types: Dictionary = {}
var cultures: Dictionary = {}
var details: Dictionary = {} ## npc id -> última ficha lida (GET /npcs/{id})
var children: Dictionary = {} ## npc id -> {filho: true} aprendido das fichas
var households: Dictionary = {} ## household id -> {npc: true}
var workers: Dictionary = {} ## workplace id -> {npc: true}
var objects: Dictionary = {} ## "id do catálogo" -> descritor do objeto do interior aberto
var events: Dictionary = {} ## id do evento -> Parse.event ({id, label, kind, tick, cell, has_cell, involved, record_only})
var event_order: Array = [] ## ids na ordem de chegada (linha do tempo), no máximo MAX_EVENTS
var entity_names: Dictionary = {} ## "kind:id" -> nome que o servidor deu (links e fichas de /entities)
const MAX_EVENTS := 200
var household_buildings: Dictionary = {} ## household id -> prédio da casa (ficha da pessoa, AD-170)


static func ref(kind: String, id: Variant) -> Dictionary:
	return {"kind": kind, "id": id}


static func key(entity: Dictionary) -> String:
	return "%s:%s" % [entity.get("kind", ""), str(entity.get("id", ""))]


func _init(p_store = null) -> void:
	store = p_store


## Nomes do catálogo do período (`GET /periods/{id}/catalog`); campos ausentes ficam vazios e caem no número.
func load_catalog(body: Dictionary) -> void:
	professions = {}
	for profession_id in body.get("professionIds", []):
		professions[int(profession_id)] = String(body.get("professionNames", {}).get(str(int(profession_id)), "Profissão %d" % int(profession_id)))
	skills = {}
	for skill_id in body.get("skillIds", []):
		skills[int(skill_id)] = String(body.get("skillNames", {}).get(str(int(skill_id)), "Habilidade %d" % int(skill_id)))
	var descriptors: Dictionary = body.get("descriptors", {}) if body.get("descriptors") is Dictionary else {}
	resources = _names(descriptors.get("resource", []))
	building_types = _names(descriptors.get("buildingType", []))
	location_types = _names(descriptors.get("locationType", []))
	cultures = _names(descriptors.get("culture", []))


## #732: os nomes que o cenário deste mundo soma aos do período (`names` de `GET /world/info`, id -> nome); eles valem sobre os do período.
func add_names(names: Dictionary) -> void:
	for pair in [["professions", professions], ["skills", skills], ["resources", resources], ["buildingTypes", building_types],
			["locationTypes", location_types], ["cultures", cultures]]:
		var own = names.get(pair[0])
		for id in own if own is Dictionary else {}:
			pair[1][int(id)] = String(own[id])


static func _names(list: Variant) -> Dictionary:
	var out := {}
	for descriptor in list if list is Array else []:
		out[int(descriptor.id)] = String(descriptor.get("name", ""))
	return out


## #209: quem o corpo de quem joga conhece e o jogador ainda não sabe quem é (id -> como o motor o chama); vazio sem posse. Troca só com a oferta do motor.
static var unnamed: Dictionary = {}


## As pessoas da oferta: o motor diz de quem o nome falta (`unnamed`) e de quem já se sabe.
static func learn_names(offers: Array) -> void:
	for offer in offers:
		if String(offer.get("kind", "")) != "person":
			continue
		if offer.get("unnamed") == true:
			unnamed[int(offer.id)] = String(offer.get("label", ""))
		else:
			unnamed.erase(int(offer.id))


## #1462: quem está à vista e de quem o corpo não tem o nome, dito com as metas: o rótulo, o mapa e as fichas chamam a pessoa como o motor a descreve.
static func learn_strangers(list: Array) -> void:
	for person in list:
		if person is Dictionary and person.has("id"):
			unnamed[int(person.id)] = String(person.get("label", ""))


## #1462: o administrador lê também o nome que o corpo não sabe, sempre marcado como dele; desliga na janela da pessoa.
static var admin_names := false
const ADMIN_MARK := "%s [admin: %s]"


## O nome de `id` como quem joga o tem; `real` é o do mundo.
static func shown_name(id: int, real: String) -> String:
	if not unnamed.has(id):
		return real
	return ADMIN_MARK % [unnamed[id], real] if admin_names and real != "" else String(unnamed[id])


func person_name(id: int) -> String:
	return shown_name(id, _real_name(id)) if unnamed.has(id) else _real_name(id)


func _real_name(id: int) -> String:
	if store != null and store.names.has(id):
		return String(store.names[id])
	var detail = details.get(id)
	if detail is Dictionary and String(detail.get("name", "")) != "":
		return String(detail.name)
	return "Pessoa nº %d" % id


func profession_name(id: int) -> String:
	return String(professions.get(id, "ofício nº %d" % id)) if id >= 0 else "sem ofício"


func building_type_name(type_id: int) -> String:
	if building_types.has(type_id) and String(building_types[type_id]) != "":
		return String(building_types[type_id])
	return "Casa" if type_id == -1 else "Prédio tipo %d" % type_id


## #225: o nome do prédio para o jogador, nunca "Prédio tipo 2 · Edifício 3": o local de trabalho que funciona nele ("Lavoura"), o tipo
## quando o período o nomeia, a casa da família que mora nele ("Casa dos Morrenow"), o nome que o servidor deu no vínculo e, por
## último, a função ("Oficina", "Casa", "Prédio").
func building_name(id: int, server_name: String = "") -> String:
	var state: Dictionary = store.building_states.get(id, {}) if store != null else {}
	var building = store.buildings.get(id) if store != null else null
	var use: Dictionary = state.get("use", {})
	if String(use.get("name", "")) != "": # #186: o nome que o povo deu à casa aberta
		return String(use.name)
	if String(state.get("location_type_name", "")) != "":
		return String(state.location_type_name)
	var typed := String(state.get("type_name", ""))
	if typed == "" and building != null and building_types.has(int(building.type)):
		typed = String(building_types[int(building.type)])
	if typed != "":
		return typed
	var residents: Array = state.get("residents", [])
	if not residents.is_empty():
		var surname := family_name(person_name(int(residents[0])))
		if surname != "":
			return "Casa dos %s" % surname
	if server_name != "" and not server_name.begins_with("Prédio tipo"):
		return server_name.left(1).to_upper() + server_name.substr(1) # "casa dos Morrenow" -> "Casa dos Morrenow"
	var function := String(state.get("function", ""))
	if "workplace" in function or state.get("workplace_id") != null:
		return "Oficina"
	if "lodging" in function:
		return "Hospedaria"
	if "dwelling" in function or (building != null and int(building.type) == -1):
		return "Casa"
	return "Prédio"


## O sobrenome (última palavra) de um nome conhecido; vazio para "Pessoa nº 3" ou nome de uma palavra só.
static func _upper_first(text: String) -> String:
	return text.left(1).to_upper() + text.substr(1)


static func family_name(full_name: String) -> String:
	if full_name.begins_with("Pessoa nº") or not " " in full_name.strip_edges():
		return ""
	return full_name.strip_edges().get_slice(" ", full_name.strip_edges().get_slice_count(" ") - 1)


func process_name(process: Dictionary) -> String:
	var by_descriptor := String(PROCESS_NAMES.get(String(process.get("descriptor", "")), ""))
	return by_descriptor if by_descriptor != "" else String(KIND_NAMES.get(String(process.get("kind", "")), String(process.get("kind", "processo"))))


## Título curto de qualquer referência (botão de link, histórico, dica).
func title_of(entity: Dictionary) -> String:
	var id = entity.get("id")
	match String(entity.get("kind", "")):
		PERSON:
			return person_name(int(id))
		BUILDING:
			return building_name(int(id), String(entity_names.get(key(entity), "")))
		CITY:
			if store != null and String(store.city.get("id", "")) == String(id) and String(store.city.get("name", "")) != "":
				return String(store.city.name)
			var city = store.cities.get(String(id)) if store != null else null
			return String(city.name) if city != null and String(city.name) != "" else "Cidade"
		PROCESS:
			var process = store.processes.get(int(id)) if store != null else null
			return process_name(process) if process != null else "Processo encerrado"
		OBJECT:
			var descriptor: Dictionary = objects.get(String(id), {})
			return String(descriptor.get("name", String(id).capitalize()))
		WORKPLACE:
			return String(entity_names.get(key(entity), "Oficina")) # #225: sem o número interno
		HOUSEHOLD:
			return _upper_first(String(entity_names.get(key(entity), "Casa"))) # "casa dos Normorar" -> "Casa dos Normorar"
		EVENT:
			return event_title(events.get(int(id), {}))
		CROP:
			var crop = store.crops.get(int(id)) if store != null else null
			if crop == null:
				return String(entity_names.get(key(entity), "Lavoura nº %d" % int(id)))
			return "Lavoura de %s" % (String(crop.resource_name) if String(crop.resource_name) != "" else "recurso %d" % int(crop.resource_id))
		ANIMAL:
			var animal = store.animals.get(int(id)) if store != null else null
			return species_name(String(animal.species)) if animal != null else String(entity_names.get(key(entity), "Animal"))
		FAUNA:
			var group = store.fauna_groups.get(String(id)) if store != null else null
			return "Bando de %s (%d)" % [species_name(String(group.species)), int(group.count)] if group != null else "Bando"
		LEAVING:
			var leaving = store.leavings.get(int(id)) if store != null else null
			if leaving != null and float(leaving.get("fell_ms", -1.0)) >= 0.0: # #904
				return "Caiu do céu"
			return "Espólio de %s" % person_name(int(leaving.dead_id)) if leaving != null and int(leaving.dead_id) >= 0 else "Espólio"
		ITEM:
			return String(entity_names.get(key(entity), "Objeto nº %d" % int(id)))
		WORK:
			var work = store.works.get(int(id)) if store != null else null
			if work == null:
				return String(entity_names.get(key(entity), "Obra nº %d" % int(id)))
			return "Obra: %s" % preload("res://Store/work_book.gd").what(work)
		WELL:
			var well = store.wells.get(int(id)) if store != null else null
			return String(entity_names.get(key(entity), preload("res://Store/well_book.gd").name_of(well) if well != null else "Poço"))
		STREET:
			var road = store.roads.get(street_cell(String(id))) if store != null else null
			return preload("res://Scenes/render/street_style.gd").title_of(road) if road != null else "Rua"
	return str(id)


## "x,y" (id de rua) -> célula.
static func street_cell(id: String) -> Vector2i:
	var parts := id.split(",")
	return Vector2i(parts[0].to_int(), parts[1].to_int()) if parts.size() == 2 else Vector2i(-(1 << 20), -(1 << 20))


## Guarda a ficha e aprende os vínculos que ela revela (pais → filhos, casa → moradores, emprego → trabalhadores).
func learn_person(id: int, detail: Dictionary) -> void:
	details[id] = detail
	for parent_key in ["motherId", "fatherId"]:
		var parent = detail.get(parent_key)
		if parent is Dictionary:
			children.get_or_add(int(parent.value), {})[id] = true
	var household = detail.get("household")
	if household is Dictionary:
		households.get_or_add(int(household.value), {})[id] = true
	var employer = detail.get("employer")
	if employer is Dictionary:
		workers.get_or_add(int(employer.value), {})[id] = true
	for child in detail.get("childIds", []) if detail.get("childIds") is Array else []: # AD-170: todos os filhos
		children.get_or_add(id, {})[int(child.value) if child is Dictionary else int(child)] = true
	var employment = detail.get("employment")
	if employment is Dictionary and employment.get("id") is Dictionary and employment.get("name") is String:
		entity_names[key(ref(WORKPLACE, int(employment.id.value)))] = String(employment.name)
	var home = detail.get("householdBuildingId")
	if home is Dictionary and household is Dictionary:
		household_buildings[int(household.value)] = int(home.value)


static func sorted_ids(bag: Dictionary) -> Array:
	var ids: Array = bag.keys()
	ids.sort()
	return ids


func known_children(id: int) -> Array:
	return sorted_ids(children.get(id, {}))


func known_household(household_id: int) -> Array:
	return sorted_ids(households.get(household_id, {}))


func known_workers(workplace_id: int) -> Array:
	return sorted_ids(workers.get(workplace_id, {}))


## Profissão e idade conhecidas (só de quem já teve a ficha lida): o corpo do NPC usa no lugar do modelo base.
static func species_name(species: String) -> String:
	return String(SPECIES_NAMES.get(species.to_lower(), species.capitalize() if species != "" else "Animal"))


## Aprende os nomes que a rota de inspeção dá (a própria entidade e cada link): casa e trabalho passam a ter nome real.
func learn_entity(body: Dictionary) -> void:
	var own_kind := String(LOCAL_KINDS.get(String(body.get("kind", "")), ""))
	if own_kind != "" and String(body.get("name", "")) != "":
		_learn_name(own_kind, body.get("id"), String(body.name))
	for link in body.get("links", []) if body.get("links") is Array else []:
		var kind := String(LOCAL_KINDS.get(String(link.get("kind", "")), ""))
		if kind != "" and link.get("name") is String and String(link.name) != "":
			_learn_name(kind, link.get("id"), String(link.name))


func _learn_name(kind: String, id: Variant, name: String) -> void:
	entity_names[key(ref(kind, id_for(kind, id)))] = name
	if kind == PERSON:
		preload("res://lang/lang.gd").person(name) # #1373
	if kind == PERSON and store != null and not store.names.has(int(id_for(kind, id))):
		store.names[int(id_for(kind, id))] = name


## Id no tipo local: cidade é Guid (texto), o resto é número.
static func id_for(kind: String, raw: Variant) -> Variant:
	return String(raw) if kind == CITY else int(str(raw))


## Guarda um evento do delta na linha do tempo (o mais antigo sai quando passa de MAX_EVENTS).
func remember_event(event: Dictionary) -> void:
	var id := int(event.id)
	if not events.has(id):
		event_order.append(id)
	events[id] = event
	while event_order.size() > MAX_EVENTS:
		events.erase(event_order.pop_at(_least_missed()))


## #1465: sai primeiro a miudeza mais velha: dezenas de plantas por hora empurravam para fora da lista a morte do dia.
func _least_missed() -> int:
	for i in event_order.size() - 1:
		if bool(events[event_order[i]].get("told", {}).get("small", false)):
			return i
	return 0


const CASE_WORDS := {"authorId": "autor(a)", "victimId": "vítima"}


## Título do evento para a tela. Violência sexual, doméstica e contra criança (`record_only`) mostram SÓ o registro
## estruturado, nunca o rótulo narrado (decisão 5 do ADR-0047).
func event_title(event: Dictionary) -> String:
	if event.is_empty():
		return "Evento"
	if bool(event.get("record_only", false)):
		var involved: Dictionary = event.get("involved", {})
		var parts: Array[String] = ["Registro de crime"]
		if involved.has("caseId"):
			parts.append("caso nº %d" % int(involved.caseId))
		if involved.has("outcome"):
			parts.append(String(involved.outcome))
		return " · ".join(parts)
	var told: Dictionary = event.get("told", {})
	if String(told.get("text", "")) != "": # #1465: a frase da API já diz quem, o quê e onde
		return String(told.text)
	var title := String(event.get("label", "Evento")) if String(event.get("label", "")) != "" else "Evento"
	var involved: Dictionary = event.get("involved", {})
	if involved.has("workId") and String(involved.get("outcome", "")) != "": # AD-193: o que a obra levanta (casa, oficina, prédio)
		title += " — %s" % work_kind_text(String(involved.outcome))
	var motive := String(involved.get("motive", ""))
	return title + (" (%s)" % motive_text(motive) if motive != "" else "")


## Tipo da obra no payload (casa, oficina, predio-N, calcamento) em palavras.
func work_kind_text(kind: String) -> String:
	if kind.begins_with("predio-"):
		var name := building_type_name(kind.trim_prefix("predio-").to_int())
		return name.to_lower() if name != "" else "prédio da cidade"
	return {"casa": "casa", "oficina": "oficina", "reforma": "reforma", "poco": "poço", "chafariz": "chafariz", "calcamento": "calçamento", "ponte": "ponte", "desfeita": "obra desfeita",
		"sem-pagamento": "sem pagamento", "emprego": "voltou ao emprego", "vez": "a vez passou a outra obra"}.get(kind, kind.replace("-", " "))


## Motivo do evento (`involved.motive`, AD-183/186) em palavras; motivo novo que o cliente não conhece vai como veio.
const MOTIVES := {"xara": "leva o nome de quem morreu", "mesmo-nome": "mesmo nome na família", "fundador": "liderou a fundação",
	"temperamento": "temperamento", "desemprego": "sem trabalho", "resgate": "resgate", "posse": "para ficar com a pessoa", "a-forca": "levou à força",
	"fome": "fome", "miseria": "miséria", "oportunidade": "oportunidade", "ofensa": "ofensa", "ciume": "ciúme",
	"traicao": "traição", "heranca": "herança", "denuncia": "denúncia", "vinganca": "vingança",
	"procurar-companhia": "procurar companhia", "acolher-crianca": "acolher criança"}


static func motive_text(motive: String) -> String:
	return String(MOTIVES.get(motive, motive.replace("-", " ").replace("_", " ")))


## Envolvidos do evento como links: [rótulo, ref]. Para registro só de crime, também autor, vítima e caso (sem descrição).
func event_links(event: Dictionary) -> Array:
	var involved: Dictionary = event.get("involved", {})
	var links: Array = []
	for spec in [["authorId", "Autor(a)"], ["victimId", "Vítima"], ["subjectId", "Pessoa"], ["otherId", "Outra pessoa"]]:
		if involved.has(spec[0]):
			links.append([spec[1], ref(PERSON, int(involved[spec[0]]))])
	for related in involved.get("relatedIds", []):
		links.append(["Envolvido(a)", ref(PERSON, int(related))])
	if involved.has("householdId"):
		links.append(["Casa", ref(HOUSEHOLD, int(involved.householdId))])
	if involved.has("buildingId"):
		links.append(["Prédio", ref(BUILDING, int(involved.buildingId))])
	if involved.has("workplaceId"):
		links.append(["Local de trabalho", ref(WORKPLACE, int(involved.workplaceId))])
	if involved.has("leavingId"):
		links.append(["Espólio", ref(LEAVING, int(involved.leavingId))])
	if involved.has("workId"):
		links.append(["Obra", ref(WORK, int(involved.workId))])
	if involved.has("wellId"):
		links.append(["Poço", ref(WELL, int(involved.wellId))])
	if involved.has("cityId"):
		links.append(["Cidade", ref(CITY, String(involved.cityId))])
	var seen := {}
	var unique: Array = []
	for link in links:
		var k := "%s|%s" % [link[0], key(link[1])]
		if not seen.has(k):
			seen[k] = true
			unique.append(link)
	return unique


## Pessoas envolvidas num evento (para o diretor seguir), na ordem: autor, vítima, sujeito, outro, relacionados.
func event_people(event: Dictionary) -> Array:
	var out: Array = []
	for link in event_links(event):
		if String(link[1].kind) == PERSON and not out.has(int(link[1].id)):
			out.append(int(link[1].id))
	return out


func model_of(id: int) -> Dictionary:
	var npc = store.npcs.get(id) if store != null else null
	if npc != null and not npc.get("obs", {}).is_empty():
		return {"profession": int(npc.obs.profession_id), "age": float(npc.obs.age)}
	var detail = details.get(id)
	if not detail is Dictionary:
		return {}
	var profession = detail.get("profession")
	return {"profession": int(profession.id) if profession is Dictionary else -1, "age": float(detail.get("ageYears", 0))}
