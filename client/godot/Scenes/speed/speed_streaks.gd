extends RefCounted
## #1163, #1361: quem corre rápido demais para o olho comum (`blur` do observável). O corpo some e fica a passagem dele (`speed_trail.gd`); quem joga e corre também (o
## mundo devagar) o vê inteiro, com o rastro atrás. Sem ninguém assim, nenhum nó nem conta por quadro.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const Trail := preload("res://Scenes/speed/speed_trail.gd")
const Grid := preload("res://Scenes/grid.gd")

const Clock := preload("res://Scenes/speed/speed_clock.gd")
const Marks := preload("res://Scenes/speed/speed_marks.gd")

const MOST := 6 ## corredores com rastro inteiro ao mesmo tempo: os mais perto da câmera; os outros deixam um risco (`speed_marks.gd`)
const SHARE_S := 0.4 ## s de mundo entre uma repartição das vagas e outra
const NEARER := 0.75 ## só troca de dono se o outro está bem mais perto: a vaga não fica indo e voltando

var parent: Node3D
var look_of := Callable() ## (id) -> `speed_look.gd` do poder de quem corre; sem ele, só o ar deslocado
var settings = null
var _runs: Dictionary = {} ## id -> {actor, trail, on}
var _last_s := NAN
var _marks: Marks
var _shared := 0.0


func _init(where: Node3D) -> void:
	parent = where


func busy() -> bool:
	return not _runs.is_empty()


func observe(id: int, actor, on: bool) -> void:
	var run: Variant = _runs.get(id)
	if actor != null and actor.driven: # quem joga vê o próprio corpo: o rastro dele é o de `speed_feel.gd`
		forget(id)
		return
	if run == null:
		if not on or actor == null or actor.driven:
			return
		run = {"actor": actor, "trail": null, "on": true, "moving": false, "at": actor.position, "way": Vector3.ZERO, "mps": 0.0}
		if holders() < MOST:
			_give(id, run)
		_runs[id] = run
	if run.actor != actor:
		forget(id)
		observe(id, actor, on)
		return
	run.on = on


func _look(id: int) -> Variant:
	return look_of.call(id) if look_of.is_valid() else null


func _give(id: int, run: Dictionary) -> void:
	run.trail = Trail.new(run.actor, _look(id))
	run.trail.world = parent if "npc_nodes" in parent else null
	parent.add_child(run.trail)


## Quantos têm o rastro inteiro agora.
func holders() -> int:
	return _runs.values().filter(func(run: Dictionary) -> bool: return run.trail != null).size()


## As vagas do rastro inteiro vão para quem está mais perto da câmera; a que ficou livre passa adiante.
func _share_out() -> void:
	var waiting := _runs.keys().filter(func(id: int) -> bool: return _runs[id].trail == null and is_instance_valid(_runs[id].actor))
	if waiting.is_empty():
		return
	var camera := parent.get_viewport().get_camera_3d() if parent.is_inside_tree() else null
	var eye := camera.global_position if camera != null else Vector3.ZERO
	var far := func(id: int) -> float: return eye.distance_to(_runs[id].actor.position)
	waiting.sort_custom(func(a: int, b: int) -> bool: return far.call(a) < far.call(b))
	var free := MOST - holders()
	while free > 0 and not waiting.is_empty():
		var next: int = waiting.pop_front()
		_give(next, _runs[next])
		free -= 1
	if waiting.is_empty():
		return
	var last := -1 # uma troca por vez
	for id: int in _runs:
		if _runs[id].trail != null and is_instance_valid(_runs[id].actor) and (last == -1 or far.call(id) > far.call(last)):
			last = id
	if last != -1 and far.call(waiting[0]) < far.call(last) * NEARER:
		_runs[last].trail.let_go()
		_runs[last].trail = null
		_give(waiting[0], _runs[waiting[0]])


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
	if _marks != null and is_instance_valid(_marks):
		_marks.queue_free()
	_marks = null


## Quantos riscos baratos estão à vista.
func marked() -> int:
	return _marks.multimesh.visible_instance_count if _marks != null else 0


func drawn(id: int) -> int:
	return _runs[id].trail.pieces if _runs.has(id) and _runs[id].trail != null else 0


## `now_s`: segundos do relógio do mundo.
func step(now_s: float) -> void:
	var dt := clampf(now_s - _last_s, 0.0, 0.25) if not is_nan(_last_s) else 0.0
	_last_s = now_s
	_shared += dt
	if _shared >= SHARE_S and holders() < _runs.size():
		_shared = 0.0
		_share_out()
	if _marks != null:
		_marks.begin()
	for id: int in _runs.keys():
		var run: Dictionary = _runs[id]
		var actor = run.actor
		if not is_instance_valid(actor):
			_runs.erase(id)
			if run.trail != null:
				run.trail.let_go()
			continue
		var seen: bool = NpcActor.world_share < 1.0
		var moving: bool = (run.on or actor.dashing()) and (run.moving if Clock.stopped() else actor.is_moving()) # na pausa, a passagem fica como estava
		run.moving = moving
		if dt > 0.0:
			var moved: Vector3 = actor.position - run.at
			moved.y = 0.0
			run.at = actor.position
			if moved.length() > 0.002 and (moved.length() < 8.0 or actor.dashing() or actor.walk != null):
				run.way = moved.normalized()
				run.mps = lerpf(run.mps, moved.length() * Grid.cell_meters / dt, 0.3)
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
		if actor.blurred and actor.is_visible_in_tree() and (trail == null or trail.pieces == 0):
			if _marks == null:
				_marks = Marks.new()
				parent.add_child(_marks)
			_marks.put(actor, run.way, run.mps, _look(id))
		if not run.on and not actor.dashing(): # o motor já o parou, mas o desenho ainda faz o último trecho
			forget(id)
	if _marks != null:
		_marks.end()
	if _runs.is_empty():
		clear()
		_last_s = NAN


static func _pose(actor, rush: float) -> void:
	if actor._rig != null:
		actor._rig.rush = rush
