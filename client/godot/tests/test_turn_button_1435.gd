extends "res://tests/test_base.gd"
## #1435: «Pular para a volta» à vista e clicável: a faixa da vida dupla, os pedidos de socorro, os avisos e a faixa de pausa dividem o alto da tela com ele sem se sobrepor.

const PlayerFrame := preload("res://Scenes/player_frame.gd")
const SecretView := preload("res://Scenes/secret_view.gd")
const EmergencyView := preload("res://Scenes/emergency_view.gd")
const WaitLine := preload("res://Scenes/incursion_wait.gd")
const RiftStep := preload("res://Scenes/dev/rift_step.gd")
const S := preload("res://tests/test_street_life.gd")
const Toasts := preload("res://Scenes/toasts.gd")
const SIZES := [Vector2i(1600, 900), Vector2i(1920, 1080), Vector2i(3440, 1440)]
const AWAY := {"job": {"away": true}}


class Hud:
	extends RefCounted
	var is_active := true


class Store:
	extends RefCounted
	var emergencies := {1: {"kind": "fire"}}


class App:
	extends RefCounted
	var player_frame
	var toasts
	var player_hud := Hud.new()
	var store := Store.new()


## Os avisos ficam no alto, onde o jogo os põe fora do modo jogador: o pior caso para o botão.
class Frame:
	extends PlayerFrame
	func place_toasts() -> void:
		pass


var skipped := 0


func _top(size: Vector2i) -> Array:
	var port := SubViewport.new()
	port.size = size
	tree.root.add_child(port)
	var ui := Control.new()
	ui.mouse_filter = Control.MOUSE_FILTER_IGNORE
	ui.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	port.add_child(ui)
	var app := App.new()
	var frame := Frame.new()
	app.player_frame = frame
	ui.add_child(frame)
	frame.visible = true
	frame.skip_requested.connect(func(): skipped += 1)
	app.toasts = Toasts.new()
	app.toasts.set_anchors_preset(Control.PRESET_CENTER_TOP)
	app.toasts.offset_left = -300
	app.toasts.offset_right = 300
	app.toasts.offset_top = 64
	app.toasts.offset_bottom = 240
	ui.add_child(app.toasts)
	frame.toasts = app.toasts
	var secret := SecretView.attach(app, ui)
	secret._left = 1e9 # aqui ninguém pergunta ao motor
	secret.tell(1, {"masked": false, "watchers": 0, "known": []})
	var emergency := EmergencyView.attach(app, ui)
	emergency._left = 1e9
	var wait := WaitLine.new()
	wait.app = app
	ui.add_child(wait)
	return [port, frame, secret, emergency, app, wait]


func _apart(what: String, pieces: Dictionary, size: Vector2i) -> void:
	var names := pieces.keys()
	for i in names.size():
		var one: Rect2 = pieces[names[i]].get_global_rect()
		check(one.size.y > 8.0 and Rect2(Vector2.ZERO, size).encloses(one), "%s, %s: %s fora da tela: %s" % [size, what, names[i], one])
		for k in range(i + 1, names.size()):
			var other: Rect2 = pieces[names[k]].get_global_rect()
			check(not one.intersects(other), "%s, %s: %s %s cobre %s %s" % [size, what, names[i], one, names[k], other])


func _settle() -> void:
	for i in 6:
		await tree.process_frame


func _click(port: SubViewport, at: Vector2) -> void:
	for down in [true, false]:
		var event := InputEventMouseButton.new()
		event.button_index = MOUSE_BUTTON_LEFT
		event.pressed = down
		event.position = at
		event.global_position = at
		port.push_input(event, true)


func test_the_skip_button_is_never_covered_and_takes_the_click() -> void:
	for size: Vector2i in SIZES:
		var made := _top(size)
		var frame = made[1]
		frame.can_skip_time = true
		frame._set_turn_buttons(AWAY)
		await _settle()
		var pieces := {"botão": frame.turn_box, "vida dupla": made[2]}
		check(frame.skip_button.is_visible_in_tree() and made[2].visible, "os dois aparecem")
		_apart("expediente", pieces, size)

		made[5].tell({"waiting": true, "days": 20}, null)
		await _settle()
		pieces["colisão"] = made[5]
		_apart("com a espera da colisão", pieces, size)

		made[3].tell({"alerts": [{"id": 1, "kind": "fire", "text": "Fogo na padaria", "left": 30}]})
		made[4].toasts.clear_events()
		await _settle()
		pieces["avisos"] = made[4].toasts.get_child(0)
		pieces["socorro"] = made[3]
		_apart("com aviso e socorro", pieces, size)

		frame.blocked = true
		await _settle()
		check(frame.pause_band.visible, "a faixa de pausa aparece")
		pieces["pausa"] = frame.pause_band
		_apart("pausado", pieces, size)

		frame.return_panel.open({"name": "Marina", "daysAway": 400, "ageYears": 31, "employed": false, "mourned": [{"name": "Rafael", "tie": "marido"}]})
		await _settle()
		pieces["volta"] = frame.return_panel
		_apart("com o painel da volta", pieces, size)

		skipped = 0
		for part: float in [0.1, 0.5, 0.9]: # no alto, no meio e embaixo do botão
			var rect: Rect2 = frame.skip_button.get_global_rect()
			_click(made[0], rect.position + rect.size * part)
			await tree.process_frame
		eq(skipped, 3, "%s: o clique chega ao botão inteiro" % size)
		made[0].free()


func test_without_the_button_everything_stays_where_it_was() -> void:
	var made := _top(Vector2i(1920, 1080))
	await _settle()
	eq(made[2].offset_top, SecretView.TOP, "a vida dupla no lugar de sempre")
	made[2].visible = false
	made[1].blocked = true
	await _settle()
	eq(made[1].pause_band.offset_top, PlayerFrame.PAUSE_BAND_TOP, "e a faixa de pausa também")
	made[0].free()


## A árvore do jogo (`app_ui.gd`, `incursion_sky.gd`), e não uma montada aqui: quem nascer em outra camada sai da pilha e aparece nesta conta.
func test_in_the_game_tree_the_wait_line_covers_nothing() -> void:
	var list := RiftStep.body(0.6, 0.9, Vector3(15, 15, 16))
	list[0].waiting = true
	list[0].daysLeft = 20
	var fake = S.transport()
	fake.on("GET /multiverse/incursions", {"status": 200, "body": list})
	fake.on("GET /multiverse/universes", {"status": 200, "body": [{"id": "aqui", "isCurrent": true, "kind": "branch"}, {"id": "outro", "kind": "foreign"}]})
	fake.on("GET /multiverse/jobs/current", {"status": 404, "body": null})
	var app = await S.T.make_app(tree, fake)
	for i in 4:
		await app.incursion_sky.ask()
	var frame = app.player_frame
	var layer: Node = frame.get_parent()
	var wait: Control = app.incursion_sky._wait
	var secret = layer.get_node("SecretView")
	var emergency = layer.get_node("EmergencyView")
	for one in [secret, emergency]:
		one._left = 1e9 # aqui ninguém pergunta ao motor
	frame.visible = true
	frame.can_skip_time = true
	frame._set_turn_buttons(AWAY)
	secret.tell(1, {"masked": false, "watchers": 0, "known": []})
	app.player_hud.is_active = true
	emergency.tell({"alerts": [{"id": 1, "kind": "fire", "text": "Fogo na padaria", "left": 30}]})
	frame.return_panel.open({"name": "Marina", "daysAway": 400, "ageYears": 31, "employed": false})
	await _settle()
	var pieces := {"botão": frame.turn_box, "colisão": wait, "vida dupla": secret, "socorro": emergency, "pausa": frame.pause_band, "volta": frame.return_panel}
	for key in pieces:
		check(pieces[key].is_visible_in_tree(), "%s à vista" % key)
	_apart("no jogo", pieces, Vector2i(app.get_viewport().get_visible_rect().size))
	app.queue_free()
