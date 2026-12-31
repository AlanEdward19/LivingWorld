extends "res://tests/test_base.gd"
## #869: o fogo da casa aberta visto por dentro (cômodo certo, fumaça do forro para baixo, luz), o clarão nas janelas e o som do incêndio. Tudo do que o
## motor diz (`seat`, `heat`, `burnt` e a planta); sem fogo não há nó nem voz.

const Fire210 := preload("res://tests/test_fire_210.gd")
const O := preload("res://tests/observable_fixtures.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const HouseFire := preload("res://Scenes/render/house_fire.gd")
const FireRenderer := preload("res://Scenes/render/fire_renderer.gd")
const FireSound := preload("res://Scenes/fire_sound.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")

const ORIGIN := Vector2i(5, 5)


## Dois cômodos de 3 x 3 lado a lado, com uma porta no meio da parede que os divide.
static func two_rooms(floors := 1) -> Dictionary:
	var layout: Array = []
	var rooms: Array = []
	for level in floors:
		var cells: Array = []
		var walls: Array = []
		for y in 3:
			for x in 6:
				cells.append({"cell": {"x": x, "y": y}, "material": 4 if x == 5 and y == 2 and floors > 1 else 3})
			walls.append({"a": {"x": -1, "y": y}, "b": {"x": 0, "y": y}, "material": 1})
			walls.append({"a": {"x": 5, "y": y}, "b": {"x": 6, "y": y}, "material": 1})
		for x in 6:
			walls.append({"a": {"x": x, "y": -1}, "b": {"x": x, "y": 0}, "material": 1})
			walls.append({"a": {"x": x, "y": 2}, "b": {"x": x, "y": 3}, "material": 1})
		layout.append({"level": level, "cells": cells, "walls": walls, "doors": []})
		var left: Array = []
		var right: Array = []
		for y in 3:
			for x in 6:
				(left if x < 3 else right).append({"x": x, "y": y})
		rooms.append({"rooms": [{"kind": "kitchen", "cells": left}, {"kind": "bedroom", "cells": right}],
			"walls": [{"a": {"x": 2, "y": 0}, "b": {"x": 3, "y": 0}, "material": 1}, {"a": {"x": 2, "y": 2}, "b": {"x": 3, "y": 2}, "material": 1}],
			"doors": [{"a": {"x": 2, "y": 1}, "b": {"x": 3, "y": 1}, "material": 2}]})
	return {"building": 4, "floors": floors, "layout": layout, "rooms": rooms, "occupants": []}


static func burning(heat: int, burnt: int, seat := Vector2i(0, 0), level := 0) -> Dictionary:
	return {"id": 9, "building_id": 4, "heat": heat, "burnt": burnt, "seat": {"level": level, "cell": seat}, "kind": "building", "rect": Rect2i(ORIGIN, Vector2i(6, 3))}


func _house(floors := 1) -> Array:
	var view := InteriorView.new()
	view.catalog = AssetCatalog.load_default()
	tree.root.add_child(view)
	view.show_interior(two_rooms(floors), ORIGIN, ActionLabels.new(), -1)
	view.set_floor(0)
	var fire := HouseFire.new(view)
	view.add_child(fire)
	return [view, fire]


func test_the_fire_starts_in_the_room_the_engine_says_and_reaches_the_next_one_by_the_door() -> void:
	var made := _house()
	var fire: HouseFire = made[1]
	fire.show_fire(burning(120, 20))
	check(not fire.burning.is_empty() and fire.burning.all(func(cell): return cell.x < 3), "só o cômodo em que começou: %s" % [fire.burning])
	eq(fire._steps[Vector3i(3, 0, 0)], fire._steps[Vector3i(3, 1, 0)] + 1, "do outro lado da parede só se chega pela porta")
	fire.show_fire(burning(1000, 500))
	check(fire.burning.any(func(cell): return cell.x >= 3), "forte, já passou para o outro")
	made[0].free()


func test_the_smoke_fills_from_the_ceiling_down_and_the_room_on_fire_first() -> void:
	var made := _house()
	var fire: HouseFire = made[1]
	fire.show_fire(burning(250, 50))
	var weak: Array = _fills(fire)
	fire.show_fire(burning(900, 300))
	var strong: Array = _fills(fire)
	check(weak.size() >= 1 and weak[0] < strong[0], "enche com o fogo: %s -> %s" % [weak, strong])
	check(strong.size() == 2 and strong[0] > strong[1], "mais no cômodo que arde: %s" % [strong])
	check(HouseFire.fill_of(0.6, 0.1, 2, 1) > HouseFire.fill_of(0.6, 0.1, 2, -1), "a fumaça sobe e quase não desce")
	made[0].free()


func _fills(fire: HouseFire) -> Array:
	return fire.drawn.smoke.map(func(box): return box[1].r)


## Aceite: nada atravessa parede. A chama inteira (largura e balanço) e a caixa da fumaça ficam dentro do cômodo.
func test_no_flame_and_no_smoke_crosses_a_wall_or_a_body() -> void:
	var made := _house()
	var fire: HouseFire = made[1]
	fire.show_fire(burning(1000, 600))
	var walls: Array = []
	var plan: Dictionary = made[0]._plans[0]
	for panel in WallPanels.panels(made[0].walls_by_level[0], plan):
		walls.append(Rect2(Vector2(ORIGIN) + panel.rect.position, panel.rect.size))
	check(fire.flames.multimesh.instance_count > 10, "fogo cheio")
	for i in fire.drawn.flames.size():
		var at: Transform3D = fire.drawn.flames[i][0]
		var half := at.basis.x.length() * 0.75 # meia largura e o balanço da ponta
		var body := Rect2(at.origin.x - half, at.origin.z - half, half * 2.0, half * 2.0)
		check(not walls.any(func(wall): return wall.intersects(body)), "chama %d em %s dentro de uma parede" % [i, body])
	check(not fire.drawn.smoke.is_empty(), "há fumaça")
	for piece in fire.drawn.smoke:
		var box: Transform3D = piece[0]
		check(absf(box.origin.x - (ORIGIN.x + 3.0)) >= box.basis.x.length() * 0.5 - 0.001, "a fumaça de um cômodo não entra no outro pela parede")
	fire._bodies = [fire.burning[0]]
	fire._rebuild()
	var cell: Vector2i = ORIGIN + fire.burning[0]
	for tongue in fire.drawn.flames:
		var foot: Vector3 = tongue[0].origin
		check(Vector2i(floori(foot.x), floori(foot.z)) != cell, "nenhuma chama nasce em cima de quem está ali")
	made[0].free()


func test_the_floor_in_view_shows_its_own_fire_and_the_caps_hold() -> void:
	var made := _house(2)
	var fire: HouseFire = made[1]
	fire.show_fire(burning(300, 0, Vector2i(0, 0), 1))
	eq(fire.flames.multimesh.instance_count, 0, "arde em cima: embaixo não há chama")
	made[0].set_floor(1)
	fire.show_fire(burning(300, 0, Vector2i(0, 0), 1))
	check(fire.flames.multimesh.instance_count > 0 and fire.light.visible, "no andar de cima, sim")
	fire.show_fire(burning(1000, 1000, Vector2i(0, 0), 1))
	check(fire.flames.multimesh.instance_count <= HouseFire.MAX_FLAMES and fire.smoke.multimesh.instance_count <= HouseFire.MAX_SMOKE, "tetos")
	eq(fire.get_child_count(), 4, "chamas, fumaça, chão queimado e uma luz, com qualquer força")
	made[0].free()


# ---------------------------------------------------------------- a casa em foco e a rua

func test_the_open_house_shows_its_fire_inside_and_the_street_keeps_the_others() -> void:
	var app = await Fire210.city_app(tree, [Fire210.fire(1, 700)])
	var fires: FireRenderer = app.world_view.fires
	var stage = app.stage
	check(stage.house_fire == null, "de fora, nenhum nó de dentro")
	check(fires.flames.multimesh.instance_count > 0, "de fora arde na casa")
	stage.enter(two_rooms(), Vector2i(2, 2), app.labels, app.rig.camera, -1, 0, Fire210.HOUSE)
	check(stage.house_fire != null and stage.house_fire.flames.multimesh.instance_count > 0, "aberta: o fogo por dentro")
	eq(fires.flames.multimesh.instance_count, 0, "e o desenho de fora dela sai (nada em dobro)")
	app.stream.delta_applied.emit(O.delta({"fireUpserts": [Fire210.fire(2, 800, {"buildingId": 99, "location": {"x": 30, "y": 2}})]}))
	check(fires.flames.multimesh.instance_count > 0, "a do vizinho segue ardendo na rua")
	app.stream.delta_applied.emit(O.delta({"fireRemoved": [1]}))
	stage._cover_building()
	check(stage.house_fire == null, "apagou: o nó some")
	stage.leave()
	check(fires.covered < 0, "ao sair, a casa volta a arder por fora")


## Aceite: o fogo do vizinho não vaza pela parede da casa aberta: nenhum foco de dentro nasce do foco de outra casa.
func test_a_neighbour_on_fire_puts_nothing_inside_the_open_house() -> void:
	var app = await Fire210.city_app(tree, [Fire210.fire(2, 1000, {"buildingId": 99, "location": {"x": 30, "y": 2}})])
	app.stage.enter(two_rooms(), Vector2i(2, 2), app.labels, app.rig.camera, -1, 0, Fire210.HOUSE)
	check(app.stage.house_fire == null, "casa sem fogo, nenhum nó de fogo dentro")
	app.stage.leave()


## #1338: a vizinha em chamas que esmaece na frente da casa aberta leva junto as chamas, a fumaça, os vidros acesos e a fuligem; e tudo volta com ela.
func test_the_fire_of_a_house_fades_with_the_house_and_comes_back_with_it() -> void:
	var app = await Fire210.city_app(tree, [Fire210.fire(1, 900), Fire210.fire(2, 800, {"buildingId": null, "kind": "crop", "location": {"x": 20, "y": 20}})])
	var fires: FireRenderer = app.world_view.fires
	var buildings = app.world_view.buildings
	var box: AABB = buildings.nodes[Fire210.HOUSE].get_meta("box")
	buildings.nodes[Fire210.HOUSE].set_meta("panes", [[Vector3(box.get_center().x, box.position.y + 1.2, box.end.z), Vector3.BACK, 1.0, 0]])
	fires.rebuild()
	var of_house := func(key: String) -> Array:
		return range(fires.opacity.get(key, []).size()).filter(func(i): return int(fires.drawn[key][i][2]) == Fire210.HOUSE).map(func(i): return fires.opacity[key][i])
	for key: String in FireRenderer.LOTS:
		check(not of_house.call(key).is_empty(), "há %s na casa" % key)
		check(of_house.call(key).all(func(seen): return seen == 1.0), "%s: casa opaca, fogo opaco" % key)
	var nodes: int = fires.get_child_count()
	buildings.set_faded({Fire210.HOUSE: true})
	for key: String in FireRenderer.LOTS:
		check(of_house.call(key).all(func(seen): return seen <= 1.0 - buildings.FADE + 0.001), "%s esmaece com a parede: %s" % [key, of_house.call(key)])
	for key in ["flames", "smoke", "soot"]:
		for i in fires.opacity[key].size():
			if int(fires.drawn[key][i][2]) < 0:
				eq(fires.opacity[key][i], 1.0, "o fogo da lavoura não muda")
	app.stream.delta_applied.emit(O.delta({"fireUpserts": [Fire210.fire(1, 1000)]}))
	check(of_house.call("flames").all(func(seen): return seen < 0.5), "o fogo que cresce já nasce esmaecido")
	eq(fires.get_child_count(), nodes, "nenhum nó novo")
	var front := Vector3(box.get_center().x, box.position.y + 1.0, box.end.z)
	buildings.set_cover_segment(front + Vector3(0, 0, 6), front - Vector3(0, 0, 0.5))
	var cut: Array = of_house.call("flames") + of_house.call("soot")
	check(cut.any(func(seen): return seen == 0.0) and cut.any(func(seen): return seen == 1.0), "recortada peça a peça: some só o fogo da parede que sumiu")
	buildings.clear_cover_segment()
	buildings.set_faded({})
	for key: String in FireRenderer.LOTS:
		check(of_house.call(key).all(func(seen): return seen == 1.0), "%s volta com a casa" % key)


func test_windows_glow_on_the_floor_that_burns_and_go_dark_with_the_fire() -> void:
	var renderer := FireRenderer.new()
	tree.root.add_child(renderer)
	var node := Node3D.new()
	node.set_meta("panes", [[Vector3(1, 1.2, 3), Vector3.BACK, 1.0, 0], [Vector3(3, 1.2, 3), Vector3.BACK, 1.0, 0], [Vector3(1, 4.2, 3), Vector3.BACK, 1.0, 1]])
	renderer.building_nodes = func(_id: int): return node
	var glows: Array = renderer._glows([burning(1000, 0)])
	check(glows.size() >= 4, "vidro e chão em frente das janelas do térreo")
	check(glows.all(func(glow): return glow[0].origin.z >= 3.0), "do lado de fora da parede")
	var top: Array = glows.filter(func(glow): return glow[0].origin.y > 2.0)
	check(not top.is_empty(), "com fogo cheio, também no andar de cima")
	var half: Array = renderer._glows([burning(550, 0)])
	var above: float = half.filter(func(glow): return glow[0].origin.y > 2.0).map(func(glow): return glow[1].a).reduce(func(a, b): return maxf(a, b), 0.0)
	var below: float = half.filter(func(glow): return glow[0].origin.y <= 2.0).map(func(glow): return glow[1].a).reduce(func(a, b): return maxf(a, b), 0.0)
	check(above < below, "no andar que não arde, menos: %f < %f" % [above, below])
	eq(renderer._glows([burning(0, 0)]), [], "fogo morto, janela escura")
	var many: Array = range(200).map(func(i): return burning(1000, i))
	check(renderer._glows(many).size() <= FireRenderer.MAX_PANES, "teto")
	node.free()
	renderer.free()


# ---------------------------------------------------------------- som

func _heard(here: Dictionary, fires: Array) -> FireSound:
	var sound := FireSound.new()
	sound.store = _Store.new()
	for fire in fires:
		sound.store.fires[int(fire.id)] = fire
	sound.ear = func() -> Dictionary: return here
	tree.root.add_child(sound)
	sound.rebuild()
	return sound


class _Store:
	var fires: Dictionary = {}


static func _run(sound: FireSound, seconds: float) -> void:
	for i in int(seconds / 0.1):
		sound._process(0.1001)


func test_without_fire_there_is_no_voice_and_no_script_and_with_many_the_ceiling_holds() -> void:
	var here := {"at": Vector2(8, 6), "close": 1.0, "inside": -1}
	var sound := _heard(here, [])
	check(not sound.is_processing() and sound.get_child_count() == 0, "sem fogo: nada")
	for i in 40:
		var fire := burning(900, 0)
		fire.id = i + 1
		sound.store.fires[i + 1] = fire
	sound.rebuild()
	_run(sound, 2.0)
	eq(sound.get_child_count(), FireSound.MAX_FIRES * FireSound.LOOPS.size(), "teto de vozes")
	sound.store.fires.clear()
	sound.rebuild()
	_run(sound, 2.0)
	check(sound.voices.is_empty() and not sound.is_processing(), "apagou tudo: cala e para")
	sound.free()


func test_the_sound_changes_with_distance_wall_and_force() -> void:
	var near := FireSound.level_of(0.8, 2.0, 0, 1.0)
	var far := FireSound.level_of(0.8, 40.0, 0, 1.0)
	var walled := FireSound.level_of(0.8, 2.0, 1, 1.0)
	check(far.roar < near.roar and far.crackle < near.crackle, "longe, mais baixo")
	check(far.crackle / near.crackle < far.roar / near.roar, "de longe sobra o ronco")
	check(walled.crackle / near.crackle < walled.roar / near.roar, "a parede abafa mais o estalo")
	check(FireSound.level_of(0.1, 2.0, 0, 1.0).roar < near.roar * 0.2, "fogo pequeno não ronca")
	eq(FireSound.level_of(1.0, 1.0, 0, 0.0).roar, 0.0, "do alto não se ouve")
	eq(FireSound.walls_between(burning(900, 0), 4), 0, "dentro da casa que arde, nenhuma parede")
	eq(FireSound.walls_between(burning(900, 0), 7), 1, "em outra casa, uma")
	eq(FireSound.walls_between(burning(100, 0), 7), 2, "e o fogo ainda fechado, duas")


func test_the_mute_key_silences_the_fire() -> void:
	var sound := _heard({"at": Vector2(8, 6), "close": 1.0, "inside": -1}, [burning(900, 0)])
	_run(sound, 1.0)
	eq(sound.voices.size(), 1, "ouve-se")
	sound.muted = func() -> bool: return true
	_run(sound, 1.0)
	check(sound.voices.is_empty(), "mudo: nenhuma voz")
	sound.free()


# ---------------------------------------------------------------- no colo

func test_who_is_carried_out_rides_in_the_arms_of_the_carrier_and_not_inside_the_body() -> void:
	var NpcActor = load("res://Scenes/npc_actor.gd")
	var adult = NpcActor.new()
	var child = NpcActor.new()
	for actor in [adult, child]:
		tree.root.add_child(actor)
	adult.setup(1, Vector2i(3, 3), 0, ActionLabels.new())
	child.setup(2, Vector2i(3, 3), 0, ActionLabels.new())
	child.scale = Vector3.ONE * 0.5
	adult.position = Vector3(3, 0, 3)
	adult.rotation.y = 0.7
	child.move_to(Vector2i(9, 9), 5.0)
	child.set_use_motion("carried")
	child.carrier = adult
	child.advance_motion(0.1)
	var flat := Vector2(child.position.x - adult.position.x, child.position.z - adult.position.z)
	check(flat.length() > 0.2 and flat.length() < 0.5, "à frente do peito, não dentro dele: %f" % flat.length())
	check(child.position.y > 0.2, "acima do chão")
	check(not child.is_moving(), "não anda no ar")
	child.on_back = true # a segunda criança do mesmo adulto: às costas dele, do outro lado do corpo
	child.advance_motion(0.1)
	var behind := Vector2(child.position.x - adult.position.x, child.position.z - adult.position.z)
	check((behind + flat).length() < 0.01, "às costas, no lado oposto do colo: %s e %s" % [flat, behind])
	child.on_back = false
	adult.position = Vector3(5, 0, 1)
	child.advance_motion(0.1)
	check(Vector2(child.position.x - 5.0, child.position.z - 1.0).length() < 0.5, "vai com quem o leva")
	child.carrier = null
	child.advance_motion(0.1)
	check(child.position.y < 0.2, "no chão outra vez, no passo do motor")
	adult.free()
	child.free()
