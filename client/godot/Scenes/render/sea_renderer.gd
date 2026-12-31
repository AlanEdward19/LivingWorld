extends MeshInstance3D
## #1427: o mar do motor (`GET /world/relief`: `sea`, `seaLevelMeters`): uma folha de água no nível dele, da praia até além da borda do mapa, onde
## o horizonte (`sky_backdrop.gd`) a continua com a MESMA conta de cor (`CHUNK`), sem emenda. A onda, a espuma que chega à areia e a cor saem da
## profundidade de cada canto (o fundo é a malha do chão). Uma chamada de desenho, nada por quadro no processador.

const Grid := preload("res://Scenes/grid.gd")

const RUN_UP := 0.3 ## a folha passa um pouco da linha da água (unidades), para a onda subir na areia

## A cor do mar num ponto `p` do plano, olhado por `dir`: o corpo pela profundidade, o céu refletido, o brilho do sol e a crista.
const CHUNK := """
vec2 sea_slope(vec2 p, float t) {
	float a = textureLod(cloud_noise, p * 0.035 + vec2(t * 0.010, t * 0.004), 0.0).r;
	float ax = textureLod(cloud_noise, (p + vec2(0.5, 0.0)) * 0.035 + vec2(t * 0.010, t * 0.004), 0.0).r;
	float ay = textureLod(cloud_noise, (p + vec2(0.0, 0.5)) * 0.035 + vec2(t * 0.010, t * 0.004), 0.0).r;
	float b = textureLod(cloud_noise, p * 0.13 - vec2(t * 0.016, -t * 0.021), 0.0).r;
	float bx = textureLod(cloud_noise, (p + vec2(0.15, 0.0)) * 0.13 - vec2(t * 0.016, -t * 0.021), 0.0).r;
	float by = textureLod(cloud_noise, (p + vec2(0.0, 0.15)) * 0.13 - vec2(t * 0.016, -t * 0.021), 0.0).r;
	return vec2(ax - a, ay - a) * 1.6 + vec2(bx - b, by - b) * 1.3;
}
vec3 sea_shade(vec2 p, vec3 dir, float depth, float t, float away) {
	vec3 n = normalize(vec3(-sea_slope(p, t) * mix(1.0, 0.25, clamp(away / 120.0, 0.0, 1.0)), 1.0).xzy);
	float body = 1.0 - exp(-max(depth, 0.0) * 0.55);
	vec3 col = mix(vec3(0.10, 0.36, 0.35), vec3(0.012, 0.085, 0.15), body) * ground_light;
	float facing = clamp(dot(n, -dir), 0.0, 1.0);
	float mirror = 0.03 + 0.72 * pow(1.0 - facing, 5.0);
	vec3 back = reflect(dir, n);
	col = mix(col, mix(horizon.rgb, zenith.rgb, pow(clamp(back.y, 0.0, 1.0), 0.6)), mirror);
	col += glow.rgb * pow(max(dot(back, star_dir), 0.0), 180.0) * mix(1.6, 0.5, moon) * (1.0 - smoothstep(0.5, 0.95, cover));
	return col;
}
"""

const SHADER := """
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled, ambient_light_disabled, world_vertex_coords;
uniform sampler2D cloud_noise : filter_linear_mipmap, repeat_enable;
uniform vec4 horizon : source_color = vec4(0.66, 0.78, 0.85, 1.0);
uniform vec4 zenith : source_color = vec4(0.28, 0.5, 0.75, 1.0);
uniform vec4 glow : source_color = vec4(1.0, 0.7, 0.45, 1.0);
uniform vec3 ground_light = vec3(1.0);
uniform vec3 star_dir = vec3(0.0, 1.0, 0.0);
uniform float moon = 0.0;
uniform float cover = 0.35;
varying vec3 wpos;
varying float deep;
SEA_CHUNK
void vertex() {
	deep = UV2.x;
	float open = smoothstep(0.3, 2.5, deep) * UV2.y; // no raso a onda morre; na borda da folha ela para, onde o horizonte assume
	float lap = sin(TIME * 0.55 + (VERTEX.x + VERTEX.z) * 0.05) * 0.035 * UV2.y; // a água sobe e desce na areia
	VERTEX.y += lap + open * (0.055 * sin(TIME * 1.1 + VERTEX.x * 0.42 + VERTEX.z * 0.23) + 0.035 * sin(TIME * 1.7 - VERTEX.x * 0.31 + VERTEX.z * 0.63));
	deep += lap;
	wpos = VERTEX;
}
void fragment() {
	vec3 from = (INV_VIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	vec3 dir = PROJECTION_MATRIX[3][3] > 0.5 ? -normalize(INV_VIEW_MATRIX[2].xyz) : normalize(wpos - from);
	float away = distance(wpos, from);
	vec3 col = sea_shade(wpos.xz, dir, deep, TIME, away);
	float n = textureLod(cloud_noise, wpos.xz * 0.16 + TIME * 0.012, 0.0).r;
	float wide = textureLod(cloud_noise, wpos.xz * 0.028, 0.0).r;
	float roll = sin(deep * 7.5 + TIME * 0.75 + wide * 7.0) * 0.5 + 0.5; // as ondas que quebram vêm do fundo para a areia
	float breaker = smoothstep(0.80, 0.97, roll) * smoothstep(1.5, 0.35, deep) * smoothstep(0.0, 0.12, deep) * smoothstep(0.34, 0.56, n);
	float rim = smoothstep(0.16, 0.02, deep) * smoothstep(0.30, 0.52, n + 0.12);
	float foam = clamp(breaker * 0.85 + rim * 0.8, 0.0, 1.0);
	ALBEDO = mix(col, vec3(0.86, 0.90, 0.90) * ground_light, foam);
	float clear = 1.0 - exp(-max(deep, 0.0) * 1.9);
	ALPHA = max(clamp(clear + pow(1.0 - abs(dir.y), 6.0) * 0.4 * smoothstep(0.0, 0.3, deep), 0.0, 0.985), foam * smoothstep(-0.05, 0.01, deep));
}
"""

const LOOK: Array[String] = ["horizon", "zenith", "glow", "ground_light", "star_dir", "moon", "cover"] ## o que o céu de agora diz e a água usa

static var _shader: Shader
static var material: ShaderMaterial ## um só: o céu (`sky_backdrop.apply`) lhe manda a luz da hora


static func shared() -> ShaderMaterial:
	if material == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("SEA_CHUNK", CHUNK)
		material = ShaderMaterial.new()
		material.shader = _shader
		material.set_shader_parameter("cloud_noise", preload("res://Scenes/render/sky_noise.gd").texture())
		material.render_priority = -1 # antes do rio e da poeira: o que é transparente e está acima dela se vê por cima
	return material


## A folha: um vértice por canto de célula onde há mar (ou quase), e a faixa além da borda. `bed`: a altura do fundo por canto do motor.
## Nula se o mapa não tem mar. Só dados e malha: roda no fio do terreno.
static func build(bed: PackedFloat32Array, nx: int, ny: int, level: float) -> ArrayMesh:
	var xs := _lines(nx)
	var ys := _lines(ny)
	var wide := xs.size()
	var index := {}
	var at := PackedVector3Array()
	var deep := PackedVector2Array()
	var faces := PackedInt32Array()
	var depth := PackedFloat32Array()
	depth.resize(wide * ys.size())
	for j in ys.size():
		for i in wide:
			var edge := bed[clampi(int(ys[j]), 0, ny - 1) * nx + clampi(int(xs[i]), 0, nx - 1)]
			var far := Vector2(maxf(maxf(-xs[i], xs[i] - nx + 1), 0.0), maxf(maxf(-ys[j], ys[j] - ny + 1), 0.0)).length()
			depth[j * wide + i] = level - (edge if far == 0.0 else Grid.beyond(edge, far))
	for j in ys.size() - 1:
		for i in wide - 1:
			var ring := [j * wide + i, j * wide + i + 1, (j + 1) * wide + i + 1, (j + 1) * wide + i]
			if maxf(maxf(depth[ring[0]], depth[ring[1]]), maxf(depth[ring[2]], depth[ring[3]])) < -RUN_UP:
				continue
			for k: int in [0, 1, 2, 0, 2, 3]:
				var v: int = ring[k]
				if not index.has(v):
					index[v] = at.size()
					var x := xs[v % wide]
					var z := ys[v / wide]
					at.append(Vector3(x * Grid.CELL, level, z * Grid.CELL))
					var rim: bool = v % wide == 0 or v % wide == wide - 1 or v / wide == 0 or v / wide == ys.size() - 1
					deep.append(Vector2(depth[v], 0.0 if rim else 1.0))
				faces.append(index[v])
	if at.is_empty():
		return null
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = at
	arrays[Mesh.ARRAY_TEX_UV2] = deep
	arrays[Mesh.ARRAY_INDEX] = faces
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


static func _lines(count: int) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	for k in range(Grid.APRON.size() - 1, -1, -1):
		out.append(-Grid.APRON[k])
	for k in count:
		out.append(k)
	for ring in Grid.APRON:
		out.append(count - 1 + ring)
	return out


static func made(bed: PackedFloat32Array, nx: int, ny: int, level: float) -> Node3D:
	var sheet := build(bed, nx, ny, level)
	if sheet == null:
		return null
	var out := MeshInstance3D.new()
	out.name = "Sea"
	out.mesh = sheet
	out.material_override = shared()
	out.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	out.extra_cull_margin = 1.0
	return out


## A distância (unidades) de cada célula à marcada mais perto; INF se não há nenhuma. Duas passadas, qualquer fio.
static func distances(marked: PackedByteArray, w: int, h: int) -> PackedFloat32Array:
	var out := PackedFloat32Array()
	out.resize(w * h)
	for i in out.size():
		out[i] = 0.0 if marked[i] > 0 else INF
	for i in out.size():
		_near(out, i, w, h, -1)
	for i in range(out.size() - 1, -1, -1):
		_near(out, i, w, h, 1)
	return out


static func _near(out: PackedFloat32Array, i: int, w: int, h: int, way: int) -> void:
	var x := i % w
	var y := i / w + way
	var least := out[i]
	if x + way >= 0 and x + way < w:
		least = minf(least, out[i + way] + 1.0)
	if y >= 0 and y < h:
		least = minf(least, out[y * w + x] + 1.0)
		if x > 0:
			least = minf(least, out[y * w + x - 1] + 1.4142)
		if x < w - 1:
			least = minf(least, out[y * w + x + 1] + 1.4142)
	out[i] = least
