extends TextureRect
## #1453: quem viaja, visto de costas a caminhar (ou a correr) pelo tempo, enquanto um mundo sai e o outro chega. O mesmo corpo do jogo, num mundo só dele:
## mora na passagem, e por isso não some quando a cena é trocada.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Grid := preload("res://Scenes/grid.gd")
const WALK_MPS := 1.4
const RUN_MPS := 6.5
const FAR := 4000 ## células: nunca chega
const VIEW := Vector2(300, 420) ## na tela de 720 linhas
const MOST_PIXELS := 1000.0
const BEHIND_M := 4.2
const EYE_M := 1.5

var actor: Node3D
var runs := false
var _viewport: SubViewport
var _camera: Camera3D
var _sun: DirectionalLight3D
var _fill: DirectionalLight3D ## de trás da câmera: é o que ilumina as costas de quem se vê


func _init(id: int, look: Dictionary, seen: Dictionary, p_runs: bool, worn: Dictionary = {}, cloth: Variant = null) -> void:
	runs = p_runs
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	size = VIEW
	_viewport = SubViewport.new()
	_viewport.own_world_3d = true
	_viewport.transparent_bg = true
	add_child(_viewport)
	_camera = Camera3D.new()
	_camera.fov = 34.0
	_viewport.add_child(_camera)
	_sun = DirectionalLight3D.new()
	_viewport.add_child(_sun)
	_fill = DirectionalLight3D.new()
	_fill.rotation_degrees = Vector3(-28, 24, 0)
	_fill.light_color = Color(0.78, 0.85, 1.0)
	_viewport.add_child(_fill)
	actor = NpcActor.new()
	actor.setup(id, Vector2i.ZERO, -1, ActionLabels.new(), look)
	_viewport.add_child(actor)
	actor.full_rig = true
	actor.apply_observable(seen)
	if cloth is Color:
		actor._set_cloth(cloth)
	if worn.has("kind"):
		actor.apply_outfit(worn) # a roupa que está no corpo


func _ready() -> void:
	var pixels := VIEW * get_viewport().get_screen_transform().get_scale().y
	_viewport.size = Vector2i(pixels * minf(1.0, MOST_PIXELS / pixels.y))
	texture = _viewport.get_texture()
	actor.move_to(Vector2i(0, -FAR), FAR * Grid.cell_meters / (RUN_MPS if runs else WALK_MPS), true)
	step(0.0, 0.5)


## `day`: a hora do céu em volta (0..1, 0,5 = meio-dia).
func step(delta: float, day: float) -> void:
	actor.animate(delta)
	actor.rotation.y = PI # de costas para quem olha, sempre: vai para o fundo
	var up := Vector3.UP * Grid.units(1.0)
	_camera.position = actor.position + Vector3(0, Grid.units(EYE_M), Grid.units(BEHIND_M))
	_camera.look_at(actor.position + up * 0.95)
	var height := -cos(TAU * day)
	_sun.rotation = Vector3(-lerpf(0.25, 1.0, clampf(height, 0.0, 1.0)), -sin(TAU * day) * 1.3 + PI, 0)
	_sun.light_energy = lerpf(0.35, 1.25, smoothstep(-0.2, 0.4, height))
	_fill.light_energy = lerpf(0.3, 0.85, smoothstep(-0.2, 0.4, height))
	_sun.light_color = Color(0.62, 0.72, 1.0).lerp(Color(1.0, 0.86, 0.68), smoothstep(-0.2, 0.3, height))
