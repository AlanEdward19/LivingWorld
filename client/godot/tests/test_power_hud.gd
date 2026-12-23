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
	var answer: Dictionary = {}
	func player_powers(_p: String) -> Dictionary:
		sent.append(["list"])
		return {"ok": true, "status": 200, "body": VIEW}
	func player_power_use(_p: String, id: String, npc: int = -1, cell: Variant = null) -> Dictionary:
		sent.append(["use", id, npc, cell])
		return answer
	func player_power_charge(_p: String, on: bool) -> Dictionary:
		sent.append(["charge", on])
		return answer
	func player_power_form(_p: String, id: String) -> Dictionary:
		sent.append(["form", id])
		return answer


class FakeHud extends Node:
	var api = FakeApi.new()
	var player_id := "p1"
	var is_active := true
	var world_rate := 1.0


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


func test_keys_use_powers_charge_and_change_form() -> void:
	var made: Array = await _play()
	var hud = made[0]
	var play = made[1]
	play.aim = func() -> Dictionary: return {"npc": 9}
	hud.api.sent.clear()
	check(play.input(_key(KEY_X)), "a tecla dos poderes é do painel")
	check(play.input(_key(KEY_2)), "e arma os números")
	check(play.input(_key(KEY_X, false)), "solta")
	eq(hud.api.sent, [["use", "p-orbe", 9, null]], "X+2 usa o segundo em quem está sob a mira, uma vez")
	eq(play.view.powers[1].ready_ms, 2000.0, "a recarga da resposta aparece")
	check(not play.input(_key(KEY_2)), "sem a tecla, o número é do jogo")
	hud.api.sent.clear()
	play.aim = func() -> Dictionary: return {"cell": Vector2i(4, 7)}
	play.input(_key(KEY_X))
	play.input(_key(KEY_X, false))
	eq(hud.api.sent, [["use", "p-orbe", -1, Vector2i(4, 7)]], "um toque repete o último, na célula à frente")
	hud.api.sent.clear()
	play.input(_key(KEY_H))
	play.input(_key(KEY_H, false))
	eq(hud.api.sent, [["charge", true], ["charge", false]], "segurar carrega, soltar para")
	hud.api.sent.clear()
	play.input(_key(KEY_N))
	check(play.view.wheel_open, "a roda abre")
	var motion := InputEventMouseMotion.new()
	motion.relative = Vector2(60, 25)
	check(play.input(motion), "com a roda aberta o mouse é dela")
	eq(play.view.wheel_pick, 1, "à direita, a primeira forma")
	play.input(_key(KEY_N, false))
	eq(hud.api.sent, [["form", "solar"]], "soltar escolhe")
	play.input(_key(KEY_N))
	play.input(_key(KEY_3))
	eq(hud.api.sent.size(), 1, "forma que não se sabe não vira pedido")
	eq(play.view.hint, "Ainda não aprendeu esta forma", "o motivo aparece")
	play.input(_key(KEY_N))
	play.input(_key(KEY_ESCAPE))
	check(not play.view.wheel_open and hud.api.sent.size() == 1, "Esc fecha sem escolher")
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
			frame.set_body("Marina Albuquerque", "Parado", {"health": 100, "hunger": 52, "thirst": 100, "sleep": 92})
			frame.set_prompt("Sofá: Sentar")
			frame.set_combat(1500, "Block", 0)
			frame.set_hint_context(true, true)
			toasts.push("Agora o tempo corre em tempo real (1 segundo de jogo por segundo). As teclas de número mudam a velocidade.")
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
	var used := {}
	for action in PlayPrefs.ACTIONS:
		check(not used.has(action[2]), "tecla repetida em %s" % action[0])
		used[action[2]] = true
	eq(PowerHud.label_of({"id": "raio-de_luz"}), "Raio de luz", "id escrito como gente")
