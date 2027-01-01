extends RefCounted
## #1361, #1308: o controle conduzindo o corpo. O botão de cada ação está em `PlayPrefs.PAD` e se troca nas Opções.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const DEAD := 0.25
const PULL := 0.5 ## gatilho puxado
const LOOK := 900.0 ## px de mouse por segundo no fim do curso

var walk := Vector2.ZERO ## para onde o esquerdo aponta (y para baixo, como o teclado)
var turn := Vector2.ZERO ## o direito
var runs := false ## L3 segurado
var guards := false ## a guarda está segurada no controle
var _pulled := {} ## eixo do gatilho -> puxado


## Verdadeiro = o evento era do corpo. `hud` = player_hud.gd. Os botões que fazem o mesmo que uma tecla seguem o caminho dela (`PlayPrefs.is_key`);
## aqui ficam os analógicos, os gatilhos (viram botões ao passar do meio) e o que só existe no controle.
func input(event: InputEvent, hud) -> bool:
	if event is InputEventJoypadMotion:
		return _axis(event, hud)
	if not event is InputEventJoypadButton or not hud.rpg:
		return false
	if PlayPrefs.is_key(event, "run"):
		runs = event.pressed
		return not hud.body_keys_off()
	if PlayPrefs.is_key(event, "block"):
		guards = event.pressed # a guarda em si segue o caminho da tecla
	for way in [["pace_up", 1], ["pace_down", -1]]:
		if PlayPrefs.down(event, way[0]) and hud.hold_pace(way[1]):
			return true
	for way in [["time_up", 1], ["time_down", -1]]:
		if PlayPrefs.down(event, way[0]) and hud.step_speed(way[1]):
			return true
	for way in [["slot_next", 1], ["slot_prev", -1]]: # #1452: com uma janela ou roda aberta o direcional é dela
		if PlayPrefs.down(event, way[0]) and hud.hotbar != null and not hud.body_keys_off() and not (hud.frame != null and hud.frame.menu_open()) \
				and not (hud.power_play != null and hud.power_play.view.wheel_open):
			hud.hotbar.step(way[1])
			return true
	if PlayPrefs.up(event, "strike") and hud.hotbar != null:
		hud.hotbar.let_go()
		return true
	if PlayPrefs.down(event, "strike") and not hud.body_keys_off():
		hud.strike_wanted.emit()
		return true
	return false


func _axis(event: InputEventJoypadMotion, hud) -> bool:
	match event.axis:
		JOY_AXIS_LEFT_X:
			walk.x = event.axis_value if absf(event.axis_value) > DEAD else 0.0
		JOY_AXIS_LEFT_Y:
			walk.y = event.axis_value if absf(event.axis_value) > DEAD else 0.0
		JOY_AXIS_RIGHT_X:
			turn.x = event.axis_value if absf(event.axis_value) > DEAD else 0.0
		JOY_AXIS_RIGHT_Y:
			turn.y = event.axis_value if absf(event.axis_value) > DEAD else 0.0
		JOY_AXIS_TRIGGER_LEFT, JOY_AXIS_TRIGGER_RIGHT:
			var button := pull(event)
			if button != null and not hud._body_input(button):
				hud.unclaimed.emit(button) # a câmera e os atalhos, como qualquer botão
	return false # os gatilhos também aproximam a vista de cima


## O gatilho que passou do meio (ou voltou), como botão; nulo = nada mudou.
func pull(event: InputEventJoypadMotion) -> InputEventJoypadButton:
	var pulled: bool = event.axis_value > PULL
	if not event.axis in [JOY_AXIS_TRIGGER_LEFT, JOY_AXIS_TRIGGER_RIGHT] or pulled == _pulled.get(event.axis, false):
		return null
	_pulled[event.axis] = pulled
	var button := InputEventJoypadButton.new()
	button.device = event.device
	button.button_index = (PlayPrefs.PAD_AXIS + event.axis) as JoyButton
	button.pressed = pulled
	return button


## Quanto a vista gira neste quadro (px de mouse).
func look(delta: float) -> Vector2:
	return turn * LOOK * delta
