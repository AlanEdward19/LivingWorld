extends RefCounted
## #1361: o que a pessoa pede ao correr: segurar é a corrida de qualquer um; dois toques, segurando o segundo, é tudo o que o poder dela dá. Quem não tem o poder só corre: o
## motor decide. Com "alternar" (Opções), um toque liga e outro desliga, e dois toques seguidos ligam a corrida por poder.

const STEP := 10 ## quanto cada clique da roda muda o ritmo
const SLOWEST := 10
const FASTEST := 130 ## acima de 100 é o corpo que paga: o motor fere, apaga e mata quem insiste

var on := false ## correndo
var full := false ## pede a corrida por poder
var pace := 100 ## quanto dela (10 a 130): a roda do mouse segura um ritmo menor ou força o corpo
var _down := false
var _last_press := -100000


## A tecla desceu. `window` = quanto tempo (ms) os dois toques têm; `toggles` = alternar em vez de segurar.
func press(now: int, window: int, toggles: bool = false) -> void:
	if _down:
		return
	_down = true
	var twice := now - _last_press <= window
	_last_press = -100000 if twice else now
	full = twice
	if twice:
		pace = 100
	on = twice or not toggles or not on


func release(toggles: bool = false) -> void:
	_down = false
	if not toggles:
		on = false
		full = false


## A cada quadro: a tecla como ela está mesmo (o apertar ou o soltar podem ter sido de uma janela aberta).
func poll(down: bool, toggles: bool = false) -> void:
	if not down and _down:
		release(toggles)
	_down = down
	if not toggles:
		on = down
	full = full and on


## O corpo parou ou não obedece. Com "alternar", a corrida se desliga; segurando, vale a tecla: quem deu os dois toques parado e ainda a segura sai já em supervelocidade.
func drop(toggles: bool = false) -> void:
	if toggles:
		on = false
		full = false


## A roda: mais ou menos ritmo. Falso = não corre por poder, a roda é da câmera.
func hold(clicks: int) -> bool:
	if not full:
		return false
	pace = clampi(pace + clicks * STEP, SLOWEST, FASTEST)
	return true


## O que vai ao motor: 0 = a corrida de qualquer pessoa; 10 a 100 = quanto do poder; dali a 130, além do que o corpo aguenta.
func asked() -> int:
	return pace if full else 0
