extends RefCounted
## #1163, #1361: quem corre rápido demais para o olho comum (`blur` do observável). O corpo some e fica a passagem dele (`speed_trail.gd`); quem joga e corre também (o
## mundo devagar) o vê inteiro, com o rastro atrás. Sem ninguém assim, nenhum nó nem conta por quadro.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const Trail := preload("res://Scenes/speed/speed_trail.gd")

const MOST := 6 ## corredores com rastro inteiro ao mesmo tempo; os outros só somem da vista

var parent: Node3D
var look_of := Callable() ## (id) -> `speed_look.gd` do poder de quem corre; sem ele, só o ar deslocado
var settings = null
var _runs: Dictionary = {} ## id -> {actor, trail, on}
var _last_s := NAN


func _init(where: Node3D) -> void:
	parent = where


func busy() -> bool:
	return not _runs.is_empty()


func observe(id: int, actor, on: bool) -> void:
	var run: Variant = _runs.get(id)
	if run == null:
		if not on or actor == null or actor.driven:
			return
		run = {"actor": actor, "trail": null, "on": true}
		if _runs.size() < MOST:
			run.trail = Trail.new(actor, look_of.call(id) if look_of.is_valid() else null)
			run.trail.world = parent if "npc_nodes" in parent else null
			parent.add_child(run.trail)
		_runs[id] = run
	if run.actor != actor:
		forget(id)
		observe(id, actor, on)
		return
	run.on = on


func forget(id: int) -> void:
	var run: Variant = _runs.get(id)
	if run == null:
		return
	_runs.erase(id)
	if run.trail != null:
		run.trail.let_go()
	if is_instance_valid(run.actor):
		run.actor.blurred = false
		_pose(run.actor, 0.0)


func clear() -> void:
	for id in _runs.keys():
		forget(id)


func drawn(id: int) -> int:
	return _runs[id].trail.pieces if _runs.has(id) and _runs[id].trail != null else 0


## `now_s`: segundos do relógio do mundo.
func step(now_s: float) -> void:
	var dt := clampf(now_s - _last_s, 0.0, 0.25) if not is_nan(_last_s) else 0.0
	_last_s = now_s
	for id: int in _runs.keys():
		var run: Dictionary = _runs[id]
		var actor = run.actor
		if not is_instance_valid(actor):
			_runs.erase(id)
			if run.trail != null:
				run.trail.let_go()
			continue
		var seen: bool = NpcActor.world_share < 1.0
		var moving: bool = run.on and actor.is_moving()
		var trail = run.trail
		if trail != null:
			trail.shadowing = seen
			trail.calm = settings != null and settings.reduce_flash
			trail.lines = settings.speed_lines if settings != null else 1.0
			if "weather" in parent and parent.weather != null:
				trail.set_day(parent.weather.glow)
			trail.follow(dt, moving and actor.is_visible_in_tree())
			_pose(actor, clampf(trail.step / 3.0, 0.0, 1.0))
		actor.blurred = moving and not seen
		if actor.blurred and actor._rig != null and actor._rig.active: # ninguém o vê ganhar velocidade: já está em passada cheia
			actor._rig.gait = 1.0
			actor._rig.run = 1.0
			actor._rig.speed = maxf(actor._rig.speed, 6.0)
		if not run.on:
			forget(id)
	if _runs.is_empty():
		_last_s = NAN


static func _pose(actor, rush: float) -> void:
	if actor._rig != null:
		actor._rig.rush = rush
