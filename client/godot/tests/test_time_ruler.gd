extends "res://tests/test_base.gd"
## #535 (AD-391): o tempo fala a mesma língua em todo modo. O observador, o jogador da Vila e o do Sandbox têm as mesmas teclas e os mesmos
## rótulos (a régua vem do motor: `speeds` e o pulo, "Pular"); "1×" é tempo real nos três; e o aviso de tempo real aparece uma vez por mundo,
## guardado nas preferências desta máquina.

const T := preload("res://tests/test_inspector.gd")
const Panels := preload("res://Scenes/panels.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const TimeRuler := preload("res://Scenes/time_ruler.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const RULER := [1, 3, 10, 60, 300] ## a régua que o motor declara para todo mundo (TimeRules.DefaultSpeeds), a mesma do sandbox
const SETTINGS := "user://test_535_settings.cfg"

## O que o motor responde em cada modo (forma de `/simulation/status` e de `/players/{id}/time`).
const OBSERVER := {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 5 * 3600000, "tickDeltaMs": 3600000, "year": 0, "rhythm": "Fast",
	"loopTicksPerSecond": 1.0, "timeScale": 1.0, "speeds": RULER, "speed": -1, "skipHoursPerSecond": 8.0, "playerSpeed": 1}
const VILLAGE := {"rhythm": "RealTime", "tickDeltaMs": 50, "timeScale": 1.0, "playersPresent": 1, "canSkip": true, "skipping": false,
	"sleeping": false, "speed": 1, "maxSpeed": 300, "speeds": RULER, "walkMaxSpeed": 10, "skipHoursPerSecond": 8.0}
const SANDBOX := {"rhythm": "RealTime", "tickDeltaMs": 50, "timeScale": 1.0, "playersPresent": 1, "canSkip": true, "skipping": false,
	"sleeping": false, "speed": 1, "maxSpeed": 300, "speeds": [1, 3, 10, 60, 300], "walkMaxSpeed": 10, "skipHoursPerSecond": 8.0}


func _observer_panel(transport) -> Node:
	transport.on("GET /simulation/status", {"status": 200, "body": OBSERVER})
	transport.on("POST /simulation/", {"status": 200, "body": {}})
	var panel := Panels.ClockPanel.new()
	var api := ApiClient.new(transport)
	api.validate_shapes = false
	panel.api = api
	tree.root.add_child(panel)
	await panel.refresh()
	return panel


func _key(code: int) -> InputEventKey:
	var key := InputEventKey.new()
	key.keycode = code
	key.pressed = true
	return key


func test_the_observer_the_village_and_the_sandbox_have_the_same_keys_and_labels() -> void:
	var transport := FakeTransport.new()
	var panel = await _observer_panel(transport)
	var watched: Array = []
	for i in panel.speed_picker.item_count:
		watched.append(panel.speed_picker.get_item_text(i))
	var village := PlayerFrame.new()
	village.set_speed(VILLAGE)
	var sandbox := PlayerFrame.new()
	sandbox.set_speed(SANDBOX)
	var labels := func(frame) -> Array: return frame.speed_values.slice(1).map(func(v): return frame.speed_text(int(v)))

	eq(watched, ["1×", "3×", "10×", "60×", "300×", "Pular"] as Array, "o observador mostra a régua do motor, com o pulo")
	eq(labels.call(village), watched, "o jogador da Vila tem os mesmos rótulos")
	eq(labels.call(sandbox), watched, "e o do Sandbox também")
	for digit in range(1, watched.size() + 1):
		eq([village.speed_for_key(digit), sandbox.speed_for_key(digit)], [panel.rungs[digit - 1], panel.rungs[digit - 1]], "a tecla %d pede o mesmo degrau nos três" % digit)

	panel._unhandled_key_input(_key(KEY_1))
	panel._unhandled_key_input(_key(KEY_6))
	for i in 6:
		await tree.process_frame
	var asked: Array = transport.bodies.get("POST /simulation/observer-speed", []).map(func(b): return int(b.speed))
	eq(asked, [1, -1], "no observador a tecla 1 pede 1× e a 6 o pulo, ao motor")
	village.free()
	sandbox.free()
	panel.queue_free()


## #1466: os ritmos longos que o motor declara entram depois do pulo, com o nome dele, e a barra diz quanto o mundo anda de fato.
func test_the_long_paces_of_the_engine_follow_the_skip_and_the_panel_tells_the_achieved_speed() -> void:
	var transport := FakeTransport.new()
	var panel = await _observer_panel(transport)
	check(not panel.pace_label.visible, "fora de um ritmo longo não há velocidade conseguida")
	var paces := [{"rung": -2, "label": "1 dia/s", "hoursPerSecond": 24.0}, {"rung": -3, "label": "1 semana/s", "hoursPerSecond": 168.0},
		{"rung": -4, "label": "1 mês/s", "hoursPerSecond": 720.0}, {"rung": -5, "label": "1 ano/s", "hoursPerSecond": 8640.0}, {"rung": -6, "label": "Máximo", "hoursPerSecond": null}]
	transport.on("GET /simulation/status", {"status": 200, "body": OBSERVER.merged({"rhythm": "Accelerated", "longPaces": paces, "speed": -5, "achievedHoursPerSecond": 612.0}, true)})
	await panel.refresh()
	eq(range(5, 11).map(func(i): return panel.speed_picker.get_item_text(i)), ["Pular", "1 dia/s", "1 semana/s", "1 mês/s", "1 ano/s", "Máximo"] as Array, "os degraus longos vêm depois do pulo")
	eq(panel.speed_picker.selected, 9, "o degrau em vigor fica marcado")
	eq(panel.pace_label.text, "26 dias/s", "a barra diz o conseguido, não o ano por segundo pedido")
	var tip: String = panel.speed_picker.get_item_tooltip(9)
	check("360 dias de jogo por segundo" in tip and "agora: 26 dias/s" in tip and "(F11)" in tip, tip)
	check("(F8)" in panel.speed_picker.get_item_tooltip(6) and not "agora" in panel.speed_picker.get_item_tooltip(6), panel.speed_picker.get_item_tooltip(6))
	panel.choose(-6)
	for i in 6:
		await tree.process_frame
	eq(int(transport.bodies["POST /simulation/observer-speed"][-1].speed), -6, "escolher pede o degrau ao motor")
	transport.bodies.erase("POST /simulation/observer-speed")
	for i in 5: # #1452: F8 a F12
		panel._unhandled_key_input(_key(KEY_F8 + i))
		for f in 4:
			await tree.process_frame
	eq(transport.bodies["POST /simulation/observer-speed"].map(func(b): return int(b.speed)), [-2, -3, -4, -5, -6], "cada ritmo longo tem a sua tecla F")
	var help := TimeRuler.keys_text(panel.status)
	check(help.begins_with("F1 pausa · F2: 1×") and "F7: pular\nF8: 1 dia/s" in help and help.ends_with("F12: Máximo"), "a ajuda diz as mesmas teclas: %s" % help)
	check("(F1)" in TimeRuler.tooltip(0, 0, panel.status), "e a dica da pausa também")
	panel.queue_free()


func test_one_times_is_real_time_in_every_mode_and_the_rate_comes_from_the_engine() -> void:
	var panel = await _observer_panel(FakeTransport.new())
	var frame := PlayerFrame.new()
	frame.set_speed(VILLAGE)
	var watched: String = panel.speed_picker.get_item_tooltip(0)
	var played: String = frame.speed_entries()[1].tip
	check("1 s de jogo por segundo" in watched and "tempo real" in watched, "observador: %s" % watched)
	eq(played, watched, "o 1× do jogador diz o mesmo")
	check("5 min de jogo por segundo" in frame.speed_entries()[5].tip, frame.speed_entries()[5].tip)
	check("1 h de jogo por segundo" in panel.speed_picker.get_item_tooltip(5), "o ritmo ocioso do motor (1 h por tick, 1 tick/s): %s" % panel.speed_picker.get_item_tooltip(5))
	check("8 h de jogo por segundo" in frame.speed_entries()[6].tip, "o pulo do jogador corre o que o motor diz: %s" % frame.speed_entries()[6].tip)
	eq(TimeRuler.rate_text(1, {"timeScale": 12.0}), "12 s", "um mundo em escala 12: 1× são 12 s de jogo por segundo, nos dois modos")
	frame.free()
	panel.queue_free()


func test_the_skip_rung_accelerates_and_any_other_rung_ends_the_skip() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("GET /players/p-1/time", {"status": 200, "body": VILLAGE})
	transport.on("POST /players/p-1/accelerate", {"status": 200, "body": VILLAGE.merged({"skipping": true, "rhythm": "Accelerated"}, true)})
	transport.on("POST /players/p-1/wake", {"status": 200, "body": VILLAGE})
	transport.on("POST /players/p-1/speed", {"status": 200, "body": VILLAGE.merged({"speed": 3}, true)})
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.frame = PlayerFrame.new()
	tree.root.add_child(hud)
	tree.root.add_child(hud.frame)
	await hud.incarnate(7, "Ana")
	hud.apply_time(VILLAGE)

	await hud.set_speed(TimeRuler.SKIP)
	eq(transport.count_calls("POST /players/p-1/accelerate"), 1, "o Pular pede o pulo ao motor")
	eq(hud.frame.speed_entries()[6].on, true, "e fica marcado enquanto o tempo pula")
	await hud.set_speed(3)
	eq([transport.count_calls("POST /players/p-1/wake"), transport.count_calls("POST /players/p-1/speed")], [1, 1], "um número encerra o pulo e pede a velocidade")
	eq(hud.frame.speed_entries()[2].on, true, "o 3× fica marcado")
	hud.frame.queue_free()
	hud.queue_free()


func test_the_real_time_notice_shows_once_per_world_even_after_a_restart() -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS))
	var app = await T.make_app(tree, T.transport())
	app.player_hud.settings = GameSettings.load_from(SETTINGS)
	app.player_hud.world_key = "Vila"
	var notices := func() -> int: return app.toasts.history.filter(func(t) -> bool: return "tempo real" in String(t)).size()
	var enter := func() -> void:
		app._take_body(7)
		app.toasts.dismiss("Agora o tempo corre") # o aviso já saiu da tela quando a pessoa sai e entra de novo

	enter.call()
	enter.call()
	eq(notices.call(), 1, "entrar de novo no mesmo mundo não repete o aviso")
	app.player_hud.settings = GameSettings.load_from(SETTINGS) # o jogo fechou e abriu de novo
	enter.call()
	eq(notices.call(), 1, "nem depois de reabrir o jogo (fica em settings.cfg)")
	app.player_hud.world_key = "Sandbox"
	enter.call()
	eq(notices.call(), 2, "outro mundo avisa uma vez")
	app.queue_free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS))


func test_while_skipping_the_player_clock_says_so_and_day_and_hour_come_from_the_same_clock() -> void:
	var App := preload("res://Scenes/app.gd")
	eq(App.speed_suffix({"isPaused": false, "playerSpeed": 300, "speed": TimeRuler.SKIP}), "  ·  pulando", "no pulo não fica \"300×\" no relógio")
	eq(App.speed_suffix({"isPaused": false, "playerSpeed": 300, "speed": 300}), "  ·  300×", "fora do pulo, a velocidade")
	var cycle := preload("res://Scenes/day_cycle.gd").new()
	eq(int(cycle.shown_date(22.0).day), 1, "antes da 1ª leitura, o dia do status")
	cycle.sync(22.0, 8.0, false)
	cycle.advance(0.75) # o pulo corre 8 h/s: o relógio suavizado já passou da meia-noite antes do próximo status
	eq(cycle.clock_text().left(2), "04", "a hora já é do dia seguinte")
	eq(int(cycle.shown_date(22.0).day), 2, "e o dia também (era \"Dia 1 · 03:06\")")
	cycle.free()
