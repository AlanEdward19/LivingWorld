extends "res://tests/test_base.gd"
## #1446: andando com o corpo, o clique esquerdo é só a ação do momento; nunca manda andar nem interage com o que está sob o cursor.

const Controls := preload("res://tests/test_controls_1308.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const FirstSteps := preload("res://Scenes/first_steps.gd")
const WindowReturn := preload("res://Scenes/window_return.gd")
const LEFT := PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_LEFT
const RT := PlayPrefs.PAD_CODE + PlayPrefs.PAD_AXIS + JOY_AXIS_TRIGGER_RIGHT


class FakeSelection extends "res://Scenes/selection.gd":
	var hit := {}
	func hit_at(_at: Vector2) -> Dictionary:
		return hit


var _kit


func _playing(hit: Dictionary) -> Array:
	_kit = Controls.new()
	_kit.tree = tree
	var made: Array = await _kit._playing()
	var app = made[0]
	var eyes := FakeSelection.new(app)
	eyes.hit = hit
	app.selection = eyes
	for route in ["go", "strike", "interact", "block"]:
		made[1].on("POST /players/p-1/%s" % route, {"status": 200, "body": {"playerId": "p-1", "npcId": 7, "x": 5, "y": 5}})
	return made


func _asked(transport) -> Array:
	return ["go", "strike", "interact"].map(func(route: String) -> int: return transport.count_calls("POST /players/p-1/%s" % route))


func test_the_click_never_walks_nor_interacts_in_first_or_third_person() -> void:
	var made := await _playing({})
	var app = made[0]
	var reads: int = made[1].count_calls("GET /players/p-1/reach")
	for mode in [app.rig.THIRD, app.rig.FIRST]:
		app.rig.set_mode(mode)
		for hit in [{"kind": "building", "id": 3}, {"kind": "person", "id": 9}, {"kind": "object", "id": "Sofá", "cell": Vector2i(5, 5)}]:
			app.selection.hit = hit
			await _kit._tap(app, LEFT)
			await _kit._tap(app, PlayPrefs.PAD_CODE + JOY_BUTTON_Y)
	eq(_asked(made[1]), [0, 0, 0], "nem andar, nem golpear, nem interagir")
	eq([app.player_frame.menu_open(), app.inspector.is_open()], [false, false], "nenhuma roda, nenhuma ficha")
	eq(made[1].count_calls("GET /players/p-1/reach"), reads, "nem pergunta o alcance ao motor")
	await _kit._end(made)


func test_with_the_guard_up_the_click_strikes_and_only_who_is_in_the_sight() -> void:
	var made := await _playing({"kind": "building", "id": 3})
	var app = made[0]
	app.player_hud._raise_guard()
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 0, 0], "guarda erguida e ninguém na mira: nada")
	app.selection.hit = {"kind": "person", "id": 9}
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 1, 0], "alguém na mira: um golpe")
	await _kit._end(made)


func test_the_click_uses_what_the_hands_hold_when_the_engine_offers_it() -> void:
	var made := await _playing({"kind": "building", "id": 3})
	var app = made[0]
	var hud = app.player_hud
	hud._hint_from = [{"kind": "object", "id": 3, "label": "Mesa", "verbs": ["use"], "x": 5, "y": 5, "resources": []},
		{"kind": "rift", "id": 11, "label": "", "verbs": ["mend"], "x": 5, "y": 5, "resources": []}]
	hud._block_held = true
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 0, 0], "na guarda, as mãos são da briga")
	hud._block_held = false
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 0, 1], "o que está nas mãos, não a mesa")
	await _kit._end(made)


func test_the_pad_trigger_strikes_who_is_in_the_sight_and_nothing_else() -> void:
	var made := await _playing({"kind": "building", "id": 3})
	var app = made[0]
	app.player_hud.strike_wanted.emit()
	await tree.process_frame
	eq(_asked(made[1]), [0, 0, 0], "um prédio na mira: nada")
	app.selection.hit = {"kind": "person", "id": 9}
	app.player_hud.strike_wanted.emit()
	await tree.process_frame
	eq(_asked(made[1]), [0, 1, 0], "uma pessoa: o golpe")
	await _kit._end(made)


func test_a_click_on_a_window_or_with_one_open_never_reaches_the_world() -> void:
	var made := await _playing({"kind": "person", "id": 9})
	var app = made[0]
	app.player_hud._foes[9] = Time.get_ticks_msec()
	app.player_hud.toggle_tab()
	await tree.process_frame
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 0, 0], "com a janela da pessoa aberta")
	app.player_hud.toggle_tab()
	await tree.process_frame
	var button := Button.new()
	button.size = Vector2(200, 200)
	button.position = tree.root.get_visible_rect().size / 2.0 - button.size / 2.0
	app._ui.add_child(button)
	var pressed := [0]
	button.pressed.connect(func(): pressed[0] += 1)
	await _kit._tap(app, LEFT)
	eq([pressed[0], _asked(made[1])], [1, [0, 0, 0]], "o botão fica com o clique")
	button.free()
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 1, 0], "sem nada por cima, o golpe sai")
	await _kit._end(made)


func test_the_click_that_brings_the_window_back_does_not_act() -> void:
	var back := WindowReturn.new()
	check(not back.swallows(0), "a janela que nunca saiu")
	back.note(Node.NOTIFICATION_APPLICATION_FOCUS_IN, 50)
	check(not back.swallows(60), "o foco da abertura não conta")
	back.note(Node.NOTIFICATION_APPLICATION_FOCUS_OUT, 1000)
	check(back.swallows(5000), "o clique chegou antes do aviso do foco")
	back.note(Node.NOTIFICATION_APPLICATION_FOCUS_IN, 5010)
	check(back.swallows(5020), "ou logo depois dele")
	check(not back.swallows(5010 + WindowReturn.GRACE_MS), "o seguinte já é do jogo")
	var made := await _playing({"kind": "person", "id": 9})
	var app = made[0]
	app.player_hud._foes[9] = Time.get_ticks_msec()
	app.notification(Node.NOTIFICATION_APPLICATION_FOCUS_OUT)
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 0, 0], "no jogo: não golpeia")
	app.window_return.forget()
	await _kit._tap(app, LEFT)
	eq(_asked(made[1]), [0, 1, 0], "de volta: golpeia")
	await _kit._end(made)


func test_no_hint_or_help_teaches_the_old_click() -> void:
	for place in PlayerFrame.HINTS_OF:
		check(not PlayerFrame.HINTS_OF[place].any(func(hint): return "ir até" in hint[1]), "faixa: %s" % place)
	for row in FirstSteps.PLAYER_SHORTCUTS + FirstSteps.PLAYER_ACTIONS:
		check(not "Ir até" in String(row[0]), "ajuda: %s" % row[0])
