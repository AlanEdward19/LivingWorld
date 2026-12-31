extends RefCounted
## #1308: no controle, A confirma e B volta em todo menu. O Godot só liga `ui_accept` e `ui_cancel` ao teclado; o direcional ele já liga.
## Conduzindo um corpo sem nada aberto por cima, os dois são do corpo (pular e esquivar): quem abre e fecha é `Scenes/app.gd`.

const BUTTONS := {"ui_accept": JOY_BUTTON_A, "ui_cancel": JOY_BUTTON_B}
static var _events := {} ## ação -> o evento ligado agora


static func set_on(on: bool) -> void:
	if on != _events.is_empty():
		return
	for action in BUTTONS:
		if on:
			var event := InputEventJoypadButton.new()
			event.button_index = BUTTONS[action]
			event.device = -1
			_events[action] = event
			InputMap.action_add_event(action, event)
		else:
			InputMap.action_erase_event(action, _events[action])
	if not on:
		_events.clear()


static func is_on() -> bool:
	return not _events.is_empty()
