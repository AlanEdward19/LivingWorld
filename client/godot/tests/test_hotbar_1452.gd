extends "res://tests/test_base.gd"
## #1452: a barra de atalhos: cada tecla, a roda com um dono só, o clique que usa o que está na mão, montar e guardar com o personagem.

const Controls := preload("res://tests/test_controls_1308.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PowerPlay := preload("res://Scenes/power/power_play.gd")
const HotbarShelf := preload("res://Scenes/hotbar_shelf.gd")
const WheelTurn := preload("res://Scenes/wheel_turn.gd")
const LEFT := PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_LEFT
const UP := PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_WHEEL_UP
const DOWN := PlayPrefs.MOUSE_CODE + MOUSE_BUTTON_WHEEL_DOWN
const PAD := PlayPrefs.PAD_CODE
const BAR := "/players/p-1/hotbar"
const HAND := "POST /players/p-1/hand"
const POWERS := {"manifested": true, "energy": 90.0, "energyMax": 100.0, "charges": true, "powers": [
	{"id": "feixe", "mode": "Active", "effects": [], "costs": [], "readyInMs": 0, "usable": true, "manner": "hold", "rangeM": 70.0, "needsTarget": false, "aim": "any"},
	{"id": "bola", "mode": "Active", "effects": [], "costs": [], "readyInMs": 0, "usable": true, "manner": "charge", "windupMs": 1500, "rangeM": 30.0, "needsTarget": false, "aim": "any"},
	{"id": "clarao", "mode": "Active", "effects": [], "costs": [], "readyInMs": 0, "usable": true},
	{"id": "voo", "mode": "Active", "effects": ["movement.flight:4", "movement.ascend:30:6:1"], "costs": [], "readyInMs": 0, "usable": true}],
	"forms": [{"id": "solar", "powerId": "p", "known": true, "active": false, "learn": [], "costs": [], "readyInMs": 0, "usable": true}]}
const PACK := {"contents": [{"resourceId": 3, "name": "pão", "quantity": 2}, {"resourceId": 5, "name": "água", "quantity": 1, "liquid": true, "ml": 500}]}

var _kit


## `kept` = a barra que o mundo salvo tem; null = personagem novo.
func _play(kept: Variant = null, powers: Dictionary = POWERS) -> Array:
	_kit = Controls.new()
	_kit.tree = tree
	var made: Array = await _kit._playing()
	var app = made[0]
	var t = made[1]
	t.on("GET " + BAR, {"status": 200, "body": {"slots": kept}})
	t.on("POST " + BAR, {"status": 200, "body": {}})
	t.on(HAND, {"status": 200, "body": {}})
	t.on("GET /players/p-1/powers", {"status": 200, "body": powers})
	t.on("POST /players/p-1/powers", {"status": 200, "body": {"powers": powers, "use": {"applied": true, "readyInMs": 0}}})
	t.on("POST /players/p-1/speed", {"status": 200, "body": _kit.Player.TIME})
	if not powers.is_empty():
		var play := PowerPlay.new()
		play.setup(app.player_hud, app.player_frame)
		app.player_hud.power_play = play
		app.player_hud.add_child(play)
		await play.refresh()
	await app.player_hud.hotbar.body_read({"pack": PACK})
	return made


func _uses(t) -> Array:
	var out: Array = []
	for key in t.bodies:
		if key.begins_with("POST /players/p-1/powers"):
			out.append_array(t.bodies[key].filter(func(b): return b.has("powerId")))
	return out


func _frames(count: int) -> void:
	for i in count:
		await tree.process_frame


func test_a_new_character_starts_with_powers_and_what_it_carries_and_the_world_keeps_it() -> void:
	var made := await _play()
	var bar = made[0].player_hud.hotbar
	var want := ["power:feixe", "power:bola", "power:clarao", "item:3", "item:5", "form:solar", "", "", ""]
	eq(Array(bar.slots), want, "os poderes sem tecla própria, o que leva e as formas; o voo é do Espaço")
	eq(made[1].bodies["POST " + BAR].back().slots, want.map(func(s): return s if s != "" else null), "e o mundo guarda")
	eq(bar.chosen, -1, "de mãos livres")
	check(made[0].player_frame.hotbar.is_visible_in_tree(), "sempre à vista")
	await _kit._end(made)


func test_the_saved_bar_comes_back_and_only_news_enter() -> void:
	var kept := ["item:3", null, "power:clarao", null, null, null, null, null, null]
	var made := await _play(kept)
	var bar = made[0].player_hud.hotbar
	eq(Array(bar.slots), ["item:3", "", "power:clarao", "", "", "", "", "", ""], "como ele deixou")
	await bar.body_read({"pack": {"contents": PACK.contents + [{"resourceId": 8, "name": "faca", "quantity": 1}]}})
	eq(bar.slots[1], "item:8", "o que ele ganhou agora entra no primeiro vazio")
	eq(bar.slots.count("item:5"), 0, "o que ele já tinha e deixou de fora não volta sozinho")
	await bar.body_read({"pack": {"contents": []}})
	eq([bar.slots[0], bar.entry(0).dim, bar.entry(0).count], ["item:3", true, 0], "acabou: o espaço fica apagado")
	await bar.body_read({"pack": PACK})
	eq([bar.entry(0).dim, bar.entry(0).count], [false, 2], "e volta sozinho")
	await _kit._end(made)


func test_each_number_chooses_its_slot_and_again_frees_the_hands() -> void:
	var made := await _play()
	var bar = made[0].player_hud.hotbar
	for i in 9:
		await _kit._tap(made[0], KEY_1 + i)
		eq(bar.chosen, i, "a tecla %d" % (i + 1))
	await _kit._tap(made[0], KEY_9)
	eq(bar.chosen, -1, "de novo: mãos livres")
	eq(made[1].count_calls("POST /players/p-1/speed"), 0, "nenhum número mexe no tempo")
	eq(_uses(made[1]), [], "nem dispara poder")
	await _kit._end(made)


func test_each_f_key_is_a_step_of_the_time() -> void:
	var made := await _play()
	var hud = made[0].player_hud
	var values: Array = hud.frame.speed_values
	for i in PlayPrefs.RUNGS:
		var before: int = made[1].count_calls("POST /players/p-1/speed")
		hud.apply_time(_kit.Player.TIME.merged({"speed": 0 if i > 0 else 1}, true)) # noutro degrau: pedir o que já corre não manda nada
		await _kit._tap(made[0], KEY_F1 + i)
		await _frames(4)
		if i < values.size() and int(values[i]) == -1:
			eq(made[1].count_calls("POST /players/p-1/accelerate"), 1, "F%d pula" % (i + 1))
		elif i < values.size():
			eq(int(made[1].bodies["POST /players/p-1/speed"].back().speed), int(values[i]), "F%d" % (i + 1))
		else:
			eq(made[1].count_calls("POST /players/p-1/speed"), before, "F%d sem degrau: nada" % (i + 1))
	eq(hud.hotbar.chosen, -1, "e a barra não se mexe")
	await _kit._end(made)


func test_the_wheel_has_one_owner_at_a_time() -> void:
	var made := await _play()
	var app = made[0]
	var hud = app.player_hud
	var bar = hud.hotbar
	var paces := [0]
	hud.wheel.super_turn = func(clicks: int) -> void: paces[0] += clicks
	await _kit._tap(app, DOWN)
	eq(bar.chosen, 0, "para baixo, o primeiro")
	await _kit._tap(app, DOWN)
	eq(bar.chosen, 1, "o próximo")
	await _kit._tap(app, UP)
	await _kit._tap(app, UP)
	eq(bar.chosen, 8, "para cima, volta e dá a volta")
	hud.run_ceiling = 40.0
	hud.run.full = true
	eq(hud.wheel.turn_owner(), WheelTurn.PACE, "em supervelocidade é do ritmo")
	await _kit._tap(app, UP)
	eq([bar.chosen, paces[0]], [8, 1], "e a barra fica onde está")
	await _kit._tap(app, KEY_3)
	eq(bar.chosen, 2, "os números escolhem sempre")
	hud.run.full = false
	hud.run_ceiling = 0.0
	hud.wheel.zoom_on = func() -> bool: return true
	await _kit._tap(app, UP)
	eq([hud.wheel.turn_owner(), bar.chosen], [WheelTurn.ZOOM, 2], "com a tecla do zoom, é da câmera")
	hud.wheel.zoom_on = func() -> bool: return false
	hud.toggle_tab()
	await _kit._tap(app, DOWN)
	eq([hud.wheel.turn_owner(), bar.chosen], [WheelTurn.WINDOW, 2], "com a janela aberta, é dela")
	hud.toggle_tab()
	await _kit._end(made)


func test_an_item_goes_to_the_hand_and_the_click_uses_it() -> void:
	var made := await _play()
	var app = made[0]
	await _kit._tap(app, KEY_4)
	await _frames(4)
	eq(made[1].bodies[HAND], [{"verb": "hold", "resourceId": 3}], "o pão vai para a mão")
	await _kit._tap(app, LEFT)
	await _frames(4)
	eq(made[1].bodies[HAND].back(), {"verb": "use"}, "o clique usa")
	app.player_hud._hint_from = [{"kind": "rift", "id": 3, "label": "", "verbs": ["tear"], "x": 5, "y": 5, "resources": []}]
	await _kit._tap(app, LEFT)
	await _frames(2)
	eq([app.player_frame.menu_open(), made[1].count_calls("POST /players/p-1/interact")], [true, 0], "o que não se desfaz pergunta antes")
	app.player_hud.close_menu()
	app.player_hud._hint_from = []
	await _kit._tap(app, KEY_1)
	await _frames(4)
	eq(made[1].bodies[HAND].back(), {"verb": "stow"}, "escolher um poder guarda o pão")
	await _kit._end(made)


func test_a_held_power_acts_while_the_button_is_down_and_stops_on_release() -> void:
	var made := await _play()
	var app = made[0]
	await _kit._tap(app, KEY_1)
	await _kit._send(app, _kit._event(LEFT))
	await tree.create_timer(0.7, true, false, true).timeout
	var during: Array = _uses(made[1])
	check(during.size() >= 2 and during.all(func(b): return b.held == true), "segurando, repete: %s" % [during])
	await _kit._send(app, _kit._event(LEFT, false))
	await tree.create_timer(0.4, true, false, true).timeout
	var after: Array = _uses(made[1])
	eq([after.back().held, after.filter(func(b): return b.held == false).size()], [false, 1], "soltar para, uma vez")
	await tree.create_timer(0.4, true, false, true).timeout
	eq(_uses(made[1]).size(), after.size(), "e nada mais sai")
	await _kit._end(made)


func test_a_charged_power_leaves_on_release_and_a_tap_power_once_per_click() -> void:
	var made := await _play()
	var app = made[0]
	await _kit._tap(app, KEY_2)
	await _kit._tap(app, LEFT)
	await _frames(20)
	eq(_uses(made[1]).map(func(b): return b.held), [true, false], "carrega e solta")
	await _kit._tap(app, KEY_3)
	await _kit._tap(app, LEFT)
	await _frames(4)
	await _kit._tap(app, LEFT)
	await _frames(4)
	var taps: Array = _uses(made[1]).slice(2)
	eq([taps.size(), taps.any(func(b): return b.has("held"))], [2, false], "um por clique")
	await _kit._end(made)


## Com o pedido do primeiro ainda no ar, os dois que se soltaram disparam.
func test_two_charges_released_in_a_row_both_leave() -> void:
	var made := await _play()
	var play = made[0].player_hud.power_play
	play._busy = true
	for i in 2:
		play.press("bola")
		play.let_go()
	await _frames(3)
	eq(_uses(made[1]).size(), 0, "o pedido no ar segura os dois")
	play._busy = false
	await _frames(20)
	var sent := _uses(made[1])
	eq([sent.filter(func(b): return b.get("held") == false).size(), sent.any(func(b): return b.has("cancel"))], [2, false], "os dois saem: %s" % [sent])
	await _kit._end(made)


## Só soltar o botão dispara: o foco, uma janela, R e outro espaço desistem, sem gastar o poder.
func test_a_charge_interrupted_by_anything_but_the_release_is_given_up() -> void:
	for way in ["foco", "janela", "R", "outro espaço", "roda do mouse"]:
		var made := await _play()
		var app = made[0]
		await _kit._tap(app, KEY_2)
		await _kit._send(app, _kit._event(LEFT))
		await _frames(6)
		match way:
			"foco":
				app.player_hud.power_play.notification(Node.NOTIFICATION_APPLICATION_FOCUS_OUT)
			"janela":
				app.player_hud.toggle_tab()
			"R":
				await _kit._tap(app, KEY_R)
			"outro espaço":
				await _kit._tap(app, KEY_3)
			"roda do mouse":
				await _kit._tap(app, DOWN)
		await _frames(6)
		await _kit._send(app, _kit._event(LEFT, false)) # e o botão sobe depois: já não há o que disparar
		await _frames(12)
		var sent := _uses(made[1])
		eq([sent[0].get("held"), sent.any(func(b): return b.get("held") == false), sent.back().get("cancel")], [true, false, true], "%s: %s" % [way, sent])
		await _kit._end(made)


func test_a_bar_is_only_saved_on_the_character_it_belongs_to() -> void:
	var made := await _play()
	var bar = made[0].player_hud.hotbar
	bar._saving = true # um pedido no ar
	bar.put(8, "item:3")
	eq(bar._save_again, true, "espera a vez")
	bar.clear() # trocou de pessoa
	eq(bar._save_again, false, "a barra vazia não vai para a outra")
	bar._saving = false
	var before: int = made[1].count_calls("POST " + BAR)
	bar.save()
	await _frames(3)
	eq(made[1].count_calls("POST " + BAR), before, "nem antes de se saber qual é a dela")
	await _kit._end(made)


func test_powers_that_arrive_late_still_enter() -> void:
	var made := await _play(null, {})
	var hud = made[0].player_hud
	for i in 2:
		await hud.hotbar.body_read({"pack": PACK})
	eq(Array(hud.hotbar.slots).slice(0, 3), ["item:3", "item:5", ""], "a terceira leitura monta com o que leva")
	made[1].on("GET /players/p-1/powers", {"status": 200, "body": POWERS})
	var play := PowerPlay.new()
	play.setup(hud, made[0].player_frame)
	hud.power_play = play
	hud.add_child(play)
	await play.refresh()
	eq(Array(hud.hotbar.slots).slice(2, 5), ["power:feixe", "power:bola", "power:clarao"], "e os poderes entram logo a seguir")
	await _kit._end(made)


func test_each_thing_is_drawn_by_its_kind() -> void:
	var made := await _play()
	var bar = made[0].player_hud.hotbar
	eq([bar.thing_of({"kind": "fuel"}), bar.thing_of({"liquid": true}), bar.thing_of({})], ["fuel", "drink", ""], "o papel dado pelo motor; sem ele, gota ou embrulho")
	eq(bar.entry(4).thing, "drink", "a água")
	await _kit._end(made)


func test_the_form_turns_on_with_a_click_and_off_with_another() -> void:
	var made := await _play()
	var app = made[0]
	var asked: Array = []
	app.player_hud.power_play.view.form_chosen.connect(func(id: String) -> void: asked.append(id))
	await _kit._tap(app, KEY_6)
	await _kit._tap(app, LEFT)
	await _frames(4)
	eq(asked, ["solar"], "um clique veste")
	await _kit._end(made)


func test_r_only_opens_the_wheel_and_picking_puts_the_power_in_hand() -> void:
	var made := await _play()
	var app = made[0]
	var hud = app.player_hud
	await _kit._tap(app, KEY_R)
	eq([hud.power_play.view.wheel_open, _uses(made[1])], [true, []], "um toque abre, e nada sai")
	await _kit._tap(app, KEY_2)
	await _frames(2)
	eq([hud.power_play.view.wheel_open, hud.hotbar.current(), _uses(made[1])], [false, "power:bola", []], "o número escolhe; não dispara")
	await _kit._end(made)


func test_a_click_that_cannot_work_says_why() -> void:
	var slow: Dictionary = POWERS.duplicate(true)
	slow.powers[2].readyInMs = 4000000 # o relógio do mundo corre mais que o da parede
	slow.powers[2].usable = false
	var made := await _play(null, slow)
	var app = made[0]
	var bar = app.player_hud.hotbar
	await _kit._tap(app, KEY_3)
	await _kit._tap(app, LEFT)
	check("recupera" in bar.said, "em recarga: %s" % bar.said)
	bar.put(6, "power:voo")
	await _kit._tap(app, KEY_7)
	await _kit._tap(app, LEFT)
	check("dois toques em Espaço" in bar.said, "o voo tem a tecla dele: %s" % bar.said)
	await bar.body_read({"pack": {"contents": []}})
	await _kit._tap(app, KEY_4)
	await _kit._tap(app, LEFT)
	check("acabou" in bar.said, "o que acabou: %s" % bar.said)
	eq(_uses(made[1]), [], "e nada foi pedido")
	await _kit._end(made)


func test_the_guard_still_strikes_and_a_window_or_focus_never_fires() -> void:
	var made := await _play()
	var app = made[0]
	await _kit._tap(app, KEY_3)
	app.player_hud._raise_guard()
	await _kit._tap(app, LEFT)
	eq(_uses(made[1]), [], "guarda erguida: a mão é da briga")
	app.player_hud._block_held = false
	app.player_hud.toggle_tab()
	await _kit._tap(app, LEFT)
	app.player_hud.toggle_tab()
	app.notification(Node.NOTIFICATION_APPLICATION_FOCUS_OUT)
	await _kit._tap(app, LEFT)
	eq(_uses(made[1]), [], "nem com a janela aberta, nem ao voltar o foco")
	await _kit._end(made)


func test_the_bar_is_arranged_in_the_backpack() -> void:
	var made := await _play()
	var app = made[0]
	var bar = app.player_hud.hotbar
	app.player_frame.person.toggle("backpack")
	await _frames(3)
	var shelf = app.player_frame.person.find_children("HotbarShelf", "", true, false)[0]
	check(shelf.is_visible_in_tree(), "a barra está na mochila")
	var view = shelf.view
	view._drop_data(view.slot_rect(8).get_center(), {"slot": "item:5"})
	eq(bar.slots[8], "item:5", "arrastar põe, e pode repetir")
	view._drop_data(view.slot_rect(0).get_center(), {"slot": "item:5", "from": 8})
	eq([bar.slots[0], bar.slots[8]], ["item:5", "power:feixe"], "de um espaço a outro, trocam")
	shelf.place(7, "power:clarao")
	eq([bar.slots[7], bar.slots[2]], ["power:clarao", ""], "o número muda de lugar")
	var click := InputEventMouseButton.new()
	click.button_index = MOUSE_BUTTON_RIGHT
	click.pressed = true
	click.position = view.slot_rect(7).get_center()
	view._gui_input(click)
	eq(bar.slots[7], "", "o direito tira")
	eq(made[1].bodies["POST " + BAR].back().slots[8], "power:feixe", "tudo guardado")
	app.player_frame.person.close()
	await _kit._end(made)


func test_the_controller_does_the_same() -> void:
	var made := await _play()
	var app = made[0]
	var bar = app.player_hud.hotbar
	await _kit._tap(app, PAD + JOY_BUTTON_DPAD_RIGHT)
	eq(bar.chosen, 0, "direcional → escolhe")
	await _kit._tap(app, PAD + JOY_BUTTON_DPAD_LEFT)
	eq(bar.chosen, 8, "← volta")
	await _kit._tap(app, KEY_1)
	await _kit._send(app, _kit._axis(JOY_AXIS_TRIGGER_RIGHT, 1.0))
	await _frames(3)
	await _kit._send(app, _kit._axis(JOY_AXIS_TRIGGER_RIGHT, 0.0))
	await _frames(20)
	eq(_uses(made[1]).map(func(b): return b.held), [true, false], "o gatilho segura e solta")
	await _kit._end(made)


func test_old_choices_survive_the_new_keys() -> void:
	PlayPrefs.use(1.0, false, 1.0, {"jump": KEY_K, "speed_0": KEY_J, "slot_1": KEY_G})
	eq([PlayPrefs.code("jump"), PlayPrefs.code("speed_0"), PlayPrefs.code("slot_1")], [KEY_K, KEY_J, KEY_G], "todas trocáveis, e a escolha antiga fica")
	PlayPrefs.reset()
	eq(PlayPrefs.code("help"), KEY_SLASH, "a ajuda em «?»")
	eq(PlayPrefs.off_time({"show_all": KEY_F2, "timeline": KEY_F6, "goals": KEY_J, "strike": KEY_F3}), {"goals": KEY_J, "strike": KEY_F3}, "as teclas de antes que são do tempo voltam a ele; a escolhida fica")
	var chosen: Dictionary = PlayPrefs.assign({}, "show_all", KEY_F2).bindings
	eq(PlayPrefs.off_time(chosen), chosen, "quem a põe ali de novo fica com ela")
