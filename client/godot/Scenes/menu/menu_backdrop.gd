extends Node3D
## Fundo vivo do menu (#575): um lugar do jogo com a arte do jogo, girando devagar no fim da tarde. Abre na vila que vem com o jogo
## (`menu_village.gd`); com mundo para continuar, vira a vila dele (`show_world`); no Novo mundo, a planta de `/worlds/preview`
## (`show_map`). Cada lugar é lido fora do quadro, montado escondido em partes (`menu_stage.gd`, os renderizadores do `world_view`) e trocado
## atrás de um véu da cor do céu, sem mexer em nada da interface. Sair do título nunca espera uma leitura: ela é cancelada. A luz é a do jogo (`day_cycle.gd`) presa numa hora antes do pôr do sol daquele dia.

const Village := preload("res://Scenes/menu/menu_village.gd")
const Stage := preload("res://Scenes/menu/menu_stage.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const ShapeValidator := preload("res://Contract/shape_validator.gd")
const LateFree := preload("res://Contract/late_free.gd")
const WorldStore := preload("res://Store/world_store.gd")

const ORBIT_SPEED := 0.03 ## radianos por segundo
const START_ANGLE := 0.9 ## de onde a câmera começa: o sol da tarde de lado, com sombra comprida
const DUSK_HOURS := 3.0 ## horas antes do pôr do sol em que a luz fica presa
const VEIL_SECONDS := 0.45 ## o véu fecha e abre neste tempo (cada)
const DRAW_SCALE := 0.85 ## o 3D do fundo sai um pouco menor que a tela: fica atrás do sombreado do menu, e a interface (2D) não muda
const STILL := "res://Scenes/menu/title_still.webp" ## a vila do título parada, no ângulo de partida (`tools/title_still.gd` a refaz)
const SHAPE_SAMPLE := 40 ## itens conferidos por lista do retrato (como o canal do jogo, por amostra)

var camera: Camera3D
var veil: ColorRect
var still: TextureRect ## a vila parada que cobre a montagem da primeira; some quando a viva abre
var day: DayCycle
var stage: Stage ## o lugar à vista
var map_size := Vector2i.ZERO ## tamanho do mapa à vista (testável)
var showing := "" ## "title" (a vila do jogo), "world" (o mundo do Continuar) ou "map" (a planta)
var spinning := true
var _pivot: Node3D
var _frames := 0
var _next: Stage ## o lugar que ainda monta, escondido
var _asked := "" ## o último lugar pedido (à vista ou ainda montando)
var _home: Dictionary = {} ## o lugar do título (a vila do jogo ou o mundo do Continuar): a volta da planta o mostra de novo
var _home_name := "title"
var _jobs := {} ## origem ("title", "world", "map") -> {task, stop}: a leitura em segundo plano de cada uma
var _old_scale: Array = []
var _full_scale := 1.0 ## a escala 3D do jogador (Opções), que volta ao sair
var _screen: Viewport


func _ready() -> void:
	_screen = get_viewport()
	_full_scale = _screen.scaling_3d_scale
	_screen.scaling_3d_scale = _full_scale * DRAW_SCALE
	_pivot = Node3D.new()
	_pivot.rotation.y = START_ANGLE
	add_child(_pivot)
	camera = Camera3D.new()
	camera.fov = 38
	_pivot.add_child(camera)
	camera.current = true
	var sun := DirectionalLight3D.new()
	sun.shadow_enabled = true
	sun.directional_shadow_mode = DirectionalLight3D.SHADOW_ORTHOGONAL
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
	layer.add_child(veil)
	day.hold(day.sunset - DUSK_HOURS)
	env.adjustment_enabled = false # a gradação leve do jogo some atrás do sombreado do menu, e custa uma passada de tela
	env.fog_light_color = env.background_color
	veil.color = env.background_color # fechado até o primeiro lugar entrar
	var picture := Image.new()
	if picture.load_webp_from_buffer(FileAccess.get_file_as_bytes(STILL)) == OK:
		still = TextureRect.new()
		still.texture = ImageTexture.create_from_image(picture)
		still.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
		still.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED # mais larga que a tela: a altura bate com a da câmera, sobra dos lados
		still.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
		still.mouse_filter = Control.MOUSE_FILTER_IGNORE
		layer.add_child(still)
	if FrameCost.unbounded_slices:
		_first()


## A vila que vem com o jogo, se nada chegou antes dela.
func _first() -> void:
	var place: Dictionary = await _work("title", func(_stop: Array) -> Dictionary: return Village.bundled())
	if _home.is_empty() and not place.is_empty():
		_home = place
		if _asked == "":
			_show(_home, _home_name)


func _process(delta: float) -> void:
	_frames += 1
	if _frames == 2: # o título aparece já, sobre o céu; a vila monta depois
		_first()
	if spinning and (still == null or still.modulate.a < 1.0): # parada enquanto a imagem parada a cobre: as duas casam
		_pivot.rotate_y(ORBIT_SPEED * delta)
	_step_veil(delta)


## O véu fecha quando há um lugar pronto para entrar e só abre com o lugar à vista inteiro. Sem `Tween`: um pedido novo no meio da troca
## só muda o alvo (o véu volta de onde está) e nunca entra um lugar pela metade.
func _step_veil(delta: float) -> void:
	var ready := _next != null and _next.settled()
	if ready and veil.modulate.a >= 1.0:
		_place()
		while still == null and not stage.reveal(): # os shaders já existem desde a primeira vila: o véu fica fechado um quadro só
			pass
		return
	if stage == null or (veil.modulate.a >= 1.0 and not stage.reveal()):
		return # nada para mostrar ainda, ou uma parte por quadro: o 1º desenho de cada uma compila os shaders dela
	var pace := minf(delta, 0.1) / VEIL_SECONDS
	if still != null: # o primeiro lugar abre da imagem parada, sem passar pelo céu
		veil.modulate.a = 0.0
		still.modulate.a -= pace
		if still.modulate.a <= 0.0:
			_drop_still()
		return
	veil.modulate.a = move_toward(veil.modulate.a, 1.0 if ready else 0.0, pace)


func _drop_still() -> void:
	if still != null:
		still.queue_free()
		still = null


## A planta do Novo mundo (o mesmo mapa da prévia 2D).
func show_map(body: Dictionary) -> void:
	_asked = "map"
	var place: Dictionary = await _work("map", func(_stop: Array) -> Dictionary: return Village.from_preview(body))
	if not place.is_empty() and _asked == "map":
		_show(place, "map")


## O lugar do título de novo (a planta sai, mesmo a que ainda monta).
func show_home() -> void:
	_cancel("map")
	if _asked == _home_name:
		return
	if stage != null and is_same(stage.place, _home): # a planta nem chegou a entrar: nada a refazer
		_drop_next()
		_asked = _home_name
	elif _home.is_empty():
		_asked = ""
		if not _jobs.has("title"):
			_first()
	else:
		_show(_home, _home_name)


## A vila do mundo do Continuar: os retratos (corpos de `/visual/subscribe`) conferidos e lidos fora do quadro. false = não serviu
## (fora do contrato, sem prédio, cancelado): o fundo de agora fica. Só lê os retratos (o do mundo pode seguir para o jogo).
func show_world(world: Dictionary, city: Dictionary, trees: Dictionary, scale: Dictionary, validate := true) -> bool:
	var shapes: Array = [ShapeValidator.load_shape("world-subscribe"), ShapeValidator.load_shape("city-subscribe")]
	var bodies: Array = [world, city]
	var reads: Array = []
	for body in bodies:
		if not body.get("payload") is Dictionary:
			return false
		reads.append(WorldStore.new().prepare_snapshot(body))
	var place: Dictionary = await _work("world", func(stop: Array) -> Dictionary:
		var drafts: Array = []
		for i in 2:
			if stop[0] or (validate and shapes[i] != null and not ShapeValidator.validate(bodies[i], shapes[i], "$", SHAPE_SAMPLE).is_empty()):
				return {}
			drafts.append(reads[i].call())
		return {} if stop[0] else Village.from_engine(drafts, trees, scale))
	LateFree.drop([world, city])
	if place.is_empty() or place.buildings.is_empty():
		return false
	_home = place
	_home_name = "world"
	if _asked != "map": # a planta pedida enquanto o retrato vinha continua valendo
		_show(_home, _home_name)
	return true


## Roda `make(stop)` numa tarefa em segundo plano e devolve o lugar; {} se outro pedido da mesma origem, ou a saída do título, o cancelou.
func _work(origin: String, make: Callable) -> Dictionary:
	_cancel(origin)
	var stop: Array = [false]
	if FrameCost.unbounded_slices:
		return make.call(stop)
	var box: Array = [{}]
	var task := WorkerThreadPool.add_task(func() -> void: box[0] = make.call(stop))
	_jobs[origin] = {"task": task, "stop": stop}
	while not stop[0] and not WorkerThreadPool.is_task_completed(task):
		await get_tree().process_frame
	if stop[0]:
		return {} # quem cancelou já entregou a tarefa ao `LateFree`
	_jobs.erase(origin)
	WorkerThreadPool.wait_for_task_completion(task)
	return box[0]


## Desiste da leitura sem esperar por ela: a tarefa vê o aviso entre uma etapa e outra e o `LateFree` a recolhe quando acabar.
func _cancel(origin: String) -> void:
	if _jobs.has(origin):
		_jobs[origin].stop[0] = true
		LateFree.adopt(_jobs[origin].task)
		_jobs.erase(origin)


## O jogador escolheu um mundo: nada mais do fundo é lido nem montado.
func cancel_all() -> void:
	for origin in _jobs.keys():
		_cancel(origin)
	_drop_next()
	_asked = showing # de volta ao título (a entrada falhou), `show_home` monta o que faltar


func _drop_next() -> void:
	if _next != null:
		_next.queue_free()
		_next = null


## Monta `place` escondido; `_step_veil` o põe à vista quando está pronto.
func _show(place: Dictionary, name: String) -> void:
	if place.is_empty():
		return
	_drop_next()
	_use_scale(place.scale)
	_next = Stage.new(place)
	_next.visible = false
	add_child(_next)
	_asked = name
	if FrameCost.unbounded_slices:
		_next.finish()
		_place()
		while not stage.reveal():
			pass
		veil.modulate.a = 0.0
		_drop_still()


## O lugar montado passa a ser o fundo: luz, névoa e câmera dele.
func _place() -> void:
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
	var eye := Village.eye(reach)
	camera.position = eye
	camera.look_at_from_position(_pivot.position + _pivot.basis * eye, _pivot.position + Vector3(0, 1.0, 0), Vector3.UP)
	env.fog_depth_begin = eye.length() + reach * 0.4
	env.fog_depth_end = eye.length() + Village.HALF * 0.95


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
	cancel_all()
	if is_equal_approx(_screen.scaling_3d_scale, _full_scale * DRAW_SCALE): # as Opções abertas no título podem ter trocado
		_screen.scaling_3d_scale = _full_scale
	if not _old_scale.is_empty() and is_same(Grid.trees, _old_scale[1]):
		Grid.use_scale(_old_scale[0])
	_old_scale = []
