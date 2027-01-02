extends RefCounted
## #692 (ADR-0075): liga a projeção `power {...}` do motor (contrato do #687) ao desenho: qual efeito toca, qual forma o corpo veste e qual
## pose faz. Só reage ao que o motor projeta; a escolha é pelo `kind` do dado, nunca pelo nome do poder. Sem ninguém com poder à vista,
## `busy()` é falso e nada roda por quadro.

const WeakView := preload("res://Scenes/power/weak_view.gd")
const Gear := preload("res://Scenes/power/power_gear.gd")
const Grid := preload("res://Scenes/grid.gd")
const Room := preload("res://Scenes/power/power_room.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const Climb := preload("res://Scenes/power/power_climb.gd")
const Transform := preload("res://Scenes/power/kinds/transform.gd")
const Landing := preload("res://Scenes/power/power_landing.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")

const HELD: Array[String] = ["aura", "beam", "tether", "shield", "eyes", "sky", "portal", "trail"] ## acabam quando o motor tira o uso
const TWO_HANDS: Array[String] = ["beam", "burst"] ## a pose de disparo pelo tipo do efeito
const ONE_HAND: Array[String] = ["projectile", "portal", "ground", "tether"]
const DASH_U := 4.5 ## u/s desenhadas: daqui para cima quem está com o poder à vista corre na pose de alta velocidade
const FLY_U := 0.8 ## u/s: no ar, mais devagar que isto é pairar
const AIR_M := 0.35 ## m: abaixo disto está no chão
const CLIMB := 6.0 ## 1/s: a altura desenhada segue a do motor
const FALL_MIN_U := 3.0 ## u/s: a descida ao pouso não amacia no fim: bate
const FIRE_HOLD_S := 0.55 ## a pose do disparo dura ao menos isto
const THROW_S := 0.30 ## e a de quem lança o fio, só isto: em seguida o corpo pende dele
const LEAD_MS := 150.0 ## a pose do disparo começa antes de ele sair: o braço já está à frente nesse instante
const CUT_MS := 400.0 ## o motor tirou o uso a menos disto do golpe: ele aconteceu (o relógio daqui é que vinha atrás); antes, foi interrompido
const STRIKE_MS := 250.0 ## sem a hora do motor: do disparo ao golpe
const SHORT_MS := 300.0 ## o que sobra do uso depois do golpe é curto demais para um estouro: vale a duração do dado
const FIRST_MS := 1500.0 ## o primeiro uso de quem acabou de mostrar poder chega atrasado: acabou a menos disto, ainda se vê
const AT_HIT: Array[String] = ["burst", "ground"] ## estouram onde e quando o golpe chega
const REACH_U := 2.2 ## em volta do corpo: o que a pose mais larga alcança, com folga para um quadro de voo
const RELOOK_U := 0.5 ## andou isto: olha de novo o que está em volta
const UPRIGHT_S := 0.35 ## sem lugar para voar deitado, fica em pé ao menos isto (não pisca entre as duas)
const THREAD_LOOKS := 7 ## pontos do balanço de que se confere o fio
const TETHER_UP_M := 6.0 ## a ponta da teia quando o motor só diz a célula

const DEV_ID := -2 ## quem os passos de desenvolvimento mexem, sem uso no motor

var layer
var woke := Callable() ## (há alguém com poder à vista): avisado só quando muda; o resto do jogo não pergunta a cada quadro
var carried := Callable() ## #1504: (id, células, até que hora do mundo): o arco leva o corpo do jogador; -INF = acabou antes da hora
var _told := false
var landing = null ## #1019: o anel de onde o corpo do jogador vai pousar; nasce no primeiro salto
var _people: Dictionary = {} ## id -> estado de quem tem poder à vista


func _init(power_layer) -> void:
	layer = power_layer


func busy() -> bool:
	return not _people.is_empty()


func _tell() -> void:
	if _told != busy():
		_told = busy()
		if not _told:
			_mark({}) # sem ninguém, ninguém mais passa por `step`
		if woke.is_valid():
			woke.call(_told)


## O observável de uma pessoa chegou ou mudou. `now_ms` = o relógio do mundo (o uso que já acabou não toca quando ela entra na cena).
func observe(id: int, actor, power: Dictionary, now_ms: float) -> void:
	var state: Variant = _people.get(id)
	if state != null and state.actor != actor:
		forget(id)
		state = null
	var braced := 0.0
	var spare := _spare(actor)
	if id > DEV_ID and _people.has(spare): # quem se concentrava passou a ter poder à vista: um estado só por corpo
		braced = _people[spare].brace
		forget(spare)
	if layer.catalog.is_empty() and id > DEV_ID and not power.is_empty(): # cenário sem `Presentation`: só o corpo fora do chão, que é do motor
		power = {"manifested": false, "form": "", "charge": 0.0, "energy": 0.0, "energy_max": 0.0, "casts": [], "air": power.air}
	if power.is_empty() or actor == null:
		if state != null:
			_settle(state)
		return
	var first: bool = state == null
	if first:
		if not _shows(power):
			return
		state = {"actor": actor, "body": PowerBody.new(actor), "aura": 0, "casts": {}, "change": 0, "fire": "", "fire_left": 0.0, "last": actor.position,
			"yaw": actor.rotation.y, "speed": 0.0, "fell": 0.0, "rising": false, "leaving": false, "seen_from": Vector3.INF, "upright": 0.0, "wind": 0.0, "brace": braced, "seen": false, "hurried": false}
		actor.power = state.body
		_people[id] = state
		_tell()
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
	_tell()
	Gear.drop(state)
	_silence(state)
	if is_instance_valid(state.actor):
		_hurry(state, false)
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
	state.body.heat = 0.0 # a transformação que o motor cortou no meio não deixa o corpo aceso
	_wear(state, false)


func _silence(state: Dictionary) -> void:
	layer.stop(state.aura)
	state.aura = 0
	for key in state.casts:
		if state.casts[key].held:
			layer.stop(state.casts[key].fx)
	state.casts.clear()


## Cada uso em curso toca uma vez (chave: efeito + início); o que o motor tirou e era contínuo se apaga. Com o instante do motor
## (`releaseMs`, `hitMs`) o disparo espera a hora dele, e o que estoura no alvo espera o golpe chegar.
func _casts(state: Dictionary, first: bool, now_ms: float) -> void:
	var seen: Dictionary = {}
	for cast in state.power.casts:
		var data: Variant = layer.catalog.effects.get(cast.effect)
		if data == null:
			continue
		var key := "%s@%d" % [cast.effect, cast.start]
		cast = _timed(cast, data.kind)
		seen[key] = true
		if state.casts.has(key):
			if state.casts[key].when > 0.0:
				state.casts[key].cast = cast # o ponto e a hora do golpe chegam quando ele sai
				state.casts[key].when = _when(cast, data.kind)
			elif state.casts[key].has("cast"):
				_go_on(state, state.casts[key], cast, data.kind, now_ms)
			continue
		if first and cast.duration > 0.0 and cast.start + cast.duration + FIRST_MS < now_ms:
			state.casts[key] = {"fx": 0, "held": false, "when": 0.0} # já tinha acabado quando a pessoa apareceu
			continue
		state.casts[key] = {"fx": 0, "held": data.kind in HELD and not cast.guessed, "when": _when(cast, data.kind), "cast": cast, "posed": false}
		_due(state, state.casts[key], now_ms)
	for key in state.casts.keys():
		if not seen.has(key):
			var entry: Dictionary = state.casts[key]
			if entry.when > 0.0 and entry.when - now_ms < CUT_MS:
				_launch(state, entry, now_ms)
			if entry.held:
				layer.stop(entry.fx)
			state.casts.erase(key)


## #1452: o poder que se segura não acaba: o motor estica o mesmo uso e diz a mira de agora. O feixe segue vivo e vai para ela; o que estoura
## (o sopro) sai outra vez a cada duração. A pose do disparo fica enquanto dura.
func _go_on(state: Dictionary, entry: Dictionary, cast: Dictionary, kind: String, now_ms: float) -> void:
	var before: Dictionary = entry.cast
	if cast.duration <= before.duration and cast.target == before.target and cast.get("cell") == before.get("cell"):
		return
	if not entry.has("base"):
		entry.base = maxf(before.duration, 60.0)
		entry.again = now_ms + entry.base
	entry.cast = cast.merged({"guessed": before.guessed, "hit_at": null}, true) # o ponto do primeiro golpe já passou: vale a mira de agora
	var left: float = (cast.start + cast.duration - now_ms) / 1000.0
	state.body.aim = _target(state, entry.cast, kind)
	if kind in TWO_HANDS or kind in ONE_HAND:
		state.fire_left = maxf(state.fire_left, minf(left, FIRE_HOLD_S))
	var spec := {"actor": state.actor}
	var to: Variant = _aim(entry.cast, kind, spec)
	if kind in HELD:
		entry.held = true
		layer.go_on(entry.fx, left, spec.get("target") if to == null else null, to)
	elif now_ms >= entry.again:
		entry.again = now_ms + entry.base
		entry.fx = layer.play(cast.effect, {"actor": state.actor, "ms": entry.base, "charge": state.power.charge}.merged(spec).merged({} if to == null else {"to": to}))


## Sem a hora do motor, o que bate (explosão, marca no chão, feixe) bate no fim do uso: quem usa se prepara e dispara a tempo disso.
static func _timed(cast: Dictionary, kind: String) -> Dictionary:
	var out := cast.duplicate()
	out.guessed = cast.duration > 0.0 and cast.get("hit", 0.0) <= 0.0 and (kind in AT_HIT or kind == "beam")
	if out.guessed:
		out.hit = cast.start + cast.duration
		out.release = maxf(maxf(cast.get("release", 0.0), cast.start), out.hit - STRIKE_MS)
	return out


## O instante do mundo em que o efeito aparece; 0 = já (o motor não marcou hora).
static func _when(cast: Dictionary, kind: String) -> float:
	var release: float = cast.get("release", 0.0)
	if kind in AT_HIT and cast.get("hit", 0.0) > 0.0:
		return cast.hit
	return release if kind in TWO_HANDS or kind in ONE_HAND or kind in ["tether", "breath"] else 0.0


## Chegou a hora? A pose do disparo entra um pouco antes dele; o golpe que estoura longe já sai com a mão estendida.
func _due(state: Dictionary, entry: Dictionary, now_ms: float) -> void:
	var data: Dictionary = layer.catalog.effects[entry.cast.effect]
	var release: float = entry.cast.get("release", 0.0)
	if not entry.posed and now_ms >= release - LEAD_MS:
		entry.posed = true
		if (data.kind in TWO_HANDS or data.kind in ONE_HAND) and not data.get("socket", "") in ["eyes", "chest"]: # #1440: o que sai dos olhos não levanta a mão
			state.body.aim = _target(state, entry.cast, data.kind)
			_strike(state, data.kind, entry.cast.duration / 1000.0 if data.kind == "beam" else 0.0)
	if now_ms >= entry.when:
		_launch(state, entry, now_ms)


func _strike(state: Dictionary, kind: String, seconds: float) -> void:
	state.body.other_hand = state.actor.driven and open_side.is_valid() and open_side.call() # a outra mão ficaria escondida atrás do corpo
	state.fire = "fire" if kind in TWO_HANDS else "cast"
	state.fire_left = maxf(THROW_S if kind == "tether" else FIRE_HOLD_S, seconds)
	state.body.strike_pose(state.fire, true)


## #1167: o corpo se concentra (`k` 0..1) por algo que não é um uso de poder à vista, como abrir uma passagem; 0 = solta.
func brace(actor, k: float) -> void:
	for id in _people:
		if _people[id].actor == actor and id > DEV_ID:
			_people[id].brace = k
			return
	if k > 0.0:
		observe(_spare(actor), actor, {"manifested": false, "form": "", "charge": k, "energy": 0.0, "energy_max": 0.0, "casts": [], "air": {}}, 0.0)
	elif _people.has(_spare(actor)):
		observe(_spare(actor), actor, {}, 0.0)


## O lugar de um corpo que se mexe sem poder à vista (`DEV_ID` ou abaixo): o que já é dele, ou o primeiro livre. Dois podem abrir passagem juntos.
func _spare(actor) -> int:
	var id := DEV_ID
	while _people.has(id):
		if is_instance_valid(_people[id].actor) and _people[id].actor == actor:
			return id
		id -= 1
	return id


## #1167: cai e se levanta, como quem pousa mal.
func fall(actor) -> void:
	brace(actor, 0.01)
	for state in _people.values():
		if state.actor == actor:
			state.body.strike_pose("land", true)
	brace(actor, 0.0)


## O gesto do disparo sem uso do motor (os passos de desenvolvimento): o corpo volta ao de sempre depois dele.
func gesture(actor, kind: String, seconds: float) -> void:
	if not (kind in TWO_HANDS or kind in ONE_HAND):
		return
	var mine: Array = _people.values().filter(func(state: Dictionary) -> bool: return state.actor == actor)
	if mine.is_empty():
		var spare := _spare(actor)
		observe(spare, actor, {"manifested": true, "form": "", "charge": 0.0, "energy": 0.0, "energy_max": 0.0, "casts": [], "air": {}}, 0.0)
		mine = [_people[spare]]
		mine[0].power.manifested = false
		mine[0].leaving = true
	_strike(mine[0], kind, seconds)


func _launch(state: Dictionary, entry: Dictionary, now_ms: float) -> void:
	var cast: Dictionary = entry.cast
	var data: Dictionary = layer.catalog.effects[cast.effect]
	var end: float = cast.start + cast.duration
	var left: float = cast.duration if entry.when <= 0.0 else maxf(end - entry.when, 0.0)
	if cast.guessed or data.kind in AT_HIT and entry.when > 0.0 and left < SHORT_MS:
		left = 0.0
	var spec := {"actor": state.actor, "ms": left, "loop": cast.duration <= 0.0 and data.kind in HELD, "charge": state.power.charge}
	var out: float = maxf(cast.get("release", 0.0), cast.start)
	var hit: float = cast.get("hit", 0.0)
	if data.kind == "projectile" and hit <= 0.0 and cast.duration > 0.0:
		hit = end # sem a hora do golpe, chega no fim do uso
	if hit > out:
		spec.plan = {"start": out, "hit": hit}
		if data.kind == "projectile":
			spec.ms = maxf(hit - maxf(now_ms, out), 60.0)
	entry.when = 0.0
	var to: Variant = _thread(state, spec, now_ms) if data.kind == "tether" else null
	if to == null:
		to = _aim(cast, data.kind, spec)
	if to != null:
		spec.to = to
		if not state.actor.driven:
			state.actor.face_point = Vector3(to.x, state.actor.position.y, to.z)
	entry.fx = layer.play(cast.effect, spec)
	if data.kind == "transform":
		state.change = entry.fx


## Onde o fio prende: no ponto da borda que o motor escolheu, rente por fora, se dele o fio fica livre do prédio em todo o balanço; senão no
## mais perto dele que fique (`power_room.thread`). Nulo = não é uma amarra do motor.
func _thread(state: Dictionary, spec: Dictionary, now_ms: float) -> Variant:
	var air: Dictionary = state.power.air
	var actor = state.actor
	var wish: Variant = null
	if air.get("hold") != null:
		var held := Grid.on_ground(Vector3(air.hold.x * Grid.CELL, 0.0, air.hold.z * Grid.CELL), Grid.units(air.hold.y) - Room.HOOK_DOWN) # #308: o motor conta do chão dali
		spec.normal = (actor.position - held).slide(Vector3.UP).normalized()
		wish = held + spec.normal * (Room.TRIM + Room.HOOK_OUT)
	if air.get("anchor", -1) < 0 or not thread_of.is_valid():
		return wish
	var path: Array = []
	var land: Vector3 = Grid.to_world(air.to) if air.get("to") != null else actor.position
	for i in THREAD_LOOKS:
		var t := float(i) / (THREAD_LOOKS - 1)
		var at: Vector3 = (actor.position as Vector3).lerp(land, t)
		path.append(Grid.on_ground(at, Grid.units(height_m(air, lerpf(maxf(now_ms, air.start), air.end, t))) + 0.8 * actor.scale.y))
	var found: Dictionary = thread_of.call(air.anchor, path, wish)
	if found.is_empty():
		return wish
	spec.solids = found.solids # se o balanço o levar para dentro de uma parede, a camada o solta
	for key in ["normal", "room"]:
		if found.has(key):
			spec[key] = found[key] # a teia se abre na parede (ou na borda do beiral) em que o fio bateu
	return found.at


## O mesmo ponto, só para o corpo se virar para ele; nulo = para a frente.
func _target(state: Dictionary, cast: Dictionary, kind: String) -> Variant:
	var spec := {"actor": state.actor}
	var to: Variant = _aim(cast, kind, spec)
	return spec.target.position if to == null and spec.get("target") != null else to


## Aonde vai: o ponto em que o motor parou o golpe, a pessoa (o efeito a segue) ou a célula; nada dito = para a frente.
func _aim(cast: Dictionary, kind: String, spec: Dictionary) -> Variant:
	var stop: Variant = cast.get("hit_at")
	if stop != null:
		if cast.target >= 0 and node_of.is_valid():
			spec.target = node_of.call(cast.target) # o escudo dela responde se o golpe chegou nela
		var point := Grid.on_ground(Vector3(stop.x * Grid.CELL, 0.0, stop.z * Grid.CELL))
		var high := Grid.units(stop.y) # a altura do motor já conta o andar
		point.y = layer.height_under(point + Vector3(0, high, 0)) if kind == "ground" else layer.height_under(point) + high
		return point
	if cast.target >= 0 and node_of.is_valid():
		var other = node_of.call(cast.target)
		if other != null and is_instance_valid(other):
			spec.target = other
			if not spec.actor.driven:
				spec.actor.face_point = other.position
			return null
	if not cast.has_cell:
		return null
	var at: Vector3 = Grid.flat(cast.cell, Room.at_of(spec.actor).y) # quem mira no andar de cima mira no piso dele
	at.y = layer.height_under(at) + (Grid.units(TETHER_UP_M) if kind == "tether" else (0.0 if kind == "ground" else 0.6))
	return at


var open_side := Callable() ## () -> bool: a câmera do jogador mostra o lado de x negativo do corpo que ele conduz
var node_of := Callable() ## (id) -> o boneco daquela pessoa
var thread_of := Callable() ## (id, caminho, ponto do motor) -> {at, solids, normal, room}: onde o fio prende na borda do prédio (`power_room.thread`)
var solids_of := Callable() ## (Vector3, alcance) -> o que está de pé em volta (`power_room.gd`)
var building_at := Callable() ## #953: (id) -> o prédio desenhado que a pessoa escala
var roof_at := Callable() ## #953: (Vector3) -> a altura do telhado sob o ponto; NAN = nenhum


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
			live.memory.form = true # #1361: a chama da forma sai da frente de quem corre
	if live != null:
		live.charge = state.power.charge


## Uma vez por quadro, antes de o corpo posar.
func step(delta: float, now_ms: float = 0.0) -> void:
	var started := Time.get_ticks_usec()
	var calm: bool = layer.read_calm()
	var arc: Dictionary = {}
	for id in _people.keys():
		var state: Dictionary = _people[id]
		state.body.calm = calm
		if not is_instance_valid(state.actor):
			_silence(state)
			_people.erase(id)
			_tell()
			continue
		_advance(state, delta, now_ms)
		Gear.step(self, state, now_ms) # #1504: o cabo do gancho e a capa do planar
		if state.actor.driven and state.power.air.get("to") != null and now_ms < state.power.air.end:
			arc = state.power.air
		_carry(id, state, now_ms)
		if (state.leaving or not _shows(state.power)) and state.change == 0 and state.body.idle():
			forget(id)
	_mark(arc)
	FrameCost.add("power_body", started)


## #1504: o motor só põe o corpo de quem joga no destino quando o salto, o planar ou a amarra acaba; até lá ele ficava parado na tela e pulava
## no fim. No relógio do mundo, vai de onde estava até lá.
func _carry(id: int, state: Dictionary, now_ms: float) -> void:
	var air: Dictionary = state.power.air
	var flies: bool = carried.is_valid() and state.actor.driven and air.get("kind", "") in ["leap", "tether"] and air.get("to") != null and now_ms >= air.start and now_ms < air.end
	if state.has("arc") and (not flies or state.arc.start != air.start):
		if now_ms < state.arc.end: # derrubado no meio do caminho: volta a valer a posição do motor
			carried.call(id, state.arc.from, -INF)
		state.erase("arc")
	if not flies:
		return
	if not state.has("arc"):
		state.arc = {"start": air.start, "end": air.end, "seen": now_ms, "from": Vector2(state.actor.position.x, state.actor.position.z) / Grid.CELL}
	carried.call(id, (state.arc.from as Vector2).lerp(Vector2(air.to) + Vector2(0.5, 0.5), inverse_lerp(state.arc.seen, air.end, now_ms)), air.end)


## #1019: o anel no lugar em que o arco do jogador acaba; vazio = não está em arco nenhum.
func _mark(arc: Dictionary) -> void:
	if arc.is_empty():
		if landing != null and is_instance_valid(landing):
			landing.visible = false
		return
	if landing == null or not is_instance_valid(landing):
		landing = Landing.new()
		layer.add_child(landing)
	landing.mark(arc.to, arc.get("to_height", 0.0), layer.height_under, roof_at)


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
	state.wind = state.brace
	for entry in state.casts.values():
		if entry.when > 0.0:
			var release: float = entry.cast.get("release", 0.0)
			if now_ms < release - LEAD_MS:
				state.wind = clampf((now_ms - entry.cast.start) / maxf(release - entry.cast.start, 1.0), 0.05, 1.0)
				body.aim = _target(state, entry.cast, layer.catalog.effects[entry.cast.effect].kind)
			_due(state, entry, now_ms)
	if state.wind <= 0.0 and state.fire_left <= 0.0:
		body.aim = null
	_climb(state, delta, now_ms)
	state.seen = true
	_look_around(state, delta)
	if body.pose == "land" and not body.on_wall():
		body.step(delta)
		return
	var next := _pose_of(state)
	if next in ["fly", "glide"] and (state.upright > 0.0 or body.cramped(next)):
		if state.upright <= 0.0 or body.cramped(next):
			state.upright = UPRIGHT_S
		next = "hover"
	elif next == "dash" and body.cramped(next):
		next = ""
	_hurry(state, next == "dash")
	if next == "dash" and body._rigged(): # #1361: com as juntas quem corre é a passada de sempre (cotovelo dobrado, punho junto ao corpo); a pose abria os braços como asas
		next = ""
	var weak := WeakView.slumps(power.get("weak", {})) if next == "" and state.speed < WeakView.STILL_MPS else 0.0 # #1369: parado e sem força, o corpo cede
	if weak > 0.0:
		next = "weak"
		body.power = weak
	elif next == "charge":
		body.power = maxf(maxf(power.charge, body.heat), state.wind)
	else:
		body.power = clampf(state.speed / 9.0, 0.0, 1.0)
	body.strike_pose(next)
	body.step(delta)


## #1361: quem corre por poder corre com a passada de quem corre. O corpo do jogador já ouve isso do motor.
func _hurry(state: Dictionary, on: bool) -> void:
	if state.hurried and not on:
		state.actor.running = false
	elif on and not state.actor.driven:
		state.actor.running = true
	state.hurried = on and not state.actor.driven


## O que está de pé em volta de quem está em pose ou no ar; olhado de novo quando o corpo anda.
func _look_around(state: Dictionary, delta: float) -> void:
	state.upright = maxf(0.0, state.upright - delta)
	var body = state.body
	if not solids_of.is_valid():
		return
	if body.pose == "" and body.lift == 0.0 and body._now.is_empty() and state.fire_left <= 0.0 and state.speed < DASH_U and state.change == 0 and state.power.charge <= 0.0 and state.wind <= 0.0:
		body.solids = []
		state.seen_from = Vector3.INF
	elif state.seen_from.distance_to(state.actor.position) > RELOOK_U:
		state.seen_from = state.actor.position
		var at := Room.at_of(state.actor)
		body.solids = solids_of.call(at, REACH_U)
		var mine: Variant = building_at.call(body.climb.id) if body.climb != null and body.climb.mode != "" and building_at.is_valid() else null
		if mine != null: # #953: do prédio em que está agarrado cuida a escalada
			var own: Array = Room.solids_of(mine)
			body.solids = body.solids.filter(func(solid: Array) -> bool: return not own.any(func(one: Array) -> bool: return is_same(one, solid)))
		body.solids = body.solids.map(Room._raised.bind(state.actor.position.y - at.y)) # #308: o corpo se mede no plano em que foi posto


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


## A altura do motor agora, em metros. No salto, na amarra e no voo que sobe ou desce, a conta dele pelo relógio do mundo (#1361: a
## altura projetada vem em degraus, e o corpo subia aos saltos); parado no ar, a última projetada.
static func height_m(air: Dictionary, now_ms: float) -> float:
	if air.is_empty():
		return 0.0
	if air.end <= air.start or air.kind == "flight" and air.get("from_height", 0.0) + air.get("to_height", 0.0) <= 0.0:
		return air.height
	var t := clampf((now_ms - air.start) / (air.end - air.start), 0.0, 1.0)
	return air.get("from_height", 0.0) * (1.0 - t) + air.get("to_height", 0.0) * t + 4.0 * air.apex * t * (1.0 - t)


## A altura do motor, desenhada sem degrau; do voo ao chão o corpo desce acelerado e bate.
func _climb(state: Dictionary, delta: float, now_ms: float) -> void:
	var body = state.body
	var air: Dictionary = state.power.air
	if (body.climb != null or air.get("kind", "") in Climb.KINDS) and _scale(state, delta):
		return
	var metres := height_m(air, now_ms)
	var body_at := Room.at_of(state.actor)
	body.high = maxf(body_at.y - Grid.lift_at(body_at.x, body_at.z), 0.0) / maxf(state.actor.scale.y, 0.01) if not air.get("route", []).is_empty() else 0.0
	if not air.get("route", []).is_empty(): # a viagem de um NPC: a rota desenhada já traz a altura (`npc_renderer._apply_route`)
		metres = 0.0
	var goal: float = Grid.units(metres) / maxf(state.actor.scale.y, 0.01) if metres > AIR_M else 0.0
	if goal > 0.0 and air.kind != "flight" and air.get("from_height", 0.0) + air.get("to_height", 0.0) > 0.0 and roof_at.is_valid(): # #953: sai de um telhado ou pousa nele: a água pode ser mais alta que a parede
		var tread: float = roof_at.call(state.actor.position)
		if not is_nan(tread):
			var low: float = (tread - state.actor.position.y) / maxf(state.actor.scale.y, 0.01)
			goal = maxf(goal, low)
			body.lift = maxf(body.lift, low)
	state.rising = goal > body.lift + 0.001
	if goal == body.lift:
		return
	if goal > 0.0 and air.kind == "rail": # #1505: no vagão, de pé no piso dele
		body.lift = goal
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
		layer.thump(Room.at_of(state.actor), clampf(state.fell * 0.06, 0.12, 0.6))
		state.fell = 0.0


## #953: na parede e no telhado o lugar do corpo sai do prédio desenhado. Devolve se já está posto; falso = a altura é a do motor.
func _scale(state: Dictionary, delta: float) -> bool:
	var body = state.body
	var air: Dictionary = state.power.air
	if body.climb == null:
		body.climb = Climb.new()
	var mode: String = body.climb.mode
	if mode == "" and state.seen: # estava à vista: sai do ponto em que foi desenhado
		body.climb.start_at(body.drawn_at())
	var held: bool = body.climb.step(state.actor, air, building_at.call(air.anchor) if building_at.is_valid() and air.has("anchor") else null, delta)
	body.carry = body.climb.carry(state.actor.position)
	if body.climb.mode != mode:
		state.seen_from = Vector3.INF # o prédio dela deixa de contar entre o que está em volta, ou volta a contar
	if not held:
		if body.climb.done() and (body.lift == 0.0 or not air.is_empty()):
			body.climb = null
		return false
	body.lift = maxf((body.climb.drawn().y - state.actor.position.y) / maxf(state.actor.scale.y, 0.01), 0.0)
	state.rising = false
	if state.fell > 0.0 and air.kind == "roof": # veio pelo ar
		body.strike_pose("land", true)
		layer.thump(body.climb.drawn(), clampf((state.fell - body.lift) * 0.06, 0.12, 0.6))
	state.fell = 0.0
	return true


func _pose_of(state: Dictionary) -> String:
	var power: Dictionary = state.power
	var climb = state.body.climb
	if climb != null and (climb.mode == climb.WALL or climb.shuffling()):
		return "climb"
	if climb != null and climb.treading() and state.actor.lies_down(): # dorme ou caiu no telhado: agachado, que não há onde deitar
		return "climb"
	if state.fire_left > 0.0 and state.fire != "":
		return state.fire
	if state.change != 0 or power.charge > 0.0 or state.wind > 0.0:
		return "charge"
	if maxf(state.body.lift, state.body.high) > 0.02 and not (climb != null and (climb.treading() or power.air.is_empty())): # quem acaba de largar a parede não paira
		if power.air.get("kind") == "rail":
			return ""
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
