extends "res://tests/test_base.gd"
## #692: o painel de poderes do jogador: a lista do motor (ADR-0073) vira medidor, atalhos com recarga e roda de formas; a tecla pede, o
## motor responde, a recusa aparece; cabe em cada tela sem cobrir nada; e quem não porta poder não tem painel, tecla nem pedido.

const PowerHud := preload("res://Scenes/power/power_hud.gd")
const PowerPlay := preload("res://Scenes/power/power_play.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const Toasts := preload("res://Scenes/toasts.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"

const VIEW := {"manifested": true, "energy": 62.5, "energyMax": 100.0, "energyPerSecond": 0.2, "charging": false, "mastery": 4.0, "powers": [
	{"id": "p-feixe", "mode": "Active", "effects": [], "costs": [], "fromForm": false, "readyInMs": 0, "usable": true, "effectId": "feixe-aurora"},
	{"id": "p-orbe", "mode": "Active", "effects": [], "costs": [], "fromForm": false, "readyInMs": 4000, "usable": false, "effectId": "orbe-brasa",
		"refusal": "conflict: powerId: o poder ainda se recupera (faltam 4000 ms)"},
	{"id": "p-pele", "mode": "Passive", "effects": [], "costs": [], "fromForm": false, "readyInMs": 0, "usable": false}],
	"forms": [{"id": "solar", "powerId": "p", "known": true, "active": false, "learn": [], "costs": [], "scale": 1.1, "drainPerSecond": 0.5, "durationMs": 90000, "readyInMs": 0, "usable": true},
		{"id": "abissal", "powerId": "p", "known": false, "active": false, "learn": ["x"], "costs": [], "scale": 1.3, "drainPerSecond": 0, "durationMs": 0, "readyInMs": 0,
			"usable": false, "refusal": "conflict: formId: ainda não aprendeu esta forma"}]}


class FakeApi extends RefCounted:
	var sent: Array = []
	var risks: Array = [] # o risco lido que cada pedido levou
	var answer: Dictionary = {}
	func player_powers(_p: String) -> Dictionary:
		sent.append(["list"])
		return {"ok": true, "status": 200, "body": VIEW}
	func player_power_use(_p: String, id: String, npc: int = -1, cell: Variant = null, height: float = -1.0, risk: float = -1.0, _held: Variant = null, _cancel := false, _pitch: Variant = null) -> Dictionary:
		if risk >= 0.0:
			risks.append(risk)
		sent.append(["use", id, npc, cell] if height < 0.0 else ["height", id, height])
		return answer
	func player_power_steer(_p: String, id: String, height: float = -1.0) -> Dictionary:
		sent.append(["stay", id] if height < 0.0 else ["height", id, height])
		return answer
	func player_power_let_go(_p: String, id: String) -> Dictionary:
		sent.append(["solta", id])
		return answer
	func player_power_charge(_p: String, on: bool) -> Dictionary:
		sent.append(["charge", on])
		return answer
	func player_power_form(_p: String, id: String, risk: float = -1.0) -> Dictionary:
		if risk >= 0.0:
			risks.append(risk)
		sent.append(["form", id])
		return answer


class Acting extends RefCounted:
	func active() -> bool:
		return true


class FakeHud extends Node:
	var run = preload("res://Scenes/speed/run_intent.gd").new()
	var run_ceiling := 0.0
	var busy = null
	var api = FakeApi.new()
	var player_id := "p1"
	var is_active := true
	var world_rate := 1.0
	var popup := false
	var writing := false
	func popup_open() -> bool:
		return popup
	func typing() -> bool:
		return writing


func _play() -> Array:
	var hud := FakeHud.new()
	tree.root.add_child(hud)
	var frame := PlayerFrame.new()
	hud.add_child(frame)
	frame.visible = true
	hud.api.answer = {"ok": true, "status": 200, "body": {"powers": VIEW, "use": {"applied": true, "readyInMs": 2000}}}
	var play := PowerPlay.new()
	play.catalog = func() -> Variant: return Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE)))
	play.setup(hud, frame)
	hud.add_child(play)
	play.process_mode = Node.PROCESS_MODE_DISABLED
	await play.refresh()
	return [hud, play, frame]


## #1452: o clique com o poder escolhido na mão.
func _tap(play) -> void:
	play.press(play.view.powers[play.view.selected].id)
	play.let_go()


func _key(code: int, pressed: bool = true) -> InputEventKey:
	var event := InputEventKey.new()
	event.keycode = code
	event.pressed = pressed
	return event


func test_the_list_of_the_engine_becomes_slots_ring_and_wheel() -> void:
	var made: Array = await _play()
	var view = made[1].view
	check(view.visible, "o painel aparece")
	eq(view.powers.map(func(p: Dictionary) -> String: return p.id), ["p-feixe", "p-orbe"], "o que age sozinho não vira atalho")
	eq(view.powers[0].kind, "beam", "o desenho do atalho vem do efeito do dado")
	eq(view.forms.map(func(f: Dictionary) -> String: return f.name), ["Corpo de sempre", "Forma solar", "Forma abissal"], "a roda tem o corpo de sempre e as formas")
	eq(view.powers[1].why, "O poder ainda se recupera (faltam 4000 ms)", "a recusa sem o prefixo do protocolo")
	view.rate = 1.0
	view._process(1.5)
	check(absf(view.powers[1].ready_ms - 2500.0) < 1.0, "a recarga corre")
	view._process(3.0)
	eq([view.powers[1].ready_ms, view.powers[1].usable], [0.0, true], "e acaba")
	view.set_live(80.0, 100.0, true, "solar")
	eq([view.energy, view.charging, view.form_id], [80.0, true, "solar"], "a projeção visível atualiza o medidor")
	made[0].free()


## #1155: o corpo enfraquecido diz quanto, e do que só quando já descobriu.
func test_a_weakened_body_says_how_much_and_of_what_it_knows() -> void:
	var view := PowerHud.new()
	view.set_view(VIEW)
	check(not view._foot().contains("Fraco"), "sem o campo, nada muda")
	var weak := VIEW.duplicate(true)
	weak["weakened"] = [{"strength": 20.0, "type": "brasa"}, {"strength": 60.0}]
	view.set_view(weak)
	check(view._foot().begins_with("Fraco 60%   "), "a mais forte, sem o tipo que ele não sabe: %s" % view._foot())
	weak["weakened"] = [{"strength": 100.0, "type": "brasa-viva"}]
	view.flying = true
	view.set_view(weak)
	check(view._foot().begins_with("Fraco 100% (brasa viva)   ") and view._foot().contains("descer"), "voando também: %s" % view._foot())
	view.free()


## #1435: a pedra aparece pelo nome do catálogo, nunca pelo id, nos dois idiomas.
func test_the_sheet_names_what_weakens_it_as_the_catalog_does() -> void:
	const Lang := preload("res://lang/lang.gd")
	var read := PowerHud.weakness([{"strength": 60.0, "type": "caco-do-poente", "name": "pedra de Kriptar"}])
	eq(read, "Fraco 60% (pedra de Kriptar)")
	Lang.use("en_US")
	eq(Lang.say(read), "Weakened 60% (stone from Kriptar)")
	Lang.use("pt_BR")


## #1156: quem vive do sol lê por que ele rende assim.
func test_the_sheet_says_why_the_sun_yields_as_it_does() -> void:
	var view := PowerHud.new()
	view.set_view(VIEW)
	check(not view._foot().contains("Sol "), "sem o campo, nada muda")
	var sky := VIEW.duplicate(true)
	sky["sun"] = {"percent": 0.0, "why": ["eclipse", "star:vermelha"]}
	view.set_view(sky)
	check(view._foot().begins_with("Sol 0% (eclipse, estrela vermelha)   "), "o motivo em palavras: %s" % view._foot())
	sky["sun"] = {"percent": -49.6, "why": ["storm"], "stored": 12.4, "storedMax": 50.0}
	view.flying = true
	view.set_view(sky)
	check(view._foot().begins_with("Sol −50% (tempestade) · guardado 12   "), "e o que o corpo guarda, também voando: %s" % view._foot())
	view.free()


## #1158: o uso perigoso mostra o preço e o risco antes, e só o segundo toque o pede ao motor.
func test_a_dangerous_use_shows_the_price_and_waits_for_the_second_press() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	var costly: Dictionary = VIEW.duplicate(true)
	costly.powers[0]["price"] = {"costs": ["carrier.energy:12"], "strain": 30.0, "health": 6, "dangerous": true, "deathPercent": 12.5, "wearPerDay": 0.5,
		"harms": [{"harm": "sight:20", "percent": 5.0, "careDays": 10.0}]}
	costly.forms[0]["price"] = {"costs": [], "strain": 0.0, "health": 0, "dangerous": true, "deathPercent": 0.0, "wearPerDay": 0.0,
		"harms": [{"harm": "age:3", "percent": 100.0, "careDays": 0.0}]}
	costly["harms"] = [{"kind": "health", "lost": 12.0, "heals": false}, {"kind": "sight", "lost": 30.0, "heals": true}]
	play.view.set_view(costly)
	hud.api.answer.body["powers"] = costly
	hud.api.answer.body["use"] = {"applied": true, "readyInMs": 0} # em recarga, o clique nem pergunta
	hud.api.sent.clear()
	var before: Vector2 = play.view.panel_size()
	_tap(play)
	eq(hud.api.sent, [], "o primeiro toque não usa")
	for part in ["13% de chance de morrer", "tira 6 de saúde", "5% de perder 20% da visão", "cansaço 30", "De novo para confirmar"]:
		check(play.view.warning.contains(part), "o aviso diz '%s': %s" % [part, play.view.warning])
	check(play.view.panel_size().y > before.y and play.view.panel_size().x == before.x, "o painel cresce para cima para caber o aviso")
	_tap(play)
	eq(hud.api.sent, [["use", "p-feixe", -1, null]], "o segundo confirma")
	eq(play.view.warning, "", "e o aviso sai")
	eq(hud.api.risks, [12.5], "e leva o risco que ele leu, para o motor recusar se subiu")
	_tap(play)
	eq(hud.api.sent.size(), 2, "logo em seguida não pergunta de novo")
	costly.powers[0].price.deathPercent = 40.0
	play.view.set_view(costly)
	_tap(play)
	eq(hud.api.sent.size(), 2, "se o risco de morrer sobe, pergunta outra vez")
	hud.api.sent.clear()
	play.view.pick_form(1)
	eq(hud.api.sent, [], "a forma também")
	check(play.view.warning.contains("100% de envelhecer 3 anos"), play.view.warning)
	play.view.pick_form(1)
	eq(hud.api.sent, [["form", "solar"]], "e confirma igual")
	check(play.view._foot().begins_with("Saúde máxima −12, visão −30%, o poder tira 0,5 de saúde máxima por dia"), "o que ficou no corpo: %s" % play.view._foot())
	play.view._process(7.0)
	eq(play.view.warning, "", "o aviso não fica para sempre")
	hud.free()


## #1158: entre ler e confirmar o corpo apanhou; o motor recusa, o painel relê e o toque seguinte mostra o risco de agora.
func test_a_risk_that_grew_since_it_was_read_is_shown_again() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	var costly: Dictionary = VIEW.duplicate(true)
	costly.powers[0]["price"] = {"costs": [], "strain": 0.0, "health": 0, "dangerous": true, "deathPercent": 10.0, "wearPerDay": 0.0, "harms": []}
	play.view.set_view(costly)
	hud.api.answer = {"ok": false, "status": 409, "body": {"error": "conflict: seenDeathPercent: o risco de morrer subiu para 60%"}}
	hud.api.sent.clear()
	play.press("p-feixe")
	play.press("p-feixe")
	eq(hud.api.risks, [10.0], "confirma com o que leu")
	check(play.view.hint.contains("risco de morrer subiu para 60%"), play.view.hint)
	check(play._dirty, "e a lista vai ser relida")
	costly.powers[0].price.deathPercent = 60.0
	play.view.set_view(costly)
	play.press("p-feixe")
	eq(hud.api.sent.size(), 1, "o risco novo pede outra confirmação")
	check(play.view.warning.contains("60% de chance de morrer"), play.view.warning)
	costly.powers[0].erase("price")
	play.view.set_view(costly)
	play.press("p-feixe")
	eq(hud.api.risks, [10.0], "o poder que não cobra do corpo não manda risco")
	hud.free()


func test_keys_use_powers_concentrate_and_open_the_wheel() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	play.aim = func(_power: Dictionary) -> Dictionary: return {"npc": 9}
	hud.api.sent.clear()
	check(play.input(_key(KEY_R)), "a tecla dos poderes é do painel")
	check(play.input(_key(KEY_R, false)), "um toque abre a roda")
	check(play.input(_key(KEY_2)), "e os números são dela")
	eq(hud.api.sent.filter(func(call: Array) -> bool: return call[0] != "list"), [], "o número escolhe, não usa")
	hud.api.sent.clear()
	eq(play.view.selected, 1, "o segundo poder fica escolhido")
	check(not play.input(_key(KEY_2)), "com a roda fechada, o número é do jogo")
	_tap(play)
	eq([hud.api.sent, "recupera" in play.view.hint], [[], true], "em recarga não pede, e diz")
	play.view.powers[1].merge({"ready_ms": 0.0, "usable": true}, true)
	_tap(play)
	eq(hud.api.sent, [["use", "p-orbe", 9, null]], "um toque usa o escolhido em quem está sob a mira, uma vez")
	eq(play.view.powers[1].ready_ms, 2000.0, "a recarga da resposta aparece")
	hud.api.sent.clear()
	play.aim = func(_power: Dictionary) -> Dictionary: return {"cell": Vector2i(4, 7)}
	play.view.powers[1].merge({"ready_ms": 0.0, "usable": true}, true)
	_tap(play)
	eq(hud.api.sent, [["use", "p-orbe", -1, Vector2i(4, 7)]], "ou na célula à frente")
	hud.api.sent.clear()
	play.input(_key(KEY_F))
	play.input(_key(KEY_F, false))
	eq(hud.api.sent, [["charge", true], ["charge", false]], "segurar concentra, soltar para")
	hud.api.sent.clear()
	hud.run_ceiling = 200.0
	hud.run.full = true
	check(play.input(_key(KEY_F)), "#1456: com a supervelocidade segurada a tecla é da corrida")
	play.input(_key(KEY_F, false))
	eq(hud.api.sent, [], "e não concentra")
	hud.run.full = false
	var shown: Array = []
	play.view.wheel_shown.connect(func(open: bool) -> void: shown.append(open))
	play.input(_key(KEY_R))
	play.input(_key(KEY_R, false))
	check(play.view.wheel_open, "um toque abre a roda, e soltar não a fecha")
	eq(shown, [true], "e avisa")
	eq(play.view.wheel_entries().map(func(e: Dictionary) -> String: return e.get("power", e.get("form")).name), ["P feixe", "P orbe", "Forma solar", "Forma abissal"], "uma roda só, com o que este corpo tem")
	var motion := InputEventMouseMotion.new()
	motion.relative = Vector2(0, 60)
	check(play.input(motion), "com a roda aberta o mouse é dela")
	eq(play.view.wheel_pick, 2, "embaixo, a primeira forma")
	play.input(_key(KEY_R))
	eq(hud.api.sent.filter(func(call: Array) -> bool: return call[0] != "list"), [["form", "solar"]], "outro toque veste a forma, e nenhum poder sai")
	eq(shown, [true, false], "e avisa que fechou")
	hud.api.sent.clear()
	play.input(_key(KEY_R))
	play.input(_key(KEY_4))
	eq(play.view.hint, "Ainda não aprendeu esta forma", "o motivo aparece")
	play.input(_key(KEY_R))
	play.input(_key(KEY_ESCAPE))
	eq([play.view.wheel_open, hud.api.sent.filter(func(call: Array) -> bool: return call[0] != "list")], [false, []], "Esc fecha sem escolher nem usar")
	hud.free()


## #1361: quem corre não carrega nada: sem a concentração do dado a tecla não é do painel nem aparece; o fôlego tem a barra dele.
func test_a_runner_has_breath_and_nothing_to_concentrate() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	var runner: Dictionary = VIEW.duplicate(true)
	runner["charges"] = false
	runner["breath"] = 0.5
	runner.powers[2].effects = ["movement.sprint:260"]
	var before: Vector2 = play.view.panel_size()
	play.view.set_view(runner)
	hud.api.sent.clear()
	check(not play.input(_key(KEY_F)), "F não é do painel")
	check(not play.input(_key(KEY_X)) and not play.input(_key(KEY_H)) and not play.input(_key(KEY_N)), "nem X, H e N")
	eq(hud.api.sent, [], "e nada vai ao motor")
	check(not play.view._foot().contains("concentrar") and not play.view._foot().contains("carregar") and play.view._foot().contains("Shift 2×"), play.view._foot())
	eq(play.view.breath, 0.5, "o fôlego do motor")
	check(play.view.panel_size().y > before.y, "e o lugar da barra")
	runner.erase("breath")
	play.view.set_view(runner)
	eq(play.view.breath, -1.0, "sem fôlego no dado, sem barra")
	eq(play.view.panel_size().y, before.y, "e o painel tem a altura de sempre")
	hud.free()


## #1361: doze formas não cabem numa roda legível: ela vira página pela roda do mouse e pelo 9.
func test_a_full_wheel_has_pages() -> void:
	var made: Array = await _play()
	var play = made[1]
	var many: Dictionary = VIEW.duplicate(true)
	for i in 11:
		many.forms.append({"id": "f%d" % i, "known": true, "active": false, "usable": true, "readyInMs": 0})
	play.view.set_view(many)
	play.input(_key(KEY_R))
	play._process(0.3)
	eq([play.view.wheel_pages(), play.view.wheel_entries().size()], [2, 8], "oito por página")
	var wheel := InputEventMouseButton.new()
	wheel.button_index = MOUSE_BUTTON_WHEEL_DOWN
	wheel.pressed = true
	play.input(wheel)
	eq(play.view.wheel_entries().size(), 7, "a segunda")
	play.input(_key(KEY_9))
	eq(play.view.wheel_page, 0, "e volta")
	made[0].free()


## Revisão do #698, item 3: o soltar da tecla não chega com painel aberto, texto em edição, janela sem foco ou corpo largado: tudo se solta
## sozinho, a carga é avisada ao motor e nenhum poder sai.
func test_what_is_held_lets_go_when_the_keys_stop_coming() -> void:
	for why in ["painel", "digitando", "sem foco", "sem corpo", "saiu"]:
		var made: Array = await _play()
		var hud = made[0]
		var play = made[1]
		hud.api.sent.clear()
		play.input(_key(KEY_F))
		play.input(_key(KEY_R))
		check(play.view.wheel_open, "%s: a roda aberta" % why)
		match why:
			"painel":
				hud.popup = true
			"digitando":
				hud.writing = true
			"sem corpo":
				hud.is_active = false
			"sem foco":
				play.notification(Node.NOTIFICATION_APPLICATION_FOCUS_OUT)
			"saiu":
				hud.remove_child(play)
		if why != "saiu":
			play._process(0.016)
			play._process(0.016)
		eq(hud.api.sent.filter(func(call: Array) -> bool: return call[0] != "list"), [["charge", true], ["charge", false]], "%s: a carga para uma vez e nenhum poder sai" % why)
		check(not play.view.wheel_open, "%s: a roda fecha" % why)
		if why == "saiu":
			play.free()
		else:
			play.input(_key(KEY_R, false))
			play.input(_key(KEY_F, false))
			eq(hud.api.sent.filter(func(call: Array) -> bool: return call[0] != "list").size(), 2, "%s: soltar depois não usa nem repete" % why)
		hud.free()


## Revisão do #698, item 9: no voo a tecla do pulo sobe, a de descer desce, e soltar fica na altura de agora (o `z` do motor).
func test_flying_goes_up_and_down_with_the_height_of_the_engine() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	var view: Dictionary = VIEW.duplicate(true)
	view.powers[1].effects = ["movement.flight:4", "movement.ascend:30:6:1"]
	play.view.set_view(view)
	hud.api.answer = {"ok": true, "status": 200, "body": {"powers": view}}
	hud.api.sent.clear()
	check(not play.input(_key(KEY_SPACE)), "no chão o pulo é do jogo")
	play.live = func() -> Dictionary: return {"manifested": true, "form": "", "charge": 0.0, "energy": 9.0, "energy_max": 10.0, "casts": [], "air": {"kind": "flight", "height": 12.34}}
	check(play.input(_key(KEY_SPACE)), "no ar é do voo")
	await tree.create_timer(0.25).timeout
	play.input(_key(KEY_SPACE, false))
	play.input(_key(KEY_CTRL))
	play.input(_key(KEY_CTRL, false))
	eq(hud.api.sent, [["height", "p-orbe", 30.0], ["stay", "p-orbe"], ["height", "p-orbe", 0.0], ["stay", "p-orbe"]], "sobe até o teto do poder, para, desce até o chão, para; parar não leva a altura daqui, que chega atrasada")
	play.input(_key(KEY_SPACE))
	await tree.create_timer(0.25).timeout
	hud.popup = true
	play._process(0.016)
	eq(hud.api.sent[-1], ["stay", "p-orbe"], "abrir um painel para a subida")
	hud.free()


func test_the_refusal_of_the_engine_is_shown() -> void:
	var made: Array = await _play()
	made[0].api.answer = {"ok": false, "status": 409, "body": {"error": "conflict: energy: a reserva não chega (pede 30)"}}
	await made[1].use("p-feixe")
	eq(made[1].view.hint, "A reserva não chega (pede 30)", "o motivo, em gente")
	made[0].free()


func test_the_panel_fits_every_window_and_covers_nothing() -> void:
	var many: Dictionary = VIEW.duplicate(true)
	for i in 9:
		many.powers.append({"id": "extra-%d" % i, "mode": "Active", "readyInMs": 0, "usable": true})
	for size in [Vector2(1280, 720), Vector2(1600, 900), Vector2(1920, 1080)]:
		for list in [VIEW, many]:
			var host := Control.new()
			host.size = size
			tree.root.add_child(host)
			var frame := PlayerFrame.new()
			host.add_child(frame)
			frame.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
			frame.visible = true
			var toasts := Toasts.new()
			toasts.compact = true
			host.add_child(toasts)
			frame.toasts = toasts
			var view := PowerHud.new()
			frame.add_child(view)
			frame.power_panel = view
			view.set_view(list)
			if list == many: # #1158: com o aviso do preço à vista também cabe
				view.confirm("x", {"name": "Feixe aurora", "price": {"dangerous": true, "death": 12.0, "text": "12% de chance de morrer, tira 16 de saúde, 5% de perder 20% da visão, cansaço 30"}})
			frame.set_body("Marina Albuquerque", "Parado", {"health": 100, "hunger": 52, "thirst": 100, "sleep": 92})
			frame.set_prompt("Sofá: Sentar")
			frame.set_combat(1500, "Block", 0)
			frame.set_hint_context(true, true)
			toasts.push("Agora o tempo corre em tempo real (1 segundo de jogo por segundo). As teclas F mudam a velocidade.")
			for i in 4:
				await tree.process_frame
			var rects: Dictionary = frame.hud_layout()
			var where := "%s com %d poderes" % [size, view.powers.size()]
			check(rects.has("powers") and rects.has("toast0"), "%s: painel e aviso à vista" % where)
			check(Rect2(Vector2.ZERO, size).encloses(rects.powers), "%s: cabe na tela %s" % [where, rects.powers])
			check(not (rects.powers as Rect2).intersects(PlayerFrame.middle_of(size)), "%s: fora do miolo %s" % [where, rects.powers])
			for key in rects:
				check(key == "powers" or not (rects[key] as Rect2).intersects(rects.powers), "%s: não cobre %s" % [where, key])
			host.free()


func test_the_wheel_sectors_and_the_keys_are_unique() -> void:
	eq(PowerHud.sector_at(Vector2(0, -30), 4), 0, "em cima")
	eq(PowerHud.sector_at(Vector2(30, 0), 4), 1, "à direita")
	eq(PowerHud.sector_at(Vector2(0, 30), 4), 2, "embaixo")
	eq(PowerHud.sector_at(Vector2(-30, 0), 4), 3, "à esquerda")
	for action in PlayPrefs.ACTIONS:
		for other in PlayPrefs.ACTIONS:
			check(action[2] == KEY_NONE or action[2] != other[2] or not PlayPrefs.clash(action[0], other[0]), "tecla repetida: %s e %s" % [action[0], other[0]])
	eq(PowerHud.label_of({"id": "raio-de_luz"}), "Raio de luz", "id escrito como gente")


## O corpo com um poder de voo; `air` é o que o motor diz do ar, e o teste muda.
func _flyer(air: Array) -> Array:
	var made: Array = await _play()
	var view: Dictionary = VIEW.duplicate(true)
	view.powers[1].effects = ["movement.ascend:30:6:1"]
	made[1].view.set_view(view)
	made[0].api.answer = {"ok": true, "status": 200, "body": {"powers": view, "use": {"applied": true}}}
	made[0].api.sent.clear()
	made[1].live = func() -> Dictionary: return {"manifested": true, "form": "", "charge": 0.0, "energy": 9.0, "energy_max": 10.0, "casts": [], "air": air[0]}
	return made


func _heights(hud) -> Array:
	return hud.api.sent.filter(func(call: Array) -> bool: return call[0] == "height").map(func(call: Array) -> float: return call[2])


## #1308: o primeiro toque é o pulo, na hora; o segundo decola baixo; segurado, segue subindo; solto, fica.
func test_two_taps_on_jump_take_off_and_holding_climbs() -> void:
	var air := [{}]
	var made: Array = await _flyer(air)
	var hud = made[0]
	var play = made[1]
	check(not play.input(_key(KEY_SPACE)), "o primeiro toque é o pulo de sempre, sem esperar o segundo")
	play.input(_key(KEY_SPACE, false))
	eq(_heights(hud), [], "um toque não voa")
	check(play.input(_key(KEY_SPACE)), "o segundo decola")
	for _i in 3:
		await tree.process_frame
	eq(_heights(hud), [play.HOVER_M], "decola baixo; antes de o corpo voar, não sobe")
	air[0] = {"kind": "flight", "height": 0.4}
	for _i in 3:
		await tree.process_frame
	eq(_heights(hud), [play.HOVER_M, 30.0], "com a tecla segurada, segue subindo")
	play.input(_key(KEY_SPACE, false))
	for _i in 3:
		await tree.process_frame
	eq(_heights(hud), [play.HOVER_M, 30.0, play.HOVER_M], "soltar rente ao chão para na altura da decolagem")
	air[0] = {}
	hud.busy = Acting.new()
	play.input(_key(KEY_SPACE))
	play.input(_key(KEY_SPACE, false))
	check(play.input(_key(KEY_SPACE)), "ocupado também: o primeiro toque para a ação, o segundo decola")
	play.input(_key(KEY_SPACE, false))
	for _i in 3:
		await tree.process_frame
	air[0] = {"kind": "flight", "height": 2.5}
	for _i in 3:
		await tree.process_frame
	air[0] = {}
	hud.api.sent.clear()
	play._steering = 0
	play._jump_at = Time.get_ticks_msec()
	play.input(_key(KEY_SPACE))
	play.input(_key(KEY_SPACE, false))
	for _i in 3:
		await tree.process_frame
	air[0] = {"kind": "flight", "height": 0.4}
	for _i in 3:
		await tree.process_frame
	eq(_heights(hud), [play.HOVER_M], "solto antes de o corpo voar, fica baixo: nenhuma ordem de subir")
	hud.free()


## Revisão da #1421: a pose chega depois da resposta. Solto depois dela, para; com uma janela aberta no meio, também não sobe.
func test_the_climb_of_the_take_off_always_ends_with_the_key() -> void:
	for lost in ["solta", "janela"]:
		var air := [{}]
		var made: Array = await _flyer(air)
		var hud = made[0]
		var play = made[1]
		play.input(_key(KEY_SPACE))
		play.input(_key(KEY_SPACE, false))
		play.input(_key(KEY_SPACE))
		for _i in 3:
			await tree.process_frame
			play._process(0.016) # o quadro que zerava a ordem de subir
		if lost == "janela":
			hud.popup = true
			play._process(0.016)
		air[0] = {"kind": "flight", "height": 6.0}
		for _i in 3:
			await tree.process_frame
		if lost == "janela":
			eq(_heights(hud), [play.HOVER_M], "a janela abriu antes: não sobe")
		else:
			play._process(0.016)
			play.input(_key(KEY_SPACE, false))
			for _i in 3:
				await tree.process_frame
			eq(hud.api.sent.filter(func(call: Array) -> bool: return call[0] in ["height", "stay"]).map(func(call: Array) -> Variant: return call[0] if call[0] == "stay" else call[2]),
				[play.HOVER_M, 30.0, "stay"], "soltar para onde está")
		eq([play._steering, play._want, play._launching], [0, 0, false], lost)
		hud.free()


## #1308: os dois toques separados demais, ou sem poder de voo, são dois pulos; no ar, um toque não sobe, segurar sobe e dois toques desligam o voo (#1361).
func test_slow_taps_and_bodies_that_do_not_fly_only_jump_and_two_taps_in_the_air_let_go() -> void:
	var air := [{}]
	var made: Array = await _flyer(air)
	var hud = made[0]
	var play = made[1]
	play.input(_key(KEY_SPACE))
	play._jump_at -= PlayPrefs.tap_ms + 1
	check(not play.input(_key(KEY_SPACE)), "devagar: outro pulo")
	air[0] = {"kind": "flight", "height": 5.0}
	hud.api.sent.clear()
	play.input(_key(KEY_SPACE))
	play.input(_key(KEY_SPACE, false))
	await tree.create_timer(0.25).timeout
	eq(hud.api.sent.filter(func(call: Array) -> bool: return call[0] in ["height", "solta"]), [], "um toque não dá tranco nem derruba")
	play._air_tap -= PlayPrefs.tap_ms + 1
	play.input(_key(KEY_SPACE))
	await tree.create_timer(0.25).timeout
	eq(_heights(hud), [30.0], "segurado, sobe")
	play.input(_key(KEY_SPACE, false))
	play._air_tap -= PlayPrefs.tap_ms + 1
	for _i in 2:
		play.input(_key(KEY_SPACE))
		play.input(_key(KEY_SPACE, false))
	for _i in 4:
		await tree.process_frame
	check(hud.api.sent.has(["solta", "p-orbe"]) and _heights(hud) == [30.0], "dois toques: o voo desliga no segundo: %s" % [hud.api.sent])
	air[0] = {}
	play.release()
	play.view.set_view(VIEW)
	hud.api.sent.clear()
	for _i in 2:
		check(not play.input(_key(KEY_SPACE)), "quem não voa: cada toque é um pulo")
	eq(_heights(hud), [], "e nada vai ao motor")
	hud.free()


## #1308: no controle, os mesmos dois toques no A; B desce.
func test_the_controller_takes_off_with_a_and_comes_down_with_b() -> void:
	var air := [{}]
	var made: Array = await _flyer(air)
	var hud = made[0]
	var play = made[1]
	for button in [JOY_BUTTON_A, JOY_BUTTON_A]:
		play.input(_pad_button(button))
		play.input(_pad_button(button, false))
	for _i in 3:
		await tree.process_frame
	eq(_heights(hud)[0], play.HOVER_M, "decolou")
	air[0] = {"kind": "flight", "height": 5.0}
	hud.api.sent.clear()
	check(play.input(_pad_button(JOY_BUTTON_B)), "B é do voo")
	eq(_heights(hud), [0.0], "e desce até o chão")
	hud.free()


func _pad_button(button: int, pressed := true) -> InputEventJoypadButton:
	var event := InputEventJoypadButton.new()
	event.button_index = button as JoyButton
	event.pressed = pressed
	return event


## Revisão do #698, D5: quem pousa com a tecla de descer segurada volta a voar com a tecla valendo na primeira vez.
func test_landing_with_the_key_held_does_not_eat_the_next_press() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	var view: Dictionary = VIEW.duplicate(true)
	view.powers[1].effects = ["movement.ascend:30:6:1"]
	play.view.set_view(view)
	hud.api.answer = {"ok": true, "status": 200, "body": {"powers": view}}
	var air := [{"kind": "flight", "height": 5.0}]
	play.live = func() -> Dictionary: return {"manifested": true, "form": "", "charge": 0.0, "energy": 9.0, "energy_max": 10.0, "casts": [], "air": air[0]}
	play.input(_key(KEY_CTRL))
	air[0] = {}
	play._process(0.016) # pousou
	play.input(_key(KEY_CTRL, false)) # soltou no chão
	air[0] = {"kind": "flight", "height": 8.0}
	hud.api.sent.clear()
	play._process(0.016)
	play.input(_key(KEY_CTRL))
	eq(hud.api.sent.filter(func(call: Array) -> bool: return call[0] == "height"), [["height", "p-orbe", 0.0]], "desce já na primeira")
	hud.free()


## Revisão do #698, D8: carga e subida apertadas com outro pedido no ar esperam a vez, na ordem; o que já foi solto não chega atrasado.
func test_keys_pressed_while_a_request_is_out_are_not_lost() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	hud.api.sent.clear()
	play._busy = true
	play.input(_key(KEY_F))
	eq(hud.api.sent, [], "um pedido por vez")
	play._busy = false
	await tree.process_frame
	await tree.process_frame
	eq(hud.api.sent, [["charge", true]], "a carga sai quando o outro volta")
	play._busy = true
	play.input(_key(KEY_F, false))
	play.input(_key(KEY_F))
	play.input(_key(KEY_F, false))
	play._busy = false
	for _i in 4:
		await tree.process_frame
	eq(hud.api.sent[-1], ["charge", false], "e termina solta, como a tecla")
	hud.api.sent.clear()
	var view: Dictionary = VIEW.duplicate(true)
	view.powers[1].effects = ["movement.ascend:30:6:1"]
	play.view.set_view(view)
	hud.api.answer = {"ok": true, "status": 200, "body": {"powers": view}}
	play.live = func() -> Dictionary: return {"manifested": true, "form": "", "charge": 0.0, "energy": 9.0, "energy_max": 10.0, "casts": [], "air": {"kind": "flight", "height": 5.0}}
	play._busy = true
	play.input(_key(KEY_SPACE))
	await tree.create_timer(0.25).timeout
	play._busy = false
	await tree.process_frame
	await tree.process_frame
	eq(hud.api.sent, [["height", "p-orbe", 30.0]], "a subida também")
	play._busy = true
	play.input(_key(KEY_SPACE, false))
	play.input(_key(KEY_SPACE))
	play.release() # o painel abriu
	play._busy = false
	hud.api.sent.clear()
	for _i in 4:
		await tree.process_frame
	check(not hud.api.sent.has(["height", "p-orbe", 30.0]), "a subida que já foi solta não chega atrasada (%s)" % [hud.api.sent])
	hud.free()


## #698, acabamento: o nome é o do motor (`name`, opcional) para poder e forma; sem ele, o do bloco `Presentation`; e só então o id.
func test_the_name_of_the_engine_comes_first() -> void:
	var made: Array = await _play()
	var view: Dictionary = VIEW.duplicate(true)
	eq(made[1].view.powers[0].name, "P feixe", "sem nome: o id escrito como gente")
	eq(made[1].view.forms[1].name, "Forma solar", "forma sem nome do motor: a do dado")
	view.powers[0].name = "Lança de aurora"
	view.forms[0].name = "Coroa do meio-dia"
	view.forms[1].name = null
	made[1].view.set_view(view)
	eq(made[1].view.powers[0].name, "Lança de aurora", "o poder")
	eq(made[1].view.forms[1].name, "Coroa do meio-dia", "a forma")
	eq(made[1].view.forms[2].name, "Forma abissal", "nulo vale como falta")
	made[0].free()


## #698, acabamento: com poder no corpo e nada acontecendo, o painel não processa; o observável que chega o acorda e ele torna a dormir.
func test_the_panel_sleeps_until_something_happens() -> void:
	var made: Array = await _play()
	var play = made[1]
	play.process_mode = Node.PROCESS_MODE_INHERIT
	check(await wait_until(func() -> bool: return not play.is_processing(), 900), "sem nada a fazer, para")
	var asked := [0]
	play.live = func() -> Dictionary:
		asked[0] += 1
		return {"manifested": true, "form": "", "charge": 0.0, "energy": 9.0, "energy_max": 100.0, "casts": [], "air": {}}
	for _i in 20:
		await tree.process_frame
	eq(asked[0], 0, "20 quadros, nenhuma consulta ao corpo")
	play.wake()
	await tree.process_frame
	await tree.process_frame
	eq(play.view.energy, 9.0, "o que chegou vai para a tela")
	check(await wait_until(func() -> bool: return not play.is_processing(), 900), "e volta a dormir")
	made[0].free()


func test_a_use_says_whether_it_happened() -> void:
	var made: Array = await _play()
	eq(await made[1].use("p-feixe"), "", "o motor aplicou")
	made[0].api.answer = {"ok": true, "status": 200, "body": {"powers": VIEW, "use": {"applied": false, "reason": "conflict: energy: a reserva não chega"}}}
	eq(await made[1].use("p-feixe"), "A reserva não chega", "recusado: o porquê")
	made[0].api.answer = {"ok": false, "status": 409, "body": {"error": "conflict: formId: ainda não aprendeu esta forma"}}
	check("aprendeu" in await made[1].change_form("abissal"), "a forma também")
	made[0].free()


## #1361: quem só tem fôlego não tem o arco da energia, e correndo o fôlego está só no medidor do centro.
func test_breath_has_no_ring_and_shows_in_one_place() -> void:
	var made: Array = await _play()
	var view = made[1].view
	var runner := {"energy": 0.0, "energyMax": 0.0, "charges": false, "breath": 0.5, "forms": [], "powers": [
		{"id": "passo", "mode": "Passive", "effects": ["movement.sprint:260"]}, {"id": "salto", "mode": "Active", "effects": ["movement.leap:30:12"]}]}
	view.set_view(runner)
	check(not view._has_ring(), "sem reserva, sem arco")
	eq(view.wheel_entries().map(func(e: Dictionary) -> String: return e.power.id), ["salto"], "o passivo não ocupa lugar da roda")
	var still: Vector2 = view.panel_size()
	check(view._has_bar(), "parado, a barra é do painel")
	view.gauged = true
	check(not view._has_bar() and view.panel_size().y < still.y, "correndo, ela é do centro")
	made[0].free()


## #1361: quem ganhou pelo catálogo a corrida, o raio e o voo: a roda tem o raio e o voo, nunca a corrida nem o corpo que veio junto; só a corrida, e não há o que carregar.
func test_the_gifted_runner_has_the_same_wheel_and_no_charge() -> void:
	var made: Array = await _play()
	var view = made[1].view
	var run := [{"id": "corpo-de-corredor", "mode": "Passive", "effects": ["attribute.reaction-speed:2", "combat.resist:impact:55"]},
		{"id": "passo-do-poente", "mode": "Passive", "effects": ["movement.sprint:260"]}]
	view.set_view({"energy": 0.0, "energyMax": 0.0, "charges": false, "breath": 1.0, "forms": [], "powers": run})
	check(not view.charges and view.sprints and view.visible, "sem carga, e o rodapé ensina os dois toques")
	eq(view.wheel_entries(), [], "a corrida não está na roda")
	view.set_view({"energy": 100.0, "energyMax": 100.0, "charges": true, "breath": 1.0, "forms": [], "powers": run + [
		{"id": "raio-de-quartzo", "mode": "Active", "effects": ["combat.beam:luz:70:26"]}, {"id": "voo-do-poente", "mode": "Active", "effects": ["movement.ascend:80:14"]}]})
	eq(view.wheel_entries().map(func(e: Dictionary) -> String: return e.power.id), ["raio-de-quartzo", "voo-do-poente"], "só o que se aperta")
	made[0].free()


## #1361: o desenho diz o que o poder faz, pelo efeito dele, nunca pelo nome.
func test_the_icon_comes_from_what_the_power_does() -> void:
	const Icons := preload("res://Scenes/power/power_icons.gd")
	for pair in [[["movement.sprint:260"], "", "run"], [["movement.leap:30:12"], "aura", "leap"], [["movement.ascend:80:14"], "trail", "wings"], [["combat.beam:calor:70:26"], "eyes", "eyes"],
			[["combat.beam:calor:70:26"], "", "beam"], [["attribute.strength:2"], "", "fist"], [["mind.read"], "", "mind"], [["algo.novo"], "", ""]]:
		eq(Icons.kind_of(pair[0], pair[1]), pair[2], str(pair[0]))


## #1361: o nome comprido parte em duas linhas e nenhum texto da roda passa da borda, com qualquer número de lugares.
func test_long_names_fit_inside_the_wheel() -> void:
	var made: Array = await _play()
	var view = made[1].view
	var font: Font = view.get_theme_default_font()
	eq(view.split_name("Calor nos olhos", font, 13, 60.0), ["Calor nos", "olhos"] as Array[String], "parte no espaço")
	eq(view.split_name("Salto", font, 13, 20.0), ["Salto"] as Array[String], "uma palavra só não parte")
	for n in range(1, 9):
		for i in n:
			var at: Vector2 = Vector2.from_angle(-PI / 2.0 + TAU / n * i) * (view.WHEEL_HOLE + view.WHEEL_R) * 0.52 + Vector2(0, 26)
			var half: float = view._room(at, TAU / n) / 2.0
			check(Vector2(absf(at.x) + half, at.y).length() <= view.WHEEL_R, "%d de %d passa da borda" % [i, n])
	made[0].free()


## #1308: as teclas que não cabem numa linha descem para outra, e o painel cresce; ao mudarem, a medida guardada se refaz.
func test_keys_that_do_not_fit_get_another_line() -> void:
	var made: Array = await _flyer([{}])
	var view = made[1].view
	view.flying = false
	view.sprints = false
	view.charges = false
	var short: float = view.panel_size().y
	view.sprints = true
	view.charges = true
	var long: float = view.panel_size().y
	check(long > short, "outra linha: %s > %s em \"%s\"" % [long, short, view._keys()])
	view.sprints = false
	view.charges = false
	eq(view.panel_size().y, short, "e volta")
	made[0].free()
