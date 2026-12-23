extends RefCounted
## #450: o chão do mundo como superfície contínua, sem xadrez. Uma malha só (um draw call, como o MultiMesh de antes), um vértice por
## canto de célula compartilhado pelas quatro vizinhas: a cor do vértice é a média dos tipos de terreno que o motor manda nas células em
## volta, então o mesmo tipo não tem borda e a troca de tipo é um degradê de uma a duas células. A variação de grama/terra é ruído
## coerente de baixa frequência no shader (pela posição no mundo: a mesma célula sempre igual). A estação e o chão do tempo
## (`season_palette.gd`) são afins na cor (lerp e escurecer por canal): viram dois uniformes, `tint_scale`/`tint_offset`, e recolorir
## não toca na malha. Perto da água do motor a margem desce até o leito (`water_renderer.gd`). Sem textura externa.

const Grid := preload("res://Scenes/grid.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const Palette := preload("res://Scenes/render/palette.gd")

const BED_COLOR := Color("6d7f5a") ## leito e margem molhada (a estação não muda)

const SHADER := """
shader_type spatial;
const float SKIRT_END = SHADE_END;
uniform vec3 tint_scale = vec3(1.0);
uniform vec3 tint_offset = vec3(0.0);
uniform float variation = 0.15;
uniform float max_saturation = 0.55;
uniform vec4 map_rect = vec4(-100000.0, -100000.0, 200000.0, 200000.0); // x, z, largura, fundo do mapa (unidades)
uniform vec3 water = vec3(0.2, 0.4, 0.55); // o rio que sai do mapa (a cor vista da água, `water_renderer.edge_color`)
varying vec3 wpos;
varying float off; // unidades além da borda do mapa
float hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}
float vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}
vec3 muted(vec3 c) {
	float v = max(c.r, max(c.g, c.b));
	float s = v > 0.0 ? (v - min(c.r, min(c.g, c.b))) / v : 0.0;
	return s > max_saturation ? vec3(v) - (vec3(v) - c) * (max_saturation / s) : c;
}
void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	off = length(max(max(map_rect.xy - wpos.xz, wpos.xz - map_rect.xy - map_rect.zw), vec2(0.0)));
}
void fragment() {
	float land = COLOR.a;
	float n = vnoise(wpos.xz * 0.09) * 0.6 + vnoise(wpos.xz * 0.37 + 17.0) * 0.4;
	vec3 base = COLOR.rgb * (1.0 + (n - 0.5) * 2.0 * variation * land);
	base = mix(base, base * vec3(1.08, 1.03, 0.80), smoothstep(0.55, 0.8, n) * 0.6 * land);
	ALBEDO = mix(base, muted(base * tint_scale + tint_offset), land);
	if (off > 0.0) {
		ALBEDO = mix(ALBEDO, water, smoothstep(0.35, 0.75, 1.0 - land) * smoothstep(0.0, 1.5, off));
	}
	ROUGHNESS = 0.95;
}
float grazing(float u) {
	float m = 1.0 - u;
	return m * m * m * m * m;
}
void light() {
	// a luz difusa de sempre (Burley); além da borda a sombra do sol desvanece até sumir antes do fim da malha, onde o fundo não a recebe
	float to_light = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
	float half_way = clamp(dot(LIGHT, normalize(VIEW + LIGHT)), 0.0, 1.0);
	float edge = 2.0 * half_way * half_way * ROUGHNESS - 0.5;
	float body = (1.0 + edge * grazing(clamp(dot(NORMAL, VIEW), 0.0, 1.0))) * (1.0 + edge * grazing(to_light)) * to_light / PI;
	float shade = ATTENUATION;
	if (off > 0.0 && LIGHT_IS_DIRECTIONAL) {
		shade = mix(ATTENUATION, 1.0, smoothstep(0.0, SKIRT_END, off));
	}
	DIFFUSE_LIGHT += LIGHT_COLOR * body * shade;
}
"""


## A estação e o chão do tempo como transformação afim da cor (por canal, `Season.ground_affine`): o shader faz
## `muted(cor * escala + deslocamento)` sobre a base `Palette.earthy` do vértice, o mesmo que `Season.ground` (o teste confere).
static func season_tint(climate: Dictionary) -> Array:
	var black := Season.ground_affine(Color(0, 0, 0, 1), climate)
	var white := Season.ground_affine(Color(1, 1, 1, 1), climate)
	return [Vector3(white.r - black.r, white.g - black.g, white.b - black.b), Vector3(black.r, black.g, black.b)]


## A cor que o chão mostra num vértice (sem o ruído do shader): a base misturada com a estação pela fração de terra (`a`).
static func shown(base: Color, tint: Array) -> Color:
	var scale: Vector3 = tint[0]
	var offset: Vector3 = tint[1]
	var tinted := Palette.muted(Color(base.r * scale.x + offset.x, base.g * scale.y + offset.y, base.b * scale.z + offset.z))
	return Color(base.r, base.g, base.b).lerp(tinted, base.a)


## Os vértices do chão: {lo, nx, ny, colors (PackedColorArray), heights (PackedFloat32Array), indices}. `colors` (cor do tipo de
## terreno do motor, por id). Um quadrado por célula que o motor manda; vértices compartilhados nos cantos.
static func build(terrain: Dictionary, rivers: Dictionary, colors: Array) -> Dictionary:
	if terrain.is_empty():
		return {}
	var lo := Vector2i(1 << 30, 1 << 30)
	var hi := Vector2i(-(1 << 30), -(1 << 30))
	for cell: Vector2i in terrain:
		lo = Vector2i(mini(lo.x, cell.x), mini(lo.y, cell.y))
		hi = Vector2i(maxi(hi.x, cell.x), maxi(hi.y, cell.y))
	var nx := hi.x - lo.x + 2
	var ny := hi.y - lo.y + 2
	var count := nx * ny
	var red := PackedFloat32Array() # somas por canto (rgb e a fração de terra) e quantas células tocam o canto
	red.resize(count)
	var green := PackedFloat32Array()
	green.resize(count)
	var blue := PackedFloat32Array()
	blue.resize(count)
	var land := PackedFloat32Array()
	land.resize(count)
	var counts := PackedInt32Array()
	counts.resize(count)
	var indices := PackedInt32Array()
	indices.resize(terrain.size() * 6)
	var n := 0
	for cell: Vector2i in terrain:
		var wet: bool = rivers.has(cell)
		var color: Color = Palette.earthy(BED_COLOR if wet else colors[(int(terrain[cell]) - 1) % colors.size()]) # #452: chão da paleta
		var i := (cell.y - lo.y) * nx + (cell.x - lo.x)
		var dry := 0.0 if wet else 1.0
		for corner in 4:
			var at := i + (corner & 1) + (nx if corner >= 2 else 0)
			red[at] += color.r
			green[at] += color.g
			blue[at] += color.b
			land[at] += dry
			counts[at] += 1
		# horário visto de cima: a face aponta para cima
		indices[n] = i
		indices[n + 1] = i + 1
		indices[n + 2] = i + nx + 1
		indices[n + 3] = i
		indices[n + 4] = i + nx + 1
		indices[n + 5] = i + nx
		n += 6
	var out := PackedColorArray()
	out.resize(count)
	for i in count:
		if counts[i] > 0:
			var k := 1.0 / counts[i]
			out[i] = Color(red[i] * k, green[i] * k, blue[i] * k, land[i] * k)
	var heights := PackedFloat32Array()
	heights.resize(nx * ny)
	_banks(out, heights, rivers, lo, nx, ny)
	return {"lo": lo, "nx": nx, "ny": ny, "colors": out, "heights": heights, "indices": indices}


## A margem: o canto perto da água do motor desce até o leito e escurece de molhado (só os cantos ao alcance da água; o resto fica 0).
static func _banks(colors: PackedColorArray, heights: PackedFloat32Array, rivers: Dictionary, lo: Vector2i, nx: int, ny: int) -> void:
	var field := PackedFloat32Array() # o mesmo campo de `Water.field_at`, espalhado de cada célula com água para os cantos ao alcance
	field.resize(nx * ny)
	var inv := 1.0 / (Water.RADIUS * Water.RADIUS)
	var reach := ceili(Water.RADIUS)
	var touched := PackedInt32Array()
	var bed := Palette.earthy(BED_COLOR)
	for cell: Vector2i in rivers:
		var center := Vector2(cell.x + 0.5, cell.y + 0.5)
		for y in range(maxi(cell.y - reach + 1, lo.y), mini(cell.y + reach + 1, lo.y + ny - 1) + 1):
			for x in range(maxi(cell.x - reach + 1, lo.x), mini(cell.x + reach + 1, lo.x + nx - 1) + 1):
				var d2 := Vector2(x, y).distance_squared_to(center) * inv
				if d2 < 1.0:
					var i := (y - lo.y) * nx + (x - lo.x)
					if field[i] == 0.0:
						touched.append(i)
					field[i] += (1.0 - d2) * (1.0 - d2)
	for i in touched:
		var f := field[i]
		heights[i] = -Water.BED * smoothstep(0.2, 0.95, f)
		var wet := smoothstep(0.2, 0.9, f) * 0.35
		var c := colors[i]
		colors[i] = Color(lerpf(c.r, bed.r, wet), lerpf(c.g, bed.g, wet), lerpf(c.b, bed.b, wet), c.a * (1.0 - wet))


## A malha do chão a partir de `build` (normais pela inclinação da margem).
static func mesh_of(data: Dictionary) -> ArrayMesh:
	var nx: int = data.nx
	var ny: int = data.ny
	var lo: Vector2i = data.lo
	var heights: PackedFloat32Array = data.heights
	var vertices := PackedVector3Array()
	vertices.resize(nx * ny)
	var normals := PackedVector3Array()
	normals.resize(nx * ny)
	for y in ny:
		for x in nx:
			var i := y * nx + x
			vertices[i] = Vector3((lo.x + x) * Grid.CELL, heights[i], (lo.y + y) * Grid.CELL)
			var left := heights[i - 1] if x > 0 else heights[i]
			var right := heights[i + 1] if x < nx - 1 else heights[i]
			var up := heights[i - nx] if y > 0 else heights[i]
			var down := heights[i + nx] if y < ny - 1 else heights[i]
			normals[i] = Vector3(left - right, 2.0 * Grid.CELL, up - down).normalized()
	var tints: PackedColorArray = data.colors.duplicate()
	var indices: PackedInt32Array = data.indices.duplicate()
	_skirt(data, vertices, normals, tints, indices)
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = vertices
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_COLOR] = tints
	arrays[Mesh.ARRAY_INDEX] = indices
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


## #540: o chão passa `SKIRT` unidades da borda do mapa, na mesma malha (nenhum desenho a mais): a sombra das árvores e casas da borda
## cai nele em vez de ser cortada em linha reta. A cor vai da borda para a média dela, na mesma conta do horizonte
## (`sky_backdrop.gd`, que continua daqui em diante). Só desenho: não há célula do motor ali, e o clique não pega.
const SKIRT := 10.0
const SHADE_END := 9.0 ## a sombra do sol desvanece da borda do mapa até aqui: nunca chega ao fim da malha, onde acabava numa linha reta
const SKIRT_RINGS: Array[float] = [2.5, 5.0, 7.5, 10.0]
const BLEND := 16.0 ## unidades além da borda em que a cor já é a média


## Os cantos da borda do mapa (uma vez cada), sem passar pelos de dentro: 29 mil na metrópole, 680 na borda.
static func edge_indices(nx: int, ny: int) -> PackedInt32Array:
	var out := PackedInt32Array()
	for y in ny:
		for x in range(0, nx, 1 if y == 0 or y == ny - 1 else maxi(nx - 1, 1)):
			out.append(y * nx + x)
	return out


## A cor média da borda seca do mapa.
static func edge_average(colors: PackedColorArray, nx: int, ny: int) -> Color:
	var sum := Vector3.ZERO
	var dry := 0
	for i in edge_indices(nx, ny):
		if colors[i].a > 0.99:
			sum += Vector3(colors[i].r, colors[i].g, colors[i].b)
			dry += 1
	return Color(sum.x / dry, sum.y / dry, sum.z / dry) if dry > 0 else Palette.earthy(Palette.GRASS)


static func _skirt(data: Dictionary, vertices: PackedVector3Array, normals: PackedVector3Array, tints: PackedColorArray, indices: PackedInt32Array) -> void:
	var nx: int = data.nx
	var ny: int = data.ny
	if nx < 2 or ny < 2:
		return
	var lo: Vector2i = data.lo
	var average := edge_average(data.colors, nx, ny)
	var heights: PackedFloat32Array = data.heights
	var rings := SKIRT_RINGS.size()
	var wide := nx + rings * 2
	var tall := ny + rings * 2
	var index := PackedInt32Array()
	index.resize(wide * tall)
	for gy in tall:
		for gx in wide:
			var x := clampi(gx - rings, 0, nx - 1)
			var y := clampi(gy - rings, 0, ny - 1)
			var out := Vector2(_beyond(gx - rings, nx), _beyond(gy - rings, ny))
			var edge := y * nx + x
			if out == Vector2.ZERO:
				index[gy * wide + gx] = edge
				continue
			index[gy * wide + gx] = vertices.size()
			var far := smoothstep(0.0, BLEND, out.length())
			vertices.append(Vector3((lo.x + x) * Grid.CELL + out.x, heights[edge], (lo.y + y) * Grid.CELL + out.y)) # o leito do rio que sai segue cavado
			normals.append(Vector3.UP)
			var tint := Color(data.colors[edge]).lerp(Color(average, 1.0), far)
			if data.colors[edge].a < 0.5:
				tint.a = data.colors[edge].a # onde o rio sai do mapa a faixa segue molhada (o shader a pinta de água)
			tints.append(tint)
	for gy in tall - 1:
		for gx in wide - 1:
			if gx >= rings and gx < rings + nx - 1 and gy >= rings and gy < rings + ny - 1:
				continue # o miolo já é o chão do mapa
			var a := index[gy * wide + gx]
			var b := index[gy * wide + gx + 1]
			var c := index[(gy + 1) * wide + gx]
			var d := index[(gy + 1) * wide + gx + 1]
			indices.append_array(PackedInt32Array([a, b, c, b, d, c]))


## Quantas unidades além da borda fica a coluna (ou linha) `at` da grade estendida (negativo = antes do começo).
static func _beyond(at: int, count: int) -> float:
	if at < 0:
		return -SKIRT_RINGS[-at - 1]
	return SKIRT_RINGS[at - count] if at >= count else 0.0


static var _shader: Shader ## compilado uma vez por execução


## `data`: o que `build` devolveu (a borda do mapa, de onde a faixa de fora conta a distância).
static func material(data: Dictionary = {}) -> ShaderMaterial:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("SHADE_END", "%.1f" % SHADE_END)
	var made := ShaderMaterial.new()
	made.shader = _shader
	if not data.is_empty():
		made.set_shader_parameter("map_rect", Vector4(data.lo.x, data.lo.y, data.nx - 1, data.ny - 1) * Grid.CELL)
		made.set_shader_parameter("water", Water.edge_color(0.0))
	return made
