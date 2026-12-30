extends RefCounted
## #1361: o controle conduzindo o corpo: analógico esquerdo anda, direito olha, L3 corre (dois toques: supervelocidade), direcional segura o ritmo, gatilho esquerdo ergue a
## guarda, direito golpeia quem está na mira e RB usa o poder (segurar: a roda, apontada pelo analógico direito). O resto do jogo no controle é a #1308.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const DEAD := 0.25
const PULL := 0.5 ## gatilho puxado
const LOOK := 900.0 ## px de mouse por segundo no fim do curso

var walk := Vector2.ZERO ## para onde o esquerdo aponta (y para baixo, como o teclado)
var turn := Vector2.ZERO ## o direito
var runs := false ## L3 segurado
var guards := false
var _strikes := false


## Verdadeiro = o evento era do corpo. `hud` = player_hud.gd.
func input(event: InputEvent, hud) -> bool:
	if event is InputEventJoypadMotion:
		return _axis(event, hud)
	if not event is InputEventJoypadButton or not hud.rpg:
		return false
	match event.button_index:
		JOY_BUTTON_LEFT_STICK:
			runs = event.pressed
			if hud.body_keys_off():
				return false
			if event.pressed:
				hud.run.press(Time.get_ticks_msec(), PlayPrefs.tap_ms, PlayPrefs.run_toggles)
			else:
				hud.run.release(PlayPrefs.run_toggles)
			return true
		JOY_BUTTON_DPAD_UP, JOY_BUTTON_DPAD_DOWN:
			return event.pressed and hud.hold_pace(1 if event.button_index == JOY_BUTTON_DPAD_UP else -1)
		JOY_BUTTON_RIGHT_SHOULDER:
			return hud.power_play != null and not hud.body_keys_off() and hud.power_play.power_key(event.pressed)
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
		JOY_AXIS_TRIGGER_LEFT:
			var pulled: bool = event.axis_value > PULL and not hud.body_keys_off()
			if pulled != guards:
				guards = pulled
				hud.hold_guard(pulled)
		JOY_AXIS_TRIGGER_RIGHT:
			var pulled: bool = event.axis_value > PULL and not hud.body_keys_off()
			if pulled and not _strikes:
				hud.strike_wanted.emit()
			_strikes = pulled
	return false # os gatilhos também aproximam a vista de cima


## Quanto a vista gira neste quadro (px de mouse).
func look(delta: float) -> Vector2:
	return turn * LOOK * delta
