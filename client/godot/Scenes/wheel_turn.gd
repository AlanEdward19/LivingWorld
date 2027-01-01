extends RefCounted
## #1452, #1456: de quem é a roda do mouse enquanto se conduz um corpo. É o único lugar que decide: a janela aberta, o zoom (com a tecla dele
## segurada), a supervelocidade e, no resto do tempo, a barra de atalhos. Quem quiser a roda troca o par dele aqui, sem mexer nos outros.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const WINDOW := "window"
const ZOOM := "zoom"
const PACE := "pace"
const BAR := "bar"

var window_open: Callable = func() -> bool: return false
var zoom_on: Callable = func() -> bool: return PlayPrefs.is_down(PlayPrefs.code("zoom_hold"))
var super_on: Callable = func() -> bool: return false ## o corpo corre por poder agora
var super_turn: Callable = func(_clicks: int) -> void: pass ## +1 = roda para cima: mais ritmo
var bar_turn: Callable = func(_clicks: int) -> void: pass ## +1 = roda para baixo: o próximo espaço


func turn_owner() -> String:
	if window_open.call():
		return WINDOW
	if zoom_on.call():
		return ZOOM
	return PACE if super_on.call() else BAR


## Verdadeiro = a roda foi gasta aqui; falso = é da janela ou da câmera.
func input(event: InputEvent) -> bool:
	if not event is InputEventMouseButton or not event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN]:
		return false
	var mine := turn_owner()
	if mine in [WINDOW, ZOOM]:
		return false
	if event.pressed:
		var up := 1 if event.button_index == MOUSE_BUTTON_WHEEL_UP else -1
		if mine == PACE:
			super_turn.call(up)
		else:
			bar_turn.call(-up)
	return true
