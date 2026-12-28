extends SubViewport
## #1320: o reflexo de verdade num espelho d'água: a cena vista de uma câmera virada para baixo do nível da água, em meia resolução. Só com a
## água em "Alta" nas Opções e só enquanto há lago à vista; fora disso o nó nem existe ou não desenha (custo zero). Rua, quintal, a própria
## água e a sombra das nuvens ficam fora do espelho (por baixo, a rua taparia as casas).

const HIDDEN_LAYER := 1 << 15 ## o que o espelho não vê
const SHARE := 0.5
const FEWEST := 12 ## células de água ligadas para haver espelho: poça e fonte ficam com o reflexo barato

var camera := Camera3D.new()
var level := 0.0 ## a altura do espelho
var active := false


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
	camera.cull_mask = eye.cull_mask & ~HIDDEN_LAYER
	camera.global_transform = mirrored(eye.global_transform, level)
	if camera.environment == null:
		camera.environment = plain(from)
	camera.environment.background_color = from.background_color
	camera.environment.ambient_light_color = from.ambient_light_color
	camera.environment.ambient_light_energy = from.ambient_light_energy
	camera.environment.ambient_light_sky_contribution = from.ambient_light_sky_contribution


func run(on: bool) -> void:
	if on != active:
		active = on
		render_target_update_mode = SubViewport.UPDATE_ALWAYS if on else SubViewport.UPDATE_DISABLED
