extends Node
## #1320: o que os efeitos do mundo precisam saber a cada quadro e o que não: a lente e o que já está na tela andam por quadro; a hora,
## o tempo, o lugar e quem está perto mudam devagar e são lidos `EVERY_S` (na hora, se quem olha entrou ou saiu de um lugar). Antes
## tudo rodava por quadro: ~130 µs numa rua sem nada em cena.

const Lens := preload("res://Scenes/render/lens.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const EVERY_S := 0.1

var lens := Lens.new() ## o borrão de velocidade e o foco da conversa
var looks := 0 ## testável: quantas leituras lentas
var _wait := 0.0
var _place := "?"
var _comfort := 1.0
var _outside := false ## ao ar livre na cidade


func _init() -> void:
	name = "SceneLooks"
	add_child(lens)


func step(app, delta: float, mist_level: float, now: Dictionary) -> void:
	var rig = app.rig
	var view = app.world_view
	var indoors: bool = app.stage != null and app.stage.active
	var place := "cave" if app.underground != null and app.underground.is_open() else "indoors" if indoors else ""
	var zoom: float = rig.zoom_size if rig.mode == rig.ISO else 0.0
	_wait -= delta
	if _wait <= 0.0 or place != _place:
		_wait = EVERY_S
		_place = place
		_look(app, view, place, zoom, mist_level, now)
	else:
		view.air_light.light_street(rig.target)
	if view.terrain.water != null and Levels.of("water") > 1: # o espelho do lago (só na água "Alta")
		view.terrain.water.reflect(rig.camera, app._environment)
	var talking: bool = app.conversation != null and app.conversation.is_open
	if rig.mode != rig.ISO or lens.busy():
		var partner: Node3D = app.talk_actor(app.conversation.npc_id) if talking else null
		lens.step(delta, rig.camera, rig.mode != rig.ISO, partner.global_position if partner != null else Vector3.INF, _comfort)
	view.ground_life.step(delta, rig.target, zoom, _outside, app.day_cycle.air.light)


func _look(app, view, place: String, zoom: float, mist_level: float, now: Dictionary) -> void:
	looks += 1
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
