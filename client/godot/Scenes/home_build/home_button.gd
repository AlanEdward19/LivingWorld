extends Button
## #1365: o botão "Construir e mobiliar" na tela de quem está dentro de casa, e a tecla dele: a que o jogador escolheu nas Opções ou, sem escolha, B
## (se nenhuma outra ação de quem joga a usa). Quem diz se há o que construir é o motor, quando o modo abre.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const FALLBACK := KEY_B

var app
var _clock := 0.0


static func attach(p_app, parent: Node) -> Button:
	var button = new()
	button.app = p_app
	button.name = "HomeBuildButton"
	button.visible = false
	button.focus_mode = Control.FOCUS_NONE
	button.set_anchors_preset(Control.PRESET_CENTER_RIGHT)
	button.grow_horizontal = Control.GROW_DIRECTION_BEGIN
	button.offset_right = -14
	button.tooltip_text = "Abre a sua casa vista de cima: comprar móveis, levantar paredes, abrir janelas, trocar o telhado"
	button.pressed.connect(func(): p_app.toggle_buy_mode())
	parent.add_child(button)
	return button


## A tecla que abre: a das Opções; senão B, se está livre.
static func key() -> int:
	var chosen := PlayPrefs.code("buy")
	if chosen != KEY_NONE:
		return chosen
	for action in PlayPrefs.ACTIONS:
		if action[3] == PlayPrefs.PLAY and PlayPrefs.code(action[0]) == FALLBACK:
			return KEY_NONE
	return FALLBACK


func wanted() -> bool:
	if app.buy_mode == null or app.buy_mode.is_open or app.player_hud == null or not app.player_hud.is_active or not app.player_frame.visible:
		return false
	return app.player_frame.is_inside() and app.stage.active and int(app.session.interior_building) >= 0 and _mine()


## O prédio é a casa de quem se joga? O motor diz quem mora nele.
func _mine() -> bool:
	return int(app.player_hud.npc_id) in app.store.building_states.get(int(app.session.interior_building), {}).get("residents", [])


func _process(delta: float) -> void:
	_clock -= delta
	if _clock > 0.0:
		return
	_clock = 0.25
	visible = wanted()
	if visible:
		var code := key()
		text = "Construir e mobiliar" + ("  [%s]" % PlayPrefs.key_name(code) if code != KEY_NONE else "")


func _unhandled_key_input(event: InputEvent) -> void:
	if event.pressed and not event.echo and visible and PlayPrefs.code("buy") == KEY_NONE and event.keycode == key():
		app.toggle_buy_mode()
		get_viewport().set_input_as_handled()
