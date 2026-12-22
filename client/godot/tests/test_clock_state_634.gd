extends "res://tests/test_base.gd"
## #634 (AD-413): um estado do relógio por vez. Em cada estado (janela aberta, roda aberta, pulo do tempo, tempo real, pausa do admin)
## no máximo um aviso de tempo na tela e exatamente um degrau da régua aceso, o que o estado diz. Na `main` a gravação mostrava
## "Tempo acelerado" com "pausado (menu aberto)" e o 1× aceso, e "pausado (janela aberta)" junto de "Agora o tempo corre em tempo real".

const T := preload("res://tests/test_inspector.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const TimeRuler := preload("res://Scenes/time_ruler.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const RULER := [1, 3, 10, 60, 300]
const VILLAGE := {"rhythm": "RealTime", "tickDeltaMs": 50, "timeScale": 1.0, "playersPresent": 1, "canSkip": true, "skipping": false,
	"sleeping": false, "speed": 1, "maxSpeed": 300, "speeds": RULER, "walkMaxSpeed": 10, "skipHoursPerSecond": 8.0}
const SKIP_NOTES := ["Tempo acelerado", "Dormindo", "Crescendo", "Pulando até"]


## Os avisos de tempo visíveis: a faixa de pausa da moldura, o aviso de pausa do admin e o aviso do pulo no HUD.
func _banners(hud, frame) -> Array:
	var shown: Array = []
	if frame.pause_band.visible:
		shown.append(frame.pause_label.text)
	if hud._pause.visible:
		shown.append(hud._pause.text)
	if hud._status.visible and SKIP_NOTES.any(func(n: String) -> bool: return hud.status_text.begins_with(n)):
		shown.append(hud.status_text)
	return shown


## Os degraus acesos, pelo rótulo ("II", "1×", "Pular").
func _lit(frame) -> Array:
	var lit: Array = []
	for i in frame.speed_buttons.size():
		if frame.speed_buttons[i].button_pressed:
			lit.append(TimeRuler.label(int(frame.speed_values[i])))
	return lit


func _hud(transport) -> PlayerHud:
	var hud := PlayerHud.new()
	hud.api = ApiClient.new(transport)
	hud.labels = ActionLabels.new()
	hud.player_id = "p-1"
	hud.frame = PlayerFrame.new()
	tree.root.add_child(hud)
	tree.root.add_child(hud.frame)
	return hud


func test_each_clock_state_shows_at_most_one_time_banner_and_lights_exactly_the_rung_it_means() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("GET /players/p-1/time", {"status": 200, "body": VILLAGE})
	transport.on("POST /players/p-1/accelerate", {"status": 200, "body": VILLAGE.merged({"skipping": true, "rhythm": "Accelerated"}, true)})
	var hud := _hud(transport)
	var frame = hud.frame
	var window := [false]
	hud.input_blocked = func() -> bool: return window[0]
	var open := func(wheel: bool) -> void: # o app: o modal abriu (a roda do E ou outra janela) e a moldura sabe
		frame.menu_panel.visible = wheel
		window[0] = true
		frame.blocked = true
	var close := func() -> void:
		frame.menu_panel.visible = false
		window[0] = false
		frame.blocked = false
	await hud.incarnate(7, "Ana")
	hud.apply_time(VILLAGE)

	eq(_banners(hud, frame), [], "tempo real: nenhum aviso de pausa")
	eq(_lit(frame), ["1×"], "tempo real: o 1× aceso")

	open.call(false)
	eq(_banners(hud, frame), ["⏸ Tempo pausado (janela aberta)"], "janela aberta: só a faixa de pausa")
	eq(_lit(frame), ["II"], "janela aberta: a pausa acesa, não o 1×")
	close.call()

	open.call(true)
	eq(_banners(hud, frame), ["⏸ Tempo pausado (menu aberto)"], "roda aberta: só a faixa de pausa")
	eq(_lit(frame), ["II"], "roda aberta: a pausa acesa")
	close.call()
	eq(_lit(frame), ["1×"], "fechou: o 1× volta")

	await hud.set_speed(TimeRuler.SKIP)
	eq(_banners(hud, frame), ["Tempo acelerado: você fica parado vendo o mundo."], "pulo: só o aviso do pulo")
	eq(_lit(frame), ["Pular"], "pulo: o Pular aceso")

	open.call(true) # o pulo segue no motor, mas a roda aberta segura o mundo
	eq(_banners(hud, frame), ["⏸ Tempo pausado (menu aberto)"], "pulo com a roda aberta: a faixa de pausa e não o \"Tempo acelerado\"")
	eq(_lit(frame), ["II"], "pulo com a roda aberta: a pausa acesa")
	close.call()
	eq(_banners(hud, frame), ["Tempo acelerado: você fica parado vendo o mundo."], "fechou com o pulo correndo: o aviso do pulo volta")

	hud.apply_time(VILLAGE) # o pulo acabou (a gravação: chegou e a roda abriu)
	open.call(true)
	eq(_banners(hud, frame), ["⏸ Tempo pausado (menu aberto)"], "o pulo acabou: o \"Tempo acelerado\" não fica com a roda aberta")
	eq(_lit(frame), ["II"], "e a pausa acesa, não o 1×")
	close.call()
	eq(_banners(hud, frame).filter(func(b: String) -> bool: return b.begins_with("Tempo acelerado")), [], "o aviso do pulo não volta depois")
	eq(_lit(frame), ["1×"], "tempo real de novo")

	hud.set_paused(true, "O admin pausou o mundo")
	open.call(false)
	eq(_banners(hud, frame).size(), 1, "pausa do admin com uma janela aberta: um aviso só (%s)" % [_banners(hud, frame)])
	check(hud._pause.visible, "o aviso do admin diz quem pausou")
	eq(_lit(frame), ["II"], "pausa do admin: a pausa acesa")
	close.call()
	hud.set_paused(false)
	eq(_lit(frame), ["1×"], "o admin soltou: o 1× volta")
	hud.frame.queue_free()
	hud.queue_free()


func test_clicking_the_lit_rung_with_a_window_open_keeps_one_rung_lit_and_says_when_time_comes_back() -> void:
	var transport := FakeTransport.new()
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("GET /players/p-1/time", {"status": 200, "body": VILLAGE})
	var hud := _hud(transport)
	var frame = hud.frame
	var said: Array = []
	hud.warning.connect(func(text: String): said.append(text))
	hud.input_blocked = func() -> bool: return true
	await hud.incarnate(7, "Ana")
	hud.apply_time(VILLAGE)
	frame.blocked = true
	frame.speed_chosen.connect(func(speed: int): hud.set_speed(speed))
	frame.speed_buttons[1].set_pressed_no_signal(true) # o clique no 1× (botão alternado: o clique o marca antes do sinal)
	frame.speed_buttons[1].emit_signal("pressed")
	eq(_lit(frame), ["II"], "o clique não deixa dois acesos")
	eq(transport.count_calls("POST /players/p-1/speed"), 0, "nada a pedir ao motor: a velocidade já é 1×")
	check(said.any(func(t: String) -> bool: return "quando você a fechar" in t), "diz quando o tempo volta: %s" % [said])
	hud.frame.queue_free()
	hud.queue_free()


func test_the_real_time_notice_waits_for_the_time_to_run_and_never_sits_beside_the_pause_band() -> void:
	var app = await T.make_app(tree, T.transport())
	var realtime := func() -> Array: return app.toasts.visible_texts().filter(func(t) -> bool: return "tempo real" in String(t))
	app.modal.open("guia") # a 1ª posse abre o guia dos primeiros passos, que pausa o mundo
	app._take_body(7)
	check(app.player_frame.pause_band.visible, "o guia aberto pausa: a faixa aparece")
	eq(realtime.call(), [], "com o tempo pausado, o aviso de tempo real espera")
	app.modal.close("guia")
	eq(realtime.call().size(), 1, "fechou: o tempo corre e o aviso aparece")
	app.modal.open("conversa") # uma janela abre com o aviso ainda na tela
	eq(realtime.call(), [], "o aviso sai: a faixa de pausa não fica ao lado de \"tempo real\"")
	app.modal.close("conversa")
	eq(realtime.call().size(), 1, "e volta quando o tempo corre de novo")
	app.queue_free()


func test_the_player_clock_does_not_say_skipping_or_a_speed_beside_the_pause_band() -> void:
	var App := preload("res://Scenes/app.gd")
	var ClockState := preload("res://Scenes/clock_state.gd")
	var skipping := {"isPaused": false, "playerSpeed": 300, "speed": TimeRuler.SKIP}
	eq(App.player_suffix(skipping, ClockState.HELD), "", "janela aberta no pulo: o relógio não diz \"pulando\" (a faixa diz pausado)")
	eq(App.player_suffix(skipping, ClockState.SKIP), "  ·  pulando", "o pulo correndo: diz que pula")
	eq(App.player_suffix({"isPaused": false, "playerSpeed": 3, "speed": 3}, ClockState.HELD), "", "nem \"3×\" com a janela aberta")
	eq(App.player_suffix({"isPaused": false, "playerSpeed": 3, "speed": 3}, ClockState.RUNNING), "  ·  3×", "correndo, a velocidade")
