extends RefCounted
## #210/#869: os shaders do incêndio e a malha que eles usam. Tudo se move no shader: nenhum script por quadro mexe em chama ou fumaça.

const FLAME_CODE := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, ambient_light_disabled, fog_disabled;
varying flat vec2 seed;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}
void vertex() {
	seed = INSTANCE_CUSTOM.xy;
	float w = length(MODEL_MATRIX[0].xyz); float h = length(MODEL_MATRIX[1].xyz);
	vec3 base = MODEL_MATRIX[3].xyz;
	vec3 side = normalize(cross(vec3(0, 1, 0), INV_VIEW_MATRIX[2].xyz) + vec3(0.0001, 0, 0)); // vira para a câmera em volta do eixo vertical
	float sway = (noise(vec2(TIME * 1.7 + seed.x * 40.0, seed.x * 9.0)) - 0.5) * 0.5 * UV2.y;
	vec3 world = base + side * (VERTEX.x * w + sway * w) + vec3(0, VERTEX.y * h, 0);
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = vec3(0, 0, 1);
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}
void fragment() {
	float up = 1.0 - UV.y;
	float t = TIME * (1.1 + seed.y * 0.5) + seed.x * 31.0;
	float n = noise(vec2(UV.x * 3.5 + seed.x * 17.0, up * 2.6 - t * 1.9)) * 0.65 + noise(vec2(UV.x * 8.0, up * 6.0 - t * 3.1)) * 0.35;
	float across = abs(UV.x - 0.5) * 2.0;
	float tongue = noise(vec2(UV.x * 5.0 + seed.x * 13.0, t * 0.9)); // várias línguas de alturas que mudam no mesmo quadro
	float top = (0.42 + 0.62 * tongue) * (1.0 - across * across * 0.9);
	float body = (top - up) * 1.5 - (n - 0.4) * (0.35 + up * 0.9) - pow(across, 4.0) * 0.6;
	if (body < 0.02) discard;
	float core = clamp(body * 1.25 - up * 0.25, 0.0, 1.0);
	vec3 color = mix(vec3(0.86, 0.17, 0.03), vec3(1.0, 0.48, 0.07), smoothstep(0.05, 0.4, core));
	color = mix(color, vec3(1.0, 0.86, 0.38), smoothstep(0.45, 0.85, core));
	ALBEDO = color * (1.05 + core * 0.5);
	ALPHA = smoothstep(0.02, 0.2, body) * smoothstep(0.0, 0.16, up - across * across * 0.12) * smoothstep(1.0, 0.86, across) * 0.92 * COLOR.a;
}
"""

const SMOKE_CODE := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled, ambient_light_disabled;
uniform vec2 wind = vec2(0.0);
varying float age;
varying flat float seed;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}
void vertex() {
	seed = INSTANCE_CUSTOM.x;
	float rise = INSTANCE_CUSTOM.z; float size = INSTANCE_CUSTOM.w;
	age = fract(TIME * (0.10 + INSTANCE_CUSTOM.y * 0.05) + seed);
	float grow = size * mix(0.45, 1.9, age);
	vec3 at = MODEL_MATRIX[3].xyz + vec3(0, rise * age, 0);
	at.xz += (wind * rise * 1.1 + vec2(sin(seed * 40.0), cos(seed * 53.0)) * 0.35) * age * (0.35 + age);
	float a = seed * 6.28 + age * 0.9;
	vec2 q = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * (VERTEX.xy - vec2(0.0, 0.5)) * grow;
	VERTEX = (VIEW_MATRIX * vec4(at, 1.0)).xyz + vec3(q, 0.0);
	NORMAL = vec3(0, 0, 1);
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}
void fragment() {
	vec2 p = UV - 0.5;
	float n = noise(UV * 3.2 + seed * 19.0) * 0.6 + noise(UV * 7.0 + seed * 7.0) * 0.4;
	float puff = smoothstep(0.5, 0.12, length(p) + (n - 0.5) * 0.28);
	ALBEDO = mix(vec3(0.13, 0.12, 0.115), vec3(0.42, 0.41, 0.40), age * 0.8 + n * 0.2);
	ALPHA = puff * smoothstep(0.0, 0.12, age) * (1.0 - smoothstep(0.45, 1.0, age)) * 0.62 * COLOR.a;
}
"""

const SOOT_CODE := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never, shadows_disabled;
varying flat vec2 seed;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}
void vertex() { seed = INSTANCE_CUSTOM.xy; }
void fragment() {
	vec2 p = (UV - 0.5) * 2.0;
	float n = noise(UV * 4.0 + seed * 23.0) * 0.65 + noise(UV * 11.0 + seed * 5.0) * 0.35;
	float mark = smoothstep(1.0, 0.35, length(p) + (n - 0.5) * 0.9);
	if (mark < 0.03) discard;
	ALBEDO = vec3(0.045, 0.04, 0.038);
	ALPHA = mark * (0.55 + 0.35 * seed.y) * COLOR.a;
}
"""


## #869: a janela do cômodo em chamas (custom.z = 0: o vidro) e a claridade que sai por ela (1: a mancha no chão da rua). Somado à cena.
const PANE_CODE := """
shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled, ambient_light_disabled, fog_disabled;
uniform float dark = 1.0;
varying flat vec4 who;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p) {
	vec2 i = floor(p); vec2 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), f.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), f.x), f.y);
}
void vertex() { who = INSTANCE_CUSTOM; }
void fragment() {
	float beat = 0.72 + 0.28 * noise(vec2(TIME * 5.0 + who.x * 50.0, who.y * 9.0)) + 0.1 * noise(vec2(TIME * 17.0, who.x * 31.0));
	vec3 color = vec3(1.0, 0.42, 0.1);
	float level;
	if (who.z < 0.5) {
		float n = noise(vec2(UV.x * 3.0 + who.x * 20.0, UV.y * 3.0 + TIME * 2.4));
		level = (0.35 + 0.65 * smoothstep(0.1, 1.0, UV.y + n * 0.5)) * mix(0.55, 1.0, dark);
		color = mix(color, vec3(1.0, 0.8, 0.4), smoothstep(0.75, 1.3, UV.y + n * 0.5));
	} else {
		float away = 1.0 - UV.y; // 0 junto da parede
		float side = abs(UV.x - 0.5) * 2.0 / mix(0.45, 1.0, away);
		level = smoothstep(1.0, 0.2, side) * smoothstep(1.0, 0.0, away) * smoothstep(0.0, 0.06, away) * 0.55 * dark;
	}
	ALBEDO = color;
	ALPHA = clamp(level * beat * who.w, 0.0, 1.0) * COLOR.a;
}
"""

## #869: a fumaça dentro de casa: uma caixa por trecho do cômodo, do chão ao forro, e a conta fechada de quanta fumaça o olhar atravessa ali
## dentro. Enche do teto para baixo (custom.x = quanto). A caixa é o cômodo: não passa da parede, e trechos vizinhos se somam sem emenda.
const ROOM_SMOKE_CODE := """
shader_type spatial;
render_mode unshaded, blend_mix, cull_front, depth_draw_never, depth_test_disabled, shadows_disabled, ambient_light_disabled, fog_disabled;
uniform sampler2D depth_texture : hint_depth_texture, repeat_disable, filter_nearest;
uniform float light = 1.0; // a claridade do dia lá dentro
uniform float cap = 0.94; // vista de cima, com a casa aberta, ainda se lê o cômodo
varying flat vec3 lo;
varying flat vec3 size;
varying flat vec4 who;
float hash(vec3 p) { return fract(sin(dot(p, vec3(127.1, 311.7, 74.7))) * 43758.5453); }
float noise(vec3 p) {
	vec3 i = floor(p); vec3 f = fract(p); f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}
void vertex() {
	size = vec3(length(MODEL_MATRIX[0].xyz), length(MODEL_MATRIX[1].xyz), length(MODEL_MATRIX[2].xyz));
	lo = MODEL_MATRIX[3].xyz - size * 0.5;
	who = INSTANCE_CUSTOM;
}
float thick(vec3 p) { // 0 embaixo, 1 junto do forro; a borda de baixo ondula
	float up = (p.y - lo.y) / size.y;
	float wave = (noise(vec3(p.xz * 1.3 + vec2(TIME * 0.21, TIME * 0.13), TIME * 0.17)) - 0.5) * 0.2;
	return smoothstep(0.0, 0.34, up - (1.0 - who.x * 0.92) + wave * smoothstep(0.0, 0.2, who.x));
}
void fragment() {
	float deep = texture(depth_texture, SCREEN_UV).r;
#if CURRENT_RENDERER == RENDERER_COMPATIBILITY
	deep = deep * 2.0 - 1.0; // ali a profundidade vai de -1 a 1
#endif
	vec4 seen = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, deep, 1.0);
	vec3 stop = (INV_VIEW_MATRIX * vec4(seen.xyz / seen.w, 1.0)).xyz;
	bool flat_view = PROJECTION_MATRIX[3][3] > 0.5;
	vec3 eye = (INV_VIEW_MATRIX * vec4(flat_view ? vec3(VERTEX.xy, 0.0) : vec3(0.0), 1.0)).xyz;
	vec3 far = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 dir = normalize(far - eye);
	dir = mix(dir, vec3(0.00001), lessThan(abs(dir), vec3(0.00001)));
	vec3 a = (lo - eye) / dir; vec3 b = (lo + size - eye) / dir;
	vec3 first = min(a, b); vec3 last = max(a, b);
	float from = max(max(first.x, first.y), max(first.z, 0.0));
	float to = min(min(last.x, min(last.y, last.z)), dot(stop - eye, dir));
	if (to <= from) discard;
	vec3 p = eye + dir * from; vec3 q = eye + dir * to; vec3 mid = (p + q) * 0.5;
	float amount = (thick(p) + thick(q) + 4.0 * thick(mid)) / 6.0 * (to - from);
	vec2 rim = min(mid.xz - lo.xz, lo.xz + size.xz - mid.xz); // de cima, com a parede da frente baixa, a quina da caixa se desfaz
	amount *= mix(smoothstep(0.0, 0.9, min(rim.x, rim.y)), 1.0, step(0.9, cap));
	float alpha = min(1.0 - exp(-amount * mix(0.9, 2.6, who.x)), cap);
	if (alpha < 0.004) discard;
	float curl = noise(mid * 2.2 + vec3(TIME * 0.15, -TIME * 0.22, TIME * 0.1));
	ALBEDO = mix(vec3(0.07, 0.065, 0.06), vec3(0.27, 0.26, 0.25), curl) * light + vec3(0.42, 0.15, 0.035) * who.y * (0.75 + 0.25 * noise(vec3(TIME * 6.0, who.z, 0.0)));
	ALPHA = alpha;
}
"""


## Um quadrado de lado 1 com a base em y=0 (UV2.y = altura, para o balanço da ponta).
static func quad() -> ArrayMesh:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = PackedVector3Array([Vector3(-0.5, 0, 0), Vector3(0.5, 0, 0), Vector3(0.5, 1, 0), Vector3(-0.5, 1, 0)])
	arrays[Mesh.ARRAY_NORMAL] = PackedVector3Array([Vector3.BACK, Vector3.BACK, Vector3.BACK, Vector3.BACK])
	arrays[Mesh.ARRAY_TEX_UV] = PackedVector2Array([Vector2(0, 1), Vector2(1, 1), Vector2(1, 0), Vector2(0, 0)])
	arrays[Mesh.ARRAY_TEX_UV2] = PackedVector2Array([Vector2(0, 0), Vector2(1, 0), Vector2(1, 1), Vector2(0, 1)])
	arrays[Mesh.ARRAY_INDEX] = PackedInt32Array([0, 1, 2, 0, 2, 3])
	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return mesh


## Um lote (uma chamada de desenho) com o shader `code`. `veiled`: cada peça tem a sua opacidade (a cor da instância), que quem enche o lote põe.
static func multi(node_name: String, code: String, priority: int, mesh: Mesh = null, veiled := false) -> MultiMeshInstance3D:
	var lot := MultiMesh.new()
	lot.transform_format = MultiMesh.TRANSFORM_3D
	lot.use_custom_data = true
	lot.use_colors = veiled
	lot.mesh = quad() if mesh == null else mesh
	var shader := Shader.new()
	shader.code = code
	var material := ShaderMaterial.new()
	material.shader = shader
	material.render_priority = priority
	var instance := MultiMeshInstance3D.new()
	instance.name = node_name
	instance.multimesh = lot
	instance.material_override = material
	instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	return instance


## `marks` = [[Transform3D, Color]], até `most`.
static func fill(instance: MultiMeshInstance3D, marks: Array, most: int) -> void:
	var count := mini(marks.size(), most)
	instance.multimesh.instance_count = count
	instance.visible = count > 0
	for i in count:
		instance.multimesh.set_instance_transform(i, marks[i][0])
		instance.multimesh.set_instance_custom_data(i, marks[i][1])
