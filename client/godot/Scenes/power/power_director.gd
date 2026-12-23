extends RefCounted
## #692 (ADR-0075): liga a projeção `power {...}` do motor (contrato do #687) ao desenho: qual efeito toca, qual forma o corpo veste e qual
## pose faz. Só reage ao que o motor projeta; a escolha é pelo `kind` do dado, nunca pelo nome do poder. Sem ninguém com poder à vista,
## `busy()` é falso e nada roda por quadro.

const Grid := preload("res://Scenes/grid.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const Transform := preload("res://Scenes/power/kinds/transform.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const HELD: Array[String] = ["aura", "beam", "tether", "shield", "eyes", "sky", "portal", "trail"] ## acabam quando o motor tira o uso
const TWO_HANDS: Array[String] = ["beam", "burst"] ## a pose de disparo pelo tipo do efeito
const ONE_HAND: Array[String] = ["projectile", "portal", "ground"]
const DASH_U := 4.5 ## u/s desenhadas: daqui para cima quem está com o poder à vista corre na pose de alta velocidade
const FLY_U := 0.8 ## u/s: no ar, mais devagar que isto é pairar
const AIR_M := 0.35 ## m: abaixo disto está no chão
const CLIMB := 6.0 ## 1/s: a altura desenhada segue a do motor
const FALL_MIN_U := 3.0 ## u/s: a descida ao pouso não amacia no fim: bate
const FIRE_HOLD_S := 0.55 ## a pose do disparo dura ao menos isto
const TETHER_UP_M := 6.0 ## a ponta da teia quando o motor só diz a célula

var layer
var _people: Dictionary = {} ## id -> estado de quem tem poder à vista


func _init(power_layer) -> void:
	layer = power_layer


func busy() -> bool:
	return not _people.is_empty()


## O observável de uma pessoa chegou ou mudou. `now_ms` = o relógio do mundo (o uso que já acabou não toca quando ela entra na cena).
func observe(id: int, actor, power: Dictionary, now_ms: float) -> void:
	var state: Variant = _people.get(id)
	if state != null and state.actor != actor:
		forget(id)
		state = null
	if power.is_empty() or layer.catalog.is_empty() or actor == null:
		if state != null:
			_settle(state)
		return
	var first: bool = state == null
	if first:
		if not _shows(power):
			return
		state = {"actor": actor, "body": PowerBody.new(actor), "aura": 0, "casts": {}, "change": 0, "fire": "", "fire_left": 0.0, "last": actor.position,
			"yaw": actor.rotation.y, "speed": 0.0, "fell": 0.0, "rising": false, "leaving": false}
		actor.power = state.body
		_people[id] = state
	state.power = power
	state.leaving = false
	_casts(state, first, now_ms)
	if state.change == 0:
		_wear(state, first)
	_aura(state)


## Quem saiu da cena: os efeitos que duram se apagam e o corpo volta ao de sempre.
func forget(id: int) -> void:
	var state: Variant = _people.get(id)
	if state == null:
		return
	_people.erase(id)
	_silence(state)
	if is_instance_valid(state.actor):
		state.body.remove()
		state.actor.power = null


func clear() -> void:
	for id in _people.keys():
		forget(id)


static func _shows(power: Dictionary) -> bool:
	return power.manifested or power.form != "" or power.charge > 0.0 or not power.casts.is_empty() or not power.air.is_empty()


## O bloco `power` sumiu do observável: volta à forma de sempre com o mesmo cuidado de uma troca.
func _settle(state: Dictionary) -> void:
	state.power = {"manifested": false, "form": "", "charge": 0.0, "casts": [], "air": {}}
	state.leaving = true
	_silence(state)
	state.change = 0
	_wear(state, false)


func _silence(state: Dictionary) -> void:
	layer.stop(state.aura)
	state.aura = 0
	for key in state.casts:
		if state.casts[key].held:
			layer.stop(state.casts[key].fx)
	state.casts.clear()


## Cada uso em curso toca uma vez (chave: efeito + início); o que o motor tirou e era contínuo se apaga.
func _casts(state: Dictionary, first: bool, now_ms: float) -> void:
	var seen: Dictionary = {}
	for cast in state.power.casts:
		var data: Variant = layer.catalog.effects.get(cast.effect)
		if data == null:
			continue
		var key := "%s@%d" % [cast.effect, cast.start]
		seen[key] = true
		if state.casts.has(key):
			continue
		if first and cast.duration > 0.0 and cast.start + cast.duration < now_ms:
			state.casts[key] = {"fx": 0, "held": false} # já tinha acabado quando a pessoa apareceu
			continue
		var spec := {"actor": state.actor, "ms": cast.duration, "loop": cast.duration <= 0.0 and data.kind in HELD, "charge": state.power.charge}
		var to: Variant = _aim(cast, data.kind, spec, state.power.air.get("anchor", -1))
		if to != null:
			spec.to = to
			if not state.actor.driven:
				state.actor.face_point = Vector3(to.x, state.actor.position.y, to.z)
		var fx: int = layer.play(cast.effect, spec)
		state.casts[key] = {"fx": fx, "held": data.kind in HELD}
		if data.kind == "transform":
			state.change = fx
		elif data.kind in TWO_HANDS or data.kind in ONE_HAND:
			state.fire = "fire" if data.kind in TWO_HANDS else "cast"
			state.fire_left = maxf(FIRE_HOLD_S, cast.duration / 1000.0 if data.kind == "beam" else 0.0)
			state.body.strike_pose(state.fire, true)
	for key in state.casts.keys():
		if not seen.has(key):
			if state.casts[key].held:
				layer.stop(state.casts[key].fx)
			state.casts.erase(key)


## Aonde vai: a pessoa (o efeito a segue) ou a célula; nada dito = para a frente.
func _aim(cast: Dictionary, kind: String, spec: Dictionary, anchor: int = -1) -> Variant:
	if kind == "tether" and anchor >= 0 and roof_of.is_valid(): # o fio prende no alto do prédio que o motor escolheu
		var roof: Variant = roof_of.call(anchor)
		if roof != null:
			return roof
	if cast.target >= 0 and node_of.is_valid():
		var other = node_of.call(cast.target)
		if other != null and is_instance_valid(other):
			spec.target = other
			if not spec.actor.driven:
				spec.actor.face_point = other.position
			return null
	if not cast.has_cell:
		return null
	var at := Grid.to_world(cast.cell)
	at.y = layer.height_under(at) + (Grid.units(TETHER_UP_M) if kind == "tether" else (0.0 if kind == "ground" else 0.6))
	return at


var node_of := Callable() ## (id) -> o boneco daquela pessoa
var roof_of := Callable() ## (id) -> Vector3: o alto da fachada do prédio; null se não está na cena


## Veste a forma que o motor diz. Com uma transformação em curso, quem chama espera o instante em que ela estoura.
func _wear(state: Dictionary, now: bool) -> void:
	var form: Dictionary = layer.catalog.forms.get(state.power.form, {})
	state.body.wear(form, now)
	_aura(state)


## A aura da forma dura enquanto a forma durar; a carga do motor a engrossa.
func _aura(state: Dictionary) -> void:
	var form: Dictionary = state.body.form
	var wanted: String = form.get("aura", "")
	var live = layer.find(state.aura) if state.aura != 0 else null
	if live != null and (live.data.id != wanted or live.leaving >= 0.0):
		layer.stop(state.aura)
		live = null
	if live == null and wanted != "":
		state.aura = layer.play(wanted, {"actor": state.actor, "loop": true, "charge": state.power.charge})
		live = layer.find(state.aura)
	if live != null:
		live.charge = state.power.charge


## Uma vez por quadro, antes de o corpo posar.
func step(delta: float, now_ms: float = 0.0) -> void:
	var started := Time.get_ticks_usec()
	for id in _people.keys():
		var state: Dictionary = _people[id]
		if not is_instance_valid(state.actor):
			_silence(state)
			_people.erase(id)
			continue
		_advance(state, delta, now_ms)
		if (state.leaving or not _shows(state.power)) and state.change == 0 and state.body.idle():
			forget(id)
	FrameCost.add("power_body", started)


func _advance(state: Dictionary, delta: float, now_ms: float) -> void:
	var body = state.body
	var actor = state.actor
	var power: Dictionary = state.power
	if state.change != 0:
		_change(state)
	if delta > 0.0:
		var moved: Vector3 = actor.position - state.last
		var v := Vector2(moved.x, moved.z).length() / delta
		state.speed = lerpf(state.speed, v if v < 60.0 else 0.0, 1.0 - exp(-8.0 * delta)) # um salto de cena não é corrida
		body.turn = lerpf(body.turn, angle_difference(state.yaw, actor.rotation.y) / delta, 1.0 - exp(-6.0 * delta))
		state.last = actor.position
		state.yaw = actor.rotation.y
	state.fire_left = maxf(0.0, state.fire_left - delta)
	_climb(state, delta, now_ms)
	if body.pose == "land":
		body.step(delta)
		return
	var next := _pose_of(state)
	if next in ["charge"]:
		body.power = maxf(power.charge, body.heat)
	else:
		body.power = clampf(state.speed / 9.0, 0.0, 1.0)
	body.strike_pose(next)
	body.step(delta)


## A transformação: o corpo carrega até ela estourar, e nesse quadro sai na forma nova.
func _change(state: Dictionary) -> void:
	var fx = layer.find(state.change)
	var k: float = fx.progress() / Transform.SWAP if fx != null else 1.0
	if k < 1.0:
		state.body.heat = k
		return
	state.change = 0
	state.body.heat = 0.0
	_wear(state, false)


## A altura do motor agora, em metros. No salto e na amarra é o arco dele, pelo relógio do mundo; no voo, a última altura projetada.
static func height_m(air: Dictionary, now_ms: float) -> float:
	if air.is_empty():
		return 0.0
	if air.kind == "flight" or air.end <= air.start:
		return air.height
	var t := clampf((now_ms - air.start) / (air.end - air.start), 0.0, 1.0)
	return 4.0 * air.apex * t * (1.0 - t)


## A altura do motor, desenhada sem degrau; do voo ao chão o corpo desce acelerado e bate.
func _climb(state: Dictionary, delta: float, now_ms: float) -> void:
	var body = state.body
	var air: Dictionary = state.power.air
	var metres := height_m(air, now_ms)
	var goal: float = Grid.units(metres) / maxf(state.actor.scale.y, 0.01) if metres > AIR_M else 0.0
	state.rising = goal > body.lift + 0.001
	if goal == body.lift:
		return
	if goal > 0.0 and air.kind != "flight": # o arco já vem liso do relógio
		body.lift = lerpf(body.lift, goal, 1.0 - exp(-24.0 * delta))
		state.fell = maxf(state.fell, body.lift)
		return
	if goal > 0.0:
		body.lift = lerpf(body.lift, goal, 1.0 - exp(-CLIMB * delta))
		state.fell = maxf(state.fell, body.lift)
		return
	body.lift = maxf(0.0, body.lift - maxf(FALL_MIN_U, body.lift * CLIMB) * delta)
	if body.lift == 0.0 and state.fell > 0.3:
		body.strike_pose("land", true)
		layer.thump(state.actor.position, clampf(state.fell * 0.06, 0.12, 0.6))
		state.fell = 0.0


func _pose_of(state: Dictionary) -> String:
	var power: Dictionary = state.power
	if state.fire_left > 0.0 and state.fire != "":
		return state.fire
	if state.change != 0 or power.charge > 0.0:
		return "charge"
	if state.body.lift > 0.02:
		if power.air.get("kind") == "tether":
			return "swing"
		if power.air.get("kind") == "leap":
			return "fly" if state.rising else "glide"
		for key in state.casts:
			var fx = layer.find(state.casts[key].fx)
			if fx != null and fx.data.kind == "tether":
				return "swing"
		if state.speed < FLY_U:
			return "hover"
		return "glide" if power.air.is_empty() else "fly"
	return "dash" if state.speed > DASH_U and (power.manifested or power.form != "") else ""
