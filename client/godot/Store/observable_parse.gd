extends RefCounted
## Leitura da projeção do observável (AD-170, ADR-0047 etapa 2) para o formato local do cliente. Só converte o que o servidor
## manda (snapshot e delta); nenhuma regra de simulação, nenhum valor inventado: campo ausente vira vazio/zero.
const WorldTime := preload("res://Contract/world_time.gd")
const LoosePath := preload("res://Scenes/loose/loose_path.gd")
const Garb := preload("res://Scenes/people/mage_garb.gd")


static func cell_of(value: Variant) -> Vector2i:
	return Vector2i(int(value.x), int(value.y)) if value is Dictionary else Vector2i.ZERO


## Delta sem nulos (AD-171 item 16): chave ausente e `null` explícito valem o mesmo (o padrão).
static func _i(source: Variant, key: String, fallback: int) -> int:
	var value = source.get(key) if source is Dictionary else null
	return fallback if value == null else int(value)


static func _f(source: Variant, key: String, fallback: float) -> float:
	var value = source.get(key) if source is Dictionary else null
	return fallback if value == null else float(value)


static func _b(source: Variant, key: String, fallback: bool) -> bool:
	var value = source.get(key) if source is Dictionary else null
	return fallback if value == null else bool(value)


static func _s(source: Variant, key: String, fallback: String = "") -> String:
	var value = source.get(key) if source is Dictionary else null
	return fallback if value == null else String(value)


static func _int_or(value: Variant, fallback: int = -1) -> int:
	return fallback if value == null else int(value)


## `npc.route` (AD-176): células da rota, de onde está até a chegada; ponto sem x/y é pulado. Menos de 2 = não anda.
static func route(list: Variant) -> Array:
	var out: Array = []
	for value in list if list is Array else []:
		if value is Dictionary and value.get("x") != null and value.get("y") != null:
			out.append(Vector2i(int(value.x), int(value.y)))
	return out if out.size() >= 2 else []


## `npc.postRoute` (#653): o caminho a pé da entrada do lugar de trabalho ao posto. Vêm só os cantos: entre dois, anda-se reto ou na diagonal.
static func post_route(list: Variant) -> Array:
	var corners := route(list)
	var out: Array = corners.slice(0, 1)
	for i in range(1, corners.size()):
		var go: Vector2i = corners[i] - corners[i - 1]
		var one := Vector2i(signi(go.x), signi(go.y))
		for k in maxi(absi(go.x), absi(go.y)):
			out.append(corners[i - 1] + one * (k + 1))
	return out


## `npc.routeOver` (AD-185): índices de `route` que passam por cima (escada, laje, telhado); fora da rota é descartado.
static func route_over(list: Variant, size: int) -> Array:
	var out: Array = []
	for value in list if list is Array else []:
		if value != null and int(value) >= 0 and int(value) < size:
			out.append(int(value))
	return out


static func _ids(list: Variant) -> Array:
	var out: Array = []
	for value in list if list is Array else []:
		out.append(int(value))
	return out


## `npcs[].observable`: quem é, corpo, gravidez já aparente, doença, emoções, carga e recipiente.
static func observable(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	var emotions: Dictionary = {}
	var raw_emotions = raw.get("emotions")
	for key in ["grief", "fear", "anger", "joy", "shame", "loneliness"]:
		emotions[key] = float(raw_emotions.get(key, 0.0)) if raw_emotions is Dictionary else 0.0
	var carried: Array = []
	for load in raw.get("carried", []) if raw.get("carried") is Array else []:
		carried.append({"resource_id": _i(load, "resourceId", -1), "quantity": _i(load, "quantity", 0),
			"name": _s(load, "resourceName", "") if load.get("resourceName") != null else ""})
		if load.get("inHands") == true: # #1273: o que vai nas mãos; sem o campo (motor antigo), tudo vai nas costas
			carried[-1]["in_hands"] = true
	var pregnancy = raw.get("pregnancy")
	var illness = raw.get("illness")
	var held = raw.get("held")
	return {
		"name": _s(raw, "name", ""), "sex": _s(raw, "sex", ""), "age": _i(raw, "ageYears", 0),
		"stage": _s(raw, "lifeStage", ""), "profession_id": _int_or(raw.get("professionId")),
		"profession_name": _s(raw, "professionName", "") if raw.get("professionName") != null else "",
		"height_cm": _i(raw, "heightCm", 0), "growth": _f(raw, "growthFraction", 1.0),
		"pregnancy": _f(pregnancy, "fraction", 0.0) if pregnancy is Dictionary else 0.0,
		"babies": _i(pregnancy, "babies", 0) if pregnancy is Dictionary else 0,
		"ill": illness is Dictionary, "symptomatic": illness is Dictionary and _b(illness, "symptomatic", false),
		"bedridden": illness is Dictionary and _b(illness, "bedridden", false),
		"disease_id": _i(illness, "diseaseId", -1) if illness is Dictionary else -1,
		"emotions": emotions,
		"dominant": _s(raw, "dominantEmotion", "") if raw.get("dominantEmotion") != null else "",
		"mourning": _b(raw, "mourning", false), "carried": carried,
		"combat": _s(raw, "combat", "") if raw.get("combat") != null else "", # #234: reação de briga em curso (omitida sem briga)
		"combat_with": int(raw.combatWith) if raw.get("combatWith") != null else -1, # #1460: a quem a pessoa abalada olha
		"held": {"item_id": _i(held, "itemId", 0), "design_id": _i(held, "designId", 0),
			"pose": _s(held, "pose", "") if held.get("pose") != null else ""} if held is Dictionary else {},
		"outfit": raw.get("outfit") if raw.get("outfit") is Dictionary else null, # #316: a roupa vestida {kind, name, color?, dirt, condition, outer?} (#361: `outer` = o agasalho por cima, mesma forma; o dicionário vai inteiro; omitida sem o catálogo de roupa)
		"blur": raw.get("blur") == true, # #1163: corre rápido demais para o olho comum
		"run": raw.run if raw.get("run") is String else "", # #1361: a aparência da corrida dele (`Presentation.runs`)
		"held_by": int(raw.heldBy) if raw.get("heldBy") != null else -1, # #1361: quem o leva nos braços
		"persona": raw.persona if raw.get("persona") is Dictionary else {}, # #1369: mascarado: {name, side?}
		"missing": raw.missing if raw.get("missing") is String else "", # #1369: o membro que ele já não tem (arm, arms, leg, legs)
		"thrown": LoosePath.parse(raw.get("thrown")), # #1192: o trajeto de quem um impacto move ({} de pé)
		"notice": raw.notice if raw.get("notice") is Dictionary else {}, # #1361: a reação a quem passou correndo ({} fora dela)
		"body": raw.get("body") if raw.get("body") is Dictionary else null, # #322/#320: o corpo como o motor o tem {state, label, pose, with} (vomitando na rua, caído, acudindo; omitido fora disso)
	}


## #692: `NpcVisual.power` {manifested, formId, charge 0..1, energy, energyMax, casts[], air?} (#687, ADR-0073). Bloco ausente = {}.
static func power(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	var casts: Array = []
	for cast in raw.get("casts", []) if raw.get("casts") is Array else []:
		if cast is Dictionary and cast.get("effectId") is String:
			casts.append({"effect": cast.effectId, "start": _i(cast, "startMs", 0), "duration": _f(cast, "durationMs", 0.0),
				"release": _f(cast, "releaseMs", 0.0), "hit": _f(cast, "hitMs", 0.0), "hit_at": _spot(cast.get("hitAt")), # quando sai, quando e onde bate (célula com fração e altura em metros)
				"target": _int_or(cast.get("targetNpcId")), "cell": cell_of(cast.get("targetCell")), "has_cell": cast.get("targetCell") is Dictionary})
	var air: Variant = raw.get("air")
	return {"manifested": _b(raw, "manifested", false), "form": _s(raw, "formId"), "charge": clampf(_f(raw, "charge", 0.0), 0.0, 1.0),
		"energy": _f(raw, "energy", 0.0), "energy_max": _f(raw, "energyMax", 0.0), "casts": casts, "air": _air(air) if air is Dictionary else {},
		"weak": raw.weak if raw.get("weak") is Dictionary else {}, "garb": Garb.read(raw.get("garb")), "veiled": raw.get("veiled") == true} # #1369: {type, strength 0..100}


## O corpo fora do chão: `kind` flight (altura do motor), leap ou tether (arco de `start` a `end`, em ms de mundo, com o ápice em metros, a
## altura da saída e o ponto em que o fio prende). `route` + `route_heights`: a viagem voando de um NPC, célula a célula.
static func _air(raw: Dictionary) -> Dictionary:
	return {"kind": _s(raw, "kind"), "height": maxf(_f(raw, "height", 0.0), 0.0), "start": _f(raw, "startMs", 0.0), "end": _f(raw, "endMs", 0.0),
		"apex": maxf(_f(raw, "apex", 0.0), 0.0), "anchor": _int_or(raw.get("anchorBuildingId")),
		"from_height": maxf(_f(raw, "fromHeight", 0.0), 0.0), "to_height": maxf(_f(raw, "toHeight", 0.0), 0.0), "hold": _spot(raw.get("anchor"), "height"),
		"power": _s(raw, "powerId"), "to": cell_of(raw.get("toCell")) if raw.get("toCell") is Dictionary else null,
		"route": (raw.get("route") if raw.get("route") is Array else []).map(cell_of), "route_heights": _floats(raw.get("routeHeights"))}


## Um ponto do motor: x e y do mapa em células com fração, a altura em metros -> Vector3(x, altura, y).
static func _spot(raw: Variant, high: String = "h") -> Variant:
	return Vector3(_f(raw, "x", 0.0), _f(raw, high, 0.0), _f(raw, "y", 0.0)) if raw is Dictionary else null


## `actionTarget` {kind, id} (só trabalho, sono e conversa com o cônjuge vêm do motor); vazio se não há.
static func target(raw: Variant) -> Dictionary:
	if raw is Dictionary and raw.get("kind") != null and raw.get("id") != null:
		return {"kind": String(raw.kind), "id": String(raw.id)}
	return {}


## `cities[].density` (escopo Mundo): quem está dentro da cidade, quantos fora de prédio, quantos no pool, ações mais comuns e temperatura.
static func density(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	var actions: Array = []
	for entry in raw.get("actions", []) if raw.get("actions") is Array else []:
		actions.append({"action": _int_or(entry.get("action")), "count": _i(entry, "count", 0)})
	# `outdoors` (aditivo, #242): dos de dentro da cidade, quantos estão fora de prédio; -1 = o motor não disse
	return {"inside": _i(raw, "inside", 0), "pooled": _i(raw, "pooled", 0), "actions": actions,
		"temperature": _f(raw, "temperatureC", 0.0), "outdoors": _i(raw, "outdoors", -1)}


static func building_state(raw: Dictionary) -> Dictionary:
	var stock: Array = []
	for line in raw.get("stock", []) if raw.get("stock") is Array else []:
		stock.append({"resource_id": _i(line, "resourceId", -1), "quantity": _i(line, "quantity", 0),
			"name": _s(line, "resourceName", "") if line.get("resourceName") != null else ""})
	return {
		"building_id": int(raw.buildingId), "type": _i(raw, "buildingTypeId", -1),
		"type_name": _s(raw, "typeName", "") if raw.get("typeName") != null else "",
		"function": _s(raw, "function", "structure"), "workplace_id": _int_or(raw.get("workplaceId")),
		"location_type_id": _int_or(raw.get("locationTypeId")),
		"location_type_name": _s(raw, "locationTypeName", "") if raw.get("locationTypeName") != null else "",
		"owner_id": _int_or(raw.get("ownerId")), "households": _ids(raw.get("householdIds")),
		"residents": _ids(raw.get("residentIds")), "workers": _ids(raw.get("workerIds")), "stock": stock,
		"pantry": _i(raw, "pantryUnits", 0), "closed": _b(raw, "closed", false),
		# #189: o fogo da casa ardeu hoje (fumaça na chaminé); mundo sem a regra não manda o campo e a chaminé fuma como sempre
		"heated": raw.get("heated") == null or bool(raw.heated),
		"firewood": _int_or(raw.get("firewoodUnits")), "lamp_fuel": _int_or(raw.get("lampUnits")),
		"lit": _b(raw, "lit", false), # AD-189: gente acordada dentro depois do pôr do sol (o motor diz)
		"burnt": _i(raw, "burntPm", 0) if raw.get("burntPm") != null else 0, # #210: milésimos que o fogo levou e ninguém consertou
		"neighborhood": String(raw.get("neighborhood", "")), # #1367: o bairro; vazio na cidade sem eles
		"use": building_use(raw.use) if raw.get("use") is Dictionary else {}, # #186: o que o prédio faz para quem é de fora
		"fabric": building_fabric(raw.fabric) if raw.get("fabric") is Array else {}, # #218: com que técnica cada parte foi feita
		"fabric_names": building_fabric_names(raw.fabric) if raw.get("fabric") is Array else [],
		"look": preload("res://Scenes/home_build/home_looks.gd").parse(raw.get("look")), # #1365: o telhado e as janelas que o morador mudou
	}


## #210: foco de incêndio: o que queima (building, crop, woods), o retângulo no mapa, a força e o já queimado (milésimos) e quem apaga.
## #1369: marca de um poder no chão, e não um foco.
static func is_mark(raw: Dictionary) -> bool:
	return raw.get("kind") in ["ice", "scorch"]


static func fire(raw: Dictionary) -> Dictionary:
	return {
		"id": int(raw.id), "kind": _s(raw, "kind", "building"),
		"rect": Rect2i(cell_of(raw.get("location")), Vector2i(maxi(1, _i(raw, "width", 1)), maxi(1, _i(raw, "height", 1)))),
		"heat": clampi(_i(raw, "heatPm", 0), 0, 1000), "burnt": clampi(_i(raw, "burntPm", 0), 0, 1000),
		"cause": _s(raw, "cause", ""), "crew": _i(raw, "crew", 0), "building_id": _int_or(raw.get("buildingId")),
		"seat": {"level": int(raw.seat.floor), "cell": cell_of(raw.seat.cell)} if raw.get("seat") is Dictionary else {}, # #869: onde começou
	}


## #218: as partes feitas com técnica inventada (`buildingStates[].fabric`): o que se desenha -> nível.
static func building_fabric(raw: Array) -> Dictionary:
	var out := {}
	for part in raw:
		if part is Dictionary and _s(part, "look", "") != "":
			out[_s(part, "look", "")] = maxi(int(out.get(_s(part, "look", ""), 0)), _i(part, "level", 0))
	return out


## As mesmas partes para a ficha: "parede 2, telhado 1" (o nome vem do mundo).
static func building_fabric_names(raw: Array) -> Array:
	return raw.filter(func(part): return part is Dictionary).map(func(part): return "%s %d" % [_s(part, "part", ""), _i(part, "level", 0)])


## #186: o uso emergente do prédio (`buildingStates[].use`): descrição, nome dado pelo povo, lugares, camas, ofícios e o que rendeu no ano.
static func building_use(raw: Dictionary) -> Dictionary:
	return {"label": _s(raw, "label", ""), "name": _s(raw, "name", "") if raw.get("name") != null else "",
		"trades": _i(raw, "trades", 0), "keeper_id": _int_or(raw.get("keeperId")), "seats": _i(raw, "seats", 0),
		"beds": _i(raw, "beds", 0), "guests": _ids(raw.get("guestHouseholdIds")), "meal_price": _i(raw, "mealPrice", 0),
		"bed_rent": _i(raw, "bedRent", 0), "income": _i(raw, "mealIncome", 0) + _i(raw, "goodsIncome", 0) + _i(raw, "bedIncome", 0)}


## Lavoura: estágio visual (unsown, planted, growing, mature, harvested, fallow), fração, cultura, área e colheita esperada.
static func crop(raw: Dictionary) -> Dictionary:
	return {
		"id": int(raw.id), "cell": cell_of(raw.get("plot")), "resource_id": _i(raw, "resourceId", -1),
		"resource_name": _s(raw, "resourceName", "") if raw.get("resourceName") != null else "",
		"status": _s(raw, "status", ""), "stage": _s(raw, "stage", "growing"),
		"fraction": clampf(_f(raw, "fraction", 0.0), 0.0, 1.0), "thirsty": _b(raw, "thirsty", false),
		"sown": _f(raw, "sownHectares", 0.0), "arable": _f(raw, "arableHectares", 0.0),
		"standing": _i(raw, "standing", 0), "farm_id": _int_or(raw.get("farmId")), "owner_id": _int_or(raw.get("ownerId")),
		"expected": _i(raw, "expectedHarvest", 0),
	}


static func animal(raw: Dictionary) -> Dictionary:
	return {"id": int(raw.id), "species": _s(raw, "species", ""), "cell": cell_of(raw.get("position")),
		"energy": _i(raw, "energy", 0), "disease": _b(raw, "carriesDisease", false),
		"predator_of": _s(raw, "predatorOf", "") if raw.get("predatorOf") != null else "",
		"size": clampf(_f(raw, "size", 1.0), 0.0, 2.0) if raw.get("size") != null else 1.0, # #167: décimos do adulto; sem a regra, adulto
		"young": _b(raw, "young", false), "activity": _s(raw, "activity", "") if raw.get("activity") != null else ""}


static func fauna_key(raw: Dictionary) -> String:
	return "%s:%d" % [_s(raw, "species", ""), _i(raw, "regionId", -1)]


static func fauna_group(raw: Dictionary) -> Dictionary:
	return {"key": fauna_key(raw), "species": _s(raw, "species", ""), "region": _i(raw, "regionId", -1),
		"count": _i(raw, "count", 0), "cell": cell_of(raw.get("center"))}


static func leaving(raw: Dictionary) -> Dictionary:
	return {"id": int(raw.id), "cell": cell_of(raw.get("location")), "dead_id": _int_or(raw.get("deadId")),
		"household_id": _int_or(raw.get("householdId")), "heir_household_id": _int_or(raw.get("heirHouseholdId")),
		"tick": WorldTime.hours_of(raw, "atMs"), "units": _i(raw, "units", 0), "item_id": _int_or(raw.get("itemId")),
		"design_id": _int_or(raw.get("designId")), "fetcher_id": _int_or(raw.get("fetcherId")),
		"carrier_id": _int_or(raw.get("carrierId")), "fell_ms": float(raw.fellMs) if raw.get("fellMs") != null else -1.0}


## Peça inventada: casa dona, quem leva, onde está, à venda; forma e material da peça raiz (o resto em /designs/{id}).
static func object(raw: Dictionary) -> Dictionary:
	var location = raw.get("location")
	return {"id": int(raw.id), "design_id": _i(raw, "designId", 0), "household_id": _int_or(raw.get("householdId")),
		"holder_id": _int_or(raw.get("holderId")), "cell": cell_of(location), "has_cell": location is Dictionary,
		"for_sale": _b(raw, "forSale", false), "market_id": _int_or(raw.get("marketId")),
		"shape": _s(raw, "rootShape", "box") if raw.get("rootShape") != null else "box",
		"material": _int_or(raw.get("rootMaterial"), 0), "quality": _f(raw, "qualityFraction", 0.0)}


static func climate(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	return {"month": _i(raw, "month", 0), "season": _i(raw, "seasonIndex", 0),
		"season_key": _s(raw, "seasonKey", ""), "temperature": _f(raw, "temperatureC", 0.0),
		"region": _i(raw, "regionId", -1), "crop_factor": _i(raw, "cropYearFactorMilli", 1000),
		"drought": _b(raw, "drought", false), "weather": weather(raw.get("weather"))}


## `climate.weather` (AD-180): o tempo do dia que o motor gerou para a região; {} = tempo desligado ou servidor antigo (o
## cliente então não desenha chuva, neve nem chão molhado: nada inventado).
static func weather(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	var cloud := {"cloud": _f(raw, "cloudPm", 0.0) / 1000.0} if raw.has("cloudPm") else {} # #1250: ausente = servidor antigo
	return {"precipitation": _s(raw, "precipitation", "none"), "intensity": _s(raw, "intensity", "none"),
		"mm": _f(raw, "precipitationMm", 0.0), "storm": _b(raw, "storm", false), "hail": _b(raw, "hail", false),
		"frost": _b(raw, "frost", false), "drought": _b(raw, "drought", false), "heat_wave": _b(raw, "heatWave", false),
		"cold_wave": _b(raw, "coldWave", false), "wind": _f(raw, "windMs", 0.0), "now_c": _f(raw, "temperatureNowC", 0.0),
		"feels_c": _f(raw, "feelsLikeC", 0.0), "min_c": _f(raw, "minC", 0.0), "max_c": _f(raw, "maxC", 0.0),
		"daylight": _f(raw, "daylightHours", 0.0), "sunrise": _f(raw, "sunriseHour", -1.0), "sunset": _f(raw, "sunsetHour", -1.0),
		"ground": _s(raw, "ground", "dry"), "snow_cm": _f(raw, "snowCm", 0.0), "wet_pm": _i(raw, "groundWetPm", 0),
		"lost_days": _i(raw, "outdoorLostDays", 0),
		# AD-189: de onde o vento vem (graus do norte = −y do mapa; -1 = o motor não disse), a folhagem e a curva do dia por hora
		"wind_from": _f(raw, "windFromDeg", -1.0) if raw.get("windFromDeg") != null else -1.0,
		"foliage": foliage(raw.get("foliage")), "hourly": _floats(raw.get("hourlyC")),
		"hourly_feels": _floats(raw.get("hourlyFeelsLikeC"))}.merged(cloud)


## AD-189: folhagem da região {fraction 0..1, phase bare|budding|full|falling, turning 0..1}; {} = o motor não mandou.
static func foliage(raw: Variant) -> Dictionary:
	if not raw is Dictionary:
		return {}
	return {"fraction": _f(raw, "fraction", 0.0), "phase": _s(raw, "phase", "bare"), "turning": _f(raw, "turning", 0.0)}


static func _floats(raw: Variant) -> Array:
	var out: Array = []
	for value in raw if raw is Array else []:
		out.append(float(value))
	return out


## AD-189: a hora do tick na curva do dia que o motor mandou (o clima não é reenviado só porque a hora mudou). Devolve true se
## a temperatura ou a sensação de agora mudaram.
static func at_hour(weather: Dictionary, tick: int) -> bool:
	var hourly: Array = weather.get("hourly", [])
	var feels: Array = weather.get("hourly_feels", [])
	if hourly.is_empty() or feels.size() != hourly.size() or tick < 0:
		return false
	var index := tick % hourly.size()
	var now := float(hourly[index])
	var feel := float(feels[index])
	if is_equal_approx(now, float(weather.get("now_c", INF))) and is_equal_approx(feel, float(weather.get("feels_c", INF))):
		return false
	weather.now_c = now
	weather.feels_c = feel
	return true


## Camada `Climate` do mundo: [{region, cell (centro), temperature, drought, weather}] (o tempo de cada região).
static func climate_regions(list: Variant) -> Array:
	var out: Array = []
	for raw in list if list is Array else []:
		if raw is Dictionary:
			out.append({"region": _i(raw, "regionId", -1), "cell": cell_of(raw.get("center")),
				"temperature": _f(raw, "temperatureC", 0.0), "drought": _b(raw, "drought", false), "weather": weather(raw.get("weather"))})
	return out


## Evento do delta: id do servidor, rótulo, tipo, hora, lugar e envolvidos (crime: autor, vítima, caso, desfecho; `record_only`
## = só registro, o rótulo narrado nunca é mostrado).
static func event(raw: Dictionary, fallback_id: int) -> Dictionary:
	var location = raw.get("location")
	var involved: Dictionary = {}
	var raw_involved = raw.get("involved")
	if raw_involved is Dictionary:
		for key in ["subjectId", "otherId", "authorId", "victimId", "householdId", "buildingId", "workplaceId", "caseId",
				"leavingId", "designId", "amount", "workId"]:
			if raw_involved.get(key) != null:
				involved[key] = int(raw_involved[key])
		if raw_involved.get("cityId") != null:
			involved.cityId = String(raw_involved.cityId)
		if raw_involved.get("outcome") != null:
			involved.outcome = String(raw_involved.outcome)
		if raw_involved.get("motive") != null and String(raw_involved.motive) != "":
			involved.motive = String(raw_involved.motive)
		if raw_involved.get("relatedIds") is Array:
			involved.relatedIds = _ids(raw_involved.relatedIds)
	return {"id": int(raw.eventId) if raw.get("eventId") != null else fallback_id, "label": _s(raw, "label", ""),
		"kind": _i(raw, "kind", 0), "tick": WorldTime.hours_of(raw, "atMs"), "cell": cell_of(location),
		"has_cell": location is Dictionary, "involved": involved,
		"record_only": raw_involved is Dictionary and _b(raw_involved, "recordOnly", false), "told": told(raw.get("told"))}


## #1465: a frase da API ({text, topic, weight, group, many, small, count, people, source}); vazio = servidor antigo.
static func told(raw: Variant) -> Dictionary:
	if not raw is Dictionary or _s(raw, "text", "") == "":
		return {}
	return {"text": String(raw.text), "topic": _s(raw, "topic", ""), "weight": _i(raw, "weight", 0), "group": _s(raw, "group", ""),
		"many": _s(raw, "many", ""), "small": _b(raw, "small", false), "count": maxi(_i(raw, "count", 1), 1), "source": _s(raw, "source", ""),
		"people": _ids(raw.people) if raw.get("people") is Array else []}


## AD-172: `rest` e `food` com tempo restante não são reenviados quando só andaram no relógio; o cliente faz a mesma conta
## do servidor (`ProcessAdvance`) para todo processo conhecido que não veio no delta. Devolve true se algum mudou.
static func advance_processes(processes: Dictionary, dt: int, skip: Dictionary = {}) -> bool:
	var changed := false
	for id in processes:
		var process: Dictionary = processes[id]
		if skip.has(id) or not String(process.kind) in ["rest", "food"] or process.remaining == null:
			continue
		var remaining := float(process.remaining)
		var progress := float(process.progress)
		if remaining <= 0.0 or progress >= 1.0:
			continue
		var duration := roundf(remaining / (1.0 - progress))
		remaining = maxf(0.0, remaining - dt)
		process.remaining = remaining
		process.progress = clampf(1.0 - remaining / duration, 0.0, 1.0) if duration > 0.0 else 1.0
		changed = true
	return changed


## ProcessVisual do servidor: `kind` (rest, food, cook, water, crop, construction, extraordinary-construct, process),
## `targetId` (o NPC que age; a lavoura; o tipo de prédio da obra), progresso 0..1 e célula quando o servidor sabe onde.
static func process(visual: Dictionary) -> Dictionary:
	var location = visual.get("location")
	return {"id": int(visual.id), "kind": _s(visual, "kind", "process"), "target": _i(visual, "targetId", -1),
		"progress": clampf(_f(visual, "progress", 0.0), 0.0, 1.0), "descriptor": _s(visual, "descriptorKey"),
		"quality": visual.get("quality"), "remaining": visual.get("remainingHours"),
		"cell": Vector2i(int(location.x), int(location.y)) if location is Dictionary else Vector2i.ZERO, "has_cell": location is Dictionary}


static func apply_bag(bag: Dictionary, upserts: Array, removed: Array, parse: Callable) -> bool:
	for raw in upserts:
		bag[int(raw.id)] = parse.call(raw)
	var touched := not upserts.is_empty()
	for id in removed:
		touched = bag.erase(int(id.value) if id is Dictionary and id.has("value") else int(id)) or touched
	return touched
