extends RefCounted
## #689: a nitidez da vista. A imagem 3D do cosmos nasce no tamanho REAL da janela (a interface vive num tamanho lógico, menor numa tela
## grande) e a placa diz se aguenta: passou do tempo, a resolução desce em degraus; com folga, sobe devagar. Assim a placa boa mostra tudo
## e a de entrada segura os 60 quadros por segundo.

const MAX_PIXELS := 3840.0 * 2160.0
const STEPS: Array[float] = [0.5, 0.6, 0.7, 0.8, 0.9, 1.0]
const GOAL_MS := 9.0 ## tempo da placa para a vista sozinha: sobra o resto dos 16,6 ms para a interface e o sistema
const SHARED_MS := 5.0 ## na passagem, com o mapa também na tela
const EVERY_S := 0.5 ## no máximo uma troca neste tempo: cada uma refaz as imagens da placa
const CALM_S := 2.0 ## folga seguida antes de subir
const SMOOTH := 0.2

var step := STEPS.size() - 1
var pinned := 0.0 ## > 0: resolução presa (capturas)
var _ms := 0.0
var _since := 0.0
var _calm := 0.0


## Uma leitura do tempo de placa da vista (ms; 0 = a placa não mede).
func feel(gpu_ms: float, delta: float, shared: bool) -> void:
	if gpu_ms <= 0.0:
		return
	_ms = gpu_ms if _ms == 0.0 else lerpf(_ms, gpu_ms, SMOOTH)
	_since += delta
	var goal := SHARED_MS if shared else GOAL_MS
	_calm = _calm + delta if step < STEPS.size() - 1 and _at(step + 1) < goal * 0.85 else 0.0
	if _since < EVERY_S:
		return
	if _ms > goal and step > 0:
		while step > 0 and _ms > goal:
			_move(step - 1)
	elif _calm >= CALM_S:
		_move(step + 1)


## O tempo esperado noutro degrau: o custo anda com o número de pixels.
func _at(other: int) -> float:
	return _ms * pow(STEPS[other] / STEPS[step], 2.0)


func _move(to: int) -> void:
	_ms = _at(to)
	step = to
	_since = 0.0
	_calm = 0.0


## Resolução da vista: `pixels` da janela de verdade, `logical` da interface, `wanted` = o que as opções de vídeo pedem.
func size(pixels: Vector2, logical: Vector2, wanted: float) -> Vector2i:
	var full := pixels if pixels.y >= logical.y and _ms > 0.0 or pinned > 0.0 else logical.min(pixels) # sem medida não se arrisca acima da interface
	full *= maxf(wanted, 0.25)
	full *= minf(sqrt(MAX_PIXELS / maxf(full.x * full.y, 1.0)), 1.0)
	return Vector2i((full * (pinned if pinned > 0.0 else STEPS[step])).max(Vector2(16.0, 16.0)))
