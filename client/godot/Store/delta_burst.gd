extends RefCounted
## #838: os avisos da store durante uma fatia de deltas (a recuperação de uma lacuna aplica vários no mesmo quadro). Os dados entram na
## hora, em ordem; os sinais saem juntos no fim da fatia, uma vez por pessoa, prédio e camada: redesenhar a cada delta refazia o mesmo
## desenho dezenas de vezes no quadro. Fora de uma fatia (o jogo em dia) o sinal sai na hora, como sempre.

## A ordem dos avisos no fim da fatia: a de um delta em `WorldStore.apply_delta`.
const ORDER: Array[StringName] = [&"buildings_changed", &"processes_changed", &"building_states_changed", &"crops_changed", &"fires_changed", &"marks_changed",
	&"fauna_changed", &"items_changed", &"climate_changed", &"roads_changed", &"works_changed", &"indicators_changed",
	&"cities_changed", &"interior_changed", &"cars_changed", &"fairs_changed"]

var holding := false
var _npcs: Dictionary = {} ## id -> [célula do primeiro aviso, célula, ação, o observável mudou]
var _told: Dictionary = {} ## sinal -> {id: true} (vazio no sinal sem ids)


func hold(store, on: bool) -> void:
	holding = on
	if not on:
		flush(store)


## Uma mudança de pessoa. `store.npcs[id]` já é a nova.
func npc(store, id: int, from_cell: Vector2i, cell: Vector2i, action: int, observed: bool) -> void:
	if holding:
		var seen = _npcs.get(id)
		_npcs[id] = [from_cell, cell, action, observed] if seen == null else [seen[0], cell, action, observed or seen[3]]
		return
	store.npc_changed.emit(id, from_cell, cell, action)
	if observed:
		store.npc_observed.emit(id)


func forget_npc(id: int) -> void:
	_npcs.erase(id)


func tell(store, what: StringName, ids: Variant = null) -> void:
	if not holding:
		if ids == null:
			store.emit_signal(what)
		else:
			store.emit_signal(what, ids)
		return
	var told: Dictionary = _told.get_or_add(what, {})
	if ids != null:
		for id in ids:
			told[id] = true


## Antes de o delta entrar na store: a perna de rota que ele vai trocar é avisada já. O boneco anda pela rota; só com o fim dela iria em
## linha reta, por dentro das paredes.
func before(store, delta: Dictionary) -> void:
	if not holding or _npcs.is_empty():
		return
	for visual in delta.get("npcUpserts", []):
		var id: int = store.id_of(visual.id)
		if _npcs.has(id) and not store.npcs[id].route.is_empty() and store.Parse.route(visual.get("route")) != store.npcs[id].route:
			_say_npc(store, id)


func flush(store) -> void:
	for id in _npcs.keys():
		_say_npc(store, id)
	if _told.is_empty():
		return
	for what in ORDER:
		if not _told.has(what):
			continue
		var ids: Array = _told[what].keys()
		_told.erase(what)
		if ids.is_empty():
			store.emit_signal(what)
		else:
			store.emit_signal(what, ids)


func _say_npc(store, id: int) -> void:
	var late: Array = _npcs[id]
	_npcs.erase(id)
	store.npc_changed.emit(id, late[0], late[1], late[2])
	if late[3]:
		store.npc_observed.emit(id)
