extends Node
## #1320: o que os efeitos do mundo precisam saber a cada quadro e o que não: o que já está na tela em movimento anda por quadro; a hora,
## o tempo, o lugar e quem está perto mudam devagar e são lidos `EVERY_S` (na hora, se quem olha entrou ou saiu de um lugar). Antes
## tudo rodava por quadro: ~130 µs numa rua sem nada em cena.

const Lens := preload("res://Scenes/render/lens.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const EVERY_S := 0.1
const TURNS := 3 ## quadros entre duas olhadas na lente e no chão quando nada se mexe

var lens := Lens.new() ## o borrão de velocidade e o foco da conversa
var looks := 0 ## testável: quantas leituras lentas
var _wait := 0.0
var _since := 0.0 ## tempo desde a última olhada na lente e no chão
var _turn := 0
var _mirror := false
var _place := "?"
var _comfort := 1.0
var _outside := false ## ao ar livre na cidade


func _init() -> void:
	name = "SceneLooks"
	add_child(lens)


func step(app, delta: float, mist_level: float, now: Dictionary) -> void:
	var view = app.world_view
	var indoors: bool = app.stage != null and app.stage.active
	var place := "cave" if app.underground != null and app.underground.is_open() else "indoors" if indoors else ""
	_wait -= delta
	_since += delta
	_turn = (_turn + 1) % TURNS
	var slow := _wait <= 0.0 or place != _place
	if slow:
		_wait = EVERY_S
		_place = place
		_look(app, view, place, mist_level, now)
	else:
		view.air_light.light_street(app.rig.target)
		if _mirror:
			view.terrain.water.reflect(app.rig.camera, app._environment)
	if _turn > 0 and not slow and not lens.busy() and not view.ground_life.awake(): # nada em movimento: basta olhar a cada `TURNS` quadros
		return
	var rig = app.rig
	if rig.mode != rig.ISO or lens.busy():
		var talking: bool = app.conversation != null and app.conversation.is_open
		var partner: Node3D = app.talk_actor(app.conversation.npc_id) if talking else null
		lens.yields = app.speed_feel != null and app.speed_feel.rules_the_view()
		lens.step(_since, rig.camera, rig.mode != rig.ISO, partner.global_position if partner != null else Vector3.INF, _comfort)
	view.ground_life.step(_since, rig.target, rig.zoom_size if rig.mode == rig.ISO else 0.0, _outside, app.day_cycle.air.light)
	_since = 0.0


func _look(app, view, place: String, mist_level: float, now: Dictionary) -> void:
	looks += 1
	var zoom: float = app.rig.zoom_size if app.rig.mode == app.rig.ISO else 0.0
	_mirror = view.terrain.water != null and Levels.of("water") > 1 # o espelho do lago (só na água "Alta")
	app.day_cycle.set_place(place)
	var sky: Dictionary = app.day_cycle.air
	sky.mist = mist_level
	_outside = place == "" and app.store.kind == "City"
	sky.outside = _outside
	view.air_light.street.glow = view.buildings.glow
	view.air_light.scenery = view.terrain.scenery
	view.air_light.step(app.rig.target, app.rig.camera.global_position, now, sky, app._environment)
	view.ground_life.own = app.player_actor() if app.player_hud != null and app.player_hud.is_active else null
	var eased = app.settings.get("speed_view") if app.settings != null else null # a opção de conforto da corrida
	_comfort = 1.0 if eased == null else float(eased)
	if view.terrain.water != null: # abaixo de "Alta" isto só desliga o espelho
		view.terrain.water.reflect(app.rig.camera, app._environment)
	if app.day_cycle.sky_light != null:
		app.day_cycle.sky_light.look_from(zoom)
