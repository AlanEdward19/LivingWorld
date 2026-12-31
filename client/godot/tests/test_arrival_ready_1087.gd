extends "res://tests/test_base.gd"
## #1087: na descida até uma cidade, o mapa só reaparece com ela montada. Antes ela era pedida depois do pouso e as casas brotavam na frente
## do jogador.

const Kit := preload("res://tests/cosmos_kit.gd")
const View := preload("res://Scenes/cosmos/cosmos_view.gd")
const Host := preload("res://Scenes/cosmos/cosmos_host.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const Grid := preload("res://Scenes/grid.gd")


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
	var tall: float = view.camera.height
	view.zoom(1.0) # #1376: um clique só já basta
	view.step(Kit.DT)
	eq(view.host.called, ["c1", ""], "no quadro seguinte a cidade é dispensada")
	for i in int(6.0 / Kit.DT):
		view.step(Kit.DT)
	check(absf(view.camera.height / tall - 1.18) < 0.02, "sobe um passo e fica: nada o puxa de volta (%.3f)" % (view.camera.height / tall))
	for i in 12: # e segue subindo; eram 4 cliques do passo antigo
		view.zoom(1.0)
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
			view.back() # #1376: o Esc chega aqui por `Shortcuts`, depois das janelas abertas por cima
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


## Só o que `settle_city` lê do jogo: a câmera do mapa e o meio da cidade, que vem do plano (altura 0).
class HillTown:
	extends RefCounted
	var rig: Node3D
	func city_center() -> Vector3:
		return Vector3(20.0, 0.0, 12.0)


## #308: numa cidade fora da altura zero, a câmera chega mirando o chão dela, e não o plano por baixo da serra.
func test_the_arrival_aims_at_the_ground_of_a_town_up_the_hill() -> void:
	var kept := [Grid.hills, Grid.hill_nx, Grid.hill_ny, Grid.hill_top]
	var app := HillTown.new()
	app.rig = CameraRig.new()
	app.rig.add_child(Node3D.new())
	tree.root.add_child(app.rig)
	var host := Host.new(app)
	Grid.clear_hills()
	host.settle_city()
	eq(app.rig.target, Vector3(20.0, 0.0, 12.0), "no mundo plano, o meio da cidade")
	var corners := PackedFloat32Array()
	for y in 41:
		for x in 41:
			corners.append(24.0 + 0.5 * x) # a encosta sobe para leste
	Grid.use_hills(corners.to_byte_array(), 40, 40)
	host.settle_city()
	check(Grid.lift_at(20.0, 12.0) > Grid.units(20.0), "o chão da cidade está bem acima do zero")
	check(absf(app.rig.target.y - Grid.lift_at(20.0, 12.0)) < 1e-4, "o alvo está no chão da cidade (%.2f, chão %.2f)" % [app.rig.target.y, Grid.lift_at(20.0, 12.0)])
	Grid.hills = kept[0]
	Grid.hill_nx = kept[1]
	Grid.hill_ny = kept[2]
	Grid.hill_top = kept[3]
	app.rig.queue_free()
	await tree.process_frame


## #1104: quem subiu de uma vila volta a ela por Casa, por Esc ou pela roda, com ela montada antes de aparecer; quem subiu do mapa volta ao mapa.
func test_home_escape_and_the_wheel_go_back_to_the_town_you_left() -> void:
	for left: String in ["c1", ""]:
		for way: String in ["casa", "esc", "roda"]:
			var view: Node = await Kit.view(tree)
			view.set_process(false)
			view.home_town = left
			view.camera.level = 1.0
			view.camera.goal = 1.0
			view.step(Kit.DT)
			var closed: Array = []
			var went: Array = []
			view.closed.connect(func() -> void: closed.append(true))
			view.arrived_city.connect(func(id: String) -> void: went.append(id))
			view.host.built = false
			view.host.held.clear()
			if way == "casa":
				view.go_home()
			elif way == "esc":
				view.back()
			for i in int(6.0 / Kit.DT):
				if not closed.is_empty():
					break
				if way == "roda" and i % 6 == 0:
					view.zoom(-1.0)
				view.step(Kit.DT)
			if left != "":
				eq(view.host.called, ["c1"], "%s: a vila é pedida uma vez, do alto" % way)
				check(view.host.held.all(func(h: Array) -> bool: return h[2]), "%s: nada dela se vê antes de estar montada" % way)
				view.host.built = true
			for i in int(15.0 / Kit.DT):
				if not closed.is_empty():
					break
				view.step(Kit.DT)
			check(not closed.is_empty(), "%s: a descida termina sozinha" % way)
			eq(went, ["c1"] if left != "" else [], "%s: na vila de onde se subiu, ou no mapa" % way)
			if left == "":
				eq(view.host.called, [], "%s: sem vila, nada é pedido" % way)
			await _drop(view)


func test_watching_something_on_the_map_does_not_go_back_to_the_town() -> void:
	var view: Node = await Kit.view(tree)
	view.set_process(false)
	view.home_town = "c1"
	view.camera.level = 1.0
	view.camera.goal = 1.0
	view.step(Kit.DT)
	view.go_world()
	view.step(Kit.DT)
	view.zoom(-1.0) # a roda não troca o que se escolheu ver pela vila de antes
	for i in 60:
		view.step(Kit.DT)
	eq([view.to_city, view.host.called], ["", []], "vai ao mapa, e não à vila")
	await _drop(view)


## #1104: a descida para casa cancelada com a roda e pedida de novo antes de o mapa voltar; e a de quem ia a outra cidade.
func test_asking_for_home_while_the_map_is_still_coming_back_ends_at_home() -> void:
	for first: String in ["c1", "c2"]:
		var view: Node = await Kit.view(tree)
		view.set_process(false)
		view.home_town = "c1"
		view.camera.level = 1.0
		view.camera.goal = 1.0
		view.step(Kit.DT)
		view.host.built = false
		if first == "c1":
			view.go_home()
		else:
			view.go_to({"kind": "city", "id": first})
		for i in 200:
			if view._asked != "":
				break
			view.step(Kit.DT)
		eq(view._asked, first, "a cidade foi pedida")
		if first == "c1":
			view.zoom(1.0)
			view.step(Kit.DT)
		view.go_home()
		var went: Array = []
		view.arrived_city.connect(func(id: String) -> void: went.append(id))
		for i in int(3.0 / Kit.DT):
			view.step(Kit.DT)
		view.host.built = true
		for i in int(25.0 / Kit.DT):
			if not went.is_empty():
				break
			view.step(Kit.DT)
		eq(went, ["c1"], "%s: pousa na vila de onde se subiu" % first)
		await _drop(view)


func _waiting_for(id: String) -> Node:
	var view: Node = await Kit.view(tree)
	view.set_process(false)
	view.home_town = "c1"
	view.camera.level = 1.0
	view.camera.goal = 1.0
	view.step(Kit.DT)
	view.host.built = false
	view.go_to({"kind": "city", "id": id})
	for i in int(6.0 / Kit.DT): # até parar no alto, à espera da cidade
		view.step(Kit.DT)
	check(view.camera.level < view.CITY_HOLD + 0.002 and view.cover >= 1.0, "%s: parada no alto (%.4f)" % [id, view.camera.level])
	return view


## #1104: Casa com a câmera já parada à espera de outra cidade; e, com a volta ainda pendente, o pedido seguinte vale mais que ela.
func test_home_from_the_waiting_height_and_the_next_wish_wins() -> void:
	var view: Node = await _waiting_for("c2")
	view.go_home()
	var went: Array = []
	view.arrived_city.connect(func(id: String) -> void: went.append(id))
	view.host.built = true
	for i in int(25.0 / Kit.DT):
		if not went.is_empty():
			break
		view.step(Kit.DT)
	eq(went, ["c1"], "volta à vila de onde se subiu")
	check("c1" in view.host.called and view.host.settled, "e com ela pedida do alto e montada: %s" % [view.host.called])
	await _drop(view)
	for wish: String in ["mapa", "planeta", "lugar"]:
		view = await _waiting_for("c2")
		view.go_home()
		check(view._home_due, "a volta espera o mapa")
		match wish:
			"mapa":
				view.go_map()
			"planeta":
				view._travel_to({"universe": view.here().universe, "system": view.here().system, "body": "home_p6"}, 1.0)
			"lugar":
				view.visit(Vector2i(77, 88))
		check(not view._home_due, "%s: a volta foi esquecida" % wish)
		for i in 120:
			view.step(Kit.DT)
		check(view.to_city != "c1" and view._asked != "c1", "%s: não vai à vila de antes" % wish)
		await _drop(view)


## #1104: o jogo guarda a vila de que se saiu, deixa a câmera sobre ela, e a esquece quando a câmera vai para longe.
func test_the_game_remembers_the_town_the_camera_left() -> void:
	var T := preload("res://tests/test_street_life.gd")
	var app = await T.city_app(tree)
	eq(app.cosmos.active(), false, "ainda na vila")
	await app.enter_scope("World", "")
	var host := Host.new(app)
	eq(app.session.left_city, "city-a", "saiu desta vila")
	app.rig.target = app.rig._goal
	eq(host.town_left(), "city-a", "a câmera ficou sobre ela")
	app.rig.target += Vector3(400, 0, 0)
	eq(host.town_left(), "", "foi olhar outro lugar do mapa: sobe-se do mapa")
	app.queue_free()
	await tree.process_frame
