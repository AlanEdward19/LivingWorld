extends Button
## #1365: o botão "Construir e mobiliar" na tela de quem está dentro de casa, e a tecla dele, a das Opções («buy», B de fábrica;
## quem a ouve é o player_hud.gd). Quem diz se há o que construir é o motor, quando o modo abre.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")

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
		text = "%s  [%s]" % [tr("Construir e mobiliar"), PlayPrefs.key_name(PlayPrefs.code("buy"))]
