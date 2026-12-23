extends "res://tests/test_base.gd"
## #828: a medida da casa tem de provar que é da casa. O cenário media o mapa do mundo e dizia "casa aberta": aqui a linha do `perf` diz
## em que prédio o corpo está, a linha `casa:` diz a cena, e o `useverb` que não acontece sai como falha (o client-stress.sh lê as três).

const DevSteps := preload("res://Scenes/dev_steps.gd")
const HouseScene := preload("res://Scenes/dev/house_scene.gd")


class Printed extends Logger:
	var lines: Array[String] = []

	func _log_message(message: String, _error: bool) -> void:
		lines.append(message.strip_edges())


class Busy:
	var action := ""
	var phase := ""
	var label := "Tomar banho"

	func active() -> bool:
		return action != ""


## O corpo de mentira: `reply` é o que o motor responde ao uso.
class Hud:
	signal acted(verb: String)
	signal warning(text: String)
	var is_active := true
	var building_id := 4
	var npc_name := "Marina Alves"
	var fine := Vector2(8.5, 9.5)
	var busy := Busy.new()
	var reply := "ok"
	var asked := 0

	func _reach_entries() -> Array:
		return [{"verb": "menu", "text": "Chuveiro ▸"}]

	func use_entries(_entry: Dictionary, _is_busy: bool) -> Array:
		return [{"verb": "use:bath", "text": "Tomar banho · 2 min"}]

	func interact(entry: Dictionary) -> void:
		asked += 1
		if reply == "ok":
			acted.emit(String(entry.verb))
			warning.emit("Banho tomado") # o aviso de sucesso não é recusa
		elif reply != "":
			warning.emit(reply)


class Stage:
	var active := true


class People:
	var kind := "City"
	var interior := {"building": 4}
	var npcs := {12: {"cell": Vector2i(14, 7)}, 3: {"cell": Vector2i(8, 9)}}


class Clock:
	var status := {"atMs": 25200050.0}


class App extends Node:
	var player_hud := Hud.new()
	var stage := Stage.new()
	var store := People.new()
	var clock_panel := Clock.new()


func _lines_of(app: Node, step: String) -> Array[String]:
	var printed := Printed.new()
	OS.add_logger(printed)
	await DevSteps.run(app, [step])
	OS.remove_logger(printed)
	return printed.lines


func _perf_line(app: Node) -> String:
	var times: Array[float] = [0.01, 0.01]
	return DevSteps.perf_line(times, 1.0, 1.0, app)


func test_the_perf_line_says_in_which_building_the_body_is() -> void:
	var app := App.new()
	check(_perf_line(app).ends_with(" dentro=4"), "dentro da casa: " + _perf_line(app))
	app.player_hud.is_active = false
	check(_perf_line(app).ends_with(" dentro=-1"), "o motor recusou a posse: fora")
	app.player_hud.is_active = true
	app.player_hud.building_id = -1
	check(_perf_line(app).ends_with(" dentro=-1"), "o corpo na rua: fora")
	app.player_hud.building_id = 4
	app.store.interior = {}
	check(_perf_line(app).ends_with(" dentro=-1"), "a planta ainda não chegou: fora")
	app.store.interior = {"building": 4}
	app.stage.active = false
	check(_perf_line(app).ends_with(" dentro=-1"), "a casa não está em foco: fora")
	app.free()


func test_the_scene_line_is_the_same_for_the_same_scene_and_shows_who_moved() -> void:
	var app := App.new()
	var first := HouseScene.line(app)
	eq(first, "casa: corpo=Marina_Alves prédio=4 em=8,9 relogio=07:00:00 gente=3@8,9|12@14,7", "quem, onde e a que horas")
	app.clock_panel.status.atMs = 25209000.0
	check("relogio=07:00:09" in HouseScene.line(app), "o relógio do motor andou 9 s")
	app.clock_panel.status.atMs = 25200000.0
	app.store.npcs[12].cell = Vector2i(14, 8)
	check(HouseScene.line(app) != first, "alguém noutro lugar é outra cena")
	app.store.npcs = {}
	check(HouseScene.line(app).begins_with("casa: FALHOU"), "ninguém na cena não é cena: " + HouseScene.line(app))
	app.player_hud.is_active = false
	check(HouseScene.line(app).begins_with("casa: FALHOU"), "sem corpo não há cena: " + HouseScene.line(app))
	app.free()


func test_a_use_that_does_not_happen_is_printed_as_a_failure() -> void:
	var app := App.new()
	tree.root.add_child(app)
	var lines := await _lines_of(app, "useverb:Chuveiro|Tomar banho")
	eq(lines.any(func(l: String): return l.begins_with("useverb: FALHOU")), false, "o motor aceitou: " + str(lines))
	eq(app.player_hud.asked, 1, "e o pedido foi feito uma vez")
	lines = await _lines_of(app, "useverb:Piscina|Nadar")
	check(lines.any(func(l: String): return l.begins_with("useverb: FALHOU Piscina|Nadar")), "não há piscina: " + str(lines))
	app.player_hud.reply = "Mundo pausado."
	lines = await _lines_of(app, "useverb:Chuveiro|Tomar banho")
	check(lines.any(func(l: String): return l.begins_with("useverb: FALHOU") and l.ends_with("Mundo pausado.")), "a recusa do motor, com o motivo: " + str(lines))
	app.player_hud.reply = ""
	lines = await _lines_of(app, "useverb:Chuveiro|Tomar banho")
	check(lines.any(func(l: String): return l.begins_with("useverb: FALHOU")), "o corpo nem pediu (ocupado, solto): " + str(lines))
	app.free()


func test_the_measure_waits_for_the_body_to_reach_the_use() -> void:
	var app := App.new()
	tree.root.add_child(app)
	var busy: Busy = app.player_hud.busy
	busy.action = "use"
	busy.phase = "walk"
	var lines := await _lines_of(app, "usestart:0.3")
	check(lines.any(func(l: String): return l.begins_with("useverb: FALHOU") and "a caminho" in l), "ainda a caminho: não é o uso: " + str(lines))
	tree.create_timer(0.3).timeout.connect(func() -> void: busy.phase = "do")
	lines = await _lines_of(app, "usestart:20")
	check(lines.any(func(l: String): return l.begins_with("usestart: Tomar banho")), "chegou e começou: " + str(lines))
	app.free()
