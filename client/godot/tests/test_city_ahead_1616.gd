extends "res://tests/test_base.gd"
## #1616: a cidade carrega à frente de quem anda: a vizinha que o motor já manda é desenhada perto do corpo, a troca de retrato não apaga nada,
## o que falta entra do perto e da frente para trás, e a parede barra antes de a casa estar de pé.

const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const BodyScope := preload("res://Scenes/body_scope.gd")
const Bridges := preload("res://Scenes/render/bridges.gd")
const Reach := preload("res://Scenes/render/view_reach.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const WorldStore := preload("res://Store/world_store.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Options := preload("res://Scenes/menu/options_screen.gd")
const Fx := preload("res://tests/fixtures.gd")

const A := Rect2i(0, 0, 100, 40)
const B := Rect2i(120, 0, 100, 40)


func after() -> void:
	FrameCost.unbounded_slices = true
	Reach.use(Reach.NORMAL)


static func _cities() -> Dictionary:
	return {"a": {"bounds": A}, "b": {"bounds": B}}


static func _raw(id: int, city: String, x: int, y := 10) -> Dictionary:
	return {"id": {"value": id}, "cityId": {"value": city}, "buildingTypeId": -1, "location": {"x": x, "y": y}, "orientation": 0, "floors": 1,
		"groundFootprint": [{"cell": {"x": 0, "y": 0}, "material": 3}, {"cell": {"x": 1, "y": 0}, "material": 3}], "groundWalls": [{"a": {"x": 0, "y": -1}, "b": {"x": 0, "y": 0}, "material": 1}]}


## O retrato da cidade `of`, com os prédios dela e, no estado vivo, os das duas.
static func _city(of: String, mine: Array, other: Array) -> Dictionary:
	var box := A if of == "a" else B
	return Fx.snapshot(0, {"id": {"value": of}, "name": of, "location": {"x": box.position.x, "y": 10}, "indicators": {}, "bounds": {"x": box.position.x, "y": box.position.y, "width": box.size.x, "height": box.size.y},
		"buildings": mine, "residents": [], "livingState": {"npcs": [], "bodyReach": 32, "buildings": mine + other}}, "City")


static func _load(store: RefCounted, of: String) -> void:
	var a := [_raw(1, "a", 20), _raw(2, "a", 95)]
	var b := [_raw(3, "b", 125), _raw(4, "b", 200)]
	store.apply_snapshot(_city(of, a if of == "a" else b, b if of == "a" else a))


func _renderer() -> Node3D:
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	return renderer


func test_the_neighbour_city_the_engine_sends_is_kept_apart_from_the_one_in_focus() -> void:
	var store := WorldStore.new()
	_load(store, "a")
	eq(store.buildings.keys(), [1, 2], "a cidade em foco")
	eq(store.near_buildings.keys(), [3, 4], "a vizinha, à parte")
	eq(store.city_of.get(3), "b")
	eq(store.plan_of(3).cell, Vector2i(125, 10))
	store.kind = "World"
	eq(store.seen_buildings().keys(), [3, 4], "no mapa-múndi, só os de perto")


func test_swapping_the_city_redraws_nothing_and_hides_nothing() -> void:
	FrameCost.unbounded_slices = true
	var store := WorldStore.new()
	_load(store, "a")
	var renderer := _renderer()
	renderer.focus = Vector2(110, 10)
	renderer.rebuild(store, Vector3(110, 0, 10))
	eq(renderer.nodes.size(), 4, "as duas cidades perto do corpo")
	var said: Array = []
	renderer.building_shown.connect(func(id: int): said.append(id))
	renderer.building_hidden.connect(func(id: int): said.append(-id))
	var before: Dictionary = renderer.nodes.duplicate()
	_load(store, "b")
	renderer.rebuild(store, Vector3(110, 0, 10))
	eq(said, [], "nenhuma casa some nem nasce na troca")
	check(renderer.nodes.keys().all(func(id: int) -> bool: return is_same(renderer.nodes[id], before[id])), "são as mesmas, de pé")
	renderer.queue_free()


func test_what_the_body_leaves_behind_stays_until_it_is_far() -> void:
	var store := WorldStore.new()
	_load(store, "a")
	store.keeps_behind = true
	store.body_at = Vector2(110, 10)
	store.apply_snapshot(Fx.snapshot(0, {"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World"))
	eq(store.kind, "World")
	eq(store.near_buildings.size(), 4, "as casas da cidade que ficou seguem à vista no campo")
	store.body_at = Vector2(5000, 10)
	_load(store, "b")
	check(not store.near_buildings.has(1) or store.near_buildings.size() == 2, "longe, só o que o motor manda")


func test_near_and_ahead_come_first_and_behind_last() -> void:
	FrameCost.unbounded_slices = true
	var store := WorldStore.new()
	_load(store, "a")
	var renderer := _renderer()
	renderer._store = store
	renderer.focus = Vector2(110, 10)
	renderer.speed = 30.0
	renderer.heading = Vector2.RIGHT
	renderer._sift(store.seen_buildings())
	eq(renderer._pending, [3, 2, 4, 1], "a da frente antes da de trás à mesma distância; a de trás e longe por último")
	check(Reach.turn_of(Vector2(40, 0), Vector2.RIGHT) < Reach.turn_of(Vector2(-20, 0), Vector2.RIGHT), "à frente ganha da mais perto atrás")
	check(Reach.cells(false, 60.0) > Reach.cells(false, 0.0) + 100.0, "depressa, mais longe")
	renderer.queue_free()


func test_the_far_neighbour_leaves_a_slice_at_a_time_and_its_plan_stays() -> void:
	FrameCost.unbounded_slices = true
	var store := WorldStore.new()
	_load(store, "a")
	var renderer := _renderer()
	renderer.rebuild(store, Vector3(110, 0, 10))
	FrameCost.unbounded_slices = false
	renderer.look_from(Vector2(-400, 10), Vector2.ZERO, 1.0)
	eq(renderer.nodes.size(), 4, "não sai no mesmo quadro em que se decide")
	renderer._leave_step()
	renderer._leave_step()
	check(not renderer.nodes.has(3) and not renderer.nodes.has(4), "a vizinha longe saiu")
	check(renderer.nodes.has(1) and renderer.nodes.has(2), "a cidade em foco, no alcance de fábrica, fica inteira")
	renderer.near_on = false
	renderer.look_from(Vector2(110, 10), Vector2.ZERO, 1.0)
	eq(renderer._pending, [], "na vista de cima, uma cidade por vez")
	FrameCost.unbounded_slices = true
	renderer.queue_free()


func test_the_wall_stops_the_body_before_the_house_stands() -> void:
	FrameCost.unbounded_slices = false
	var store := WorldStore.new()
	_load(store, "a")
	var renderer := _renderer()
	renderer.rebuild(store, Vector3(110, 0, 10))
	check(not renderer.nodes.has(3), "a casa ainda não está de pé")
	var walls: Array = renderer.walls_to_come(Vector2(125.5, 8.5), 4.0)
	eq(walls.size(), 1, "mas a parede dela já barra")
	eq(renderer.walls_to_come(Vector2(160, 8.5), 4.0), [], "longe de tudo, nada")
	FrameCost.unbounded_slices = true
	renderer.step()
	renderer.upsert(store.plan_of(3), {})
	eq(renderer.walls_to_come(Vector2(125.5, 8.5), 4.0), [], "de pé, a parede é a dela")
	renderer.queue_free()


func test_the_city_ahead_is_asked_before_the_border_by_heading_and_speed() -> void:
	var cities := _cities()
	var city := {"id": "a", "bounds": A}
	eq(BodyScope.wanted_going("City", Vector2(95, 10), Vector2(30, 0), city, cities, 32), ["City", "b"], "correndo para B, ainda dentro de A")
	eq(BodyScope.wanted_going("City", Vector2(95, 10), Vector2(1, 0), city, cities, 32), [], "a pé, ainda não")
	eq(BodyScope.wanted_going("City", Vector2(95, 10), Vector2(-30, 0), city, cities, 32), [], "para o outro lado, não")
	eq(BodyScope.wanted_going("City", Vector2(20, 10), Vector2(300, 0), city, cities, 32), [], "além do alcance em que o motor manda o corpo, não")
	var b := {"id": "b", "bounds": B}
	eq(BodyScope.wanted_going("City", Vector2(96, 10), Vector2(30, 0), b, cities, 32), [], "já em B, rumo a B: não volta para A")
	eq(BodyScope.wanted_going("City", Vector2(96, 10), Vector2.ZERO, b, cities, 32), ["City", "a"], "parou em A: volta a A")
	eq(BodyScope.wanted_going("World", Vector2(-30, 10), Vector2(20, 0), {}, cities, 32), ["City", "a"], "do campo também")


func test_the_speed_is_the_one_on_screen_and_a_jump_is_not_a_step() -> void:
	var scope := BodyScope.new()
	for i in 40:
		scope.moved(Vector2(i * 0.5, 0), 0.016)
	check(absf(scope.way.x - 31.25) < 3.0, "a velocidade na tela (%s)" % scope.way)
	scope.moved(Vector2(900, 900), 0.016)
	eq(scope.way, Vector2.ZERO, "acordou noutro lugar: não é passo")


func test_a_city_on_the_way_is_peeked_once() -> void:
	var scope := BodyScope.new()
	scope.way = Vector2(30, 0)
	eq(scope.peek(Vector2(50, 10), "a", _cities(), {}, 20000), "b")
	eq(scope.peek(Vector2(50, 10), "a", _cities(), {}, 21000), "", "não repete logo")
	eq(BodyScope.new().peek(Vector2(50, 10), "a", _cities(), {}, 20000), "", "parado, nada")
	var known := BodyScope.new()
	known.way = Vector2(30, 0)
	eq(known.peek(Vector2(50, 10), "a", _cities(), {"b": true}, 20000), "", "a que o motor já mandou, também não")


func test_bridges_found_with_the_snapshot_are_not_searched_again() -> void:
	var store := WorldStore.new()
	_load(store, "a")
	check(is_same(store.bridges.roads, store.roads) and is_same(store.bridges.rivers, store.rivers), "achadas com a leitura do retrato")
	eq(store.bridges.found, Bridges.find(store.roads, store.rivers))


func test_the_view_distance_is_a_choice_kept_in_the_settings() -> void:
	var path := "user://alcance_1616.cfg"
	var settings = GameSettings.load_from(path)
	eq(settings.view_reach, Reach.NORMAL)
	settings.view_reach = 3
	settings.save()
	eq(GameSettings.load_from(path).view_reach, 3)
	settings.apply(null)
	eq(Reach.level, 3, "vale na hora, para quem desenha a cidade")
	check(Reach.cells(false) > 500.0)
	Reach.use(0)
	check(Reach.cells(true) < 250.0, "perto: até a própria cidade tem alcance")
	DirAccess.remove_absolute(ProjectSettings.globalize_path(path))
