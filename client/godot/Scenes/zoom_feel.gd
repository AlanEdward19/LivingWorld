extends RefCounted
## #1376: a mão do zoom, uma só da rua ao multiverso: cada clique muda a altura da vista na mesma proporção, girar sem parar acelera até um
## limite, e passar de uma escala à outra pede um pouco mais. Um gesto (cliques com menos de GESTURE_S entre eles) atravessa uma passagem
## só. Vale para roda, teclas, touchpad e gatilhos; a sensibilidade é a das Opções.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")

const STEP := 1.18 ## quantas vezes a altura muda por clique
const RAMP := 2.5 ## um giro sem parar chega a valer estes cliques por clique
const RAMP_CLICKS := 10.0 ## em quantos cliques seguidos
const GESTURE_S := 0.35 ## parou mais que isto: outro gesto
const PUSH := 2.0 ## cliques a mais na beira de uma escala para passar à outra
const PAD_RATE := 7.0 ## cliques por segundo com o gatilho do controle no fundo
const PAD_DEAD := 0.15

var clock: Callable = func() -> float: return Time.get_ticks_msec() / 1000.0 ## os testes põem o deles
var gesture := 0 ## conta os gestos: cliques com menos de GESTURE_S entre eles, para o mesmo lado, são um só
var _last := -INF
var _side := 0.0
var _run := 0.0
var _pushed := 0.0
var _passed := false


## `clicks` > 0 afasta. Devolve quantas décadas (log10) a altura muda.
func turn(clicks: float) -> float:
	if clicks == 0.0:
		return 0.0
	var now: float = clock.call()
	var side := signf(clicks)
	if side != _side:
		_pushed = 0.0
	if side != _side or now - _last > GESTURE_S:
		_run = 0.0
		_passed = false
		gesture += 1
	_side = side
	_last = now
	var faster := lerpf(1.0, RAMP, clampf(_run / RAMP_CLICKS, 0.0, 1.0))
	_run += absf(clicks)
	return clicks * log(STEP) / log(10.0) * faster * PlayPrefs.zoom_scale


## Na beira entre duas escalas, depois de `turn`: já insistiu o bastante, e o gesto ainda não passou por outra?
func may_pass(clicks: float) -> bool:
	if _passed:
		return false
	_pushed += absf(clicks)
	if _pushed <= PUSH:
		return false
	_pushed = 0.0
	_passed = true
	return true


## Cliques que valem um evento da roda (as de alta resolução mandam frações).
static func clicks_of(event: InputEventMouseButton) -> float:
	var size := event.factor if event.factor > 0.0 else 1.0
	return -size if event.button_index == MOUSE_BUTTON_WHEEL_UP else size


## Cliques deste quadro com os gatilhos do controle: `out` afasta, `into` aproxima (0..1).
static func pad_clicks(out: float, into: float, delta: float) -> float:
	var pull := (out if out > PAD_DEAD else 0.0) - (into if into > PAD_DEAD else 0.0)
	return pull * PAD_RATE * delta
