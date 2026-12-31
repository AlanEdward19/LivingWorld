extends CanvasLayer
## #1174: a conversa com quem zela pela história. A fala em destaque e as respostas numeradas (1 a 9), como nas outras conversas; as que valem agora vêm do motor. Não prende o jogo:
## quem não responde já escolheu, e o motor segue.

const Window := preload("res://Scenes/conversation_window.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const ANSWERS := {
	"return": ["Devolvo o que trouxe e o que levei.", "o que não é daqui sai das suas mãos"],
	"mend": ["Conserto o que mudei e não mexo mais.", "se mexer de novo, o acordo acaba"],
	"serve": ["Trabalho para vocês.", "você passa a responder ao chamado"],
	"leave": ["Vou embora deste tempo.", "há prazo para partir"],
	"refuse": ["Não.", "virão atrás de você"],
}
const STEPS := {
	"follow": "Continuam a seguir você.", "intercept": "Barraram o seu caminho.", "charge": "Estão cobrando o que você mudou.", "capture": "Vieram levar você.",
}
const DEALS := {
	"return": "Você combinou devolver.", "mend": "Você combinou consertar e não mexer mais.", "serve": "Você combinou servir.", "leave": "Você combinou ir embora deste tempo.",
}

var app
var data
var view := {}
var answers: Array = []
var panel: PanelContainer
var box: VBoxContainer
var _answering := false
var _why := ""


func setup(p_app, p_data) -> void:
	name = "GuardianTalk"
	app = p_app
	data = p_data
	layer = 37
	visible = false
	panel = PanelContainer.new()
	panel.add_theme_stylebox_override("panel", Window._panel_style())
	panel.set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
	panel.anchor_left = 0.3
	panel.anchor_right = 0.7
	panel.anchor_top = 0.78
	panel.anchor_bottom = 0.78
	panel.grow_vertical = Control.GROW_DIRECTION_BEGIN
	add_child(panel)
	box = VBoxContainer.new()
	box.add_theme_constant_override("separation", 6)
	panel.add_child(box)


## `guardian` da resposta do motor ({} = ninguém fala com ele agora). Só redesenha quando a conversa muda.
func hear(guardian: Dictionary) -> void:
	if guardian == view:
		return
	if guardian.get("step") != view.get("step"):
		_why = ""
	view = guardian
	answers = view.get("answers", []).filter(func(one): return ANSWERS.has(one))
	_draw()


func _draw() -> void:
	for child in box.get_children():
		box.remove_child(child)
		child.queue_free()
	visible = not view.is_empty() and (not answers.is_empty() or view.has("agentId"))
	if not visible:
		return
	var who := String(view.get("agentName", ""))
	_line("%s, de %s" % [who, view.name] if who != "" else String(view.name), 18, Color.WHITE)
	if view.has("deal"):
		_line(DEALS.get(view.deal, ""), 0, Color(1, 1, 1, 0.85))
	else:
		_line(String(view.says), Window.SAID_SIZE, Color("e6c36a"))
		if STEPS.has(view.step):
			_line("· " + STEPS[view.step], 0, Color(1, 1, 1, 0.75))
	for i in answers.size():
		var words: Array = ANSWERS[answers[i]]
		var button := Button.new()
		button.text = "%d. %s (%s)" % [i + 1, words[0], words[1]]
		button.alignment = HORIZONTAL_ALIGNMENT_LEFT
		button.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		button.focus_mode = Control.FOCUS_NONE
		button.disabled = _answering
		button.pressed.connect(pick.bind(i))
		box.add_child(button)
	if _why != "":
		_line(_why, 0, Window.WARN)


func _line(text: String, size: int, color: Color) -> void:
	if text == "":
		return
	var label := Label.new()
	label.text = text
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.add_theme_color_override("font_color", color)
	if size > 0:
		label.add_theme_font_size_override("font_size", roundi(size * PlayPrefs.subtitle_scale))
	box.add_child(label)


func pick(index: int) -> void:
	if _answering or index >= answers.size():
		return
	_answering = true
	_draw()
	var response: Dictionary = await data.answer_guardian(app.player_hud.player_id, answers[index])
	_answering = false
	if not is_inside_tree():
		return
	_why = "" if response.ok else String(response.error)
	if response.ok:
		get_parent().hear(response.body)
	_draw()


func _input(event: InputEvent) -> void:
	if not visible or app.modal.active or not (event is InputEventKey and event.pressed and not event.echo) or get_viewport().gui_get_focus_owner() is LineEdit:
		return
	if event.keycode >= KEY_1 and event.keycode < KEY_1 + mini(answers.size(), Window.MAX_KEYS):
		get_viewport().set_input_as_handled()
		pick(event.keycode - KEY_1)
