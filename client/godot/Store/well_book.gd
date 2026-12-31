extends RefCounted
## Poços e chafarizes do escopo Cidade (#194): `livingState.wells` no retrato e `wellUpserts`/`wellRemoved` no delta. Só guarda o que o
## motor diz (dono, acesso, água, estado); quem pode beber e quando seca é regra do motor.
const WorldTime := preload("res://Contract/world_time.gd")

const ACCESS_TEXT := {"livre": "quem quiser tira água de graça", "pago": "os vizinhos pagam pela água", "privado": "só a casa tira água"}
const POOR := 0.5 ## daqui para baixo a ficha avisa que está gasto (décimos do motor)


static func parse(raw: Dictionary) -> Dictionary:
	var at = raw.get("location")
	return {"id": int(raw.get("id", -1)), "kind": String(raw.get("kind", "poco")), "city": String(raw.get("cityId", "")),
		"cell": Vector2i(int(at.x), int(at.y)) if at is Dictionary else Vector2i.ZERO,
		"access": String(raw.get("access", "livre")), "dry": bool(raw.get("dry", false)),
		"building_id": int(raw.buildingId) if raw.get("buildingId") != null else -1,
		"household_id": int(raw.householdId) if raw.get("householdId") != null else -1,
		"fill": clampf(float(raw.get("fill", 0.0)), 0.0, 1.0), "condition": clampf(float(raw.get("condition", 1.0)), 0.0, 1.0),
		"depth": int(raw.get("depthM", 0)), "price": int(raw.get("price", 0)), "built": WorldTime.hours_of(raw, "builtAtMs")}


static func load_snapshot(store, state: Dictionary) -> void:
	store.wells.clear()
	for raw in state.get("wells", []) if state.get("wells") is Array else []:
		if raw is Dictionary:
			var well := parse(raw)
			store.wells[well.id] = well


static func apply_delta(store, delta: Dictionary) -> void:
	var touched := false
	for raw in delta.get("wellUpserts", []) if delta.get("wellUpserts") is Array else []:
		if raw is Dictionary:
			var well := parse(raw)
			store.wells[well.id] = well
			touched = true
	for removed in delta.get("wellRemoved", []) if delta.get("wellRemoved") is Array else []:
		touched = store.wells.erase(int(removed)) or touched
	if touched:
		store.wells_changed.emit()


static func name_of(well: Dictionary) -> String:
	if String(well.kind) == "chafariz":
		return "Chafariz da cidade"
	return "Poço de uma casa" if int(well.building_id) >= 0 else "Poço da cidade"


## A linha curta da dica: a água agora e quem pode tirar.
static func summary(well: Dictionary) -> String:
	var water := "seco" if bool(well.dry) else "%d%% cheio" % roundi(float(well.fill) * 100.0)
	var use := String(ACCESS_TEXT.get(String(well.access), String(well.access)))
	return "%s · %s" % [water, use]


## Obra de água em andamento (a obra não tem prédio: o desenho dela é o do poço).
static func is_water_work(work: Dictionary) -> bool:
	return String(work.get("kind", "")) in ["poco", "chafariz"]
