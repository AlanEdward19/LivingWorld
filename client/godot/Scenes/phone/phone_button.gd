extends Button
## #1366: o botão "Celular" na tela de quem joga, e a tecla N (se nenhuma outra ação de quem joga a usa). Some no mundo sem celular: quem diz é o motor.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PhoneView := preload("res://Scenes/phone/phone_view.gd")
const FALLBACK := KEY_N

var app
var phone: Control
var _clock := 0.0


static func attach(p_app, parent: Node) -> Button:
	var button = new()
	button.app = p_app
	button.name = "PhoneButton"
	button.visible = false
	button.focus_mode = Control.FOCUS_NONE
	button.set_anchors_preset(Control.PRESET_CENTER_RIGHT)
	button.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	button.offset_right = -14
	button.offset_top = 44
	button.tooltip_text = "Fale com quem você conhece, cuide do dinheiro e das contas, procure vaga e casa para alugar"
	var view := PhoneView.new()
	view.api = p_app.player_hud.api
	view.player_of = func() -> String: return p_app.player_hud.player_id
	view.warning.connect(func(text: String): p_app.toasts.push(text))
	view.visibility_changed.connect(func(): p_app._on_player_menu(view.visible))
	parent.add_child(view)
	p_app.modal.watch(view) # o tempo para enquanto se lê, como nas outras janelas
	button.phone = view
	button.pressed.connect(func(): view.toggle())
	parent.add_child(button)
	return button


static func key() -> int:
	for action in PlayPrefs.ACTIONS:
		if action[3] != PlayPrefs.WATCH and PlayPrefs.code(action[0]) == FALLBACK:
			return KEY_NONE
	return FALLBACK


func wanted() -> bool:
	if phone.is_open or phone.missing_for == app.player_hud.player_id or not app.player_hud.is_active or not app.player_frame.visible:
		return false
	return app.buy_mode == null or not app.buy_mode.is_open


func _process(delta: float) -> void:
	_clock -= delta
	if _clock > 0.0:
		return
	_clock = 0.25
	visible = wanted()
	if visible:
		var code := key()
		text = "Celular" + ("  [%s]" % PlayPrefs.key_name(code) if code != KEY_NONE else "")


func _unhandled_key_input(event: InputEvent) -> void:
	if not event.pressed or event.echo:
		return
	if phone.is_open and event.keycode in [KEY_ESCAPE, key()] or visible and event.keycode == key() and key() != KEY_NONE:
		phone.toggle()
		get_viewport().set_input_as_handled()
