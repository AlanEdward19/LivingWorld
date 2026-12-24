extends Node
## #689: a visão do cosmos. Nasce quando a câmera do mapa passa do limite do zoom e morre quando volta: na cidade não existe nó nenhum
## daqui. Tem mundo 3D próprio (SubViewport), então a luz, o ambiente e as malhas do jogo não mudam; por cima do mapa, atrás da interface.
## Na passagem as duas vistas têm o mesmo enquadramento e se cruzam; depois disso o 3D do mapa para de ser desenhado.

signal closed
signal arrived_city(id: String) ## a viagem a uma cidade chegou ao mapa
signal universe_chosen(id: String) ## o jogador escolheu um universo no Multiverso (a entrada da #695)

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
const Sharpness := preload("res://Scenes/cosmos/cosmos_sharpness.gd")
const Ground := preload("res://Scenes/cosmos/cosmos_ground.gd")
const Warm := preload("res://Scenes/cosmos/cosmos_warm.gd")
const Names := preload("res://Scenes/cosmos/cosmos_names.gd")
const Hud := preload("res://Scenes/cosmos/cosmos_hud.gd")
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
var _spot := Vector2i(-1, -1) ## a célula da queda em que a descida termina: vale mais que o meio da cidade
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
var _asked := "" ## #1087: a cidade já pedida para esta descida
var _arrival := 0 ## 0 = esperando a cidade, 1 = montada, a foto dela sai, 2 = pode descer
var _waited := 0.0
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
	var c := craft_of(id)
	if c.is_empty():
		return
	tracking = c
	_falling = 0.0
	to_city = ""
	_spot = Vector2i(-1, -1)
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
	go_home()
	to_city = host.town_by(cell)
	_spot = cell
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
		_spot = Vector2i(-1, -1)
		_land()
		return
	now_ms = host.now_ms()
	hour = host.hour()
	model.world_name = host.world_name()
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
			var spot := _spot
			go_home() # a roda pediu para descer: a descida continua sozinha assim que der, e na queda se era lá que ela ia
			_spot = spot
	if to_city == "":
		if _spot.x >= 0 and cover >= 1.0: # a volta do mapa do mundo o recentra na primeira cidade
			camera.map_offset = host.aim(_spot)
		return
	if _asked == "":
		if cover >= 1.0 and model.on_home_body() and camera.level <= CITY_FROM and camera.level > CITY_HOLD:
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
			host.settle_city(_spot)
			camera.low = model.scale.level_below(host.view_height())
			camera.route["level"] = camera.low
			ground.renew(bodies.ground.lit)
		elif camera.level - CITY_HOLD < 0.01:
			if _waited < CITY_SAY_S and _waited + delta >= CITY_SAY_S:
				hud.say("Chegando a %s…" % name_of({"kind": "city", "id": _asked}))
			_waited += delta
			if _waited >= CITY_PATIENCE_S and _spot.x >= 0:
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
	hovered = pick(at)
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
	hud.card.show_for(what)
	go_to(what)
	if what.get("kind", "") == "craft" and hud.orders != null and hud.orders.visible:
		hud.orders.pick(what.id)
	if what.get("kind", "") == "universe":
		universe_chosen.emit(String(what.id))


func go_to(what: Dictionary) -> void:
	to_city = ""
	_spot = Vector2i(-1, -1)
	tracking = {}
	if what.get("kind", "") == "craft":
		follow_craft(what.id)
		return
	camera.follow = Callable()
	var home: Dictionary = data.universe
	match what.get("kind", ""):
		"body":
			if not String(what.id).begins_with("incursion:"):
				camera.travel({"body": what.id, "level": Scale.PLANET})
				data.load_planet(what.id, now_ms)
		"star":
			data.unreachable.erase(what.id) # um novo clique é uma nova tentativa
			camera.travel({"system": what.id, "body": "", "level": Scale.SYSTEM})
		"universe":
			camera.travel({"universe": what.id, "system": home.system, "body": home.body, "level": Scale.GALAXY if what.id != model.universe_id else Scale.GALAXY})
		"city":
			to_city = what.id
			camera.travel({"universe": home.id, "system": home.system, "body": home.body, "level": camera.low})


func go_home() -> void:
	var home: Dictionary = data.universe
	to_city = ""
	_spot = Vector2i(-1, -1)
	tracking = {}
	camera.travel({"universe": home.id, "system": home.system, "body": home.body, "level": camera.low})


## De volta ao Multiverso, com o cartão fechado: quem abriu uma tela por cima (a #695) devolve o jogador aqui.
func back_to_multiverse() -> void:
	hud.card.hide_card()
	go_level(Scale.MULTIVERSE)


## A escada da tela leva a uma escala sem trocar o que está em foco.
func go_level(level: float) -> void:
	to_city = ""
	_spot = Vector2i(-1, -1)
	tracking = {}
	if level <= 0.0:
		go_home()
		return
	if level < camera.floor_level():
		go_home()
		camera.route.level = level
		return
	camera.travel({"level": level})


## Zoom pela mão do jogador: desiste da viagem em curso, e da cidade em que ela ia acabar.
func zoom(clicks: float) -> void:
	to_city = ""
	if clicks > 0.0:
		_spot = Vector2i(-1, -1)
		if arrived(): # ainda à espera de saber onde caiu: quem sobe não é puxado de volta depois
			release_craft()
	camera.zoom(clicks)


func _unhandled_input(event: InputEvent) -> void:
	if not ready_to_show:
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
		zoom(-log(event.factor) / log(1.18))
	elif event is InputEventPanGesture:
		zoom(event.delta.y * 0.5)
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
				zoom(-1.0)
		MOUSE_BUTTON_WHEEL_DOWN:
			if event.pressed:
				zoom(1.0)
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


func _key(event: InputEventKey) -> bool:
	match event.keycode:
		KEY_ESCAPE, KEY_HOME:
			if hud.card.visible and event.keycode == KEY_ESCAPE:
				hud.card.hide_card()
			else:
				go_home()
		KEY_EQUAL, KEY_PLUS, KEY_KP_ADD:
			zoom(-1.0)
		KEY_MINUS, KEY_KP_SUBTRACT:
			zoom(1.0)
		KEY_A, KEY_LEFT, KEY_Q:
			camera.orbit(Vector2(-0.14, 0.0))
		KEY_D, KEY_RIGHT, KEY_E:
			camera.orbit(Vector2(0.14, 0.0))
		KEY_W, KEY_UP:
			camera.orbit(Vector2(0.0, 0.10))
		KEY_S, KEY_DOWN:
			camera.orbit(Vector2(0.0, -0.10))
		KEY_M:
			return false # o mudo é do jogo, e vale aqui também
		KEY_F1, KEY_F8, KEY_F10:
			return false
	return true


func _land() -> void:
	set_process(false)
	host.release_map()
	if _spot.x >= 0:
		host.aim(_spot)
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
		"city":
			for c in host.cities():
				if c.id == id:
					return c.name
	return id


## O nome da escala; diante de um corpo, o que ele é.
func scale_name() -> String:
	var u: float = camera.level
	if Scale.rung(u) == 1 and model.at_home() and not model.on_home_body():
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
