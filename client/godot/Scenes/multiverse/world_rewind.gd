extends Node
## #1453: o mundo de onde se sai corre para trás (ou para a frente) em volta de quem viaja: gente e carros pelo caminho que já tinham, sol e lua, e os
## prédios que naquele dia ainda não existiam. Só o desenho: o relógio do motor segue por baixo, e tudo volta ao lugar se a viagem não acontecer.

const RouteClock := preload("res://Scenes/route_clock.gd")

## O relógio que o desenho lê enquanto isto dura; o de verdade continua ouvindo o motor.
class Reel extends RouteClock:
	var real
	var pace := 0.0 ## horas de mundo por segundo (negativo = para trás)

	func _init(p_real) -> void:
		real = p_real
		tick = real.tick
		rate = real.rate
		nominal = real.nominal
		told = real.told
		server_tick = real.server_tick
		server_at = real.server_at

	func observe(server: int) -> void:
		real.observe(server)

	func set_status(server: float, ticks_per_second: float, is_paused: bool, step_hours: float = 0.0) -> void:
		real.set_status(server, ticks_per_second, is_paused, step_hours)

	func advance(seconds: float) -> void:
		real.advance(seconds)
		tick += seconds * pace


const STREET := 9.0 ## quantas vezes o passo de sempre a gente e os carros correm
const DAYS := 1.35 ## dias que o céu percorre enquanto isto dura
const CALM_DAYS := 0.4 ## …com os clarões reduzidos nas Opções
const EASE_S := 0.7 ## o tempo não vira de uma vez
const FALL_S := 0.9 ## um prédio se desfaz
const TURN := 0.16 ## radianos por segundo que a câmera gira em volta do corpo

var app
var way := -1.0 ## -1 para trás, 1 para a frente
var seconds := 3.0
var _reel: Reel
var _age := 0.0
var _hour := 0.0
var _sunk: Array = [] ## [{id, node, at}]
var _yaw := 0.0


func setup(p_app, p_way: float, p_seconds: float, unbuilt: Array) -> void:
	name = "WorldRewind"
	process_priority = -100 # antes de o mundo se desenhar
	app = p_app
	way = p_way
	seconds = p_seconds
	_hour = app.day_cycle.hour
	_yaw = app.rig.yaw
	_reel = Reel.new(app.world_view.npcs.clock)
	app.world_view.npcs.clock = _reel
	var buildings = app.world_view.buildings
	var there: Array = unbuilt.map(func(id): return int(id)).filter(func(id): return buildings.nodes.has(id) and buildings.batches.has(id))
	for i in there.size():
		buildings.batches.set_mode(there[i], true, false, true)
		_sunk.append({"id": there[i], "node": buildings.nodes[there[i]], "at": EASE_S + (seconds - EASE_S - FALL_S) * i / maxf(there.size(), 1.0)})


func _process(delta: float) -> void:
	_age += delta
	var eased := smoothstep(0.0, EASE_S, _age)
	_reel.pace = way * STREET * eased / 3600.0
	if way < 0.0:
		for actor in app.world_view.npcs.nodes.values():
			if is_instance_valid(actor) and actor.walk != null: # a rota só sabe procurar o trecho para a frente
				actor.walk.cursor = 0
				actor.walk.done_at = INF
	var days := CALM_DAYS if app.settings != null and app.settings.reduce_flash else DAYS
	_hour = fposmod(_hour + way * eased * delta * days * 24.0 / seconds, 24.0)
	app.day_cycle.hold(_hour)
	if app.settings == null or app.settings.shake:
		app.rig.yaw += way * TURN * eased * delta
		app.rig.view_yaw = app.rig.yaw
	for entry in _sunk:
		if is_instance_valid(entry.node):
			entry.node.scale.y = maxf(1.0 - smoothstep(0.0, 1.0, (_age - entry.at) / FALL_S), 0.001)


## A viagem não aconteceu: cada coisa volta ao lugar.
func restore() -> void:
	set_process(false)
	if _reel == null or not is_instance_valid(app):
		return
	app.world_view.npcs.clock = _reel.real
	for actor in app.world_view.npcs.nodes.values():
		if is_instance_valid(actor) and actor.walk != null:
			actor.walk.cursor = 0
			actor.walk.done_at = INF
	app.day_cycle.hold(-1.0)
	app.rig.yaw = _yaw
	app.rig.view_yaw = _yaw
	for entry in _sunk:
		if is_instance_valid(entry.node):
			entry.node.scale.y = 1.0
			app.world_view.buildings.batches.set_mode(entry.id, false, false, true)
	_sunk = []
	_reel = null
