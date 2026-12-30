extends Control
## #1368: dar ou tirar o poder de uma pessoa, a partir da ficha dela ("Mais ▾") ou do menu de quem joga. Quem decide é o motor: aqui se escolhe no
## catálogo, vê o que faz, o que custa e o que enfraquece, diz de onde veio e confirma.

signal closed()
signal changed(npc_id: int)
signal warning(text: String)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Catalog := preload("res://Scenes/creator/power_catalog.gd")

var api
var before: Callable = func() -> void: pass ## antes de mandar: solta a pausa de quem assiste, que recusa comandos
var is_open := false
var npc_id := -1
var npc_name := ""
var taking := false
var catalog: Catalog
var status: Label
var title: Label
var tabs: Array[Button] = []
var _busy := false


func _init() -> void:
	visible = false
	mouse_filter = Control.MOUSE_FILTER_STOP
	var dim := ColorRect.new()
	dim.color = Color(0.02, 0.03, 0.05, 0.62)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(dim)
	var box := Kit.screen(self, 960)
	box.add_theme_constant_override("separation", 10)
	var top := Kit.row(box)
	title = Kit.text("", top, 25, Color.WHITE)
	title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	for pair in [["Dar", false], ["Tirar", true]]:
		var tab := Kit.button(pair[0], top, func(): show_side(pair[1]))
		tab.toggle_mode = true
		tab.custom_minimum_size.x = 90
		tabs.append(tab)
	Kit.button("Fechar (Esc)", top, close)
	catalog = Catalog.new()
	catalog.host = self
	catalog.custom_minimum_size.y = 440
	catalog.showing = func(p: Dictionary) -> bool: return (String(p.id) in catalog.has) == taking
	catalog.action_of = func(p: Dictionary) -> String: return ("Tirar de %s" if taking else "Dar a %s") % npc_name
	catalog.chosen.connect(_send)
	box.add_child(catalog)
	status = Kit.text("", box, 16)
	status.custom_minimum_size.y = 24
	status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER


func open(id: int, who: String, take: bool = false) -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	npc_id = id
	npc_name = who
	catalog.api = api
	catalog.search.text = ""
	is_open = true
	visible = true
	_say("")
	show_side(take)
	await catalog.open_for(id)
	if not is_open:
		return
	if not catalog.may_give and catalog.error == "":
		_say("Neste servidor, só quem administra dá ou tira poderes.", Kit.ERROR)
	catalog.list.grab_focus()


func show_side(take: bool) -> void:
	taking = take
	tabs[0].set_pressed_no_signal(not take)
	tabs[1].set_pressed_no_signal(take)
	title.text = ("Tirar poder de %s" if take else "Dar poder a %s") % npc_name
	catalog.with_origin = not take
	catalog.create_button.visible = not take
	catalog.sync()


func close() -> void:
	if not is_open:
		return
	catalog.close_editor()
	is_open = false
	visible = false
	closed.emit()


func _send(power: Dictionary, origin: String) -> void:
	if _busy:
		return
	_busy = true
	await before.call()
	var response: Dictionary
	if taking:
		response = await api.revoke_power(npc_id, String(power.id))
	else:
		response = await api.grant_power(npc_id, String(power.id), origin)
	_busy = false
	if not response.ok:
		var why := String(response.body.get("error", "")) if response.body is Dictionary else ""
		_say(why if why != "" else "O mundo não respondeu (erro %d)." % int(response.status), Kit.ERROR)
		return
	_say(("%s não tem mais “%s”." if taking else "%s agora tem “%s”.") % [npc_name, String(power.name)], Kit.OK)
	changed.emit(npc_id)
	await catalog.open_for(npc_id)


func _say(text: String, color: Color = Kit.SOFT) -> void:
	status.text = text
	status.add_theme_color_override("font_color", color)


func _unhandled_input(event: InputEvent) -> void:
	if visible and catalog.editor == null and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
