extends RefCounted
## #1452, #1456, #1504: de quem é a roda do mouse enquanto se conduz um corpo. É o único lugar que decide: a janela aberta; com o Shift
## apertado (parado ou andando), o esforço da corrida, nunca o zoom; no resto do tempo, o zoom. A barra de atalhos é dos números.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const WINDOW := "window"
const PACE := "pace"
const CAMERA := "camera"

var window_open: Callable = func() -> bool: return false
var run_held: Callable = func() -> bool: return PlayPrefs.held("run")
var super_turn: Callable = func(_clicks: int) -> void: pass ## +1 = roda para cima: mais ritmo


func turn_owner(shift := false) -> String:
	if window_open.call():
		return WINDOW
	return PACE if shift or run_held.call() else CAMERA


## Verdadeiro = a roda foi gasta aqui; falso = é da janela ou da câmera.
func input(event: InputEvent) -> bool:
	if not event is InputEventMouseButton or not event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN]:
		return false
	if turn_owner(event.shift_pressed) != PACE:
		return false
	if event.pressed:
		super_turn.call(1 if event.button_index == MOUSE_BUTTON_WHEEL_UP else -1)
	return true
