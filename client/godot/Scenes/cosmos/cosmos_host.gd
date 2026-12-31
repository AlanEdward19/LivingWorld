extends RefCounted
## #689: a cola entre a visão do cosmos e o jogo: relógio, luz do dia, mapa, cidades e a câmera do mapa. Só lê o jogo; o que muda (o 3D do
## mapa parado enquanto está coberto) é desfeito em `release_map`.

const Grid := preload("res://Scenes/grid.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const Tone := preload("res://Scenes/cosmos/cosmos_tone.gd")
const Quality := preload("res://Scenes/cosmos/cosmos_quality.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const Land := preload("res://Scenes/cosmos/cosmos_land.gd")
const LateFree := preload("res://Contract/late_free.gd")
const HOUR_MS := 3.6e6
const GROUND := 0.5 ## refletância de um chão comum: onde a luz do mapa é medida
const QUIET_AT := 0.08 ## nível em que a cidade já não se ouve (o mapa sai da tela junto)
const WATER := 4 ## a cor da água em TERRAIN_COLORS
const SHADOW := 120.0 ## alcance da sombra do sol no jogo (`app_ui.gd`)
const TOWN_NEAR := 6 ## a queda a até tantas células da beira de uma vila pequena ainda a tem à vista
const CROWN := Color(0.325, 0.55, 0.2475) ## a copa de verão (a média do sorteio de `scenery.gd`)

var app
var base_ms := NAN ## hora do universo quando ele foi lido, e o tique do jogo naquele momento
var base_tick := 0.0
var _title := "Mundo"
var set_hour := NAN ## só os passos de captura: segura a hora do mapa
var _held := false
var _painting := -1 ## a tarefa que pinta o chão (`paint_ground`)
var _zoom := 0.0 ## o zoom do mapa na hora em que a visão abriu: é para ele que se volta
var _help := true
var _covered := false
var _city := "" ## #1087: a cidade pedida durante a descida; vazio = nenhuma
var _called := false ## já houve uma nesta visão: o escopo de cidade é desta viagem, não de quem entrou por outro caminho
var _zoom_before := 0.0
var _tasks: Array[int] = []
var _voices := {} ## os sons da cidade -> volume que tinham na subida
var _city_sang := true


func _init(p_app) -> void:
	app = p_app


## A visão segue valendo? (mesma regra da porta)
func still_allowed() -> bool:
	return app.rig != null and app.rig.mode == app.rig.ISO and (app.store.kind == "World" or _called)


## `tick`: o do jogo no momento em que o servidor disse a hora. Quem reabre horas depois usa o par antigo, nunca a hora velha com o tique novo.
func start_clock(universe_ms: float, tick: float) -> void:
	base_ms = universe_ms
	base_tick = tick


## Hora do universo: a do motor na leitura, mais o que o relógio do jogo andou (interpolado) desde então.
func now_ms() -> float:
	var tick: float = app.day_cycle.sky_tick() # #1466: no tempo corrido os astros não giram vinte vezes por segundo
	return tick * HOUR_MS if is_nan(base_ms) else base_ms + (tick - base_tick) * HOUR_MS


func hour() -> float:
	return app.day_cycle.hour if is_nan(set_hour) else set_hour


func daylight() -> float:
	return app.day_cycle.daylight() if is_nan(set_hour) else clampf(1.0 - absf(set_hour - 12.0) / 8.0, 0.0, 1.0)


## A luz do chão do mapa e o que se vê além da borda dele: a cor de fundo do dia e em quantos metros ela toma o chão. Com o horizonte do #540 a névoa tem
## alcance próprio (`day_cycle._haze`); sem ele o fundo começa logo na borda.
func surroundings() -> Dictionary:
	var reach: Variant = app.day_cycle.get("_haze")
	var around: Environment = app._environment
	var sun: DirectionalLight3D = app._sun
	var falls: Color = sun.light_color.srgb_to_linear() * sun.light_energy * maxf(sun.basis.z.normalized().y, 0.0) if sun.visible else Color.BLACK
	var light: Color = falls + around.ambient_light_color.srgb_to_linear() * around.ambient_light_energy
	var lit := Tone.carried(light * GROUND, around)
	var climate: Dictionary = app.store.climate
	var leaf := Season.crown(CROWN, climate, 0.5)
	return {"haze": Tone.carried(around.background_color.srgb_to_linear(), around), "reach_m": (float(reach) if reach is float else 0.0) * Grid.cell_meters,
		"lit": Vector3(lit.r, lit.g, lit.b) / GROUND, "scene_light": Vector3(light.r, light.g, light.b), "snow": Season.snow_cover(climate), "crown": Vector3(leaf.r, leaf.g, leaf.b)}


## O chão do jogo além da borda, para o planeta continuar nele: os mesmos uniformes do terreno (cor da borda, média, estação), o tamanho das árvores,
## por onde os rios saem e até onde vai a lavoura. As cores vêm do horizonte do #540; sem ele, vale a média pintada (`paint_ground`).
func land() -> Dictionary:
	var out := {"cell_m": Grid.cell_meters, "farm_m": Land.farm_reach(app.store.cities)}
	out.merge(Land.trees())
	out.merge(Land.river_mouths(app.store.rivers, app.store.map_size, Grid.cell_meters))
	var sky: ShaderMaterial = app.sky_life.backdrop.material if app.sky_life != null else null
	if sky != null:
		for name_of in ["edge_colors", "average", "tint_scale", "tint_offset"]:
			var value: Variant = sky.get_shader_parameter(name_of)
			if value != null:
				out[name_of] = value
	return out


## O que a costura entre o mapa e o planeta precisa da cena 3D do jogo.
func stage() -> Dictionary:
	return {"environment": app._environment, "camera": app.rig.camera, "size": app.store.map_size, "cell_m": Grid.cell_meters, "labels": app.world_view, "climate": app.store.climate, "rivers": app.store.rivers, "sky": app.sky_life.backdrop if app.sky_life != null else null}


func muted() -> bool:
	return app.ambience != null and app.ambience.muted


func ui_theme() -> Theme:
	return app._ui.theme if app._ui != null else null


## #1376: a mão do zoom é a do mapa: um gesto só não atravessa duas escalas, venha de onde vier.
func zoom_feel() -> RefCounted:
	return app.rig.feel


## #1376: em que corpo o personagem está. O motor roda um mundo por vez e quem vive nele está no corpo dele; no dia em que o estado disser o
## corpo de cada pessoa (#1377), muda só aqui.
func stands_on(universe: Dictionary) -> Dictionary:
	return {"universe": universe.id, "system": universe.system, "body": universe.body}


## E em que corpo fica a casa dele.
func house_on(universe: Dictionary) -> Dictionary:
	return stands_on(universe)


## Há um personagem nas mãos do jogador, ou ele só observa?
func has_character() -> bool:
	return app.player_hud != null and app.player_hud.is_active


## Uma janela do jogo está aberta por cima?
func busy() -> bool:
	return app.modal != null and app.modal.active


func world_name() -> String:
	return _title


## O nome com que o mundo foi salvo (sem a data que o servidor põe quando ele nasce sem nome).
func learn_name() -> void:
	var list: Dictionary = await app.api.saved_worlds() if app.api != null else {}
	if not list.get("ok", false) or not list.body is Array:
		return
	for world in list.body:
		if world is Dictionary and world.get("isCurrent") == true:
			var name := str(world.get("name", "")).get_slice(" · ", 0).strip_edges()
			_title = name if name != "" else _title


func render_scale() -> float:
	return clampf(app.get_viewport().scaling_3d_scale, 0.25, 1.0)


## A janela de verdade, em pixels (a interface usa um tamanho lógico).
func pixels() -> Vector2:
	return Vector2(app.get_window().size)


## O que a placa gastou com a vista no último quadro medido (ms; 0 = não mede).
func gpu_ms(port: RID) -> float:
	return RenderingServer.viewport_get_measured_render_time_gpu(port)


## A altura visível do mapa inteiro (m) e a de agora: a subida começa na de agora.
func map_height() -> float:
	return app.rig.max_size * Grid.cell_meters


func view_height() -> float:
	return app.rig.zoom_size * Grid.cell_meters


## Nível de detalhe do espaço nas opções de vídeo.
func quality() -> int:
	return int(app.settings.space) if app.settings != null else Quality.HIGH


func _middle() -> Vector2:
	return Vector2(app.store.map_size) * 0.5


func map_camera() -> Dictionary:
	return {"yaw": app.rig.yaw, "offset": (Vector2(app.rig.target.x, app.rig.target.z) - _middle()) * Grid.cell_meters}


## #1181: Opções: efeitos sem clarão.
func calm() -> bool:
	return app.settings != null and app.settings.reduce_flash


## O mapa passa a ter esta célula no meio: é ali que a descida termina. Devolve o deslocamento, como `map_camera`.
func aim(cell: Vector2i) -> Vector2:
	app.rig.center_on(Grid.to_world(cell))
	return map_camera().offset


func cities() -> Array:
	var out: Array = []
	var middle := _middle()
	for id in app.store.cities:
		var c: Dictionary = app.store.cities[id]
		var box: Rect2i = c.bounds
		var at := (Vector2(box.position) + Vector2(box.size) * 0.5 - middle) * Grid.cell_meters
		out.append({"id": id, "name": c.name, "east": at.x, "south": at.y, "half": maxf(maxf(box.size.x, box.size.y) * 0.5 * Grid.cell_meters, 4.0), "people": float(c.get("population", 0))})
	return out


## Com o cosmos na frente, a câmera do mapa segue a mesma altura até ele sumir; coberto, o 3D dele não é desenhado nem processado.
func hold_map(u: float, height_m: float, covered: bool) -> void:
	if not _held:
		_held = true
		_zoom = app.rig.zoom_size
		_take_sound()
		app.rig.set_process(false)
		app.rig.set_process_unhandled_input(false)
		app.rig.let_go()
		if app.help_label != null: # a vista tem a própria linha de ajuda no mesmo lugar
			_help = app.help_label.visible
			app.help_label.visible = false
	if not covered:
		app.rig.frame_iso(maxf(height_m / Grid.cell_meters, 0.01))
		app._sun.directional_shadow_max_distance = SHADOW + app.rig.camera.position.z - app.rig.ISO_BACK # a sombra acompanha a câmera que recuou
		app.rig.zoom_size = clampf(app.rig.camera.size, app.rig.min_size, app.rig.max_size) # o detalhe do mapa segue a altura, como na roda
	_fade_city(0.0 if covered else 1.0 - smoothstep(0.0, QUIET_AT, u))
	if covered != _covered:
		_covered = covered
		app.get_viewport().disable_3d = covered
		_set_modes()


## #1087: a cidade de destino é pedida e montada enquanto o mapa está coberto. O jogador chega com ela pronta, e não num terreno vazio.
func call_city(id: String) -> void:
	_city = id
	_zoom_before = _zoom
	_called = true
	app.enter_scope("City", id) # sem await: com o servidor lento, quem espera é a câmera, no alto
	_set_modes()


## A viagem mudou de destino: o mapa volta a ser o do mundo.
func leave_city() -> void:
	_city = ""
	_zoom = _zoom_before
	app.enter_scope("World", "")
	_set_modes()


## O mapa do mundo já voltou, depois de `leave_city`?
func map_ready() -> bool:
	return app.store.kind == "World" and not app.world_view.staging


## O servidor não trouxe a cidade a tempo: quem joga fica sabendo. O aviso some sozinho quando ela chega (`session.on_snapshot`).
func city_late(name: String) -> void:
	app.banner.text = "%s está demorando a chegar do servidor. Você está no mapa do mundo; a cidade abre assim que vier." % (name if name != "" else "A cidade")
	app.banner.visible = true


## A cidade pedida está inteira na cena: camadas, casas, malhas e chão?
func city_ready(id: String) -> bool:
	var scene = app.world_view
	return app._city_drawn(id) and not scene.staging and scene.buildings.pending_count() == 0 and scene.buildings.batches.pending() == 0 and not scene.ground.drawing()


## #1104: a cidade de onde se subiu, se a câmera do mapa ainda está sobre ela; "" = quem sobe veio do mapa do mundo.
func town_left() -> String:
	var id: String = app.session.left_city if app.session != null else ""
	if id == "" or not app.store.cities.has(id):
		return ""
	var box: Rect2i = app.store.cities[id].bounds
	return id if box.size != Vector2i.ZERO and box.grow(maxi(maxi(box.size.x, box.size.y) / 2, TOWN_NEAR)).has_point(Grid.to_cell(app.rig.target)) else ""


## A cidade que se vê com esta célula no meio da tela, a mais perto; "" = nenhuma.
func town_by(cell: Vector2i) -> String:
	var best := ""
	var least := INF
	for id in app.store.cities:
		var box: Rect2i = app.store.cities[id].bounds
		var away := Vector2(cell - box.get_center()).length()
		if away < least and box.size != Vector2i.ZERO and box.grow(maxi(maxi(box.size.x, box.size.y) / 2, TOWN_NEAR)).has_point(cell):
			least = away
			best = String(id)
	return best


## Põe a câmera do mapa no enquadramento da cidade: é para ele que a descida vai. Com `spot` (#1181), a altura é a dela e o meio é essa célula.
func settle_city(spot := Vector2i(-1, -1)) -> void:
	app.rig.target = Grid.on_ground(app.city_center() if spot.x < 0 else Grid.flat(spot)) # #308: a cidade pode estar num patamar da serra
	app.rig._goal_active = false
	app.rig.set_zoom(app.rig._zoom_goal)
	_zoom = app.rig.zoom_size


## Coberto, o mapa para; menos a cena enquanto monta a cidade que vai aparecer.
func _set_modes() -> void:
	for layer in [app.world_view, app.sky_life, app.ambience]: # parado, o som da cidade também pausa onde estava
		if layer != null:
			layer.process_mode = Node.PROCESS_MODE_DISABLED if _covered and not (_city != "" and layer == app.world_view) else Node.PROCESS_MODE_INHERIT


func release_map() -> void:
	if _painting >= 0: # #1384: a vista fechou antes da pintura, e quem a esperava some com ela; largada, a tarefa derruba o jogo na saída
		LateFree.adopt(_painting)
		_painting = -1
	if not _held or not is_instance_valid(app) or app.rig == null:
		return
	_held = false
	_covered = false
	if app.is_inside_tree():
		app.get_viewport().disable_3d = false
	for layer in [app.world_view, app.sky_life, app.ambience]:
		if layer != null and is_instance_valid(layer):
			layer.process_mode = Node.PROCESS_MODE_INHERIT
	_give_sound_back()
	app.rig.set_process(true)
	app.rig.set_process_unhandled_input(true)
	app.rig.let_go() # o que foi solto lá em cima o mapa não viu
	if app.help_label != null:
		app.help_label.visible = _help
	app.rig.zoom_size = _zoom
	app.rig.frame_iso(_zoom)
	app._sun.directional_shadow_max_distance = SHADOW


## Vento, bichos, chuva e música da cidade somem na subida e voltam na descida: no espaço só se ouve o som da escala.
func _take_sound() -> void:
	if app.ambience == null:
		return
	_city_sang = app.ambience.is_processing()
	app.ambience.set_process(false) # ninguém mais mexe no volume enquanto a visão está aberta
	for voice: AudioStreamPlayer in app.ambience.find_children("*", "AudioStreamPlayer", true, false):
		_voices[voice] = voice.volume_db


func _fade_city(level: float) -> void:
	for voice: AudioStreamPlayer in _voices:
		voice.volume_db = maxf(_voices[voice] + linear_to_db(maxf(level, 0.0001)), -80.0)


func _give_sound_back() -> void:
	if app.ambience == null or not is_instance_valid(app.ambience):
		return
	for voice: AudioStreamPlayer in _voices:
		voice.volume_db = _voices[voice]
	_voices.clear()
	app.ambience.set_process(_city_sang)
	app.ambience.set_muted(app.ambience.muted) # o M apertado lá em cima vale aqui


## O mapa visto do alto, pintado fora do quadro: as cores do terreno do jogo na estação de agora e os rios, para o chão não trocar de cara na passagem.
func paint_ground(done: Callable) -> void:
	var size: Vector2i = app.store.map_size
	var terrain: Dictionary = app.store.terrain
	var rivers: Dictionary = app.store.rivers
	var climate: Dictionary = app.store.climate.duplicate(true)
	if size.x <= 0 or size.y <= 0 or terrain.is_empty():
		return
	var box: Array = [null, null, null]
	var task := WorkerThreadPool.add_task(func() -> void:
		var painted := paint(size, terrain, rivers, climate)
		box[0] = painted[0]
		box[1] = painted[1]
		box[2] = painted[2])
	_painting = task
	while _painting == task and not WorkerThreadPool.is_task_completed(task):
		await Engine.get_main_loop().process_frame
	if _painting != task:
		return # a vista fechou: `release_map` já entregou a tarefa
	_painting = -1
	WorkerThreadPool.wait_for_task_completion(task)
	var color: Color = box[1]
	var water: Color = box[2]
	done.call({"texture": ImageTexture.create_from_image(box[0]), "size": Vector2(size) * Grid.cell_meters, "color": Vector3(color.r, color.g, color.b), "water": Vector3(water.r, water.g, water.b)})


## [imagem com mipmaps, cor média, cor da água], nos números da paleta: o terreno do jogo os usa como refletância, sem converter.
static func paint(size: Vector2i, terrain: Dictionary, rivers: Dictionary, climate := {}) -> Array:
	var colors: Array[Color] = []
	for c in WorldView.TERRAIN_COLORS:
		colors.append(Season.ground(c, climate, false, colors.size() == WATER))
	var image := Image.create(size.x, size.y, false, Image.FORMAT_RGB8)
	image.fill(colors[0])
	for cell in terrain:
		if cell.x >= 0 and cell.y >= 0 and cell.x < size.x and cell.y < size.y:
			var base: Color = colors[int(terrain[cell]) % colors.size()]
			image.set_pixel(cell.x, cell.y, base * (0.94 + 0.12 * float(posmod(hash(cell), 97)) / 97.0))
	for cell in rivers:
		if cell is Vector2i and cell.x >= 0 and cell.y >= 0 and cell.x < size.x and cell.y < size.y:
			image.set_pixel(cell.x, cell.y, colors[WATER])
	var tiny: Image = image.duplicate()
	tiny.resize(1, 1, Image.INTERPOLATE_TRILINEAR)
	var side := Vector2i(clampi(size.x * 3, 16, Textures.MAP_SIDE), clampi(size.y * 3, 16, Textures.MAP_SIDE))
	image.resize(side.x, side.y, Image.INTERPOLATE_CUBIC)
	image.convert(Image.FORMAT_RGBA8)
	image.generate_mipmaps()
	return [image, tiny.get_pixel(0, 0), colors[WATER]]
