extends RefCounted
## #689: a câmera do cosmos. Guarda só o nível do zoom, o giro do jogador e a viagem em curso; a cada quadro devolve foco, distância e
## orientação em precisão dupla. O desenho põe a CÂMERA na origem e o mundo à volta dela na escala `unit` (origem flutuante): nenhuma
## coordenada grande chega à placa e nada treme. Trocar de corpo, sistema ou universo só acontece onde os dois têm o mesmo quadro.

const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const ZoomFeel := preload("res://Scenes/zoom_feel.gd")

const REACH := 10.0 ## unidades da cena entre a câmera e o foco, em toda escala
const HAND_DECADES := 3.0 ## #1376: a altura não muda mais que isto por segundo (log10) com o zoom na mão do jogador
const HAND_SPEED := 0.6 ## nem o nível: a cena gira devagar enquanto se procura
const HAND_ACCEL := 3.5 ## como `ACCEL`, mais que EASE × HAND_SPEED
const EASE := 5.0 ## por segundo
const AT_SWITCH := 0.0012 ## só troca de foco parado na altura em que a troca não se vê
const LAST_SPEED := 0.008 ## níveis por segundo no fim: o resto da chegada não se arrasta
const MAX_SPEED := 0.85 ## níveis por segundo
const MAX_DECADES := 7.5 ## e quantas vezes 10 a altura muda por segundo, onde a escada é íngreme (um buraco negro tem 30 km)
const ACCEL := 5.0 ## níveis por segundo²: a câmera arranca e para, não pula (mais que EASE × MAX_SPEED, senão passa do ponto)
const SUN_SIDE := 0.85 ## de lado para o sol (rad): dia, terminador e um fio de noite
const PAN_S := 1.2 ## o deslize de uma estrela à outra
const BODY_FLOOR := 0.74 ## até onde se desce num corpo que não tem mapa
const TIE_S := 1.5 ## o deslize até o que se segue, e de volta
const AROUND := 1.5 ## quantas vezes a distância entre os dois cabe na altura da vista
const FOREIGN_FLOOR := 2.86 ## e num universo que o servidor não descreve por dentro

var model
var low := 0.0 ## o nível da casa: 0 com o mapa inteiro na tela, menos que isso se ele estava aproximado ao abrir
var level := 0.0
var goal := 0.0
var user_yaw := 0.0
var user_pitch := 0.0
var yaw_goal := 0.0
var pitch_goal := 0.0
var map_yaw := PI / 4.0 ## giro e inclinação da câmera do mapa na hora em que ela entregou
var map_offset := Vector2.ZERO ## do centro do mapa ao alvo da câmera do mapa (m, leste/sul)
var hold := -INF ## #1087: a viagem para casa não desce deste nível enquanto a cidade não está montada
var route := {} ## viagem: {universe, system, body, level}
var follow: Callable = Callable() ## #1181: segue algo: devolve onde ele está agora (m, como `positions`), ou vazio
var follow_level := true ## a altura também é dela: enquadra o que se segue e o corpo em foco, até o jogador mexer na roda
var need_system: Callable = Callable() ## pede ao dado um sistema ainda não lido

# saída do quadro
var height := 1.0 ## altura visível (m)
var distance := 1.0
var unit := 1.0 ## unidades da cena por metro
var fov := 42.0
var basis := Basis.IDENTITY
var focus := PackedFloat64Array([0.0, 0.0, 0.0])
var eye := PackedFloat64Array([0.0, 0.0, 0.0])
var frame := Basis.IDENTITY ## os eixos da escala, sem o giro do jogador
var ground := Basis.IDENTITY ## leste, cima, sul do lugar do mapa, na eclíptica

var _pan := PackedFloat64Array([0.0, 0.0, 0.0])
var _pan_t := 1.0
var _slip := 0.0 ## quanto o planeta girou sob a câmera desde que ela deixou de acompanhar o chão
var _last_spin := NAN
var _tie := 0.0 ## 0..1: quanto o foco já é o do que se segue
var _tied := PackedFloat64Array([0.0, 0.0, 0.0]) ## do corpo em foco a ele


func _init(p_model) -> void:
	model = p_model


## Começa onde a câmera do mapa está: `h` metros de altura visível.
func start_at(h: float) -> void:
	low = model.scale.level_below(h)
	level = low
	goal = low


func floor_level() -> float:
	if not model.at_home():
		return FOREIGN_FLOOR
	return low if model.on_home_body() else BODY_FLOOR


## `clicks` de uma vez, sem a aceleração do giro nem as paradas entre escalas (essas são da vista: `cosmos_view.zoom`).
func zoom(clicks: float) -> void:
	zoom_to(model.scale.stepped(wanted(), clicks * log(ZoomFeel.STEP) / log(10.0)))


## `toward` ({universe, system, body}): para onde se aproxima. O passo é o de sempre; o foco só troca quando a descida passa pelo nível em que a
## troca não se vê (`switch_level`), sem ir até lá e voltar.
func zoom_to(to: float, toward := {}) -> void:
	aim = toward
	route = {}
	follow_level = false
	_hand = true
	goal = clampf(to, floor_level(), Scale.MULTIVERSE)
	if (goal - level) * _speed < 0.0: # a inércia de uma viagem não leva para o lado contrário do que a mão pediu
		_speed = 0.0


## Em que nível se troca o foco de agora por `to`, sem que a imagem mude (ADR-0074, 6).
func switch_level(to: Dictionary) -> float:
	if to.universe != model.universe_id:
		return Scale.MULTIVERSE
	return Scale.STARS if to.system != model.system_id else Scale.SYSTEM


## A descida da mão chega a `next`: passando pelo nível da troca, para nele, troca e segue até a mesma altura pedida, agora na escala do alvo.
func _reach(next: float) -> float:
	var at := switch_level(aim)
	if next > at or goal >= at:
		return next
	if aim.universe == model.data.universe.id and not model.data.systems.has(aim.system):
		if model.data.gave_up(aim.system):
			aim = {}
			return next
		if need_system.is_valid():
			need_system.call(aim.system)
		_speed = 0.0
		return at # o sistema ainda vem do servidor
	var asked: float = model.real_height(model.scale.height(goal), goal)
	level = at
	_switch(aim.universe, aim.system, aim.body)
	aim = {}
	var low_end := floor_level()
	var high := at
	for _i in 30:
		var mid := (low_end + high) * 0.5
		if model.real_height(model.scale.height(mid), mid) < asked:
			low_end = mid
		else:
			high = mid
	goal = high
	return at


## De onde o próximo passo do zoom conta: a altura já pedida ou, quando quem leva a vista é uma viagem ou a nave seguida, a de agora.
func wanted() -> float:
	return goal if route.is_empty() and not (follow.is_valid() and follow_level) else level


func orbit(delta: Vector2) -> void:
	yaw_goal -= delta.x
	pitch_goal = clampf(pitch_goal - delta.y, -1.5 - Scale.pitch_at(level), 1.3 - Scale.pitch_at(level))


## Passa a enquadrar, junto do corpo em foco, o que `where` diz; a vista desce sozinha conforme os dois se aproximam.
func keep_with(where: Callable) -> void:
	route = {}
	aim = {}
	follow = where
	follow_level = true


func travel(to: Dictionary) -> void:
	follow = Callable()
	_hand = false
	aim = {}
	route = {"universe": to.get("universe", model.universe_id), "system": to.get("system", model.system_id), "body": to.get("body", ""), "level": float(to.level)}


func travelling() -> bool:
	return not route.is_empty()


## Próximo passo da viagem: sobe até onde a troca não se vê, troca, desce.
func _step_route() -> void:
	if route.is_empty():
		return
	if route.universe != model.universe_id:
		goal = Scale.MULTIVERSE
		if absf(level - goal) < AT_SWITCH:
			_switch(route.universe, model.system_id, model.body_id)
		return
	if model.at_home() and route.system != model.system_id:
		if model.data.gave_up(route.system):
			route = {} # o servidor não conhece o sistema, ou não respondeu: fica onde está
			return
		goal = Scale.STARS
		if absf(level - goal) < AT_SWITCH:
			if model.data.systems.has(route.system):
				_switch(route.universe, route.system, route.body)
			elif need_system.is_valid():
				need_system.call(route.system)
		return
	if model.at_home() and route.body != "" and route.body != model.body_id and model.system.bodies.has(route.body):
		goal = Scale.SYSTEM
		if absf(level - goal) < AT_SWITCH:
			_switch(route.universe, route.system, route.body)
		return
	if _pan_t < 1.0:
		return
	goal = clampf(maxf(route.level, hold), floor_level(), Scale.MULTIVERSE)
	if hold <= route.level and absf(level - goal) < 0.01:
		route = {}


func _step_follow(delta: float) -> void:
	var on := follow.is_valid()
	_tie = move_toward(_tie, 1.0 if on else 0.0, delta / TIE_S)
	if not on or not follow_level or not route.is_empty():
		return
	var gap := M.length(_tied)
	if _tie > 0.0 and gap > 0.0:
		goal = clampf(model.scale.level_of(maxf(gap * AROUND, model.scale.height(Scale.PLANET))), Scale.PLANET, Scale.GALAXY)


## Troca o foco sem mover a imagem: a diferença entre o foco velho e o novo vira um deslize que se desfaz devagar.
func _switch(universe: String, system: String, body: String) -> void:
	var before := focus
	var old_offset: PackedFloat64Array = model.home_offset
	var same_universe: bool = model.universe_id == universe
	if not model.anchor(universe, system, body):
		return
	_last_spin = NAN
	_pan = PackedFloat64Array([0.0, 0.0, 0.0])
	model.compute(_t_ms, _hour, level)
	var now := _focus_at(level)
	if same_universe and level > Scale.SYSTEM + 0.01: # as duas origens são estrelas diferentes: a distância entre elas entra na conta
		_pan = M.add(M.add(M.add(before, old_offset), model.home_offset, -1.0), now, -1.0)
		_pan_t = 0.0


var aim := {} ## #1376: o que estava sob o ponteiro ao aproximar; vira o foco quando a descida passa pelo nível da troca
var _hand := false ## a altura pedida veio da mão do jogador, não de uma viagem
var _speed := 0.0 ## níveis por segundo
var _t_ms := 0.0
var _hour := 12.0


func step(delta: float, t_ms: float, hour: float) -> void:
	_t_ms = t_ms
	_hour = hour
	model.settle(delta)
	_step_route()
	_step_follow(delta)
	var top := minf(HAND_SPEED if _hand else MAX_SPEED, (HAND_DECADES if _hand else MAX_DECADES) / maxf(model.scale.steepness(level), 0.01))
	var left := goal - level
	_speed = move_toward(_speed, clampf(left * EASE + signf(left) * LAST_SPEED, -top, top), (HAND_ACCEL if _hand else ACCEL) * delta)
	var next := clampf(level + _speed * delta, minf(low, 0.0), Scale.MULTIVERSE)
	if _hand and left * (goal - next) < 0.0: # e não passa do que ela pediu
		next = goal
		_speed = 0.0
	level = next if aim.is_empty() else _reach(next)
	if absf(goal - level) < 0.0004:
		level = goal
		_speed = 0.0
	var ease := 1.0 - exp(-9.0 * delta)
	user_yaw = lerpf(user_yaw, yaw_goal, ease)
	user_pitch = lerpf(user_pitch, pitch_goal, ease)
	if _pan_t < 1.0:
		_pan_t = minf(1.0, _pan_t + delta / PAN_S)
	place(t_ms, hour)


## Parada onde está, de frente para o lugar do mapa (lugar e hora mudaram por fora: um passo de captura).
func rest() -> void:
	_speed = 0.0
	_slip = 0.0
	_last_spin = NAN


## Refaz o quadro para o nível de agora.
func place(t_ms: float, hour: float) -> void:
	_t_ms = t_ms
	_hour = hour
	var u := level
	model.compute(t_ms, hour, u)
	height = model.scale.height(u)
	fov = Scale.fov_at(u)
	distance = height / (2.0 * tan(deg_to_rad(fov) * 0.5))
	unit = REACH / distance
	var free := smoothstep(0.05, 0.30, u)
	var yaw := map_yaw * (1.0 - smoothstep(0.30, 1.0, u)) + user_yaw * free
	var pitch := clampf(Scale.pitch_at(u) + user_pitch * free, -1.5, 1.3)
	frame = _frame(u)
	basis = (frame * Basis(Vector3.UP, yaw) * Basis(Vector3.RIGHT, pitch)).orthonormalized()
	focus = M.add(_focus_at(u), _pan, 1.0 - smoothstep(0.0, 1.0, _pan_t))
	if _tie > 0.0 or follow.is_valid():
		_look_between()
	eye = M.add(focus, M.from3(basis.z, distance))


## O meio do caminho entre o corpo em foco e o que se segue; ao soltar, volta sem pulo.
func _look_between() -> void:
	var here: PackedFloat64Array = model.positions[model.body_id] if model.at_home() else focus
	if follow.is_valid():
		var there: PackedFloat64Array = follow.call()
		if there.size() == 3:
			_tied = M.add(there, here, -1.0)
	var middle := M.add(here, _tied, 0.5)
	focus = M.add(focus, M.add(middle, focus, -1.0), smoothstep(0.0, 1.0, _tie))


## Os eixos em que a câmera gira: o chão do mapa, a eclíptica, o disco da galáxia.
func _frame(u: float) -> Basis:
	var out := Basis.IDENTITY
	if model.on_home_body():
		var id: String = model.body_id
		var spin: float = model.spins[id]
		var turned := 0.0 if is_nan(_last_spin) else wrapf(spin - _last_spin, -PI, PI)
		_last_spin = spin
		if u <= 0.5:
			_slip = 0.0
		else:
			_slip += turned * smoothstep(0.90, 1.0, u)
			if u >= 1.0:
				_slip = wrapf(_slip, -PI, PI)
		var place: Vector2 = model.site()
		var local := M.ground_basis(place.x, place.y)
		ground = model.bases[id] * local
		if u < 1.9:
			var axis: Basis = model.bases[id] * Basis(Vector3.UP, -_slip * smoothstep(0.5, 1.0, u))
			out = Basis((axis * local).get_rotation_quaternion().slerp(Quaternion.IDENTITY, smoothstep(1.05, 1.9, u)))
	elif model.at_home() and u < 1.9 and model.body_id != model.system.star: # chega pelo lado iluminado, com o terminador à vista
		var at: PackedFloat64Array = model.positions[model.body_id]
		out = Basis(Vector3.UP, wrapf(atan2(-at[0], -at[2]) + SUN_SIDE, -PI, PI) * (1.0 - smoothstep(1.05, 1.9, u)))
	if u > 2.1:
		out = Basis(Quaternion.IDENTITY.slerp(model.galaxy_basis.get_rotation_quaternion(), smoothstep(2.1, 2.9, u)))
	return out


func _focus_at(u: float) -> PackedFloat64Array:
	var h: float = model.scale.height(u)
	var at := PackedFloat64Array([0.0, 0.0, 0.0])
	if model.at_home():
		var id: String = model.body_id
		at = model.positions[id]
		if model.on_home_body():
			var r: float = model.body(id).radius
			var place: Vector2 = model.site()
			var local := M.ground_basis(place.x, place.y)
			var to_map: Basis = model.bases[id] * local
			var share := Scale.focus_share(h, r, 2.5)
			var slide := 1.0 - smoothstep(0.05, 0.45, u)
			at = M.add(at, M.from3(to_map.y, r * (1.0 - share)))
			at = M.add(at, M.from3(to_map.x * map_offset.x + to_map.z * map_offset.y, slide))
		var parent: String = model.body(id).parent
		if parent != "" and parent != model.system.star:
			var to_parent := M.add(model.positions[parent], at, -1.0)
			at = M.add(at, to_parent, Scale.focus_share(h, M.length(to_parent), 4.0))
		at = M.mul(at, 1.0 - Scale.focus_share(h, M.length(at), Scale.ease_over(model.scale.height(Scale.SYSTEM), M.length(at))))
	var core: PackedFloat64Array = model.galaxy_center()
	var to_core := M.add(core, at, -1.0)
	at = M.add(at, to_core, Scale.focus_share(h, M.length(to_core), Scale.ease_over(model.scale.height(Scale.GALAXY), M.length(to_core))))
	var all: PackedFloat64Array = model.multiverse_center()
	var to_all := M.add(all, at, -1.0)
	return M.add(at, to_all, Scale.focus_share(h, M.length(to_all), 2.0) * smoothstep(3.0, 3.35, u))


## Posição (unidades da cena, a partir da câmera) de um ponto em metros.
func seen(p: PackedFloat64Array) -> Vector3:
	return M.to3(M.add(p, eye, -1.0), unit)
