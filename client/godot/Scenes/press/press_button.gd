extends Button
## #1566: o botão "Jornal" na tela de quem joga, e a tecla que quem joga escolher nas Opções. Some no mundo sem jornal: quem diz é o motor.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PressView := preload("res://Scenes/press/press_view.gd")
const AdvanceWindow := preload("res://Scenes/advance_window.gd")
const ASK_AGAIN := 60.0 ## segundos até perguntar de novo onde não há

var app
var press: Control
var _clock := 0.0
var _ask := 0.0
var _fails := 0 ## respostas seguidas que não disseram se há jornal: cada uma dobra a espera
var _body := -1


static func attach(p_app, parent: Node) -> Button:
	var button = new()
	button.app = p_app
	button.name = "PressButton"
	button.visible = false
	button.focus_mode = Control.FOCUS_NONE
	button.set_anchors_preset(Control.PRESET_CENTER_RIGHT)
	button.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	button.offset_right = -14
	button.offset_top = 84
	button.tooltip_text = "As notícias do mundo: a edição de hoje e as antigas"
	var view := PressView.new()
	view.api = p_app.player_hud.api
	view.player_of = func() -> String: return p_app.player_hud.player_id
	view.date_of = func(ms: float) -> String: return AdvanceWindow.date_text(p_app.day_cycle, ms)
	view.warning.connect(func(text: String): p_app.toasts.push(text))
	view.visibility_changed.connect(func(): p_app._on_player_menu(view.visible))
	parent.add_child(view)
	p_app.modal.watch(view) # o tempo para enquanto se lê
	button.press = view
	button.pressed.connect(func(): view.toggle())
	parent.add_child(button)
	return button


func wanted() -> bool:
	if press.is_open or press.known_for != app.player_hud.player_id or not press.exists or not app.player_hud.is_active or not app.player_frame.visible:
		return false
	return app.buy_mode == null or not app.buy_mode.is_open


func _process(delta: float) -> void:
	_clock -= delta
	if _clock > 0.0:
		return
	_clock = 0.25
	_learn()
	visible = wanted()
	if visible:
		var code := PlayPrefs.code("press")
		text = "Jornal" + ("  [%s]" % PlayPrefs.key_name(code) if code != KEY_NONE else "")


## Corpo novo, mundo novo: o motor diz se há jornal antes de o botão aparecer.
func _learn() -> void:
	if not app.player_hud.is_active or app.player_hud.player_id == "":
		press.forget()
		_ask = 0.0
		_fails = 0
		return
	if press.known_for not in ["", app.player_hud.player_id] or _body != app.player_hud.npc_id:
		_body = app.player_hud.npc_id
		press.forget()
		_ask = 0.0
		_fails = 0
	if press.exists:
		return
	_ask -= 0.25
	if _ask > 0.0:
		return
	_ask = ASK_AGAIN if press.known_for == app.player_hud.player_id else minf(ASK_AGAIN, 3.0 * pow(2.0, _fails))
	_fails = mini(_fails + 1, 5)
	press.ask()


func _unhandled_key_input(event: InputEvent) -> void:
	if not event.pressed or event.echo:
		return
	var key := PlayPrefs.code("press")
	var mine: bool = key != KEY_NONE and event.keycode == key
	if press.is_open and (mine or event.keycode == KEY_ESCAPE) or visible and mine and not app.modal.active:
		press.toggle()
		get_viewport().set_input_as_handled()
