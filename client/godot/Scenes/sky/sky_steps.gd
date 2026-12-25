extends RefCounted
## #904: passos de captura do céu visto do chão (`--steps "skyfall:nave,antes=1.5;shot:..."`). A cena pronta: o acontecimento vem no formato do
## motor (`/cosmos/events`) e passa pela mesma leitura e pelos mesmos nós do jogo; só o lugar e a hora são os da câmera.
## `skyfall:<o que>[,chave=valor…]`: nave, pedra, impacto (choque de 40 m, a `longe` metros), ar (estoura no ar), chuva, nada (tira tudo). Chaves:
## `rua` = só põe um olho de gente na rua mais aberta (`giro`, `sobe` = graus; `recuo` = metros para trás; `alto` = metros; `limpo=1` tira a interface;
## `x` e `y` = olha para esta célula, de `longe` metros, com `giro` graus em volta dela).
## `mapa` = a vista de cima com a célula `x`,`y` no meio (`zoom`: a altura da vista).
## `diz` = imprime o que ele sabe agora; `espera` = até uma queda de verdade começar (`s` segundos no máximo).
## `antes` ou `depois` = prende a cena a tantos segundos do toque (sem elas ela corre sozinha); `longe` = metros à frente; `lado` = metros para o
## lado; `rumo` e `altura` = graus de onde vem, contados da câmera; `horas` = só o que ficou, tantas horas depois; `taxa` = meteoros por hora.

const Read := preload("res://Scenes/cosmos/cosmos_read.gd")
const Grid := preload("res://Scenes/grid.gd")
const S := preload("res://Scenes/sky/sky_math.gd")
const KINDS := {
	"nave": {"kind": "arrival", "diameterM": 3.0, "craterKm": 0.00354, "design": true}, "pedra": {"kind": "fall", "diameterM": 0.35, "craterKm": 0.0021, "design": true},
	"impacto": {"kind": "impact", "diameterM": 40.0, "craterKm": 1.0, "type": "surface", "magnitude": 6.0}, "ar": {"kind": "impact", "diameterM": 19.0, "type": "airburst", "magnitude": 0.5}}
const MADE_UP := 990001 ## o id do objeto e do projeto da cena
## Um casco e uma pedra no formato de `/designs/{id}`, para quando o mundo ainda não tem nenhum.
const HULL := {"parts": [
	{"shape": "capsule", "size": [0.75, 3.0], "offset": [0.0, 0.75, 0.0], "axis": "x", "material": 1}, {"shape": "cylinder", "size": [0.80, 0.18], "offset": [0.35, 0.75, 0.0], "axis": "x", "material": 2},
	{"shape": "cylinder", "size": [0.80, 0.18], "offset": [-0.55, 0.75, 0.0], "axis": "x", "material": 2}, {"shape": "box", "size": [0.7, 0.06, 2.3], "offset": [-0.9, 0.75, 0.0], "axis": "", "material": 1}],
	"materials": [{"id": 1, "color": "#aab2bd", "finish": 0.8, "grain": 0.1, "conductivity": 0.8}, {"id": 2, "color": "#5d646e", "finish": 0.6, "grain": 0.1, "conductivity": 0.7}]}
const ROCK := {"parts": [{"shape": "sphere", "size": [0.18], "offset": [0.0, 0.18, 0.0], "axis": "", "material": 1}, {"shape": "sphere", "size": [0.13], "offset": [0.12, 0.15, 0.06], "axis": "", "material": 1}],
	"materials": [{"id": 1, "color": "#4a443f", "finish": 0.2, "grain": 0.8, "conductivity": 0.5}]}


static func run(app, arg: String) -> void:
	var what := arg.get_slice(",", 0)
	var extra := {}
	for pair in arg.split(",", false).slice(1):
		extra[pair.get_slice("=", 0)] = float(pair.get_slice("=", 1))
	var watch = app.sky_watch
	if what == "rua": # o céu do servidor continua valendo: dá para esperar uma queda de verdade
		_street(app, extra)
		return
	if what == "mapa": # a vista de cima com a célula `x`,`y` no meio, no zoom `zoom`
		app.rig.target = Grid.to_world(Vector2i(int(extra.x), int(extra.y)))
		app.rig.set_zoom(extra.get("zoom", app.rig.zoom_size))
		return
	if what == "espera": # até o servidor mandar uma queda de verdade (`s` = segundos no máximo)
		var limit: float = Time.get_ticks_msec() + extra.get("s", 120.0) * 1000.0
		while watch.falls.is_empty() and Time.get_ticks_msec() < limit:
			await app.get_tree().process_frame
		what = "diz"
	if what == "diz": # o que ele sabe agora, sem mexer em nada
		print("skyfall: hora=%.2f lidos=%s quedas=%s marcas=%s ausente=%s erros=%s chao=%s nos=%d mira=%s zoom=%.1f" % [watch.host.now_ms() / S.HOUR_MS, watch.events.values().map(func(e: Dictionary) -> String: return "%s@%.2f celula=%s objeto=%s" % [e.id, e.start_ms / S.HOUR_MS, watch.cell_of(e), e.data.get("leavingId")]),
			watch.falls.values().map(func(f) -> float: return f.age), watch.marks.marks.keys() if watch.marks != null else [], watch._absent, watch.errors, app.store.leavings, nodes(app), app.rig.target, app.rig.zoom_size])
		return
	watch.fetch = func(_path: String) -> Dictionary: return {"status": 503} # a captura não se mistura com o céu do servidor
	for id in watch.falls.keys():
		watch.falls[id].finish()
	watch.events.clear()
	app.store.leavings.erase(MADE_UP)
	var now: float = watch.host.now_ms()
	if what == "nada":
		watch.tick(watch.host.rate, watch.host.paused)
		print("skyfall: nada nos=", nodes(app))
		return
	if what == "chuva":
		await _rain(app, watch, extra, now)
		return
	if not KINDS.has(what):
		push_error("skyfall: não conheço '%s'" % what)
		return
	var data: Dictionary = KINDS[what].duplicate()
	var ahead: Vector3 = -watch.host.eye().global_basis.z
	ahead = Vector3(ahead.x, 0.0, ahead.z).normalized()
	var place: Vector3 = watch.host.viewer() + ahead * Grid.units(extra.get("longe", 22.0)) + ahead.cross(Vector3.UP) * Grid.units(extra.get("lado", 0.0))
	var cell := Grid.to_cell(place)
	var north := fposmod(rad_to_deg(atan2(ahead.x, -ahead.z)) + extra.get("rumo", 25.0), 360.0)
	var hours: float = extra.get("horas", 0.0)
	data.merge({"entryAzimuthDeg": north, "entryAltitudeDeg": extra.get("altura", 34.0), "cell": [cell.x, cell.y], "peakMs": now}, true)
	var rate: float = watch.host.rate if watch.host.rate > 0.0 else 1.0 / 60.0
	var live: bool = not extra.has("antes") and not extra.has("depois") and not extra.has("horas")
	var at: float = now - hours * S.HOUR_MS if not live else now + (S.lead_s(rate * 3600.0) + 0.5) * rate * S.HOUR_MS
	if data.get("design", false):
		data["leavingId"] = MADE_UP
		app.api._designs[MADE_UP] = {"ok": true, "status": 200, "body": HULL if what == "nave" else ROCK}
		app.store.leavings[MADE_UP] = {"cell": cell, "dead_id": -1, "design_id": MADE_UP, "item_id": MADE_UP, "tick": int(at / S.HOUR_MS), "fell_ms": at}
	var body := {"events": [{"id": "captura-" + what, "kind": data.kind, "bodyId": "", "startMs": at, "endMs": at, "lat": 0.0, "lon": 0.0, "magnitude": data.get("magnitude", 0.0), "data": data}]}
	watch.take(body, now - 1.0, now + 1.0)
	var event: Dictionary = watch.events["captura-" + what]
	watch._done[event.id] = event.start_ms # senão a de poucas horas atrás conta como notícia, e a queda corre de novo
	if not extra.has("horas"):
		var show = watch.show_fall(event, watch.host.ground(Grid.to_world(cell)))
		if not live:
			show.pose(-extra.antes if extra.has("antes") else extra.depois)
	watch._leave_marks(now)
	for _i in 4:
		await app.get_tree().process_frame
	print("skyfall: %s nos=%d celula=%s erros=%d" % [what, nodes(app), cell, watch.errors.size()])


## O olho na rua: a célula e o rumo com mais chão aberto à frente, sem sair do meio das casas.
static func _street(app, extra: Dictionary) -> void:
	var houses: Array = app.world_view.buildings.nodes.values().map(func(node: Node3D) -> AABB: return node.get_meta("box", AABB()))
	var middle := Vector3.ZERO
	for house: AABB in houses:
		middle += house.get_center() / houses.size()
	middle.y = 0.0
	var best := middle
	var turn := 0.0
	var score := -INF
	for cell in app.store.roads:
		var at := Grid.to_world(cell) + Vector3(0, 1, 0)
		for i in 24:
			var open := 26.0
			for side in [-0.45, -0.2, 0.0, 0.2, 0.45]:
				var ray := at + Vector3.FORWARD.rotated(Vector3.UP, TAU * i / 24.0 + side) * 26.0
				for house: AABB in houses:
					var hit: Variant = house.intersects_segment(at, ray)
					if hit != null:
						open = minf(open, at.distance_to(hit))
			var worth := open - Vector2(at.x - middle.x, at.z - middle.z).length() * 0.6
			if worth > score:
				score = worth
				best = Vector3(at.x, 0, at.z)
				turn = TAU * i / 24.0
	if extra.has("x"):
		turn = deg_to_rad(extra.get("giro", 0.0))
		extra = extra.merged({"giro": 0.0}, true)
		best = Grid.to_world(Vector2i(int(extra.x), int(extra.y))) - Vector3.FORWARD.rotated(Vector3.UP, turn) * Grid.units(extra.get("longe", 14.0))
	var eye: Camera3D = app.get_node_or_null("SkyEye")
	if eye == null:
		eye = Camera3D.new()
		eye.name = "SkyEye"
		eye.far = app.rig.camera.far
		eye.near = 0.05
		eye.fov = 70.0
		app.add_child(eye)
	var toward := Vector3.FORWARD.rotated(Vector3.UP, turn)
	eye.position = eye_at(best - toward * Grid.units(extra.get("recuo", 0.0)), extra.get("alto", 1.7))
	eye.rotation = Vector3(deg_to_rad(extra.get("sobe", 8.0)), turn + deg_to_rad(extra.get("giro", 0.0)), 0)
	eye.current = true
	app._ui.visible = extra.get("limpo", 0.0) <= 0.0
	print("skyfall: rua em ", eye.position, " olhando para ", toward)


## O olho a tantos metros do chão dali (na serra ele não é o plano 0).
static func eye_at(at: Vector3, meters: float) -> Vector3:
	return Grid.on_ground(at, Grid.units(meters))


static func _rain(app, watch, extra: Dictionary, now: float) -> void:
	var body := {"events": [{"id": "captura-chuva", "kind": "meteorShower", "bodyId": "", "startMs": now - 8.64e7, "endMs": now + 8.64e7, "lat": null, "lon": null, "magnitude": extra.get("taxa", 90.0), "data": {"radiant": [0.93, -0.33, 0.17], "peakMs": now}}]}
	watch.take(body, now - 1.0, now + 1.0)
	var event: Dictionary = watch.events["captura-chuva"]
	var ahead: Vector3 = -watch.host.eye().global_basis.z
	var radiant := (Vector3(ahead.x, 0.0, ahead.z).normalized() + Vector3.UP * 0.9).normalized()
	var show = watch.Meteors.new()
	app.add_child(show)
	show.setup(event, watch.host)
	show.radiant = radiant
	watch.meteors = show
	for n in 400:
		if show.live.size() >= int(extra.get("riscos", 6.0)):
			break
		var streak := S.streak(event.id, n, radiant)
		if not streak.is_empty() and streak.dir.dot(Vector3(ahead.x, 0.35, ahead.z).normalized()) > 0.72:
			streak["age"] = streak.seconds * lerpf(0.35, 0.75, S.luck("captura", n, 1))
			show.live.append(streak)
	show.pose()
	for _i in 4:
		await app.get_tree().process_frame
	print("skyfall: chuva riscos=%d nos=%d" % [show.live.size(), nodes(app)])


## Quantos nós o céu visto do chão tem agora.
static func nodes(app) -> int:
	var count := 0
	for root in app.sky_watch.falls.values() + [app.sky_watch.meteors, app.sky_watch.marks]:
		if root != null and is_instance_valid(root):
			count += 1 + root.find_children("*", "", true, false).size()
	return count
