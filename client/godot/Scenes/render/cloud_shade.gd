extends MeshInstance3D
## #1091: a sombra das nuvens, macia. Antes nove nuvens de esferas opacas faziam blocos pretos de borda dura no mapa de sombra. Agora é um
## escurecer leve (até `DARKEST`) por ruído largo no lugar do chão visto em cada ponto da tela, igual para telhado, rua, copa e gente. Anda com o
## vento do motor e segue a cobertura do céu: limpo tem poucas manchas; encoberto não tem mancha solta (o sol já caiu por igual em
## `day_cycle.gd`). À noite, no mapa-múndi de longe e com o céu fechado o nó nem é desenhado.

const Backdrop := preload("res://Scenes/render/sky_backdrop.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const DARKEST := 0.26
const SCALE := 0.011 ## o ruído dá uma volta a cada ~90 unidades
const LAP := 1.0 ## a deriva em voltas do ruído
const PRIORITY := -20 ## antes da água, da névoa e do resto transparente
const FADE := 10.0 ## além da borda do mapa a sombra some, com o fundo que não a recebe

const SHADER := """
shader_type spatial;
render_mode unshaded, blend_mul, cull_disabled, shadows_disabled, fog_disabled, depth_draw_never, depth_test_disabled;
uniform sampler2D noise : filter_linear_mipmap, repeat_enable;
uniform sampler2D depth : hint_depth_texture, filter_nearest, repeat_disable;
uniform float amount = 0.0;
uniform float cover = 0.38;
uniform vec2 drift = vec2(0.0);
uniform vec2 sun_slope = vec2(0.0); // quanto a sombra anda de lado por unidade de altura
uniform vec4 map_rect = vec4(0.0, 0.0, 30.0, 30.0);
void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}
void fragment() {
	float d = textureLod(depth, SCREEN_UV, 0.0).r;
	if (d <= 0.0) {
		discard; // céu e horizonte
	}
	vec4 seen = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, d, 1.0);
	vec3 at = (INV_VIEW_MATRIX * vec4(seen.xyz / seen.w, 1.0)).xyz;
	float off = length(max(max(map_rect.xy - at.xz, at.xz - map_rect.xy - map_rect.zw), vec2(0.0)));
	vec2 p = (at.xz + sun_slope * at.y) * SCALE + drift;
	float n = textureLod(noise, p, 1.0).r * 0.75 + textureLod(noise, p * 2.7 + 0.43, 1.0).r * 0.25;
	float shade = smoothstep(0.72 - cover * 0.45, 1.06 - cover * 0.45, n); // borda larga: a mancha nasce e morre em vários metros
	ALBEDO = vec3(1.0) - vec3(1.0, 0.95, 0.86) * (amount * shade * (1.0 - smoothstep(0.0, FADE, off))); // a sombra puxa para o azul do céu
}
"""
static var _shader: Shader

var material: ShaderMaterial
var level := 0.0 ## testável: o quanto escurece no centro da mancha (0 = nem se desenha)
var _drift := Vector2.ZERO


func _init() -> void:
	name = "CloudShade"
	if _shader == null:
		_shader = Shader.new()
		_shader.code = SHADER.replace("SCALE", str(SCALE)).replace("FADE", str(FADE))
	material = ShaderMaterial.new()
	material.shader = _shader
	material.render_priority = PRIORITY
	material.set_shader_parameter("noise", Backdrop.noise_texture())
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = PackedVector3Array([Vector3(-1, -1, 0), Vector3(-1, 3, 0), Vector3(3, -1, 0)])
	var triangle := ArrayMesh.new()
	triangle.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	mesh = triangle
	material_override = material
	cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	custom_aabb = AABB(Vector3(-5000, -5000, -5000), Vector3(10000, 10000, 10000))
	layers = preload("res://Scenes/render/planar_mirror.gd").HIDDEN_LAYER
	visible = false
	Levels.watch(_on_level)


## Quanto a mancha escurece com esta luz do dia (0..1) e esta cobertura: nada à noite, o máximo com sol e nuvens soltas, nada com o céu
## fechado (a luz já caiu por igual). Pura.
static func strength(light: float, cover: float) -> float:
	return DARKEST * smoothstep(0.05, 0.5, light) * (1.0 - smoothstep(0.62, 0.9, cover))


func apply(light: float, cover: float, toward_sun: Vector3) -> void:
	level = snappedf(strength(light, cover), 0.005)
	if level > 0.0:
		material.set_shader_parameter("amount", level)
		material.set_shader_parameter("cover", cover)
		material.set_shader_parameter("sun_slope", -Vector2(toward_sun.x, toward_sun.z) / maxf(toward_sun.y, 0.35))
	_show()


func _on_level(key: String) -> void:
	if key == "clouds":
		_show()


func _show() -> void:
	visible = level > 0.0 and Levels.on("clouds")


## `wind` em unidades do mundo por segundo.
func step(delta: float, wind: Vector2) -> void:
	_drift = (_drift - wind * delta * SCALE).posmod(LAP * 10.0)
	if visible:
		material.set_shader_parameter("drift", _drift)


func drift() -> Vector2:
	return _drift


func set_land(_land: Dictionary, rect: Rect2) -> void:
	set_map(rect)


func set_map(rect: Rect2) -> void:
	material.set_shader_parameter("map_rect", Vector4(rect.position.x, rect.position.y, rect.size.x, rect.size.y))
