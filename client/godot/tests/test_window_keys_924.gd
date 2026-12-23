extends "res://tests/test_base.gd"
## #924: com uma janela que segura o jogo aberta (pausa, ajuda, conversa, criador, loja, painéis do jogador), as teclas do corpo não valem:
## nem andar, nem correr, nem pular, nem golpe, guarda ou poder. Ao fechar, a tecla ainda apertada volta a valer, sem salto, e a que foi
## solta com a janela aberta não fica presa. O app é o de verdade; o motor é de mentira: anda o corpo pelo rumo mantido e para no `hold`.

const App := preload("res://Scenes/app.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")

const DT := 0.05 ## s de cada quadro do teste (o tick do motor)
const OPEN_FLOOR := 495 ## os 8 vizinhos livres na máscara de passos do motor
const BODY_COMMANDS := ["jump", "block", "dodge", "strike", "action"]


## O motor visto pelo canal do jogador: o último rumo anda o corpo a cada tick, menos com o mundo segurado.
class Motor:
	extends RefCounted
	const SPEED := 2.0 ## células/s
	var at := Vector2(20.5, 20.5)
	var heading := Vector2.ZERO
	var held := false
	var applied := 0
	var last_walk := {}
	var seen: Array = [] ## nomes dos comandos recebidos

	func tick(delta: float) -> void:
		if not held:
			at += heading * SPEED * delta

	func answer(command: Dictionary) -> Dictionary:
		var name := String(command.command)
		seen.append(name)
		var body: Dictionary = {"npcId": 7, "playerId": "p-1"}
		match name:
			"hold":
				held = bool(command.on)
				body = {"held": held}
			"walk":
				last_walk = command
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

	func count(names: Array) -> int:
		return seen.filter(func(n): return n in names).size()


var _app
var _motor: Motor
var _now := 0


func _enter() -> void:
	_motor = Motor.new()
	_now = 1000
	var transport := FakeTransport.new()
	transport.channel_replier = _motor.answer
	transport.on("POST /sessions", {"status": 200, "body": {"sessionToken": "tok", "playerId": "p-1"}})
	transport.on("POST /players/7/incarnate", {"status": 200, "body": {"npcId": 7, "playerId": "p-1"}})
	transport.on("GET /visual/catalog/actions", {"status": 200, "body": []})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 0, "tickDeltaMs": 3600000, "year": 0}})
	transport.on("GET /visual/subscribe?scope=World", {"status": 200, "body": Fx.snapshot(0, {
		"width": 2, "height": 2, "cities": [], "externalNpcs": [], "activeEvents": [], "portals": [],
		"layers": {"Terrain": {"isModeled": false, "payload": null}}, "livingState": {"npcs": []}}, "World")})
	transport.on("GET /npcs/7", Fx.npc_inspect([]))
	_app = App.new()
	_app.player_id = "p-1"
	tree.root.add_child(_app)
	await _app.start(transport, false)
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
	for code in [KEY_W, KEY_D, KEY_F, KEY_SHIFT, KEY_SPACE, KEY_R]:
		_key(code, false)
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
		"mochila": frame.inventory, "metas": frame.goals, "roda de ações": frame.menu_panel, "guia": frame.guide, "volta": frame.return_panel}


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


func test_jump_strike_guard_and_powers_do_not_fire_while_any_window_is_open() -> void:
	await _enter()
	var hud = _app.player_hud
	hud.set_powers(["voo"])
	var windows := _windows()
	for name: String in windows:
		var window: Control = windows[name]
		_key(PlayPrefs.code("block"), true) # a guarda segurada antes de a janela abrir
		await _frames(3)
		check(_motor.count(["block"]) > 0, "%s: preparo, F levanta a guarda" % name)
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
	check(_motor.count(["block"]) > 0, "F ainda apertado: a guarda volta")
	_leave()
