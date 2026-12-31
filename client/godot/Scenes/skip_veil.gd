extends RefCounted
## #782: ao pular o tempo ninguém atravessa a rua num quadro. No pulo o mundo anda ~8 h por segundo real (uns 480 s por quadro): qualquer
## caminhada cabe num quadro e o corpo aparecia até 90 m adiante. Quem teria de saltar some onde está (esmaece em OUT_S), fica fora do
## desenho enquanto o tempo pula, já no lugar que o motor diz, e volta nele (IN_S) quando o pulo acaba ou quando ele para (STILL_S). Quem não sai do lugar segue à vista.
## É a rua de uma foto de longa exposição: o que se move some, o que fica aparece.
## Só existe para quem salta: fora do pulo o boneco testa um booleano e segue (`NpcActor.advance_motion`).

const Grid := preload("res://Scenes/grid.gd")

const LIMIT_M := 0.5 ## até tanto num quadro é o rearranjo na célula, não um salto
const OWN_M := 3.0 ## o corpo do jogador: ninguém anda tanto num quadro, nem num quadro lento
const RUN_MPS := 4.0 ## m/s reais na tela: até aqui o passo sem rota se vê como passo
const OUT_S := 0.2
const IN_S := 0.35
const GONE_S := 0.1 ## fora do desenho ao menos isto: quem some e volta no mesmo instante pisca
const FADE_STEPS := 8.0 ## #1129: o esmaecer em tantos degraus: cada troca refaz o desenho das ~30 peças do corpo
const STILL_S := 1.0 ## parado tanto tempo com o mundo ainda correndo (sem jogador ele não para): volta à vista onde está
const SKIP_RATE := 0.25 ## horas de mundo por segundo real: acima é o pulo (8) ou o mundo sem jogador (1); a velocidade mais alta da régua (300×) é 0,083
const TAIL_S := 0.6 ## o pulo segue valendo por isto depois de o ritmo cair: os últimos deltas dele ainda chegam

const LISTS := 60 ## peças de tantos bonecos listadas por quadro: numa vila de 500 o começo do pulo não cai todo num quadro só

enum { OUT, GONE, IN }

var phase := OUT
var shown := 1.0 ## 1 = inteiro, 0 = fora do desenho
var at := Vector3.ZERO ## onde some
var yaw := 0.0
var _seen := 1.0 ## #1129: o degrau que as peças têm agora
var _gone := 0.0
var _still := 0.0
var _parts: Array = []
static var _lists_left := LISTS
static var _lists_frame := -1


## Volta inteiro já.
func drop(actor) -> void:
	_fade(actor, 1.0)
	actor.veil = null
	actor.show_if(actor.wanted)


## Um quadro do boneco com o pulo em curso (ou ainda sumindo/voltando). `advance_motion(dt, true)` é o movimento de sempre.
static func step(actor, dt: float) -> void:
	var veil = actor.veil
	if veil == null:
		var was: Vector3 = actor.position
		var turned: float = actor.rotation.y
		var far: bool = (actor.world_skips and actor.trip_left() > Grid.units(LIMIT_M)) or actor.route_gap() > Grid.units(LIMIT_M)
		actor.advance_motion(dt, true)
		if far or _leapt(actor, was, dt):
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
			if not veil._parts.is_empty() or _may_list(): # sem as peças ainda: espera parado a vez dele, à vista onde estava
				veil._fade(actor, veil.shown - dt / OUT_S)
			if veil.shown <= 0.0:
				veil.phase = GONE
				actor.show_if(actor.wanted)
		GONE:
			var before: Vector3 = actor.position
			actor.settle(dt)
			veil._still = veil._still + dt if actor.position.distance_to(before) < 0.01 and actor.trip_left() == 0.0 else 0.0
			if (not actor.world_skips and veil._gone >= GONE_S) or veil._still >= STILL_S: # o tempo de antes deste quadro: fora do desenho ao menos um quadro inteiro
				veil.phase = IN
				actor.show_if(actor.wanted)
			veil._gone += dt
			return
		IN:
			var was: Vector3 = actor.position
			var turned: float = actor.rotation.y
			var rests: bool = actor.at_rest()
			actor.advance_motion(dt, true)
			if not rests and (_leapt(actor, was, dt) or (actor.world_skips and actor.trip_left() > Grid.units(LIMIT_M))):
				veil.phase = OUT # o pulo recomeçou com ele voltando
				veil.at = was
				veil.yaw = turned
			else:
				veil._fade(actor, veil.shown + dt / IN_S)
				if veil.shown >= 1.0:
					actor.veil = null
				return
	if actor.position != veil.at:
		actor.position = veil.at
	if actor.rotation.y != veil.yaw:
		actor.rotation.y = veil.yaw


## Andou neste quadro mais do que se anda à vista (num quadro lento, o passo de gente é maior que LIMIT_M).
static func _leapt(actor, was: Vector3, dt: float) -> bool:
	return actor.position.distance_to(was) > Grid.units(maxf(LIMIT_M, RUN_MPS * dt))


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
	veil.phase = GONE
	actor.veil = veil
	veil._fade(actor, 0.0)
	actor.show_if(actor.wanted)


static func _may_list() -> bool:
	if _lists_frame != Engine.get_process_frames():
		_lists_frame = Engine.get_process_frames()
		_lists_left = LISTS
	_lists_left -= 1
	return _lists_left >= 0


func _fade(actor, to: float) -> void:
	if _parts.is_empty():
		_parts = actor.find_children("*", "GeometryInstance3D", true, false)
	shown = clampf(to, 0.0, 1.0)
	var step_now := ceilf(shown * FADE_STEPS) / FADE_STEPS
	if step_now == _seen:
		return
	_seen = step_now
	for part in _parts:
		if is_instance_valid(part):
			part.transparency = 1.0 - step_now
	if actor.skin != null: # #1188: o corpo que ficou pronto depois da lista
		actor.skin.fade(1.0 - step_now)


## O pulo, pelo relógio da rota: o ritmo do pulo e o instante logo depois dele. `left` é o que resta desse instante (s).
## Vale o maior entre o ritmo medido e o declarado: na máquina carregada o motor anda menos do que diz, e o pulo segue sendo pulo.
static func tail(clock, left: float, dt: float) -> float:
	_lists_left = LISTS
	return TAIL_S if clock.told and maxf(clock.rate, clock.nominal) > SKIP_RATE and not clock.paused else maxf(0.0, left - dt)
