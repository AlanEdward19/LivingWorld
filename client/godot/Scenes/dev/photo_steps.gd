extends RefCounted
## #1320: as fotos de antes e depois, a mesma cena e a mesma câmera nas duas versões (só captura, nada vai ao motor).
##   photosky:<hora>,<estação>,<clear|rain|fog|snow>   prende o céu e o tempo do cliente
##   photoeye:<lake|forest|hill|street|x/y>[,<distância m>,<altura m>,<giro graus>]  olho de gente parado perto do lugar achado no terreno do
##                                                motor em volta da cidade (o mesmo lugar para a mesma semente); photoeye:off devolve a câmera
##   photoeye:window[,<lado>]  dentro de casa, de frente para a janela por onde o sol entra
##   photoeye:room[,<ordem>]   dentro de casa, do canto do cômodo de onde se vê mais móvel e janela (0 = o melhor cômodo, 1 = o segundo)
##   photohitch:start | photohitch:<nome>   conta cada quadro desde o começo e diz o pior até ali (a primeira aparição de um efeito)

const Grid := preload("res://Scenes/grid.gd")
const REACH := 40 ## células em volta da cidade
const WATER := 5
const KINDS := {
	"clear": {"precipitation": "none", "intensity": "", "ground": "dry", "wet_pm": 0, "snow_cm": 0.0},
	"rain": {"precipitation": "rain", "intensity": "moderate", "ground": "wet", "wet_pm": 800, "snow_cm": 0.0},
	"fog": {"precipitation": "none", "intensity": "", "ground": "wet", "wet_pm": 500, "snow_cm": 0.0, "wind": 0.0},
	"snow": {"precipitation": "snow", "intensity": "light", "ground": "snow", "wet_pm": 0, "snow_cm": 8.0, "now_c": -3.0, "feels_c": -5.0},
}


## Segura a câmera depois que a de sempre se acertou no quadro.
class Hold extends Node:
	var rig
	var ring: Node3D ## o anel do alvo do E: não entra na foto
	var spot := Vector3.ZERO
	var aim := Vector3.ZERO

	func _process(_delta: float) -> void:
		if ring != null:
			ring.visible = false
		var camera: Camera3D = rig.camera
		camera.projection = Camera3D.PROJECTION_PERSPECTIVE
		camera.fov = 60.0
		camera.near = 0.05
		camera.far = 400.0
		camera.look_at_from_position(spot, aim, Vector3.UP)


## Mede cada quadro no relógio da máquina enquanto as cenas trocam.
class Watch extends Node:
	var last := 0
	var worst := 0.0
	var slow := 0

	func _process(_delta: float) -> void:
		var now := Time.get_ticks_usec()
		if last > 0:
			var ms := (now - last) / 1000.0
			worst = maxf(worst, ms)
			slow += 1 if ms > 50.0 else 0
		last = now


static func hitch(app: Node, arg: String) -> void:
	var watch: Watch = app.get_node_or_null("PhotoWatch")
	if watch == null:
		watch = Watch.new()
		watch.name = "PhotoWatch"
		app.add_child(watch)
	if arg != "start":
		print("tranco: ", arg, " pior_ms=", snappedf(watch.worst, 0.1), " acima_de_50ms=", watch.slow)
	watch.worst = 0.0
	watch.slow = 0
	watch.last = 0


static func sky(app: Node, arg: String) -> void:
	var parts := arg.split(",")
	var climate: Dictionary = app.store.climate.duplicate()
	var weather: Dictionary = (climate.get("weather", {}) as Dictionary).duplicate()
	weather.merge({"now_c": 18.0, "feels_c": 18.0, "min_c": 12.0, "max_c": 22.0, "mm": 0.0, "wind": 4.0, "wind_from": 250.0, "daylight": 12.0, "lost_days": 0,
		"storm": false, "frost": false, "sunrise": 6.0, "sunset": 18.0,
		"foliage": {"fraction": 0.0, "phase": "bare", "turning": 0.0} if parts[1] == "winter" else
			{"fraction": 0.8, "phase": "turning", "turning": 0.8} if parts[1] == "autumn" else {"fraction": 1.0, "phase": "full", "turning": 0.0}}, true)
	weather.merge(KINDS[parts[2]], true)
	climate.season_key = parts[1]
	climate.weather = weather
	app.store.climate = climate
	app.store.climate_regions = []
	for cell in app.store.roads:
		app.store.roads[cell].ground = weather.ground
		app.store.roads[cell].snow_cm = weather.snow_cm
	app.world_view._mark_ground()
	app.store.climate_changed.emit()
	app.day_cycle.hold(float(parts[0]))


static func eye(app: Node, arg: String) -> void:
	var old: Node = app.get_node_or_null("PhotoEye")
	if old != null:
		old.free()
	if arg == "off":
		app.rig.set_mode(app.rig.ISO)
		return
	var parts := arg.split(",")
	if parts[0] == "window":
		_window(app, float(parts[1]) if parts.size() > 1 else 1.0)
		return
	if parts[0] == "room":
		_room(app, int(parts[1]) if parts.size() > 1 else 0)
		return
	var center := Grid.to_cell(app.rig.target)
	var cell := _find(app, parts[0], center)
	var away := Grid.units(float(parts[1]) if parts.size() > 1 else 12.0)
	var high := Grid.units(float(parts[2]) if parts.size() > 2 else 1.7)
	var turn := deg_to_rad(float(parts[3]) if parts.size() > 3 else 0.0)
	var at := Vector3(cell.x + 0.5, 0.0, cell.y + 0.5) * Grid.CELL
	at.y = Grid.lift_of(cell)
	app.rig.release()
	app.rig.set_mode(app.rig.FIRST) # o detalhe de perto (gente, capim, copa inteira) é o de quem joga, não o do mapa
	app.rig.set_cursor_captured(false)
	app.rig.target = at
	app.focus_point(at)
	var hold := Hold.new()
	hold.name = "PhotoEye"
	hold.process_priority = 1000
	hold.rig = app.rig
	hold.ring = app.aim_highlight
	hold.aim = at + Vector3.UP * Grid.units(0.3 if parts[0] == "lake" else 2.0)
	for k in 24: # do giro pedido em diante, o primeiro lado de onde nem casa nem morro tampa o lugar
		var way := Vector3(sin(turn + TAU * k / 24.0), 0.0, cos(turn + TAU * k / 24.0))
		var spot := at + way * away
		spot.y = maxf(Grid.lift_at(spot.x, spot.z), at.y if parts[0] == "lake" else -100.0) + high
		if k == 0 or _clear(app.world_view._house_cells(), spot, hold.aim):
			hold.spot = spot
			if k > 0 or _clear(app.world_view._house_cells(), spot, hold.aim):
				break
	var walk := _walk(app) if parts[0] == "street" else []
	if not walk.is_empty():
		hold.spot = walk[0] + Vector3.UP * high
		hold.aim = Vector3(walk[1].x, hold.spot.y - 0.35, walk[1].z)
		app.rig.target = walk[0]
		app.focus_point(walk[0])
	elif parts[0] == "street": # sem ninguém na rua: parado no meio dela, olhando para onde é mais comprida
		var houses: Dictionary = app.world_view._house_cells()
		var longest := -1.0
		for k in 24:
			var way := Vector3(sin(TAU * k / 24.0), 0.0, cos(TAU * k / 24.0))
			var free := 0.0
			while free < 30.0 and not houses.has(Grid.to_cell(at + way * (free + 0.5))):
				free += 0.5
			var worth := minf(free, 10.0) + 6.0 * _seen(app, at, way, minf(free, 12.0))
			if free > 5.0 and worth > longest:
				longest = worth
				hold.aim = at + way * 10.0 + Vector3.UP * Grid.units(1.0)
		hold.spot = Vector3(at.x, at.y + high, at.z)
		hold.aim = Vector3(hold.aim.x, hold.spot.y - 0.5, hold.aim.z)
	app.add_child(hold)
	print("eye: ", parts[0], " célula=", cell, " olho=", hold.spot)


## Onde parar na rua para ver gente: [olho, para onde olhar], com os dois lados livres e o maior número de pessoas à vista. Vazio sem ninguém fora de casa.
static func _walk(app: Node) -> Array:
	var houses: Dictionary = app.world_view._house_cells()
	var best := []
	var most := 0.0
	var out_there := 0
	for id in app.world_view.npc_nodes:
		var body: Node3D = app.world_view.npc_nodes[id]
		if not body.visible or houses.has(Grid.to_cell(body.position)):
			continue
		out_there += 1
		if out_there > 40:
			continue
		for k in 16:
			for far: float in [3.5, 5.0]:
				var way := Vector3(sin(TAU * k / 16.0), 0.0, cos(TAU * k / 16.0))
				var at := body.position - way * far
				var cell := Grid.to_cell(at)
				var open := true
				for dx in range(-1, 2):
					for dy in range(-1, 2):
						open = open and not houses.has(cell + Vector2i(dx, dy))
				var side := way.cross(Vector3.UP)
				for i in 8:
					for off: float in [-1.0, 0.0, 1.0]:
						open = open and not houses.has(Grid.to_cell(at + way * (i + 1.0) + side * off))
				if not open:
					continue
				var worth := _seen(app, at, way, 14.0) + (0.5 if app.store.roads.has(cell) else 0.0)
				if worth > most:
					most = worth
					best = [Vector3(at.x, Grid.lift_at(at.x, at.z), at.z), at + way * 10.0]
	print("eye: rua gente_fora=", out_there, " a_vista=", most)
	return best


static func _wet(app: Node, cell: Vector2i) -> bool:
	return app.store.rivers.has(cell) or int(app.store.terrain.get(cell, -1)) == WATER


static func _people(app: Node, cell: Vector2i, reach: float) -> int:
	var count := 0
	var houses: Dictionary = app.world_view._house_cells()
	for id in app.world_view.npc_nodes:
		var body: Node3D = app.world_view.npc_nodes[id]
		if body.visible and not houses.has(Grid.to_cell(body.position)) and Vector2(body.position.x - cell.x, body.position.z - cell.y).length() < reach:
			count += 1
	return count


## Quanta gente se vê de `at` olhando para `way`: na rua, de 2 a `far` unidades, dentro do quadro e sem casa na frente.
static func _seen(app: Node, at: Vector3, way: Vector3, far: float) -> int:
	var count := 0
	var houses: Dictionary = app.world_view._house_cells()
	for id in app.world_view.npc_nodes:
		var body: Node3D = app.world_view.npc_nodes[id]
		var to := Vector3(body.position.x - at.x, 0.0, body.position.z - at.z)
		if not body.visible or to.length() < 2.0 or to.length() > far or to.normalized().dot(way) < 0.85:
			continue
		var open := true
		for i in 20:
			open = open and not houses.has(Grid.to_cell(at + to * ((i + 1) / 20.0)))
		count += 1 if open else 0
	return count


## De dentro da casa aberta, para a janela por onde o sol entra, do canto livre de onde mais se vê do feixe e do chão. `side` (1 ou -1) prefere o lado.
static func _window(app: Node, side: float) -> void:
	var view = app.stage.interior_view
	var sun: Vector3 = app.day_cycle.sun.basis.z
	var level: int = view.current_floor
	var best := 0.0
	var hold := Hold.new()
	for wall in view._walls:
		if int(wall.get("level", 0)) != level or (wall.get("panes", []) as Array).is_empty():
			continue
		var glass: Node3D = wall.panes[0]
		var pane := glass.global_position
		var inward := (pane - (wall.panes[1] as Node3D).global_position).normalized().round() # o caixilho fica do lado de fora do vidro
		var facing := -inward.dot(sun)
		if facing < 0.12:
			continue
		for back: float in [1.5, 2.0, 2.5, 3.0]:
			for across: float in [-2.0, -1.5, -1.0, 1.0, 1.5, 2.0]:
				var spot := pane + inward * back + inward.cross(Vector3.UP) * across
				var open := true
				for i in range(1, 13): # do vidro ao olho, sempre em piso desta planta
					var cell := Grid.to_cell((pane + inward * 0.3).lerp(spot, i / 12.0))
					open = open and view.covers(cell, level) and not view.is_wall_cell(cell, level)
				var worth := facing * (back + absf(across)) * (1.2 if across * side > 0.0 else 1.0)
				if open and worth > best:
					best = worth
					hold.spot = spot + Vector3.UP * Grid.units(0.25)
					hold.aim = pane + inward * back * 0.35 - Vector3.UP * Grid.units(0.35)
	print("eye: window valor=", snappedf(best, 0.01), " olho=", hold.spot, " feixe=", view.get("_shafts") != null)
	if best <= 0.0:
		hold.free()
		return
	hold.name = "PhotoEye"
	hold.process_priority = 1000
	hold.rig = app.rig
	hold.ring = app.aim_highlight
	app.add_child(hold)


## O cômodo mobiliado visto do canto, sem parede nem móvel alto na frente do olho.
static func _room(app: Node, order: int) -> void:
	var view = app.stage.interior_view
	var level: int = view.current_floor
	var things: Array[Vector3] = []
	for piece in view._pieces:
		if is_instance_valid(piece.node):
			things.append((piece.node as Node3D).global_position)
	var windows: Array[Vector3] = []
	for wall in view._walls:
		if int(wall.get("level", 0)) == level and not (wall.get("panes", []) as Array).is_empty():
			windows.append((wall.panes[0] as Node3D).global_position)
	var lamps: Array[Vector3] = []
	for lamp in view._lamps:
		if is_instance_valid(lamp):
			lamps.append((lamp as Node3D).global_position)
	var found: Array = []
	for rect: Rect2 in view._room_rects.get(level, []):
		var best := [0.0, Vector3.ZERO, Vector3.ZERO]
		for u: float in [0.12, 0.3, 0.5, 0.7, 0.88]:
			for v: float in [0.12, 0.3, 0.5, 0.7, 0.88]:
				var at := rect.position + rect.size * Vector2(u, v)
				var spot := Vector3(at.x, 0.0, at.y) * Grid.CELL
				if view.is_wall_cell(Grid.to_cell(spot), level) or things.any(func(t: Vector3) -> bool: return Vector2(t.x - spot.x, t.z - spot.z).length() < 0.75):
					continue
				for k in 16:
					var way := Vector3(sin(TAU * k / 16.0), 0.0, cos(TAU * k / 16.0))
					var free := INF
					for off: float in [-0.7, -0.35, 0.0, 0.35, 0.7]: # o quadro inteiro, de lado a lado, sem parede colada
						free = minf(free, _free(view, spot, way.rotated(Vector3.UP, off), level))
					if free < 1.4:
						continue
					var worth := 0.0
					for t in things:
						worth += _shown(view, spot, way, t, level)
					for w in windows:
						worth += 2.0 * _shown(view, spot, way, w, level)
					for l in lamps:
						worth += 3.0 * _shown(view, spot, way, l, level)
					if worth > float(best[0]):
						best = [worth, spot, way]
		if best[0] > 0.0:
			found.append(best)
	found.sort_custom(func(a: Array, b: Array) -> bool: return a[0] > b[0])
	if found.is_empty():
		print("eye: room nenhum")
		return
	var pick: Array = found[mini(order, found.size() - 1)]
	var hold := Hold.new()
	hold.name = "PhotoEye"
	hold.process_priority = 1000
	hold.rig = app.rig
	hold.ring = app.aim_highlight
	var base: float = app.player_hud.body.position.y if app.player_hud.get("body") is Node3D else view.global_position.y
	hold.spot = pick[1] + Vector3.UP * (base + Grid.units(1.55))
	hold.aim = hold.spot + pick[2] * 3.0 - Vector3.UP * 0.75
	app.add_child(hold)
	print("eye: room valor=", snappedf(pick[0], 0.1), " cômodos=", found.size(), " olho=", hold.spot)


static func _free(view, from: Vector3, way: Vector3, level: int) -> float:
	var walls: Array = view._panels.get(level, []) # as paredes de dentro são painéis finos: não ocupam célula
	for i in 100:
		var at := from + way * (i * 0.06)
		var cell := Grid.to_cell(at)
		if not view.covers(cell, level) or view.is_wall_cell(cell, level):
			return i * 0.06
		for wall: Rect2 in walls:
			if wall.grow(0.04).has_point(Vector2(at.x, at.z) / Grid.CELL):
				return i * 0.06
	return 6.0


## 1 para o que está dentro do quadro e à vista de `from`; 0 fora dele.
static func _shown(view, from: Vector3, way: Vector3, what: Vector3, level: int) -> float:
	var to := Vector3(what.x - from.x, 0.0, what.z - from.z)
	if to.length() < 0.8 or to.length() > 7.0 or to.normalized().dot(way) < 0.8:
		return 0.0
	return 1.0 if _free(view, from, to.normalized(), level) > to.length() - 0.6 else 0.0


static func _clear(houses: Dictionary, from: Vector3, to: Vector3) -> bool:
	for i in 24:
		var at := from.lerp(to, i / 25.0)
		if houses.has(Grid.to_cell(at)) or Grid.lift_at(at.x, at.z) > at.y - 0.1:
			return false
	return true


static func _find(app: Node, kind: String, center: Vector2i) -> Vector2i:
	if kind.contains("/"):
		return Vector2i(int(kind.get_slice("/", 0)), int(kind.get_slice("/", 1)))
	var best := center
	var most := -INF
	var houses: Dictionary = app.world_view._house_cells()
	for y in range(center.y - REACH, center.y + REACH + 1):
		for x in range(center.x - REACH, center.x + REACH + 1):
			var cell := Vector2i(x, y)
			if not app.store.terrain.has(cell):
				continue
			var worth := -0.02 * Vector2(cell - center).length()
			match kind:
				"lake":
					if not _wet(app, cell):
						continue
					for dy in range(-3, 4):
						for dx in range(-3, 4):
							var near := cell + Vector2i(dx, dy)
							worth += (1.0 if _wet(app, near) else 0.0) - (3.0 if houses.has(near) or app.store.roads.has(near) else 0.0)
				"forest":
					if houses.has(cell):
						continue
					for dy in range(-4, 5):
						for dx in range(-4, 5):
							worth += 1.0 if app.world_view.terrain.scenery._tree_index.has(cell + Vector2i(dx, dy)) else 0.0
				"hill":
					worth += Grid.lift_of(cell) * 10.0
				"street":
					worth += float(app.store.roads[cell].users) if app.store.roads.has(cell) else -1000.0
					worth += 10.0 * _people(app, cell, 9.0) # onde há gente à vista
			if worth > most:
				most = worth
				best = cell
	return best
