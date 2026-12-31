extends "res://tests/test_base.gd"
## #1467: quem observa segue alguém e a vista vai junto: entra na casa em que a pessoa está, muda de andar com ela, sai com ela, vai à cidade
## dela; e respeita quem fecha a casa ou abre o mapa por conta própria.

const T := preload("res://tests/test_inspector.gd")
const Fx := preload("res://tests/fixtures.gd")
const Registry := preload("res://Store/entity_registry.gd")

const Shortcuts := preload("res://Scenes/shortcuts.gd")

const ANA := 7
const HOUSE := 4
const AT_HOME := Vector3(2.5, 0, 2.5) ## na planta do prédio 4 (células 1,1 a 2,2)
const ON_THE_STREET := Vector3(4.5, 0, 4.5)


func _house(occupants: Array) -> Dictionary:
	var cells: Array = []
	for y in 2:
		for x in 2:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
	var env := Fx.snapshot(0, {
		"id": {"value": HOUSE}, "city": {"value": "city-a"}, "buildingTypeId": 3, "occupancyModeled": true,
		"layout": {"floors": 2, "floorLayouts": [{"level": 0, "cells": cells}, {"level": 1, "cells": cells}]},
		"occupants": occupants}, "Interior")
	env.scope.kind = 2
	return env


func _on_floor(level: int) -> Dictionary:
	return {"npc": {"value": ANA}, "floor": {"value": level}, "localCell": {"x": 1, "y": 1}, "action": 2}


func _city(occupants: Array) -> Array:
	var fake := T.transport()
	fake.on("GET /visual/subscribe?scope=Interior", {"status": 200, "body": _house(occupants)})
	var app = await T.make_app(tree, fake)
	await app.enter_scope("City", "city-a")
	app.set_process(false) # o passo é dado aqui, não pelo quadro
	return [app, fake]


func _put(app, at: Vector3) -> void:
	app.world_view.npc_nodes[ANA].position = at


func _pass(app, seconds := 0.25) -> void:
	app.director.step(seconds)
	await app.indoors.step(seconds)


func test_following_someone_at_home_opens_the_house_on_her_floor() -> void:
	var got: Array = await _city([_on_floor(1)])
	var app = got[0]
	app.rig.set_zoom(app.rig.city_exit_size - 0.5)
	_put(app, AT_HOME)
	app.follow(Registry.ref(Registry.PERSON, ANA))
	await _pass(app)

	eq(app.stage.active, true, "a casa dela abre")
	eq(app.session.interior_building, HOUSE)
	eq(app.stage.interior_view.current_floor, 1, "no andar em que ela está")
	app.director.step(0.1)
	eq(app.rig.following, app.stage.interior_view.occupant_nodes[ANA], "a câmera segue a pessoa da casa")
	check(app.rig._zoom_goal < app.rig.zoom_size, "e chega mais perto sem salto")
	app.queue_free()


func test_the_view_goes_down_the_stairs_and_out_with_her() -> void:
	var got: Array = await _city([_on_floor(1)])
	var app = got[0]
	_put(app, AT_HOME)
	app.follow(Registry.ref(Registry.PERSON, ANA))
	await _pass(app)
	app.store.interior.occupants = [_on_floor(0)]
	await _pass(app)
	eq(app.stage.interior_view.current_floor, 0, "ela desceu: o andar de baixo")
	app.stage.set_floor(1)
	await _pass(app)
	eq(app.stage.interior_view.current_floor, 1, "o observador espia o outro andar sem ser puxado")

	app.store.interior.occupants = []
	_put(app, ON_THE_STREET)
	await _pass(app)
	eq(app.stage.active, true, "um instante sem ela ainda não fecha")
	await _pass(app, 0.5)
	eq(app.stage.active, false, "ela saiu: a casa fecha")
	app.director.step(0.1)
	eq(app.rig.following, app.world_view.npc_nodes[ANA], "e a câmera segue na rua")
	app.queue_free()


func test_passing_by_the_house_does_not_open_it() -> void:
	var got: Array = await _city([])
	var app = got[0]
	_put(app, AT_HOME)
	app.follow(Registry.ref(Registry.PERSON, ANA))
	await _pass(app)
	eq(app.stage.active, false, "sem o motor dizer que ela está dentro, nada abre")
	app.store.interior.occupants = [_on_floor(0)]
	await _pass(app)
	eq(app.stage.active, true, "entrou: abre na hora, a casa já estava assinada")
	eq(got[1].count_calls("GET /visual/subscribe?scope=Interior"), 1, "com um pedido só")
	app.queue_free()


func test_closing_the_house_is_respected_until_she_leaves_it() -> void:
	var got: Array = await _city([_on_floor(0)])
	var app = got[0]
	_put(app, AT_HOME)
	app.follow(Registry.ref(Registry.PERSON, ANA))
	await _pass(app)
	await app.exit_building()
	await _pass(app)
	await _pass(app)
	eq(app.stage.active, false, "o observador fechou: não reabre na cara dele")
	_put(app, ON_THE_STREET)
	await _pass(app)
	_put(app, AT_HOME)
	await _pass(app)
	eq(app.stage.active, true, "saiu e voltou: entra com ela de novo")
	await app.exit_building()
	await _pass(app)
	app.follow(Registry.ref(Registry.PERSON, ANA))
	await _pass(app)
	eq(app.stage.active, true, "pedir para seguir de novo também entra")
	app.queue_free()


func test_from_the_world_map_the_view_goes_to_her_city_and_the_map_stays_when_asked() -> void:
	var got: Array = await _city([_on_floor(0)])
	var app = got[0]
	got[1].on("GET /npcs/7", T.person("Ana", {"currentScope": {"kind": 1, "cityId": {"value": "city-a"}}})) # como o motor a manda
	app.api.invalidate_npc(ANA)
	await app.enter_scope("World", "")
	app.follow(Registry.ref(Registry.PERSON, ANA)) # ninguém desenhado: a ficha diz a cidade
	await _pass(app)
	eq(app.store.kind, "City", "a vista vai à cidade dela")
	await app.enter_scope("World", "")
	await _pass(app)
	await _pass(app)
	eq(app.store.kind, "World", "quem abre o mapa seguindo alguém fica no mapa")
	app.queue_free()


func test_the_strip_says_who_where_and_what_and_how_to_stop() -> void:
	var got: Array = await _city([_on_floor(1)])
	var app = got[0]
	_put(app, AT_HOME)
	app.follow(Registry.ref(Registry.PERSON, ANA))
	await _pass(app)
	await _pass(app)
	var strip = app.indoors.strip
	check(strip.visible, "a faixa aparece")
	check(app.registry.person_name(ANA) in strip.who.text, strip.who.text)
	check("no 1º andar" in strip.what.text, strip.what.text)
	check("Esc" in strip.stop.text, "e diz como parar")
	app.indoors.strip.lost = true
	strip.step(ANA, 0.0)
	check("entre os vivos" in strip.what.text, "quem morreu ou sumiu: a faixa diz (%s)" % strip.what.text)

	Shortcuts.escape(app)
	eq(app.director.active(), false, "Esc para de seguir")
	eq(app.stage.active, true, "e a casa continua aberta: o próximo Esc sai dela")
	await _pass(app)
	eq(strip.visible, false)
	app.queue_free()


func test_dragging_the_camera_away_stops_following() -> void:
	var got: Array = await _city([])
	var app = got[0]
	_put(app, ON_THE_STREET)
	app.follow(Registry.ref(Registry.PERSON, ANA))
	app.director.step(0.1)
	eq(app.rig.following, app.world_view.npc_nodes[ANA])
	app.rig.orbit(0.3)
	app.rig.zoom_by(0.9)
	app.director.step(0.1)
	eq(app.director.active(), true, "girar e aproximar não param")
	app.rig.pan(Vector2(60, 0))
	app.director.step(0.1)
	eq(app.director.active(), false, "arrastar para longe para")
	app.queue_free()
