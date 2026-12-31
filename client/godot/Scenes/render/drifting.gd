extends MultiMeshInstance3D
## #1320: o que o vento do motor leva: folha solta no outono (onde há copa ralando) e poeira fina no chão seco. Uma malha pequena em volta
## da vista, animada toda no shader (a volta é por módulo: não há nascer nem morrer). Vento fraco, chuva ou neve: não é desenhada.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Season := preload("res://Scenes/render/season_palette.gd")

const COUNT := [0, 40, 110]
const BOX := Vector3(18, 2.6, 18)
const CALM := 2.5 ## m/s: abaixo disto o vento não levanta nada

const SHADER := """
shader_type spatial;
render_mode cull_disabled, shadows_disabled, specular_disabled;
uniform vec3 center;
uniform vec3 box;
uniform vec2 travel;
uniform float ground = 0.0;
varying float gone;
void vertex() {
	vec4 seed = INSTANCE_CUSTOM;
	vec3 at = vec3(seed.x * box.x + travel.x * (0.7 + 0.6 * seed.w), 0.0, seed.y * box.z + travel.y * (0.7 + 0.6 * seed.w));
	at.xz = mod(at.xz - center.xz + box.xz * 0.5, box.xz) - box.xz * 0.5;
	gone = smoothstep(0.35, 0.5, max(abs(at.x) / box.x, abs(at.z) / box.z));
	at.xz += center.xz;
	float hop = sin(TIME * (0.8 + seed.w) + seed.x * 40.0);
	at.y = ground + 0.04 + seed.z * seed.z * box.y * (0.6 + 0.4 * hop);
	float spin = TIME * (1.0 + 2.0 * seed.w) + seed.y * 30.0;
	mat3 turn = mat3(vec3(cos(spin), 0.0, -sin(spin)), vec3(0.0, 1.0, 0.0), vec3(sin(spin), 0.0, cos(spin)));
	vec3 v = turn * vec3(VERTEX.x, VERTEX.y * cos(spin * 1.3), VERTEX.y * sin(spin * 1.3));
	VERTEX = at + v * (1.0 - gone);
}
void fragment() {
	NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
	ALBEDO = COLOR.rgb;
	BACKLIGHT = COLOR.rgb * 0.4;
	ROUGHNESS = 0.9;
}
"""
static var _shader: Shader
var _travel := Vector2.ZERO
var _of := ""


func _init() -> void:
	name = "Drifting"
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	visible = false


## O que o vento leva agora: "leaf", "dust" ou "" (nada). Pura.
static func carried(wind: float, ground: String, falling: bool, climate: Dictionary) -> String:
	if wind < CALM or falling or not ground in ["", "dry"]:
		return ""
	var leaves := Season.leaf_fraction(climate)
	if leaves < 0.95 and leaves > 0.05:
		return "leaf"
	return "dust" if wind >= CALM * 2.0 or Season.drought(climate) else ""


func step(delta: float, at: Vector3, lift: float, push: Vector2, what: String) -> void:
	var on := what != "" and Levels.on("cover")
	if visible != on:
		visible = on
	if not on:
		return
	var key := "%s%d" % [what, Levels.of("cover")]
	if key != _of:
		_of = key
		_fill(what)
	_travel += push * delta
	_travel = Vector2(fmod(_travel.x, BOX.x * 10.0), fmod(_travel.y, BOX.z * 10.0))
	material_override.set_shader_parameter("travel", _travel)
	material_override.set_shader_parameter("center", at)
	material_override.set_shader_parameter("ground", lift)


func _fill(what: String) -> void:
	if material_override == null:
		if _shader == null:
			_shader = Shader.new()
			_shader.code = SHADER
		material_override = ShaderMaterial.new()
		material_override.shader = _shader
		material_override.set_shader_parameter("box", BOX)
		custom_aabb = AABB(Vector3(-1e5, -100, -1e5), Vector3(2e5, 1e4, 2e5))
	var quad := QuadMesh.new()
	quad.size = Vector2(0.036, 0.024) if what == "leaf" else Vector2(0.014, 0.014)
	multimesh = MultiMesh.new()
	multimesh.transform_format = MultiMesh.TRANSFORM_3D
	multimesh.use_colors = true
	multimesh.use_custom_data = true
	multimesh.mesh = quad
	multimesh.instance_count = COUNT[Levels.of("cover")]
	for i in multimesh.instance_count: # espalhados por razões irracionais: mesma nuvem em toda máquina, sem sorteio
		multimesh.set_instance_transform(i, Transform3D())
		multimesh.set_instance_custom_data(i, Color(fmod(i * 0.7549, 1.0), fmod(i * 0.5698, 1.0), fmod(i * 0.3819, 1.0), fmod(i * 0.6180, 1.0)))
		multimesh.set_instance_color(i, (Season.AUTUMN_LEAVES[i % 4] as Color).srgb_to_linear().lerp(Color(0.25, 0.19, 0.12), 0.4) if what == "leaf" else Color(0.55, 0.46, 0.34))
