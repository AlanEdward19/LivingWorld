extends Node3D
## #1600: todas as cidades do mundo na versão simples (`far_city_model.gd`), sempre de pé: de cima são a cidade no mapa; do chão, a cidade vizinha e o prédio cujo modelo completo ainda não está
## na tela. Cada uma nasce uma vez, aos poucos e quase toda fora do fio principal, e só é refeita quando o motor diz que ela mudou; a de antes fica até a nova estar pronta. Trocar um prédio
## pelo modelo completo (`building_shown`) e de volta (`building_hidden`) é escrever um ponto numa textura. Parada, a camada não roda código por quadro.

const Model := preload("res://Scenes/render/far_city_model.gd")
const Cost := preload("res://Contract/frame_cost.gd")
const Grid := preload("res://Scenes/grid.gd")
const Urban := preload("res://Scenes/render/urban_front.gd")
const Country := preload("res://Scenes/render/country_front.gd")
const SOLID := preload("res://shaders/world/far_city.gdshader")
const FADING := preload("res://shaders/world/far_city_fading.gdshader")
const GLOW := preload("res://shaders/world/far_glow.gdshader")

const SLICE_MS := 2.0
const TALL := 8 ## andares: daí para cima nenhuma placa tapa o prédio
const CROWD := 0.85 ## a parte do casario que a placa não tapa
const FADE_S := 0.3 ## o prédio simples se desfaz por cima do completo

signal changed ## uma cidade entrou, mudou ou saiu do desenho

static var _night := 0.0
static var _open: Array[Node] = [] ## as camadas na árvore (a luz da noite vai a todas)

var is_full: Callable = func(_id: int) -> bool: return false ## o modelo completo do prédio já está na tela? (o `world_view` liga ao desenhista dos prédios)
var cities: Dictionary = {} ## id -> {version, root, skin, fading, states, texture, index, seen, chunks, glow, standing, lit}
var _home: Dictionary = {} ## prédio -> cidade
var _going: Dictionary = {} ## prédio -> quanto ainda aparece, enquanto dá lugar ao completo
var _queue: Array = [] ## cidades que o motor mandou, à espera da vez
var _job: Dictionary = {}


## A luz da noite (`day_cycle.gd`), a mesma das janelas das casas.
static func night(glow: float) -> void:
	if is_equal_approx(glow, _night):
		return
	_night = glow
	for layer in _open:
		layer._shine()


func _enter_tree() -> void:
	_open.append(self)
	_shine()


func _exit_tree() -> void:
	_open.erase(self)
	_drop_job()


func _init() -> void:
	name = "FarCities"
	set_process(false)


## `id:versão` de cada cidade desenhada ou a caminho, para o motor só mandar a que mudou.
func known() -> String:
	var have := {}
	for id: String in cities:
		have[id] = cities[id].version
	if not _job.is_empty():
		have[_job.raw.id] = _job.raw.version
	for raw: Dictionary in _queue:
		have[raw.id] = raw.version
	return ",".join(have.keys().map(func(id: String) -> String: return "%s:%s" % [id, have[id]]))


## A resposta de `GET /world/far-cities`.
func take(body: Dictionary) -> void:
	var still := {}
	for raw: Dictionary in body.get("cities", []):
		var id := String(raw.id)
		still[id] = true
		if raw.get("buildings") is Array:
			_queue = _queue.filter(func(other: Dictionary) -> bool: return other.id != raw.id)
			_queue.append(raw)
		else:
			_light(id, raw.get("lit", []))
			for other: Dictionary in _queue:
				if other.id == raw.id:
					other.lit = raw.get("lit", [])
			if not _job.is_empty() and _job.raw.id == raw.id:
				_job.raw.lit = raw.get("lit", [])
	for id: String in cities.keys():
		if not still.has(id):
			_remove(id)
	_queue = _queue.filter(func(raw: Dictionary) -> bool: return still.has(raw.id))
	if not _job.is_empty() and not still.has(_job.raw.id):
		_drop_job()
	_wake()
	if Cost.unbounded_slices:
		while busy():
			_work()


func busy() -> bool:
	return not _job.is_empty() or not _queue.is_empty()


## Outro mundo: nada do que estava desenhado vale.
func clear() -> void:
	_drop_job()
	_queue.clear()
	for id: String in cities.keys():
		_remove(id)


## #1504/#1371: a cara dos bairros ou dos lugares mudou depois de desenhadas: todas entram outra vez, e cada uma troca quando a nova está pronta.
func repaint() -> void:
	for id: String in cities:
		var again: Dictionary = cities[id].raw.duplicate()
		again["fresh"] = true
		again["lit"] = cities[id].lit.keys()
		if not _queue.any(func(raw: Dictionary) -> bool: return raw.id == id) and (_job.is_empty() or _job.raw.id != id):
			_queue.append(again)
	if not _job.is_empty():
		_queue.push_front(_job.raw)
		_drop_job()
	_wake()


## O modelo completo do prédio entrou na tela: o simples se desfaz por cima dele.
func building_shown(id: int) -> void:
	if _home.has(id) and _shown(id) > 0.0:
		_going[id] = _shown(id)
		_dress_chunk(id)
		_wake()


## O completo saiu: o simples volta no mesmo quadro, sem vão.
func building_hidden(id: int) -> void:
	_going.erase(id)
	if _home.has(id):
		_put(id, 1.0)
		cities[_home[id]].texture.update(cities[_home[id]].states)
		_dress_chunk(id)


## A cidade já está desenhada de longe?
func drawn(id: String) -> bool:
	return cities.has(id)


## Até onde os prédios a menos de `half` do meio da cidade (`from`), medido ao longo da tela (`view`), sobem nela: o casario, sem o sítio perdido lá atrás, e todas as torres; 0 se
## a cidade ainda não está desenhada.
func crown(id: String, from: Vector3, view: Basis, half: float) -> float:
	if not cities.has(id) or cities[id].seen.is_empty():
		return 0.0
	var low := PackedFloat32Array()
	var high := 0.01
	for one: Dictionary in cities[id].seen:
		var at: Vector2 = Rect2(one.box).get_center()
		var reach := Vector3(at.x, one.level + one.floors * Grid.floor_height(), at.y) - from
		if absf(reach.dot(view.x)) > half + maxf(one.box.size.x, one.box.size.y) / 2.0:
			continue
		if one.floors >= TALL:
			high = maxf(high, reach.dot(view.y))
		low.append(reach.dot(view.y))
	low.sort()
	return high if low.is_empty() else maxf(high, low[int((low.size() - 1) * CROWD)])


func _wake() -> void:
	set_process(busy() or not _going.is_empty())


func _process(delta: float) -> void:
	if not _going.is_empty():
		_fade(delta)
	if busy():
		var started := Time.get_ticks_usec()
		_work()
		Cost.add("far_cities", started)
	_wake()


func _fade(delta: float) -> void:
	var touched := {}
	for id: int in _going.keys():
		_going[id] = float(_going[id]) - delta / FADE_S
		_put(id, maxf(0.0, _going[id]))
		touched[_home[id]] = true
		if _going[id] <= 0.0:
			_going.erase(id)
			_dress_chunk(id)
	for city: String in touched:
		cities[city].texture.update(cities[city].states)


func _shown(id: int) -> float:
	var city: Dictionary = cities[_home[id]]
	return city.states.get_pixel(city.index[id], 0).r


func _put(id: int, shown: float) -> void:
	var city: Dictionary = cities[_home[id]]
	var column: int = city.index[id]
	var state: Color = city.states.get_pixel(column, 0)
	if (state.r > 0.0) != (shown > 0.0):
		var step := 1 if shown > 0.0 else -1
		city.chunks[city.place[id]].standing += step
		city.standing += step
		_shine_city(city)
	city.states.set_pixel(column, 0, Color(shown, state.g, 0))


## O quadrado em que alguém se desfaz usa o material que recorta; o que não tem mais ninguém não é desenhado.
func _dress_chunk(id: int) -> void:
	var city: Dictionary = cities[_home[id]]
	var chunk: Dictionary = city.chunks[city.place[id]]
	var fading := false
	for other: int in chunk.ids:
		if _going.has(other):
			fading = true
			break
	chunk.node.material_override = city.fading if fading else city.skin
	chunk.node.visible = chunk.standing > 0


func _light(id: String, lit: Array) -> void:
	if not cities.has(id):
		return
	var city: Dictionary = cities[id]
	var now := {}
	for one: Variant in lit:
		now[int(one)] = true
	if now == city.lit:
		return
	for one: int in city.index:
		if now.has(one) != city.lit.has(one):
			var state: Color = city.states.get_pixel(city.index[one], 0)
			city.states.set_pixel(city.index[one], 0, Color(state.r, 1.0 if now.has(one) else 0.0, 0))
	city.lit = now
	city.texture.update(city.states)


func _shine() -> void:
	for id: String in cities:
		var city: Dictionary = cities[id]
		for skin: ShaderMaterial in [city.skin, city.fading]:
			skin.set_shader_parameter("glow", _night)
		_shine_city(city)


## A poça de luz da rua: só de noite, e só enquanto a cidade é vista de longe (de perto, os postes dela já acendem).
func _shine_city(city: Dictionary) -> void:
	if city.glow != null:
		city.glow.visible = _night > 0.01 and city.standing * 2 > city.index.size()
		if city.glow.visible:
			(city.glow.material_override as ShaderMaterial).set_shader_parameter("glow", _night)


func _remove(id: String) -> void:
	for one: int in cities[id].index:
		_home.erase(one)
		_going.erase(one)
	cities[id].root.queue_free()
	cities.erase(id)
	changed.emit()


# --- montar uma cidade: ler (outro fio) -> cara de cada prédio (fatias) -> malhas (outro fio) -> entrar (uma por quadro) ---------------------

func _work() -> void:
	if _job.is_empty():
		_job = {"raw": _queue.pop_front(), "stage": "read", "task": -1, "got": {}}
		_send(func() -> Dictionary: return Model.read(_job_raw))
		return
	match String(_job.stage):
		"read":
			if _back():
				_job.read = _job.got
				_job.seen = []
				_job.stage = "dress"
		"dress":
			_dress()
		"build":
			if _back():
				_raise()
				_job.stage = "enter"
		"enter":
			_enter()


var _job_raw: Dictionary


func _send(work: Callable) -> void:
	_job_raw = _job.raw
	var box := {}
	_job.got = box
	if Cost.unbounded_slices:
		box.merge(work.call())
	else:
		_job.task = WorkerThreadPool.add_task(func() -> void: box.merge(work.call()), false, "cidade de longe")


## A tarefa acabou?
func _back() -> bool:
	if _job.task < 0:
		return true
	if not WorkerThreadPool.is_task_completed(_job.task):
		return false
	WorkerThreadPool.wait_for_task_completion(_job.task)
	_job.task = -1
	return true


func _drop_job() -> void:
	if _job.is_empty():
		return
	if int(_job.task) >= 0:
		WorkerThreadPool.wait_for_task_completion(_job.task)
	if _job.get("root") != null:
		_job.root.free()
	_job = {}


## A cara de cada prédio, às fatias. As ruas e o porte da cidade que o desenho completo usa são trocados pelos desta e devolvidos no mesmo fôlego.
func _dress() -> void:
	var read: Dictionary = _job.read
	var before: Dictionary = cities.get(read.id, {}) if not _job.raw.get("fresh", false) else {}
	var roads := Urban.roads
	var small := Country.small
	Urban.roads = read.roads
	Country.small = not read.roads.is_empty() and int(read.top) < Country.SMALL
	var same: bool = not before.is_empty() and before.small == Country.small and before.raw.get("avenues") == _job.raw.get("avenues")
	var budget := Cost.slice_ms(SLICE_MS) * 1000.0
	var started := Time.get_ticks_usec()
	while _job.seen.size() < read.rows.size():
		var row: Dictionary = read.rows[_job.seen.size()]
		var was: int = before.index.get(int(row.info.id), -1) if same else -1
		if was >= 0 and before.rows[was].raw == row.raw and before.rows[was].kind == row.kind: # o que não mudou fica como estava
			_job.seen.append(before.seen[was])
		else:
			_job.seen.append(Model.dress(row))
		if not Cost.unbounded_slices and Time.get_ticks_usec() - started >= budget:
			break
	_job.small = Country.small
	Urban.roads = roads
	Country.small = small
	if _job.seen.size() < read.rows.size():
		return
	var lamps: Array = read.lamps.map(func(at: Vector3) -> Vector3: return at + Vector3(0, Grid.lift_at(at.x, at.z), 0))
	var seen: Array = _job.seen
	var off_thread := Cost.render_off_thread() and not Cost.unbounded_slices
	_job.stage = "build"
	_send(func() -> Dictionary:
		var made := Model.build(seen, lamps)
		made.looks = Model.looks_of(seen)
		if off_thread:
			for key: Vector2i in made.chunks:
				made.chunks[key].mesh = _mesh(made.chunks[key].arrays)
		return made)


static func _mesh(arrays: Array) -> ArrayMesh:
	var mesh := ArrayMesh.new()
	if not (arrays[Mesh.ARRAY_VERTEX] as PackedVector3Array).is_empty():
		mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


## As texturas e os materiais da cidade nova, e o nó dela, ainda escondido.
func _raise() -> void:
	var seen: Array = _job.seen
	var city := {"version": String(_job.raw.version), "raw": _job.raw, "rows": _job.read.rows, "seen": seen, "small": _job.small, "index": {}, "place": {}, "chunks": {}, "lit": {}, "glow": null, "standing": 0}
	var states := Image.create_empty(maxi(1, seen.size()), 1, false, Image.FORMAT_RG8)
	for one: Variant in _job.raw.get("lit", []):
		city.lit[int(one)] = true
	for i in seen.size():
		var id: int = seen[i].id
		city.index[id] = i
		city.place[id] = Model.key_of(seen[i].box)
		states.set_pixel(i, 0, Color(1.0, 1.0 if city.lit.has(id) else 0.0, 0))
	city.states = states
	city.texture = ImageTexture.create_from_image(states)
	var looks := ImageTexture.create_from_image(_job.got.looks)
	for slot: Array in [["skin", SOLID], ["fading", FADING]]:
		var skin := ShaderMaterial.new()
		skin.shader = slot[1]
		skin.set_shader_parameter("looks", looks)
		skin.set_shader_parameter("states", city.texture)
		skin.set_shader_parameter("story", Grid.floor_height())
		skin.set_shader_parameter("glow", _night)
		city[slot[0]] = skin
	var root := Node3D.new()
	root.name = "FarCity_%s" % String(_job.raw.id).left(8)
	root.visible = false
	add_child(root)
	city.root = root
	_job.root = root
	_job.city = city
	_job.left = _job.got.chunks.keys()


## Uma malha por quadro; a última troca a cidade de antes pela nova.
func _enter() -> void:
	var city: Dictionary = _job.city
	if not _job.left.is_empty():
		var key: Vector2i = _job.left.pop_back()
		var made: Dictionary = _job.got.chunks[key]
		var node := MeshInstance3D.new()
		node.mesh = made.mesh if made.has("mesh") else _mesh(made.arrays)
		node.position = Model.origin_of(key)
		node.material_override = city.skin
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		node.name = "Far_%d_%d" % [key.x, key.y]
		city.root.add_child(node)
		city.chunks[key] = {"node": node, "ids": made.ids, "standing": made.ids.size()}
		city.standing += made.ids.size()
		made.erase("arrays")
		return
	if not _job.got.glow.is_empty():
		var glow := MeshInstance3D.new()
		glow.mesh = _mesh(_job.got.glow)
		glow.name = "StreetGlow"
		var light := ShaderMaterial.new()
		light.shader = GLOW
		glow.material_override = light
		glow.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		city.root.add_child(glow)
		city.glow = glow
	var id := String(_job.raw.id)
	_job.root = null
	_job = {}
	if cities.has(id):
		_remove(id)
	cities[id] = city
	for one: int in city.index:
		_home[one] = id
		if is_full.call(one):
			_put(one, 0.0)
	city.texture.update(city.states)
	for key: Vector2i in city.chunks:
		city.chunks[key].node.visible = city.chunks[key].standing > 0
	_shine_city(city)
	city.root.visible = true
	changed.emit()
