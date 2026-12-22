extends "res://tests/test_base.gd"
## #617: a velocidade do relatório da gravação com o mundo seguro pelo motor (a conversa). O ritmo medido do relógio vai a quase zero
## enquanto os bonecos ainda terminam o passo: dividir por ele dava 1 700–2 900 m/s em `vel_mps`.

const ReelSteps := preload("res://Scenes/dev/reel_steps.gd")
const Grid := preload("res://Scenes/grid.gd")
const FRAME := 1.0 / 30.0


class FakeClock extends RefCounted:
	var tick := 9.0
	var rate := 1.0 / 3600.0 # 1 s de mundo por s


class FakeNpcs extends RefCounted:
	var clock := FakeClock.new()
	var link_pairs: Array = []
	var nodes := {}


class FakeWorld extends RefCounted:
	var npcs := FakeNpcs.new()
	var npc_nodes := {}


class FakeApp extends Node:
	var world_view := FakeWorld.new()


var _app: FakeApp
var _watch: Node
var _body: Node3D


func _start() -> void:
	_app = FakeApp.new()
	tree.root.add_child(_app)
	_body = Node3D.new()
	_app.add_child(_body)
	_app.world_view.npc_nodes[7] = _body
	_watch = ReelSteps.Watch.new()
	_watch.app = _app
	_app.add_child(_watch)
	_watch.set_process(false) # os quadros são os do teste


## `frames` quadros com a pessoa a `mps` na tela e o mundo a `world_rate` s de mundo por s.
func _walk(frames: int, mps: float, world_rate: float) -> void:
	var clock = _app.world_view.npcs.clock
	clock.rate = world_rate / 3600.0
	for _i in frames:
		clock.tick += clock.rate * FRAME
		_body.position.x += mps * FRAME / Grid.cell_meters
		_watch._process(FRAME)


func test_a_world_held_by_the_engine_does_not_become_thousands_of_metres_per_second() -> void:
	_start()
	_walk(31, 1.5, 1.0)
	_walk(30, 1.5, 0.004) # a conversa: o motor parou, o ritmo medido caiu, o boneco segue na tela
	var report: String = _watch.report()
	check("vel_mps=1.50/1.50/1.50 vel_max_pessoa=7:1.50" in report, "só os quadros em que o mundo andou: " + report)
	eq(_watch.held_report(), "quadros=30/61 andando=1 vel_video_mps=1.50/1.50/1.50", "quem se mexeu com o mundo parado aparece na linha dele")
	_app.free()


func test_a_clock_that_goes_back_is_not_a_walking_speed() -> void:
	_start()
	_walk(10, 1.5, 1.0)
	_app.world_view.npcs.clock.tick -= 2.0 / 3600.0
	_walk(1, 45.0, 1.0) # o boneco volta uma célula junto com o relógio
	_walk(10, 1.5, 1.0)
	check("vel_mps=1.50/1.50/1.50" in _watch.report(), "o quadro da volta fica fora de vel_mps: " + _watch.report())
	eq(_watch.held_report(), "quadros=1/21 andando=1 vel_video_mps=45.00/45.00/45.00", "e aparece como quadro sem tempo de mundo")
	_app.free()


func test_real_time_and_fast_scenes_have_no_held_frames() -> void:
	_start()
	_walk(10, 1.5, 1.0)
	_walk(10, 84.0, 60.0) # Vila a 60×: 1,4 m/s de mundo
	eq(_watch.held_frames, 0, "o ritmo de sempre não conta")
	check("/1.50 vel_max_pessoa" in _watch.report() and "vel_mps=1.4" in _watch.report(), "m/s de mundo como antes: " + _watch.report())
	_app.free()
