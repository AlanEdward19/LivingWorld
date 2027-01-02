extends RefCounted
## #1361: soltar a supervelocidade: a tela freia já, de frente e em linha reta, pelo tanto que o motor disse (`stopM`), e acerta o resto
## quando chega o ponto em que ele parou (`takes`).

const LEAST_MPS := 1.0 ## mais devagar que isto na tela, parar é parar

var _way := Vector2.ZERO
var _speed := 0.0 ## células/s
var _brake := 0.0
var _at := Vector2.INF
var _last := Vector2.ZERO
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
	var left := to - _at
	if left.length() < 0.02 or absf(_way.angle_to(left)) > PI / 2.0: # já passou dele por um passo: para aqui
		_brake = maxf(_brake, _speed * _speed / 0.2)
		return true
	_way = left.normalized()
	_brake = _speed * _speed / (2.0 * left.length())
	return true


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
		_last = Vector2.ZERO
	if _speed <= 0.0:
		return false
	if hud.fine != _at or hud._walk_refused: # outro já o leva
		_speed = 0.0
		return false
	var spent := minf(delta, _speed / _brake)
	hud.body._correction = Vector2.ZERO
	hud.body.advance(_way, _speed - _brake * spent * 0.5, spent)
	_speed = maxf(0.0, _speed - _brake * delta)
	if _speed <= 0.0:
		hud.body.stop()
	hud.facing = Vector2.ZERO # como vinha: freia de frente
	hud.fine = hud.body.pos
	_at = hud.fine
	hud.glided.emit(hud.fine)
	return true
