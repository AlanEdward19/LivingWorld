extends RefCounted
## Texto e links da ficha de cada tipo (ADR-0047 etapa 3), montados do que a store já tem (projeção do observável) e,
## quando veio, da rota de inspeção `GET /entities/{kind}/{id}` (nome, vínculos e história recente). Crime só de registro
## mostra o registro estruturado, nunca o texto narrado. Só leitura.

const Registry := preload("res://Store/entity_registry.gd")
const Parse := preload("res://Store/observable_parse.gd")
const SkyWatch := preload("res://Scenes/sky/sky_watch.gd")
const Look := preload("res://Scenes/npc_look.gd")
const PackView := preload("res://Scenes/pack_view.gd")
const NumText := preload("res://Scenes/num_text.gd") ## #534: vírgula decimal, ponto de milhar e plural, num lugar só

const FUNCTION_NAMES := {"dwelling": "moradia", "lodging": "hospedagem", "workplace": "local de trabalho", "structure": "estrutura"}
const Style := preload("res://Scenes/render/street_style.gd")
const ACTIVITY_NAMES := {"Rest": "descansando", "Sleep": "dormindo", "Graze": "pastando", "Hunt": "caçando", "Flee": "fugindo",
	"Fly": "voando", "Swim": "nadando", "Hide": "escondido"} ## #167


static func _person(label: String, id: int) -> Array:
	return [label, Registry.ref(Registry.PERSON, id)]


static func _people(label: String, ids: Array) -> Array:
	var out: Array = []
	for id in ids:
		out.append(_person(label, int(id)))
	return out


## Prédio: função, tipo de local, dono, moradores, trabalhadores, estoque e despensa (estado do AD-170).
static func building_state(store, registry, id: int) -> Dictionary:
	var state: Dictionary = store.building_states.get(id, {})
	if state.is_empty():
		return {"lines": [], "links": []}
	var functions: Array = Array(String(state.function).split(",", false))
	var lines: Array[String] = ["Função: %s%s" % [", ".join(functions.map(func(f): return FUNCTION_NAMES.get(f, f))),
		(" (%s)" % state.location_type_name) if String(state.location_type_name) != "" else ""]]
	if String(state.get("neighborhood", "")) != "": # #1367
		lines.append("Bairro: %s" % state.neighborhood)
	if bool(state.closed):
		lines.append("Fechado")
	for fire in store.fires.values(): # #210
		if int(fire.building_id) == id:
			lines.append("Pegando fogo%s" % ((": %d apagando" % int(fire.crew)) if int(fire.crew) > 0 else ""))
	if int(state.get("burnt", 0)) > 0:
		lines.append("Queimado: %d%%, à espera de conserto" % maxi(1, roundi(int(state.burnt) / 10.0)))
	var links: Array = []
	var crafted: Array = state.get("fabric_names", [])
	if not crafted.is_empty(): # #218: partes refeitas com técnica inventada, com o nível dela
		lines.append("Técnica: %s" % ", ".join(crafted))
	var use: Dictionary = state.get("use", {})
	if not use.is_empty(): # #186: o que ele faz para quem é de fora
		lines.append("Uso: %s" % String(use.label))
		if int(use.seats) > 0:
			lines.append("Lugares à mesa: %d (refeição a %d)" % [int(use.seats), int(use.meal_price)])
		if int(use.beds) > 0:
			lines.append("Camas de aluguel: %d, ocupadas: %d (%d por mês)" % [int(use.beds), use.guests.size(), int(use.bed_rent)])
		if int(use.income) > 0:
			lines.append("Rendeu no último ano: %d" % int(use.income))
		if int(use.keeper_id) >= 0:
			links.append(_person("Quem atende", int(use.keeper_id)))
	if int(state.owner_id) >= 0:
		links.append(_person("Dono(a)", int(state.owner_id)))
	if int(state.workplace_id) >= 0:
		links.append(["Local de trabalho", Registry.ref(Registry.WORKPLACE, int(state.workplace_id))])
	for household in state.households:
		links.append(["Casa", Registry.ref(Registry.HOUSEHOLD, int(household))])
	if not state.residents.is_empty():
		lines.append("Moradores: %d" % state.residents.size())
	links.append_array(_people("Morador(a)", state.residents))
	if not state.workers.is_empty():
		lines.append("Trabalhadores: %d" % state.workers.size())
	links.append_array(_people("Trabalhador(a)", state.workers))
	if not state.stock.is_empty():
		lines.append("Estoque: %s" % ", ".join(state.stock.map(func(line): return "%d %s" % [int(line.quantity),
			String(line.name) if String(line.name) != "" else String(registry.resources.get(int(line.resource_id), "recurso %d" % int(line.resource_id)))])))
	if int(state.pantry) > 0:
		lines.append("Despensa da casa: %d unidades" % int(state.pantry))
	if int(state.get("firewood", -1)) >= 0: # #189
		lines.append("Lenha: %s · fogo %s" % [NumText.count(int(state.firewood), "feixe", "feixes") if int(state.firewood) > 0 else "nenhuma",
			"aceso" if bool(state.get("heated", true)) else "apagado"])
		lines.append("Sebo para a candeia: %s" % (NumText.count(int(state.lamp_fuel), "unidade", "unidades") if int(state.lamp_fuel) > 0 else "nenhum"))
	return {"lines": lines, "links": links}


static func crop(store, registry, id: int) -> Dictionary:
	var crop = store.crops.get(id)
	if crop == null:
		return {"text": "Esta lavoura não está no escopo atual.", "links": []}
	var lines: Array[String] = ["%s · %s%s" % [registry.title_of(Registry.ref(Registry.CROP, id)),
		Registry.STAGE_NAMES.get(String(crop.stage), String(crop.stage)),
		(" %d%%" % roundi(float(crop.fraction) * 100.0)) if String(crop.stage) in ["planted", "growing"] else ""]]
	if bool(crop.thirsty):
		lines.append("Com sede (água entregue abaixo do que precisa)")
	lines.append("Semeado %s de %s ha aráveis" % [NumText.decimal(float(crop.sown), 2, false), NumText.decimal(float(crop.arable), 2, false)])
	if String(crop.stage) == "mature":
		lines.append("Grão em pé: %d" % int(crop.standing))
	lines.append("Colheita esperada: %d" % int(crop.expected))
	lines.append("Célula %d,%d" % [crop.cell.x, crop.cell.y])
	var links: Array = []
	if int(crop.owner_id) >= 0:
		links.append(_person("Dono(a)", int(crop.owner_id)))
	if int(crop.farm_id) >= 0:
		links.append(["Fazenda", Registry.ref(Registry.WORKPLACE, int(crop.farm_id))])
	return {"text": "\n".join(lines), "links": links}


static func animal(store, id: int) -> Dictionary:
	var animal = store.animals.get(id)
	if animal == null:
		return {"text": "Este animal saiu do escopo (ou morreu).", "links": []}
	var lines: Array[String] = ["%s · energia %d" % [Registry.species_name(String(animal.species)), int(animal.energy)]]
	var doing := String(ACTIVITY_NAMES.get(String(animal.get("activity", "")), ""))
	if doing != "": # #167: porte e atividade do motor
		lines.append("%s%s" % ["Filhote, " if bool(animal.get("young", false)) else "Adulto, ", doing])
	if bool(animal.disease):
		lines.append("Carrega doença")
	if String(animal.predator_of) != "":
		lines.append("Caça: %s" % Registry.species_name(String(animal.predator_of)))
	lines.append("Célula %d,%d" % [animal.cell.x, animal.cell.y])
	return {"text": "\n".join(lines), "links": []}


static func fauna(store, key: String) -> Dictionary:
	var group = store.fauna_groups.get(key)
	if group == null:
		return {"text": "Este bando não está mais no mapa.", "links": []}
	return {"text": "%d × %s na região %d\nCentro %d,%d" % [int(group.count), Registry.species_name(String(group.species)),
		int(group.region), group.cell.x, group.cell.y], "links": []}


static func leaving(store, registry, id: int, date_of := func(tick: int) -> String: return "tick %d" % tick) -> Dictionary:
	var item = store.leavings.get(id)
	if item == null:
		return {"text": "Este espólio já foi recolhido.", "links": []}
	var lines: Array[String] = ["%d unidades no chão desde %s" % [int(item.units), "tick %d" % int(item.tick)]]
	if SkyWatch.from_the_sky(item): # #904
		lines = ["Caiu do céu · %s" % date_of.call(int(item.tick))]
	var links: Array = []
	if int(item.dead_id) >= 0:
		links.append(_person("De quem era", int(item.dead_id)))
	if int(item.household_id) >= 0:
		links.append(["Casa", Registry.ref(Registry.HOUSEHOLD, int(item.household_id))])
	if int(item.heir_household_id) >= 0:
		links.append(["Casa herdeira", Registry.ref(Registry.HOUSEHOLD, int(item.heir_household_id))])
	if int(item.fetcher_id) >= 0:
		links.append(_person("Foi buscar", int(item.fetcher_id)))
	if int(item.carrier_id) >= 0:
		links.append(_person("Está levando", int(item.carrier_id)))
	if int(item.item_id) >= 0:
		lines.append("Recipiente: peça nº %d (design %d)" % [int(item.item_id), int(item.design_id)])
		links.append(["Objeto", Registry.ref(Registry.ITEM, int(item.item_id))])
	return {"text": "\n".join(lines), "links": links}


## #47: o que a sonda do motor mediu na peça (`measures` de `/designs/{id}`), em palavras; vazio sem medida (motor antigo, ou peça que não funciona).
static func measures_text(measures: Variant) -> String:
	var said: Array[String] = []
	for measure in measures if measures is Array else []:
		var value := float(measure.get("magnitude", 0.0))
		var line: String = {"payload-kg": "leva até %s kg", "volume-l": "cabem %s litros", "watertight-l": "segura %s litros de água",
			"water-speed-mps": "anda a %s m/s na água", "audible-m": "ouve-se a %s m",
			"lift-kg": "ergue %s kg", "air-speed-mps": "voa a %s m/s"}.get(String(measure.get("target", "")), "")
		if line != "" and value > 0.0:
			said.append(line % String.num(value, 1))
	return "" if said.is_empty() else "Mede: %s" % " · ".join(said)


## Peça inventada: dono, quem leva, onde, à venda, qualidade e, do design (`/designs/{id}`), partes, materiais e função.
static func item(store, id: int, design: Variant) -> Dictionary:
	var object = store.objects.get(id)
	var lines: Array[String] = []
	var links: Array = []
	if object != null:
		lines.append("Peça nº %d · design %d · qualidade %d%%" % [id, int(object.design_id), roundi(float(object.quality) * 100.0)])
		lines.append("Forma da peça raiz: %s · material %d" % [String(object.shape), int(object.material)])
		if bool(object.for_sale):
			lines.append("À venda")
		if int(object.holder_id) >= 0:
			links.append(_person("Com", int(object.holder_id)))
		if int(object.household_id) >= 0:
			links.append(["Casa dona", Registry.ref(Registry.HOUSEHOLD, int(object.household_id))])
		if int(object.market_id) >= 0:
			links.append(["Mercado", Registry.ref(Registry.WORKPLACE, int(object.market_id))])
	if design is Dictionary:
		if design.get("name") is String: # #61: o nome que o povo que a inventou lhe deu
			lines.push_front(String(design.name) + (" (uma variação)" if int(design.get("variationOf", 0)) > 0 else ""))
		lines.append("Design: %d partes · %s · %s" % [design.get("parts", []).size(), String(design.get("function", "")),
			"funciona" if bool(design.get("works", false)) else "não funciona (%s)" % String(design.get("failure", ""))])
		var colors: Array = design.get("materials", []).map(func(m): return String(m.get("color", "")))
		if not colors.is_empty():
			lines.append("Materiais: %s" % ", ".join(colors))
		var measured := measures_text(design.get("measures"))
		if measured != "":
			lines.append(measured)
		if int(design.get("inventorId", -1)) >= 0:
			links.append(_person("Inventor(a)", int(design.inventorId)))
	if lines.is_empty():
		lines.append("Esta peça não está no escopo atual.")
	return {"text": "\n".join(lines), "links": links}


const ITEM_LOADS := {"less": "Leva menos do que uma pessoa carrega", "same": "Leva o que uma pessoa carrega", "more": "Leva mais do que uma pessoa carrega",
	"none": "Não serve para levar nada"}
## #178: a peça que voa, com o vento de hoje.
const ITEM_LIFTS := {"less": "Hoje sobe, mas não leva uma pessoa", "same": "Hoje leva uma pessoa pelo ar", "more": "Hoje leva uma pessoa pelo ar", "none": "Hoje não sobe"}
const ITEM_WEAR := {"good": "está em bom estado", "worn": "está gasto", "failing": "está quase quebrando"}


## #179: quanto a peça leva e o quanto está gasta; quem a usa ou possui vê peso, carga máxima e quanto falta para quebrar. Vazio sem leitura.
static func item_reading(reading: Variant) -> String:
	if not (reading is Dictionary):
		return ""
	var flies := bool(reading.get("flies", false))
	var lines: Array[String] = ["%s · %s" % [String((ITEM_LIFTS if flies else ITEM_LOADS).get(String(reading.get("load", "")), "")), String(ITEM_WEAR.get(String(reading.get("wear", "")), ""))]]
	if reading.get("massG") != null:
		lines.append(("Pesa %s · ergue %s com o vento de hoje" if flies else "Pesa %s · carga máxima %s") % [PackView.weight_text(int(reading.massG)), PackView.weight_text(int(reading.get("capacityG", 0)))])
		if flies:
			var short := int(reading.get("personShortG", 0))
			lines.append("Leva você" if short <= 0 else "Falta erguer %s para levar você" % PackView.weight_text(short))
		lines.append("Falta %d%% da vida para quebrar" % roundi(float(reading.get("lifeLeftPm", 0)) / 10.0))
	return "\n".join(lines)


## Evento: título (registro só de crime nunca mostra o texto narrado), data, desfecho e envolvidos como links.
static func event(registry, id: int, date_of: Callable) -> Dictionary:
	var event: Dictionary = registry.events.get(id, {})
	if event.is_empty():
		return {"text": "Evento", "links": []}
	var lines: Array[String] = [registry.event_title(event), date_of.call(int(event.tick))]
	var involved: Dictionary = event.get("involved", {})
	if bool(event.record_only):
		lines.append("Só registro: sem cena nem descrição (autor, vítima, caso e desfecho abaixo).")
	elif involved.has("caseId") or involved.has("victimId"):
		lines.append("Crime: o fato, sem cena.")
	if involved.has("outcome") and not bool(event.record_only):
		lines.append("Desfecho: %s" % String(involved.outcome))
	if involved.has("motive") and not bool(event.record_only): # AD-183/186: o porquê que o motor gravou no evento
		lines.append("Motivo: %s" % Registry.motive_text(String(involved.motive)))
	if involved.has("amount"):
		lines.append("Valor: %d" % int(involved.amount))
	return {"text": "\n".join(lines), "links": registry.event_links(event)}


## História recente de `GET /entities` (cada evento passa pela regra do registro: crime só de registro sem texto).
static func recent_lines(registry, body: Variant, date_of: Callable, limit: int = 6) -> Array[String]:
	var lines: Array[String] = []
	if not body is Dictionary:
		return lines
	var recent: Array = body.get("recentEvents", []) if body.get("recentEvents") is Array else []
	for i in range(recent.size() - 1, maxi(recent.size() - 1 - limit, -1), -1):
		var event := Parse.event(recent[i], 0)
		lines.append("• %s · %s" % [date_of.call(int(event.tick)), registry.event_title(event)])
	return lines


const RELATIONS := {"mother": "Mãe", "father": "Pai", "spouse": "Cônjuge", "child": "Filho(a)", "household": "Casa",
	"dwelling": "Moradia", "workplace": "Local de trabalho", "employer": "Trabalho", "employee": "Trabalhador(a)",
	"worker": "Trabalhador(a)", "owner": "Dono(a)", "owns": "É dono(a) de", "resident": "Morador(a)", "member": "Morador(a)",
	"head": "Chefe", "building": "Prédio", "city": "Cidade", "farm": "Fazenda", "market": "Mercado", "object": "Objeto",
	"design": "Design", "holder": "Com", "dead": "De quem era", "fetcher": "Foi buscar", "carrier": "Está levando",
	"founder": "Fundador(a)", "founder-house": "Casa de quem fundou", "merged-into": "Juntou-se a"}
const MAX_SERVER_LINKS := 12 ## a ficha da cidade lista todos os prédios: os primeiros bastam (o resto é clicável no mapa)


## Links da rota de inspeção (relação, tipo, id, nome) no formato do inspetor; tipos que o cliente não abre ficam fora.
static func server_links(body: Variant) -> Array:
	var out: Array = []
	if not body is Dictionary:
		return out
	for link in body.get("links", []) if body.get("links") is Array else []:
		var kind := String(Registry.LOCAL_KINDS.get(String(link.get("kind", "")), ""))
		if kind == "" or link.get("id") == null:
			continue
		var relation := String(link.get("relation", ""))
		out.append([String(RELATIONS.get(relation, relation.capitalize())), Registry.ref(kind, Registry.id_for(kind, link.id))])
		if out.size() >= MAX_SERVER_LINKS:
			break
	return out


## Fundador da cidade (`/entities/city/{id}` → `state.founderId/founderName`, AD-183): {line, link}; {} na cidade semeada ou
## fundada pelo pool (o motor manda nulo).
static func founder(body: Variant) -> Dictionary:
	var state = body.get("state") if body is Dictionary else null
	if not state is Dictionary or state.get("founderId") == null:
		return {}
	var name := String(state.founderName) if state.get("founderName") != null else "pessoa nº %d" % int(state.founderId)
	return {"line": "Fundada por %s, que liderou a saída" % name, "link": ["Fundador(a)", Registry.ref(Registry.PERSON, int(state.founderId))]}


## Junta links sem repetir a mesma entidade (a primeira relação vence).
static func merge_links(first: Array, second: Array) -> Array:
	var seen := {}
	var out: Array = []
	for link in first + second:
		var k := Registry.key(link[1])
		if not seen.has(k):
			seen[k] = true
			out.append(link)
	return out


## #1225: na ficha da pessoa, uma linha para a casa e uma para o trabalho. O prédio com o mesmo nome da casa ou do local de trabalho já
## listado repetia a linha; ele segue a um clique, na ficha dela ou dele. Prédio com outro nome diz algo novo e fica.
static func without_twin_buildings(links: Array, registry) -> Array:
	var titles := links.filter(func(link): return String(link[1].kind) in [Registry.HOUSEHOLD, Registry.WORKPLACE]).map(func(link): return registry.title_of(link[1]).to_lower())
	return links.filter(func(link): return String(link[1].kind) != Registry.BUILDING or not registry.title_of(link[1]).to_lower() in titles)


## Local de trabalho: o servidor dá nome, dono e trabalhadores (links); sem a rota, quem já teve a ficha aberta.
static func workplace(store, registry, id: int) -> Dictionary:
	var lines: Array[String] = []
	var links: Array = _people("Trabalhador(a)", registry.known_workers(id))
	for state in store.building_states.values():
		if int(state.workplace_id) == id:
			links.push_front(["Prédio", Registry.ref(Registry.BUILDING, int(state.building_id))])
			var built := building_state(store, registry, int(state.building_id))
			lines.append_array(built.lines)
			links = merge_links(built.links, links)
	if lines.is_empty():
		lines.append("Quem trabalha aqui (das fichas já abertas):%s" % ("" if not links.is_empty() else " ninguém conhecido"))
	return {"text": "\n".join(lines), "links": links}


## Casa (família): moradores, prédio e estoque pela rota de inspeção; sem ela, os moradores já conhecidos.
static func household(store, registry, id: int, server_body: Variant) -> Dictionary:
	var links: Array = []
	if registry.household_buildings.has(id):
		links.append(["Prédio da casa", Registry.ref(Registry.BUILDING, int(registry.household_buildings[id]))])
	var lines: Array[String] = []
	var state = server_body.get("state") if server_body is Dictionary else null
	if state is Dictionary:
		var members: Array = state.get("memberIds", [])
		lines.append("%d morador%s%s" % [members.size(), "es" if members.size() != 1 else "", " · sem teto" if bool(state.get("homeless", false)) else ""])
		var stock: Array = state.get("stock", []) if state.get("stock") is Array else []
		if not stock.is_empty():
			lines.append("Estoque: %s" % ", ".join(stock.map(func(line): return "%d %s" % [int(line.get("quantity", 0)),
				String(registry.resources.get(int(line.get("resourceId", -1)), "recurso %d" % int(line.get("resourceId", -1))))])))
		if state.get("dwellingId") != null and int(state.dwellingId) >= 0:
			links.append(["Prédio da casa", Registry.ref(Registry.BUILDING, int(state.dwellingId))])
		if state.get("headId") != null:
			links.append(["Chefe", Registry.ref(Registry.PERSON, int(state.headId))])
		links.append_array(_people("Morador(a)", members))
	else:
		lines.append("Moradores conhecidos (das fichas já abertas):%s" % ("" if not registry.known_household(id).is_empty() else " ninguém conhecido"))
		links.append_array(_people("Morador(a)", registry.known_household(id)))
	return {"text": "\n".join(lines), "links": merge_links(links, [])}


## Rua (camada `Roads`, AD-177): superfície, quantas pessoas usam, principal/largo, e os prédios cuja porta dá nela.
static func street(store, id: String) -> Dictionary:
	var cell := Registry.street_cell(id)
	var road = store.roads.get(cell)
	if road == null:
		return {"text": "Esta rua não está na camada de ruas do motor agora.", "links": []}
	var links: Array = []
	if String(road.city) != "":
		links.append(["Cidade", Registry.ref(Registry.CITY, String(road.city))])
	for building_id in store.buildings:
		var parcel: Dictionary = store.buildings[building_id].get("lot", {})
		if parcel.get("street") == cell:
			links.append(["Porta dá aqui", Registry.ref(Registry.BUILDING, int(building_id))])
	for worker in Style.workers_of(road): # gancho (AD-181): quem trabalha na obra, quando o motor mandar
		links.append(["Trabalha na obra", Registry.ref(Registry.PERSON, int(worker))])
	return {"text": "\n".join(Style.lines_of(road)), "links": links}


## Lote do prédio como o motor o mandou: quintal (tamanho), caminho da porta, rua da frente e parede-meia.
static func lot(store, id: int) -> Dictionary:
	var building: Dictionary = store.buildings.get(id, {})
	var parcel: Dictionary = building.get("lot", {})
	var lines: Array[String] = []
	var links: Array = []
	if parcel.is_empty():
		lines.append("Lote: o motor não mandou lote deste prédio")
	else:
		var croft := int(parcel.croft.size())
		lines.append("Quintal: %d célula%s, cercado" % [croft, "" if croft == 1 else "s"] if croft > 0 else "Sem quintal")
		var street = parcel.street
		var access := Style.access_of(parcel)
		if access != "": # AD-176: como se chega à porta; `none` é alerta
			var look := Style.access_style(access)
			lines.append(("⚠ " if bool(look.get("alert", false)) else "") + "Como se chega: " + String(look.line))
			var cells: Array = parcel.get("access_cells", [])
			if not cells.is_empty(): # AD-185: geometria, vizinho e onde desemboca
				lines.append("Acesso: %d célula%s da soleira até o caminho" % [cells.size(), "" if cells.size() == 1 else "s"])
			var state := String(parcel.get("access_state", ""))
			if Style.ACCESS_STATES.has(state):
				lines.append("O acesso " + String(Style.ACCESS_STATES[state].line))
			if int(parcel.get("access_via", -1)) >= 0:
				links.append(["Passa pelo vizinho", Registry.ref(Registry.BUILDING, int(parcel.access_via))])
		if street == null:
			lines.append("Não dá para nenhuma rua")
		else:
			var road = store.roads.get(street)
			lines.append("Dá para a rua em %d,%d%s%s" % [street.x, street.y,
				(" (%s)" % Style.title_of(road).to_lower()) if road != null else "",
				(" por um caminho de %d célula%s" % [parcel.front_path.size(), "" if parcel.front_path.size() == 1 else "s"])
					if not parcel.front_path.is_empty() else ", porta direto na rua"])
			if road != null:
				links.append(["Rua da frente", Registry.ref(Registry.STREET, "%d,%d" % [street.x, street.y])])
	var shared := party_walls(store, id)
	if not shared.is_empty():
		lines.append("Parede-meia com %d prédio%s" % [shared.size(), "" if shared.size() == 1 else "s"])
		for other in shared:
			links.append(["Parede-meia", Registry.ref(Registry.BUILDING, int(other))])
	return {"lines": lines, "links": links}


## Prédios cuja planta encosta na deste (lado a lado, sem vão): parede-meia, pelo que o motor pôs em cada célula.
static func party_walls(store, id: int) -> Array:
	var building: Dictionary = store.buildings.get(id, {})
	var mine := {}
	for entry in building.get("footprint", []):
		mine[building.cell + entry.cell] = true
	var out: Array = []
	for other_id in store.buildings:
		if int(other_id) == id:
			continue
		var other: Dictionary = store.buildings[other_id]
		for entry in other.footprint:
			var cell: Vector2i = other.cell + entry.cell
			if mine.has(cell + Vector2i(1, 0)) or mine.has(cell + Vector2i(-1, 0)) or mine.has(cell + Vector2i(0, 1)) or mine.has(cell + Vector2i(0, -1)):
				out.append(int(other_id))
				break
	out.sort()
	return out
