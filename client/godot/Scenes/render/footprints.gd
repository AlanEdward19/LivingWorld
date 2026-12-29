extends Node3D
## #1320: o passo no chão: pegada funda na neve, na lama e na areia, rasa na terra; poeira no seco e respingo no molhado. Quem pisa é o
## rig de quem está perto (`step_state`), o chão é o do motor. Anel fixo de marcas: a mais velha dá lugar, e cada uma some sozinha no
## shader. Sem ninguém andando perto, nada é desenhado.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")
const UseFx := preload("res://Scenes/render/use_fx.gd")

const PRINTS := [0, 160, 480] ## por nível
const PUFFS := 48
const HALF_STEP := 0.055 ## do eixo do corpo ao pé (unidades do boneco)
const WALKERS := 14 ## quantos deixam rastro ao mesmo tempo
## chão -> [força da marca, segundos até sumir, poeira (1), respingo (2) ou nada (0)]
const GROUND := {
	"snow": [0.55, 150.0, 1], "mud": [0.5, 120.0, 2], "heavy-mud": [0.62, 150.0, 2], "sand": [0.34, 70.0, 1], "dirt": [0.2, 35.0, 1],
	"wet": [0.3, 45.0, 2], "wet-hard": [0.0, 0.0, 2],
}
const PUFF_COLOR := {1: Color(0.62, 0.54, 0.43, 0.32), 2: Color(0.72, 0.78, 0.84, 0.5)}

const PRINT_SHADER := """
shader_type spatial;
render_mode blend_mul, depth_draw_never, cull_disabled, unshaded, shadows_disabled, fog_disabled;
uniform float now;
void vertex() {
	if (INSTANCE_CUSTOM.y <= 0.0 || now - INSTANCE_CUSTOM.x > INSTANCE_CUSTOM.y) {
		VERTEX = vec3(0.0);
	}
	COLOR.a = INSTANCE_CUSTOM.z * (1.0 - smoothstep(0.5, 1.0, (now - INSTANCE_CUSTOM.x) / max(INSTANCE_CUSTOM.y, 0.01)));
}
void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float sole = 1.0 - smoothstep(0.55, 1.0, length(vec2(p.x * (1.25 + 0.35 * p.y), p.y * 0.95 - 0.12)) );
	float waist = 1.0 - 0.5 * smoothstep(0.16, 0.0, abs(p.y - 0.25)) * smoothstep(0.1, 0.5, abs(p.x));
	ALBEDO = vec3(1.0 - COLOR.a * sole * waist);
}
"""
const PUFF_SHADER := """
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded, shadows_disabled;
uniform float now;
uniform float light = 1.0;
uniform sampler2D dot_shape;
varying float age;
void vertex() {
	age = (now - INSTANCE_CUSTOM.x) / max(INSTANCE_CUSTOM.y, 0.01);
	float size = age >= 0.0 && age < 1.0 ? mix(0.35, 1.0, sqrt(age)) * INSTANCE_CUSTOM.z : 0.0;
	vec3 at = MODEL_MATRIX[3].xyz + vec3(0.0, INSTANCE_CUSTOM.w * age * (1.6 - 1.4 * age), 0.0);
	VERTEX = (inverse(MODEL_MATRIX) * vec4(at + (INV_VIEW_MATRIX[0].xyz * VERTEX.x + INV_VIEW_MATRIX[1].xyz * VERTEX.y) * size, 1.0)).xyz;
}
void fragment() {
	ALBEDO = COLOR.rgb * light;
	ALPHA = COLOR.a * texture(dot_shape, UV).a * (1.0 - age);
}
"""
static var _shaders := {}

var prints: MultiMeshInstance3D
var puffs: MultiMeshInstance3D
var clock := 0.0
var last_mark := -1000.0 ## o relógio da marca mais nova: passado o maior prazo, o nó some
var _next_print := 0
var _next_puff := 0
var _beat := {} ## id do corpo -> índice do último passo


func _init() -> void:
	name = "Footprints"
	visible = false


## O tipo de chão de um ponto, do que o motor diz: `weather_ground` (dry, wet, mud, snow...), `surface` da rua (-1 sem rua) e o terreno.
static func kind_of(weather_ground: String, surface: int, terrain: int) -> String:
	var hard := surface >= 2
	match weather_ground:
		"snow":
			return "snow"
		"mud", "heavy-mud", "wet":
			return "wet-hard" if hard else weather_ground
	if hard:
		return ""
	return "sand" if terrain == 2 and surface < 0 else "dirt" if surface >= 0 or terrain == 6 else ""


## `walkers`: os corpos perto (com `step_state`); `ground_of`: (ponto) -> tipo de chão.
func step(delta: float, walkers: Array, ground_of: Callable, light: float) -> void:
	age(delta, light)
	watch(walkers, ground_of)


## O que já está no chão envelhece (por quadro, e só enquanto há marca).
func age(delta: float, light: float) -> void:
	clock += delta
	if visible:
		if clock - last_mark > 150.0:
			visible = false
		else:
			prints.material_override.set_shader_parameter("now", clock)
			puffs.material_override.set_shader_parameter("now", clock)
			puffs.material_override.set_shader_parameter("light", lerpf(0.25, 1.0, light))


## Quem pisou desde a última olhada (um passo leva ~meio segundo: umas vinte por segundo bastam).
func watch(walkers: Array, ground_of: Callable) -> void:
	if not Levels.on("steps"):
		visible = false
		return
	var alive := {}
	for actor in walkers.slice(0, WALKERS):
		var state: Array = actor.step_state()
		if state.is_empty():
			continue
		var id: int = actor.get_instance_id()
		var beat := floori(float(state[0]) / PI)
		alive[id] = beat
		if float(state[1]) > 0.35 and _beat.has(id) and beat == int(_beat[id]) + 1:
			_stamp(actor, beat, float(state[2]), String(ground_of.call(actor.position)))
	_beat = alive


func _stamp(actor: Node3D, beat: int, run: float, kind: String) -> void:
	if not GROUND.has(kind):
		return
	if prints == null:
		_build()
	var of: Array = GROUND[kind]
	var turn := actor.rotation.y
	var side := HALF_STEP * actor.scale.x * (1.0 if beat % 2 == 0 else -1.0)
	var at := actor.position + Vector3(cos(turn), 0, -sin(turn)) * side
	at.y += 0.012
	visible = true
	last_mark = clock
	if float(of[0]) > 0.0:
		var size := Vector3(0.075, 1.0, 0.17) * actor.scale.x
		prints.multimesh.set_instance_transform(_next_print, Transform3D(Grid.laid(Basis(Vector3.UP, turn).scaled_local(size), at), at))
		prints.multimesh.set_instance_custom_data(_next_print, Color(clock, of[1], of[0], 0))
		_next_print = (_next_print + 1) % prints.multimesh.instance_count
	if int(of[2]) > 0 and (run > 0.3 or int(of[2]) == 2):
		puff(at, int(of[2]), 0.16 + 0.16 * run)


## Uma nuvem baixa de poeira (1) ou um respingo (2); também a usam a queda e o projétil.
func puff(at: Vector3, kind: int, size: float) -> void:
	if not Levels.on("steps"):
		return
	if prints == null:
		_build()
	visible = true
	last_mark = maxf(last_mark, clock - 145.0)
	puffs.multimesh.set_instance_transform(_next_puff, Transform3D(Basis(), at + Vector3(0, size * 0.25, 0)))
	puffs.multimesh.set_instance_color(_next_puff, PUFF_COLOR[kind])
	puffs.multimesh.set_instance_custom_data(_next_puff, Color(clock, 0.9 if kind == 1 else 0.35, size, size * (0.5 if kind == 1 else 0.7)))
	_next_puff = (_next_puff + 1) % PUFFS


func _build() -> void:
	var plane := PlaneMesh.new()
	plane.size = Vector2.ONE
	prints = _multi("Prints", plane, PRINT_SHADER, PRINTS[Levels.of("steps")], false)
	var quad := QuadMesh.new()
	puffs = _multi("Puffs", quad, PUFF_SHADER, PUFFS, true)
	puffs.material_override.set_shader_parameter("dot_shape", UseFx._soft_dot())
	Levels.watch(_on_level)


func _on_level(key: String) -> void:
	if key == "steps" and prints != null and Levels.on("steps"):
		_next_print = 0
		prints.multimesh.instance_count = PRINTS[Levels.of("steps")]
		for i in prints.multimesh.instance_count:
			prints.multimesh.set_instance_custom_data(i, Color(0, 0, 0, 0))


func _multi(label: String, mesh: Mesh, code: String, count: int, colors: bool) -> MultiMeshInstance3D:
	if not _shaders.has(label):
		_shaders[label] = Shader.new()
		_shaders[label].code = code
	var out := MultiMeshInstance3D.new()
	out.name = label
	out.multimesh = MultiMesh.new()
	out.multimesh.transform_format = MultiMesh.TRANSFORM_3D
	out.multimesh.use_colors = colors
	out.multimesh.use_custom_data = true
	out.multimesh.mesh = mesh
	out.multimesh.instance_count = count
	for i in count:
		out.multimesh.set_instance_custom_data(i, Color(0, 0, 0, 0))
	out.material_override = ShaderMaterial.new()
	out.material_override.shader = _shaders[label]
	out.material_override.render_priority = -10 if label == "Prints" else 1
	out.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	out.custom_aabb = AABB(Vector3(-1e5, -100, -1e5), Vector3(2e5, 1e4, 2e5))
	add_child(out)
	return out
