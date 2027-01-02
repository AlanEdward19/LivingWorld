extends RefCounted
## #450: o chão do mundo como superfície contínua, sem xadrez. Uma malha só (um draw call, como o MultiMesh de antes), um vértice por
## canto de célula compartilhado pelas quatro vizinhas: a cor do vértice é a média dos tipos de terreno que o motor manda nas células em
## volta, então o mesmo tipo não tem borda e a troca de tipo é um degradê de uma a duas células. A variação de grama/terra é ruído
## coerente de baixa frequência no shader (pela posição no mundo: a mesma célula sempre igual). A estação e o chão do tempo
## (`season_palette.gd`) são afins na cor (lerp e escurecer por canal): viram dois uniformes, `tint_scale`/`tint_offset`, e recolorir
## não toca na malha. Sem textura externa.
## #611: a margem desce DENTRO da célula com água, da borda (0) ao leito; a terra seca em volta fica no plano em que a rua, o lote, as
## árvores e as pessoas estão (antes ela descia até 33 cm na célula seca: degrau na beira da rua e tudo flutuando). Só a quina de terra que
## o rio corta em diagonal (`QUOIN`) baixa um pouco, para a água seguir sem escada, e volta ao plano se há rua, lote ou prédio nela
## (`shore_heights`).

const Shared := preload("res://Scenes/render/shared_make.gd")
const Grid := preload("res://Scenes/grid.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const Palette := preload("res://Scenes/render/palette.gd")
const Detail := preload("res://Scenes/render/material_detail.gd")
const SkyNoise := preload("res://Scenes/render/sky_noise.gd")

const District := preload("res://Scenes/render/urban_district.gd")
const BED_COLOR := Color("6d7f5a") ## leito e margem molhada (a estação não muda)
const NARROW_BED := 0.11 ## #611: o fundo no centro da célula com terra dos dois lados (o rio de uma célula): meio leito, a mesma inclinação da margem
const QUOIN := 0.09 ## #611: quanto baixa a quina de terra entre duas células de água (o chanfro da água, `Water.CHAMFER`, fica à vista)

const SHADER := """
shader_type spatial;
const float SKIRT_END = SHADE_END;
DETAIL_CHUNK
uniform sampler2D wide_noise : filter_linear_mipmap, repeat_enable; // a variação larga (a mesma do horizonte, `sky_backdrop.gd`)
uniform vec3 tint_scale = vec3(1.0);
uniform vec3 tint_offset = vec3(0.0);
uniform float variation = 0.15;
uniform float max_saturation = 0.55;
uniform vec4 map_rect = vec4(-100000.0, -100000.0, 200000.0, 200000.0); // x, z, largura, fundo do mapa (unidades)
uniform vec3 water = vec3(0.2, 0.4, 0.55); // o rio que sai do mapa (a cor vista da água, `water_renderer.edge_color`)
#ifdef CUT
uniform float cut_level = 0.0; // o espelho d'água não vê o que está abaixo dele
#endif
varying vec3 wpos;
varying vec3 up;
varying vec3 clouded;
varying float off; // unidades além da borda do mapa (negativo: dentro dele)
vec3 muted(vec3 c) {
	float v = max(c.r, max(c.g, c.b));
	float s = v > 0.0 ? (v - min(c.r, min(c.g, c.b))) / v : 0.0;
	return s > max_saturation ? vec3(v) - (vec3(v) - c) * (max_saturation / s) : c;
}
void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	up = NORMAL;
	vec2 past = max(map_rect.xy - wpos.xz, wpos.xz - map_rect.xy - map_rect.zw);
	clouded = cloud_at(wpos);
	off = max(past.x, past.y) > 0.0 ? length(max(past, vec2(0.0))) : max(past.x, past.y);
}
void fragment() {
#ifdef CUT
	if (wpos.y < cut_level) discard;
#endif
	float land = COLOR.a;
	float n = WIDE_NOISE(wpos.xz);
	vec3 base = COLOR.rgb * (1.0 + (n - 0.5) * 2.0 * variation * land);
	base = mix(base, base * vec3(1.08, 1.03, 0.80), smoothstep(0.55, 0.8, n) * 0.6 * land);
	ALBEDO = mix(base, muted(base * tint_scale + tint_offset), land);
	if (off > -0.5) { // desde a última meia célula: ali o leito do rio de uma célula já subiu ao plano (#611) e cobriria a água
		ALBEDO = mix(ALBEDO, water, smoothstep(0.35, 0.75, 1.0 - land) * smoothstep(-0.5, 0.5, off));
	}
	// o barranco em pé não segura capim: a terra aparece, em manchas, e escurece rente à água
	float broken = (1.0 - smoothstep(0.62, 0.86, normalize(up).y + (n - 0.5) * 0.35)) * (1.0 - smoothstep(0.3, 0.7, lw_snow));
	float tinted = max(ALBEDO.r, max(ALBEDO.g, ALBEDO.b));
	ALBEDO = mix(ALBEDO, tinted * vec3(0.72, 0.56, 0.38), broken * 0.75 * smoothstep(0.06, 0.2, (tinted - min(ALBEDO.r, min(ALBEDO.g, ALBEDO.b))) / max(tinted, 0.01)));
	ALBEDO *= mix(0.82, 1.0, smoothstep(0.0, 1.0, land)); // de leve: `land` salta de canto em canto na margem em diagonal, e escurecer forte desenhava listras
	ALBEDO *= mix(clouded, vec3(1.0), smoothstep(0.0, SKIRT_END, off)); // fora do mapa a mancha some, com o horizonte que não a recebe
	ROUGHNESS = 0.95;
	SPECULAR = 0.35;
	vec3 far_x = dFdx(wpos);
	vec3 far_y = dFdy(wpos);
	if (detail_on > 0.5 && (lw_wet > 0.0 || detail_seen(far_x, far_y, SCALES[int(SNOW_LAYER)]) > 0.0)) { // além do alcance da camada mais larga nada se vê: nem a conta se faz
		// o tipo de chão sai da própria cor do motor: verde é capim, cinza (ou encosta em pé) é rocha, claro é areia (só no plano: ondinha de areia não para em barranco), o resto é terra
		float v = max(COLOR.r, max(COLOR.g, COLOR.b));
		float s = (v - min(COLOR.r, min(COLOR.g, COLOR.b))) / max(v, 0.01);
		vec3 face = normalize(up);
		float rock = max(1.0 - smoothstep(0.1, 0.2, s), 1.0 - smoothstep(0.62, 0.8, face.y));
		float grass = smoothstep(-0.02, 0.07, (COLOR.g - COLOR.r) / max(v, 0.01)) * (1.0 - rock);
		float covered = smoothstep(0.35, 0.8, lw_snow);
		float bare = rock > 0.5 ? ROCK_LAYER : v > 0.62 && face.y > 0.88 ? SAND_LAYER : SOIL_LAYER;
		vec3 side = vec3(1.0, 0.0, 0.0);
		vec3 rise = vec3(0.0, 0.0, -1.0);
		vec2 at = wpos.xz;
		vec3 plane = abs(normalize(cross(far_x, far_y))); // a face de verdade: pela normal lisa, o lado errado esticaria o desenho em listra
		bool steep = plane.y < 0.6;
		bool east = plane.x > plane.z;
		if (steep) { // paredão: olha-se de lado, por um eixo fixo (eixos tirados da normal lisa torceriam o desenho longe da origem)
			side = east ? vec3(0.0, 0.0, 1.0) : vec3(1.0, 0.0, 0.0);
			rise = vec3(0.0, 1.0, 0.0);
			at = vec2(east ? wpos.z : wpos.x, -wpos.y);
		}
		float first = covered > 0.5 ? SNOW_LAYER : grass > 0.5 ? GRASS_LAYER : bare;
		float scale = SCALES[int(first)];
		float seen = detail_seen(far_x, far_y, scale);
		vec4 d = vec4(0.5, 0.5, 0.5, 0.95);
		vec2 dx = steep ? vec2(east ? far_x.z : far_x.x, -far_x.y) : far_x.xz;
		vec2 dy = steep ? vec2(east ? far_y.z : far_y.x, -far_y.y) : far_y.xz;
		if (seen > 0.0) {
			d = textureGrad(detail, vec3(at * scale, first), dx * scale, dy * scale);
		}
		float blend = covered > 0.5 ? 0.0 : grass > 0.5 ? 1.0 - grass : grass;
		if (rock > 0.5 && covered < 0.5) { // de perto a pedra ganha um grão mais miúdo; sem ele a dobra larga parece borrada
			float close = detail_seen(far_x, far_y, scale * GRAIN);
			if (close > 0.0) {
				vec4 g = textureGrad(detail, vec3(at.yx * scale * GRAIN, first), dx.yx * scale * GRAIN, dy.yx * scale * GRAIN);
				d.rgb += (g.rgb - 0.5) * vec3(0.8, 0.8, 0.7) * close;
			}
		}
		if (blend > 0.02 && seen > 0.0) { // só na faixa em que um chão vira o outro se lê a segunda camada
			float other = grass > 0.5 ? bare : GRASS_LAYER;
			d = mix(d, textureGrad(detail, vec3(at * SCALES[int(other)], other), dx * SCALES[int(other)], dy * SCALES[int(other)]), blend);
		}
		d = calm(d, seen, 0.95);
		float keep = 0.35 + 0.65 * land; // o leito molhado é mais liso
		vec2 slope = (d.rg * 2.0 - 1.0) * keep;
		NORMAL = normalize((VIEW_MATRIX * vec4(normalize(face + side * slope.x - rise * slope.y), 0.0)).xyz);
		ALBEDO *= mix(1.0, d.b * 2.0, keep);
		float low = smoothstep(0.52, 0.40, d.b) * smoothstep(0.5, 0.75, n); // a água para nas partes baixas do chão largo
		ROUGHNESS = mix(d.a, mix(0.6, 0.12, low), lw_wet);
	}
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
	if (LIGHT_IS_DIRECTIONAL) {
		// o barranco em dobras faria sombra em si mesmo com o sol rasante, em lajes retas: ali vale a luz da superfície lisa
		float leaning = 1.0 - smoothstep(0.70, 0.93, normalize(up).y);
		shade = mix(ATTENUATION, 1.0, max(smoothstep(0.0, SKIRT_END, off), leaning * 0.85));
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


## Os vértices do chão: {lo, nx, ny, colors (PackedColorArray), heights (PackedFloat32Array), indices, centers, quoins, flipped}. `colors` (cor do
## tipo de terreno do motor, por id). Um quadrado por célula que o motor manda; vértices compartilhados nos cantos. #611: a célula com água
## tem mais um vértice no centro (`centers`: célula -> índice, depois dos cantos) e quatro triângulos: a margem desce dos cantos ao fundo.
## `quoins`: os cantos (índices) que baixam `QUOIN` e tocam terra seca.
## #308: `rocks` (célula → cor) pinta a rocha à mostra; ela conta como terra (a neve e a estação a cobrem).
static func build(terrain: Dictionary, rivers: Dictionary, colors: Array, rocks: Dictionary = {}) -> Dictionary:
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
	var centers := {}
	for cell: Vector2i in terrain:
		if rivers.has(cell):
			centers[cell] = count + centers.size()
	var data := {"lo": lo, "nx": nx, "ny": ny, "centers": centers, "quoins": PackedInt32Array(), "flipped": {}}
	_banks(data, terrain, count + centers.size())
	var indices := PackedInt32Array()
	indices.resize((terrain.size() + centers.size()) * 6)
	var n := 0
	var tones := {} # a cor do chão é a mesma em milhares de células: a conta da paleta é feita uma vez por cor
	for cell: Vector2i in terrain:
		var wet: bool = rivers.has(cell)
		var raw: Color = BED_COLOR if wet else rocks.get(cell, colors[(int(terrain[cell]) - 1) % colors.size()])
		if not tones.has(raw):
			tones[raw] = Palette.earthy(raw) # #452: chão da paleta
		var color: Color = tones[raw] if wet or District.all.is_empty() else District.soot(tones[raw], cell) # #1504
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
		if wet:
			var center: int = centers[cell]
			var ring := [i, i + 1, i + nx + 1, i + nx]
			for k in 4:
				indices[n] = ring[k]
				indices[n + 1] = ring[(k + 1) % 4]
				indices[n + 2] = center
				n += 3
			continue
		if data.flipped.has(cell):
			indices[n] = i
			indices[n + 1] = i + 1
			indices[n + 2] = i + nx
			indices[n + 3] = i + 1
			indices[n + 4] = i + nx + 1
			indices[n + 5] = i + nx
			n += 6
			continue
		indices[n] = i
		indices[n + 1] = i + 1
		indices[n + 2] = i + nx + 1
		indices[n + 3] = i
		indices[n + 4] = i + nx + 1
		indices[n + 5] = i + nx
		n += 6
	var out := PackedColorArray()
	out.resize(count + centers.size())
	for i in count:
		if counts[i] > 0:
			var k := 1.0 / counts[i]
			out[i] = Color(red[i] * k, green[i] * k, blue[i] * k, land[i] * k)
	_dampen(out, rivers, lo, nx, ny)
	var bed := Palette.earthy(BED_COLOR)
	for cell: Vector2i in centers:
		out[centers[cell]] = Color(bed.r, bed.g, bed.b, 0.0)
	data.colors = out
	data.indices = indices
	return data


## #611: as alturas: o canto só com água em volta é o leito; o canto entre duas células de água em diagonal (ou com três) baixa `QUOIN`; todo
## outro canto que toca terra fica em 0. O centro da célula com água é a média dos cantos, no mínimo `NARROW_BED`.
## A quina de terra baixa só o triângulo dela (`flipped`: a diagonal do quadrado é a outra): o meio da célula fica no plano.
static func _banks(data: Dictionary, terrain: Dictionary, count: int) -> void:
	var lo: Vector2i = data.lo
	var nx: int = data.nx
	var centers: Dictionary = data.centers
	var heights := PackedFloat32Array()
	heights.resize(count)
	var quoins := PackedInt32Array()
	for cell: Vector2i in centers:
		for corner in 4:
			var at := cell + Vector2i(corner & 1, corner >> 1)
			var i := (at.y - lo.y) * nx + (at.x - lo.x)
			if heights[i] != 0.0:
				continue
			var wet := 0
			var dry := 0
			for side in AROUND:
				if centers.has(at + side):
					wet += 1
				elif terrain.has(at + side):
					dry += 1
			if dry == 0:
				heights[i] = -Water.BED
			elif wet == 3 or (wet == 2 and centers.has(at + AROUND[0]) == centers.has(at + AROUND[3])):
				heights[i] = -QUOIN
				quoins.append(i)
	data.heights = heights
	data.quoins = quoins
	for i in quoins:
		var at := Vector2i(i % nx, i / nx) + lo
		for cell: Vector2i in [at, at - Vector2i.ONE]: # a célula em que este canto é o (0,0) ou o (1,1)
			var j := (cell.y - lo.y) * nx + (cell.x - lo.x)
			if terrain.has(cell) and not centers.has(cell) and heights[j + 1] == 0.0 and heights[j + nx] == 0.0:
				data.flipped[cell] = true
	for cell: Vector2i in centers:
		_sink_center(data, cell)


const AROUND: Array[Vector2i] = [Vector2i(-1, -1), Vector2i(0, -1), Vector2i(-1, 0), Vector2i(0, 0)] ## as células que tocam um canto


static func _sink_center(data: Dictionary, cell: Vector2i) -> void:
	var i: int = (cell.y - data.lo.y) * data.nx + (cell.x - data.lo.x)
	var h: PackedFloat32Array = data.heights
	h[data.centers[cell]] = minf((h[i] + h[i + 1] + h[i + data.nx] + h[i + data.nx + 1]) * 0.25, -NARROW_BED)
	data.heights = h


## #611: a quina baixada volta ao plano onde `built` (Callable célula -> bool) diz que há rua, lote ou prédio numa das células dela, e baixa
## de novo quando eles somem. Muda `data.heights` no lugar; devolve as células tocadas (vazio = nada mudou, a malha fica).
static func shore_heights(data: Dictionary, built: Callable) -> Array[Vector2i]:
	var changed: Array[Vector2i] = []
	var nx: int = data.nx
	for i in data.quoins:
		var at := Vector2i(i % nx, i / nx) + (data.lo as Vector2i)
		var want := -QUOIN
		for side in AROUND:
			if not data.centers.has(at + side) and built.call(at + side):
				want = 0.0
				break
		if is_equal_approx(data.heights[i], want):
			continue
		data.heights[i] = want
		for side in AROUND:
			if data.centers.has(at + side):
				_sink_center(data, at + side)
			changed.append(at + side)
	return changed


## Leva à malha já desenhada a altura nova dos vértices das células `cells` (a posição é o primeiro atributo do buffer, 12 bytes por
## vértice). A normal fica a de antes: a quina muda no máximo `QUOIN`, a luz é a mesma a olho.
static func move_vertices(mesh: ArrayMesh, data: Dictionary, cells: Array[Vector2i]) -> void:
	var done := {}
	for cell in cells:
		for corner in 5:
			if corner == 4 and not data.centers.has(cell):
				continue
			var x: int = cell.x + (corner & 1) - data.lo.x
			var y: int = cell.y + (corner >> 1) - data.lo.y
			var i: int = data.centers[cell] if corner == 4 else y * data.nx + x
			if done.has(i) or (corner < 4 and (x < 0 or y < 0 or x >= data.nx or y >= data.ny)):
				continue
			done[i] = true
			var at := Vector3(cell.x + 0.5, data.heights[i], cell.y + 0.5) if corner == 4 else Vector3(data.lo.x + x, data.heights[i], data.lo.y + y)
			mesh.surface_update_vertex_region(0, i * 12, PackedVector3Array([Vector3(at.x * Grid.CELL, at.y, at.z * Grid.CELL)]).to_byte_array())


## #611: a altura do chão num ponto do mundo; além da borda do mapa, a do ponto da borda mais perto (#871: a faixa de fora segue assim).
static func bed_at(data: Dictionary, at: Vector3) -> float:
	var lo := Vector2(data.lo)
	var inside := (Vector2(at.x, at.z) / Grid.CELL).clamp(lo, lo + Vector2(data.nx - 1, data.ny - 1))
	var cell := Vector2i(inside.floor()).clamp(data.lo, (data.lo as Vector2i) + Vector2i(data.nx - 2, data.ny - 2))
	return height_in(data, cell, inside.x - cell.x, inside.y - cell.y)


## A altura do chão num ponto da célula (`u`, `v` de 0 a 1 dentro dela), pelos mesmos triângulos da malha: dois na terra (diagonal do canto
## (0,0) ao (1,1)), quatro em volta do centro na célula com água.
static func height_in(data: Dictionary, cell: Vector2i, u: float, v: float) -> float:
	var nx: int = data.nx
	var heights: PackedFloat32Array = data.heights
	var i: int = (cell.y - data.lo.y) * nx + (cell.x - data.lo.x)
	var h00 := heights[i]
	var h10 := heights[i + 1]
	var h01 := heights[i + nx]
	var h11 := heights[i + nx + 1]
	if data.centers.has(cell):
		var x := u - 0.5
		var y := v - 0.5
		var out := maxf(absf(x), absf(y)) # quanto do centro à borda (0 a 0,5): o peso da aresta do triângulo é o dobro
		var a := h00 # a aresta do triângulo e onde nela (`along`, de -out a +out)
		var b := h10
		var along := x
		if absf(y) >= absf(x):
			if y > 0.0:
				a = h01
				b = h11
		else:
			along = y
			a = h10 if x > 0.0 else h00
			b = h11 if x > 0.0 else h01
		return heights[data.centers[cell]] * (1.0 - 2.0 * out) + a * (out - along) + b * (out + along)
	if data.flipped.has(cell):
		return h00 + u * (h10 - h00) + v * (h01 - h00) if u + v <= 1.0 else h11 + (1.0 - u) * (h01 - h11) + (1.0 - v) * (h10 - h11)
	if u >= v:
		return h00 + u * (h10 - h00) + v * (h11 - h10)
	return h00 + v * (h01 - h00) + u * (h11 - h01)


## O molhado da margem: o canto perto da água do motor escurece (só os cantos ao alcance dela).
static func _dampen(colors: PackedColorArray, rivers: Dictionary, lo: Vector2i, nx: int, ny: int) -> void:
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
		var wet := smoothstep(0.2, 0.9, f) * 0.35
		var c := colors[i]
		colors[i] = Color(lerpf(c.r, bed.r, wet), lerpf(c.g, bed.g, wet), lerpf(c.b, bed.b, wet), c.a * (1.0 - wet))


const TILE := 8 ## #214: o lado do quadrado que vira leque; a mancha das nuvens é lida por vértice e tem dezenas de unidades: a 4 do centro a conta não muda a olho


## #214: os índices de `data`, com cada quadrado de TILE × TILE células lisas, secas e de uma cor só num leque em volta do meio: 32 triângulos em vez de 128.
## Todo canto da beira do quadrado continua vértice, então não há fenda com o vizinho; água, margem, quina e troca de cor ficam célula a célula. Os vértices
## são os mesmos (`move_vertices` segue valendo). O mapa com célula faltando fica inteiro. Pura.
static func fans(data: Dictionary) -> PackedInt32Array:
	var indices: PackedInt32Array = data.indices
	var nx: int = data.nx
	var ny: int = data.ny
	var count := nx * ny
	var centers: Dictionary = data.centers
	if indices.size() != ((nx - 1) * (ny - 1) + centers.size()) * 6:
		return indices.duplicate()
	var across := ceili((nx - 1) / float(TILE))
	var plain := PackedByteArray() # quadrado -> vira leque
	plain.resize(across * ceili((ny - 1) / float(TILE)))
	var out := PackedInt32Array()
	for y in range(0, ny - TILE, TILE):
		for x in range(0, nx - TILE, TILE):
			if not _even(data, y * nx + x):
				continue
			plain[y / TILE * across + x / TILE] = 1
			var at := y * nx + x
			var middle := at + (nx + 1) * (TILE / 2)
			for k in TILE: # as quatro beiras, no sentido da face que olha para cima
				out.append_array(PackedInt32Array([middle, at + k, at + k + 1,
					middle, at + TILE + k * nx, at + TILE + (k + 1) * nx,
					middle, at + TILE * nx + k + 1, at + TILE * nx + k,
					middle, at + (k + 1) * nx, at + k * nx]))
	if out.is_empty():
		return indices.duplicate()
	var n := 0
	var kept := 0 # o começo do trecho que fica
	while n < indices.size():
		if indices[n + 2] >= count: # a célula com água: quatro triângulos até o centro dela
			n += 12
			continue
		var first := indices[n] # o canto de cima da célula
		if plain[first / nx / TILE * across + first % nx / TILE] == 1:
			if n > kept:
				out.append_array(indices.slice(kept, n))
			kept = n + 6
		n += 6
	if n > kept:
		out.append_array(indices.slice(kept, n))
	return out


## O quadrado que começa no canto `at` é liso, seco e de uma cor só.
static func _even(data: Dictionary, at: int) -> bool:
	var heights: PackedFloat32Array = data.heights
	var colors: PackedColorArray = data.colors
	var color := colors[at]
	if color.a < 0.9999:
		return false
	for y in TILE + 1:
		for i in range(at + y * int(data.nx), at + y * int(data.nx) + TILE + 1):
			if heights[i] != 0.0 or not colors[i].is_equal_approx(color):
				return false
	return true


## A malha do chão a partir de `build` (normais pela inclinação da margem).
static func mesh_of(data: Dictionary) -> ArrayMesh:
	var nx: int = data.nx
	var ny: int = data.ny
	var lo: Vector2i = data.lo
	var heights: PackedFloat32Array = data.heights
	var vertices := PackedVector3Array()
	vertices.resize(heights.size())
	var normals := PackedVector3Array()
	normals.resize(heights.size())
	for y in ny:
		for x in nx:
			var i := y * nx + x
			vertices[i] = Vector3((lo.x + x) * Grid.CELL, heights[i], (lo.y + y) * Grid.CELL)
			var left := heights[i - 1] if x > 0 else heights[i]
			var right := heights[i + 1] if x < nx - 1 else heights[i]
			var up := heights[i - nx] if y > 0 else heights[i]
			var down := heights[i + nx] if y < ny - 1 else heights[i]
			normals[i] = Vector3(left - right, 2.0 * Grid.CELL, up - down).normalized()
	for cell: Vector2i in data.centers: # #611: o fundo da célula com água
		var i: int = data.centers[cell]
		var at := (cell.y - lo.y) * nx + (cell.x - lo.x)
		vertices[i] = Vector3((cell.x + 0.5) * Grid.CELL, heights[i], (cell.y + 0.5) * Grid.CELL)
		normals[i] = Vector3(heights[at] + heights[at + nx] - heights[at + 1] - heights[at + nx + 1], 2.0 * Grid.CELL,
			heights[at] + heights[at + 1] - heights[at + nx] - heights[at + nx + 1]).normalized()
	var tints: PackedColorArray = data.colors.duplicate()
	var indices := fans(data)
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


## #611: a altura do chão além da borda do mapa (`at` em células desde `lo`), pela mesma conta de `_skirt` (#871): cada ponto da faixa tem a
## altura da borda de onde ele sai, então o leito do rio segue cavado até o fim dela. 0 dali em diante.
static func skirt_height(data: Dictionary, at: Vector2) -> float:
	var edge := at.clamp(Vector2.ZERO, Vector2(data.nx - 1, data.ny - 1))
	var out := (at - edge).abs() * Grid.CELL
	if maxf(out.x, out.y) > SKIRT:
		return 0.0
	return bed_at(data, Vector3(data.lo.x + edge.x, 0, data.lo.y + edge.y) * Grid.CELL)


## Quantas unidades além da borda fica a coluna (ou linha) `at` da grade estendida (negativo = antes do começo).
static func _beyond(at: int, count: int) -> float:
	if at < 0:
		return -SKIRT_RINGS[-at - 1]
	return SKIRT_RINGS[at - count] if at >= count else 0.0


## A variação larga do chão: ruído pronto (duas leituras no lugar de oito senos por ponto), a mesma conta no terreno e no horizonte.
const WIDE_NOISE := "float wide_noise_at(vec2 p) { return texture(NOISE, p * 0.022).r * 0.6 + texture(NOISE, p * 0.09 + 0.37).r * 0.4; }"
static var _cut_shader: Shader ## o do chão que o espelho d'água vê


static func cut_shader() -> Shader:
	if _cut_shader == null:
		_cut_shader = Shader.new()
		_cut_shader.code = code().replace("shader_type spatial;", "shader_type spatial;\n#define CUT")
	return _cut_shader


static func code() -> String:
	return SHADER.replace("SHADE_END", str(SHADE_END)).replace("DETAIL_CHUNK", Detail.chunk()).replace("vec3 muted(", WIDE_NOISE.replace("NOISE", "wide_noise") + "\nvec3 muted(") \
		.replace("WIDE_NOISE(", "wide_noise_at(").replace("ROCK_LAYER", "%d.0" % Detail.ROCK).replace("SAND_LAYER", "%d.0" % Detail.SAND) \
		.replace("SOIL_LAYER", "%d.0" % Detail.SOIL).replace("SNOW_LAYER", "%d.0" % Detail.SNOW).replace("GRASS_LAYER", "%d.0" % Detail.GRASS)


## `data`: o que `build` devolveu (a borda do mapa, de onde a faixa de fora conta a distância).
static func material(data: Dictionary = {}) -> ShaderMaterial:
	var made := ShaderMaterial.new()
	made.shader = Shared.once("ground", func() -> Shader:
		var program := Shader.new()
		program.code = code()
		return program)
	made.set_shader_parameter("wide_noise", SkyNoise.texture())
	Detail.use(made)
	if not data.is_empty():
		made.set_shader_parameter("map_rect", Vector4(data.lo.x, data.lo.y, data.nx - 1, data.ny - 1) * Grid.CELL)
		made.set_shader_parameter("water", Water.edge_color(0.0))
	return made
