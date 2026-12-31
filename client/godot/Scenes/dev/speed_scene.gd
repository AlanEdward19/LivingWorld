extends RefCounted
## #1164: a cena de quem corre muito, sem motor: um campo com chuva, gente andando e um muro, e a escala do mundo que o motor diria. Serve ao teste
## (`test_speed_feel_1164.gd`) e às fotos (`speed_shots.gd`).

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Weather := preload("res://Scenes/render/weather_renderer.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Feel := preload("res://Scenes/speed/speed_feel.gd")
const Streaks := preload("res://Scenes/speed/speed_streaks.gd")

const IDLE := 5 ## a ação «parado» do motor


class World extends Node3D:
	var npc_nodes := {}
	var npcs = null
	var weather = null
	var terrain := {"water": null}


class Hud extends RefCounted:
	var npc_id := 1
	var is_active := true
	var run_mps := 0.0
	var run_fed := 1.0
	var run_held := ""
	var run_grip := 1.0
	var run_skid := 0.0
	var run_ceiling := 0.0
	var run_left_s := INF
	var run_breath := -1.0
	var run := preload("res://Scenes/speed/run_intent.gd").new()
	var world_scale := 1.0
	var scale_heard := Callable()
	var snares_heard := Callable()
	var quick := 1.0 ## 2 ou 3: a velocidade do relógio de quem joga

	var halted := false

	func clock_stopped() -> bool:
		return halted

	func clock_pace() -> float:
		return quick


class Npcs extends RefCounted:
	var streaks = null
	var streaks_wanted := Callable()


class Rig extends RefCounted:
	var view_yaw := 0.0
	var speed_fov := 0.0
	var speed_lean := 0.0


var world_view := World.new()
var player_hud := Hud.new()
var rig := Rig.new()
var settings := GameSettings.new()
var feedback = null
var clock_panel = null
var speed_feel = null
var look = null ## #1361: a aparência do poder de quem corre


func build(tree: SceneTree, rain := "heavy") -> void:
	tree.root.add_child(world_view)
	world_view.npcs = Npcs.new()
	world_view.weather = Weather.new()
	world_view.add_child(world_view.weather)
	world_view.weather.apply({"precipitation": "rain" if rain != "" else "none", "intensity": rain})
	if AudioServer.get_bus_index("SFX") < 0:
		AudioServer.add_bus()
		AudioServer.set_bus_name(AudioServer.bus_count - 1, "SFX")
	Feel.attach(self)


func add(id: int, at: Vector2) -> Node3D:
	var actor := NpcActor.new()
	world_view.add_child(actor)
	actor.setup(id, Vector2i(at.floor()), IDLE, ActionLabels.new(), {})
	actor.apply_observable({"stage": "Adult", "age": 30, "sex": "Female" if id % 2 == 0 else "Male", "height_cm": 175})
	actor.place(Vector3(at.x * Grid.CELL, 0, at.y * Grid.CELL))
	actor.set_detail(true)
	world_view.npc_nodes[id] = actor
	return actor


## Um quadro da corrida: `mps` de mundo no rumo `way`, com o mundo a `scale`.
func run(way: Vector2, mps: float, scale: float, dt := 1.0 / 60.0) -> void:
	var actor = world_view.npc_nodes[1]
	player_hud.run_mps = mps if mps > 6.0 else 0.0
	Feel.heard(self, scale)
	if speed_feel == null and Feel.wanted(self):
		speed_feel = Feel.new(self)
	if speed_feel != null:
		speed_feel.look = look
	var share: float = speed_feel.share if speed_feel != null else 1.0
	actor.driven = true # como no jogo: o corpo vai pela posição fina, e as pernas pela velocidade desenhada
	actor.running = player_hud.run_mps > 0.0 and way != Vector2.ZERO
	if way != Vector2.ZERO:
		actor.set_fine(Vector2(actor.position.x, actor.position.z) / Grid.CELL + way * Grid.units(mps) / Grid.CELL * share * player_hud.quick * (0.0 if NpcActor.frozen or player_hud.halted else dt))
	if speed_feel != null:
		speed_feel.step(dt)
	for id in world_view.npc_nodes:
		world_view.npc_nodes[id].advance(dt)
	var gusts := world_view.get_node_or_null("SpeedGusts")
	if gusts != null: # aqui o quadro dura `dt`, não o que a máquina levou
		gusts.set_process(false)
		gusts.step(dt * NpcActor.world_share)


func free_all() -> void:
	Feel.detach(self)
	NpcActor.world_share = 1.0
	world_view.queue_free()
