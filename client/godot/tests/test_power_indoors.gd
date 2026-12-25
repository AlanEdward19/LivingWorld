extends "res://tests/test_base.gd"
## #722: o poder dentro de casa, com a casa aberta e fechada: o efeito toca no corpo certo e some com o uso, não passa do cômodo, a luz para na
## parede, o som abafa atrás dela e casa sem ninguém com poder não custa nada por quadro.

const Grid := preload("res://Scenes/grid.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerIndoors := preload("res://Scenes/power/power_indoors.gd")
const PowerRoom := preload("res://Scenes/power/power_room.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")
const PowerWire := preload("res://Scenes/power/power_wire.gd")
const PowerFx := preload("res://Scenes/power/power_fx.gd")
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


class Rig:
	var target := Vector3.ZERO


class App:
	var world_view := World.new()
	var stage := Stage.new()
	var player_hud = null
	var power_layer = null
	var rig := Rig.new()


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
		_near((fx.parts[i].get_instance_shader_parameter("room_hi") as Vector3).x, box.end.x - WallPanels.THICKNESS, 0.001, "nada por cima da parede cortada")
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


## A luz não tem sombra: a esfera dela não pode passar de nenhuma das quatro paredes do cômodo. O centro fica entre o piso e o forro.
func _short(fx, message: String) -> void:
	eq(fx.light.shadow_enabled, false, message + ": sem sombra")
	var r: float = fx.light.omni_range
	var at: Vector3 = fx.light.position
	var box: AABB = fx.indoors.box
	check(box.has_point(at), "%s: em %s, fora de %s" % [message, at, box])
	var flat := Rect2(box.position.x, box.position.z, box.size.x, box.size.z).grow(0.001)
	check(r > 0.0 and flat.encloses(Rect2(at.x - r, at.z - r, r * 2.0, r * 2.0)), "%s: alcance %.2f em %s passa das paredes de %s" % [message, r, at, box])


## #722: dentro de casa nenhuma luz de poder faz sombra (uma custava 5% do quadro) nem passa das paredes do cômodo, onde quer que o efeito esteja.
func test_no_power_light_passes_the_walls_of_the_room() -> void:
	_setup([])
	var lit := {} # o rastro só acende andando
	for id in layer.catalog.effects:
		if layer.catalog.effects[id].kind in PowerLayer.UNDER_SKY or float(layer.catalog.effects[id].light) <= 0.0:
			continue
		for at: Vector3 in [_spot(0.05, 0.05), _spot(1.0, 1.0), _spot(1.9, 0.4), _spot(0.3, 1.95, 1.9), _spot(2.1, 1.0)]:
			var use := {"from": at, "loop": true}
			if layer.catalog.effects[id].kind in PowerLayer.ACROSS: # só estes vão da casa à rua: o estouro com alvo lá fora é da rua
				use["to"] = _spot(9.0, 0.7)
			var fx = layer.find(layer.play(id, use))
			for i in 40:
				layer.advance(1.0 / 60.0)
				if fx.light != null and fx.light.light_energy > 0.0 and not fx.indoors.is_empty():
					lit[id] = true
					_short(fx, "%s em %s" % [id, at])
			layer.clear()
	check(lit.size() >= 10, "todos acendem no cômodo: %s" % [lit.keys()])
	var street = layer.find(layer.play("aura-brasa", {"from": _spot(-5.5, 0.5)}))
	_run(0.2)
	check(street.light.omni_range > 2.0, "na rua o alcance é o de sempre")
	_end()


## O passo de medir e fotografar (`fxstress`): com a casa aberta os efeitos ficam todos no cômodo que a câmera mira, não na rua.
func test_the_stress_step_plays_inside_the_room_in_view() -> void:
	_setup([])
	app.power_layer = layer
	app.rig.target = _spot(3.0, 0.4)
	PowerWire.dev_stress(app, 6)
	eq(layer.active(), 6)
	for fx in layer._live:
		check(not fx.indoors.is_empty(), "%s em %s ficou na rua" % [fx.data.kind, fx.from])
		check(fx.from.x > (AT.x + 2) * Grid.CELL and fx.from.x < (AT.x + 4) * Grid.CELL, "no cômodo mirado")
	_end()


## Perto da parede a luz recua para o meio do cômodo: alcança mais, sem se afastar do efeito mais que o limite nem dar salto quando ele anda.
func test_the_light_steps_back_from_the_wall_to_reach_further() -> void:
	_near(PowerFx.room_reach(0.2, 3.0, 0.5, 9.0), 0.7, 0.001, "só de uma parede")
	_near(PowerFx.room_reach(0.2, 0.2, 0.5, 9.0), 0.2 + 0.5 / sqrt(2.0), 0.001, "do canto, na diagonal")
	_near(PowerFx.room_reach(2.0, 3.0, 0.5, 1.4), 1.4, 0.001, "longe de todas, o alcance do efeito")
	_near(PowerFx.room_reach(0.2, 0.7 + 0.0001, 0.5, 9.0), PowerFx.room_reach(0.2, 0.7 - 0.0001, 0.5, 9.0), 0.001, "sem salto de um caso para o outro")
	_setup([])
	var fx = layer.find(layer.play("aura-brasa", {"from": _spot(0.1, 1.0), "loop": true}))
	_run(0.3)
	var near: float = fx.from.x - (fx.indoors.box as AABB).position.x
	check(fx.light.omni_range > near + 0.3, "alcança mais que a parede ao lado: %.2f" % fx.light.omni_range)
	var off := Vector2(fx.light.position.x - fx.from.x, fx.light.position.z - fx.from.z).length()
	check(off <= Grid.units(PowerFx.LIGHT_BACK_M) + 0.001, "e segue junto do efeito: %.2f" % off)
	_end()


## O golpe para na parede: o impacto e a luz ficam do lado de quem golpeou, a uma espessura de parede do limite do cômodo.
func test_the_hit_on_a_wall_stays_on_the_side_of_who_shot() -> void:
	_setup([])
	for id in ["feixe-aurora", "orbe-brasa"]:
		if not layer.catalog.effects.has(id):
			continue
		var fx = layer.find(layer.play(id, {"from": _spot(0.5, 0.5), "to": _spot(9.0, 0.7)}))
		_run(0.1)
		_near(fx.to.x, (AT.x + 2) * Grid.CELL - PowerLayer.WALL_FRONT, 0.001, "%s para na frente da parede" % id)
		check(absf((fx.to.z - fx.from.z) / (fx.to.x - fx.from.x) - 0.2 / 8.5) < 0.001, "sem mudar de rumo")
	var free = layer.find(layer.play("feixe-aurora", {"from": _spot(0.5, 1.5), "to": _spot(3.5, 1.5)}))
	eq(free.to, _spot(3.5, 1.5), "pela porta ele segue até onde ia")
	check(PowerLayer.WALL_FRONT >= WallPanels.THICKNESS + FxKit.ROOM_FADE, "onde o recorte ainda não o apaga")
	check(FxKit.ROOM_AHEAD <= WallPanels.THICKNESS, "o clarão não avança mais que uma parede")
	var code: String = FxKit.material("glow", true).shader.code
	check(code.contains("room_shown = world;") and code.contains("room_hi - room_shown"), "e o que ele avança também é cortado nela")
	_end()


## Duas casas vizinhas: o golpe de uma não tem a outra como cômodo.
func test_a_shot_does_not_join_the_house_next_door() -> void:
	_setup([])
	var shell := Node3D.new()
	shell.set_meta("shell", AABB(Vector3(AT.x + 6, 0, AT.y), Vector3(3, 5, 2)))
	app.world_view.building_nodes[HOUSE + 1] = shell
	for x in 3:
		for y in 2:
			app.world_view.npcs.room.walls[AT + Vector2i(6 + x, y)] = HOUSE + 1
	eq(PowerIndoors.room_of(app, _spot(7.5, 1.5)).get("shut", false), true, "o alvo está na casa ao lado")
	var fx = layer.find(layer.play("feixe-aurora", {"from": _spot(2.5, 1.5), "to": _spot(7.5, 1.5)}))
	_run(0.2)
	_near((fx.indoors.box as AABB).end.x, (AT.x + 4) * Grid.CELL, 0.001, "o golpe fica na casa dele")
	check(fx.light.position.x < (AT.x + 4) * Grid.CELL, "e a luz também")
	_end()
	shell.free()


## O golpe que segue além da parede (o motor manda o fim dele; o desenho corta): a luz não pode ir junto e acender o outro lado.
func test_the_light_of_a_shot_past_the_wall_stays_in_the_room() -> void:
	for high in [0.5, 40.0]:
		_setup([])
		var fx = layer.find(layer.play("feixe-aurora", {"from": _spot(0.5, 0.5), "to": _spot(9.0, 0.5, high)}))
		var seen := 0
		for i in 60:
			layer.advance(1.0 / 60.0)
			if fx.light != null and fx.light.light_energy > 0.0:
				seen += 1
				check((fx.indoors.box as AABB).grow(-0.04).has_point(fx.light.position), "a luz saiu do cômodo: %s de %s" % [fx.light.position, fx.indoors.box])
		check(seen > 20, "a luz acende")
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


const PAD_M := 5.1 ## a altura do lote alto (m): não é múltiplo da de um andar


## #308: a casa num lote alto, na encosta: a planta inteira no patamar, como o motor a nivela, e o chão em volta sobe com x.
func _on_a_high_lot(occupants: Array) -> float:
	var corners := PackedFloat32Array()
	for y in 31:
		for x in 31:
			corners.append(PAD_M if Rect2i(AT, Vector2i(5, 3)).has_point(Vector2i(x, y)) else 1.0 + x * 0.35)
	Grid.use_hills(corners.to_byte_array(), 30, 30)
	_setup(occupants)
	return Grid.lift_of(AT)


func _off_the_hill() -> void:
	_end()
	Grid.clear_hills()


## O que a casa responde sobre cada ponto dela e da rua, com o patamar `lot` descontado das alturas.
func _answers(lot: float) -> Array:
	var out: Array = []
	var up := Vector3(0, lot, 0)
	for high: float in [0.0, 0.5, 1.7, Grid.floor_height(), Grid.floor_height() + 0.5]:
		for spot: Vector2 in [Vector2(0.5, 0.5), Vector2(3.5, 0.5), Vector2(1.5, 1.5)]:
			var at := _spot(spot.x, spot.y, high) + up
			var room: AABB = view.room_at(at)
			out.append([view.level_at(at), snappedf(view.floor_under(at) - lot, 0.001), snappedf(layer.height_under(at) - lot, 0.001),
				(room.position - up).snappedf(0.001), room.size.snappedf(0.001),
				view.panels_near(at, 1.0).map(func(box: AABB) -> Array: return [(box.position - up).snappedf(0.001), box.size.snappedf(0.001)]),
				view.walls_between(at, _spot(3.5, 0.5) + up), view.walls_between(_spot(0.5, 0.5, 0.8) + up, at)])
	return out


func test_a_house_on_a_high_lot_answers_as_on_the_plain() -> void:
	_setup([])
	var plain := _answers(0.0)
	_end()
	var lot := _on_a_high_lot([])
	check(lot > Grid.floor_height(), "o lote está mais alto que um andar")
	var high := _answers(lot)
	for i in plain.size():
		eq(high[i], plain[i], "ponto %d: andar, piso, cômodo, paredes e som" % i)
	_off_the_hill()


## Quem usa o poder no andar de cima: o efeito sai do corpo que se vê, no cômodo dele, e vai até o corpo do alvo.
func _upstairs(lot: float) -> void:
	view.set_floor(1)
	_run(0.1)
	eq(layer.active(), 1, "um uso, um efeito")
	var fx = layer._live[0]
	var floor_y := lot + Grid.floor_height()
	_near(fx.feet.y, floor_y, 0.001, "nos pés de quem usa")
	check(fx.from.y > floor_y - 0.001 and fx.from.y < floor_y + InteriorView.wall_height(), "sai do corpo, dentro do andar (%.2f)" % (fx.from.y - floor_y))
	var box: AABB = fx.indoors.get("box", AABB())
	_near(box.position.y, floor_y, 0.001, "o cômodo começa no piso dele")
	_near(box.size.x, 2.0 * Grid.CELL, 0.001, "e é o do corpo, não a casa")
	for part in fx.parts:
		_near((part.get_instance_shader_parameter("room_lo") as Vector3).y, floor_y - PowerLayer.FLOOR_DIP, 0.001, "o recorte acompanha")
	var spec := {"actor": view.occupant_nodes[2]}
	_near(director._aim({"target": -1, "has_cell": true, "cell": AT}, "ground", spec).y, floor_y, 0.001, "mira o piso do andar dele")
	_near(director._aim({"target": -1, "has_cell": false, "hit_at": Vector3(AT.x + 0.5, Grid.floor_meters + 0.9, AT.y + 0.5)}, "ground", spec).y, floor_y, 0.001, "o golpe marca o piso em que parou")
	_near(director._aim({"target": -1, "has_cell": false, "hit_at": Vector3(AT.x + 0.5, Grid.floor_meters + 0.9, AT.y + 0.5)}, "beam", spec).y, floor_y + Grid.units(0.9), 0.001, "na altura que o motor diz")
	var at_them = layer.find(layer.play("feixe-aurora", {"actor": view.occupant_nodes[2], "target": view.occupant_nodes[1]}))
	check(at_them.to.y > floor_y and at_them.to.y < floor_y + InteriorView.wall_height(), "acerta o alvo no andar dele")


func test_upstairs_on_the_plain() -> void:
	_setup([_who(1, 0, null, 1), _who(2, 3, _using("aura-brasa"), 1)])
	_upstairs(0.0)
	_end()


func test_upstairs_on_a_high_lot() -> void:
	var lot := _on_a_high_lot([_who(1, 0, null, 1), _who(2, 3, _using("aura-brasa"), 1)])
	_upstairs(lot)
	_off_the_hill()


func test_the_body_on_a_high_lot_is_held_by_its_own_walls() -> void:
	var lot := _on_a_high_lot([_who(2, 3, _using("aura-brasa"))])
	var state: Dictionary = {"actor": view.occupant_nodes[2], "body": view.occupant_nodes[2].power, "upright": 0.0, "fire_left": 1.0, "speed": 0.0, "change": 0,
		"wind": 0.0, "seen_from": Vector3.INF, "power": {"charge": 0.0}}
	director._look_around(state, 0.0)
	check(not state.body.solids.is_empty(), "as paredes do cômodo o seguram")
	for solid in state.body.solids:
		_near((solid[2] as AABB).position.y, 0.0, 0.001, "no plano em que o corpo foi posto")
	_near(view.occupant_nodes[2].global_position.y, lot, 0.001, "e ele está no patamar")
	_off_the_hill()


func test_the_storey_changes_on_the_stairs_and_not_halfway_up_the_wall() -> void:
	var lot := _on_a_high_lot([])
	var storey := func(high: float) -> int: return PowerLayer._spot(_spot(0.5, 0.5, lot + high)).y
	var one := Grid.floor_height()
	eq([storey.call(0.0), storey.call(one * 0.9), storey.call(one), storey.call(one * 1.9)], [0, 0, 1, 1], "conta do piso do lote")
	_off_the_hill()


func test_a_shut_house_on_a_high_lot_starts_at_its_own_ground() -> void:
	var lot := _on_a_high_lot([])
	app.stage.active = false
	var shell := Node3D.new()
	shell.set_meta("shell", AABB(Vector3(AT.x, lot, AT.y), Vector3(4, 5, 2)))
	app.world_view.building_nodes[HOUSE] = shell
	for x in 4:
		for y in 2:
			app.world_view.npcs.room.walls[AT + Vector2i(x, y)] = HOUSE
	var box: AABB = PowerIndoors.room_of(app, _spot(0.5, 0.5, lot + 0.5)).box
	_near(box.position.y, lot, 0.001, "do patamar")
	_near(box.end.y, lot + 5.0, 0.001, "ao telhado")
	_off_the_hill()
	shell.free()
