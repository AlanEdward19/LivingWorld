extends "res://tests/test_base.gd"
## #1087: na descida até uma cidade, o mapa só reaparece com ela montada. Antes ela era pedida depois do pouso e as casas brotavam na frente
## do jogador.

const Kit := preload("res://tests/cosmos_kit.gd")
const View := preload("res://Scenes/cosmos/cosmos_view.gd")


## A vista parada no planeta, já a caminho da cidade `c1`.
func _on_the_way() -> Node:
	var view: Node = await Kit.view(tree)
	view.set_process(false)
	view.camera.level = 1.0
	view.camera.goal = 1.0
	view.step(Kit.DT)
	view.go_to({"kind": "city", "id": "c1"})
	return view


func _drop(view: Node) -> void:
	view.queue_free()
	await tree.process_frame
	await tree.process_frame


func test_the_map_never_shows_before_the_city_is_built() -> void:
	var view := await _on_the_way()
	var closed: Array = []
	view.closed.connect(func() -> void: closed.append(true))
	view.host.built = false
	view.host.held.clear()
	for i in int(5.0 / Kit.DT):
		view.step(Kit.DT)
	eq(view.host.called, ["c1"], "a cidade é pedida uma vez, ainda do alto")
	check(view.host.held.all(func(h: Array) -> bool: return h[2]), "e o mapa segue coberto enquanto ela não está pronta")
	check(absf(view.camera.level - View.CITY_HOLD) < 0.02, "a câmera espera no alto")
	view.host.built = true
	for i in int(20.0 / Kit.DT):
		if not closed.is_empty():
			break
		view.step(Kit.DT)
	eq(view.host.settled, 1, "a câmera do mapa vai para a cidade")
	check(not closed.is_empty(), "e a descida termina")
	await _drop(view)


func test_a_ready_city_does_not_slow_the_descent() -> void:
	var view := await _on_the_way()
	var closed: Array = []
	view.closed.connect(func() -> void: closed.append(true))
	var stopped := 0
	for i in int(20.0 / Kit.DT):
		if not closed.is_empty():
			break
		var before: float = view.camera.level
		view.step(Kit.DT)
		if view.camera.level > 0.1 and view.camera.level < 0.9 and absf(view.camera.level - before) < 1e-5:
			stopped += 1
	check(not closed.is_empty(), "chega")
	check(stopped < 6, "sem parar no meio (%d quadros parados)" % stopped)
	await _drop(view)


func test_a_silent_server_does_not_hold_the_player_forever() -> void:
	var view := await _on_the_way()
	var closed: Array = []
	view.closed.connect(func() -> void: closed.append(true))
	view.host.built = false
	for i in int((View.CITY_PATIENCE_S + 15.0) / Kit.DT):
		if not closed.is_empty():
			break
		view.step(Kit.DT)
	check(not closed.is_empty(), "depois da espera a viagem termina no mapa")
	eq(view.host.late.size(), 1, "e quem joga é avisado")
	await _drop(view)


func test_changing_your_mind_gives_the_world_map_back() -> void:
	var view := await _on_the_way()
	view.host.built = false
	var low: float = view.camera.low
	for i in 30:
		view.step(Kit.DT)
	view.go_level(2.0)
	for i in 30:
		view.step(Kit.DT)
	eq(view.host.called, ["c1", ""], "a cidade é largada")
	eq(view.camera.hold, -INF, "nada mais prende a câmera")
	check(absf(view.camera.low - low) < 1e-6, "e a volta para casa acaba onde acabava")
	await _drop(view)


## Presa no alto à espera da cidade, a câmera ainda obedece: a roda para cima, a roda para baixo e o Esc tiram dali.
func _held() -> Node:
	var view := await _on_the_way()
	view.host.built = false
	for i in int(5.0 / Kit.DT):
		view.step(Kit.DT)
	return view


func test_the_wheel_up_leaves_the_wait() -> void:
	var view := await _held()
	var from: float = view.camera.level
	view.zoom(4.0)
	for i in int(2.0 / Kit.DT):
		view.step(Kit.DT)
	check(view.camera.level > from + 0.2, "sobe na hora")
	eq(view.host.called, ["c1", ""])
	await _drop(view)


func test_the_wheel_down_and_escape_land_on_the_world_map() -> void:
	for way in ["roda", "esc"]:
		var view := await _held()
		var closed: Array = []
		view.closed.connect(func() -> void: closed.append(true))
		view.host.back = false
		if way == "roda":
			view.zoom(-1.0)
		else:
			view.hud.card.hide_card()
			var key := InputEventKey.new()
			key.keycode = KEY_ESCAPE
			key.pressed = true
			view._key(key)
		view.host.held.clear()
		for i in 60:
			view.step(Kit.DT)
		check(view.host.held.all(func(h: Array) -> bool: return h[2]), "%s: a cidade pela metade não aparece" % way)
		view.host.back = true
		for i in int(12.0 / Kit.DT):
			if not closed.is_empty():
				break
			view.step(Kit.DT)
		check(not closed.is_empty(), "%s: com o mapa de volta a descida termina sozinha" % way)
		await _drop(view)
