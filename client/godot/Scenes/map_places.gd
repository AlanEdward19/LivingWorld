extends RefCounted
## #1447: o que o corpo conhece da cidade: a casa, o trabalho, a vizinhança dos dois, por onde já andou e os lugares que já viu de perto. Quem tem celular tem o
## mapa da cidade inteira. Fica guardado neste computador, por mundo, cidade e pessoa.
## Só lê o que o motor diz de cada prédio; a lista de lugares se atualiza pelos prédios que mudaram, nunca percorrendo a cidade por quadro.

const Grid := preload("res://Scenes/grid.gd")
const Tiles := preload("res://Scenes/map_tiles.gd")
const NumText := preload("res://Scenes/num_text.gd")
const AROUND_M := 250.0 ## a vizinhança da casa e do trabalho
const SEEN_M := 25.0 ## a esta distância se lê o que é um lugar
const SAVE_EVERY_S := 10.0
const KINDS := {"home": "Casa", "work": "Trabalho", "meal": "Comer e beber", "bed": "Dormir", "trade": "Ofícios e vendas"}

var app
var tiles: Tiles
var file := "" ## onde se guarda
var home := -1
var work := -1
var shops := {} ## prédio -> espécie: todos, conhecidos ou não
var _shops_in := {} ## quadrado -> {prédio: true}
var seen := {}
var walked := {}
var _who := ""
var _dirty := false
var _had := [] ## o celular e o que faltava saber na última vez
var _unsaved_s := 0.0


func setup(p_app, p_tiles: Tiles, p_file: String) -> void:
	app = p_app
	tiles = p_tiles
	file = p_file
	app.store.reloaded.connect(_on_reloaded)
	app.store.building_states_changed.connect(func(ids: Array): ids.map(_study))
	app.store.building_removed.connect(func(id: int): _forget(id))


## A planta de uma casa que chega («Interior») não muda nada aqui; a cidade que chega de novo é relida, sem perder o que se aprendeu.
func _on_reloaded(kind: String) -> void:
	if kind != "Interior":
		save()
		_who = ""


## De que mundo e de que cidade é o mapa agora. Cada linha do tempo é um mundo com o próprio número; servidor antigo não o diz, e vale o nome.
func where() -> String:
	var world := String(app.player_hud.world_id)
	return "%s:%s" % [world if world != "" else String(app.player_hud.world_key), String(app.store.city.get("id", ""))]


func _forget(id: int) -> void:
	if shops.erase(id):
		for block in _shops_in:
			_shops_in[block].erase(id)
	home = -1 if home == id else home
	work = -1 if work == id else work


## O que é este prédio para o corpo.
func _study(id: int) -> void:
	_forget(id)
	var state: Dictionary = app.store.building_states.get(id, {})
	if state.is_empty() or not app.store.buildings.has(id):
		return
	var me := int(app.player_hud.npc_id)
	if me in state.get("residents", []):
		home = id
	if me in state.get("workers", []):
		work = id
	var kind := kind_of(id)
	if kind != "":
		shops[id] = kind
		_shops_in.get_or_add(Tiles.block_at(middle(id)), {})[id] = true


## Lugar aonde se vai buscar alguma coisa, pelo que há nele: mesa posta, cama de aluguel ou ofício aberto. Obra e casa de família não, nem a em que se trabalha
## portas adentro ("" = não é lugar de ir).
func kind_of(id: int) -> String:
	var state: Dictionary = app.store.building_states.get(id, {})
	if state.is_empty() or not app.store.buildings.has(id) or not (app.store.buildings[id].get("work", {}) as Dictionary).is_empty():
		return ""
	var use: Dictionary = state.get("use", {})
	if int(use.get("seats", 0)) > 0:
		return "meal"
	if int(use.get("beds", 0)) > 0:
		return "bed"
	if state.get("workplace_id") == null and use.is_empty():
		return ""
	var said := String(use.get("name", "")) + String(state.get("location_type_name", "")) + String(state.get("type_name", ""))
	return "trade" if said != "" or (state.get("residents", []) as Array).is_empty() else ""


func middle(id: int) -> Vector2:
	return Tiles.middle(app.store.buildings[id])


## Duas vezes por segundo, com o corpo em `body` (em células): de quem é o mapa agora e o que ele acaba de ver. Verdadeiro = conhece mais chão do que antes.
func learn(body: Vector2, passed: float) -> bool:
	var now := [has_city_map(), _lacks()]
	var more := now != _had
	_had = now
	var who := "%s:%d" % [where(), int(app.player_hud.npc_id)]
	if who != _who:
		save()
		_start(who)
		more = true
	var mine: int = app.player_hud.home_building
	if mine >= 0 and app.store.buildings.has(mine):
		home = mine
	for block in Tiles.blocks_in(Rect2(body, Vector2.ZERO).grow(Tiles.BLOCK * 0.5)):
		if not walked.has(block):
			walked[block] = true
			_dirty = true
			more = true
	for id in shops_around(body, SEEN_M / Grid.cell_meters):
		if not seen.has(id) and meters(body, middle(id)) <= SEEN_M:
			seen[id] = true
			_dirty = true
	_unsaved_s += passed
	if _dirty and _unsaved_s >= SAVE_EVERY_S:
		save()
	return more


func _start(who: String) -> void:
	_who = who
	home = -1
	work = -1
	shops.clear()
	_shops_in.clear()
	for id in app.store.building_states:
		_study(int(id))
	seen = {}
	walked = {}
	var kept := ConfigFile.new()
	if kept.load(file) == OK:
		for id in kept.get_value("seen", who, []):
			seen[int(id)] = true
		for block in kept.get_value("walked", who, []):
			walked[block] = true


func save() -> void:
	_unsaved_s = 0.0
	if not _dirty or _who == "":
		return
	_dirty = false
	var kept := ConfigFile.new()
	kept.load(file)
	kept.set_value("seen", _who, seen.keys())
	kept.set_value("walked", _who, walked.keys())
	kept.save(file)


static func meters(from: Vector2, to: Vector2) -> float:
	return from.distance_to(to) * Grid.cell_meters


## O que o motor diz que falta a quem possui o corpo. Enquanto ele não respondeu sobre este corpo, falta tudo.
func _lacks() -> Dictionary:
	var said: Dictionary = app.player_hud.body_lore
	return said.borrowed if int(said.get("npc", -1)) == int(app.player_hud.npc_id) else {"homeUnknown": true, "craftUnknown": true}


## A casa e o trabalho que quem joga sabe que são do corpo (-1 = não sabe, ou não há).
func known_home() -> int:
	return -1 if bool(_lacks().get("homeUnknown", false)) else home


func known_work() -> int:
	return -1 if bool(_lacks().get("craftUnknown", false)) else work


## Com celular na mão, o mapa é o da cidade inteira.
func has_city_map() -> bool:
	return app.phone_button != null and app.phone_button.phone.exists


## A vizinhança é a memória do corpo: só o personagem próprio a tem; quem possui outro aprende andando.
func _near_mine(at: Vector2, reach_m: float) -> bool:
	if not _lacks().is_empty():
		return false
	for id in [home, work]:
		if app.store.buildings.has(id) and meters(at, middle(id)) <= reach_m:
			return true
	return false


func knows_block(block: Vector2i) -> bool:
	return walked.has(block) or has_city_map() or _near_mine(Tiles.middle_of(block), AROUND_M)


func knows_place(id: int) -> bool:
	return seen.has(id) or has_city_map() or _near_mine(middle(id), AROUND_M)


## Os lugares nos quadrados até `reach` células de `at`.
func shops_around(at: Vector2, reach: float) -> Array:
	var out: Array = []
	for block in Tiles.blocks_in(Rect2(at, Vector2.ZERO).grow(reach)):
		out.append_array(_shops_in.get(block, {}).keys())
	return out


## As marcas: [{kind, name, at (células), meters, closed, id}]: a casa e o trabalho, e os lugares conhecidos de `ids`, do mais perto ao mais longe.
func marks(body: Vector2, ids: Array) -> Array:
	var out: Array = []
	var mine := known_home()
	var job := known_work()
	if app.store.buildings.has(mine):
		out.append(_mark("home", "Casa", mine, body))
	if app.store.buildings.has(job) and job != mine:
		out.append(_mark("work", "Trabalho: %s" % app.registry.building_name(job), job, body))
	var found: Array = []
	for id in ids:
		if id != mine and id != job and shops.has(id) and knows_place(id):
			found.append(_mark(shops[id], app.registry.building_name(id), id, body))
	found.sort_custom(func(a, b): return a.meters < b.meters)
	return out + found


func _mark(kind: String, text: String, id: int, body: Vector2) -> Dictionary:
	var at := middle(id)
	return {"kind": kind, "name": text, "at": at, "meters": meters(body, at), "closed": bool(app.store.building_states.get(id, {}).get("closed", false)), "id": id}


static func distance_text(far: float) -> String:
	if far >= 1000.0:
		return NumText.measure(far / 1000.0, "km")
	return "aqui" if far < 8.0 else "%d m" % (roundi(far / 5.0) * 5)


const WAYS := ["ao norte", "a nordeste", "a leste", "a sudeste", "ao sul", "a sudoeste", "a oeste", "a noroeste"]


static func way_text(from: Vector2, to: Vector2) -> String:
	return WAYS[posmod(roundi((to - from).angle_to(Vector2.UP) / (-PI / 4.0)), 8)]
