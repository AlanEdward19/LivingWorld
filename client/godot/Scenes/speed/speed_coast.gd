extends RefCounted
## #1361: soltar a supervelocidade: a tela freia já, de frente e em linha reta, pelo tanto que o motor disse (`stopM`), e acerta o resto
## quando chega o ponto em que ele parou (`takes`).

const LEAST_MPS := 1.0 ## mais devagar que isto na tela, parar é parar
const PIECE_S := 0.05 ## o quadro longo é andado aos pedaços: o corpo cortaria o que passa disto, e a freada acabava antes do ponto

var _way := Vector2.ZERO
var _speed := 0.0 ## células/s
var _brake := 0.0
var _at := Vector2.INF
var _last := Vector2.ZERO
var _last_way := Vector2.ZERO ## para onde corria ao soltar
var _slides := 0.0 ## células que o motor disse que a freada leva
var _seq := 0 ## o último passo mandado antes de soltar
var _told := -1.0 ## quando começou a freada do motor que já se seguiu


func active() -> bool:
	return _speed > 0.0


## A freada do motor chegou: ele para em `to`, e é lá que a tela para também, sem degrau. Falso = quem leva o corpo é o trajeto dele.
func takes(path: Dictionary, to: Vector2) -> bool:
	if path.start == _told:
		return true
	if not active():
		return false
	_told = path.start
	_slides = 0.0 # o trajeto já conta a parede e quem está no caminho
	_ends(to)
	return true


## A resposta ao "parei": dali o motor freia pelo tanto que tinha dito. Vale antes de o trajeto chegar, e ele pode vir só depois de a freada acabar.
func hears(at: Vector2, seq: int) -> void:
	if active() and seq > _seq and _slides > 0.0:
		_ends(at + _last_way * _slides)
		_slides = 0.0


func _ends(to: Vector2) -> void:
	var left := to - _at
	if left.length() < 0.02 or absf(_way.angle_to(left)) > PI / 2.0: # já passou dele por um passo: para aqui
		_brake = maxf(_brake, _speed * _speed / 0.2)
		return
	_way = left.normalized()
	_brake = _speed * _speed / (2.0 * left.length())


## Um quadro. Verdadeiro = o corpo anda pela freada.
func glide(hud, direction: Vector2, delta: float) -> bool:
	if direction != Vector2.ZERO:
		_last = direction
		_speed = 0.0
		return false
	if _last != Vector2.ZERO:
		var cell_m: float = maxf(hud._cell_meters, 0.01)
		var goes: float = hud.body.velocity.length()
		if hud.run.full and hud.stop_m > 0.0 and goes * cell_m > LEAST_MPS and hud.pushing == Vector2.ZERO:
			_way = _last
			_speed = goes
			_brake = goes * goes * cell_m / (2.0 * hud.stop_m)
			_at = hud.fine
			_last_way = _last
			_slides = hud.stop_m / cell_m
			_seq = hud._walk_seq
		_last = Vector2.ZERO
	if _speed <= 0.0:
		return false
	if hud.fine != _at or hud._walk_refused: # outro já o leva
		_speed = 0.0
		return false
	var spent := minf(delta, _speed / _brake)
	hud.body._correction = Vector2.ZERO
	var mean := _speed - _brake * spent * 0.5
	while spent > 0.0:
		hud.body.advance(_way, mean, minf(spent, PIECE_S))
		spent -= PIECE_S
	_speed = maxf(0.0, _speed - _brake * delta)
	if _speed <= 0.0:
		hud.body.stop()
	hud.facing = Vector2.ZERO # como vinha: freia de frente
	hud.fine = hud.body.pos
	_at = hud.fine
	hud.glided.emit(hud.fine)
	return true
