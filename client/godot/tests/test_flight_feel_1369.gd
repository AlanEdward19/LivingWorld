extends "res://tests/test_base.gd"
## #1369: voar na tela de quem joga e ver através da parede. Nada nasce antes de precisar, tudo volta ao lugar no fim, as opções de conforto valem e a
## corrida extrema tem a vez na câmera.

const FlightFeel := preload("res://Scenes/power/flight_feel.gd")
const SenseView := preload("res://Scenes/power/sense_view.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Grid := preload("res://Scenes/grid.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"

const DT := 1.0 / 60.0


class Room extends RefCounted:
	var walls := {}


class Npcs extends RefCounted:
	var room := Room.new()
	var interior_hidden := {}


class World extends Node3D:
	var npc_nodes := {}
	var npcs := Npcs.new()


class Hud extends RefCounted:
	var npc_id := 1
	var is_active := true
	var player_id := "p"


class Rig extends RefCounted:
	var view_yaw := 0.0
	var speed_fov := 0.0
	var speed_lean := 0.0


class Store extends RefCounted:
	var npcs := {1: {}}


class Api extends RefCounted:
	var asked := 0
	var effects: Array = []

	func player_powers(_id: String) -> Dictionary:
		asked += 1
		return {"ok": true, "body": {"powers": [{"id": "x", "effects": effects}]}}


class Host extends RefCounted:
	var world_view := World.new()
	var player_hud := Hud.new()
	var rig := Rig.new()
	var settings := GameSettings.new()
	var store := Store.new()
	var api := Api.new()
	var speed_feel = null


var host: Host
var layer
var director
var feel
var sense
var actor


func _setup() -> void:
	host = Host.new()
	tree.root.add_child(host.world_view)
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	host.world_view.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED
	director = PowerDirector.new(layer)
	feel = FlightFeel.attach(host, layer)
	sense = SenseView.attach(host, layer)
	actor = _person(1, Vector2i(5, 5))
	actor.driven = true


func _end() -> void:
	director.clear()
	host.world_view.free()


func _person(id: int, cell: Vector2i) -> Node3D:
	var made := NpcActor.new()
	host.world_view.add_child(made)
	made.setup(id, cell, 5, ActionLabels.new(), {})
	made.place(Vector3(cell.x + 0.5, 0, cell.y + 0.5) * Grid.CELL)
	host.world_view.npc_nodes[id] = made
	return made


func _air(height: float) -> void:
	var raw := {"manifested": true, "charge": 0.0, "energy": 40, "energyMax": 100, "casts": []}
	if height > 0.0:
		raw.air = {"kind": "flight", "height": height}
	var power := Parse.power(raw)
	host.store.npcs[1] = {"power": power}
	director.observe(1, actor, power, 0.0)


func _run(seconds: float, mps := 0.0) -> void:
	for _i in int(seconds / DT):
		actor.position.x += Grid.units(mps) * DT
		director.step(DT, 0.0)
		feel.step(DT)


func test_on_the_ground_nothing_is_born() -> void:
	_setup()
	_air(0.0)
	_run(1.0, 6.0)
	eq(feel.get_child_count(), 0, "a pé, nenhum nó")
	eq(host.rig.speed_fov, 0.0, "e a câmera fica como estava")
	check(not feel.is_processing() and not sense.is_processing(), "sem ninguém acordar, nada roda por quadro")
	_end()


func test_a_flight_from_take_off_to_landing() -> void:
	_setup()
	_air(0.0)
	_run(0.2)
	_air(20.0)
	_run(0.4)
	eq(feel.takeoffs, 1, "saiu do chão uma vez")
	check(feel.ring != null and feel.ring.visible, "o pó foge dos pés")
	check(host.rig.speed_fov > 0.5, "a arrancada abre a câmera (%.1f)" % host.rig.speed_fov)
	_run(3.0, 28.0)
	var fast: float = host.rig.speed_fov
	check(fast > 8.0 and fast < 20.0, "depressa, o campo de visão fica aberto (%.1f)" % fast)
	check(feel.lines != null and feel.lines.visible, "o vento risca a tela")
	check(feel.ribbons != null and feel.ribbons.visible, "e as mãos, o ar")
	_run(0.6)
	check(host.rig.speed_fov < fast * 0.6, "a freada fecha a câmera (%.1f)" % host.rig.speed_fov)
	_run(3.0)
	check(not feel.lines.visible and not feel.ribbons.visible, "pairando, o ar se acalma")
	_air(0.0)
	_run(4.0)
	eq(feel.landings, 1, "pousou uma vez")
	eq(host.rig.speed_fov, 0.0, "no chão a câmera volta ao que era")
	eq(host.rig.speed_lean, 0.0, "e sem inclinar")
	_end()


func test_the_comfort_options_hold() -> void:
	_setup()
	host.settings.speed_view = 0.0
	host.settings.speed_lines = 0.0
	_air(20.0)
	_run(3.0, 28.0)
	eq(host.rig.speed_fov, 0.0, "sem abrir a câmera")
	check(feel.lines == null, "sem linhas")
	_end()


func test_the_extreme_run_rules_the_camera() -> void:
	_setup()
	host.speed_feel = RefCounted.new()
	host.rig.speed_fov = 22.0
	_air(20.0)
	_run(2.0, 28.0)
	eq(host.rig.speed_fov, 22.0, "a câmera é da corrida extrema")
	_air(0.0)
	_run(4.0)
	eq(host.rig.speed_fov, 22.0, "e continua dela no pouso")
	_end()


func test_a_cut_of_the_scene_is_not_speed() -> void:
	_setup()
	_air(20.0)
	_run(2.0)
	actor.position.x += 400.0
	feel.step(DT)
	check(feel.pace < 5.0, "mudar de lugar de uma vez não é voar depressa (%.1f)" % feel.pace)
	_end()


func _hold(seconds: float) -> void:
	for _i in int(seconds / DT):
		sense.step(DT)


func test_standing_still_shows_who_is_behind_the_walls() -> void:
	_setup()
	host.api.effects = ["perception.see-through:12"]
	var near := Vector2i(9, 5)
	_person(2, near)
	_person(3, Vector2i(5, 9)) # na rua
	_person(4, Vector2i(60, 5)) # longe
	_person(5, Vector2i(8, 5))
	host.world_view.npcs.room.walls = {near: 7, Vector2i(60, 5): 8, Vector2i(8, 5): 7}
	host.world_view.npcs.interior_hidden = {5: true}
	_air(0.0)
	_hold(0.5)
	check(sense.crowd == null, "só depois de se concentrar")
	_hold(2.0)
	eq(host.api.asked, 1, "o motor é perguntado uma vez")
	check(sense.crowd != null and sense.crowd.visible, "o contorno aparece")
	eq(sense.crowd.multimesh.visible_instance_count, 1, "só quem está dentro de casa, perto e fora da vista")
	for _i in 40:
		actor.position.x += 0.1
		sense.step(DT)
	check(not sense.crowd.visible, "andar desfaz")
	_end()


func test_without_the_power_nobody_is_seen() -> void:
	_setup()
	host.api.effects = ["attribute.strength:3"]
	_person(2, Vector2i(7, 5))
	host.world_view.npcs.room.walls = {Vector2i(7, 5): 7}
	_air(0.0)
	_hold(20.0)
	check(sense.crowd == null, "nenhum desenho")
	eq(host.api.asked, 1, "e uma pergunta só")
	_end()


func test_the_reach_is_the_data_and_a_full_weakness_silences_it() -> void:
	eq(SenseView.reach_of({"powers": [{"effects": ["perception.see-through:30"]}, {"effects": ["perception.see-through:12"]}]}), 30.0, "vale o maior")
	eq(SenseView.reach_of({"powers": [{"effects": []}]}), 0.0, "sem o efeito, nada")
	eq(SenseView.reach_of({"powers": [{"effects": ["perception.see-through:30"]}, {"effects": [], "refusal": "conflict: powerId: 'x' enfraquece Ana"}]}), 0.0, "calado pelo que o enfraquece")
