extends "res://tests/test_base.gd"
## #924: com uma janela que segura o jogo aberta (pausa, ajuda, conversa, criador, loja, painéis do jogador), as teclas do corpo não valem:
## nem andar, nem correr, nem pular, nem golpe, guarda ou poder. Ao fechar, a tecla ainda apertada volta a valer, sem salto, e a que foi
## solta com a janela aberta não fica presa. O app é o de verdade; o motor é de mentira: anda o corpo pelo rumo mantido, para no `hold` e, na
## pausa do mundo (a que o menu de Pausa pede), recusa todo comando do corpo com 409.

const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")

const DT := 0.05 ## s de cada quadro do teste (o tick do motor)
const OPEN_FLOOR := 495 ## os 8 vizinhos livres na máscara de passos do motor
const BODY_COMMANDS := ["jump", "block", "dodge", "strike", "action"]


## O motor visto pelo canal do jogador: o último rumo anda o corpo a cada tick, menos com o mundo segurado ou pausado, e se apaga depois de
## 1 s de mundo sem comando (`PlayerRules.WalkIdleStop`).
class Motor:
	extends RefCounted
	const SPEED := 2.0 ## células/s
	var at := Vector2(20.5, 20.5)
	var heading := Vector2.ZERO
	var held := false
	var paused := false
	var idle := 0.0 ## s de mundo desde o último rumo aceito
	var applied := 0
	var last_walk := {}
	var seen: Array = [] ## nomes dos comandos recebidos

	func tick(delta: float) -> void:
		if held or paused:
			return
		idle += delta
		if idle <= 1.0:
			at += heading * SPEED * delta

	func answer(command: Dictionary) -> Dictionary:
		var name := String(command.command)
		seen.append("lower" if name == "block" and command.get("held") == false else name) # #1446: soltar também é um comando
		if paused and name != "hold":
			return {"seq": command.seq, "ok": false, "status": 409, "error": "conflict: mundo pausado pelo admin"} # o formato do canal
		var body: Dictionary = {"npcId": 7, "playerId": "p-1"}
		match name:
			"hold":
				held = bool(command.on)
				body = {"held": held}
			"walk":
				last_walk = command
				idle = 0.0
				heading = Vector2(int(command.dx), int(command.dy)).normalized()
				applied = int(command.get("wseq", 0))
				body.merge({"x": floori(at.x), "y": floori(at.y), "fx": at.x, "fy": at.y, "speedMps": SPEED * 1.5, "cellMeters": 1.5, "floor": 0, "seq": applied})
			"ground":
				var side := 2 * int(command.r) + 1
				var mask: Array = []
				mask.resize(side * side)
				mask.fill(OPEN_FLOOR)
				body = {"x": floori(at.x) - int(command.r), "y": floori(at.y) - int(command.r), "size": side, "floor": 0, "buildingId": null, "crowdLimit": 3, "mask": mask}
			"reach":
				body = {"offers": []}
		return {"seq": command.seq, "ok": true, "status": 200, "body": body}

	func status(_path: String) -> Dictionary:
		return {"status": 200, "body": {"isPaused": paused, "ticksPerSecond": 1.0, "atMs": 0, "tickDeltaMs": 3600000, "year": 0}}

	func pause(on: bool) -> Dictionary:
		paused = on
		return status("")

	func count(names: Array) -> int:
		return seen.filter(func(n): return n in names).size()


var _app
var _motor: Motor
var _now := 0


## #1361: golpe e guarda não têm tecla de fábrica; aqui, a de quem pôs uma.
func _enter() -> void:
	_motor = Motor.new()
	_now = 1000
	var transport := FakeTransport.new()
	transport.channel_replier = _motor.answer
	transport.on("POST /sessions", {"status": 200, "body": {"sessionToken": "tok", "playerId": "p-1"}})
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", _motor.status)
	transport.on("POST /simulation/pause", func(_path: String) -> Dictionary: return _motor.pause(true))
	transport.on("POST /simulation/resume", func(_path: String) -> Dictionary: return _motor.pause(false))
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	transport.on("GET /npcs/7", Fx.npc_inspect([]))
	_app = App.new()
	_app.player_id = "p-1"
	tree.root.add_child(_app)
	PlayPrefs.use(1.0, false, 1.0, {"block": KEY_X, "strike": KEY_H})
	await _app.start(transport, false)
	_app.clock_panel.set_control_enabled(true) # como no jogo local: quem joga tem o relógio, e o menu de Pausa pausa o mundo
	await _app.clock_panel.refresh()
	_app.player_hud.session_enabled = true
	var node := NpcActor.new()
	node.setup(7, Vector2i(20, 20), 0, _app.labels)
	_app.add_child(node)
	_app.world_view.npc_nodes[7] = node
	await _app.incarnate(7)
	var hud = _app.player_hud
	hud.set_process(false) # o teste faz o papel do quadro
	hud.clock = func() -> int: return _now
	hud.heading = func() -> Vector2: return Vector2(0, -1)
	hud.sync_pose()
	await _frames(20)
	check(hud.is_active and hud.rpg and not _app.modal.active, "preparo: no corpo, sem janela aberta")
	check(hud.fine.distance_to(_motor.at) < 0.01, "preparo: o corpo está onde o motor o tem (%s, %s)" % [hud.fine, _motor.at])


func _leave() -> void:
	for code in [KEY_W, KEY_D, KEY_X, KEY_SHIFT, KEY_SPACE, KEY_H, KEY_F2]:
		_key(code, false)
	PlayPrefs.reset()
	_app.queue_free()
	_app = null


## Anda `count` quadros; devolve o maior passo do corpo na tela num quadro só (células).
func _frames(count: int) -> float:
	var worst := 0.0
	for _i in count:
		_now += int(DT * 1000.0)
		_motor.tick(DT)
		var before: Vector2 = _app.player_hud.fine
		_app.player_hud._process(DT)
		await tree.process_frame
		worst = maxf(worst, before.distance_to(_app.player_hud.fine) if before != Vector2.INF else 0.0)
	return worst


func _key(code: int, down: bool) -> void:
	if Input.is_key_pressed(code) == down:
		return
	var event := InputEventKey.new()
	event.keycode = code
	event.physical_keycode = code
	event.pressed = down
	Input.parse_input_event(event)
	Input.flush_buffered_events()


## Toda janela que o app registra como popup do jogador (`AppUi._popups` e o modo comprar), pelo nome.
func _windows() -> Dictionary:
	var frame = _app.player_frame
	return {"pausa": _app.pause_menu, "ajuda": _app.first_steps.help, "conversa": _app.conversation, "criador": _app.creator, "loja": _app.buy_mode,
		"pessoa": frame.person, "aviso das teclas": _app.keys_notice, "roda de ações": frame.menu_panel, "guia": frame.guide, "volta": frame.return_panel}


func test_a_held_walk_key_stops_the_body_while_any_window_is_open_and_resumes_without_a_jerk() -> void:
	await _enter()
	var hud = _app.player_hud
	var windows := _windows()
	for name: String in windows:
		var window: Control = windows[name]
		_key(KEY_SHIFT, true)
		_key(KEY_W, true)
		var from: Vector2 = hud.fine
		await _frames(20)
		check(from.distance_to(hud.fine) > 1.5, "%s: preparo, W anda (%s)" % [name, from.distance_to(hud.fine)])

		window.visible = true
		check(_app.modal.active and _motor.held, "%s: aberta, segura o mundo" % name)
		from = hud.fine
		await _frames(40)
		check(from.distance_to(hud.fine) < 0.3, "%s: W já apertado não anda o corpo com ela aberta (andou %.2f células)" % [name, from.distance_to(hud.fine)])
		check(hud.fine.distance_to(_motor.at) < 0.02, "%s: o corpo fica onde o motor o tem (longe %.2f)" % [name, hud.fine.distance_to(_motor.at)])
		eq([int(_motor.last_walk.dx), int(_motor.last_walk.dy), _motor.last_walk.has("run")], [0, 0, false], "%s: o motor soube que parou" % name)
		from = hud.fine
		_key(KEY_W, false)
		_key(KEY_D, true)
		await _frames(20)
		check(from.distance_to(hud.fine) < 0.02, "%s: tecla apertada depois também não anda (andou %.2f)" % [name, from.distance_to(hud.fine)])
		_key(KEY_D, false)
		_key(KEY_W, true)
		await _frames(2)

		from = hud.fine
		window.visible = false
		check(not _app.modal.active and not _motor.held, "%s: fechada, o mundo anda" % name)
		var worst := await _frames(20)
		check(from.distance_to(hud.fine) > 1.5, "%s: fechada, o W ainda apertado volta a andar (%.2f)" % [name, from.distance_to(hud.fine)])
		check(worst < Motor.SPEED * DT * 1.5, "%s: e sem salto num quadro (pior %.3f células)" % [name, worst])
		_key(KEY_W, false)
		_key(KEY_SHIFT, false)
		await _frames(20)
	_leave()


## O menu de Pausa de verdade: abre pela mesma função do Esc e pausa o mundo, e o motor recusa até o "parei".
func test_the_real_pause_menu_leaves_the_body_where_the_engine_has_it_with_the_key_held_or_released() -> void:
	await _enter()
	var hud = _app.player_hud
	for held_at_close: bool in [true, false]:
		var name := "W segurado ao fechar" if held_at_close else "W solto na pausa"
		_key(KEY_W, true)
		await _frames(20)
		var from: Vector2 = hud.fine
		var engine_from: Vector2 = _motor.at
		await _app.pause_menu.open()
		check(_motor.paused, "%s: preparo, o menu pausou o mundo" % name)
		await _frames(100)
		check(from.distance_to(hud.fine) < 0.3, "%s: o corpo não anda na pausa (andou %.2f células)" % [name, from.distance_to(hud.fine)])
		if not held_at_close:
			_key(KEY_W, false)
			await _frames(5)
		from = hud.fine
		_app.pause_menu.close()
		await tree.process_frame
		check(not _motor.paused, "%s: preparo, fechar volta o tempo" % name)
		var worst := await _frames(30)
		check(worst < Motor.SPEED * DT * 1.5, "%s: ao fechar, nenhum salto (pior %.3f células num quadro)" % [name, worst])
		if held_at_close:
			check(from.distance_to(hud.fine) > 2.0, "%s: volta a andar (%.2f)" % [name, from.distance_to(hud.fine)])
			_key(KEY_W, false)
			await _frames(20)
		else:
			check(engine_from.distance_to(_motor.at) < 0.4, "%s: o motor não segue andando no rumo antigo (andou %.2f)" % [name, engine_from.distance_to(_motor.at)])
		check(hud.fine.distance_to(_motor.at) < 0.02, "%s: o corpo está onde o motor o tem (longe %.2f)" % [name, hud.fine.distance_to(_motor.at)])
	_leave()


## #942: o admin pausa o mundo sem janela nenhuma aberta e sem o cliente saber: a primeira recusa já para o corpo.
func test_an_admin_pause_without_a_window_stops_the_body_and_the_player_can_bring_the_time_back() -> void:
	await _enter()
	var hud = _app.player_hud
	var said: Array = []
	hud.warning.connect(func(text: String): said.append(text))
	_key(KEY_W, true)
	await _frames(20)
	var from: Vector2 = hud.fine
	_motor.pause(true)
	await _frames(100)
	check(not _app.modal.active, "preparo: nenhuma janela aberta")
	check(from.distance_to(hud.fine) < 0.3, "o corpo para com o mundo (andou %.2f células)" % from.distance_to(hud.fine))
	check(said.any(func(text: String): return "pausado" in text and "Aperte F2" in text), "diz o motivo e como voltar: %s" % [said])
	check(hud.paused and hud._pause.visible and "Aperte F2" in hud._pause.text, "e a faixa fica enquanto durar (%s)" % hud._pause.text)
	from = hud.fine
	for code in [KEY_W, KEY_D, KEY_W, KEY_D]: # trocar de rumo não faz o corpo andar aos poucos
		_key(code, not Input.is_key_pressed(code))
		await _frames(4)
	check(from.distance_to(hud.fine) < 0.02, "outra tecla também não anda (andou %.2f)" % from.distance_to(hud.fine))

	_key(KEY_W, true)
	await _frames(4)
	from = hud.fine
	_key(KEY_F2, true)
	_key(KEY_F2, false)
	check(not _motor.paused, "F2 solta o mundo")
	var worst := await _frames(30)
	check(from.distance_to(hud.fine) > 2.0, "e o W ainda apertado volta a andar (%.2f)" % from.distance_to(hud.fine))
	check(worst < Motor.SPEED * DT * 1.5, "sem salto num quadro (pior %.3f células)" % worst)
	check(not hud.paused and not hud._pause.visible, "a faixa sai")
	_leave()


## Quem pausou solta o tempo em outro cliente, com a tecla já solta: o motor não segue no rumo de antes da pausa.
func test_a_key_released_during_an_admin_pause_does_not_walk_the_engine_when_someone_else_resumes() -> void:
	await _enter()
	_app.clock_panel.set_control_enabled(false, "só o admin")
	var hud = _app.player_hud
	var said: Array = []
	hud.warning.connect(func(text: String): said.append(text))
	_key(KEY_W, true)
	await _frames(20)
	var engine_from: Vector2 = _motor.at
	_motor.pause(true)
	await _frames(20)
	_key(KEY_W, false)
	await _frames(20)
	check(said.any(func(text: String): return "pausado" in text and "administra" in text and not "Aperte F2" in text), "sem o relógio, diz quem solta: %s" % [said])
	_key(KEY_F2, true)
	_key(KEY_F2, false)
	await _frames(3)
	check(_motor.paused, "e F2 não solta o que não é de quem joga")
	_motor.pause(false)
	var worst := await _frames(30)
	check(engine_from.distance_to(_motor.at) < 0.4, "o motor não segue no rumo antigo (andou %.2f)" % engine_from.distance_to(_motor.at))
	check(hud.fine.distance_to(_motor.at) < 0.02 and worst < Motor.SPEED * DT * 1.5, "o corpo está onde o motor o tem, sem salto (longe %.2f, pior %.3f)" % [hud.fine.distance_to(_motor.at), worst])
	_leave()


func test_jump_strike_guard_and_powers_do_not_fire_while_any_window_is_open() -> void:
	await _enter()
	var hud = _app.player_hud
	hud.set_powers(["voo"])
	var windows := _windows()
	for name: String in windows:
		var window: Control = windows[name]
		_key(PlayPrefs.code("block"), true) # a guarda segurada antes de a janela abrir
		await _frames(3)
		check(_motor.count(["block"]) > 0, "%s: preparo, a tecla dela levanta a guarda" % name)
		window.visible = true
		await _frames(3) # o pedido de guarda que já estava a caminho
		_motor.seen.clear()
		for id in ["jump", "strike"]:
			_key(PlayPrefs.code(id), true)
			await _frames(2)
			_key(PlayPrefs.code(id), false)
		hud.power_buttons["voo"].pressed.emit()
		await _frames(5)
		eq(_motor.seen.filter(func(n): return n in BODY_COMMANDS), [], "%s: nenhum comando do corpo sai com ela aberta" % name)
		_key(PlayPrefs.code("block"), false)
		await _frames(3)
		window.visible = false
		await _frames(5)
		eq(_motor.count(["block"]), 0, "%s: a guarda solta com ela aberta não fica presa ao fechar" % name)
		_motor.seen.clear()
	hud.power_buttons["voo"].pressed.emit()
	await _frames(3)
	eq(_motor.count(["action"]), 1, "sem janela, o poder sai")
	_leave()


func test_the_guard_still_held_when_the_window_closes_comes_back() -> void:
	await _enter()
	_key(PlayPrefs.code("block"), true)
	await _frames(2)
	_app.pause_menu.visible = true
	await _frames(4)
	_motor.seen.clear()
	_app.pause_menu.visible = false
	await _frames(4)
	check(_motor.count(["block"]) > 0, "a tecla ainda apertada: a guarda volta")
	_leave()


## #695: a passagem entre linhas cobre a tela sem ser janela: quem entrou nela andando vem com W apertado.
func test_the_body_stands_still_under_the_passage_with_the_walk_key_held() -> void:
	await _enter()
	_key(KEY_W, true)
	check(await _frames(6) > 0.0, "preparo: anda")
	var passage = load("res://Scenes/multiverse/passage.gd").new()
	_app.multiverse.passage = passage
	await _frames(20) # o servidor ouve a parada e o corpo acaba o passo
	var at: Vector2 = _app.player_hud.fine
	await _frames(20)
	check(at.distance_to(_app.player_hud.fine) < 0.02, "não anda por baixo dela (andou %.2f)" % at.distance_to(_app.player_hud.fine))
	_app.multiverse.passage = null
	passage.free()
	await _frames(6)
	check(at.distance_to(_app.player_hud.fine) > 0.2, "recusada a travessia, a tecla ainda apertada volta a valer")
	_leave()
