extends MultiMeshInstance3D
## #1320: pedaços que saltam: blocos de parede, porta e telhado quando o motor diz que o prédio foi ferido, lascas da árvore derrubada e
## estilhaço do projétil que bateu. Cada um sai, gira, cai, quica uma vez e fica no chão até sumir, tudo calculado no shader a partir do
## instante em que nasceu: nenhum nó nem conta por pedaço. Anel fixo; sem pedaço vivo, não é desenhado. Só enfeite: o dano é do motor.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")

const PIECES := [0, 140, 420] ## por nível
const REST_S := 14.0 ## quanto um bloco fica no chão

const SHADER := """
shader_type spatial;
render_mode skip_vertex_transform, cull_back;
uniform float now;
uniform float gravity = 7.0;
varying vec3 paint;
mat3 spin(vec3 axis, float angle) {
	float s = sin(angle);
	float c = cos(angle);
	vec3 t = axis * (1.0 - c);
	return mat3(t.x * axis + vec3(c, axis.z * s, -axis.y * s), t.y * axis + vec3(-axis.z * s, c, axis.x * s), t.z * axis + vec3(axis.y * s, -axis.x * s, c));
}
void vertex() {
	float t = now - INSTANCE_CUSTOM.x;
	float life = INSTANCE_CUSTOM.y;
	vec3 at = MODEL_MATRIX[3].xyz;
	vec3 v = MODEL_MATRIX[0].xyz;
	float size = MODEL_MATRIX[1].x * step(0.0, t) * step(t, life) * (1.0 - smoothstep(life - 1.2, life, t));
	float floor_y = INSTANCE_CUSTOM.z + size * 0.4;
	float drop = max(at.y - floor_y, 0.0);
	float first = (v.y + sqrt(v.y * v.y + 2.0 * gravity * drop)) / gravity; // quando toca o chão
	float up = (gravity * first - v.y) * 0.34; // o que sobra do quique
	float second = 2.0 * up / gravity;
	float a = min(t, first);
	float b = clamp(t - first, 0.0, second);
	at.xz += v.xz * (a + b * 0.45);
	at.y = t < first ? at.y + v.y * a - 0.5 * gravity * a * a : floor_y + up * b - 0.5 * gravity * b * b;
	mat3 turn = spin(normalize(vec3(INSTANCE_CUSTOM.w - 0.5, 0.3, fract(INSTANCE_CUSTOM.w * 7.3) - 0.5)), (a * 9.0 + b * 4.0) * (0.5 + INSTANCE_CUSTOM.w) + INSTANCE_CUSTOM.w * 6.0);
	vec3 shape = vec3(1.0, 0.7 + 0.3 * fract(INSTANCE_CUSTOM.w * 3.1), 0.75 + 0.4 * fract(INSTANCE_CUSTOM.w * 5.7)) * size;
	VERTEX = (VIEW_MATRIX * vec4(at + turn * (VERTEX * shape), 1.0)).xyz;
	NORMAL = normalize(mat3(VIEW_MATRIX) * (turn * NORMAL));
	paint = COLOR.rgb * (0.82 + 0.3 * fract(INSTANCE_CUSTOM.w * 11.0));
}
void fragment() {
	ALBEDO = paint;
	ROUGHNESS = 0.95;
}
"""
static var _shader: Shader

var clock := 0.0
var _until := 0.0
var _next := 0


func _init() -> void:
	name = "Shards"
	visible = false
	custom_aabb = AABB(Vector3(-1e5, -100, -1e5), Vector3(2e5, 1e4, 2e5))
	Levels.watch(_on_level)


func _on_level(key: String) -> void:
	if key == "shards":
		multimesh = null
		_next = 0
		visible = false


func step(delta: float) -> void:
	if not visible:
		return
	clock += delta
	material_override.set_shader_parameter("now", clock)
	if clock > _until:
		visible = false


## `many` pedaços de `size` saindo de `at` na direção `out` (unidades por segundo), espalhados em `spread` unidades, com chão em `floor_y`.
## O sorteio é do próprio lugar e da ordem: não toca em nenhum acaso do mundo.
func burst(at: Vector3, out: Vector3, color: Color, size: float, many: int, spread: Vector3, floor_y: float, rest := REST_S) -> void:
	if not Levels.on("shards") or many <= 0:
		return
	if multimesh == null:
		_build()
	visible = true
	_until = maxf(_until, clock + rest)
	for k in many:
		var seed_of := Vector4i(roundi(at.x * 64.0), roundi(at.z * 64.0), k, _next)
		multimesh.set_instance_transform(_next, launch(at, out, size, spread, floor_y, seed_of))
		multimesh.set_instance_color(_next, color)
		multimesh.set_instance_custom_data(_next, Color(clock, rest * (0.7 + 0.3 * _roll(seed_of, 9)), floor_y, _roll(seed_of, 10)))
		_next = (_next + 1) % multimesh.instance_count


## Um pedaço: a origem é de onde sai; a 1ª coluna, a velocidade; a 2ª, o tamanho. Pura.
static func launch(at: Vector3, out: Vector3, size: float, spread: Vector3, floor_y: float, seed_of: Vector4i) -> Transform3D:
	var from := at + Vector3(_roll(seed_of, 1) - 0.5, _roll(seed_of, 2) - 0.5, _roll(seed_of, 3) - 0.5) * spread
	from.y = maxf(from.y, floor_y + size)
	var speed := out * (0.35 + 0.9 * _roll(seed_of, 4)) + Vector3(_roll(seed_of, 5) - 0.5, _roll(seed_of, 6) * 0.7, _roll(seed_of, 7) - 0.5) * out.length() * 0.8
	return Transform3D(Basis(speed, Vector3(size * (0.45 + 0.85 * _roll(seed_of, 8)), 0, 0), Vector3.ZERO), from)


static func _roll(of: Vector4i, salt: int) -> float:
	return float(hash([of, salt]) % 10007) / 10007.0


func _build() -> void:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	material_override = ShaderMaterial.new()
	material_override.shader = _shader
	material_override.set_shader_parameter("gravity", Grid.units(9.8))
	multimesh = MultiMesh.new()
	multimesh.transform_format = MultiMesh.TRANSFORM_3D
	multimesh.use_colors = true
	multimesh.use_custom_data = true
	multimesh.mesh = BoxMesh.new()
	multimesh.instance_count = PIECES[maxi(Levels.of("shards"), 1)]
	for i in multimesh.instance_count:
		multimesh.set_instance_custom_data(i, Color(-1000, 0.1, 0, 0))
