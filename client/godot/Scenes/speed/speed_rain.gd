extends MultiMeshInstance3D
## #1164: a chuva (ou a neve) em volta de quem corre muito. A de sempre nasce acima da câmera e leva um segundo para cair: a câmera rápida sai de baixo dela,
## e com o mundo a um décimo ela leva dez. Aqui a gota já está no ar em toda a volta, cai no tempo do mundo (`fallen`) e o corpo que passa a espalha para os lados. Quanto mais devagar o mundo, mais curto
## o risco: quase parado, é uma gota redonda no ar.
## A gota é presa ao mundo e só dá a volta na caixa: correr passa por ela, não a leva junto.

const Grid := preload("res://Scenes/grid.gd")
const Weather := preload("res://Scenes/render/weather_renderer.gd")

const MOST := 900
const STILL_MOST := 6000 ## com o mundo quase parado a gota é um ponto, não um risco: são precisas mais
const BEAD_M := 0.01 ## a gota parada no ar, no tamanho de uma gota grossa de verdade (o sorteio vai de 0,75 a 1,25 cm)
const BEAD_FADE_M := Vector2(1.0, 1.8) ## mais perto do olho que isto ela não se vê: encostada na câmera, qualquer gota enche a tela
const BEAD_PX := 2.5 ## longe, o menor ponto que ainda aparece
const BOX := Vector3(18.0, 9.0, 18.0)
const POINTS := 8

const SHADER := """
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
uniform vec4 tint : source_color = vec4(0.8, 0.87, 0.95, 0.5);
uniform float glow = 1.0;
uniform vec3 box = vec3(18.0, 9.0, 18.0);
uniform vec3 eye = vec3(0.0);
uniform vec3 moved = vec3(0.0);
uniform float weight = 0.0;
uniform vec3 path[8];
uniform int path_n = 0;
uniform float hole = 0.42;
uniform float pace = 1.0; // quanto do tempo o mundo anda: o risco é o caminho da gota num piscar
uniform float bead_size = 0.0067;
uniform vec2 bead_fade = vec2(0.67, 1.2);
uniform float bead_px = 2.5;
uniform vec2 drop = vec2(0.0); // a gota de sempre (largura e altura); 0 = floco, que já é redondo
varying float seen;
varying float bead;
varying float shaken;
void vertex() {
	vec3 seed = INSTANCE_CUSTOM.xyz * box;
	bead = drop.x > 0.0 ? 1.0 - smoothstep(0.03, 0.45, pace) : 0.0;
	vec3 at = mod(seed + moved - eye + box * 0.5, box) - box * 0.5 + eye;
	seen = weight * smoothstep(mix(1.4, bead_fade.x, bead), mix(3.4, bead_fade.y, bead), distance(at, eye)) * (1.0 - smoothstep(box.x * 0.36, box.x * 0.5, distance(at.xz, eye.xz)));
	for (int i = 0; i + 1 < path_n; i++) {
		vec3 a = path[i];
		vec3 ab = path[i + 1] - a;
		vec3 flat_at = vec3(at.x, clamp(at.y, a.y, a.y + 1.3), at.z);
		float k = clamp(dot(flat_at - a, vec3(ab.x, 0.0, ab.z)) / max(dot(ab.xz, ab.xz), 1e-5), 0.0, 1.0);
		vec3 near = a + ab * k;
		near.y = flat_at.y;
		vec3 out_of = at - near; // o corpo passou por aqui: a gota sai de lado, estilhaçada, e fica no ar onde foi parar
		float d = max(length(out_of), 1e-4);
		float hit = 1.0 - smoothstep(hole * 0.5, hole, d);
		at += out_of / d * hit * (hole * 0.8 + seed.x / box.x * 0.35);
		shaken = max(shaken, hit);
	}
	if (drop.x > 0.0) {
		// um ponto da tela, em unidades, à distância da gota (na vista sem perspectiva, igual em todo lugar)
		float away = PROJECTION_MATRIX[3][3] > 0.5 ? 1.0 : max(-(VIEW_MATRIX * vec4(at, 1.0)).z, 0.01);
		float dot_u = 2.0 * away / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
		float round_u = max(bead_size * mix(0.75, 1.25, seed.z / box.z) * mix(1.0, 0.55, shaken), bead_px * dot_u);
		vec2 size = mix(vec2(drop.x, max(drop.y * pace, round_u)), vec2(round_u), bead);
		vec3 right = INV_VIEW_MATRIX[0].xyz;
		vec3 up = normalize(mix(vec3(0.0, 1.0, 0.0), INV_VIEW_MATRIX[1].xyz, bead));
		VERTEX = right * VERTEX.x * size.x + up * VERTEX.y * size.y;
	}
	VERTEX += at;
}
void fragment() {
	vec2 q = UV * 2.0 - 1.0;
	float r = length(q);
	float body = mix(1.0, smoothstep(1.0, 0.82, r), bead);
	float rim = smoothstep(0.45, 0.95, r) * bead; // a gota parada: borda que dobra a luz e um ponto de brilho
	float spark = smoothstep(0.34, 0.12, length(q - vec2(-0.32, -0.38))) * bead;
	ALBEDO = (tint.rgb * mix(1.0, 0.42, rim) + vec3(spark)) * glow;
	ALPHA = clamp(mix(tint.a, 0.28 + 0.6 * rim, bead) + spark, 0.0, 1.0) * seen * body;
}
"""
static var _shader: Shader

var weight := 0.0
var moved := Vector3.ZERO ## quanto a gota já andou no tempo do mundo
var drop := Vector2.ZERO ## testável: largura e comprimento do risco na vista de agora; zero = floco
var _material := ShaderMaterial.new()


static func shader() -> Shader:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	return _shader


func _init() -> void:
	_material.shader = shader()
	_material.set_shader_parameter("box", BOX)
	_material.set_shader_parameter("bead_size", Grid.units(BEAD_M))
	_material.set_shader_parameter("bead_fade", Vector2(Grid.units(BEAD_FADE_M.x), Grid.units(BEAD_FADE_M.y)))
	_material.set_shader_parameter("bead_px", BEAD_PX)
	top_level = true
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	extra_cull_margin = 16384.0
	visible = false


## `want` 0..1: quanto desta chuva se vê; a de sempre fica com o resto.
func step(dt: float, share: float, want: float, weather, eye: Vector3, path: Array) -> void:
	weight = move_toward(weight, want, dt * (6.0 if want > weight else 1.2))
	var on: bool = weather != null and weather.ratio > 0.0 and (weather.rain.visible or weather.snow.visible)
	visible = on and weight > 0.0
	if weather != null:
		weather.keep(1.0 - weight if on else 1.0)
	if not visible:
		return
	var source: GPUParticles3D = weather.rain if weather.rain.visible else weather.snow
	if multimesh == null or multimesh.mesh == null or multimesh.get_meta("of", null) != source:
		_build(source)
	var process: ParticleProcessMaterial = source.process_material
	var way: Vector3 = source.global_basis * process.direction
	moved = (moved + way.normalized() * (process.initial_velocity_min + process.initial_velocity_max) * 0.5 * dt * share).posmodv(BOX)
	multimesh.visible_instance_count = int(lerpf(STILL_MOST, MOST, smoothstep(0.03, 0.45, share)) * clampf(weather.ratio, 0.0, 1.0))
	_size_drop(source)
	_material.set_shader_parameter("moved", moved)
	_material.set_shader_parameter("pace", share)
	_material.set_shader_parameter("eye", eye)
	_material.set_shader_parameter("weight", weight)
	_material.set_shader_parameter("glow", weather.glow)
	var points := PackedVector3Array()
	for i in mini(POINTS, path.size()):
		points.append(path[i * (path.size() - 1) / maxi(1, mini(POINTS, path.size()) - 1)][0])
	_material.set_shader_parameter("path_n", points.size())
	points.resize(POINTS)
	_material.set_shader_parameter("path", points)


func give_back(weather) -> void:
	if weather != null:
		weather.keep(1.0)


## O risco tem a medida que a vista de agora dá à chuva: quem olhava de longe e desceu ao corpo levava junto a gota da vista de cima, de metros.
func _size_drop(source: GPUParticles3D) -> void:
	var box: Vector3 = source.draw_pass_1.size if source.draw_pass_1 is BoxMesh else Vector3.ZERO
	var now := Vector2(maxf(box.x, box.z), box.y)
	if now != drop:
		drop = now
		_material.set_shader_parameter("drop", drop)


func _build(source: GPUParticles3D) -> void:
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_custom_data = true
	if source.draw_pass_1 is BoxMesh:
		multi.mesh = QuadMesh.new()
	else:
		multi.mesh = source.draw_pass_1.duplicate()
	(multi.mesh as PrimitiveMesh).material = _material
	multi.instance_count = STILL_MOST
	for i in STILL_MOST:
		multi.set_instance_transform(i, Transform3D())
		multi.set_instance_custom_data(i, Color(fposmod(i * 0.8191725, 1.0), fposmod(i * 0.6710436, 1.0), fposmod(i * 0.5497005, 1.0)))
	multi.set_meta("of", source)
	multimesh = multi
	var own: ShaderMaterial = (source.draw_pass_1 as PrimitiveMesh).material as ShaderMaterial
	if own != null:
		_material.set_shader_parameter("tint", own.get_shader_parameter("tint"))
