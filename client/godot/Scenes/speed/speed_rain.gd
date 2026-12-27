extends MultiMeshInstance3D
## #1164: a chuva (ou a neve) em volta de quem corre muito. A de sempre nasce acima da câmera e leva um segundo para cair: a câmera rápida sai de baixo dela,
## e com o mundo a um décimo ela leva dez. Aqui a gota já está no ar em toda a volta, cai no tempo do mundo (`fallen`) e some no túnel que o corpo abriu.
## A gota é presa ao mundo e só dá a volta na caixa: correr passa por ela, não a leva junto.

const Weather := preload("res://Scenes/render/weather_renderer.gd")

const MOST := 900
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
varying float seen;
void vertex() {
	vec3 seed = INSTANCE_CUSTOM.xyz * box;
	vec3 at = mod(seed + moved - eye + box * 0.5, box) - box * 0.5 + eye;
	seen = weight * smoothstep(0.9, 2.2, distance(at, eye)) * (1.0 - smoothstep(box.x * 0.36, box.x * 0.5, distance(at.xz, eye.xz)));
	for (int i = 0; i + 1 < path_n; i++) {
		vec3 a = path[i];
		vec3 ab = path[i + 1] - a;
		vec3 flat_at = vec3(at.x, clamp(at.y, a.y, a.y + 1.3), at.z);
		float k = clamp(dot(flat_at - a, vec3(ab.x, 0.0, ab.z)) / max(dot(ab.xz, ab.xz), 1e-5), 0.0, 1.0);
		vec3 near = a + ab * k;
		near.y = flat_at.y;
		seen *= smoothstep(hole * 0.7, hole, distance(at, near));
	}
	VERTEX += at;
}
void fragment() {
	ALBEDO = tint.rgb * glow;
	ALPHA = tint.a * seen;
}
"""
static var _shader: Shader

var weight := 0.0
var moved := Vector3.ZERO ## quanto a gota já andou no tempo do mundo
var _material := ShaderMaterial.new()


func _init() -> void:
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER
	_material.shader = _shader
	_material.set_shader_parameter("box", BOX)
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
	multimesh.visible_instance_count = int(MOST * clampf(weather.ratio, 0.0, 1.0))
	_material.set_shader_parameter("moved", moved)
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


func _build(source: GPUParticles3D) -> void:
	var multi := MultiMesh.new()
	multi.transform_format = MultiMesh.TRANSFORM_3D
	multi.use_custom_data = true
	multi.mesh = source.draw_pass_1.duplicate()
	(multi.mesh as PrimitiveMesh).material = _material
	multi.instance_count = MOST
	for i in MOST:
		multi.set_instance_transform(i, Transform3D())
		multi.set_instance_custom_data(i, Color(fposmod(i * 0.8191725, 1.0), fposmod(i * 0.6710436, 1.0), fposmod(i * 0.5497005, 1.0)))
	multi.set_meta("of", source)
	multimesh = multi
	var own: ShaderMaterial = (source.draw_pass_1 as PrimitiveMesh).material as ShaderMaterial
	if own != null:
		_material.set_shader_parameter("tint", own.get_shader_parameter("tint"))
