extends RefCounted
## #788: as feiras de rua abertas agora na cidade em foco: `livingState.fairs` no retrato e `fairUpserts`/`fairRemoved` no delta. Só guarda o que o
## motor diz (barracas, horário, estoque); a feira fechada sai da lista.


## FairVisual do servidor no formato do cliente; ausente/nulo = vazio.
static func parse(raw: Dictionary) -> Dictionary:
	var stalls: Array = []
	for entry in raw.get("stalls", []) if raw.get("stalls") is Array else []:
		if entry is Dictionary and entry.get("cell") is Dictionary:
			stalls.append({"cell": Vector2i(int(entry.cell.x), int(entry.cell.y)), "side": int(entry.get("side", 0))})
	var stocked := false
	for good in raw.get("goods", []) if raw.get("goods") is Array else []:
		stocked = stocked or good is Dictionary and int(good.get("quantity", 0)) > 0
	return {"id": int(raw.get("id", -1)), "name": String(raw.name) if raw.get("name") != null else "", "stalls": stalls, "stocked": stocked}


static func load_snapshot(store, state: Dictionary) -> void:
	store.fairs.clear()
	for raw in state.get("fairs", []) if state.get("fairs") is Array else []:
		if raw is Dictionary:
			store.fairs[int(raw.get("id", -1))] = parse(raw)


## Delta: a feira que abriu ou mudou; a que fechou sai. Avisa só se o que se desenha mudou (a venda que não esvazia a barraca não redesenha nada).
static func apply_delta(store, delta: Dictionary) -> void:
	var changed := false
	for raw in delta.get("fairUpserts", []) if delta.get("fairUpserts") is Array else []:
		if raw is Dictionary:
			var fair := parse(raw)
			changed = changed or store.fairs.get(fair.id) != fair
			store.fairs[fair.id] = fair
	for removed in delta.get("fairRemoved", []) if delta.get("fairRemoved") is Array else []:
		changed = store.fairs.erase(int(removed)) or changed
	if changed:
		store.burst.tell(store, &"fairs_changed")
