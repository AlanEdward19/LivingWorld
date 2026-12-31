extends Node
## #689: a visão do cosmos. Nasce quando a câmera do mapa passa do limite do zoom e morre quando volta: na cidade não existe nó nenhum
## daqui. Tem mundo 3D próprio (SubViewport), então a luz, o ambiente e as malhas do jogo não mudam; por cima do mapa, atrás da interface.
## Na passagem as duas vistas têm o mesmo enquadramento e se cruzam; depois disso o 3D do mapa para de ser desenhado.

signal closed
signal arrived_city(id: String) ## a viagem a uma cidade chegou ao mapa
signal universe_chosen(id: String) ## o jogador escolheu um universo no Multiverso (a entrada da #695)

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const CosmosCamera := preload("res://Scenes/cosmos/cosmos_camera.gd")
const Bodies := preload("res://Scenes/cosmos/cosmos_bodies.gd")
const Orbits := preload("res://Scenes/cosmos/cosmos_orbits.gd")
const Heavens := preload("res://Scenes/cosmos/cosmos_heavens.gd")
const Tone := preload("res://Scenes/cosmos/cosmos_tone.gd")
const Multiverse := preload("res://Scenes/cosmos/cosmos_multiverse.gd")
const Lights := preload("res://Scenes/cosmos/cosmos_lights.gd")
const Craft := preload("res://Scenes/cosmos/cosmos_craft.gd")
const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const Quality := preload("res://Scenes/cosmos/cosmos_quality.gd")
const IMAGE_META := "lw_space_image"
const Sharpness := preload("res://Scenes/cosmos/cosmos_sharpness.gd")
const Ground := preload("res://Scenes/cosmos/cosmos_ground.gd")
const Warm := preload("res://Scenes/cosmos/cosmos_warm.gd")
const Names := preload("res://Scenes/cosmos/cosmos_names.gd")
const Hud := preload("res://Scenes/cosmos/cosmos_hud.gd")
const Feel := preload("res://Scenes/zoom_feel.gd")
const Sound := preload("res://Scenes/cosmos/cosmos_sound.gd")

const HANDOVER := 0.14 ## nível em que o 3D do mapa já deu lugar à foto dele no chão do planeta
const HANDOVER_FROM := 0.07 ## e em que a troca começa; antes disso o planeta é o fundo do mapa
const CITY_FROM := 1.6 ## #1087: abaixo deste nível, a caminho de casa, a cidade de destino é pedida
const CITY_HOLD := 0.17 ## e a câmera não desce daqui (uns 3 km, a vila é um ponto) enquanto ela não está montada
const CITY_PATIENCE_S := 12.0 ## servidor que não responde: depois disto a viagem termina no mapa, como antes
const CITY_SAY_S := 1.0
const REFRESH_EVERY_S := 30.0 ## o servidor é relido com a vista aberta
const WARM_FRAMES := 3 ## quadros desenhados por baixo do mapa, para a placa compilar os shaders antes da passagem
const FALL_WAIT_S := 20.0 ## quanto se espera o motor dizer onde a nave seguida caiu, e de quanto em quanto se pergunta
const FALL_ASK_S := 1.5
const PICK_PX := 26.0
const DRAG_PX := 5.0
const TURN_SPEED := 0.005
const PAD_TURN := 1.4 ## rad/s com o direcional do controle no fundo
const FAR_FROM_HERE := 1.35 ## acima deste nível já não se está diante de um planeta
const PULL_FROM := 0.62 ## #1376: daqui para cima o globo cabe na tela, e a roda o vira para o ponteiro

var data ## CosmosData
var host ## CosmosHost: a cola com o jogo (relógio, mapa, cidades); os testes põem um de mentira
var model
var camera
var bodies
var orbits
var heavens
var multiverse
var lights
var craft: Craft = null ## #1181: só existe com uma nave a caminho
var spot := Vector2i(-1, -1) ## a célula da queda em que a descida termina: vale mais que o meio da cidade
var tracking := {} ## a nave que a câmera segue, como foi lida por último
var _falling := 0.0 ## segundos desde que a nave seguida chegou
var sharpness := Sharpness.new()
var ground ## CosmosGround: a costura com o mapa
var hud
var sound
var clock := 0.0
var now_ms := 0.0
var hour := 12.0
var hovered := {}
var to_city := "" ## cidade em que a viagem para casa termina
var home_town := "" ## #1104: a cidade de onde se subiu: Casa, Esc e a roda até o fim voltam a ela; "" = ao mapa do mundo
var _asked := "" ## #1087: a cidade já pedida para esta descida
var _arrival := 0 ## 0 = esperando a cidade, 1 = montada, a foto dela sai, 2 = pode descer
var _waited := 0.0
var _home_due := false ## #1104: pediu a volta para casa com o mapa ainda voltando: ela começa assim que ele chega
var _returning := false ## desistiu da cidade: o mapa do mundo ainda está voltando
var _map_low := 0.0 ## onde a descida acabava antes de a cidade ser o destino
var cover := 0.0 ## 0..1: quanto do mapa está coberto

var _port: SubViewport
var _screen: TextureRect
var _layer: CanvasLayer
var _eye: Camera3D
var _press := Vector2.INF
var _dragged := false
var _since_read := 0.0
var _drawn := 0
var _quality := -1
var _noise_task := -1
var _noise_box: Array = [null]
var ready_to_show := false
var _todo: Array[Callable] = [] ## a montagem, um passo por quadro
var _booth: SubViewport = null ## onde os shaders que faltam são aquecidos


func setup(p_data, p_host) -> void:
	data = p_data
	host = p_host
	model = Model.new(data)
	model.map_height = host.map_height()
	model.anchor(data.universe.id, data.universe.system, data.universe.body)
	model.find_site(host.now_ms(), host.hour())
	camera = CosmosCamera.new(model)
	var from: Dictionary = host.map_camera()
	camera.map_yaw = from.yaw
	camera.map_offset = from.offset
	home_town = host.town_left()
	camera.start_at(host.view_height())
	camera.place(host.now_ms(), host.hour())
	host.hold_map(camera.level, camera.height, false) # daqui em diante só a vista mexe na câmera: o giro lido acima vale até o fim
	camera.need_system = func(id: String) -> void: _fetch_system(id)


func _ready() -> void:
	_noise_task = WorkerThreadPool.add_task(func() -> void: _noise_box[0] = Textures.noise_slices())
	_layer = CanvasLayer.new()
	_layer.layer = 3
	add_child(_layer)
	_port = SubViewport.new()
	_port.own_world_3d = true
	_port.handle_input_locally = false
	_port.gui_disable_input = true
	_port.render_target_update_mode = SubViewport.UPDATE_DISABLED
	_port.positional_shadow_atlas_size = 0
	_port.msaa_3d = Viewport.MSAA_DISABLED
	add_child(_port)
	RenderingServer.viewport_set_measure_render_time(_port.get_viewport_rid(), true)
	_screen = TextureRect.new()
	_screen.set_anchors_preset(Control.PRESET_FULL_RECT)
	_screen.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_screen.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	_screen.stretch_mode = TextureRect.STRETCH_SCALE
	_screen.texture = _port.get_texture()
	_screen.modulate.a = 0.0
	_layer.add_child(_screen)
	hud = Hud.new()
	hud.view = self
	_layer.add_child(hud)
	sound = Sound.new()
	add_child(sound)
	_eye = Camera3D.new()
	_eye.near = 0.01
	_eye.far = 200000.0
	_port.add_child(_eye)
	var world := WorldEnvironment.new()
	world.environment = Tone.environment()
	_port.add_child(world)


## O ruído fica pronto fora do quadro; só então as camadas nascem (escondidas), uma por quadro, depois dos shaders que o aquecimento da
## tela de entrada ainda deva.
func _plan() -> void:
	WorkerThreadPool.wait_for_task_completion(_noise_task)
	_noise_task = -1
	if not Warm.missing().is_empty():
		_booth = Warm.stage()
		add_child(_booth)
		for shader in Warm.missing():
			_todo.append(func() -> void: Warm.show(_booth, shader))
		_todo.append(func() -> void: _booth.queue_free())
	_todo.append(func() -> void:
		var noise := Textures.noise_texture(_noise_box[0])
		_noise_box[0] = null
		heavens = Heavens.new()
		bodies = Bodies.new()
		orbits = Orbits.new()
		multiverse = Multiverse.new()
		lights = Lights.new()
		for layer in [heavens, bodies, orbits, multiverse, lights]:
			layer.noise = noise
			_port.add_child(layer))
	_todo.append(func() -> void: heavens.build(data))
	_todo.append(func() -> void:
		bodies.data = data
		bodies.sky = heavens.sky_view.get_texture()
		bodies.warm(model))
	_todo.append(func() -> void:
		multiverse.build(data, heavens.disk_view.get_texture())
		lights.build())
	_todo.append(func() -> void:
		ground = Ground.new()
		add_child(ground)
		ground.setup(host.stage(), _port.get_texture()))
	_todo.append(func() -> void: host.paint_ground(_on_ground))
	_todo.append(func() -> void:
		ready_to_show = true
		data.changed.connect(_on_data)
		data.home_site = model.site()
		data.load_rest(host.now_ms())
		_on_data("crafts")
		_on_data("universes")) # reabrindo, o que foi lido da outra vez já está aqui


func _on_ground(painted: Dictionary) -> void:
	if bodies == null:
		return
	painted["rect"] = Vector4(-painted.size.x * 0.5, -painted.size.y * 0.5, painted.size.x, painted.size.y) / model.body(data.universe.body).radius
	bodies.ground.merge(painted, true)


func _on_data(what: String) -> void:
	if what == "crafts":
		_on_crafts()
	if what in ["universes", "incursions"]:
		model.relayout()
		lights.contacts = []
		for i in data.incursions:
			if i.a == data.universe.id or i.b == data.universe.id:
				lights.contacts.append_array(i.contact)


func _on_crafts() -> void:
	if data.crafts.is_empty() and craft != null:
		craft.queue_free()
		craft = null
	elif not data.crafts.is_empty() and craft == null:
		craft = Craft.new()
		craft.noise = heavens.noise
		_port.add_child(craft)
	if not tracking.is_empty():
		var now := craft_of(tracking.id)
		if not now.is_empty():
			tracking = now
		elif tracking.status == "underway":
			tracking["gone"] = true # caiu, ou se perdeu: `_track` descobre
		else:
			release_craft()
	hud.crafts_changed()


func craft_of(id: String) -> Dictionary:
	for c in data.crafts:
		if c.id == id:
			return c
	return {}


## A câmera passa a seguir a nave: enquadra os dois, ela e o mundo, e desce com ela.
func follow_craft(id: String) -> void:
	_home_due = false
	var c := craft_of(id)
	if c.is_empty():
		return
	tracking = c
	_falling = 0.0
	to_city = ""
	spot = Vector2i(-1, -1)
	var home: Dictionary = data.universe
	if model.system_id != home.system or model.body_id != home.body or not model.at_home():
		camera.travel({"universe": home.id, "system": home.system, "body": home.body, "level": Scale.SYSTEM})
	else:
		camera.keep_with(_craft_at)


## A nave escolhida: a que a câmera segue, a da ficha aberta ou a do painel de quem administra; "" = nenhuma.
func picked_craft() -> String:
	if not tracking.is_empty():
		return tracking.id
	if hud.card.visible and hud.card.shown.get("kind", "") == "craft":
		return hud.card.shown.id
	return hud.orders.picked if hud.orders != null and hud.orders.visible else ""


## Solta a nave: o que se sabia dela e a câmera, sempre os dois juntos.
func release_craft() -> void:
	tracking = {}
	_falling = 0.0
	camera.follow = Callable()


func _craft_at() -> PackedFloat64Array:
	return Craft.spot(tracking, model, now_ms, camera.level)


## A nave seguida já não está no céu: passou da hora dela, ou o motor deixou de falar dela.
func arrived() -> bool:
	return tracking.get("status", "") == "underway" and (tracking.has("gone") or (not is_nan(tracking.get("eta_ms", NAN)) and now_ms >= tracking.eta_ms))


## Um quadro de quem segue: engata depois da viagem até o sistema da casa e, na hora da chegada, desce ao mapa onde ela caiu.
func _track(delta: float) -> void:
	if arrived():
		var cell: Vector2i = data.landing(tracking)
		if cell.x < 0 and _falling < FALL_WAIT_S: # o lugar só existe depois que o motor a derruba: pergunta até ele dizer
			if fposmod(_falling, FALL_ASK_S) < delta:
				data.reload_events(now_ms)
			_falling += delta
			return
		release_craft()
		hud.card.hide_card()
		if cell.x >= 0: # fora do mapa ninguém a viu cair: a câmera fica no planeta
			_come_down(cell)
		else:
			hud.say("Ninguém daqui a viu cair.")
		return
	if not camera.follow.is_valid() and not camera.travelling():
		if model.on_home_body():
			camera.keep_with(_craft_at)
		else:
			release_craft()


## A viagem que acaba na queda. Se há uma vila à vista dali, ela monta por trás do espaço, como em qualquer descida (#1087); o meio da tela é
## sempre onde caiu.
func _come_down(cell: Vector2i) -> void:
	go_map()
	to_city = host.town_by(cell)
	spot = cell
	camera.map_offset = host.aim(cell)


func _fetch_system(id: String) -> void:
	if _fetching == id:
		return
	_fetching = id
	var got: Dictionary = await data.system(id)
	_fetching = ""
	if got.is_empty() and is_instance_valid(hud):
		hud.say("Este sistema não está no servidor." if data.missing.has(id) else "O servidor não respondeu. Clique de novo para tentar.")


var _fetching := ""


# --- #1376: onde se está e o caminho de volta -------------------------------------------------------------------------------------

## Onde o personagem está agora ({universe, system, body}); quem só observa está no mundo que acompanhava.
func here() -> Dictionary:
	return host.stands_on(data.universe)


## Onde fica a casa dele: é outro destino só quando fica em outro corpo.
func house() -> Dictionary:
	return host.house_on(data.universe)


## O corpo em foco é este?
func at_place(place: Dictionary) -> bool:
	return model.universe_id == place.universe and (not model.at_home() or (model.system_id == place.system and model.body_id == place.body))


## Diante do planeta em que se está, ou no mapa dele?
func close_to_here() -> bool:
	return at_place(here()) and model.at_home() and not camera.travelling() and camera.level < FAR_FROM_HERE


func is_map_place(place: Dictionary) -> bool:
	return place.universe == data.universe.id and place.system == data.universe.system and place.body == data.universe.body


func place_called(place: Dictionary) -> String:
	var there: Dictionary = data.systems.get(place.system, {})
	if there.is_empty() or not there.bodies.has(place.body):
		return host.world_name()
	return Names.body(there.bodies[place.body], there, data.universe, host.world_name())


func _map_name() -> String:
	return place_called({"system": data.universe.system, "body": data.universe.body})


## A viagem de volta: ao mapa, se o lugar é o do mapa; senão, até o planeta. De qualquer escala e no meio de qualquer outra viagem.
func go_place(place: Dictionary) -> void:
	hud.card.hide_card()
	if is_map_place(place):
		go_home()
	else:
		_travel_to(place, Scale.PLANET)


func go_here() -> void:
	go_place(here())


## A tecla de voltar (Esc, Backspace, B), quando nada mais está aberto (`Shortcuts.escape`): a ficha aberta diante do próprio planeta só se fecha; longe, fecha e volta.
func back() -> void:
	if hud.card.visible and close_to_here():
		hud.card.hide_card()
	else:
		go_here()


## Um ponto do mapa foi escolhido por fora (um acontecimento): desce até ele.
func visit(cell: Vector2i) -> void:
	hud.card.hide_card()
	if cover >= 1.0:
		_come_down(cell)
	else:
		go_map() # o mapa ainda está à vista: a câmera dele já sabe aonde ir, e desliza no pouso


func _travel_to(place: Dictionary, level: float) -> void:
	_home_due = false
	to_city = ""
	spot = Vector2i(-1, -1)
	release_craft()
	if data.systems.get(place.system, {}).get("bodies", {}).has(place.body):
		data.load_planet(place.body, now_ms)
	camera.travel({"universe": place.universe, "system": place.system, "body": place.body, "level": level})


## Do menor ao maior: [[nome, degrau da escada], …]; o degrau de agora é `Scale.rung(camera.level)`.
func path() -> Array:
	var out: Array = []
	var rung := Scale.rung(camera.level)
	if model.at_home():
		var b: Dictionary = model.body(model.body_id)
		if model.on_home_body():
			out.append(["Mapa", 0])
		if not b.is_star:
			out.append([model.body_name(b.id), 1])
			if b.parent != "" and b.parent != model.system.star:
				out.append([model.body_name(b.parent), -1])
		out.append([Names.system(model.system.name, model.system_id, data.universe), 2 if not b.is_star or rung != 1 else 1])
		if rung == 3:
			out.append([Scale.RUNGS[3][3], 3])
		out.append([data.universe.galaxy.name if data.universe.galaxy.name != "" else "Galáxia", 4])
	else:
		out.append([name_of({"kind": "universe", "id": model.universe_id}), 4])
	out.append(["Multiverso", 5])
	return out


## Em que direção fica o planeta em que se está, quando ele não aparece na tela: {at: ponto da borda (ou dele), way}. Vazio = ele está à vista,
## em foco, ou a escala já é a das estrelas, que têm nome próprio.
func pointer_here(area: Rect2) -> Dictionary:
	var place := here()
	if not model.at_home() or place.universe != model.universe_id or at_place(place) or camera.level >= Scale.RUNGS[2][2] or camera.level < Scale.RUNGS[0][2]:
		return {}
	var seen: Dictionary = bodies.on_screen.get(place.body, {}) if place.system == model.system_id else {}
	if not seen.is_empty() and seen.show >= 0.25 and area.has_point(seen.at):
		return {}
	var at: PackedFloat64Array = model.positions[place.body] if model.system.bodies.has(place.body) else M.add(model.system_offset(place.system), model.home_offset, -1.0)
	var off := M.add(at, camera.eye, -1.0)
	var way: Vector3 = camera.basis.inverse() * M.to3(off, 1.0 / maxf(M.length(off), 1.0))
	var middle := area.get_center()
	var flat := Vector2(way.x, -way.y)
	if way.z < 0.0:
		var spot_at := _screen.get_viewport_rect().size * 0.5 + flat / -way.z * _screen.get_viewport_rect().size.y * 0.5 / tan(deg_to_rad(camera.fov) * 0.5)
		if area.has_point(spot_at):
			return {"at": spot_at, "way": Vector2.ZERO}
		flat = spot_at - middle
	flat = flat.normalized() if flat.length() > 1e-6 else Vector2.RIGHT
	var reach := minf(area.size.x * 0.5 / maxf(absf(flat.x), 1e-6), area.size.y * 0.5 / maxf(absf(flat.y), 1e-6))
	return {"at": middle + flat * reach, "way": flat}


func _process(delta: float) -> void:
	if not ready_to_show:
		if _noise_task >= 0 and WorkerThreadPool.is_task_completed(_noise_task):
			_plan()
		if not _todo.is_empty():
			_todo.pop_front().call()
		return
	step(delta)


## Um quadro da visão. Separado do `_process` para o teste andar em passo fixo.
func step(delta: float) -> void:
	clock += delta
	if not host.still_allowed(): # encarnou, entrou numa cidade por outro caminho: o mapa volta na hora
		to_city = ""
		spot = Vector2i(-1, -1)
		_land()
		return
	now_ms = host.now_ms()
	hour = host.hour()
	model.world_name = host.world_name()
	_step_pad(delta)
	_since_read += delta
	if _since_read >= REFRESH_EVERY_S:
		_since_read = 0.0
		data.refresh(model.body_id if model.at_home() else "", now_ms)
	if not tracking.is_empty():
		_track(delta)
	_approach(delta)
	camera.step(delta, now_ms, hour)
	if camera.level <= camera.low and camera.goal <= camera.low and model.on_home_body():
		_land()
		return
	var u: float = camera.level
	cover = smoothstep(HANDOVER_FROM, HANDOVER, u)
	var risen: float = camera.height / host.map_height() # quantas vezes mais alto que o mapa inteiro na tela
	var shown := clampf((risen - 1.0) / 0.3, 0.0, 1.0) if _drawn >= WARM_FRAMES else 0.0
	host.hold_map(u, camera.height, cover >= 1.0)
	_screen.modulate.a = cover
	var window := _screen.get_viewport_rect().size
	if host.quality() != _quality:
		_quality = host.quality()
		heavens.set_quality(Quality.level(_quality))
		bodies.set_quality(Quality.level(_quality))
	if ready_to_show and _drawn > WARM_FRAMES: # a montagem não diz nada do custo de sempre
		sharpness.feel(host.gpu_ms(_port.get_viewport_rid()), delta, cover < 1.0)
	var size := sharpness.size(host.pixels(), window, host.render_scale() * Quality.level(_quality).scale)
	if _port.size != size:
		_port.size = size
		get_tree().root.set_meta(IMAGE_META, size) # #1442: as Opções dizem a imagem em uso
	bodies.fine = maxf(size.y / window.y, 0.1)
	_drawn += 1
	_port.render_target_update_mode = SubViewport.UPDATE_ALWAYS if risen > 0.97 or _drawn <= WARM_FRAMES else SubViewport.UPDATE_DISABLED # sobre o mapa ainda aproximado não há o que ver daqui
	draw(window, delta)
	ground.follow(shown, cover >= 1.0, bodies.ground.lit, delta, bodies.ground.scene_light)
	sound.follow(u, model, host.muted(), delta)


## #1087: a cidade de destino monta por trás do espaço, enquanto ainda é um ponto no planeta, e a câmera só chega perto com ela pronta. Quem
## já está baixo demais para esconder a montagem segue como antes.
func _approach(delta: float) -> void:
	if _asked != "" and to_city != _asked and (cover >= 1.0 or _arrival < 2): # já à vista e pronta, ela fica: a roda só ajusta a altura
		_asked = ""
		_returning = true
		_waited = 0.0
		if camera.route.get("level") == camera.low:
			camera.route["level"] = _map_low
		camera.low = _map_low
		host.leave_city()
	if _returning: # quem desistiu não vê a cidade pela metade: só a descida espera o mapa voltar; subir e girar seguem livres
		_waited += delta
		_returning = to_city == "" and not host.map_ready() and _waited < CITY_PATIENCE_S
		camera.hold = CITY_HOLD if _returning else -INF
		if _returning and not camera.travelling() and camera.goal < CITY_HOLD:
			var fall := spot
			go_map() # a roda pediu para descer: a descida continua sozinha assim que der, e na queda se era lá que ela ia
			spot = fall
	if _home_due and not _returning and _asked == "":
		_home_due = false
		if _town_unseen():
			go_home()
	if home_town != "" and to_city == "" and spot.x < 0 and not _returning and _asked == "" and not camera.travelling() and camera.goal < CITY_HOLD and _town_unseen():
		go_home() # #1104: a roda chegou perto do chão: a descida continua sozinha até a cidade de onde se subiu
	if to_city == "":
		if spot.x >= 0 and cover >= 1.0: # a volta do mapa do mundo o recentra na primeira cidade
			camera.map_offset = host.aim(spot)
		return
	if _asked == "":
		if cover >= 1.0 and model.on_home_body() and camera.level <= CITY_FROM and _town_unseen():
			_asked = to_city
			_arrival = 0
			_waited = 0.0
			_map_low = camera.low
			camera.hold = CITY_HOLD
			host.call_city(to_city)
		return
	if _arrival == 2:
		return
	if _arrival == 0:
		if host.city_ready(_asked):
			_arrival = 1
			host.settle_city(spot)
			camera.low = model.scale.level_below(host.view_height())
			camera.route["level"] = camera.low
			ground.renew(bodies.ground.lit)
		elif camera.level - CITY_HOLD < 0.01:
			if _waited < CITY_SAY_S and _waited + delta >= CITY_SAY_S:
				hud.say("Chegando a %s…" % name_of({"kind": "city", "id": _asked}))
			_waited += delta
			if _waited >= CITY_PATIENCE_S and spot.x >= 0:
				to_city = "" # a vila não veio: a queda se vê do mapa do mundo
			elif _waited >= CITY_PATIENCE_S:
				_arrival = 2
				camera.hold = -INF
				host.city_late(name_of({"kind": "city", "id": _asked}))
		return
	var to: Vector2 = host.map_camera().offset # o mapa passou a olhar a cidade: a vista vai junto, ainda do alto
	camera.map_offset = camera.map_offset.lerp(to, 1.0 - exp(-6.0 * delta))
	if camera.map_offset.distance_to(to) < 0.5 and not ground.developing():
		camera.map_offset = to
		_arrival = 2
		camera.hold = -INF


func draw(window: Vector2, delta: float) -> void:
	_eye.fov = camera.fov
	_eye.transform = Transform3D(camera.basis, Vector3.ZERO)
	bodies.now_ms = now_ms
	bodies.ground.light = host.daylight()
	var around: Dictionary = host.surroundings()
	var risen: float = camera.height / host.map_height()
	around.reach_m += Ground.haze_reach(risen, host.map_height())
	around["haze_left"] = Ground.haze_left(risen)
	bodies.ground.merge(around, true)
	bodies.ground.land = host.land()
	bodies.ground.land["fringe_m"] = ground.fringe.wide_m if ground.fringe != null else 0.0
	bodies.ground.photo = ground.photo_now()
	lights.cities = host.cities()
	heavens.update(model, camera, window, now_ms, clock)
	bodies.update(model, camera, window, delta)
	orbits.update(model, camera, window, now_ms, clock)
	multiverse.update(model, camera, window, clock)
	lights.update(model, camera, window, clock, bodies.ground.light)
	if craft != null:
		craft.calm = host.calm()
		craft.picked = picked_craft()
		craft.update(data.crafts, model, camera, bodies, window, now_ms, clock, delta)
	hud.follow(delta)


## O que está sob o ponto da tela: {kind: body|star|universe|city, id}. Vale o mais perto do cursor; o corpo grande perde para o ponto.
func pick(at: Vector2) -> Dictionary:
	if hud.marker_box.has_point(at):
		return {"kind": "here", "id": here().body}
	var best := {}
	var best_score := INF
	for group in [["city", lights.seen], ["universe", multiverse.seen], ["body", bodies.on_screen], ["craft", craft.seen if craft != null else {}]]:
		for id in group[1]:
			var s: Dictionary = group[1][id]
			if s.show < 0.25:
				continue
			var d: float = at.distance_to(s.at)
			var reach := maxf(PICK_PX, s.px)
			if d > reach:
				continue
			var score: float = d / reach + s.px * 0.002 + (0.4 if group[0] == "body" and s.px > 60.0 else 0.0)
			if score < best_score:
				best_score = score
				best = {"kind": group[0], "id": id}
	var star: Dictionary = heavens.star_near(at, PICK_PX)
	if not star.is_empty() and star.show >= 0.25 and star.d / PICK_PX + 0.01 < best_score:
		best = {"kind": "star", "id": star.id}
	return best


func hover(at: Vector2) -> void:
	_mark(pick(at))


func _mark(what: Dictionary) -> void:
	hovered = what
	if craft != null:
		craft.chosen = hovered.id if hovered.get("kind", "") == "craft" else ""
	orbits.chosen = hovered.id if hovered.get("kind", "") == "body" else ""
	multiverse.chosen = hovered.id if hovered.get("kind", "") == "universe" else ""
	heavens.chosen = hovered.id if hovered.get("kind", "") == "star" else ""


## Clique: mostra os dados e viaja até lá.
func choose(what: Dictionary) -> void:
	if what.is_empty():
		hud.card.hide_card()
		return
	if what.kind == "here": # o marcador na borda da tela
		hud.card.hide_card()
		_travel_to(here(), Scale.PLANET)
		return
	hud.card.show_for(what)
	go_to(what)
	if what.get("kind", "") == "craft" and hud.orders != null and hud.orders.visible:
		hud.orders.pick(what.id)
	if what.get("kind", "") == "universe":
		universe_chosen.emit(String(what.id))


func go_to(what: Dictionary) -> void:
	_home_due = false
	to_city = ""
	spot = Vector2i(-1, -1)
	release_craft()
	if what.get("kind", "") == "craft":
		follow_craft(what.id)
		return
	var home: Dictionary = data.universe
	match what.get("kind", ""):
		"body":
			if not String(what.id).begins_with("incursion:"):
				camera.travel({"body": what.id, "level": Scale.PLANET})
				data.load_planet(what.id, now_ms)
		"star":
			data.unreachable.erase(what.id) # um novo clique é uma nova tentativa
			camera.travel({"system": what.id, "body": here().body if what.id == here().system else "", "level": Scale.SYSTEM})
		"universe":
			camera.travel({"universe": what.id, "system": home.system, "body": home.body, "level": Scale.GALAXY if what.id != model.universe_id else Scale.GALAXY})
		"city":
			to_city = what.id
			camera.travel({"universe": home.id, "system": home.system, "body": home.body, "level": camera.low})


## #1104: a volta para casa termina na cidade de onde se subiu, montada por trás do espaço (#1087). Com o mapa ainda à vista não há onde
## escondê-la: vale o mapa. Quem ia a outra cidade espera no alto até ela sair, e só então desce para a sua.
func go_home() -> void:
	var town := home_town if not _returning and (_asked == home_town or _asked == "" and (camera.level > CITY_FROM or _town_unseen())) else ""
	go_map()
	to_city = town
	_home_due = town == "" and home_town != "" and (_returning or _asked != "") and _town_unseen()


## Ainda alto o bastante para a cidade montar sem ser vista?
func _town_unseen() -> bool:
	return cover >= 1.0 and camera.level > CITY_HOLD - 0.001 # à espera de uma cidade a câmera para bem ali


## Ao mapa do mundo, sem cidade de destino.
func go_map() -> void:
	_home_due = false
	var home: Dictionary = data.universe
	to_city = ""
	spot = Vector2i(-1, -1)
	release_craft()
	camera.travel({"universe": home.id, "system": home.system, "body": home.body, "level": camera.low})


## Ao mapa do mundo por escolha (seguir alguém, assistir, a escada): a vila de onde se subiu já não é a volta.
func go_world() -> void:
	home_town = ""
	go_map()


## De volta ao Multiverso, com o cartão fechado: quem abriu uma tela por cima (a #695) devolve o jogador aqui.
func back_to_multiverse() -> void:
	hud.card.hide_card()
	go_level(Scale.MULTIVERSE)


## A escada da tela leva a uma escala sem trocar o que está em foco.
func go_level(level: float) -> void:
	_home_due = false
	to_city = ""
	spot = Vector2i(-1, -1)
	release_craft()
	if level <= 0.0:
		go_world()
		return
	if level < camera.floor_level():
		go_map()
		camera.route.level = level
		return
	camera.travel({"level": level})


## Zoom pela mão do jogador: desiste da viagem em curso, e da cidade em que ela ia acabar. #1376: a altura muda na mesma proporção em toda
## escala; na beira de uma, a câmera para e pede mais um pouco. Aproximar vai ao que está sob o ponteiro (`at`), ou ao que está em foco.
func zoom(clicks: float, at := Vector2.INF) -> void:
	if clicks == 0.0: # o touchpad manda também o arrasto só de lado
		return
	if clicks < 0.0 and _asked != "" and _asked == home_town and to_city == home_town: # #1104: já desce sozinha para casa
		return
	_home_due = false
	to_city = ""
	if clicks > 0.0:
		spot = Vector2i(-1, -1)
		if arrived(): # ainda à espera de saber onde caiu: quem sobe não é puxado de volta depois
			release_craft()
	var feel: RefCounted = host.zoom_feel()
	var from: float = camera.wanted()
	var to: float = model.scale.stepped(from, feel.turn(clicks))
	var line := Scale.edge(from, to)
	if is_finite(line) and not feel.may_pass(clicks):
		to = line
		hud.say("Continue para ver: %s" % Scale.RUNGS[clampi(Scale.rung(line) + (1 if clicks > 0.0 else -1), 0, Scale.RUNGS.size() - 1)][3])
	elif is_finite(line):
		hud.hush() # passou: o "continue" já não vale
	var toward := _toward(at) if clicks < 0.0 else {}
	if clicks < 0.0 and at.is_finite():
		_face(at, 1.0 - model.scale.height(to) / model.scale.height(from))
	camera.zoom_to(to, toward)
	if at.is_finite(): # o destaque é o alvo de verdade, mesmo que outra coisa tenha passado para baixo do ponteiro
		_mark(pick(at) if clicks > 0.0 else (_aimed_what if not toward.is_empty() else {}))
	if clicks < 0.0 and toward.is_empty() and to < camera.floor_level() and model.at_home():
		hud.say(Hud.Card.NakedEye.NO_LANDING + "." if host.has_character() else Hud.Text.landing(model.body(model.body_id), model.body_name(model.body_id), _map_name()))


const AIM_S := 1.5 ## com o ponteiro parado, o alvo vale por este tempo entre um giro e outro
var _aimed_at := Vector2.INF ## onde estava o ponteiro no último giro com alvo
var _aimed_in := -1 ## o gesto dele (`zoom_feel.gesture`)
var _aimed_s := -INF ## e a hora
var _aimed_what := {} ## o alvo de `camera.aim`, como `pick` o disse


## Para onde a roda aproxima: o que estava sob o ponteiro no começo do gesto, mesmo que a mão trema ou outra coisa passe por baixo. Com o
## ponteiro parado vale também para o giro seguinte (AIM_S); depois escolhe de novo e, sem nada embaixo, segue o de antes. Teclas e gatilhos não têm ponteiro: vão ao que está em foco.
func _toward(at: Vector2) -> Dictionary:
	if not at.is_finite():
		return {}
	var feel: RefCounted = host.zoom_feel()
	var now: float = feel.clock.call()
	var still := at.distance_to(_aimed_at) <= DRAG_PX
	var kept: bool = not camera.aim.is_empty() and (feel.gesture == _aimed_in or still and now - _aimed_s <= AIM_S)
	var under: Dictionary = camera.aim if kept else _under(at)
	if under.is_empty() and still:
		under = camera.aim
		kept = true
	if not under.is_empty():
		_aimed_at = at
		_aimed_in = feel.gesture
		_aimed_s = now
	if not kept and not under.is_empty():
		_aimed_what = pick(at)
		spot = Vector2i(-1, -1)
		release_craft()
		data.unreachable.erase(under.system)
		if data.systems.get(under.system, {}).get("bodies", {}).has(under.body):
			data.load_planet(under.body, now_ms)
	return under


## O outro corpo, a outra estrela ou o outro universo sob o ponteiro. Só se troca de um ao outro numa escala certa; abaixo dela seria preciso
## subir, e aproximar nunca afasta: aí a roda segue no que está em foco, e o clique leva ao outro.
func _under(at: Vector2) -> Dictionary:
	if camera.level < Scale.SYSTEM:
		return {}
	var what := pick(at)
	var place := here()
	var to := {}
	match what.get("kind", ""):
		"here":
			to = place
		"body":
			if model.system.bodies.has(what.id):
				to = {"universe": model.universe_id, "system": model.system_id, "body": what.id}
		"star":
			if model.at_home():
				to = {"universe": model.universe_id, "system": what.id, "body": place.body if what.id == place.system else ""}
		"universe":
			to = {"universe": what.id, "system": place.system, "body": place.body}
	if to.is_empty() or at_place(to) or camera.level < camera.switch_level(to):
		return {}
	return to


## Com o ponteiro sobre o globo em foco, ele vira um pouco para que aquele lado venha ao meio: `share` do caminho.
func _face(at: Vector2, share: float) -> void:
	if camera.level < PULL_FROM or camera.level > FAR_FROM_HERE or not bodies.on_screen.has(model.body_id):
		return
	var s: Dictionary = bodies.on_screen[model.body_id]
	var off: Vector2 = (at - s.at) / maxf(s.px, 1.0)
	if off.length() < 0.95:
		camera.orbit(-Vector2(asin(off.x), asin(off.y)) * clampf(share, 0.0, 1.0))


var _pad := {} ## eixo do controle -> valor


func _step_pad(delta: float) -> void:
	if _pad.is_empty():
		return
	if host.busy(): # uma janela abriu com o gatilho apertado
		_pad.clear()
		return
	var pull := Feel.pad_clicks(_pad.get(JOY_AXIS_TRIGGER_LEFT, 0.0), _pad.get(JOY_AXIS_TRIGGER_RIGHT, 0.0), delta)
	if pull != 0.0:
		zoom(pull)
	var stick := Vector2(_pad.get(JOY_AXIS_RIGHT_X, 0.0) + _pad.get(JOY_AXIS_LEFT_X, 0.0), _pad.get(JOY_AXIS_RIGHT_Y, 0.0) + _pad.get(JOY_AXIS_LEFT_Y, 0.0))
	if stick.length() > Feel.PAD_DEAD:
		camera.orbit(-stick.limit_length(1.0) * PAD_TURN * delta)


## Um degrau da escada para cima ou para baixo.
func _climb(side: int) -> void:
	go_level(Scale.RUNGS[clampi(Scale.rung(camera.wanted()) + side, 0, Scale.RUNGS.size() - 1)][1])


func _pad_button(button: int) -> bool:
	match button:
		JOY_BUTTON_RIGHT_SHOULDER:
			_climb(-1)
		JOY_BUTTON_LEFT_SHOULDER:
			_climb(1)
		_:
			return false # B, Select e Start são do jogo: `Shortcuts` fecha o que está por cima e só então chama `back`
	return true


func _unhandled_input(event: InputEvent) -> void:
	if not ready_to_show:
		return
	if host.busy(): # uma janela por cima: o que ela não quis não mexe no espaço atrás dela
		_pad.clear()
		_press = Vector2.INF
		return
	var used := true
	if event is InputEventMouseButton:
		used = _button(event)
	elif event is InputEventMouseMotion:
		if _press.is_finite():
			if _dragged or event.position.distance_to(_press) > DRAG_PX:
				_dragged = true
				camera.orbit(event.relative * TURN_SPEED)
		else:
			hover(event.position)
	elif event is InputEventMagnifyGesture:
		zoom(-log(event.factor) / log(Feel.STEP), event.position)
	elif event is InputEventPanGesture:
		zoom(event.delta.y * 0.5, event.position)
	elif event is InputEventJoypadMotion:
		_pad[event.axis] = event.axis_value
	elif event is InputEventJoypadButton:
		used = not event.pressed or _pad_button(event.button_index)
	elif event is InputEventKey and event.pressed:
		used = _key(event)
	else:
		used = false
	if used:
		get_viewport().set_input_as_handled()


func _button(event: InputEventMouseButton) -> bool:
	match event.button_index:
		MOUSE_BUTTON_WHEEL_UP:
			if event.pressed:
				zoom(Feel.clicks_of(event), event.position)
		MOUSE_BUTTON_WHEEL_DOWN:
			if event.pressed:
				zoom(Feel.clicks_of(event), event.position)
		MOUSE_BUTTON_LEFT, MOUSE_BUTTON_RIGHT, MOUSE_BUTTON_MIDDLE:
			if event.pressed:
				_press = event.position
				_dragged = false
			else:
				if not _dragged and event.button_index == MOUSE_BUTTON_LEFT and _press.is_finite():
					choose(pick(event.position))
				_press = Vector2.INF
		_:
			return false
	return true


## As teclas de mover e girar são as da vista de cima; o resto (voltar, menu, próximo acontecimento, ajuda) é de `Shortcuts`.
func _key(event: InputEventKey) -> bool:
	var steps: Dictionary = PlayPrefs.step_keys()
	if steps.has(event.keycode):
		var way := Vector2(steps[event.keycode])
		camera.orbit(Vector2(way.x * 0.14, -way.y * 0.10))
	elif PlayPrefs.is_key(event, "watch_rotate"):
		camera.orbit(Vector2(-0.14, 0.0))
	elif PlayPrefs.is_key(event, "zoom_in"):
		zoom(-1.0)
	elif PlayPrefs.is_key(event, "zoom_out"):
		zoom(1.0)
	else:
		return false
	return true


func _land() -> void:
	set_process(false)
	host.release_map()
	if spot.x >= 0:
		host.aim(spot)
	var city := to_city
	closed.emit()
	if city != "":
		arrived_city.emit(city)


## Bytes de textura vivos agora (o teto é Textures.CEILING).
func texture_bytes() -> int:
	var sum: int = data.texture_bytes()
	if heavens != null:
		sum += Textures.SKY_SIZE.x * Textures.SKY_SIZE.y * 4 + Textures.DISK_SIZE.x * Textures.DISK_SIZE.y * 4 + Textures.SOFT_SIZE.x * Textures.SOFT_SIZE.y * 4 + heavens.cloud_view.size.x * heavens.cloud_view.size.y * 4 + int(pow(Textures.NOISE_SIDE, 3)) * 8
	if bodies != null and bodies.ground.texture != null:
		sum += Textures.bytes_of(bodies.ground.texture)
	if ground != null:
		sum += ground.texture_bytes()
	return sum


func port_size() -> Vector2i:
	return _port.size


func port_rid() -> RID:
	return _port.get_viewport_rid()


## Desenhos do quadro: cada geometria visível é um.
func draw_count() -> int:
	var count := 0
	for node in _port.find_children("*", "GeometryInstance3D", true, false):
		if node.is_visible_in_tree():
			count += 1
	return count


## Chamadas de desenho que a placa recebeu pela vista no último quadro (0 em headless): objetos, céu e brilho.
func draw_calls() -> int:
	return RenderingServer.viewport_get_render_info(_port.get_viewport_rid(), RenderingServer.VIEWPORT_RENDER_INFO_TYPE_VISIBLE, RenderingServer.VIEWPORT_RENDER_INFO_DRAW_CALLS_IN_FRAME)


func _exit_tree() -> void:
	if _noise_task >= 0:
		WorkerThreadPool.wait_for_task_completion(_noise_task)
		_noise_task = -1
	if host != null:
		host.release_map()
	if data != null:
		data.release_textures()
		if data.changed.is_connected(_on_data):
			data.changed.disconnect(_on_data)


func name_of(what: Dictionary) -> String:
	var id: String = what.id
	match what.kind:
		"body":
			if id.begins_with("incursion:"):
				for i in data.incursions:
					if "incursion:" + i.id == id:
						return name_of({"kind": "universe", "id": i.b if i.a == data.universe.id else i.a})
				return id
			return model.body_name(id) if model.system.bodies.has(id) else id
		"star":
			var star: Dictionary = data.neighbour(id)
			return Names.star(id, star.get("name", ""), data.universe)
		"craft":
			return Voyage.title(craft_of(id)) if not craft_of(id).is_empty() else "Nave"
		"universe":
			for u in data.universes:
				if u.id == id:
					return Names.universe(u, data.universe.id, data.universe.get("name", ""))
			return Names.universe({"id": id, "name": "", "seed": data.universe.seed}, data.universe.id, data.universe.get("name", ""))
		"here":
			return place_called(here())
		"city":
			for c in host.cities():
				if c.id == id:
					return c.name
	return id


## O nome da escala; diante de um corpo, o que ele é.
func scale_name() -> String:
	var u: float = camera.level
	if Scale.rung(u) == 1 and model.at_home() and not model.on_home_body() and not host.has_character():
		return Hud.Text.KINDS.get(model.body(model.body_id).kind, "Planeta")
	return Scale.title(u)


## O título: onde a câmera está agora.
func place_name() -> String:
	var u: float = camera.level
	if u >= Scale.RUNGS[4][2]:
		return "Multiverso"
	if not model.at_home():
		return name_of({"kind": "universe", "id": model.universe_id})
	if u >= Scale.RUNGS[3][2]:
		return data.universe.galaxy.name if data.universe.galaxy.name != "" else "Galáxia"
	if u >= 1.5:
		return Names.system(model.system.name, model.system_id, data.universe)
	if u < Scale.RUNGS[0][2] and model.on_home_body():
		return host.world_name()
	return model.body_name(model.body_id)
