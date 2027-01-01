extends RefCounted
## #182 (só captura e prova): `escada:entra` encarna quem está numa casa de dois andares ou mais, com escada; `escada:prova,<pasta>,<rótulo>[,first|third]` leva
## o corpo até ela pelas teclas de andar, sobe, para no meio, volta a andar, sai em cima, desce e sai embaixo, com fotos; `escada:olha,<pasta>,<rótulo>` só fotografa.

const Grid := preload("res://Scenes/grid.gd")
const InteriorView := preload("res://Scenes/interior_view.gd")
const WallPanels := preload("res://Scenes/wall_panels.gd")

static var _eye: Camera3D = null


static func run(app: Node, arg: String) -> void:
	var a := arg.split(",")
	match a[0]:
		"entra": await _enter(app, int(a[1]) if a.size() > 1 else 2, int(a[2]) if a.size() > 2 else -1)
		"prova": await _prove(app, a[1], a[2], a[3] if a.size() > 3 else "first")
		"olha": await _look(app, a[1], a[2])


static var _used: Array = []


static func _enter(app: Node, floors: int, who := -1) -> void:
	var tried := 0
	var ids: Array = []
	for id in app.store.buildings: # primeiro quem o motor diz estar numa casa com escada
		if int(app.store.buildings[id].get("floors", 1)) < floors or ids.size() > 6:
			continue
		var heard: Dictionary = await app.api.transport.request("GET", "/visual/subscribe?scope=Interior&refId=%d&mode=0" % id)
		var payload = heard.body.get("payload") if heard.get("body") is Dictionary else null
		if not payload is Dictionary or payload.get("elevator") == true:
			continue
		for occupant in payload.occupants if payload.get("occupants") is Array else []:
			ids.append(int(occupant.npc.value) if occupant.npc is Dictionary else int(occupant.npc))
			break
	var others: Array = app.store.npcs.keys()
	others.sort()
	for npc in ([who] if who >= 0 else []) + ids + others.slice(0, 40):
		if npc in _used:
			continue
		_used.append(npc)
		tried += 1
		await app.incarnate(npc)
		for i in 40:
			await app.get_tree().create_timer(0.1).timeout
			if app.stage.active and app.player_hud.is_active or not app.player_hud.is_active and i > 5:
				break
		if app.player_hud.is_active:
			await app.get_tree().create_timer(0.5).timeout
		if app.player_hud.is_active and app.stage.active and app.stage.interior_view.floor_count >= floors and app.store.interior.get("elevator") != true:
			print("escada: dentro de ", app.player_hud.building_id, " com ", npc, " andares=", app.stage.interior_view.floor_count, " andar=", app.player_hud.floor_level)
			return
		if app.player_hud.is_active:
			await app.player_hud.logout()
	print("escada: nenhuma casa serviu (tentativas=", tried, ")")


static func _hold(code: int, down: bool) -> void:
	var press := InputEventKey.new()
	press.keycode = code
	press.physical_keycode = code
	press.pressed = down
	Input.parse_input_event(press)


static func _photo(app: Node, folder: String, name: String) -> void:
	await RenderingServer.frame_post_draw
	app.get_viewport().get_texture().get_image().save_png(folder.path_join(name + ".png"))


## As células do andar até `goal`, sem passar por parede nem móvel.
static func _path(view, from: Vector2i, goal: Vector2i, level: int) -> Array:
	var shut := {}
	for wall in view.walls_by_level[level]:
		shut[view._edge(WallPanels.cell(wall.a), WallPanels.cell(wall.b))] = true
	var busy := {}
	for rect: Rect2 in view.furniture_near(Vector2(goal), 40.0, 2.0, level):
		for y in range(floori(rect.position.y), ceili(rect.end.y)):
			for x in range(floori(rect.position.x), ceili(rect.end.x)):
				if rect.intersection(Rect2(x, y, 1, 1)).get_area() > 0.12:
					busy[Vector2i(x, y)] = true
	var before := {from: from}
	var queue: Array = [from]
	while not queue.is_empty():
		var here: Vector2i = queue.pop_front()
		if here == goal:
			var out: Array = []
			while here != from:
				out.push_front(here)
				here = before[here]
			return out
		for dir in view.DIRS:
			var next: Vector2i = here + dir
			if before.has(next) or not view.covers(next, level) or shut.has(view._edge(here - view.origin, next - view.origin)) or busy.has(next) and next != goal or not view.stairs.is_empty() and next == view.stairs[0].cell:
				continue
			before[next] = here
			queue.append(next)
	return [goal]


static func _aim(app: Node, toward: Vector2) -> void:
	if toward.length() > 0.001:
		app.rig.yaw = atan2(-toward.x, -toward.y) - app.rig.swing()


static func _state(app: Node, why: String) -> void:
	var own = app.player_actor()
	var climb = app.player_hud.climb
	print("escada: %s andar=%d altura=%.2fm pos=%.2f,%.2f na_escada=%s pedidos=%d t=%d" % [why, app.player_hud.floor_level, (own.position.y - app.stage.interior_view.position.y) * Grid.cell_meters,
		app.player_hud.fine.x, app.player_hud.fine.y, climb.active(), climb.asked, Time.get_ticks_msec()])


## Anda com W até `goal` (células).
static func _go(app: Node, goal: Vector2, limit_s: float, near := 0.15) -> bool:
	var until := Time.get_ticks_msec() + int(limit_s * 1000.0)
	_hold(KEY_W, true)
	while Time.get_ticks_msec() < until and app.player_hud.fine.distance_to(goal) > near and not app.player_hud.climb.active():
		_aim(app, goal - app.player_hud.fine)
		await app.get_tree().process_frame
	_hold(KEY_W, false)
	return app.player_hud.fine.distance_to(goal) <= near or app.player_hud.climb.active()


static func _prove(app: Node, folder: String, label: String, mode: String) -> void:
	if not app.stage.active: # a pessoa saiu de casa: outra
		if app.player_hud.is_active:
			await app.player_hud.logout()
		await _enter(app, 2)
		if app.player_hud.frame != null:
			app.player_hud.frame.guide.close()
	var view = app.stage.interior_view
	var hud = app.player_hud
	if view.stairs.is_empty():
		print("escada: FALHOU: sem escada")
		return
	app.rig.set_mode(app.rig.FIRST if mode == "first" else app.rig.THIRD)
	var level: int = hud.floor_level
	var flight = null
	for plan in view.stairs:
		if plan.level == level or flight == null and plan.level == level - 1:
			flight = plan
	var up: bool = flight.level == level
	for leg in 2:
		level = hud.floor_level
		var side: Vector2 = Vector2(flight.side if up else flight.side_up)
		var door: Vector2i = flight.cell + Vector2i(side)
		for cell: Vector2i in _path(view, Vector2i(floori(hud.fine.x), floori(hud.fine.y)), door, level):
			if not await _go(app, Vector2(cell) + Vector2(0.5, 0.5), 5.0):
				print("escada: não chegou a ", cell)
				if leg == 0 and _used.size() < 8: # esta pessoa não chega à escada: outra
					await app.player_hud.logout()
					await _enter(app, 2)
					await _prove(app, folder, label, mode)
					return
		var start: Vector3 = flight.spot(0.0 if up else flight.length())
		_aim(app, Vector2(flight.cell) + Vector2(0.5, 0.5) - hud.fine)
		await app.get_tree().create_timer(0.8).timeout
		_state(app, "em frente")
		await _photo(app, folder, "%s-%s-%d-frente" % [label, mode, leg])
		if mode == "third":
			await _close(app, flight, hud.floor_level, folder, "%s-perto-%d-frente" % [label, leg])
		await _go(app, Vector2(start.x, start.z), 4.0, 0.05)
		if not hud.climb.active():
			_hold(KEY_W, true)
			for i in 90:
				_aim(app, -side)
				await app.get_tree().process_frame
				if hud.climb.active():
					break
		_hold(KEY_W, true)
		var changes := 0
		var was: int = hud.floor_level
		var shots := [0.3, 0.55, 0.85]
		var stopped := false
		var until := Time.get_ticks_msec() + 20000
		while hud.climb.active() and Time.get_ticks_msec() < until:
			await app.get_tree().process_frame
			if hud.floor_level != was:
				was = hud.floor_level
				changes += 1
				_state(app, "trocou")
			if not hud.climb.active():
				break
			var done: float = hud.climb.at / flight.length()
			if not up:
				done = 1.0 - done
			if not shots.is_empty() and done >= shots[0]:
				var part: float = shots.pop_front()
				if part == 0.55 and not stopped:
					stopped = true
					_hold(KEY_W, false)
					await app.get_tree().create_timer(0.3).timeout
					var still: float = hud.climb.at
					await app.get_tree().create_timer(0.8).timeout
					print("escada: parado no meio: ", is_equal_approx(still, hud.climb.at))
					_state(app, "meio")
					await _photo(app, folder, "%s-%s-%d-meio" % [label, mode, leg])
					if mode == "third":
						await _close(app, flight, flight.level + (0 if up else 1), folder, "%s-perto-%d-meio" % [label, leg])
					_hold(KEY_S, true)
					await app.get_tree().create_timer(0.5).timeout
					_hold(KEY_S, false)
					print("escada: a tecla de trás volta: ", (hud.climb.at < still) == up)
					_hold(KEY_W, true)
				else:
					await _photo(app, folder, "%s-%s-%d-%d" % [label, mode, leg, int(part * 100)])
					if mode == "third" and part == 0.3:
						_hold(KEY_W, false)
						await _close(app, flight, flight.level + (0 if up else 1), folder, "%s-perto-%d-30" % [label, leg])
						_hold(KEY_W, true)
		await app.get_tree().create_timer(0.5).timeout
		_hold(KEY_W, false)
		_state(app, "%s: trocas=%d" % ["subiu" if up else "desceu", changes])
		await app.get_tree().create_timer(1.5).timeout
		_state(app, "1,5 s depois")
		await _photo(app, folder, "%s-%s-%d-fim" % [label, mode, leg])
		if mode == "third":
			await _close(app, flight, hud.floor_level, folder, "%s-perto-%d-fim" % [label, leg])
		up = not up


## De perto, do cômodo do andar `level`, com o corpo em cena.
static func _close(app: Node, flight, level: int, folder: String, name: String) -> void:
	var view = app.stage.interior_view
	var side := Vector2(flight.side)
	var at: Vector3 = Grid.flat(flight.cell, view.position.y + level * Grid.floor_height())
	if _eye == null or not is_instance_valid(_eye):
		_eye = Camera3D.new()
		app.add_child(_eye)
	_eye.near = 0.02
	_eye.fov = 75.0
	_eye.position = at + Vector3(side.x, 0, side.y) * 2.2 + Vector3(side.y, 0, -side.x) * 0.55 + Vector3.UP * 1.1
	_eye.look_at(at + Vector3.UP * 0.9)
	_eye.current = true
	await app.get_tree().create_timer(0.2).timeout
	await _photo(app, folder, name)
	_eye.current = false
	app.rig.camera.current = true


## A escada vista de um canto do cômodo, com uma câmera só de captura.
static func _look(app: Node, folder: String, label: String) -> void:
	var view = app.stage.interior_view
	var at := Vector3.ZERO
	var side := Vector2i(0, 1)
	for level in view._plans:
		for local: Vector2i in view._plans[level]:
			if int(view._plans[level][local]) == view.STAIR:
				at = Grid.flat(view.origin + local, view.position.y + view.current_floor * Grid.floor_height())
	var flights: Variant = view.get("stairs")
	if flights is Array and not flights.is_empty():
		side = flights[mini(view.current_floor, flights.size() - 1)].side
	if _eye == null or not is_instance_valid(_eye):
		_eye = Camera3D.new()
		app.add_child(_eye)
	_eye.near = 0.02
	_eye.fov = 75.0
	_eye.position = at + Vector3(side.x, 0, side.y) * 1.75 + Vector3(side.y, 0, -side.x) * 0.55 + Vector3.UP * 1.1
	_eye.look_at(at + Vector3.UP * 0.9)
	_eye.current = true
	await app.get_tree().create_timer(0.3).timeout
	await _photo(app, folder, label)
	var draws := 0
	for i in 60:
		await app.get_tree().process_frame
		draws += int(Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME))
	print("escada: olha casa=%d pessoa=%d desenhos=%d video_mb=%.1f" % [app.player_hud.building_id, app.player_hud.npc_id, draws / 60, Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED) / 1048576.0])
	_eye.current = false
	app.rig.camera.current = true
