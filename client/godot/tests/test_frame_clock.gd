extends "res://tests/test_base.gd"
## #794: os passos que medem FPS (`perf`, `fps`, `stress`) veem o quadro que passa de 133 ms. O Godot limita o
## `get_process_delta_time()` a 8 passos de física: com ele, um jogo a 4 FPS aparecia como 7,5, e a queda passava como "sem diferença".
## Os passos rodam de verdade, e o teste lê a linha impressa, a mesma que o `scripts/client-stress.sh` lê.

const DevSteps := preload("res://Scenes/dev_steps.gd")
const FRAME_MS := 250


class Printed extends Logger:
	var lines: Array[String] = []

	func _log_message(message: String, _error: bool) -> void:
		lines.append(message)


## Um jogo de mentira em que cada quadro custa `frame_ms` de script (250: 4 FPS) e montar a multidão custa `mount_ms`.
func _slow_app(frame_ms: int, mount_ms: int) -> Node:
	var script := GDScript.new()
	script.source_code = """extends Node
class People:
	signal npc_changed(id, from, to, action)
	var npcs := {}
	var kind := "City"
class View:
	func _rebuild_npcs() -> void:
		OS.delay_msec(%d)
var banner = null
var store := People.new()
var world_view := View.new()
func _process(_delta: float) -> void:
	OS.delay_msec(%d)
""" % [mount_ms, frame_ms]
	script.reload()
	var app := Node.new()
	app.set_script(script)
	return app


## A linha que o passo imprime, a que começa por `prefix`.
func _line_of(step: String, prefix: String, frame_ms: int = FRAME_MS, mount_ms: int = 0) -> String:
	var printed := Printed.new()
	var app := _slow_app(frame_ms, mount_ms)
	tree.root.add_child(app)
	await tree.process_frame
	OS.add_logger(printed)
	await DevSteps.run(app, [step])
	OS.remove_logger(printed)
	app.free()
	for line in printed.lines:
		if line.begins_with(prefix):
			return line.strip_edges()
	return ""


func _number(line: String, key: String) -> float:
	for part in line.split(" "):
		if part.begins_with(key + "="):
			return float(part.get_slice("=", 1))
	return -1.0


## Quadros de 250 ms dão no máximo 4 FPS (máquina ocupada só deixa mais lento); pelo delta do motor dariam 7,5 ou mais.
func _sees_the_slow_frames(line: String, fps: float, worst_ms: float) -> void:
	check(fps > 0.0 and fps <= 4.0, "a média é a do relógio, até 4 FPS: " + line)
	check(worst_ms >= FRAME_MS, "o pior quadro não é cortado em 133 ms: " + line)


func test_perf_measures_frames_longer_than_the_engine_delta() -> void:
	var line := await _line_of("perf:1,lenta", "perf[lenta]: ")
	_sees_the_slow_frames(line, _number(line, "avg_fps"), _number(line, "worst_ms"))
	check(_number(line, "p1_fps") > 0.0 and _number(line, "p1_fps") <= 4.0, "o p1 também: " + line)
	eq(_number(line, "hitch100"), _number(line, "frames"), "todo quadro passa de 100 ms")


func test_fps_measures_frames_longer_than_the_engine_delta() -> void:
	var line := await _line_of("fps:1", "fps: ")
	_sees_the_slow_frames(line, float(line.get_slice(" ", 1)), _number(line, "pior_quadro_ms"))


func test_stress_measures_frames_longer_than_the_engine_delta() -> void:
	var line := await _line_of("stress:3", "perf[stress]: ")
	_sees_the_slow_frames(line, _number(line, "avg_fps"), _number(line, "worst_ms"))


## A multidão que leva 1,5 s para montar não derruba a média nem some: sai em `montagem_ms`.
func test_mounting_the_crowd_is_reported_apart_from_the_frames() -> void:
	var line := await _line_of("stress:3", "perf[stress]: ", 5, 1500)
	check(_number(line, "montagem_ms") >= 1500.0, "a montagem é dita: " + line)
	check(_number(line, "worst_ms") > 0.0 and _number(line, "worst_ms") < 1500.0, "e não é um quadro da medida: " + line)
