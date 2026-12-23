extends Node3D
## #689: a costura entre o mapa do jogo e o planeta. Vive na cena 3D do MAPA só enquanto os dois se veem juntos: (1) o chão do planeta
## entra como fundo do mapa, atrás das casas e das árvores, e uma faixa rente ao chão desfaz o corte reto da borda; (2) uma foto do mapa,
## tirada do ângulo em que ele está, segue pintada no planeta: na troca do 3D pela foto cada telhado fica onde estava.

const BACKDROP := preload("res://shaders/cosmos/backdrop.gdshader")
const PHOTO := Vector2(1024.0, 640.0) ## a foto cabe aqui (pixels), na proporção do mapa visto de onde está
const TALL := 16.0 ## até onde sobem copas e telhados na foto (unidades)
const UNSEEN := 1 << 17 ## camada do fundo e das placas de nome: a câmera do mapa vê, a da foto não
const STALE := 1.3 ## a luz do mapa mudou mais que isto (vezes) desde a foto: vale outra
const REST_S := 1.5 ## e nunca duas fotos em menos tempo que isto

var photo := {} ## {texture, across, up, light}: o que o planeta precisa para pô-la no chão
var photos := 0
var _stage := {}
var _back: MeshInstance3D
var _skirt: MeshInstance3D
var _studio: SubViewport
var _light_then := Vector3.ONE
var _since := 1e9
var _waiting := 0
var _next := {} ## a foto que ainda está na placa


## `stage`: {environment, camera, size (células), cell_m, labels: raiz onde ficam as placas de nome}; vazio = sem mapa 3D (testes).
func setup(stage: Dictionary, view_texture: Texture2D) -> void:
	_stage = stage
	if stage.is_empty():
		return
	_back = _sheet(QuadMesh.new(), view_texture, 0.0)
	(_back.mesh as QuadMesh).size = Vector2(2.0, 2.0)
	var strip := PlaneMesh.new()
	strip.size = Vector2(stage.size)
	_skirt = _sheet(strip, view_texture, 1.0)
	_skirt.position = Vector3(stage.size.x * 0.5, 0.03, stage.size.y * 0.5)


func _sheet(mesh: Mesh, view_texture: Texture2D, skirt: float) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	node.layers = UNSEEN
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.custom_aabb = AABB(Vector3.ONE * -1e5, Vector3.ONE * 2e5)
	var material := ShaderMaterial.new()
	material.shader = BACKDROP
	material.set_shader_parameter("view_tex", view_texture)
	material.set_shader_parameter("skirt", skirt)
	material.set_shader_parameter("map_size", Vector2(_stage.size))
	node.material_override = material
	node.visible = false
	add_child(node)
	return node


## `shown`: 0 = mapa sozinho; 1 = o planeta inteiro por baixo dele. `covered`: o mapa já não é desenhado.
func follow(shown: float, covered: bool, light: Vector3, delta: float) -> void:
	if _stage.is_empty():
		return
	_since += delta
	var env: Environment = _stage.environment
	for node in [_back, _skirt]:
		node.visible = shown > 0.0 and not covered
		if node.visible:
			var m: ShaderMaterial = node.material_override
			m.set_shader_parameter("show", smoothstep(0.0, 0.5, shown))
			m.set_shader_parameter("exposure", env.tonemap_exposure)
			m.set_shader_parameter("white", env.tonemap_white)
			m.set_shader_parameter("contrast", env.adjustment_contrast if env.adjustment_enabled else 1.0)
			m.set_shader_parameter("saturation", env.adjustment_saturation if env.adjustment_enabled else 1.0)
	if _waiting > 0:
		_waiting -= 1
		if _waiting == 0:
			_develop()
	elif covered:
		forget()
	elif shown > 0.0 and _since > REST_S and (photo.is_empty() or _changed(light)):
		_shoot(light)


## A foto de agora ainda serve? (a luz do mapa anda com a hora)
func _changed(light: Vector3) -> bool:
	var ratio := maxf(light.length(), 1e-3) / maxf(_light_then.length(), 1e-3)
	return ratio > STALE or ratio < 1.0 / STALE


## O mapa pode ter mudado enquanto a vista estava longe: na volta, foto nova. A velha fica no chão até a nova sair.
func forget() -> void:
	_since = 1e9
	_light_then = Vector3.ZERO


func _shoot(light: Vector3) -> void:
	_since = 0.0
	_light_then = light
	for label in _stage.labels.find_children("*", "Label3D", true, false):
		label.layers = UNSEEN
	var eye: Camera3D = _stage.camera
	var axes := eye.global_basis.orthonormalized()
	var box := framing(Vector2(_stage.size), axes)
	var shape: Vector2 = box.half
	_studio = SubViewport.new()
	_studio.size = Vector2i(shape * minf(PHOTO.x / shape.x, PHOTO.y / shape.y)).max(Vector2i(16, 16))
	_studio.transparent_bg = true
	_studio.render_target_update_mode = SubViewport.UPDATE_ONCE
	var camera := Camera3D.new()
	camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	camera.size = shape.y * 2.0
	camera.near = 0.1
	camera.far = 600.0
	camera.cull_mask = eye.cull_mask & ~UNSEEN
	var film: Environment = _stage.environment.duplicate() # a mesma luz do céu, sem revelação: a foto guarda a cor da cena
	film.background_mode = Environment.BG_CLEAR_COLOR
	film.tonemap_mode = Environment.TONE_MAPPER_LINEAR
	film.tonemap_exposure = 1.0
	film.adjustment_enabled = false
	film.glow_enabled = false
	film.ssao_enabled = false
	camera.environment = film
	_studio.add_child(camera)
	add_child(_studio)
	camera.current = true
	camera.global_transform = Transform3D(axes, box.middle + axes.z * 300.0)
	var per_m := Vector3(1.0 / _stage.cell_m, 1.0 / _stage.cell_m, 1.0) # o chão do planeta se mede em metros
	_next = {"across": box.across * per_m, "up": box.up * per_m, "light": light}
	_waiting = 2


## O enquadramento do mapa inteiro pelos eixos da câmera: {half: meia largura e meia altura (unidades), middle, across, up}. `across` e `up`
## levam um ponto do chão (células a leste e ao sul do meio do mapa) à foto (0..1): x e y multiplicam o ponto, z soma.
static func framing(size: Vector2, axes: Basis) -> Dictionary:
	var lo := Vector2(INF, INF)
	var hi := -lo
	for x in [-0.5, 0.5]:
		for z in [-0.5, 0.5]:
			for y in [0.0, TALL]:
				var p := Vector3(size.x * x, y, size.y * z)
				var at := Vector2(p.dot(axes.x), p.dot(axes.y))
				lo = lo.min(at)
				hi = hi.max(at)
	var half := (hi - lo) * 0.5
	var mid := (hi + lo) * 0.5
	return {"half": half, "middle": Vector3(size.x * 0.5, 0.0, size.y * 0.5) + axes.x * mid.x + axes.y * mid.y,
		"across": Vector3(axes.x.x, axes.x.z, 0.0) / (half.x * 2.0) + Vector3(0.0, 0.0, 0.5 - mid.x / (half.x * 2.0)),
		"up": -Vector3(axes.y.x, axes.y.z, 0.0) / (half.y * 2.0) + Vector3(0.0, 0.0, 0.5 + mid.y / (half.y * 2.0))}


func _develop() -> void:
	var image: Image = null if DisplayServer.get_name() == "headless" else _studio.get_texture().get_image() # sem placa não há o que revelar
	_studio.queue_free()
	_studio = null
	if image == null or image.is_empty():
		return
	image.generate_mipmaps()
	_next["texture"] = ImageTexture.create_from_image(image)
	photo = _next
	photos += 1


## Bytes da maior foto possível (o teste confere no teto da vista).
static func worst_case_bytes() -> int:
	return int(PHOTO.x * PHOTO.y * 4 * 4.0 / 3.0)


func texture_bytes() -> int:
	var texture: Texture2D = photo.get("texture")
	return int(texture.get_width() * texture.get_height() * 4 * 4.0 / 3.0) if texture != null else 0


## A foto pronta para o planeta (vazio enquanto não há).
func photo_now() -> Dictionary:
	return photo if photo.get("texture") != null else {}


## Até onde (m) se vê o chão além da borda do mapa: nada com o mapa inteiro na tela, tudo três alturas depois. O mundo se abre a partir do
## mapa, em vez de clarear por igual.
static func haze_reach(risen: float, map_m: float) -> float:
	return map_m * 0.5 * maxf(0.0002, 2.2 * pow(maxf(risen - 1.0, 0.0), 1.5))


static func haze_left(risen: float) -> float:
	return 1.0 - smoothstep(1.8, 4.5, risen)
