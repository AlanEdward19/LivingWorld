extends RefCounted
## #782: ao pular o tempo ninguém atravessa a rua num quadro. No pulo o mundo anda ~8 h por segundo real (uns 480 s por quadro): qualquer
## caminhada cabe num quadro e o corpo aparecia até 90 m adiante. Quem teria de saltar some onde está (esmaece em OUT_S), fica fora do
## desenho enquanto o tempo pula, já no lugar que o motor diz, e volta nele (IN_S) quando o pulo acaba. Quem não sai do lugar segue à vista.
## É a rua de uma foto de longa exposição: o que se move some, o que fica aparece.
## Só existe para quem salta: fora do pulo o boneco testa um booleano e segue (`NpcActor.advance_motion`).

const Grid := preload("res://Scenes/grid.gd")

const LIMIT_M := 0.5 ## até tanto num quadro é o rearranjo na célula, não um salto
const OWN_M := 3.0 ## o corpo do jogador: ninguém anda tanto num quadro, nem num quadro lento
const OUT_S := 0.2
const IN_S := 0.35
const GONE_S := 0.1 ## fora do desenho ao menos isto: quem some e volta no mesmo instante pisca
const SKIP_RATE := 2.0 ## horas de mundo por segundo real: acima é o pulo (8); a velocidade mais alta da régua (300×) é 0,08
const TAIL_S := 0.6 ## o pulo segue valendo por isto depois de o ritmo cair: os últimos deltas dele ainda chegam

enum { OUT, GONE, IN }

var phase := OUT
var shown := 1.0 ## 1 = inteiro, 0 = fora do desenho
var at := Vector3.ZERO ## onde some
var yaw := 0.0
var _gone := 0.0
var _parts: Array = []


## Um quadro do boneco com o pulo em curso (ou ainda sumindo/voltando). `advance_motion(dt, true)` é o movimento de sempre.
static func step(actor, dt: float) -> void:
	var veil = actor.veil
	if veil == null:
		var was: Vector3 = actor.position
		var turned: float = actor.rotation.y
		var far: bool = actor.world_skips and actor.trip_left() > Grid.units(LIMIT_M)
		actor.advance_motion(dt, true)
		if far or actor.position.distance_to(was) > Grid.units(LIMIT_M):
			start(actor, was, turned)
		return
	if actor.driven: # quem manda na posição é a mão do jogador e o motor: aqui só aparece aos poucos
		actor.advance_motion(dt, true)
		if veil.phase == GONE and veil._gone < GONE_S:
			veil._gone += dt
			return
		veil.phase = IN
		actor.show_if(actor.wanted)
		veil._fade(actor, veil.shown + dt / IN_S)
		if veil.shown >= 1.0:
			actor.veil = null
		return
	match veil.phase:
		OUT:
			veil._fade(actor, veil.shown - dt / OUT_S)
			if veil.shown <= 0.0:
				veil.phase = GONE
				actor.show_if(actor.wanted)
		GONE:
			actor.settle(dt)
			if not actor.world_skips and veil._gone >= GONE_S: # o tempo de antes deste quadro: fora do desenho ao menos um quadro inteiro
				veil.phase = IN
				actor.show_if(actor.wanted)
			veil._gone += dt
			return
		IN:
			var was: Vector3 = actor.position
			var turned: float = actor.rotation.y
			actor.advance_motion(dt, true)
			if actor.position.distance_to(was) > Grid.units(LIMIT_M) or (actor.world_skips and actor.trip_left() > Grid.units(LIMIT_M)):
				veil.phase = OUT # o pulo recomeçou com ele voltando
				veil.at = was
				veil.yaw = turned
			else:
				veil._fade(actor, veil.shown + dt / IN_S)
				if veil.shown >= 1.0:
					actor.veil = null
				return
	actor.position = veil.at
	actor.rotation.y = veil.yaw


## O corpo acabou de ser posto noutro lugar sem andar (estava em `was`): se é longe, some de lá. Sumindo, segue onde some.
static func put(actor, was: Vector3) -> void:
	var veil = actor.veil
	if veil != null and veil.phase == OUT:
		actor.position = veil.at
	elif actor.position.distance_to(was) <= Grid.units(LIMIT_M):
		return
	elif veil == null:
		start(actor, was, actor.rotation.y)
	elif veil.phase == IN:
		veil.phase = OUT
		veil.at = was
		veil.yaw = actor.rotation.y
		actor.position = was


## Some de `from` (onde estava desenhado). Quem já não se vê (dentro da casa em foco) só vai para o lugar.
static func start(actor, from: Vector3, turned: float) -> void:
	if actor.driven or actor.veil != null:
		return
	var veil = new()
	veil.at = from
	veil.yaw = turned
	veil._parts = actor.find_children("*", "GeometryInstance3D", true, false)
	actor.veil = veil
	if not actor.visible:
		veil.phase = GONE
		veil._fade(actor, 0.0)
		return
	actor.position = from
	actor.rotation.y = turned


## Entra em cena já no lugar dele, aparecendo aos poucos.
static func arrive(actor) -> void:
	var veil = new()
	veil._parts = actor.find_children("*", "GeometryInstance3D", true, false)
	veil.phase = GONE
	actor.veil = veil
	veil._fade(actor, 0.0)
	actor.show_if(actor.wanted)


func _fade(_actor, to: float) -> void:
	shown = clampf(to, 0.0, 1.0)
	for part in _parts:
		if is_instance_valid(part):
			part.transparency = 1.0 - shown


## O pulo, pelo relógio da rota: o ritmo do pulo e o instante logo depois dele. `left` é o que resta desse instante (s).
static func tail(rate: float, paused: bool, left: float, dt: float) -> float:
	return TAIL_S if rate > SKIP_RATE and not paused else maxf(0.0, left - dt)
