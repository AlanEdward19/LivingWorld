extends Node
## #1320: a lente. Borrão: só quando a própria câmera de quem joga corre, cai ou é levada muito depressa (nunca ao girar o olhar), na
## medida da opção de conforto da corrida. Foco: só na conversa em 1ª e 3ª pessoa, com o fundo atrás do par desfocado de leve. Fora
## disso o quadro do borrão não existe na tela e a câmera não tem atributos: custo zero.

const Levels := preload("res://Scenes/render/visual_levels.gd")
const Grid := preload("res://Scenes/grid.gd")

const FROM_MPS := 11.0 ## a partir daqui há borrão
const FULL_MPS := 40.0
const LEAP_MPS := 400.0 ## acima disto é corte de câmera, não movimento
const SHUTTER := 0.45 ## fração do quadro de 1/60 s em que a lente fica aberta
const FOCUS_BLUR := 0.055
## #1504: o quadro do borrão é pintado antes de todo o transparente. A cópia da tela que ele lê só tem o opaco: pintado depois, ele apagava a água
## (e o facho, a névoa, a fumaça) em quem caía, planava ou balançava de dia e à noite, e sobrava o leito.
const PRIORITY := -120

const SHADER := """
shader_type spatial;
render_mode unshaded, depth_test_disabled, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled, skip_vertex_transform;
uniform sampler2D screen : hint_screen_texture, filter_linear, repeat_disable;
uniform sampler2D depth : hint_depth_texture, filter_nearest, repeat_disable;
uniform vec3 travel; // o quanto a câmera andou enquanto a lente esteve aberta, no espaço dela
void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}
void fragment() {
	vec4 at = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, max(textureLod(depth, SCREEN_UV, 0.0).r, 0.000001), 1.0);
	vec3 seen = at.xyz / at.w;
	vec4 was = PROJECTION_MATRIX * vec4(seen + travel, 1.0);
	vec2 way = was.xy / was.w * 0.5 + 0.5 - SCREEN_UV;
	way *= min(1.0, 0.035 / max(length(way), 0.0001)) * smoothstep(1.2, 4.0, -seen.z); // o próprio corpo, perto, fica nítido
	vec3 sum = vec3(0.0);
	for (int i = 0; i < 6; i++) {
		sum += textureLod(screen, SCREEN_UV + way * (float(i) / 5.0 - 0.5), 0.0).rgb;
	}
	ALBEDO = sum / 6.0;
}
"""

var blur: MeshInstance3D
var yields := false ## quem corre com poder tem os efeitos da corrida: este borrão some no mesmo quadro
var focus: CameraAttributesPractical
var _was := Vector3.INF
var _shown := 0.0
var _sharp := 0.0


## 0..1 do borrão para uma velocidade da câmera. Pura.
static func amount(mps: float, comfort: float) -> float:
	return 0.0 if mps > LEAP_MPS else smoothstep(FROM_MPS, FULL_MPS, mps) * clampf(comfort, 0.0, 1.0)


## `free`: 1ª ou 3ª pessoa; `partner`: onde está quem conversa (INF sem conversa); `comfort`: a opção "corrida" (0–1).
func step(delta: float, camera: Camera3D, free: bool, partner: Vector3, comfort: float) -> void:
	var here := camera.global_position
	var moved := here - _was if _was != Vector3.INF else Vector3.ZERO
	_was = here
	var mps := moved.length() / Grid.units(1.0) / maxf(delta, 0.0001)
	if mps < FROM_MPS and partner == Vector3.INF and not busy():
		if blur != null and blur.visible:
			blur.visible = false
		return # andando ou parado, sem conversa: nada a borrar nem a desfocar
	var want := amount(mps, comfort) if free and not yields and Levels.on("blur") else 0.0
	_shown = 0.0 if yields else lerpf(_shown, want, 1.0 - exp(-9.0 * delta))
	_smear(camera, moved / maxf(delta, 0.0001) / 60.0 * SHUTTER * _shown)
	_focus(camera, delta, partner if free and Levels.on("focus") else Vector3.INF)


## Ainda há borrão ou foco para se desfazer (a vista de cima não chama a lente sem isso).
func busy() -> bool:
	return _shown > 0.001 or _sharp > 0.0


func _smear(camera: Camera3D, travel: Vector3) -> void:
	var on := _shown > 0.02 and travel != Vector3.ZERO
	if blur == null:
		if not on:
			return
		blur = MeshInstance3D.new()
		blur.name = "MotionBlur"
		var quad := QuadMesh.new()
		quad.size = Vector2(2, 2)
		blur.mesh = quad
		blur.material_override = material()
		blur.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		blur.custom_aabb = AABB(Vector3.ONE * -1e5, Vector3.ONE * 2e5)
		add_child(blur)
	blur.visible = on
	if on:
		blur.material_override.set_shader_parameter("travel", camera.global_basis.inverse() * travel)


static func material() -> ShaderMaterial:
	var out := ShaderMaterial.new()
	out.shader = Shader.new()
	out.shader.code = SHADER
	out.render_priority = PRIORITY
	return out


func _focus(camera: Camera3D, delta: float, partner: Vector3) -> void:
	_sharp = move_toward(_sharp, 0.0 if partner == Vector3.INF else 1.0, delta / 0.6)
	if _sharp <= 0.0:
		if focus != null and camera.attributes == focus:
			camera.attributes = null
		return
	if focus == null:
		focus = CameraAttributesPractical.new()
		focus.dof_blur_far_enabled = true
	if partner != Vector3.INF:
		var far := camera.global_position.distance_to(partner)
		focus.dof_blur_far_distance = far + Grid.units(2.2)
		focus.dof_blur_far_transition = Grid.units(5.0)
	focus.dof_blur_amount = FOCUS_BLUR * _sharp
	camera.attributes = focus
