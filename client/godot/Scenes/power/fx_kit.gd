extends RefCounted
## #692: o que todos os efeitos de poder compartilham: um material por programa, as malhas (feitas uma vez) e a textura de ruído. Nada
## disso nasce antes do primeiro efeito ou do aquecimento (`prewarm_steps`): mundo sem `Presentation` não paga nada.

const WallPanels := preload("res://Scenes/wall_panels.gd")
const SHADERS := {
	"aura": preload("res://shaders/power/aura.gdshader"), "beam": preload("res://shaders/power/beam.gdshader"),
	"glow": preload("res://shaders/power/glow.gdshader"), "shell": preload("res://shaders/power/shell.gdshader"),
	"puff": preload("res://shaders/power/puff.gdshader"), "spark": preload("res://shaders/power/spark.gdshader"),
	"ground": preload("res://shaders/power/ground.gdshader"), "pillar": preload("res://shaders/power/pillar.gdshader"),
	"trail": preload("res://shaders/power/trail.gdshader"), "tether": preload("res://shaders/power/tether.gdshader"),
	"sky": preload("res://shaders/power/sky.gdshader"), "portal": preload("res://shaders/power/portal.gdshader")}
const NOISE_PX := 256
const PRIORITY := {"ground": -1, "sky": -2, "puff": 0, "aura": 1, "portal": 1, "pillar": 1, "trail": 1, "tether": 1, "beam": 2, "shell": 2,
	"spark": 3, "glow": 3} ## ordem entre transparentes: chão atrás, brilho na frente

static var _materials: Dictionary = {}
static var _meshes: Dictionary = {}
static var _noise: ImageTexture


static func material(name: String, indoors: bool = false) -> ShaderMaterial:
	var key := name + "@" if indoors else name
	if not _materials.has(key):
		_materials[key] = own_material(name, indoors)
	return _materials[key]


## Material só deste dono (o rastro: a lista de pontos não cabe por instância).
static func own_material(name: String, indoors: bool = false) -> ShaderMaterial:
	var out := ShaderMaterial.new()
	out.shader = _indoor_shader(name) if indoors else SHADERS[name]
	out.render_priority = PRIORITY[name]
	out.set_shader_parameter("noise_tex", noise())
	return out


const ROOM_FADE := 0.10 ## u: some macio ao chegar na parede (no vão da porta não fica um corte reto)
const ROOM_AHEAD := WallPanels.THICKNESS ## u: dentro de casa o clarão avança no máximo uma parede; mais que isso, aparecia pelo lado de fora dela
const CARD_AT := {"glow": "world - view * ahead", "spark": "at"} ## o ponto da peça, se não é o próprio vértice (o brilho avança para a câmera)
static var _indoor: Dictionary = {}


## #722: o mesmo programa, preso à caixa `room_lo`..`room_hi` do cômodo. Sai do texto do da rua, que não muda nem paga nada por isto.
static func _indoor_shader(name: String) -> Shader:
	if _indoor.has(name):
		return _indoor[name]
	var place: String = CARD_AT.get(name, "world")
	var put := "VERTEX = (VIEW_MATRIX * vec4(%s, 1.0)).xyz;" % ("at" if name == "spark" else "world")
	var code: String = SHADERS[name].code.replace("\r\n", "\n").strip_edges()
	code = code.replace('#include "common.gdshaderinc"',
		'#include "res://shaders/power/common.gdshaderinc"\ninstance uniform vec3 room_lo;\ninstance uniform vec3 room_hi;\nvarying vec3 room_at;')
	code = code.replace("min(p0.z, dist", "min(min(p0.z, %.2f), dist" % ROOM_AHEAD)
	var advances := name == "glow" # o ponto desenhado não é o da peça: nenhum dos dois passa da parede
	if advances:
		code = code.replace("varying vec3 room_at;", "varying vec3 room_at;\nvarying vec3 room_shown;")
	code = code.replace(put, put + "\n\troom_at = %s;" % place + ("\n\troom_shown = world;" if advances else ""))
	code = code.replace("void fragment() {", "void fragment() {\n\tif (any(lessThan(room_at, room_lo)) || any(greaterThan(room_at, room_hi))) {\n\t\tdiscard;\n\t}")
	code = code.trim_suffix("}") + "\tvec3 room_edge = min(room_at - room_lo, room_hi - room_at);\n" \
		+ ("\troom_edge = min(room_edge, min(room_shown - room_lo, room_hi - room_shown));\n" if advances else "") \
		+ "\tfloat room_in = smoothstep(0.0, %.2f, min(room_edge.x, room_edge.z));\n\tALBEDO *= room_in;\n\tALPHA *= room_in;\n}\n" % ROOM_FADE
	var out := Shader.new()
	out.code = code
	_indoor[name] = out
	return out


## Ruído que se repete sem emenda: r fumaça, g cristas, b distância às bordas das células, a grão fino. Semente fixa: mesma imagem sempre.
static func noise() -> ImageTexture:
	if _noise != null:
		return _noise
	var layers: Array[PackedByteArray] = []
	for spec in [[FastNoiseLite.TYPE_SIMPLEX_SMOOTH, FastNoiseLite.FRACTAL_FBM, 0.016, 5], [FastNoiseLite.TYPE_SIMPLEX_SMOOTH, FastNoiseLite.FRACTAL_RIDGED, 0.018, 4],
			[FastNoiseLite.TYPE_CELLULAR, FastNoiseLite.FRACTAL_NONE, 0.045, 1], [FastNoiseLite.TYPE_SIMPLEX_SMOOTH, FastNoiseLite.FRACTAL_FBM, 0.055, 3]]:
		var source := FastNoiseLite.new()
		source.seed = 692
		source.noise_type = spec[0]
		source.fractal_type = spec[1]
		source.frequency = spec[2]
		source.fractal_octaves = spec[3]
		source.cellular_return_type = FastNoiseLite.RETURN_DISTANCE2_SUB
		var image := source.get_seamless_image(NOISE_PX, NOISE_PX)
		image.convert(Image.FORMAT_L8)
		layers.append(image.get_data())
	var data := PackedByteArray()
	data.resize(NOISE_PX * NOISE_PX * 4)
	for i in NOISE_PX * NOISE_PX:
		data[i * 4] = layers[0][i]
		data[i * 4 + 1] = layers[1][i]
		data[i * 4 + 2] = layers[2][i]
		data[i * 4 + 3] = layers[3][i]
	var out := Image.create_from_data(NOISE_PX, NOISE_PX, false, Image.FORMAT_RGBA8, data)
	out.generate_mipmaps()
	_noise = ImageTexture.create_from_image(out)
	return _noise


## Malhas: "quad" (um cartão), "ribbon" (40 pedaços), "ball" (casca), "cloudN" (N cartões num desenho só, com sorteios por cartão).
static func mesh(name: String) -> Mesh:
	if not _meshes.has(name):
		if name == "ball":
			var ball := SphereMesh.new()
			ball.radius = 1.0
			ball.height = 2.0
			ball.radial_segments = 96 # a silhueta da onda e do escudo não mostra quina
			ball.rings = 48
			_meshes[name] = ball
		elif name == "ribbon":
			_meshes[name] = _sheet(40, 2)
		elif name == "sheet":
			_meshes[name] = _sheet(24, 24)
		elif name.begins_with("cloud"):
			_meshes[name] = _cloud(int(name.trim_prefix("cloud")))
		else:
			_meshes[name] = _sheet(1, 1)
	return _meshes[name]


static func _build(uv: PackedVector2Array, uv2: PackedVector2Array, colors: PackedColorArray, indices: PackedInt32Array) -> ArrayMesh:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	var points := PackedVector3Array()
	for p in uv: # a posição de verdade é do programa; esta só dá a caixa e o teste sem placa
		points.append(Vector3(p.x - 0.5, 0.5 - p.y, 0.0))
	arrays[Mesh.ARRAY_VERTEX] = points
	arrays[Mesh.ARRAY_TEX_UV] = uv
	if not uv2.is_empty():
		arrays[Mesh.ARRAY_TEX_UV2] = uv2
		arrays[Mesh.ARRAY_COLOR] = colors
	arrays[Mesh.ARRAY_INDEX] = indices
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return out


static func _sheet(columns: int, rows: int) -> ArrayMesh:
	var uv := PackedVector2Array()
	var indices := PackedInt32Array()
	for y in rows + 1:
		for x in columns + 1:
			uv.append(Vector2(float(x) / columns, float(y) / rows))
	for y in rows:
		for x in columns:
			var a := y * (columns + 1) + x
			indices.append_array([a, a + 1, a + columns + 2, a, a + columns + 2, a + columns + 1])
	return _build(uv, PackedVector2Array(), PackedColorArray(), indices)


static func _cloud(count: int) -> ArrayMesh:
	var rng := RandomNumberGenerator.new()
	rng.seed = 692 + count
	var uv := PackedVector2Array()
	var uv2 := PackedVector2Array()
	var colors := PackedColorArray()
	var indices := PackedInt32Array()
	for i in count:
		var luck := Color(fmod((i + 0.5) / count + rng.randf() * 0.6 / count, 1.0), rng.randf(), rng.randf(), rng.randf()) # rumo repartido em volta
		for corner in [Vector2(0, 0), Vector2(1, 0), Vector2(1, 1), Vector2(0, 1)]:
			uv.append(corner)
			uv2.append(Vector2(rng.randf() if corner == Vector2.ZERO else uv2[uv2.size() - 1].x, 0.0))
			colors.append(luck)
		var a := i * 4
		indices.append_array([a, a + 1, a + 2, a, a + 2, a + 3])
	return _build(uv, uv2, colors, indices)


## Aquecimento: um programa por quadro diante da câmera (a primeira explosão não trava). Só chamado quando o mundo tem `Presentation`.
static func prewarm_steps(holder: Node3D) -> Array[Callable]:
	var out: Array[Callable] = []
	for step in SHADERS.keys().map(func(n: String) -> Array: return [n, false]) + SHADERS.keys().map(func(n: String) -> Array: return [n, true]):
		var name: String = step[0]
		out.append(func():
			var node := MeshInstance3D.new()
			node.mesh = mesh("cloud16" if name in ["puff", "spark"] else ("ball" if name == "shell" else "quad"))
			node.material_override = material(name, step[1])
			if step[1]:
				node.set_instance_shader_parameter("room_lo", Vector3.ONE * -1e6)
				node.set_instance_shader_parameter("room_hi", Vector3.ONE * 1e6)
			node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			node.custom_aabb = AABB(Vector3.ONE * -5.0, Vector3.ONE * 10.0)
			node.set_instance_shader_parameter("fx", Vector4(0.1, 0.5, 0.004, 0.01)) # quase invisível, mas desenhado
			node.set_instance_shader_parameter("p0", Vector4(0.2, 0.2, 0.0, 0.05))
			holder.add_child(node))
	return out
