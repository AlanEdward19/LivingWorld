extends "res://tests/test_base.gd"
## #722: o poder dentro de casa, com a casa aberta e fechada: o efeito toca no corpo certo e some com o uso, não passa do cômodo, a luz para na
## parede, o som abafa atrás dela e casa sem ninguém com poder não custa nada por quadro.

const Grid := preload("res://Scenes/grid.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerIndoors := preload("res://Scenes/power/power_indoors.gd")
const PowerRoom := preload("res://Scenes/power/power_room.gd")
const FxKit := preload("res://Scenes/power/fx_kit.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"
const AT := Vector2i(10, 10)
const HOUSE := 4


class Clock:
	var tick := 0.0


class Walls:
	var walls: Dictionary = {}


class Npcs:
	var clock := Clock.new()
	var room := Walls.new()


class World:
	var npcs := Npcs.new()
	var npc_nodes: Dictionary = {}
	var building_nodes: Dictionary = {}


class Stage:
	var active := true
	var covered_building := HOUSE
	var interior_view


class App:
	var world_view := World.new()
	var stage := Stage.new()
	var player_hud = null


var app: App
var view
var layer
var director


## Dois cômodos de 2 x 2 lado a lado: parede entre eles na fileira de cima, vão de porta na de baixo; dois andares iguais.
func _house(occupants: Array) -> Dictionary:
	var cells: Array = []
	var walls: Array = []
	for y in 2:
		for x in 4:
			cells.append({"cell": {"x": x, "y": y}, "material": 3})
			for d: Vector2i in [Vector2i(0, -1), Vector2i(-1, 0), Vector2i(1, 0), Vector2i(0, 1)]:
				var n := Vector2i(x, y) + d
				if n.x < 0 or n.y < 0 or n.x > 3 or n.y > 1:
					walls.append(_edge(Vector2i(x, y), n, 1))
	var rooms := {"rooms": [{"kind": "sala", "cells": _cells(0)}, {"kind": "quarto", "cells": _cells(2)}],
		"walls": [_edge(Vector2i(1, 0), Vector2i(2, 0), 1)], "doors": [_edge(Vector2i(1, 1), Vector2i(2, 1), 2)]}
	var levels: Array = [0, 1].map(func(level: int) -> Dictionary: return {"level": level, "cells": cells, "walls": walls, "doors": []})
	return {"building": HOUSE, "floors": 2, "layout": levels, "rooms": [rooms, rooms], "occupants": occupants}


func _cells(x: int) -> Array:
	return [{"x": x, "y": 0}, {"x": x + 1, "y": 0}, {"x": x, "y": 1}, {"x": x + 1, "y": 1}]


func _edge(a: Vector2i, b: Vector2i, material: int) -> Dictionary:
	var swap := b.y < a.y or (b.y == a.y and b.x < a.x)
	var lo := b if swap else a
	var hi := a if swap else b
	return {"a": {"x": lo.x, "y": lo.y}, "b": {"x": hi.x, "y": hi.y}, "material": material}


func _who(id: int, x: int, power: Variant = null, level: int = 0) -> Dictionary:
	var out := {"npc": {"value": id}, "floor": {"value": level}, "localCell": {"x": x, "y": 0}}
	if power != null:
		out.power = power
	return out


func _using(effect: String) -> Dictionary:
	return {"manifested": true, "charge": 0.0, "energy": 40, "energyMax": 100, "casts": [{"effectId": effect, "startMs": 0, "durationMs": 800}]}


func _setup(occupants: Array) -> void:
	app = App.new()
	view = InteriorView.new()
	tree.root.add_child(view)
	app.stage.interior_view = view
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	tree.root.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	director = PowerDirector.new(layer)
	view.show_interior(_house(occupants), AT, ActionLabels.new())
	PowerIndoors.attach(app, layer, director)


func _end() -> void:
	PowerIndoors.detach(app)
	director.clear()
	layer.free()
	view.free()
	app = null


func _spot(x: float, y: float, high: float = 0.5) -> Vector3:
	return Vector3((AT.x + x) * Grid.CELL, high, (AT.y + y) * Grid.CELL)


func _near(actual: float, expected: float, gap: float, message: String = "") -> void:
	check(absf(actual - expected) <= gap, "%s esperado %f, veio %f" % [message, expected, actual])


func _run(seconds: float, from_ms: float = 0.0) -> void:
	for i in int(seconds * 60.0):
		director.step(1.0 / 60.0, from_ms + i * 1000.0 / 60.0)
		layer.advance(1.0 / 60.0)


func test_of_two_occupants_the_one_who_uses_it_shows_it_until_it_ends() -> void:
	_setup([_who(1, 0), _who(2, 3, _using("aura-brasa"))])
	_run(0.2)
	eq(layer.active(), 1, "um uso, um efeito")
	check(view.occupant_nodes[2].power != null, "no corpo de quem usa")
	check(view.occupant_nodes[1].power == null, "o outro não ganha nada")
	eq(layer._live[0].actor, view.occupant_nodes[2], "o efeito segue o corpo da casa")
	view.set_occupants([_who(1, 0), _who(2, 3)])
	_run(3.0, 200.0)
	eq(layer.active(), 0, "acabou o uso, some")
	eq(director.busy(), false, "e ninguém é mais acompanhado")
	_end()


func test_who_leaves_the_house_or_the_shown_floor_takes_the_effect_along() -> void:
	_setup([_who(1, 0), _who(2, 3, _using("aura-brasa"))])
	_run(0.1)
	view.set_floor(1)
	_run(3.0, 100.0)
	eq(layer.active(), 0, "o andar de baixo não brilha com o de cima à vista")
	view.set_floor(0)
	_run(0.1, 200.0)
	eq(layer.active(), 1, "de volta ao andar, o uso que ainda corre aparece")
	view.set_occupants([_who(1, 0)])
	_run(3.0, 300.0)
	eq(layer.active(), 0, "saiu da casa: nada fica para trás")
	eq(director.busy(), false)
	_end()


func test_a_house_without_powers_costs_nothing_per_frame() -> void:
	_setup([_who(1, 0), _who(2, 3)])
	eq(director.busy(), false, "ninguém é acompanhado")
	eq(layer.active(), 0)
	eq(layer.is_processing(), false, "a camada não roda por quadro")
	eq(layer.get_child_count(), 0, "e nenhum nó nasce")
	view.set_occupants([_who(1, 1), _who(2, 2)])
	eq(layer.is_processing(), false, "nem quando alguém anda")
	_end()


func test_the_effect_stays_in_its_room() -> void:
	_setup([])
	var id: int = layer.play("aura-brasa", {"from": _spot(0.5, 0.5)})
	var fx = layer.find(id)
	var box: AABB = fx.indoors.box
	_near(box.position.x, AT.x * Grid.CELL, 0.001, "da parede de fora")
	_near(box.end.x, (AT.x + 2) * Grid.CELL, 0.001, "até a do cômodo")
	_near(box.end.y, InteriorView.wall_height(), 0.001, "e até o forro")
	for i in fx.parts.size():
		eq(fx.parts[i].material_override, FxKit.material(fx.programs[i], true), "o material do cômodo")
		_near((fx.parts[i].get_instance_shader_parameter("room_hi") as Vector3).x, box.end.x, 0.001)
	var across = layer.find(layer.play("feixe-aurora", {"from": _spot(0.5, 1.5), "to": _spot(3.5, 1.5)}))
	_near((across.indoors.box as AABB).end.x, (AT.x + 4) * Grid.CELL, 0.001, "o que atravessa a porta ocupa os dois cômodos")
	var out = layer.find(layer.play("aura-brasa", {"from": _spot(-5.5, 0.5)}))
	eq(out.indoors, {}, "na rua, nada muda")
	eq(out.parts[0].material_override, FxKit.material(out.programs[0]), "o material de sempre")
	_end()


func test_every_indoor_program_keeps_the_piece_and_adds_the_room() -> void:
	for name in FxKit.SHADERS:
		var code: String = FxKit.material(name, true).shader.code
		check(code.contains("room_at = "), "%s: diz onde o ponto está" % name)
		check(code.contains("discard;"), "%s: corta na parede" % name)
		check(code.contains("ALPHA *= room_in;"), "%s: some macio" % name)
		var inside: Array = FxKit.material(name, true).shader.get_shader_uniform_list().map(func(u: Dictionary) -> String: return u.name)
		for uniform in FxKit.material(name).shader.get_shader_uniform_list(): # sem compilar, a lista viria vazia
			check(inside.has(uniform.name), "%s: mantém `%s`" % [name, uniform.name])


func test_the_light_stops_at_the_walls_and_only_a_few_cast_shadows() -> void:
	_setup([])
	var made: Array = []
	for i in PowerLayer.INDOOR_LIGHTS + 2:
		made.append(layer.find(layer.play("aura-brasa", {"from": _spot(0.5, 0.5)})))
	var lit: Array = made.filter(func(fx) -> bool: return fx.light != null)
	eq(lit.size(), PowerLayer.INDOOR_LIGHTS, "só algumas luzes com sombra")
	for fx in lit:
		eq(fx.light.shadow_enabled, true, "a parede segura a luz")
		eq(fx.light.shadow_caster_mask, InteriorView.LAMP_SHADOW_LAYER, "só as paredes fazem sombra nela")
	for fx in made:
		layer.stop(fx.id)
	_run(3.0)
	var street = layer.find(layer.play("aura-brasa", {"from": _spot(-5.5, 0.5)}))
	eq(street.light.shadow_enabled, false, "a mesma luz, na rua, volta ao de sempre")
	_end()


func test_a_shut_house_keeps_light_and_effect_inside() -> void:
	_setup([])
	app.stage.active = false
	var shell := Node3D.new()
	shell.set_meta("shell", AABB(Vector3(AT.x, 0, AT.y), Vector3(4, 5, 2)))
	app.world_view.building_nodes[HOUSE] = shell
	for x in 4:
		for y in 2:
			app.world_view.npcs.room.walls[AT + Vector2i(x, y)] = HOUSE
	var fx = layer.find(layer.play("aura-brasa", {"from": _spot(0.5, 0.5)}))
	eq(fx.indoors.shut, true)
	eq(fx.light, null, "nenhuma luz atravessa a parede para a rua")
	_near((fx.indoors.box as AABB).size.x, 4.0 * Grid.CELL, 0.001, "o efeito cabe no prédio")
	eq(layer.walls_to.call(_spot(0.5, 0.5)), 1, "e se ouve abafado")
	eq(PowerIndoors.room_of(app, _spot(0.5, 0.5, 9.0)), {}, "quem voa por cima do telhado está fora")
	_end()
	shell.free()


func test_the_sound_counts_the_walls_on_the_way() -> void:
	_setup([])
	eq(view.walls_between(_spot(0.5, 0.5), _spot(1.5, 1.5)), 0, "no mesmo cômodo")
	eq(view.walls_between(_spot(0.5, 0.5), _spot(3.5, 0.5)), 1, "atrás da parede")
	eq(view.walls_between(_spot(0.5, 1.5), _spot(3.5, 1.5)), 0, "pelo vão da porta")
	eq(view.walls_between(_spot(0.5, 0.5), _spot(0.5, 0.5, Grid.floor_height() + 0.5)), 1, "a laje conta uma")
	eq(view.walls_between(_spot(-3.5, 0.5), _spot(3.5, 0.5)), 2, "da rua: a de fora e a de dentro")
	_end()


func test_the_floor_and_the_free_space_follow_the_storey() -> void:
	_setup([])
	_near(layer.height_under(_spot(0.5, 0.5, Grid.floor_height() + 0.4)), Grid.floor_height(), 0.001, "o piso do andar de cima")
	_near(layer.height_under(_spot(0.5, 0.5, 0.4)), 0.0, 0.001, "o do térreo")
	eq(PowerRoom.free_rect(Vector2i(0, 0), func(c: Vector2i) -> bool: return c.x in [0, 1] and c.y == 0), Rect2i(0, 0, 2, 1), "cresce até onde é livre")
	check(not PowerIndoors.solids_of(app, _spot(1.5, 0.5), 1.0).is_empty(), "as paredes de dentro seguram o corpo e o golpe")
	_end()
