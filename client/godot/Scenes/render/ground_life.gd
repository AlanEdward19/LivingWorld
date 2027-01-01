extends Node3D
## #1320: a vida do chão: junta o que cresce (`ground_cover.gd`), o que fica do passo (`footprints.gd`) e o que o vento leva
## (`drifting.gd`) e os liga ao que o motor já disse do terreno, das ruas, do tempo e de quem anda perto.

const SpeedSound := preload("res://Scenes/speed/speed_sound.gd")
const GLASS_PM := 20 ## #1361: até aqui o dano é só das vidraças (`HighSpeed.GlassPm` do motor)
const GLASS := Color(0.62, 0.78, 0.84)
const Cover := preload("res://Scenes/render/ground_cover.gd")
const Footprints := preload("res://Scenes/render/footprints.gd")
const Drifting := preload("res://Scenes/render/drifting.gd")
const Shards := preload("res://Scenes/render/shards.gd")
const Gaze := preload("res://Scenes/render/gaze.gd")
const Damage := preload("res://Scenes/power/structure_damage.gd")
const Highway := preload("res://Scenes/render/highway_layer.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const Grid := preload("res://Scenes/grid.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")

const NEAR := 12.0 ## da vista: quem deixa pegada
const STEP_S := 0.05 ## e se alguém deu um passo
const LOOK_S := 0.4 ## de quanto em quanto se procura quem está perto e se o chão mudou (por quadro, só quem já foi achado)

const Flora := preload("res://Scenes/render/wild_flora.gd")

var cover := Cover.new()
var flora := Flora.new() ## #1427: a flora por dado, até mais longe que o capim de perto
var steps := Footprints.new()
var drift := Drifting.new()
var shards := Shards.new()
var gaze := Gaze.new()
var world ## `world_view.gd`
## O corpo de quem joga (nulo sem ele). #1413: guardado pelo id, não pela referência: quem lê (`scene_looks`) o faz a cada 0,1 s e o passo roda
## por quadro; liberado no meio (troca de escopo, morte, saída da casa), volta nulo em vez de um objeto morto.
var own: Node3D:
	get: return instance_from_id(_own_id) as Node3D if _own_id != 0 else null
	set(body): _own_id = body.get_instance_id() if body != null else 0
var _own_id := 0
var _taken_revision := 0
var _search := false ## a cidade já foi olhada; falta quem está perto
var _wait := 0.0
var _near: Array = []
var _taken_key := ""
var _wells := {} ## as células de poço e chafariz: nada cresce por dentro deles
var _push := Vector2.ZERO
var _carried := "" ## o que o vento leva agora
var _since := 0.0
var _moved := false ## a leitura lenta acabou de rodar: o vento, a estação ou uma árvore podem ter mudado
var _at := Vector3.INF
var _zoom := -1.0
var _had := false ## havia alguém na última olhada: a próxima ainda solta quem saiu


func _init() -> void:
	name = "GroundLife"
	add_child(cover)
	add_child(flora)
	add_child(steps)
	add_child(drift)
	add_child(shards)


## Cada terreno novo traz um cenário novo: ouve o de agora.
func _listen() -> void:
	if not world.buildings.broke.is_connected(broke):
		world.buildings.broke.connect(broke)
	var trees = world.terrain.scenery
	if trees != null and not trees.chopped.is_connected(chopped):
		trees.chopped.connect(chopped)


var _paved := {} ## #1369: asfalto, calçada e cimento da avenida


func built(cell: Vector2i) -> bool:
	return _wells.has(cell) or Highway.covered.has(cell) or _paved.has(cell) or world.ground.drawn_roads.has(cell) or world.ground.lot_cells.has(cell) or world._house_cells().has(cell)


## O chão sob um ponto, como `Footprints.kind_of` o lê: a rua diz o dela; fora dela, o tempo do lugar.
func ground_kind(at: Vector3) -> String:
	var cell := Vector2i(floori(at.x), floori(at.z))
	if world._house_cells().has(cell):
		return ""
	var road: Dictionary = world.ground.drawn_roads.get(cell, {})
	var said := Look.road_ground(road)
	return Footprints.kind_of(said if said != "" else String(world.weather.weather.get("ground", "")), int(road.get("surface", -1)),
		int(world.store.terrain.get(cell, -1)))


## O que o projétil solta ao bater (`power_layer.bits`).
func bits(at: Vector3, out: Vector3, color: Color, size: float) -> void:
	shards.burst(at, out, color.srgb_to_linear(), size, 9, Vector3.ONE * size, Grid.lift_at(at.x, at.z), 2.5)


## O prédio que o motor feriu solta blocos do material da parede, de faces de rua sorteadas pelo próprio prédio; o pó sobe junto.
func broke(node: Node3D, info: Dictionary, steps_down: int) -> void:
	var roof: Dictionary = node.get_meta("roof", {})
	if roof.is_empty():
		return
	var edges: Array = Damage._edges(roof.cells, node.get_meta("door_at", Vector3.INF))
	var low := float(node.get_meta("level", 0.0))
	var id := int(info.get("id", 0))
	var panes := int(info.get("damage_pm", 0)) <= GLASS_PM ## #1361: só os vidros
	if panes:
		SpeedSound.glass(node, Vector3(edges[0][0].x + 0.5, low + float(roof.base) * 0.5, edges[0][0].y + 0.5) if not edges.is_empty() else Vector3.ZERO)
	for k in mini(steps_down * 3, 9) if not edges.is_empty() else 0:
		var edge: Array = edges[hash(Vector3i(id, Damage.level(info), k)) % edges.size()]
		var out := Vector3(edge[1].x, 0, edge[1].y)
		var at := Vector3(edge[0].x + 0.5, low + float(roof.base) * (0.35 + 0.2 * (k % 3)), edge[0].y + 0.5) + out * 0.56
		if panes:
			shards.burst(at, out * Grid.units(1.6), GLASS, 0.035, 16, Vector3(0.5, float(roof.base) * 0.3, 0.5) - out.abs() * 0.4, Grid.lift_at(at.x + out.x * 0.4, at.z + out.z * 0.4))
			continue
		var color: Color = world.buildings.WALL_COLORS.get(roof.cells[edge[0]], Damage.PLAIN)
		shards.burst(at, out * Grid.units(2.2), color.srgb_to_linear(), 0.11, 12, Vector3(0.8, float(roof.base) * 0.5, 0.8) - out.abs() * 0.7, Grid.lift_at(at.x + out.x * 0.4, at.z + out.z * 0.4))
		steps.puff(Vector3(at.x, low, at.z), 1, 0.9)


func chopped(at: Vector3, spread: float, felled: bool) -> void:
	var ground := Grid.lift_at(at.x, at.z)
	shards.burst(at, Vector3(0.3, 0.8, 0.2), Color("8a6a48").srgb_to_linear(), 0.05, 18 if felled else 7, Vector3(0.25, 0.3, 0.25), ground)
	shards.burst(at + Vector3.UP * spread, Vector3(0.2, 0.3, 0.4), Color("5f8a3f").srgb_to_linear(), 0.035, 22 if felled else 8, Vector3(spread, spread, spread), ground)


func walkers(at: Vector3) -> Array:
	var out: Array = []
	for actor in world.npcs.nodes.values():
		if is_instance_valid(actor) and actor.near_detail and actor.visible and actor.position.distance_squared_to(at) < NEAR * NEAR:
			out.append(actor)
	return out


## Há o que andar neste quadro: capim por plantar, pó, lasca ou folha no ar. Parado, quem chama passa de vez em quando.
func awake() -> bool:
	return visible and (steps.visible or shards.visible or drift.visible or not cover.settled() or not flora.settled())


## `outside`: ao ar livre na cidade; `light`: a luz do dia (0–1).
func step(delta: float, at: Vector3, zoom: float, outside: bool, light: float) -> void:
	if visible != outside:
		visible = outside
		if not outside:
			cover.clear()
			flora.clear()
			gaze.step(1.0, [], null)
			_near = []
			_wait = 0.0
	if not outside:
		return
	_wait -= delta
	if _wait <= 0.0:
		_wait = LOOK_S
		_look(at, zoom)
		_moved = true
		_search = true
	elif _search: # quem está perto fica para o quadro seguinte: as duas olhadas juntas davam meio milissegundo num quadro só
		_search = false
		_near = walkers(at) if zoom < Cover.ZOOM_FAR.y else []
	if _moved or not cover.settled() or not flora.settled() or at != _at or zoom != _zoom: # vista parada e tudo plantado: nada a refazer
		_moved = false
		_at = at
		_zoom = zoom
		cover.step(at, zoom, _push)
		flora.step(at, zoom, _push)
		if world.terrain.scenery != null:
			world.terrain.scenery.look_from(at, zoom)
	if steps.visible:
		steps.age(delta, light)
	shards.step(delta)
	if _carried != "" or drift.visible:
		drift.step(delta, at, Grid.lift_at(at.x, at.z), _push * 6.0, _carried)
	_since += delta
	if _since >= STEP_S and (_had or not _near.is_empty()):
		var people := _near.filter(func(actor) -> bool: return is_instance_valid(actor))
		_had = not people.is_empty()
		steps.watch(people, ground_kind)
		gaze.step(_since, people, own)
		_since = 0.0


## O que muda devagar: o tempo do motor, a cidade em volta e quem está perto.
func _look(at: Vector3, zoom: float) -> void:
	var now: Dictionary = world.weather.weather
	_push = Look.wind_push(now)
	_carried = Drifting.carried(float(now.get("wind", 0.0)), String(now.get("ground", "")), Look.falling(now).kind != "", world.store.climate) if zoom < Cover.ZOOM_FAR.y else ""
	_listen()
	cover.terrain = world.terrain
	cover.taken = built
	_wells.clear()
	for well: Dictionary in world.store.wells.values():
		_wells[well.cell] = true
	var avenues: Node = world.ground.get_node_or_null("Avenues")
	_paved = avenues.kinds if avenues != null else {}
	var key := "%d|%d|%d|%d|%d|%d" % [Highway.version, _paved.size(), world.ground.drawn_roads.size(), world.ground.lot_cells.size(), world.buildings.revision, _wells.hash()]
	if key != _taken_key:
		_taken_key = key
		_taken_revision += 1
	cover.given = flora.forms()
	cover.season(world.store.climate, _taken_revision)
	flora.terrain = world.terrain
	flora.taken = built
	flora.season(world.store.climate, _taken_revision)
	if not Levels.on("steps"):
		steps.visible = false
