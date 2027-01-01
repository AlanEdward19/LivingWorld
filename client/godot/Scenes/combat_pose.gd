extends RefCounted
## #1460: o corpo de quem está abalado por um golpe, pelo que o motor projetou (`combat` e `combatWith` do observável), enquanto durar: encolhido com os braços na
## cabeça, tirando satisfação, de olho em quem bateu, parado a olhar, amparando quem apanhou. Só desenho; quem fica assim, e até quando, é o motor quem diz.

const LASTING := ["cower", "argue", "wary", "watch", "aid", "mourn"]
const EASE := 7.0 ## 1/s: entra e sai da postura sem estalo
const TURN := 8.0
const RUNS := ["flee", "callHelp", "aid"]
const RUN_SHARE := 0.45 ## quem corre leva isto do tempo de quem anda (o passo do motor: 3 m/s contra 1,4)
const FAR := 0.2 ## em cima do outro não há para onde virar


## A fração do tempo de caminhada que esta pessoa leva: menos que 1 só para quem foge, grita por ajuda ou acode.
static func hurry(obs: Dictionary) -> float:
	return RUN_SHARE if String(obs.get("combat", "")) in RUNS else 1.0


## O motor falou desta pessoa: quem ela encara (`people`: id -> boneco).
static func tell(actor, obs: Dictionary, people: Dictionary) -> void:
	actor.set_combat_reaction(String(obs.get("combat", "")))
	var other = people.get(int(obs.get("combat_with", -1)))
	actor.combat_to = weakref(other) if other != null and other != actor else null
	if actor.combat_reaction in LASTING: # largou o que fazia: nem o lugar do uso nem a oficina o viram
		actor.face_point = Vector3.INF
		actor.rest_yaw = NAN


## Por cima da pose parada, a cada quadro (`npc_actor`). Andando, as pernas são da passada.
static func apply(a, moving: bool, dt: float) -> void:
	var on: bool = a.combat_reaction in LASTING and not moving and not a.is_self
	if on:
		a.combat_drawn = a.combat_reaction
		_face(a, dt)
	a.combat_w = move_toward(lerpf(a.combat_w, 1.0 if on else 0.0, 1.0 - exp(-EASE * dt)), 1.0 if on else 0.0, dt * 0.2)
	if a.combat_w <= 0.0:
		return
	var w: float = a.combat_w
	var t: float = a._clock + float(a.npc_id % 11) * 0.7
	match String(a.combat_drawn):
		"cower": # curvado sobre si, os braços na frente da cabeça, tremendo
			_to(a._body, Vector3(0.55, 0, sin(t * 19.0) * 0.012), w)
			_to(a._head, Vector3(0.5, 0, 0), w)
			_to(a._arms[0], Vector3(-2.35, 0, -0.45), w)
			_to(a._arms[1], Vector3(-2.2, 0, 0.45), w)
			_bend(a, 0.13 * w)
		"argue": # fala alto e aponta: um braço de cada vez, o corpo à frente, com respiro entre uma fala e outra
			var heat := smoothstep(-0.5, 0.4, sin(t * 0.9))
			var point := maxf(0.0, sin(t * 4.6)) * heat
			_to(a._body, Vector3(0.09 + 0.05 * point, 0, 0), w)
			_to(a._head, Vector3(-0.05, sin(t * 2.3) * 0.12 * heat, 0), w)
			_to(a._arms[1], Vector3(-0.5 - 1.0 * point, 0, 0.12), w)
			_to(a._arms[0], Vector3(-0.35 - 0.5 * maxf(0.0, sin(t * 2.9 + 1.0)) * heat, 0, -0.3), w)
		"wary": # os braços recolhidos no peito, o peso atrás
			_to(a._body, Vector3(-0.07, 0, 0), w)
			_to(a._head, Vector3(0.08, sin(t * 0.7) * 0.1, 0), w)
			_to(a._arms[0], Vector3(-1.05, 0, 0.42), w)
			_to(a._arms[1], Vector3(-1.2, 0, -0.42), w)
		"watch": # parou o que fazia: a mão sobe ao rosto e o pescoço estica
			_to(a._head, Vector3(-0.06, sin(t * 0.5) * 0.08, 0), w)
			if a.npc_id % 3 == 0:
				_to(a._arms[1], Vector3(-2.25, 0, 0.35), w)
		"mourn": _mourn(a, w, t)
		"aid": # a mão no ombro de quem apanhou
			_to(a._body, Vector3(0.16, 0, 0), w)
			_to(a._head, Vector3(0.2, 0, 0), w)
			_to(a._arms[1], Vector3(-1.3, 0, -0.1), w)
			_to(a._arms[0], Vector3(-0.6 + sin(t * 1.6) * 0.1, 0, 0.1), w)


## #1461: de joelhos junto do corpo, a cabeça baixa, uma mão no rosto e a outra estendida, soluçando.
static func _mourn(a, w: float, t: float) -> void:
	var sob := maxf(0.0, sin(t * 7.0)) * smoothstep(-0.2, 0.6, sin(t * 0.8))
	_to(a._body, Vector3(0.42 + 0.05 * sob, 0, 0), w)
	_to(a._head, Vector3(0.55 + 0.06 * sob, 0, 0), w)
	_to(a._arms[0], Vector3(-2.3, 0, 0.42), w)
	_to(a._arms[1], Vector3(-0.95, 0, 0.05), w)
	_bend(a, 0.24 * w)


## Quem é encarado anda: o corpo acompanha.
static func _face(a, dt: float) -> void:
	var other = a.combat_to.get_ref() if a.combat_to != null else null
	if other == null or a.driven or not a.is_inside_tree() or not other.is_inside_tree():
		return
	var to: Vector3 = other.global_position - a.global_position
	if Vector2(to.x, to.z).length() > FAR:
		a.rotation.y = lerp_angle(a.rotation.y, atan2(to.x, to.z), 1.0 - exp(-TURN * dt))


static func _to(node: Node3D, turn: Vector3, w: float) -> void:
	node.rotation = node.rotation.lerp(turn, w)


## Dobra os joelhos: no corpo de perto o rig desce o quadril com os pés no chão; no simples, só o que as pernas dobradas dão.
static func _bend(a, by: float) -> void:
	if a._rig != null and a._rig.active:
		a._rig.crouch_floor(a)
		a._rig._drop += by
		return
	a._body.position.y -= by * 0.5
	for i in 2:
		a._legs[i].rotation.x = 0.35 * by / 0.13 * (1.0 if i == 0 else -0.6)
