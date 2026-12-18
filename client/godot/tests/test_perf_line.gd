extends "res://tests/test_base.gd"
## #528: a linha do passo `perf` (#527) é o que o `scripts/client-stress.sh` lê na vista da cidade e na casa: média, p1/p5, pior
## quadro, travadas e draw calls. A média esconde a travada; o p1 a mostra.

const DevSteps := preload("res://Scenes/dev_steps.gd")


func _fake_app() -> Node:
	var script := GDScript.new()
	script.source_code = "extends Node\nvar store = null\n"
	script.reload()
	var app := Node.new()
	app.set_script(script)
	return app


func _field(line: String, key: String) -> String:
	for part in line.split(" "):
		if part.begins_with(key + "="):
			return part.get_slice("=", 1)
	return ""


func test_the_average_hides_the_hitch_and_the_p1_shows_it() -> void:
	# 98 quadros de 10 ms e 2 de 100 ms: a média ainda passa de 84 FPS, mas o p1 (percentil 99 do tempo de quadro) é 10 FPS
	var times: Array[float] = []
	for i in 98:
		times.append(0.010)
	times.append(0.100)
	times.append(0.100)
	var app := _fake_app()
	var line := DevSteps.perf_line(times, 2345.0, 3000.0, app)
	app.free()
	eq(_field(line, "frames"), "100", line)
	eq(_field(line, "avg_fps"), "84.7", "média = quadros / tempo")
	eq(_field(line, "p1_fps"), "10.0", "p1 pelo 2º pior de 100 quadros")
	eq(_field(line, "p5_fps"), "100.0", "o p5 não chega às duas travadas")
	eq(_field(line, "worst_ms"), "100.0", "pior quadro")
	eq(_field(line, "draws"), "2345", "draw calls")
	eq(_field(line, "scope"), "?", "sem estado: escopo desconhecido")


func test_hitches_count_frames_above_33_50_and_100_ms() -> void:
	var times: Array[float] = [0.0167, 0.033, 0.034, 0.0505, 0.099, 0.101, 0.250]
	var app := _fake_app()
	var line := DevSteps.perf_line(times, 0.0, 0.0, app)
	app.free()
	eq(_field(line, "hitch33"), "5", "acima de 33 ms (abaixo de 30 FPS)")
	eq(_field(line, "hitch50"), "4", "acima de 50 ms")
	eq(_field(line, "hitch100"), "2", "acima de 100 ms")
	check(_field(line, "mem_mb").is_valid_int() and _field(line, "vmem_mb").is_valid_int(), "memória em MB: " + line)


func test_a_ten_percent_slower_frame_drops_the_p1_by_ten_percent() -> void:
	# o client-stress.sh reprova a queda de 10% no p1 (#528): a linha tem de enxergar essa queda
	var base: Array[float] = []
	var slow: Array[float] = []
	for i in 200:
		base.append(0.020 if i % 25 == 0 else 0.008)
		slow.append((0.020 if i % 25 == 0 else 0.008) / 0.9)
	var app := _fake_app()
	var before := float(_field(DevSteps.perf_line(base, 0.0, 0.0, app), "p1_fps"))
	var after := float(_field(DevSteps.perf_line(slow, 0.0, 0.0, app), "p1_fps"))
	app.free()
	check(absf(after / before - 0.9) < 0.01, "p1 %s -> %s" % [before, after])
