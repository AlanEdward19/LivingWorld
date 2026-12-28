extends Node3D
## #1320: o que cresce e cai no chão perto da vista: capim, flor, folha caída, pedrinha e graveto, por instância. Sai do terreno do motor
## (nada em rua, lote, prédio ou água), da estação e da neve; a cor é a do próprio chão. Anda em pedaços de `CHUNK` células, um por
## quadro, e some aos poucos com a distância e com o zoom: longe não há nó.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Season := preload("res://Scenes/render/season_palette.gd")

const CHUNK := 6
const REACH := 15.0 ## da vista: daqui para fora não há nada (some entre 60% e 100%)
const TUFTS := [0, 6, 14] ## por célula de capim cheio, por nível
const ZOOM_FAR := Vector2(12.0, 20.0) ## a altura da vista em que o capim começa a sumir e some
const GREEN := {1: 1.0, 3: 0.75, 6: 0.25, 2: 0.12} ## (ids do motor, na ordem de `TERRAIN_COLORS`, do 1) o quanto do capim cheio cada terreno do motor tem
const STONY := {4: 1.3, 3: 0.6, 6: 0.7, 2: 0.5, 1: 0.15} ## e de pedrinha e graveto
const FLOWERS := [Color("e8e0f0"), Color("e8c84a"), Color("c86a8a"), Color("7a7ad0")]

const SHADER := """
shader_type spatial;
render_mode cull_disabled, specular_disabled;
uniform vec3 center;
uniform float reach = 15.0;
uniform float amount = 1.0; // o zoom
uniform vec2 wind = vec2(0.0);
global uniform float lw_wet;
global uniform float lw_snow;
varying vec3 tip;
varying float high;
void vertex() {
	vec3 root = MODEL_MATRIX[3].xyz;
	float far = length(root.xz - center.xz) / reach;
	high = UV.y;
	float size = amount * (1.0 - smoothstep(0.6, 1.0, far)) * mix(1.0, 0.35, lw_snow * step(0.5, INSTANCE_CUSTOM.a));
	VERTEX *= size;
	vec3 at = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust = sin(TIME * 1.7 + root.x * 0.9 + root.z * 0.6) * 0.5 + 0.5 * sin(TIME * 2.9 + root.z * 1.3);
	at.xz += (wind * (0.7 + 0.5 * gust) + vec2(gust) * 0.008) * high * high * INSTANCE_CUSTOM.a;
	VERTEX = (inverse(MODEL_MATRIX) * vec4(at, 1.0)).xyz;
	tip = INSTANCE_CUSTOM.rgb;
}
void fragment() {
	NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz); // acende como o chão, dos dois lados: sem recorte escuro
	vec3 col = mix(COLOR.rgb * 0.86, tip, high);
	// molhado, o chão espelha o céu e clareia; sem brilho próprio o capim viraria risco escuro nele
	ALBEDO = mix(col * (1.0 + 0.35 * lw_wet), vec3(0.80, 0.85, 0.90), lw_snow * high * 0.8);
	BACKLIGHT = ALBEDO * 0.35 * high;
	ROUGHNESS = 0.9;
}
"""

static var _shader: Shader
static var _tuft: ArrayMesh
static var _bit: ArrayMesh

var material := ShaderMaterial.new()
var terrain ## `terrain_renderer.gd`: a cor do chão e as células
var taken := Callable() ## (célula) -> bool: rua, lote ou prédio
var _chunks := {} ## Vector2i -> Node3D
var _key := ""
var _climate := {}
var _amount := 0.0
var _center := Vector3.INF
var _wind := Vector2.INF
var _planted_at := Vector3.INF
var _settled := false ## nada a plantar nem a tirar até a vista andar ou o plantio mudar


func _init() -> void:
	name = "GroundCover"
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	material.shader = _shader
	material.set_shader_parameter("reach", REACH)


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


## `zoom`: a altura da vista (unidades); `wind`: o empurrão do vento do motor.
func step(at: Vector3, zoom: float, wind: Vector2) -> void:
	var amount: float = 1.0 - smoothstep(ZOOM_FAR.x, ZOOM_FAR.y, zoom)
	if not Levels.on("cover") or amount <= 0.0 or terrain == null or terrain.ground_mesh == null:
		if not _chunks.is_empty():
			clear()
		return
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


## O que muda o plantio: estação, ruas e lotes, terreno e nível. Quem chama confere de tempos em tempos; `step` só planta.
func season(climate: Dictionary, revision: int) -> void:
	if terrain == null or terrain.ground_mesh == null:
		return
	var key := "%d|%d|%d|%s" % [Levels.of("cover"), revision, terrain.ground_mesh.get_instance_id(), terrain.season_signature(climate)]
	if key != _key:
		_key = key
		_climate = climate
		_settled = false
		for old: Node3D in _chunks.values():
			old.set_meta("old", true)


func clear() -> void:
	for node: Node3D in _chunks.values():
		node.queue_free()
	_chunks.clear()
	_key = ""
	_settled = false


## Um pedaço por quadro: o que falta mais perto da vista, depois o vencido; o que ficou longe sai.
func _one_chunk(at: Vector3) -> bool: ## falso: não havia mais o que fazer
	var best := Vector2i.MAX
	var least := INF
	var lo := Vector2i(floori((at.x - REACH) / CHUNK), floori((at.z - REACH) / CHUNK))
	var hi := Vector2i(floori((at.x + REACH) / CHUNK), floori((at.z + REACH) / CHUNK))
	for x in range(lo.x, hi.x + 1):
		for y in range(lo.y, hi.y + 1):
			var spot := Vector2i(x, y)
			var far := Vector2(x + 0.5, y + 0.5).distance_to(Vector2(at.x, at.z) / CHUNK)
			if _chunks.has(spot) and not _chunks[spot].has_meta("old"):
				continue
			if far + (100.0 if _chunks.has(spot) else 0.0) < least:
				least = far + (100.0 if _chunks.has(spot) else 0.0)
				best = spot
	if best != Vector2i.MAX:
		if _chunks.has(best):
			_chunks[best].queue_free()
		_chunks[best] = _make(best)
		add_child(_chunks[best])
		return true
	for spot: Vector2i in _chunks:
		if spot.x < lo.x - 1 or spot.y < lo.y - 1 or spot.x > hi.x + 1 or spot.y > hi.y + 1:
			_chunks[spot].queue_free()
			_chunks.erase(spot)
			return true
	return false


func _make(spot: Vector2i) -> Node3D:
	var out := Node3D.new()
	var grass: Array = []
	var bits: Array = []
	for x in CHUNK:
		for y in CHUNK:
			plant(spot * CHUNK + Vector2i(x, y), grass, bits)
	for pair: Array in [[tuft(), grass], [bit(), bits]]:
		if not (pair[1] as Array).is_empty():
			out.add_child(_multi(pair[0], pair[1]))
	return out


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


static func _at(cell: Vector2i, salt: int, size: Vector3) -> Transform3D:
	var x := cell.x + Scenery.cell_hash(cell, salt)
	var z := cell.y + Scenery.cell_hash(cell, salt + 200)
	var spot := Vector3(x, Grid.lift_at(x, z), z)
	return Transform3D(Grid.laid(Basis(Vector3.UP, Scenery.cell_hash(cell, salt + 400) * TAU).scaled_local(size), spot), spot)


func _multi(mesh: Mesh, items: Array) -> MultiMeshInstance3D:
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_colors = true
	multi.use_custom_data = true
	multi.mesh = mesh
	multi.instance_count = items.size()
	for i in items.size():
		multi.set_instance_transform(i, items[i][0])
		multi.set_instance_color(i, items[i][1])
		multi.set_instance_custom_data(i, Color(items[i][2], items[i][3]))
	var out := MultiMeshInstance3D.new()
	out.multimesh = multi
	out.material_override = material
	out.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	return out
