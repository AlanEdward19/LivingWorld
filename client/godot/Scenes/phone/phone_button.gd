extends Button
## #1366: o botão "Celular" na tela de quem joga, e a tecla T (se nenhuma outra ação de quem joga a usa). Some no mundo sem celular: quem diz é o motor.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PhoneView := preload("res://Scenes/phone/phone_view.gd")
const FALLBACK := KEY_T ## N é o mapa (#1452)
const ASK_AGAIN := 60.0 ## segundos até perguntar de novo a quem não tem (a criança faz 12 anos, a rede volta)

var app
var phone: Control
var _clock := 0.0
var _ask := 0.0
var _body := -1 ## de quem foi a última pergunta: trocar de corpo pergunta de novo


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
	if phone.is_open or phone.known_for != app.player_hud.player_id or not phone.exists or not app.player_hud.is_active or not app.player_frame.visible:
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
		var code := key()
		text = "Celular" + ("  [%s]" % PlayPrefs.key_name(code) if code != KEY_NONE else "")


## Corpo novo, mundo novo: o motor diz se há celular antes de o botão aparecer.
func _learn() -> void:
	if not app.player_hud.is_active or app.player_hud.player_id == "":
		phone.forget()
		_ask = 0.0
		return
	if phone.known_for not in ["", app.player_hud.player_id] or _body != app.player_hud.npc_id:
		_body = app.player_hud.npc_id
		phone.forget()
		_ask = 0.0
	if phone.exists:
		return
	_ask -= 0.25
	if _ask > 0.0:
		return
	_ask = ASK_AGAIN if phone.known_for == app.player_hud.player_id else 3.0
	phone.ask()


func _unhandled_key_input(event: InputEvent) -> void:
	if not event.pressed or event.echo:
		return
	var mine: bool = key() != KEY_NONE and event.keycode == key() # a tecla sem código (o teclado ABNT manda 0) não é de ninguém
	if phone.is_open and (mine or event.keycode == KEY_ESCAPE) or visible and mine:
		phone.toggle()
		get_viewport().set_input_as_handled()
