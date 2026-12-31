extends Control
## #1308: o aviso único das teclas que mudaram, para quem já jogava: o que mudou, e o botão que devolve as teclas de antes. Conta como janela
## (`modal.gd`): enquanto está à vista, nenhuma tecla é do corpo.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")

var app
var text: Label
var keep_button: Button
var old_button: Button


func _init(p_app) -> void:
	app = p_app
	visible = false
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var box := Kit.screen(self, 560)
	Kit.title("As teclas mudaram", 26, box, Kit.GOLD)
	text = Kit.text("", box, 16, Color.WHITE)
	keep_button = Kit.big_button("Entendi", box, close, 46)
	old_button = Kit.button("Voltar às minhas teclas antigas", box, _back_to_old)
	Kit.text("Dá para trocar qualquer tecla, ou desfazer isto, em Opções › Controles.", box, 13)


## Mostra se há o que dizer; uma vez só (`GameSettings.tell_keys`).
func offer() -> void:
	if app.settings == null or visible or app.modal.active or not app.settings.keys_changed:
		return
	text.text = app.settings.tell_keys()
	visible = true
	keep_button.grab_focus()


func _back_to_old() -> void:
	app.settings.bindings = PlayPrefs.with_old_keys(app.settings.bindings)
	app.settings.apply(get_tree())
	app.settings.save()
	if app.player_frame != null:
		app.player_frame.refresh_keys()
	close()
	app.toasts.push("As teclas de antes voltaram.")


func close() -> void:
	visible = false


func _unhandled_input(event: InputEvent) -> void:
	if visible and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
