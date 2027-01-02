extends RefCounted
## #1192: quem um impacto do motor está movendo (`thrown` do observável, #1191). Leva cada um pelo trajeto do motor e, de perto, solta o corpo
## (`loose_body.gd`). Sem ninguém movido não há nó nem conta por quadro (`busy()` é falso e o quadro nem chama).

const Grid := preload("res://Scenes/grid.gd")
const Path := preload("res://Scenes/loose/loose_path.gd")
const Body := preload("res://Scenes/loose/loose_body.gd")
const Prop := preload("res://Scenes/loose/loose_prop.gd")

const MOST := 8 ## corpos soltos ao mesmo tempo; quem passa disto espera a vez, com a pose de queda de sempre
const NEAR_M := 45.0
const REACH_U := 1.6 ## o que está de pé a esta distância segura os membros
const RELOOK_U := 0.4
const SLACK := 10.0 ## 1/s: o que o corpo estava longe do trajeto quando a notícia chegou some assim
const JUMP_U := 3.0 ## mais longe que isto não é atraso: aparece no lugar
const NEWS_S := 0.1 ## s de mundo de atraso da notícia que ainda se alcança correndo
const LATE_MS := 400.0 ## a queda que já acabou há mais que isto não se refaz: o corpo já está no chão
const FAST_MPS := 10.0 ## a corrida de um atleta
const FAST_PULL := 6.0 ## o tropeço a essa velocidade joga o corpo no chão, mais forte que o peso dele
const HOLD_MS := 700.0 ## de pé, espera a notícia do motor até isto

var layer: Node3D ## onde ficam as peças que caem da mão
var eye := Callable() ## () -> Vector3
var ground_of := Callable() ## (Vector3) -> altura do chão
var solids_of := Callable() ## (Vector3, alcance) -> Array[AABB]
var allowed := Callable() ## () -> bool: a opção do jogador
var carried := Callable() ## (id, células, acabou, ms de mundo em que o motor o põe no fim): o corpo do jogador vai junto
var fell := Callable() ## #1441: (corpo de quem joga, trajeto; vazio = acabou)
var clatter = null ## `LooseClatter`: o que é leve em volta
var ring = null ## #1441: `fall_ring.gd`: quanto falta para quem joga se levantar
var thump := Callable() ## (ponto, força 0..1): o choque
var gravity_m := Body.GRAVITY_M
var cost_us := 0
var _people: Dictionary = {}


func busy() -> bool:
	return not _people.is_empty() or (clatter != null and clatter.busy())


func loose_count() -> int:
	return _people.values().filter(func(s: Dictionary) -> bool: return s.body != null).size()


func state_of(id: int) -> Dictionary:
	return _people.get(id, {})


## O observável chegou ou mudou.
var own_brake := Callable() ## #1361: (id, trajeto) -> bool: quem joga já freia na tela, e para no ponto do motor


func observe(id: int, actor, path: Dictionary, now_ms: float) -> void:
	var state: Variant = _people.get(id)
	if state != null and state.actor != actor:
		forget(id)
		state = null
	if path.is_empty():
		if state != null:
			state.told = false
			_tell_fall(state.actor, {})
		return
	if actor == null or path.up <= now_ms:
		return
	if path.cause == "freada" and own_brake.is_valid() and own_brake.call(id, path):
		return
	if state != null and state.path.start == path.start:
		state.path = path # o motor pode adiantar o levantar (quem foi acudido)
		_tell_fall(actor, path)
		return
	var was: Vector3 = actor.position
	if state == null:
		state = {"actor": actor, "body": null, "props": [], "waits": false, "level": 0.0}
		_people[id] = state
	elif state.body != null and state.body.rising():
		state.body = null # apanhou ao se levantar: cai da pose em que está
		actor.loose = null
	state.path = path
	state.told = true
	state.leg = 0
	state.seen_from = Vector3.INF
	state.solids = [] as Array[AABB]
	state.done = 0.0
	state.off = Vector3.ZERO
	if path.how in ["stagger", "hold"]: # #1460: só balança: o motor não manda trajeto (x e y zerados), e segui-lo levava a pessoa golpeada para a origem do mapa
		state.off = Vector3.ZERO
		state.waits = false
		actor.routed = false
		actor.stepping = false
		_tell_fall(actor, path)
		return
	var ran: float = actor.dash_reach() # antes de o trajeto o tomar
	actor.routed = true
	actor.stepping = path.how == "step" and path.h < 0.3 # quem cai em pé não anda no ar
	var goal := _spot(state, now_ms)
	var gap := was - goal
	# o corredor que outro vê vem um trecho atrás do motor (`dash_to`): a queda dele começa até um trecho adiante do desenho
	state.off = gap if gap.length() < maxf(JUMP_U + ran, Grid.units(path.speed) * NEWS_S) else Vector3.ZERO # #1361: a 190 m/s a notícia da freada chega 8 m atrasada, e o corpo saltava
	state.waits = Path.falls(path) and now_ms < path.land + LATE_MS
	_tell_fall(actor, path)


func _tell_fall(actor, path: Dictionary) -> void:
	if fell.is_valid() and (actor.driven or path.is_empty()): # quem trocou de corpo ou morreu já não o conduz, e o anel tem de sair
		fell.call(actor, path)


func forget(id: int) -> void:
	var state: Variant = _people.get(id)
	if state == null:
		return
	_people.erase(id)
	for prop in state.props:
		prop.back()
	if is_instance_valid(state.actor):
		_tell_fall(state.actor, {})
		state.actor.loose = null
		state.actor.routed = false
		state.actor.stepping = false
		state.actor.sway = Vector3.ZERO


## #1188: quem morreu no meio da queda: o corpo solto dele, para quem o leva dali em diante (nulo se não estava solto).
func hand_over(id: int) -> Variant:
	var state: Variant = _people.get(id)
	if state == null or state.body == null or state.body.rising():
		return null
	var body = state.body
	state.body = null
	return body


func clear() -> void:
	for id in _people.keys():
		forget(id)
	if clatter != null:
		clatter.clear()


## Onde o motor tem o corpo agora (mundo, com a altura).
func _spot(state: Dictionary, now_ms: float) -> Vector3:
	var now := Path.at(state.path, now_ms)
	var flat := Vector3(now.at.x * Grid.CELL, state.actor.position.y, now.at.y * Grid.CELL)
	flat.y = ground_of.call(flat) + Grid.units(now.h)
	return flat


func step(dt: float, now_ms: float) -> void:
	var began := Time.get_ticks_usec()
	if clatter != null and clatter.busy():
		clatter.step(dt)
	var from: Vector3 = eye.call() if eye.is_valid() else Vector3.INF
	var free := MOST - loose_count()
	if free > 0:
		var waiting := _people.values().filter(func(s: Dictionary) -> bool: return s.waits and s.body == null and is_instance_valid(s.actor))
		if not waiting.is_empty():
			waiting.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return a.actor.position.distance_squared_to(from) < b.actor.position.distance_squared_to(from))
			for state: Dictionary in waiting:
				if free > 0 and _can(state, from):
					_let_loose(state)
					free -= 1
	for id: int in _people.keys():
		var state: Dictionary = _people[id]
		if not is_instance_valid(state.actor):
			_people.erase(id)
			for prop in state.props:
				prop.back()
			continue
		_move(id, state, dt, now_ms)
	cost_us = Time.get_ticks_usec() - began


func _can(state: Dictionary, from: Vector3) -> bool:
	var a = state.actor
	return a._rig != null and a._rig.active and not a.far_lod and not a.bubble and a.is_visible_in_tree() and a.position.distance_to(from) < Grid.units(NEAR_M) \
		and (not allowed.is_valid() or allowed.call())


func _let_loose(state: Dictionary) -> void:
	var a = state.actor
	var path: Dictionary = state.path
	var body := Body.new(a)
	body.out = path.out
	body.ground_of = ground_of
	var way := Vector3(path.way.x, 0.0, path.way.y)
	var fast := _fast(path)
	body.kick(way, minf(Grid.units(path.speed), 16.0 if fast else 6.0), 1.0 if fast else 0.6 / (1.0 + 1.5 * path.h)) # quem cai de cima tem mais tempo no ar: não dá a cambalhota inteira
	state.body = body
	state.waits = false
	a.loose = body
	for piece in [a._tool, a._load, a._held]:
		if piece != null and piece.is_visible_in_tree() and layer != null and state.props.size() < 2:
			state.props.append(Prop.new(piece, layer, way, Grid.units(path.speed)))


## #1361: quem cai correndo muito já vai ao chão com o embalo todo: desliza deitado, não de pé.
static func _fast(path: Dictionary) -> bool:
	return path.how == "fall" and path.speed > FAST_MPS


func _move(id: int, state: Dictionary, dt: float, now_ms: float) -> void:
	var a = state.actor
	var path: Dictionary = state.path
	if path.how in ["stagger", "hold"]:
		_sway(state, now_ms)
		if now_ms >= path.up:
			forget(id)
		return
	var now := Path.at(path, now_ms)
	state.off *= exp(-SLACK * dt)
	if state.off.length() < 0.002:
		state.off = Vector3.ZERO
	var goal := _spot(state, now_ms)
	var at: Vector3 = goal + state.off
	if at.distance_to(state.seen_from) > RELOOK_U and Path.falls(path):
		state.seen_from = at
		if solids_of.is_valid():
			state.solids.assign(solids_of.call(at, REACH_U))
		if state.body != null:
			state.body.solids = state.solids
	if now.leg != state.leg:
		if thump.is_valid() and (state.leg < path.legs.size() and path.legs[state.leg].kind == "air" or path.legs[mini(state.leg, path.legs.size() - 1)].wall):
			thump.call(at, clampf(path.speed / 12.0, 0.1, 1.0))
		state.leg = now.leg
	a.position = at
	if carried.is_valid() and a.driven:
		carried.call(id, Vector2(at.x, at.z) / Grid.CELL, false, float(path.land))
	for prop in state.props:
		prop.step(dt, Grid.units(gravity_m), ground_of, state.solids)
	if not Path.falls(path):
		_sway(state, now_ms)
		if now_ms >= path.up:
			_finish(id, state)
		return
	var body = state.body
	if body == null:
		if now_ms >= path.up:
			_finish(id, state)
		return
	var root := Vector3(at.x, at.y - Grid.units(now.h), at.z)
	if body.solids != state.solids:
		body.solids = state.solids
	var rise: float = path.up - Body.RISE_MS
	if now_ms < rise:
		body.guard = 1.0 if now.kind == "air" else move_toward(body.guard, 0.0, dt * 2.0)
		body.fall(dt, root, Grid.units(now.h), now.kind == "air", Grid.units(gravity_m) * (FAST_PULL if _fast(path) else 1.0))
	elif now_ms < path.up:
		var first: bool = not body.rising()
		body.rise((now_ms - rise) / Body.RISE_MS, root)
		if first:
			_turn(a, body.rise_yaw())
	else:
		if body.weight >= 1.0 and state.told and now_ms < path.up + HOLD_MS and String(a.get_meta("body_pose", "")) != "": # o motor já o tem de pé; a notícia ainda não chegou
			body.rise(1.0, root)
		else:
			body.rise(1.0, root)
			body.weight = move_toward(body.weight, 0.0, dt / Body.RISE_S)
			for prop in state.props:
				prop.back()
			state.props = []
		if body.weight <= 0.0:
			_finish(id, state)
			return
	if body.weight >= 1.0:
		body.draw()


func _turn(a, yaw: float) -> void:
	if a.driven: # o rumo do jogador é da câmera
		return
	a.rotation.y = yaw
	if not is_nan(a.rest_yaw):
		a.rest_yaw = yaw


## Quem balança ou dá passos: o corpo todo pende para onde foi empurrado e volta.
func _sway(state: Dictionary, now_ms: float) -> void:
	var path: Dictionary = state.path
	var k := clampf((now_ms - path.start) / maxf(path.up - path.start, 1.0), 0.0, 1.0)
	var lean := minf(path.speed * 0.16, 0.42) * sin(PI * sqrt(k))
	if path.cause == "freada": # #1361: quem freia de propósito se joga para trás, sem balançar
		lean *= -0.5
	state.actor.sway = Vector3(path.way.y, 0.0, -path.way.x) * lean


func _finish(id: int, state: Dictionary) -> void:
	var a = state.actor
	var driven: bool = a.driven
	var end := Vector2(a.position.x, a.position.z) / Grid.CELL
	forget(id)
	a.leave_route()
	if driven and carried.is_valid():
		carried.call(id, end, true, float(state.path.land))
