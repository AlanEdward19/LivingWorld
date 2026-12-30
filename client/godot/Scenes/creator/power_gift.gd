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
var _close_button: Button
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
	_close_button = Kit.button("Fechar (Esc)", top, close)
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
	if not is_open or npc_id != id:
		return
	if not catalog.may_give and catalog.error == "":
		_say("Neste servidor, só quem administra dá ou tira poderes.", Kit.ERROR)
	_chain()
	catalog.list.grab_focus()


func show_side(take: bool) -> void:
	taking = take
	tabs[0].set_pressed_no_signal(not take)
	tabs[1].set_pressed_no_signal(take)
	title.text = ("Tirar poder de %s" if take else "Dar poder a %s") % npc_name
	catalog.with_origin = not take
	catalog.create_button.visible = not take
	catalog.sync()
	_chain()


## Tab dá a volta só pela janela. Refeito a cada mudança do que está à vista.
func _chain() -> void:
	Kit.chain_focus([tabs[0], tabs[1], _close_button, catalog.search, catalog.type_pick, catalog.list, catalog.create_button, catalog.preview,
		catalog.origin_pick if catalog.origin_row.visible else null, catalog.action])


## O mundo e os botões atrás da janela não recebem o foco enquanto ela está aberta.
func _keep_focus(owner_now: Control) -> void:
	if is_visible_in_tree() and catalog.editor == null and not is_ancestor_of(owner_now):
		catalog.list.grab_focus.call_deferred()


func _enter_tree() -> void:
	get_viewport().gui_focus_changed.connect(_keep_focus)


func _exit_tree() -> void:
	get_viewport().gui_focus_changed.disconnect(_keep_focus)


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
	# a janela pode trocar de pessoa ou de lado enquanto o mundo responde: o pedido e a resposta são de quem estava nela
	var id := npc_id
	var who := npc_name
	var take := taking
	await before.call()
	var response: Dictionary
	if take:
		response = await api.revoke_power(id, String(power.id))
	else:
		response = await api.grant_power(id, String(power.id), origin)
	_busy = false
	var here := is_open and npc_id == id
	if not response.ok:
		var why := String(response.body.get("error", "")) if response.body is Dictionary else ""
		if here:
			_say(why if why != "" else "O mundo não respondeu (erro %d)." % int(response.status), Kit.ERROR)
		return
	changed.emit(id)
	if not here:
		return
	_say(("%s não tem mais “%s”." if take else "%s agora tem “%s”.") % [who, String(power.name)], Kit.OK)
	await catalog.open_for(id)
	if not is_open or npc_id != id:
		return
	_chain()
	if catalog.editor == null: # o botão já fala de outro poder (ou sumiu): Enter outra vez não dá um segundo sem querer
		catalog.list.grab_focus()


func _say(text: String, color: Color = Kit.SOFT) -> void:
	status.text = text
	status.add_theme_color_override("font_color", color)


func _unhandled_input(event: InputEvent) -> void:
	if visible and catalog.editor == null and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
