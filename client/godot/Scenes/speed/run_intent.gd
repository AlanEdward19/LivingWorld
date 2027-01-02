extends RefCounted
## #1361: o que a pessoa pede ao correr: segurar é a corrida de qualquer um; dois toques acendem o poder dela, parada que esteja, e outros dois
## o apagam: aceso, não é preciso segurar nada. Quem não tem o poder só corre: o motor decide. Com "alternar" (Opções), um toque liga e outro desliga, e dois toques seguidos ligam a corrida por poder.

const STEP := 10 ## quanto cada clique da roda muda o ritmo
const SLOWEST := 10
const START := 40 ## em quanto do topo ele acende, toda vez: acelerar é com a roda
const LIMIT := 100
const FASTEST := 130 ## acima de 100 é o corpo que paga: o motor fere, apaga e mata quem insiste

var on := false ## correndo
var full := false ## a corrida por poder está acesa, andando ou parado (#1456)
var pace := START ## quanto dela (10 a 130): a roda do mouse escolhe até 100, e só a tecla de concentrar força o corpo além
var _down := false
var _forced := 100.0 ## #1456: quanto a tecla de concentrar já o levou além do limite
var _last_press := -100000
var _lit := 0
var _answered := false ## o motor já disse que este corpo corre por poder


## A tecla desceu. `window` = quanto tempo (ms) os dois toques têm; `toggles` = alternar em vez de segurar.
func press(now: int, window: int, toggles: bool = false) -> void:
	if _down:
		return
	_down = true
	var twice := now - _last_press <= window
	_last_press = -100000 if twice else now
	if twice:
		full = not full
		_lit = now
		_answered = false
		pace = START
		_forced = 100.0
		on = full or not toggles
	else:
		on = full or not toggles or not on


func release(toggles: bool = false) -> void:
	_down = false
	if not toggles:
		on = full


const WAIT_MS := 1500

## O que o motor disse: `has` = este corpo corre por poder. Quem não tem o poder não fica correndo sem a tecla.
func heard(has: bool, now: int) -> void:
	_answered = _answered or has
	if full and not _answered and now - _lit > WAIT_MS:
		full = false
		on = _down


## Decolou: o esforço recomeça como ao acender.
func restart() -> void:
	pace = START
	_forced = 100.0


## Acabou o fôlego ou a energia, ou o corpo é outro: o poder se apaga.
func quit() -> void:
	full = false
	on = false


## A cada quadro: a tecla como ela está mesmo (o apertar ou o soltar podem ter sido de uma janela aberta).
func poll(down: bool, toggles: bool = false) -> void:
	if not down and _down:
		release(toggles)
	_down = down
	if not toggles:
		on = down or full
	full = full and on


## O corpo parou ou não obedece. Com "alternar", a corrida comum se desliga; a supervelocidade só sai pela tecla: parado, o mundo continua devagar.
func drop(toggles: bool = false) -> void:
	if toggles and not full:
		on = false


const FORCE_S := 1.2 ## s segurando a tecla de concentrar até o mais que o corpo dá

## #1456: com a roda no limite, segurar a tecla de concentrar passa dele aos poucos; soltar volta ao limite na hora.
func force(down: bool, delta: float) -> void:
	if full and down and (pace >= 100 or _forced > 100.0):
		_forced = minf(_forced + (FASTEST - 100) * delta / FORCE_S, FASTEST)
		pace = maxi(pace, int(_forced))
	elif _forced > 100.0:
		_forced = 100.0
		pace = mini(pace, 100)


## A roda: mais ou menos ritmo. Falso = não corre por poder, a roda é da câmera.
func hold(clicks: int) -> bool:
	if not full:
		return false
	if clicks < 0 or pace < LIMIT:
		pace = clampi(pace + clicks * STEP, SLOWEST, LIMIT) # a roda vai até o limite; dele para cima, só a tecla
	return true


## O que vai ao motor: 0 = a corrida de qualquer pessoa; 10 a 100 = quanto do poder; dali a 130, além do que o corpo aguenta.
func asked() -> int:
	return pace if full else 0
