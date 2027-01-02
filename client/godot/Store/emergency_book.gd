extends RefCounted
## #1369: as emergências de agora: `livingState.emergencies` no retrato e `emergencyUpserts`/`emergencyRemoved` no delta. Quem desenha (`emergency_layer.gd`) olha a lista quando ela muda.


## EmergencyVisual do servidor no formato do cliente; o lugar em unidades do mundo desenhado (o centro da célula).
static func parse(raw: Dictionary) -> Dictionary:
	return {"id": int(raw.get("id", -1)), "kind": String(raw.get("kind", "")), "npc": int(raw.npcId) if raw.get("npcId") != null else -1,
		"at": Vector2(float(raw.get("x", 0)) + 0.5, float(raw.get("y", 0)) + 0.5), "from": Vector2(float(raw.get("fromX", 0)) + 0.5, float(raw.get("fromY", 0)) + 0.5),
		"height": float(raw.get("heightM", 0.0)), "start": float(raw.get("startMs", 0.0)), "end": float(raw.get("endMs", 0.0)),
		"building": int(raw.buildingId) if raw.get("buildingId") != null else -1, "held_by": int(raw.heldBy) if raw.get("heldBy") != null else -1,
		"craft": String(raw.get("craft", "")) if raw.get("craft") != null else ""}


static func load_snapshot(store, state: Dictionary) -> void:
	store.emergencies.clear()
	for raw in state.get("emergencies", []) if state.get("emergencies") is Array else []:
		if raw is Dictionary:
			store.emergencies[int(raw.get("id", -1))] = parse(raw)


static func apply_delta(store, delta: Dictionary) -> void:
	for raw in delta.get("emergencyUpserts", []) if delta.get("emergencyUpserts") is Array else []:
		if raw is Dictionary:
			store.emergencies[int(raw.get("id", -1))] = parse(raw)
	for removed in delta.get("emergencyRemoved", []) if delta.get("emergencyRemoved") is Array else []:
		store.emergencies.erase(int(removed))
