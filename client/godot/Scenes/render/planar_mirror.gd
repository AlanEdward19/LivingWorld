extends SubViewport
## #1320: o reflexo de verdade num espelho d'água: a cena vista de uma câmera virada para baixo do nível da água, em meia resolução. Só com a
## água em "Alta" nas Opções e só enquanto há lago à vista; fora disso o nó nem existe ou não desenha (custo zero). Rua, quintal, a própria
## água e a sombra das nuvens ficam fora do espelho (por baixo, a rua taparia as casas).

const HIDDEN_LAYER := 1 << 15 ## o que o espelho não vê
const LAND_LAYER := 1 << 16 ## o que só o espelho vê: o chão cortado no nível da água
const SHARE := 0.5
const OWN_HEAD_LAYER := preload("res://Scenes/camera_rig.gd").OWN_HEAD_LAYER ## a 1ª pessoa não vê a própria cabeça; o espelho vê
const FEWEST := 12 ## células de água ligadas para haver espelho: poça e fonte ficam com o reflexo barato

var camera := Camera3D.new()
var level := 0.0 ## a altura do espelho
var active := false
var _land: Node3D ## o chão do jogo (`terrain_renderer.gd`)
var _twin: Node3D ## o mesmo chão com o corte: por baixo do nível a câmera virada veria o leito e o barranco por dentro, uma emenda reta na água
var _cut: ShaderMaterial
var _whole: ShaderMaterial


func _init() -> void:
	name = "PlanarMirror"
	use_hdr_2d = true
	msaa_3d = Viewport.MSAA_DISABLED
	positional_shadow_atlas_size = 0
	render_target_update_mode = SubViewport.UPDATE_DISABLED
	add_child(camera)


## A mesma vista, refletida no plano `y`: a posição e os eixos descem; o eixo vertical troca de sinal para a base seguir direita (a imagem
## sai de ponta-cabeça e o shader da água a lê invertida). Pura.
static func mirrored(view: Transform3D, y: float) -> Transform3D:
	var flip := func(v: Vector3) -> Vector3: return Vector3(v.x, -v.y, v.z)
	return Transform3D(Basis(flip.call(view.basis.x), -flip.call(view.basis.y), flip.call(view.basis.z)),
		Vector3(view.origin.x, 2.0 * y - view.origin.y, view.origin.z))


## O ambiente do espelho: a luz de agora, sem os acabamentos de tela (a cor volta linear para a água).
static func plain(from: Environment) -> Environment:
	var out: Environment = from.duplicate()
	out.tonemap_mode = Environment.TONE_MAPPER_LINEAR
	out.tonemap_exposure = 1.0
	out.glow_enabled = false
	out.ssao_enabled = false
	out.adjustment_enabled = false
	out.volumetric_fog_enabled = false
	return out


func follow(eye: Camera3D, from: Environment) -> void:
	var wanted := Vector2i(eye.get_viewport().get_visible_rect().size * SHARE)
	if size != wanted:
		size = wanted
	camera.projection = eye.projection
	camera.size = eye.size
	camera.fov = eye.fov
	camera.near = eye.near
	camera.far = eye.far
	camera.keep_aspect = eye.keep_aspect
	camera.cull_mask = (eye.cull_mask & ~HIDDEN_LAYER) | LAND_LAYER | OWN_HEAD_LAYER
	if eye.cull_mask & LAND_LAYER != 0:
		eye.cull_mask &= ~LAND_LAYER
	_follow_land()
	camera.global_transform = mirrored(eye.global_transform, level)
	if camera.environment == null:
		camera.environment = plain(from)
	camera.environment.background_color = from.background_color
	camera.environment.ambient_light_color = from.ambient_light_color
	camera.environment.ambient_light_energy = from.ambient_light_energy
	camera.environment.ambient_light_sky_contribution = from.ambient_light_sky_contribution


## O chão que o espelho mostra: as mesmas malhas, com o programa do chão mais o corte. O chão do jogo sai da vista do espelho.
func use_land(land: Node3D) -> void:
	if _land == land:
		return
	_drop_land()
	_land = land
	if land == null:
		return
	_whole = land.material_override
	_cut = _whole.duplicate()
	_cut.shader = preload("res://Scenes/render/terrain_surface.gd").cut_shader()
	_twin = Node3D.new()
	_twin.name = "MirrorLand"
	for piece: MeshInstance3D in pieces(land):
		var same := MeshInstance3D.new()
		same.mesh = piece.mesh
		same.material_override = _cut
		same.layers = LAND_LAYER
		same.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		_twin.add_child(same)
		piece.layers = HIDDEN_LAYER
	get_parent().add_child(_twin)
	_twin.global_transform = land.global_transform


static func pieces(land: Node3D) -> Array:
	var out := land.find_children("*", "MeshInstance3D", true, false)
	if land is MeshInstance3D and land.mesh != null:
		out.append(land)
	return out


func _follow_land() -> void:
	if _cut == null:
		return
	_cut.set_shader_parameter("cut_level", level)
	for key in ["tint_scale", "tint_offset", "detail", "detail_on"]:
		_cut.set_shader_parameter(key, _whole.get_shader_parameter(key))


func _drop_land() -> void:
	if is_instance_valid(_twin):
		_twin.queue_free()
	if is_instance_valid(_land):
		for piece: MeshInstance3D in pieces(_land):
			piece.layers = 1
	_land = null
	_twin = null
	_cut = null


func _exit_tree() -> void:
	_drop_land()


func run(on: bool) -> void:
	if is_instance_valid(_twin):
		_twin.visible = on
	if on != active:
		active = on
		render_target_update_mode = SubViewport.UPDATE_ALWAYS if on else SubViewport.UPDATE_DISABLED
