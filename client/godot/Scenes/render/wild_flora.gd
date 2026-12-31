extends Node3D
## #1427: a flora do mundo por dado (`GET /world/info`, `nature.plants`): cada planta diz a forma, o tamanho, as cores, em que terreno, luz e
## distância da água nasce, e em que estação floresce. Planta nova não pede código. O sorteio é fixo por célula: a mesma moita a cada visita.
## A cidade é copiada um pouco por quadro (`ROWS`) e a conta do plantio roda noutro fio; a placa recebe uma lista por forma e por grupo de pedaços.
## É só aparência: o pasto que o bicho come e a árvore que se corta são os do motor. `ground_cover.gd` segue com o detalhe de perto.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Clouds := preload("res://Scenes/render/cloud_shade.gd")
const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Cover := preload("res://Scenes/render/ground_cover.gd")
const PlantMesh := preload("res://Scenes/render/plant_mesh.gd")

const CHUNK := 16
const GROUP := 2
const ROWS := 4 ## fileiras da cidade copiadas por quadro
const REACH := [0.0, 22.0, 34.0] ## da vista, por nível
const AMOUNT := [0.0, 0.6, 1.0]
const ZOOM_FAR := Vector2(24.0, 40.0) ## a altura da vista em que some
const SEASONS := {"winter": 0, "spring": 1, "summer": 2, "autumn": 3}
const STRAW := Color(0.42, 0.34, 0.15)

const SHADER := """
shader_type spatial;
render_mode cull_disabled, specular_disabled, world_vertex_coords;
uniform vec3 center;
uniform float reach = 34.0;
uniform float amount = 1.0;
uniform vec2 wind = vec2(0.0);
CLOUD_CHUNK
global uniform float lw_wet;
global uniform float lw_snow;
varying float high;
varying float accent;
varying float solid;
varying vec3 clouded;
varying vec3 wnormal;
varying vec3 flower;
void vertex() {
	solid = UV.x;
	high = UV.y;
	accent = UV2.x;
	flower = INSTANCE_CUSTOM.rgb;
	wnormal = normalize(NORMAL);
	vec3 root = MODEL_MATRIX[3].xyz;
	float tall = length(MODEL_MATRIX[1].xyz);
	float far = length(root.xz - center.xz) / (reach * clamp(0.5 + tall * 1.2, 0.5, 1.0)); // a miúda some antes
	clouded = cloud_at(root);
	float size = amount * (1.0 - smoothstep(0.78, 1.0, far)) * mix(1.0, 0.55, lw_snow * (1.0 - solid));
	size *= mix(1.0, COLOR.a, accent); // fora da floração não há flor
	VERTEX = root + (VERTEX - root) * size;
	float gust = sin(TIME * 1.6 + root.x * 0.35 + root.z * 0.25) * 0.5 + 0.5 * sin(TIME * 2.7 + root.z * 0.9 + root.x * 0.4);
	VERTEX.xz += (wind * (0.7 + 0.6 * gust) + vec2(gust, gust * 0.6) * 0.02) * tall * 2.0 * high * high * INSTANCE_CUSTOM.a;
}
void fragment() {
	NORMAL = normalize((VIEW_MATRIX * vec4(mix(vec3(0.0, 1.0, 0.0), wnormal, solid * 0.75), 0.0)).xyz);
	vec3 col = COLOR.rgb * mix(0.66, 1.18, high);
	col = mix(col, flower * mix(0.75, 1.0, high), step(0.5, accent));
	ALBEDO = mix(col, vec3(0.80, 0.85, 0.90), lw_snow * high * 0.75) * clouded;
	BACKLIGHT = ALBEDO * 0.2 * high * (1.0 - solid);
	ROUGHNESS = 0.9;
}
"""

static var _shader: Shader

var material := ShaderMaterial.new()
var terrain ## `terrain_renderer.gd`
var taken := Callable() ## (célula) -> bool: rua, lote ou prédio
var plants: Array = [] ## as fichas, já na forma que o plantio lê
var _chunks := {} ## Vector2i -> {old, <forma>: PackedFloat32Array}
var _groups := {} ## Vector2i -> Node3D
var _marks := {}
var _key := ""
var _revision := -1
var _climate := {}
var _center := Vector3.INF
var _wind := Vector2.INF
var _amount := -1.0
var _planted_at := Vector3.INF
var _half := {} ## o pedaço em curso: {spot, row, land} e, no fio, {task, made}
var _settled := false
var _idle := true


func _init() -> void:
	name = "WildFlora"
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("CLOUD_CHUNK", Clouds.chunk())
	material.shader = _shader
	Clouds.use(material)


func _exit_tree() -> void:
	_finish()


func _finish() -> void:
	if _half.has("task"):
		WorkerThreadPool.wait_for_task_completion(_half.task)
	_half = {}


func use(list: Array) -> void:
	clear()
	plants = []
	for i in list.size():
		var raw: Dictionary = list[i]
		plants.append({"form": String(raw.get("form", "grass")), "salt": 1000 + absi(hash(String(raw.id))) % 90000,
			"tall": Grid.units(float(raw.get("heightM", 0.4))), "wide": Grid.units(float(raw.get("widthM", 0.4))),
			"color": Color(String(raw.get("color", "6a8a3a"))).srgb_to_linear(), "accent": Color(String(raw.get("accent", "e8d27a"))).srgb_to_linear(),
			"bloom": _ints(raw.get("bloomSeasons")), "terrains": _ints(raw.get("terrains")), "light": String(raw.get("light", "any")),
			"water": _far(raw.get("maxWaterDistanceM")), "sea_min": 0.0 if raw.get("minSeaDistanceM") == null else Grid.units(float(raw.minSeaDistanceM)),
			"sea_max": _far(raw.get("maxSeaDistanceM")), "density": float(raw.get("density", 0.5)), "patch": Grid.units(float(raw.get("patchM", 8.0))),
			"green": bool(raw.get("evergreen", false))})


static func _ints(list: Variant) -> Array:
	return (list as Array).map(func(v) -> int: return int(v)) if list is Array else []


static func _far(value: Variant) -> float:
	return INF if value == null else Grid.units(float(value))


func reach() -> float:
	return REACH[clampi(Levels.of("cover"), 0, 2)]


func settled() -> bool:
	return _settled or _idle


func clear() -> void:
	_finish()
	for node: Node3D in _groups.values():
		node.queue_free()
	_groups.clear()
	_chunks.clear()
	_marks.clear()
	_key = ""
	_settled = false


func step(at: Vector3, zoom: float, wind: Vector2) -> void:
	var shown: float = 1.0 - smoothstep(ZOOM_FAR.x, ZOOM_FAR.y, zoom)
	if not Levels.on("cover") or plants.is_empty() or shown <= 0.0 or terrain == null or terrain.ground_mesh == null:
		if not _chunks.is_empty() or not _half.is_empty():
			clear()
		_idle = true
		return
	_idle = false
	if at != _center:
		_center = at
		material.set_shader_parameter("center", at)
	if wind != _wind:
		_wind = wind
		material.set_shader_parameter("wind", wind * 0.06)
	if shown != _amount:
		_amount = shown
		material.set_shader_parameter("amount", shown)
	if _key != "" and (not _settled or at.distance_squared_to(_planted_at) > 4.0):
		_planted_at = at
		_settled = not _work(at)


## Como em `ground_cover.season`: só o que mudou é replantado.
func season(climate: Dictionary, revision: int) -> void:
	if terrain == null or terrain.ground_mesh == null:
		return
	var key := "%d|%d|%s" % [Levels.of("cover"), terrain.ground_mesh.get_instance_id(), terrain.season_signature(climate)]
	if key == _key and revision == _revision:
		return
	if key != _key:
		_key = key
		_climate = climate
		_finish()
		material.set_shader_parameter("reach", reach())
		for old: Dictionary in _chunks.values():
			old.old = true
	else:
		for spot: Vector2i in _chunks:
			if _mark(spot) != _marks.get(spot, 0):
				_chunks[spot].old = true
	_revision = revision
	_settled = false


func _mark(spot: Vector2i) -> int:
	if not taken.is_valid():
		return 0
	var full := PackedByteArray()
	full.resize(CHUNK * CHUNK)
	for y in CHUNK:
		for x in CHUNK:
			full[y * CHUNK + x] = int(taken.call(spot * CHUNK + Vector2i(x, y)))
	return hash(full)


## Um passo do plantio; falso se não há mais o que fazer.
func _work(at: Vector3) -> bool:
	if _half.has("task"):
		if WorkerThreadPool.is_task_completed(_half.task):
			WorkerThreadPool.wait_for_task_completion(_half.task)
			var spot: Vector2i = _half.spot
			_chunks[spot] = _half.made
			_half = {}
			_gather(spot)
		return true
	if not _half.is_empty():
		_copy_rows()
		return true
	var here := Vector2(at.x, at.z)
	var far := reach()
	var best := Vector2i.MAX
	var least := INF
	for x in range(floori((at.x - far) / CHUNK), floori((at.x + far) / CHUNK) + 1):
		for y in range(floori((at.z - far) / CHUNK), floori((at.z + far) / CHUNK) + 1):
			var spot := Vector2i(x, y)
			var away := _away(spot, here)
			if away > far or (_chunks.has(spot) and not _chunks[spot].old):
				continue
			if away + (1000.0 if _chunks.has(spot) else 0.0) < least:
				least = away + (1000.0 if _chunks.has(spot) else 0.0)
				best = spot
	if best != Vector2i.MAX:
		_marks[best] = _mark(best)
		_half = {"spot": best, "row": 0, "land": {"kind": PackedInt32Array(), "color": PackedColorArray(), "shade": PackedFloat32Array(), "wet": PackedFloat32Array(), "sea": PackedFloat32Array()}}
		_copy_rows()
		return true
	for spot: Vector2i in _chunks:
		if _away(spot, here) > far + CHUNK * 0.5:
			_chunks.erase(spot)
			_marks.erase(spot)
			_gather(spot)
			return true
	return false


static func _away(spot: Vector2i, here: Vector2) -> float:
	return here.distance_to(here.clamp(Vector2(spot) * CHUNK, Vector2(spot + Vector2i.ONE) * CHUNK))


## O que o plantio precisa saber da cidade, copiado no fio principal; pronto o pedaço, a conta vai para outro.
func _copy_rows() -> void:
	var land: Dictionary = _half.land
	var store = terrain.store
	var wide: int = maxi(Grid.hill_nx - 1, 0)
	var high: int = maxi(Grid.hill_ny - 1, 0)
	var woods = terrain.get("scenery")
	for y in range(_half.row, mini(_half.row + ROWS, CHUNK)):
		for x in CHUNK:
			var cell: Vector2i = _half.spot * CHUNK + Vector2i(x, y)
			var kind := int(store.terrain.get(cell, -1))
			if kind >= 0 and (store.rivers.has(cell) or (taken.is_valid() and taken.call(cell))):
				kind = -1
			land.kind.append(kind)
			land.color.append(terrain.shown_color(cell) if kind >= 0 else Color.BLACK)
			var trees := 0
			if kind >= 0 and woods != null:
				for way: Vector2i in [Vector2i.ZERO, Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]:
					trees += int(woods.has_tree(cell + way))
				if woods.has_tree(cell):
					trees += 10
			land.shade.append(float(trees))
			var i := cell.y * wide + cell.x
			var inside := cell.x >= 0 and cell.y >= 0 and cell.x < wide and cell.y < high
			land.wet.append(terrain.fresh_far[i] if inside and i < terrain.fresh_far.size() else (_to_river(cell) if kind >= 0 else INF))
			land.sea.append(terrain.sea_far[i] if inside and i < terrain.sea_far.size() else INF)
	_half.row += ROWS
	if _half.row >= CHUNK:
		var season_now: int = SEASONS.get(Season.season_key(_climate), 2)
		var bare := 1.0 - Season.leaf_fraction(_climate)
		var white := Season.snow_cover(_climate) > 0.0
		var made := {"old": false}
		_half.made = made
		_half.task = WorkerThreadPool.add_task(sow.bind(_half.spot, land, plants, season_now, bare, white, float(AMOUNT[clampi(Levels.of("cover"), 0, 2)]), made))


func _to_river(cell: Vector2i) -> float:
	var least := INF
	for y in range(-2, 3):
		for x in range(-2, 3):
			if terrain.store.rivers.has(cell + Vector2i(x, y)):
				least = minf(least, Vector2(x, y).length())
	return least


## O plantio de um pedaço (qualquer fio): enche `made` com a lista de cada forma, pronta para a placa.
static func sow(spot: Vector2i, land: Dictionary, sheets: Array, season_now: int, bare: float, white: bool, much: float, made: Dictionary) -> void:
	var lists := {}
	for n in CHUNK * CHUNK:
		var kind: int = land.kind[n]
		if kind < 0:
			continue
		var cell := spot * CHUNK + Vector2i(n % CHUNK, n / CHUNK)
		var trees: float = land.shade[n]
		var shade := clampf(fmod(trees, 10.0) * 0.4 + (0.45 if kind == 3 else 0.0), 0.0, 1.0)
		for plant: Dictionary in sheets:
			if not plant.terrains.is_empty() and kind not in plant.terrains:
				continue
			if land.wet[n] > plant.water or land.sea[n] < plant.sea_min or land.sea[n] > plant.sea_max:
				continue
			if white and not plant.green and plant.form in ["flower", "fern", "creeper"]:
				continue
			var many: float = plant.density * much
			if plant.light == "open":
				many *= 1.0 - shade
			elif plant.light == "wood":
				many *= shade
			if plant.patch > 0.0:
				many *= clampf((Cover.drift(cell, plant.salt, maxf(plant.patch, 1.0)) - 0.42) * 4.0, 0.0, 1.8)
			if trees >= 10.0 and plant.form == "bush":
				many = 0.0 # o pé da árvore já está ali
			for k in int(many + Scenery.cell_hash(cell, plant.salt + 1)):
				_one(lists, plant, cell, k, land.color[n], season_now, bare)
	for form: String in lists:
		made[form] = Cover.packed(lists[form])


static func _one(lists: Dictionary, plant: Dictionary, cell: Vector2i, k: int, ground: Color, season_now: int, bare: float) -> void:
	var salt: int = plant.salt + 10 + k * 7
	var roll := Scenery.cell_hash(cell, salt)
	var size := 0.7 + 0.55 * roll
	var place := Cover._at(cell, salt + 1, Vector3(plant.wide * size, plant.tall * size, plant.wide * size))
	if place.basis.y.y < 0.72 * place.basis.y.length():
		return # paredão: a planta não se segura
	var green: Color = (plant.color as Color).lerp(ground, 0.42)
	green = green.lerp(STRAW, 0.0 if plant.green else bare * (0.75 if plant.form != "bush" else 0.55)).lightened(0.10 * Scenery.cell_hash(cell, salt + 2))
	var bloom := 1.0 if (plant.bloom.is_empty() or season_now in plant.bloom) and (plant.form != "fern") else 0.0
	if bloom > 0.0 and plant.form in ["bush", "creeper", "grass"] and Scenery.cell_hash(cell, salt + 3) > 0.7:
		bloom = 0.0 # nem todo pé está em flor
	green.a = bloom
	if not lists.has(plant.form):
		lists[plant.form] = []
	lists[plant.form].append([place, green, plant.accent, 0.12 if plant.form in ["bush", "creeper"] else 1.0])


func _gather(spot: Vector2i) -> void:
	var group := Vector2i((Vector2(spot) / GROUP).floor())
	var node: Node3D = _groups.get(group)
	var any := false
	for form in PlantMesh.FORMS:
		var all := PackedFloat32Array()
		for y in GROUP:
			for x in GROUP:
				all.append_array(_chunks.get(group * GROUP + Vector2i(x, y), {}).get(form, PackedFloat32Array()))
		var drawn: MultiMeshInstance3D = node.get_node_or_null(form) if node != null else null
		if all.is_empty():
			if drawn != null:
				drawn.visible = false
			continue
		any = true
		if node == null:
			node = Node3D.new()
			add_child(node)
			_groups[group] = node
		if drawn == null:
			drawn = MultiMeshInstance3D.new()
			drawn.name = form
			drawn.multimesh = MultiMesh.new()
			drawn.multimesh.transform_format = MultiMesh.TRANSFORM_3D
			drawn.multimesh.use_colors = true
			drawn.multimesh.use_custom_data = true
			drawn.multimesh.mesh = PlantMesh.of(form)
			drawn.material_override = material
			drawn.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			node.add_child(drawn)
		drawn.visible = true
		drawn.multimesh.instance_count = all.size() / Cover.STRIDE
		drawn.multimesh.buffer = all
	if not any and node != null:
		node.queue_free()
		_groups.erase(group)


func instance_count() -> int:
	var total := 0
	for node: Node3D in _groups.values():
		for drawn: MultiMeshInstance3D in node.get_children():
			total += drawn.multimesh.instance_count if drawn.visible else 0
	return total
