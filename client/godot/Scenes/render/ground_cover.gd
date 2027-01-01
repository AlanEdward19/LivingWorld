extends Node3D
## #1320: o que cresce e cai no chão perto da vista: capim, flor, samambaia, arbusto, junco, pedra de rio, folha caída e graveto, por instância. Sai do terreno do motor
## (nada em rua, lote, prédio ou água), da estação e da neve; a cor é a do próprio chão. Anda em pedaços de `CHUNK` células, plantados
## em `ROWS` fileiras por quadro, e some aos poucos com a distância e com o zoom: longe não há nó.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Clouds := preload("res://Scenes/render/cloud_shade.gd")
const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Shapes := preload("res://Scenes/render/tree_shapes.gd")
const Season := preload("res://Scenes/render/season_palette.gd")

const CHUNK := 12 ## o plantio anda de pedaço em pedaço
const GROUP := 2 ## e o desenho junta 2×2 deles: na rua o que pesa é cada desenho no processador, não o capim em si; o que é pouco (pedrinha, folha, samambaia, arbusto, junco, pedra) vai num só de cada
const STRIDE := 20 ## números por item na placa
const ROWS := 2 ## fileiras plantadas por quadro
const REACH := 12.0 ## da vista: daqui para fora não há nada (some entre 60% e 100%)
const TUFTS := [0, 6, 14] ## por célula de capim cheio, por nível
const ZOOM_FAR := Vector2(12.0, 20.0) ## a altura da vista em que o capim começa a sumir e some
const GREEN := {1: 1.0, 3: 0.75, 6: 0.25, 2: 0.12} ## (ids do motor, na ordem de `TERRAIN_COLORS`, do 1) o quanto do capim cheio cada terreno do motor tem
const STONY := {4: 1.3, 3: 0.6, 6: 0.7, 2: 0.5, 1: 0.15} ## e de pedrinha e graveto
const FLOWERS := [Color("e8e0f0"), Color("e8c84a"), Color("c86a8a"), Color("7a7ad0")]

const SHADER := """
shader_type spatial;
render_mode cull_disabled, specular_disabled, world_vertex_coords; // no mundo: sem inverter a matriz em cada ponto de cada folha
uniform vec3 center;
uniform float reach = 12.0;
uniform float amount = 1.0; // o zoom
uniform vec2 wind = vec2(0.0);
CLOUD_CHUNK
global uniform float lw_wet;
global uniform float lw_snow;
varying vec3 tip;
varying float high;
varying vec3 clouded;
varying float solid; // 1: pedra e arbusto, com volume; 0: folha fina, que acende como o chão
varying vec3 wnormal;
void vertex() {
	solid = UV.x;
	wnormal = normalize(NORMAL);
	vec3 root = MODEL_MATRIX[3].xyz;
	float far = length(root.xz - center.xz) / reach;
	high = UV.y;
	clouded = cloud_at(root);
	float size = amount * (1.0 - smoothstep(0.6, 1.0, far)) * mix(1.0, 0.35, lw_snow * step(0.5, INSTANCE_CUSTOM.a));
	VERTEX = root + (VERTEX - root) * size;
	float gust = sin(TIME * 1.7 + root.x * 0.9 + root.z * 0.6) * 0.5 + 0.5 * sin(TIME * 2.9 + root.z * 1.3);
	VERTEX.xz += (wind * (0.7 + 0.5 * gust) + vec2(gust) * 0.008) * high * high * INSTANCE_CUSTOM.a;
	tip = INSTANCE_CUSTOM.rgb;
}
void fragment() {
	NORMAL = normalize((VIEW_MATRIX * vec4(mix(vec3(0.0, 1.0, 0.0), wnormal, solid), 0.0)).xyz); // acende como o chão, dos dois lados: sem recorte escuro
	vec3 col = mix(COLOR.rgb * mix(0.86, 0.42, solid), tip, high);
	ALBEDO = mix(col * (1.0 + 0.06 * lw_wet), // molhado, o chão clareia um pouco com o céu e o capim vai com ele
		 vec3(0.80, 0.85, 0.90), lw_snow * high * 0.8) * clouded;
	BACKLIGHT = ALBEDO * 0.16 * high;
	ROUGHNESS = 0.9;
}
"""

static var _shader: Shader
static var _tuft: ArrayMesh
static var _bit: ArrayMesh
static var _more := {} ## nome -> malha

var material := ShaderMaterial.new()
var terrain ## `terrain_renderer.gd`: a cor do chão e as células
var taken := Callable() ## (célula) -> bool: rua, lote ou prédio
var given := {} ## #1427: as formas que a flora por dado já planta (`wild_flora.gd`): cada forma vem de uma camada só
var _chunks := {} ## Vector2i -> {old, tuft, bit, fern, bush, reed, stone}: as listas prontas para a placa
var _groups := {} ## Vector2i -> Node3D: o desenho de cada grupo de pedaços
var _rest: Node3D ## o do que é pouco
var _key := ""
var _revision := -1
var _climate := {}
var _marks := {} ## pedaço -> o que é rua, lote ou prédio nele quando foi plantado
var _amount := 0.0
var _center := Vector3.INF
var _wind := Vector2.INF
var _planted_at := Vector3.INF
var _half := {} ## o pedaço que está sendo plantado: {spot, row, made}
var _idle := false ## desligado, alto demais ou sem chão: também não há o que plantar
var _settled := false ## nada a plantar nem a tirar até a vista andar ou o plantio mudar


func _init() -> void:
	name = "GroundCover"
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("CLOUD_CHUNK", Clouds.chunk())
	material.shader = _shader
	material.set_shader_parameter("reach", REACH)
	Clouds.use(material)


## A moita: oito folhas finas em leque.
static func tuft() -> ArrayMesh:
	if _tuft == null:
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		for k in 8:
			var out := Vector3.RIGHT.rotated(Vector3.UP, k * 2.4)
			var foot := out * 0.014 * k
			var side := out.cross(Vector3.UP) * 0.010
			for corner: Array in [[foot - side, 0.0], [foot + side, 0.0], [foot + out * (0.03 + 0.012 * k) + Vector3.UP * (0.125 - 0.007 * k + 0.018 * (k % 3)), 1.0]]:
				tool.set_uv(Vector2(0, corner[1]))
				tool.set_normal(Vector3.UP)
				tool.add_vertex(corner[0])
		_tuft = tool.commit()
	return _tuft


## A pedrinha, a folha e o graveto: um losango baixo, que a escala da instância estica.
static func bit() -> ArrayMesh:
	if _bit == null:
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		var ring := [Vector3(0.05, 0, 0), Vector3(0.01, 0, 0.035), Vector3(-0.045, 0, 0.01), Vector3(-0.005, 0, -0.04)]
		for k in 4:
			for at: Array in [[ring[k], 0.0], [ring[(k + 1) % 4], 0.0], [Vector3(0, 0.03, 0), 1.0]]:
				tool.set_uv(Vector2(0, at[1]))
				tool.set_normal(Vector3.UP)
				tool.add_vertex(at[0])
		_bit = tool.commit()
	return _bit


## A samambaia: sete folhas em arco, com os folíolos de lado.
static func fern() -> ArrayMesh:
	if not _more.has("fern"):
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		for k in 7:
			var out := Vector3.RIGHT.rotated(Vector3.UP, k * TAU / 7.0 + 0.3 * (k % 2))
			var side := out.cross(Vector3.UP)
			var long := 0.26 + 0.05 * (k % 3)
			for n in 7:
				var t := (n + 0.6) / 7.0
				var at := out * long * t + Vector3.UP * (0.24 * sin(t * 2.3))
				var next := out * long * (t + 0.16) + Vector3.UP * (0.24 * sin((t + 0.16) * 2.3))
				var wide := 0.075 * sin((t * 0.85 + 0.12) * PI)
				for way: float in [-1.0, 1.0]:
					_blade(tool, at, next, at.lerp(next, 0.75) + side * way * wide - Vector3.UP * wide * 0.3, 0.25 + 0.6 * t)
		_more.fern = tool.commit()
	return _more.fern


static func _blade(tool: SurfaceTool, a: Vector3, b: Vector3, tip_at: Vector3, tone: float) -> void:
	for corner: Array in [[a, tone * 0.6], [b, tone], [tip_at, minf(tone + 0.25, 1.0)]]:
		tool.set_uv(Vector2(0, corner[1]))
		tool.set_normal(Vector3.UP)
		tool.add_vertex(corner[0])


## O junco: hastes altas quase em pé, três com a espiga.
static func reed() -> ArrayMesh:
	if not _more.has("reed"):
		var tool := SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		for k in 7:
			var out := Vector3.RIGHT.rotated(Vector3.UP, k * 2.4)
			var foot := out * 0.026 * k
			var side := out.cross(Vector3.UP) * 0.013
			var tall := 0.62 + 0.3 * Scenery.cell_hash(Vector2i(k, 3))
			var bend := foot + out * (0.03 + 0.05 * (k % 3)) + Vector3.UP * tall * 0.62
			var end := bend + out * (0.05 + 0.06 * (k % 4)) + Vector3.UP * tall * 0.38
			for corner: Array in [[foot - side, 0.0], [foot + side, 0.0], [bend + side, 0.7], [foot - side, 0.0], [bend + side, 0.7], [bend - side, 0.7], [bend - side, 0.7], [bend + side, 0.7], [end, 1.0]]:
				tool.set_uv(Vector2(0, corner[1]))
				tool.set_normal(Vector3.UP)
				tool.add_vertex(corner[0])
		_more.reed = tool.commit()
	return _more.reed


## A pedra de rio: seixo irregular, escuro embaixo.
static func stone() -> ArrayMesh:
	if not _more.has("stone"):
		var ball := SphereMesh.new()
		ball.radial_segments = 7
		ball.rings = 3
		var arrays := ball.get_mesh_arrays()
		var at: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
		for i in at.size():
			var v := at[i]
			at[i] = Vector3(v.x, v.y * 0.62, v.z) * (0.82 + 0.36 * Scenery.cell_hash(Vector2i(roundi(v.x * 20), roundi(v.z * 20)), roundi(v.y * 20)))
		_more.stone = _solid(at, arrays[Mesh.ARRAY_INDEX], func(v: Vector3) -> float: return clampf(0.55 + v.y * 1.6, 0.0, 1.0))
	return _more.stone


static func bush() -> ArrayMesh:
	if not _more.has("bush"):
		var from := Shapes.bush().surface_get_arrays(0)
		var tones: PackedColorArray = from[Mesh.ARRAY_COLOR]
		var uv := PackedVector2Array()
		for c in tones:
			uv.append(Vector2(1.0, clampf((c.r - 0.3) / 0.8, 0.0, 1.0)))
		var arrays := []
		arrays.resize(Mesh.ARRAY_MAX)
		for part: int in [Mesh.ARRAY_VERTEX, Mesh.ARRAY_NORMAL]:
			arrays[part] = from[part]
		arrays[Mesh.ARRAY_TEX_UV] = uv
		_more.bush = ArrayMesh.new()
		_more.bush.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return _more.bush


static func _solid(at: PackedVector3Array, index: PackedInt32Array, tone: Callable) -> ArrayMesh:
	var tool := SurfaceTool.new()
	tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in index:
		tool.set_uv(Vector2(1.0, tone.call(at[i])))
		tool.add_vertex(at[i])
	tool.generate_normals()
	return tool.commit()


## `zoom`: a altura da vista (unidades); `wind`: o empurrão do vento do motor.
func step(at: Vector3, zoom: float, wind: Vector2) -> void:
	var amount: float = 1.0 - smoothstep(ZOOM_FAR.x, ZOOM_FAR.y, zoom)
	if not Levels.on("cover") or amount <= 0.0 or terrain == null or terrain.ground_mesh == null:
		if not _chunks.is_empty():
			clear()
		_idle = true
		return
	_idle = false
	if at != _center:
		_center = at
		material.set_shader_parameter("center", at)
	if wind != _wind:
		_wind = wind
		material.set_shader_parameter("wind", wind * 0.012)
	if amount != _amount:
		_amount = amount
		material.set_shader_parameter("amount", amount)
	if _key != "" and (not _settled or at.distance_squared_to(_planted_at) > 1.0):
		_planted_at = at
		_settled = not _one_chunk(at)


func settled() -> bool:
	return _settled or _idle


## O que muda o plantio: estação, ruas e lotes, terreno e nível. Quem chama confere de tempos em tempos; `step` só planta.
## `revision`: a cidade mudou em algum lugar: só o pedaço em que rua, lote ou prédio mudou é replantado.
func season(climate: Dictionary, revision: int) -> void:
	if terrain == null or terrain.ground_mesh == null:
		return
	var key := "%d|%d|%s|%s" % [Levels.of("cover"), terrain.ground_mesh.get_instance_id(), terrain.season_signature(climate), given.keys()]
	if key == _key and revision != _revision:
		_revision = revision
		for spot: Vector2i in _chunks:
			if _mark(spot) != _marks.get(spot, 0):
				_chunks[spot].old = true
				_settled = false
		if not _half.is_empty() and _mark(_half.spot) != _marks.get(_half.spot, 0):
			_half = {}
			_settled = false
	if key != _key:
		_revision = revision
		_key = key
		_climate = climate
		_settled = false
		_half = {}
		for old: Dictionary in _chunks.values():
			old.old = true


## Quais células do pedaço estão tomadas, num número.
func _mark(spot: Vector2i) -> int:
	if not taken.is_valid():
		return 0
	var full := PackedByteArray()
	full.resize(CHUNK * CHUNK)
	for y in CHUNK:
		for x in CHUNK:
			full[y * CHUNK + x] = int(taken.call(spot * CHUNK + Vector2i(x, y)))
	return hash(full)


func clear() -> void:
	_marks.clear()
	for node: Node3D in _groups.values():
		node.queue_free()
	if _rest != null:
		_rest.queue_free()
	_rest = null
	_groups.clear()
	_chunks.clear()
	_half = {}
	_key = ""
	_settled = false


## Um pouco por quadro: o que falta mais perto da vista, depois o vencido; o que ficou longe sai.
func _one_chunk(at: Vector3) -> bool: ## falso: não havia mais o que fazer
	if not _half.is_empty():
		_grow_half()
		return true
	var best := Vector2i.MAX
	var least := INF
	var here := Vector2(at.x, at.z)
	var lo := Vector2i(floori((at.x - REACH) / CHUNK), floori((at.z - REACH) / CHUNK))
	var hi := Vector2i(floori((at.x + REACH) / CHUNK), floori((at.z + REACH) / CHUNK))
	for x in range(lo.x, hi.x + 1):
		for y in range(lo.y, hi.y + 1):
			var spot := Vector2i(x, y)
			if _chunks.has(spot) and not _chunks[spot].old or _away(spot, here) > REACH:
				continue
			var far := (Vector2(spot) + Vector2(0.5, 0.5)).distance_to(here / CHUNK) + (100.0 if _chunks.has(spot) else 0.0)
			if far < least:
				least = far
				best = spot
	if best != Vector2i.MAX:
		_half = {"spot": best, "row": 0, "made": {"old": false}}
		_marks[best] = _mark(best)
		_grow_half()
		return true
	for spot: Vector2i in _chunks:
		if _away(spot, here) > REACH + CHUNK * 0.5:
			var gone: Dictionary = _chunks[spot]
			_chunks.erase(spot)
			_marks.erase(spot)
			_gather(spot, _has_rest(gone))
			return true
	return false


## A distância da vista ao pedaço (0 dentro dele).
static func _away(spot: Vector2i, here: Vector2) -> float:
	return here.distance_to(here.clamp(Vector2(spot) * CHUNK, Vector2(spot + Vector2i.ONE) * CHUNK))


func _grow_half() -> void:
	var spot: Vector2i = _half.spot
	var lists := {"tuft": [], "bit": [], "fern": [], "bush": [], "reed": [], "stone": []}
	for x in range(_half.row, mini(_half.row + ROWS, CHUNK)):
		for y in CHUNK:
			plant(spot * CHUNK + Vector2i(x, y), lists.tuft, lists.bit)
			grow(spot * CHUNK + Vector2i(x, y), lists, lists.bit)
	var made: Dictionary = _half.made
	for kind: String in lists:
		if not (lists[kind] as Array).is_empty():
			var all: PackedFloat32Array = made.get(kind, PackedFloat32Array())
			all.append_array(packed(lists[kind]))
			made[kind] = all
	_half.row += ROWS
	if _half.row < CHUNK:
		return
	var rest := _has_rest(made) or _has_rest(_chunks.get(spot, {}))
	_chunks[spot] = made
	_half = {}
	_gather(spot, rest)


static func _has_rest(made: Dictionary) -> bool:
	return made.has("bit") or made.has("fern") or made.has("bush") or made.has("reed") or made.has("stone")


## Refaz o desenho do grupo do pedaço: as listas dos pedaços dele, já prontas para a placa, coladas uma na outra.
func _gather(spot: Vector2i, rest: bool) -> void:
	var group := Vector2i((Vector2(spot) / GROUP).floor())
	var spots: Array[Vector2i] = []
	for y in GROUP:
		for x in GROUP:
			spots.append(group * GROUP + Vector2i(x, y))
	_groups[group] = _draw(_groups.get(group), spots, ["tuft"])
	if _groups[group] == null:
		_groups.erase(group)
	if rest:
		_rest = _draw(_rest, _chunks.keys(), ["bit", "fern", "bush", "reed", "stone"])


func _draw(node: Node3D, spots: Array, kinds: Array) -> Node3D:
	var lists := {}
	for kind: String in kinds:
		var all := PackedFloat32Array()
		for spot: Vector2i in spots:
			if _chunks.has(spot):
				all.append_array(_chunks[spot].get(kind, PackedFloat32Array()))
		if not all.is_empty():
			lists[kind] = all
	if lists.is_empty():
		if node != null:
			node.queue_free()
		return null
	if node == null:
		node = Node3D.new()
		add_child(node)
	for kind: String in kinds:
		var drawn := node.get_node_or_null(kind) as MultiMeshInstance3D
		if drawn == null and lists.has(kind):
			drawn = _shown(call(kind), lists[kind])
			drawn.name = kind
			node.add_child(drawn)
		elif drawn != null:
			drawn.visible = lists.has(kind)
			if drawn.visible:
				_fill(drawn.multimesh, lists[kind])
	return node


## O que a célula tem: [Transform3D, cor de baixo, cor da ponta, balanço]. Sorteio fixo por célula (o mesmo capim a cada visita).
func plant(cell: Vector2i, grass: Array, bits: Array) -> void:
	var kind := int(terrain.store.terrain.get(cell, -1))
	if kind < 0 or terrain.store.rivers.has(cell) or (taken.is_valid() and taken.call(cell)):
		return
	var ground: Color = terrain.shown_color(cell).lerp(terrain.shown_color(cell + Vector2i.ONE), 0.5)
	var green := kind in [1, 3]
	if not green and Season.snow_cover(_climate) == 0.0: # na terra e na areia o capim é palha, não a cor do barro
		ground = ground.lerp(Color(0.42, 0.38, 0.17), 0.6)
	var patchy := Scenery.cell_hash(Vector2i(floori(cell.x / 3.0), floori(cell.y / 3.0)), 31)
	var full: float = float(TUFTS[Levels.of("cover")]) * float(GREEN.get(kind, 0.0)) * lerpf(0.5, 1.3, patchy)
	var bloom := Season.season_key(_climate) in ["spring", "summer"] and Season.snow_cover(_climate) == 0.0 and patchy > 0.62 and green
	for k in int(full + Scenery.cell_hash(cell, 40)):
		var roll := Scenery.cell_hash(cell, 50 + k)
		var tip := ground.lightened(0.02 + 0.07 * roll)
		if bloom and k == 0:
			tip = FLOWERS[int(patchy * 97.0) % FLOWERS.size()].srgb_to_linear()
		grass.append([_at(cell, 60 + k, Vector3.ONE * (0.7 + 0.7 * roll)), ground, tip, 1.0])
	var loose := float(STONY.get(kind, 0.0))
	for k in int(loose + Scenery.cell_hash(cell, 41)):
		var roll := Scenery.cell_hash(cell, 80 + k)
		var gray := Color(0.20, 0.19, 0.18).lerp(ground, 0.55)
		bits.append([_at(cell, 90 + k, Vector3(3.2, 0.5, 0.45) if roll > 0.8 else Vector3.ONE * (0.5 + roll)), gray, gray.lightened(0.05), 0.0])
	var fallen := 1.0 - Season.leaf_fraction(_climate) if Season.snow_cover(_climate) == 0.0 else 0.0
	if fallen > 0.05 and kind in [1, 3] and patchy > 0.35:
		for k in int(fallen * 5.0 + Scenery.cell_hash(cell, 42)):
			var leaf: Color = Season.AUTUMN_LEAVES[int(Scenery.cell_hash(cell, 100 + k) * 4.0) % 4].srgb_to_linear()
			bits.append([_at(cell, 110 + k, Vector3(0.9, 0.18, 0.9)), leaf, leaf, 0.0])


const STREAM: Array[Vector2i] = [Vector2i(1, 0), Vector2i(-1, 0), Vector2i(0, 1), Vector2i(0, -1)]
const DRY := [Color("6b4a2c"), Color("7d5a34"), Color("5a4028"), Color("86683c")] ## a folha seca do chão da mata


## Um campo macio (0..1) sobre as células: o que cresce em grupo cresce onde ele é alto, em manchas de umas `size` células.
static func drift(cell: Vector2i, salt: int, size: float) -> float:
	var at := Vector2(cell) / size
	var low := Vector2i(at.floor())
	var t := at - Vector2(low)
	t = t * t * (Vector2(3, 3) - 2.0 * t)
	return lerpf(lerpf(Scenery.cell_hash(low, salt), Scenery.cell_hash(low + Vector2i(1, 0), salt), t.x),
		lerpf(Scenery.cell_hash(low + Vector2i(0, 1), salt), Scenery.cell_hash(low + Vector2i.ONE, salt), t.x), t.y)


## O que cresce em grupo: na mata, samambaia, arbusto e folha seca; na beira do rio do motor, junco e pedra.
func grow(cell: Vector2i, more: Dictionary, bits: Array) -> void:
	var land: Dictionary = terrain.store.terrain
	var rivers: Dictionary = terrain.store.rivers
	var kind := int(land.get(cell, -1))
	if kind < 0 or (taken.is_valid() and taken.call(cell)):
		return
	var dense := float(Levels.of("cover"))
	var white := Season.snow_cover(_climate) > 0.0
	var wet := rivers.has(cell)
	var water = terrain.get("water")
	var springs: Dictionary = water.springs if water != null else {} # a fonte da praça não é beira de rio
	for way: Vector2i in STREAM if dense > 1.0 else []: # junco e pedra só no "Alto": na beira do rio passavam do limite de custo
		if land.has(cell + way) and rivers.has(cell + way) != wet and not springs.has(cell if wet else cell + way) and not (taken.is_valid() and taken.call(cell + way)):
			_bank(cell, way, wet, more, dense)
	if wet or kind not in [1, 3]:
		return
	var woods = terrain.get("scenery")
	var trees := 0
	if woods != null:
		for y in range(-1, 2):
			for x in range(-1, 2):
				trees += int(woods.has_tree(cell + Vector2i(x, y)))
	var shade := clampf(trees * 0.4 + (0.35 if kind == 3 else 0.0), 0.0, 1.0)
	if shade <= 0.0:
		return
	var ground: Color = terrain.shown_color(cell)
	var bare := 1.0 - Season.leaf_fraction(_climate)
	var green := Color.from_hsv(0.26 + 0.05 * Scenery.cell_hash(cell, 140), 0.58, 0.58).srgb_to_linear().lerp(DRY[1].srgb_to_linear(), bare * 0.7)
	var ferns := (drift(cell, 141, 3.5) - 0.42) * shade * 9.0 * dense
	for k in int(maxf(ferns, 0.0) + Scenery.cell_hash(cell, 142) * 0.6) if not white and not given.has("fern") else 0:
		var roll := Scenery.cell_hash(cell, 150 + k)
		more.fern.append([_at(cell, 160 + k, Vector3.ONE * (0.75 + 0.8 * roll)), green * 0.7, green.lightened(0.04 + 0.12 * roll), 0.5])
	if not given.has("bush") and drift(cell, 143, 5.0) > 0.52 and Scenery.cell_hash(cell, 144) < 0.45 * shade * dense and bare < 0.6:
		var roll := Scenery.cell_hash(cell, 145)
		var place := _at(cell, 146, Vector3(0.9, 0.7, 0.9) * (0.7 + 0.8 * roll))
		place.origin.y += 0.24 * place.basis.y.length()
		more.bush.append([place, green * 0.9, green.lightened(0.05 + 0.1 * roll), 0.15])
	var litter := (drift(cell, 147, 2.5) - 0.1) * shade * 16.0 * dense if not white else 0.0
	for k in int(maxf(litter, 0.0)):
		var leaf: Color = DRY[int(Scenery.cell_hash(cell, 170 + k) * 4.0) % 4].srgb_to_linear().lerp(ground, 0.2)
		bits.append([_at(cell, 180 + k, Vector3(0.8, 0.16, 0.8) * (0.7 + 0.8 * Scenery.cell_hash(cell, 190 + k))), leaf, leaf.lightened(0.04), 0.0])


## A margem: `way` aponta da célula para a do outro lado da beira. Pedras grandes e pequenas na linha da água, junco em touceiras.
func _bank(cell: Vector2i, way: Vector2i, wet: bool, more: Dictionary, dense: float) -> void:
	var salt := 300 + way.x * 40 + way.y * 80 + (500 if wet else 0)
	var along := Vector2(-way.y, way.x)
	var stony := drift(cell, 210, 3.0)
	for k in int((1.0 + stony * 4.0) * dense + Scenery.cell_hash(cell, salt)):
		var roll := Scenery.cell_hash(cell, salt + 1 + k)
		var size := 0.12 + 0.62 * roll * roll * roll
		var spot := Vector2(cell) + Vector2(0.5, 0.5) + Vector2(way) * lerpf(0.22, 0.5, Scenery.cell_hash(cell, salt + 9 + k)) + along * (Scenery.cell_hash(cell, salt + 17 + k) - 0.5)
		var gray := Color(0.23, 0.215, 0.19).lerp(Color(0.33, 0.30, 0.25), Scenery.cell_hash(cell, salt + 25 + k))
		var place := Vector3(spot.x, _height(spot) + size * 0.10, spot.y)
		more.stone.append([Transform3D(Basis(Vector3.UP, roll * 40.0).scaled_local(Vector3(1.25, 1.0, 0.95) * size), place), gray, gray.lightened(0.12), 0.0])
	if given.has("reed") or drift(cell, 211, 4.0) < 0.40:
		return
	var reeds := Color.from_hsv(0.21, 0.55, 0.42).srgb_to_linear().lerp(Color("a08a50").srgb_to_linear(), 1.0 - Season.leaf_fraction(_climate))
	for k in int(3.0 * dense + 2.0 * Scenery.cell_hash(cell, salt + 33)):
		var roll := Scenery.cell_hash(cell, salt + 34 + k)
		var spot := Vector2(cell) + Vector2(0.5, 0.5) + Vector2(way) * lerpf(0.15, 0.48, roll) + along * (Scenery.cell_hash(cell, salt + 42 + k) - 0.5)
		more.reed.append([Transform3D(Basis(Vector3.UP, roll * 30.0).scaled_local(Vector3.ONE * (0.8 + 0.7 * roll)), Vector3(spot.x, _height(spot), spot.y)), reeds * 0.6, reeds.lightened(0.1), 0.8])


func _height(spot: Vector2) -> float:
	var at := Vector3(spot.x, 0, spot.y)
	var high: float = terrain.height_at(at) if terrain.has_method("height_at") else 0.0
	return 0.0 if is_nan(high) else high


static func _at(cell: Vector2i, salt: int, size: Vector3) -> Transform3D:
	var x := cell.x + Scenery.cell_hash(cell, salt)
	var z := cell.y + Scenery.cell_hash(cell, salt + 200)
	var spot := Vector3(x, Grid.lift_at(x, z), z)
	return Transform3D(Grid.laid(Basis(Vector3.UP, Scenery.cell_hash(cell, salt + 400) * TAU).scaled_local(size), spot), spot)


func _multi(mesh: Mesh, items: Array) -> MultiMeshInstance3D:
	return _shown(mesh, packed(items))


## Os itens na ordem que a placa lê: três linhas da posição, a cor de baixo, a da ponta e o balanço.
static func packed(items: Array) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(items.size() * STRIDE)
	var k := 0
	for item: Array in items:
		var at: Transform3D = item[0]
		var low: Color = item[1]
		var tip: Color = item[2]
		for row in 3:
			out[k] = at.basis.x[row]
			out[k + 1] = at.basis.y[row]
			out[k + 2] = at.basis.z[row]
			out[k + 3] = at.origin[row]
			k += 4
		out[k] = low.r
		out[k + 1] = low.g
		out[k + 2] = low.b
		out[k + 3] = low.a
		out[k + 4] = tip.r
		out[k + 5] = tip.g
		out[k + 6] = tip.b
		out[k + 7] = item[3]
		k += 8
	return out


static func _fill(multi: MultiMesh, list: PackedFloat32Array) -> void:
	multi.instance_count = list.size() / STRIDE
	multi.buffer = list


func _shown(mesh: Mesh, list: PackedFloat32Array) -> MultiMeshInstance3D:
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_colors = true
	multi.use_custom_data = true
	multi.mesh = mesh
	_fill(multi, list)
	var out := MultiMeshInstance3D.new()
	out.multimesh = multi
	out.material_override = material
	out.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	return out
