extends Node3D
## Fundo vivo do menu (#575): um lugar do jogo com a arte do jogo, no pôr do sol, com a câmera passando devagar. Abre na vila que vem com o jogo
## (`menu_village.gd`); com mundo para continuar, vira a vila dele (`show_world`); no Novo mundo, a planta de `/worlds/preview`
## (`show_map`). Cada lugar é lido fora do quadro, montado escondido em partes (`menu_stage.gd`, os renderizadores do `world_view`) e trocado
## atrás de um véu da cor do céu, sem mexer em nada da interface. Sair do título nunca espera uma leitura: ela é cancelada. A luz e o céu são os
## do jogo (`day_cycle.gd`, `sky_backdrop.gd`), presos no fim da tarde daquele dia, com a cor escolhida (`_sunset`).

const DayCycle := preload("res://Scenes/day_cycle.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const Grid := preload("res://Scenes/grid.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const LateFree := preload("res://Contract/late_free.gd")
const WarmReader := preload("res://Scenes/menu/warm_reader.gd")

signal _frame() ## o quadro deste fundo: quem espera por ele não acorda num fundo que já saiu
## #546: o que monta um lugar (os renderizadores do jogo, ~10 mil linhas) é lido em segundo plano, atrás da imagem parada: a partida até o
## título não espera por ele (`test_boot_start_546` percorre os `preload`).
const STAGE := "res://Scenes/menu/menu_stage.gd"
const SWAY_SECONDS := 84.0 ## uma ida e volta da câmera
const LOOK_AT := 4.6 ## altura (unidades) do ponto que a câmera olha: o horizonte fica no terço de cima
const HORIZON := Color("dd8d62")
const MIST_COLOR := Color("a3717a")
const SUN_HIGH := 0.13 ## altura do sol (radianos)
const MIST := 0.72 ## quanto a névoa do fundo toma a mata mais longe
const VEIL_SECONDS := 0.45 ## o véu fecha e abre neste tempo (cada)
const DRAW_SCALE := 0.85 ## o 3D do fundo sai um pouco menor que a tela: fica atrás do sombreado do menu, e a interface (2D) não muda
const STILL := "res://Scenes/menu/title_still.webp" ## a vila do título parada, no ângulo de partida (`tools/title_still.gd` a refaz)
const SHAPE_SAMPLE := 40 ## itens conferidos por lista do retrato (como o canal do jogo, por amostra)

var camera: Camera3D
var veil: ColorRect
var still: TextureRect ## a vila parada que cobre a montagem da primeira; some quando a viva abre
var day: DayCycle
var stage ## menu_stage.gd: o lugar à vista
var map_size := Vector2i.ZERO ## tamanho do mapa à vista (testável)
var showing := "" ## "title" (a vila do jogo), "world" (o mundo do Continuar) ou "map" (a planta)
var spinning := true
var settings ## GameSettings do menu: a escala 3D do jogador, que o fundo multiplica e devolve
var sky ## o céu e o horizonte do jogo (`render/sky_backdrop.gd`), criado com o primeiro lugar
var _stage_gd: GDScript
var _pivot: Node3D
var _swing := 0.0 ## segundos de câmera andando
var _frames := 0
var _next ## o lugar que ainda monta, escondido
var _asked := "" ## o último lugar pedido (à vista ou ainda montando)
var _home: Dictionary = {} ## o lugar do título (a vila do jogo ou o mundo do Continuar): a volta da planta o mostra de novo
var _home_name := "title"
var _jobs := {} ## origem ("title", "world", "map") -> {task, stop}: a leitura em segundo plano de cada uma
var _old_scale: Array = []
var _old_era := ""
var _screen: Viewport


func _ready() -> void:
	_screen = get_viewport()
	if settings == null: # sem menu (testes, `tools/title_still.gd`)
		settings = GameSettings.new()
		settings.render_scale = _screen.scaling_3d_scale
	settings.scene_scale = DRAW_SCALE
	settings.apply_render_scale(_screen)
	_pivot = Node3D.new()
	add_child(_pivot)
	camera = Camera3D.new()
	camera.fov = 38
	_pivot.add_child(camera)
	camera.current = true
	var sun := DirectionalLight3D.new()
	sun.shadow_enabled = false # o sol entra rasante por trás das casas: a sombra só apagava o chão, e custava um quinto do quadro
	sun.set_meta(GameSettings.NO_SHADOW_META, true)
	add_child(sun)
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.fog_enabled = true # a borda da janela de terreno some no céu
	env.fog_mode = Environment.FOG_MODE_DEPTH
	env.fog_density = MIST
	env.fog_height = Grid.units(2.2) # a névoa da tarde, rente ao chão
	env.fog_height_density = 0.12
	var world_env := WorldEnvironment.new()
	world_env.environment = env
	add_child(world_env)
	day = DayCycle.new()
	add_child(day)
	day.bind(sun, env, null)
	DayCycle.SkyLight.Levels.watch(_on_level) # depois do `bind`: a luz do dia se refaz primeiro, e o pôr do sol volta por cima
	var layer := CanvasLayer.new()
	layer.layer = -1 # entre o 3D e a interface
	add_child(layer)
	veil = ColorRect.new()
	veil.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	veil.mouse_filter = Control.MOUSE_FILTER_IGNORE
	layer.add_child(veil)
	day.hold(day.sunset - 1.2) # o véu, antes de haver lugar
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


## Os scripts que montam um lugar, já (testes, ou quem não pode esperar).
func _parts() -> GDScript:
	if _stage_gd == null:
		_stage_gd = load(STAGE)
	return _stage_gd


## Espera os scripts sem prender o quadro.
func read_parts() -> void:
	if _stage_gd == null and not FrameCost.unbounded_slices and not ResourceLoader.has_cached(STAGE):
		WarmReader.want(WarmReader.STAGE)
		while _stage_gd == null and WarmReader.pending(STAGE):
			await _frame
	_parts()


## A vila que vem com o jogo, se nada chegou antes dela.
func _first() -> void:
	await read_parts()
	var village = _parts().Village
	var place: Dictionary = await _work("title", func(_stop: Array) -> Dictionary: return village.bundled())
	if _home.is_empty() and not place.is_empty():
		_home = place
		if _asked == "":
			_show(_home, _home_name)


func _process(delta: float) -> void:
	_frame.emit()
	_frames += 1
	if _frames == 2: # o título aparece já, sobre o céu; a vila monta depois
		_first()
	if spinning and (still == null or still.modulate.a < 1.0): # parada enquanto a imagem parada a cobre: as duas casam
		_swing += delta
		_aim()
	_step_veil(delta)


## A câmera no ponto da volta em que está.
func _aim() -> void:
	if stage != null:
		_pivot.rotation.y = stage.place.angle + _parts().Village.SWAY * sin(_swing * TAU / SWAY_SECONDS)


## O véu fecha quando há um lugar pronto para entrar e só abre com o lugar à vista inteiro. Sem `Tween`: um pedido novo no meio da troca
## só muda o alvo (o véu volta de onde está) e nunca entra um lugar pela metade.
func _step_veil(delta: float) -> void:
	var ready: bool = _next != null and _next.settled()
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
func show_map(body: Dictionary, wardrobe := "") -> void:
	_asked = "map"
	await read_parts()
	if _asked != "map":
		return
	var village = _parts().Village
	var place: Dictionary = await _work("map", func(_stop: Array) -> Dictionary: return village.from_preview(body))
	if not place.is_empty() and _asked == "map":
		place["wardrobe"] = wardrobe
		_show(place, "map")


## O lugar do título de novo (a planta sai, mesmo a que ainda monta).
func show_home() -> void:
	_cancel("map")
	if _asked == _home_name:
		return
	if stage != null and is_same(stage.place, _home): # a planta nem chegou a entrar: nada a refazer
		_drop_next()
		_use_rules(_home)
		_asked = _home_name
	elif _home.is_empty():
		_asked = ""
		if not _jobs.has("title"):
			_first()
	else:
		_show(_home, _home_name)


## A vila do mundo do Continuar: os retratos (corpos de `/visual/subscribe`) conferidos e lidos fora do quadro. false = não serviu
## (fora do contrato, sem prédio, cancelado): o fundo de agora fica. Só lê os retratos (o do mundo pode seguir para o jogo).
func show_world(world: Dictionary, city: Dictionary, trees: Dictionary, scale: Dictionary, validate := true, wardrobe := "") -> bool:
	await read_parts()
	var parts := _parts()
	var checker = parts.ShapeValidator
	var village = parts.Village
	var shapes: Array = [checker.load_shape("world-subscribe"), checker.load_shape("city-subscribe")]
	var bodies: Array = [world, city]
	var reads: Array = []
	for body in bodies:
		if not body.get("payload") is Dictionary:
			return false
		reads.append(parts.WorldStore.new().prepare_snapshot(body))
	var place: Dictionary = await _work("world", func(stop: Array) -> Dictionary:
		var drafts: Array = []
		for i in 2:
			if stop[0] or (validate and shapes[i] != null and not checker.validate(bodies[i], shapes[i], "$", SHAPE_SAMPLE).is_empty()):
				return {}
			drafts.append(reads[i].call())
		return {} if stop[0] else village.from_engine(drafts, trees, scale))
	LateFree.drop([world, city])
	if place.is_empty() or place.buildings.is_empty():
		return false
	place["wardrobe"] = wardrobe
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
		await _frame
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
	_use_rules(place)
	_next = _parts().new(place)
	_next.visible = false
	_next.lens = camera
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
	var village = _parts().Village
	var weather: Dictionary = climate.get("weather", {})
	day.window_material = stage.buildings.window_material
	day.lamp_material = stage.buildings.lamp_material
	day.set_season(String(climate.get("season_key", "")))
	day.set_weather({"sunrise": weather.get("sunrise", -1.0), "sunset": weather.get("sunset", -1.0)}) # só a hora: o céu do título é limpo
	day.lamp_glow = stage.buildings.glow
	if sky == null:
		sky = _parts().SkyBackdrop.new()
		add_child(sky)
		day.backdrop = sky
		# o céu é um desenho no fundo de tudo, com a névoa dele. Com fundo de cor e névoa ligada o motor pinta por cima; ele cobre a tela toda
		day.environment.background_mode = Environment.BG_KEEP
	if not stage.land.is_empty():
		sky.set_land(stage.land[0], stage.land[1])
	if not stage.season.is_empty():
		sky.set_season(stage.season[0], stage.season[1])
	day.hold(village.dusk(climate))
	_sunset()
	var env := day.environment
	var reach: float = stage.place.reach
	_swing = 0.0
	_aim()
	_pivot.position = stage.focus()
	var eye: Vector3 = village.eye(reach)
	camera.position = eye
	camera.look_at_from_position(_pivot.position + _pivot.basis * eye, _pivot.position + Vector3(0, LOOK_AT, 0), Vector3.UP)
	env.fog_depth_begin = eye.length()
	env.fog_depth_end = eye.length() + village.HALF * 1.1


## #1320: uma opção de luz trocada na tela de título refaz a luz da hora (`day_cycle`); a cena escolhida continua valendo.
func _on_level(key: String) -> void:
	if key in ["grade", "sky_light"] and sky != null and stage != null:
		_sunset()


## O pôr do sol do título, por cima da luz daquela hora (`day_cycle.gd`): é uma cena só, sempre a mesma, então a cor é escolhida e não
## calculada. O sol entra na vista à direita dos botões; o horizonte e a névoa ficam da cor dele, o alto do céu e a sombra, azuis.
func _sunset() -> void:
	var env := day.environment
	var sun := day.sun
	sun.rotation = Vector3(-SUN_HIGH, stage.place.angle + PI - _parts().Village.SUN_SIDE, 0.0)
	sun.light_color = Color(1.0, 0.66, 0.38)
	sun.light_energy = 1.25
	env.background_color = HORIZON
	env.ambient_light_color = Color(0.56, 0.56, 0.78)
	env.ambient_light_energy = 0.55
	env.tonemap_exposure = 0.8
	env.fog_light_color = MIST_COLOR
	env.fog_sun_scatter = 0.12
	veil.color = MIST_COLOR
	sky.apply({"horizon": HORIZON, "zenith": Color("2f4577"), "glow": Color(0.85, 0.36, 0.12), "cloud_color": Color("8d5c74"), "cover": 0.5,
		"star_dir": sun.basis.z.normalized(), "moon": 0.0, "stars": 0.0, "haze_reach": 30.0, "ground_light": Vector3(0.33, 0.23, 0.37)})


## As medidas do motor (andar, porta, árvore) e a época (roupa e forma das casas, `Presentation.Wardrobe` do período) do lugar valem
## para o desenho do fundo; ao sair, volta o que havia, se o mundo aberto não as trocou.
func _use_rules(place: Dictionary) -> void:
	var look = _parts().NpcLook
	if _old_scale.is_empty():
		_old_era = look.era
		_old_scale = [{"cellMeters": Grid.cell_meters, "floorMeters": Grid.floor_meters, "doorMeters": Grid.door_meters,
			"doorWidthMeters": Grid.door_width_meters, "windowSillMeters": Grid.window_sill_meters, "windowMeters": Grid.window_meters,
			"trees": Grid.trees}, {}]
	Grid.use_scale(place.scale)
	look.set_era(look.era_for(String(place.get("wardrobe", ""))))
	_old_scale[1] = Grid.trees


func _exit_tree() -> void:
	cancel_all()
	settings.scene_scale = 1.0 # a escala que o jogador escolheu, também a trocada nas Opções com o título aberto
	settings.apply_render_scale(_screen)
	if not _old_scale.is_empty() and is_same(Grid.trees, _old_scale[1]):
		Grid.use_scale(_old_scale[0])
		_parts().NpcLook.set_era(_old_era)
	_old_scale = []
