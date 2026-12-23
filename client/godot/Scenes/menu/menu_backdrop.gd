extends Node3D
## Fundo vivo do menu (#575): um lugar do jogo com a arte do jogo, girando devagar no fim da tarde. Abre na vila que vem com o jogo
## (`menu_village.gd`); com mundo para continuar, vira a vila dele (`show_world`); no Novo mundo, a planta de `/worlds/preview`
## (`show_map`). Cada lugar é um `menu_stage.gd` (os renderizadores do `world_view`), montado escondido e trocado por um véu da cor do
## céu, sem mexer em nada da interface. A luz é a do jogo (`day_cycle.gd`) presa numa hora antes do pôr do sol daquele dia.

const DayCycle := preload("res://Scenes/day_cycle.gd")
const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const ShapeValidator := preload("res://Contract/shape_validator.gd")
const LateFree := preload("res://Contract/late_free.gd")
const STAGE := "res://Scenes/menu/menu_stage.gd" ## #546: puxa os renderizadores do mundo (~0,5 s de compilação): lido depois do título na tela

const ORBIT_SPEED := 0.03 ## radianos por segundo
const START_ANGLE := 0.9 ## de onde a câmera começa: o sol da tarde de lado, com sombra comprida
const DUSK_HOURS := 3.0 ## horas antes do pôr do sol em que a luz fica presa
const VEIL_SECONDS := 0.45 ## o véu fecha e abre neste tempo (cada)
const SHAPE_SAMPLE := 40 ## itens conferidos por lista do retrato (como o canal do jogo, por amostra)

var camera: Camera3D
var veil: ColorRect
var day: DayCycle
var stage: Node3D ## (menu_stage.gd) o lugar à vista
var map_size := Vector2i.ZERO ## tamanho do mapa à vista (testável)
var showing := "" ## "title" (a vila do jogo), "world" (o mundo do Continuar) ou "map" (a planta)
var spinning := true
var _pivot: Node3D
var _stage_gd: GDScript ## menu_stage.gd, e por ele menu_village.gd (`Village`)
var _next: Node3D ## o lugar que ainda monta, escondido
var _asked := "" ## o último lugar pedido (à vista ou ainda montando)
var _home: Dictionary = {} ## o lugar do título (a vila do jogo ou o mundo do Continuar): a volta da planta o mostra de novo
var _home_name := "title"
var _fade: Tween
var _task := -1
var _old_scale: Array = []


func _ready() -> void:
	_pivot = Node3D.new()
	_pivot.rotation.y = START_ANGLE
	add_child(_pivot)
	camera = Camera3D.new()
	camera.fov = 38
	_pivot.add_child(camera)
	camera.current = true
	var sun := DirectionalLight3D.new()
	sun.shadow_enabled = true
	sun.directional_shadow_mode = DirectionalLight3D.SHADOW_PARALLEL_2_SPLITS
	sun.directional_shadow_max_distance = 80.0
	add_child(sun)
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.fog_enabled = true # a borda da janela de terreno some no céu
	env.fog_mode = Environment.FOG_MODE_DEPTH
	env.fog_density = 1.0
	env.fog_sky_affect = 1.0 # céu e névoa da mesma cor: a borda não vira uma linha
	var world_env := WorldEnvironment.new()
	world_env.environment = env
	add_child(world_env)
	day = DayCycle.new()
	add_child(day)
	day.bind(sun, env, null)
	var layer := CanvasLayer.new()
	layer.layer = -1 # entre o 3D e a interface
	add_child(layer)
	veil = ColorRect.new()
	veil.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	veil.mouse_filter = Control.MOUSE_FILTER_IGNORE
	veil.modulate.a = 0.0
	layer.add_child(veil)
	day.hold(day.sunset - DUSK_HOURS)
	env.fog_light_color = env.background_color
	if FrameCost.unbounded_slices:
		_first()
		return
	# o título aparece já, sobre o céu; a vila entra no quadro seguinte (o 1º desenho dela compila os shaders do mundo)
	for _i in 2:
		await get_tree().process_frame
	_first()


## Os scripts que montam um lugar, lidos na primeira vez.
func _parts() -> GDScript:
	if _stage_gd == null:
		_stage_gd = load(STAGE)
	return _stage_gd


## A vila que vem com o jogo, se nada chegou antes dela.
func _first() -> void:
	if _home.is_empty():
		_home = _parts().Village.bundled()
	if stage == null and _next == null:
		_show(_home, _home_name)


func _process(delta: float) -> void:
	if spinning and _pivot != null:
		_pivot.rotate_y(ORBIT_SPEED * delta)
	if _next != null and _next.settled():
		_swap()


## A planta do Novo mundo (o mesmo mapa da prévia 2D).
func show_map(body: Dictionary) -> void:
	_show(_parts().Village.from_preview(body), "map")


## O lugar do título de novo (a planta sai).
func show_home() -> void:
	if _asked != _home_name:
		_show(_home, _home_name)


## A vila do mundo do Continuar: os retratos (corpos de `/visual/subscribe`) conferidos e lidos fora do quadro. false = não serviu
## (fora do contrato, sem prédio): o fundo de agora fica.
func show_world(world: Dictionary, city: Dictionary, trees: Dictionary, scale: Dictionary, validate := true) -> bool:
	var village = _parts().Village
	var shapes: Array = [ShapeValidator.load_shape("world-subscribe"), ShapeValidator.load_shape("city-subscribe")]
	var box: Array = [{}]
	var reads: Array = []
	for body in [world, city]:
		if not body.get("payload") is Dictionary:
			return false
		reads.append(village.WorldStore.new().prepare_snapshot(body))
	var work := func() -> void:
		for i in 2:
			if validate and shapes[i] != null and not ShapeValidator.validate([world, city][i], shapes[i], "$", SHAPE_SAMPLE).is_empty():
				return
		box[0] = village.from_engine([reads[0].call(), reads[1].call()], trees, scale)
	if FrameCost.unbounded_slices:
		work.call()
	else:
		_join()
		_task = WorkerThreadPool.add_task(work)
		var mine := _task
		while mine == _task and not WorkerThreadPool.is_task_completed(mine):
			await get_tree().process_frame
		if mine != _task:
			return false
		_join()
	LateFree.drop([world, city])
	var place: Dictionary = box[0]
	if place.is_empty() or place.buildings.is_empty():
		return false
	_home = place
	_home_name = "world"
	if _asked != "map": # a planta pedida enquanto o retrato vinha continua valendo
		_show(_home, _home_name)
	return true


func _join() -> void:
	if _task != -1:
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1


## Monta `place`. O primeiro lugar aparece enquanto monta (não há o que esconder); os seguintes esperam prontos atrás do véu.
func _show(place: Dictionary, name: String) -> void:
	if place.is_empty():
		return
	if _next != null:
		_next.queue_free()
		_next = null
	_use_scale(place.scale)
	var made: Node3D = _parts().new(place)
	add_child(made)
	_next = made
	_asked = name
	if stage == null or FrameCost.unbounded_slices:
		made.finish()
		_place()
	else:
		made.visible = false


func _swap() -> void:
	if _fade != null and _fade.is_running():
		return
	_fade = create_tween()
	_fade.tween_property(veil, "modulate:a", 1.0, VEIL_SECONDS)
	_fade.tween_callback(_place)
	_fade.tween_property(veil, "modulate:a", 0.0, VEIL_SECONDS)


## O lugar montado passa a ser o fundo: luz, névoa e câmera dele.
func _place() -> void:
	if _next == null:
		return
	if stage != null:
		stage.queue_free()
	stage = _next
	_next = null
	showing = _asked
	stage.visible = true
	map_size = stage.place.map_size
	var climate: Dictionary = stage.place.climate
	var weather: Dictionary = climate.get("weather", {})
	day.window_material = stage.buildings.window_material
	day.lamp_material = stage.buildings.lamp_material
	day.set_season(String(climate.get("season_key", "")))
	day.set_weather({"sunrise": weather.get("sunrise", -1.0), "sunset": weather.get("sunset", -1.0)}) # só a hora: o céu do título é limpo
	day.hold(day.sunset - DUSK_HOURS)
	var env := day.environment
	env.fog_light_color = env.background_color
	veil.color = env.background_color
	var reach: float = stage.place.reach
	_pivot.position = stage.focus()
	var village = _parts().Village
	var eye: Vector3 = village.eye(reach)
	camera.position = eye
	camera.look_at_from_position(_pivot.position + _pivot.basis * eye, _pivot.position + Vector3(0, 1.0, 0), Vector3.UP)
	env.fog_depth_begin = eye.length() + reach * 0.4
	env.fog_depth_end = eye.length() + village.HALF * 0.95


## As medidas do motor (andar, porta, árvore) valem para o desenho do fundo; ao sair, volta o que havia, se ninguém as trocou.
func _use_scale(scale: Dictionary) -> void:
	if scale.is_empty():
		return
	if _old_scale.is_empty():
		_old_scale = [{"cellMeters": Grid.cell_meters, "floorMeters": Grid.floor_meters, "doorMeters": Grid.door_meters,
			"doorWidthMeters": Grid.door_width_meters, "windowSillMeters": Grid.window_sill_meters, "windowMeters": Grid.window_meters,
			"trees": Grid.trees}, {}]
	Grid.use_scale(scale)
	_old_scale[1] = Grid.trees


func _exit_tree() -> void:
	_join()
	if not _old_scale.is_empty() and is_same(Grid.trees, _old_scale[1]):
		Grid.use_scale(_old_scale[0])
	_old_scale = []
