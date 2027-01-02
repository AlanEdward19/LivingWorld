extends "res://tests/test_base.gd"
## #1361: segurar corre como qualquer um; dois toques acendem o poder, e outros dois o apagam. E correr, com o clique, nunca vira golpe.

const RunIntent := preload("res://Scenes/speed/run_intent.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const Shortcuts := preload("res://Scenes/shortcuts.gd")
const Registry := preload("res://Store/entity_registry.gd")


func test_holding_runs_and_two_taps_ask_for_the_power() -> void:
	var run := RunIntent.new()
	run.press(1000, 300)
	run.poll(true)
	eq([run.on, run.full, run.asked()], [true, false, 0], "segurar: a corrida comum")
	run.release()
	eq(run.on, false)
	run.press(1200, 300)
	run.poll(true)
	eq([run.on, run.full, run.asked()], [true, true, RunIntent.START], "o segundo toque acende, abaixo da metade")
	check(run.hold(3), "a roda acelera")
	eq(run.asked(), 70)
	run.hold(-20)
	eq(run.asked(), 10, "sem parar de correr por poder")
	run.poll(false)
	eq([run.on, run.full], [true, true], "soltar a tecla não o apaga")
	run.quit()
	check(not run.hold(1), "sem o poder em uso a roda é da câmera")
	run.press(3000, 300)
	run.release()
	run.press(3301, 300)
	eq(run.full, false, "devagar demais são dois toques à parte")
	run.release()
	run.press(3400, 300)
	run.release()
	run.press(3500, 300)
	eq(run.full, true, "o terceiro toque seguido não o apaga: começa outra conta")


func test_two_taps_standing_still_wait_for_the_step() -> void:
	var run := RunIntent.new()
	run.press(1000, 300)
	run.release()
	run.press(1150, 300)
	for i in 5: # ainda parado, com a tecla apertada
		run.poll(true)
		run.drop()
	eq(run.asked(), RunIntent.START, "acende parado, em 40% do topo")
	run.release()
	run.poll(false)
	eq([run.on, run.full], [true, true], "aceso, não é preciso segurar nem andar")
	run.hold(3)
	run.press(2000, 300)
	run.release()
	eq(run.full, true, "um toque só não apaga")
	run.press(2150, 300)
	run.release()
	eq([run.on, run.full], [false, false], "dois toques apagam")
	run.press(3000, 300)
	run.release()
	run.press(3150, 300)
	eq(run.asked(), RunIntent.START, "e recomeça em 40%, não no último esforço")
	run.quit()
	eq(run.asked(), 0, "sem fôlego, apaga")
	run.release()
	run.press(6000, 300)
	run.release()
	run.press(6100, 300)
	run.release()
	run.heard(false, 6200)
	eq(run.full, true, "a resposta ainda vem")
	run.heard(false, 9000)
	eq([run.on, run.full], [false, false], "sem o poder, ninguém fica correndo sozinho")


func test_the_wheel_stops_at_the_limit_and_only_the_key_goes_past_it() -> void:
	var run := RunIntent.new()
	run.press(1000, 300)
	run.release()
	run.press(1150, 300)
	run.hold(6)
	run.hold(1)
	eq(run.asked(), 100, "mais um clique não força o corpo")
	run.hold(20)
	eq(run.asked(), 100, "nem muitos")
	run.force(true, 5.0)
	run.hold(1)
	eq(run.asked(), 130, "a tecla de concentrar, sim; e a roda no meio não a desfaz")
	run.hold(-1)
	run.force(false, 0.1)
	eq(run.asked(), 100, "solta a tecla, volta ao limite")
	run.hold(-1)
	eq(run.asked(), 90, "e para baixo a roda sempre vale")
	run.release()
	run.press(5000, 300)
	run.release()
	run.press(5100, 300)
	eq(run.asked(), 0, "dois toques de novo: apaga")


func test_toggling_needs_no_holding() -> void:
	var run := RunIntent.new()
	run.press(1000, 300, true)
	run.release(true)
	run.poll(false, true)
	eq([run.on, run.asked()], [true, 0], "um toque liga")
	run.press(5000, 300, true)
	run.release(true)
	eq(run.on, false, "outro desliga")
	run.press(9000, 300, true)
	run.release(true)
	run.press(9200, 300, true)
	run.release(true)
	run.poll(false, true)
	eq([run.on, run.full], [true, true], "dois seguidos: o poder, sem segurar")
	run.drop(true)
	eq([run.on, run.full], [true, true], "#1456: parar não desliga a supervelocidade")
	run.press(12000, 300, true)
	run.release(true)
	run.press(12200, 300, true)
	run.release(true)
	eq([run.on, run.full], [false, false], "outros dois desligam")
	run.press(16000, 300, true)
	run.release(true)
	run.drop(true)
	eq(run.on, false, "a corrida comum, parar desarma")


func test_holding_the_focus_key_goes_past_the_limit_and_letting_go_comes_back() -> void:
	var run := RunIntent.new()
	run.force(true, 1.0)
	eq(run.asked(), 0, "sem a supervelocidade não há o que forçar")
	run.press(1000, 300)
	run.release()
	run.press(1150, 300)
	run.hold(5)
	run.force(true, 1.0)
	eq(run.asked(), 90, "abaixo do limite a tecla é só a do poder")
	run.hold(1)
	run.force(true, 0.4)
	eq(run.asked(), 110, "aos poucos")
	run.force(true, 5.0)
	eq(run.asked(), 130, "até onde ele dá")
	run.force(false, 0.1)
	eq(run.asked(), 100, "soltou: volta ao limite")


class FakeHud extends PlayerHud:
	var hits: Array = []
	func strike(target: int) -> void:
		hits.append(target)
	func block() -> void:
		pass


class FakeSelection extends RefCounted:
	var hit := {}
	func hit_at(_at: Vector2) -> Dictionary:
		return hit


class FakeApp extends RefCounted:
	const Registry := preload("res://Store/entity_registry.gd")
	var player_hud
	var player_frame = null
	var selection := FakeSelection.new()


func test_a_click_while_running_never_hits_who_passes_by() -> void:
	var app := FakeApp.new()
	var hud := FakeHud.new()
	tree.root.add_child(hud)
	hud.is_active = true
	hud.rpg = true
	hud.npc_id = 1
	app.player_hud = hud
	app.selection.hit = {"kind": Registry.PERSON, "id": 9}
	for taps in 2:
		hud.run.press(1000 + taps * 100, 300)
		hud.run.poll(true)
		Shortcuts.click(app, Vector2.ZERO)
		hud.run.release()
	eq(hud.hits, [], "correndo, comum ou por poder, o clique não golpeia")
	hud._foes[8] = Time.get_ticks_msec()
	Shortcuts.click(app, Vector2.ZERO)
	eq(hud.hits, [], "nem no meio de uma briga com outro")
	hud._raise_guard()
	Shortcuts.click(app, Vector2.ZERO)
	eq(hud.hits, [9], "com a guarda erguida, golpeia")
	hud._block_held = false
	app.selection.hit = {"kind": Registry.PERSON, "id": 8}
	Shortcuts.click(app, Vector2.ZERO)
	eq(hud.hits, [9, 8], "quem está na briga, só com o clique")
	hud._block_held = true
	app.selection.hit = {"kind": Registry.OBJECT, "id": 3}
	Shortcuts.click(app, Vector2.ZERO)
	eq(hud.hits.size(), 2, "numa coisa, nada")
	hud.free()


func test_the_pad_walks_runs_guards_and_holds_the_pace() -> void:
	var hud := FakeHud.new()
	tree.root.add_child(hud)
	hud.is_active = true
	hud.rpg = true
	hud.run_ceiling = 0.5
	var stick := InputEventJoypadMotion.new()
	stick.axis = JOY_AXIS_LEFT_Y
	stick.axis_value = -1.0
	hud.pad.input(stick, hud)
	eq(hud.pad.walk, Vector2(0, -1), "o esquerdo anda")
	var l3 := InputEventJoypadButton.new()
	l3.button_index = JOY_BUTTON_LEFT_STICK
	for down in [true, false, true]:
		l3.pressed = down
		hud._body_input(l3) # #1308: o botão segue o caminho da tecla
	eq([hud.pad.runs, hud.run.asked()], [true, RunIntent.START], "dois toques em L3")
	var pace := InputEventJoypadButton.new()
	pace.button_index = JOY_BUTTON_DPAD_DOWN
	pace.pressed = true
	check(hud.pad.input(pace, hud), "o direcional segura o ritmo")
	eq(hud.run.asked(), RunIntent.START - 10)
	var trigger := InputEventJoypadMotion.new()
	trigger.axis = JOY_AXIS_TRIGGER_LEFT
	trigger.axis_value = 1.0
	hud.pad.input(trigger, hud)
	eq(hud._block_held, true, "o gatilho esquerdo ergue a guarda")
	trigger.axis_value = 0.0
	hud.pad.input(trigger, hud)
	eq(hud._block_held, false)
	var struck := [0]
	hud.strike_wanted.connect(func(): struck[0] += 1)
	trigger.axis = JOY_AXIS_TRIGGER_RIGHT
	for value in [0.6, 1.0, 0.0]:
		trigger.axis_value = value
		hud.pad.input(trigger, hud)
	eq(struck[0], 1, "o direito golpeia uma vez por puxão")
	hud.free()
