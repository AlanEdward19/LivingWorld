extends RefCounted
## #1092: a parte cara de aplicar uma atualização grande (interpretar pessoas, prédios e ruas), feita fora do quadro. Não toca na store:
## deixa o resultado ao lado de cada registro, em `READY`, e o `apply_delta` o usa em vez de interpretar. Sem ele, dá no mesmo.

const Parse := preload("res://Store/observable_parse.gd")
const Ground := preload("res://Store/city_ground.gd")
const Store := preload("res://Store/world_store.gd")
const READY := Ground.READY


static func prepare(payload: Variant) -> void:
	if not payload is Dictionary or payload.has("entered"): # a de interior é pequena
		return
	for visual in _records(payload, "npcUpserts"):
		if visual.get("observable") is Dictionary:
			visual[READY] = Parse.observable(visual.observable)
	for upsert in _records(payload, "buildingUpserts"):
		upsert[READY] = Store.read_building(Store.id_of(upsert.id), upsert)
	for entry in _records(payload, "roadUpserts"):
		entry[READY] = Ground.road(entry)


static func _records(payload: Dictionary, key: String) -> Array:
	return payload[key].filter(func(raw: Variant) -> bool: return raw is Dictionary) if payload.get(key) is Array else []
