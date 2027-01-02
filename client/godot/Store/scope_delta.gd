extends RefCounted
## Partes do delta de escopo que não são NPC nem prédio (tiradas de `world_store.gd`, que estava no limite de tamanho):
## o observável (estado de prédio, lavoura, fauna, espólio, objetos, clima) e as ruas (AD-181: `roadUpserts`/`roadRemoved`).
## Só aplica na store e emite os sinais dela; a regra de leitura é a do delta enxuto (ausente/nulo = nulo, upsert inteiro).
const WorldTime := preload("res://Contract/world_time.gd")

const Parse := preload("res://Store/observable_parse.gd")
const Roads := preload("res://Store/road_book.gd")
const READY := preload("res://Store/city_ground.gd").READY


## Upserts/removidos do observável: prédio (estado), lavoura, animais, bandos, espólio, objetos e clima (nulo = não mudou).
static func apply_observable(store, delta: Dictionary) -> void:
	var states: Array = []
	for raw in _list(delta, "buildingStateUpserts"):
		var parsed: Dictionary = raw[READY] if raw.has(READY) else Parse.building_state(raw)
		if store.building_states.get(parsed.building_id) == parsed: # #1616: a primeira atualização depois da troca repete a cidade inteira
			continue
		store.building_states[parsed.building_id] = parsed
		states.append(parsed.building_id)
	for removed in _list(delta, "buildingStateRemoved"):
		if store.building_states.erase(int(_id(removed))):
			states.append(int(_id(removed)))
	if not states.is_empty():
		store.burst.tell(store, &"building_states_changed", states)
	if Parse.apply_bag(store.crops, _list(delta, "cropUpserts"), _list(delta, "cropRemoved"), Parse.crop):
		store.lapse.tell(store, &"crops_changed")
	var burning := _list(delta, "fireUpserts")
	var gone := _list(delta, "fireRemoved")
	if not burning.is_empty() or not gone.is_empty(): # #1369: o gelo e a queimadura vêm na mesma lista, e não são fogo
		if Parse.apply_bag(store.marks, burning.filter(Parse.is_mark), gone, Parse.fire):
			store.burst.tell(store, &"marks_changed")
	if Parse.apply_bag(store.fires, burning.filter(func(raw): return not Parse.is_mark(raw)), gone, Parse.fire): # #210
		store.burst.tell(store, &"fires_changed")
	var fauna_touched := Parse.apply_bag(store.animals, _list(delta, "animalUpserts"), _list(delta, "animalRemoved"), Parse.animal)
	for raw in _list(delta, "faunaGroupUpserts"):
		var group := Parse.fauna_group(raw)
		store.fauna_groups[group.key] = group
		fauna_touched = true
	for removed in _list(delta, "faunaGroupRemoved"):
		fauna_touched = store.fauna_groups.erase(String(removed)) or fauna_touched
	if fauna_touched:
		store.burst.tell(store, &"fauna_changed")
	var items_touched := Parse.apply_bag(store.leavings, _list(delta, "leavingUpserts"), _list(delta, "leavingRemoved"), Parse.leaving)
	items_touched = Parse.apply_bag(store.objects, _list(delta, "objectUpserts"), _list(delta, "objectRemoved"), Parse.object) or items_touched
	if items_touched:
		store.burst.tell(store, &"items_changed")
	if delta.get("climate") is Dictionary:
		var said := Parse.climate(delta.climate)
		Parse.at_hour(said.get("weather", {}), WorldTime.hours_of(delta, "atMs", -1))
		store.lapse.climate(store, said)
		store.lapse.tell(store, &"climate_changed")
	elif store.lapse.on:
		store.lapse.flush(store)
	elif store.climate.get("weather") is Dictionary and Parse.at_hour(store.climate.weather, WorldTime.hours_of(delta, "atMs", -1)):
		store.burst.tell(store, &"climate_changed") # AD-189: a hora nova da curva do dia (o servidor não reenvia o clima por isso)


## #1188: o corpo de quem morreu {at (células), way (o rumo da queda), died_ms, building (-1 = na rua), look, obs}.
static func lying(store, raw: Dictionary) -> Dictionary:
	return {"id": int(raw.id), "at": Vector2(float(raw.x), float(raw.y)), "way": Vector2(float(raw.get("wayX", 0.0)), float(raw.get("wayY", 0.0))),
		"died_ms": float(raw.get("diedAtMs", 0.0)), "building": int(raw.buildingId) if raw.get("buildingId") != null else -1,
		"stage": String(raw.stage) if raw.get("stage") != null else "", "bearer": int(raw.bearer) if raw.get("bearer") != null else -1,
		"marker": String(raw.marker) if raw.get("marker") != null else "", # #1461
		"look": store.look_of(raw.appearance) if raw.get("appearance") is Dictionary else {}, "obs": Parse.observable(raw.get("observable"))}


static func apply_lying(store, delta: Dictionary) -> void:
	var upserts := _list(delta, "lyingUpserts")
	var removed := _list(delta, "lyingRemoved")
	if upserts.is_empty() and removed.is_empty():
		return
	for raw in upserts:
		store.lying[int(raw.id)] = lying(store, raw)
	for id in removed:
		store.lying.erase(int(_id(id)))
	store.burst.tell(store, &"lying_changed")


## Ruas por delta: troca/apaga as células e guarda onde a última obra acabou (lugar do evento `StreetWorkDone`).
static func apply_roads(store, delta: Dictionary) -> void:
	var result := Roads.apply_delta(store.roads, _list(delta, "roadUpserts"), _list(delta, "roadRemoved"))
	if not result.finished.is_empty():
		store.finished_works = result.finished
	if result.changed:
		store.burst.tell(store, &"roads_changed")


static func _list(source: Variant, key: String) -> Array:
	return source.get(key) if source is Dictionary and source.get(key) is Array else []


static func _id(value: Variant) -> Variant:
	return value.value if value is Dictionary and value.has("value") else value
