extends Node
## #1453: o mundo de onde se sai corre para trás (ou para a frente) em volta de quem viaja, até o outro lado estar pronto: gente e carros pelo caminho que já
## tinham, sol e lua, nuvens, e os prédios que naquele dia ainda não existiam. Quando se sabe como é lá, a estação e o tempo de lá entram de noite, e o
## relógio desacelera até a hora de lá (`settle`). Só o desenho: o relógio do motor segue por baixo, e tudo volta ao lugar se a viagem não acontecer.

const RouteClock := preload("res://Scenes/route_clock.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Season := preload("res://Scenes/render/season_palette.gd")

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
const HOURS_S := 10.8 ## horas de céu por segundo: um dia inteiro em pouco mais de dois segundos
const CALM_HOURS_S := 3.2 ## …com os clarões reduzidos nas Opções
const CLOUDS := 60.0
const EASE_S := 0.7 ## o tempo não vira de uma vez
const FALL_S := 0.9 ## um prédio se desfaz
const TURN := 0.16 ## radianos por segundo que a câmera gira em volta do corpo
const TIGHT := 0.85 ## com o braço da câmera mais curto que isto do que era, há parede atrás: ela gira para o outro lado
const MAX_STEP := 1.0 / 20.0 ## um quadro lento não faz o mundo pular
const REST_S := Vector2(0.6, 1.3) ## em quanto tempo ele para

var app
var way := -1.0 ## -1 para trás, 1 para a frente
var there := {} ## {climate, weather}: como é do outro lado (vazio = ainda não se sabe)
var _reel: Reel
var _age := 0.0
var _hour := 0.0
var _sunk: Array = [] ## [{id, node, at}]
var _yaw := 0.0
var _spin := 1.0 ## para que lado a câmera gira
var _free := 0.0 ## o braço da câmera mais longo até aqui
var _tight := false
var _dressed := false ## já com a estação e o tempo de lá
var _rest := {} ## a parada: {from, hours, seconds, age}


## `unbuilt`: os prédios que no destino ainda não existem; desfazem-se ao longo de `seconds`.
func setup(p_app, p_way: float, seconds: float, unbuilt: Array) -> void:
	name = "WorldRewind"
	process_priority = -100 # antes de o mundo se desenhar
	app = p_app
	way = p_way
	_hour = app.day_cycle.hour
	_yaw = app.rig.yaw
	_reel = Reel.new(app.world_view.npcs.clock)
	app.world_view.npcs.clock = _reel
	app.day_cycle.hold(_hour)
	hush(true)
	var buildings = app.world_view.buildings
	var gone: Array = unbuilt.map(func(id): return int(id)).filter(func(id): return buildings.nodes.has(id) and buildings.batches.has(id))
	for i in gone.size():
		buildings.batches.set_mode(gone[i], true, false, true)
		_sunk.append({"id": gone[i], "node": buildings.nodes[gone[i]], "at": EASE_S + (seconds - EASE_S - FALL_S) * i / maxf(gone.size(), 1.0)})


func calm() -> bool:
	return app.settings != null and app.settings.reduce_flash


func _process(delta: float) -> void:
	delta = minf(delta, MAX_STEP)
	_age += delta
	var force := smoothstep(0.0, EASE_S, _age)
	var before := _hour
	if _rest.is_empty():
		_hour = fposmod(_hour + way * force * delta * (CALM_HOURS_S if calm() else HOURS_S), 24.0)
	else:
		_rest.age = minf(_rest.age + delta, _rest.seconds)
		var left: float = 1.0 - _rest.age / _rest.seconds
		force *= left
		_hour = fposmod(_rest.from + way * _rest.hours * (1.0 - left * left), 24.0)
	if not there.is_empty() and not _dressed and (not _rest.is_empty() or absf(_hour - before) > 12.0): # à meia-noite ninguém vê a troca
		_dress()
	_reel.pace = way * STREET * force / 3600.0
	if way < 0.0:
		for actor in app.world_view.npcs.nodes.values():
			if is_instance_valid(actor) and actor.walk != null: # a rota só sabe procurar o trecho para a frente
				actor.walk.cursor = 0
				actor.walk.done_at = INF
	app.day_cycle.hold(_hour)
	app.world_view.weather.set_daylight(app.day_cycle.daylight())
	app.sky_life.run(way * force * CLOUDS * delta)
	if app.settings == null or app.settings.shake:
		_steer(app.rig.arm)
		app.rig.yaw += way * _spin * TURN * force * delta
		app.rig.view_yaw = app.rig.yaw
	for entry in _sunk:
		if is_instance_valid(entry.node):
			entry.node.scale.y = maxf(1.0 - smoothstep(0.0, 1.0, (_age - entry.at) / FALL_S), 0.001)


## Uma parede atrás encurta o braço, e a câmera subiria para cima da cabeça de quem viaja: antes disso ela volta por onde veio.
func _steer(arm: float) -> void:
	_free = maxf(_free, arm)
	var tight := arm < _free * TIGHT
	if tight and not _tight:
		_spin = -_spin
	_tight = tight


## A estação, a neve, as folhas e o tempo do outro lado, no mundo que ainda se vê.
func _dress() -> void:
	_dressed = true
	app.world_view.terrain.apply_season(there.climate)
	app.day_cycle.set_season(Season.season_key(there.climate))
	app.world_view._set_weather(there.weather)


## Ninguém diz o nome nem o que faz enquanto o tempo corre: nem o corpo de quem viaja, que já não é conduzido.
func hush(on: bool) -> void:
	NpcActor.labels_muted = on
	for actor in app.world_view.npcs.nodes.values():
		if is_instance_valid(actor):
			actor._refresh_label()
			actor._refresh_thought()


## Quem sai do jogo no meio da viagem (menu, outro mundo) não leva o silêncio consigo: ele vale para todas as pessoas, de qualquer mundo.
func _exit_tree() -> void:
	NpcActor.labels_muted = false


## Desacelera e para na hora `hour`.
func settle(hour: float) -> void:
	if _rest.is_empty():
		var hours := fposmod((hour - _hour) * way, 24.0)
		_rest = {"from": _hour, "hours": hours, "seconds": clampf(2.0 * hours / HOURS_S, REST_S.x, REST_S.y), "age": 0.0}
	while _rest.age < _rest.seconds:
		await get_tree().process_frame


## A viagem não aconteceu: cada coisa volta ao lugar.
func restore() -> void:
	set_process(false)
	if _reel == null or not is_instance_valid(app):
		return
	app.world_view.npcs.clock = _reel.real
	hush(false)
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
