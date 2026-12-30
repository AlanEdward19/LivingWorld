extends HBoxContainer
## #1368: o catálogo de poderes na tela: a lista à esquerda, com procura, e à direita o que o escolhido faz, custa, o que o enfraquece e de onde pode ter
## vindo. Serve à ficha da pessoa e ao criador de personagem. Tudo vem do servidor (`GET /powers/catalog`): nenhum poder é conhecido aqui.

signal chosen(power: Dictionary, origin: String) ## o botão do poder à vista
signal loaded()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const POWER_EDITOR := "res://Scenes/creator/power_editor.gd" ## lido só quando a pessoa pede para criar
const WorldEditor := preload("res://Scenes/world_editor.gd")
const FROM := {"world": "Já existe neste mundo", "own": "Criado por você"}

var api
var host: Control ## a tela inteira em que o editor de poder abre por cima
var entries: Array = []
var origins: Array = []
var may_give := false
var has: Array = [] ## os ids dos poderes da pessoa consultada
var error := ""
var showing: Callable = func(_power: Dictionary) -> bool: return true ## quais entram na lista
var marked: Callable = func(_id: String) -> bool: return false ## os que levam ✓
var action_of: Callable = func(_power: Dictionary) -> String: return "Escolher" ## o texto do botão
var origin_of: Callable = func(_id: String) -> String: return "" ## a origem já escolhida para o poder; vazio = a primeira da lista
var with_origin := true
var editor: Control

var search: LineEdit
var list: ItemList
var create_button: Button
var heading: Label
var details: Label
var origin_row: Control
var origin_pick: OptionButton
var origin_text: Label
var action: Button
var _shown: Array = []
var _asked := 0


func _init() -> void:
	add_theme_constant_override("separation", 16)
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	size_flags_vertical = Control.SIZE_EXPAND_FILL
	var left := VBoxContainer.new()
	left.custom_minimum_size.x = 250
	add_child(left)
	search = LineEdit.new()
	search.placeholder_text = "Procurar por nome ou efeito"
	search.clear_button_enabled = true
	search.text_changed.connect(func(_t: String): _fill())
	search.text_submitted.connect(func(_t: String): list.grab_focus())
	left.add_child(search)
	list = ItemList.new()
	list.custom_minimum_size = Vector2(250, 240)
	list.size_flags_vertical = Control.SIZE_EXPAND_FILL
	list.item_selected.connect(func(_i: int): _show_details())
	list.item_activated.connect(func(_i: int): (origin_pick if with_origin and origin_row.visible else action).grab_focus())
	left.add_child(list)
	create_button = Kit.button("Criar um poder novo…", left, open_editor)
	var right := VBoxContainer.new()
	right.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	right.add_theme_constant_override("separation", 8)
	add_child(right)
	heading = Kit.text("", right, 21, Kit.GOLD)
	var scroll := ScrollContainer.new()
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.custom_minimum_size.y = 150
	right.add_child(scroll)
	details = Kit.text("", scroll, 16, Color(1, 1, 1, 0.9))
	details.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	origin_row = VBoxContainer.new()
	right.add_child(origin_row)
	Kit.text("De onde veio", origin_row, 15)
	origin_pick = OptionButton.new()
	origin_pick.custom_minimum_size.y = 38
	origin_pick.item_selected.connect(func(_i: int): _say_origin())
	origin_row.add_child(origin_pick)
	origin_text = Kit.text("", origin_row, 14)
	action = Kit.big_button("", right, press, 46)


## Lê o catálogo; com `npc`, também o que a pessoa já tem. `select` = o id a deixar à vista.
func load_list(npc: int = -1, select: String = "") -> void:
	_asked += 1
	var mine := _asked
	var response: Dictionary = await api.powers_to_give(npc)
	if mine != _asked or not is_instance_valid(list):
		return
	var body: Dictionary = response.body if response.ok and response.body is Dictionary else {}
	error = "" if response.ok else "Não deu para ler o catálogo de poderes (erro %d)." % int(response.status)
	entries = body.get("powers", [])
	origins = body.get("origins", [])
	may_give = bool(body.get("mayGive", false))
	has = body.get("has", []) if body.get("has") is Array else []
	create_button.disabled = not may_give
	_fill(select)
	loaded.emit()


func power() -> Dictionary:
	var at := list.get_selected_items()
	return _shown[at[0]] if not at.is_empty() and at[0] < _shown.size() else {}


func origin() -> String:
	return String(origin_pick.get_item_metadata(origin_pick.selected)) if origin_pick.selected >= 0 else ""


## Põe à vista o poder `id`; false se a lista não o tem.
func pick(id: String, from: String = "") -> bool:
	for i in _shown.size():
		if String(_shown[i].id) == id:
			list.select(i)
			list.ensure_current_is_visible()
			_show_details()
			for at in origin_pick.item_count:
				if String(origin_pick.get_item_metadata(at)) == from:
					origin_pick.select(at)
					_say_origin()
			return true
	return false


func press() -> void:
	if not power().is_empty() and not action.disabled:
		chosen.emit(power(), origin())


## Refaz as marcas e o botão sem ler de novo.
func sync() -> void:
	_fill()


func _fill(select: String = "") -> void:
	var before := select if select != "" else String(power().get("id", ""))
	var wanted := search.text.strip_edges().to_lower()
	_shown = entries.filter(func(p): return showing.call(p) and (wanted == "" or wanted in _words(p)))
	list.clear()
	for p in _shown:
		list.add_item(("✓ " if marked.call(String(p.id)) else "") + String(p.name))
	if not _shown.is_empty() and not pick(before):
		list.select(0)
	_show_details()


static func _words(p: Dictionary) -> String:
	return " ".join([p.name, p.description] + (p.does as Array)).to_lower()


func _show_details() -> void:
	var p := power()
	var none := p.is_empty()
	heading.text = "" if none else String(p.name)
	details.text = (error if error != "" else "Nenhum poder com essas palavras." if search.text != "" else "Nenhum poder aqui.") if none else describe(p)
	action.visible = not none
	origin_row.visible = not none and with_origin
	if none:
		return
	action.text = String(action_of.call(p))
	action.disabled = not may_give
	origin_pick.clear()
	for o in origins:
		if String(o.id) in p.origins:
			origin_pick.add_item(String(o.name))
			origin_pick.set_item_metadata(origin_pick.item_count - 1, String(o.id))
			if String(o.id) == String(origin_of.call(String(p.id))):
				origin_pick.select(origin_pick.item_count - 1)
	origin_pick.disabled = String(origin_of.call(String(p.id))) != "" # para trocar, tira e escolhe de novo
	_say_origin()


func _say_origin() -> void:
	var id := origin()
	for o in origins:
		if String(o.id) == id:
			origin_text.text = String(o.description)


static func describe(p: Dictionary) -> String:
	var lines: Array[String] = [String(p.description)]
	lines.append("\nO que faz: %s." % _join(p.does, "nada que se veja"))
	lines.append("Quanto custa: %s." % _join(p.costs, "nada"))
	lines.append("Enfraquece com: %s." % _join(p.weakTo, "nada conhecido"))
	if String(p.brings) != "":
		lines.append("Traz junto: %s." % String(p.brings))
	lines.append("Age sozinho, sem precisar mandar." if bool(p.passive) else "Só age quando a pessoa usa.")
	if bool(p.inherits):
		lines.append("Quem nasce com ele pode passá-lo aos filhos.")
	lines.append(String(FROM.get(String(p.kind), "Do pacote %s" % String(p.from))) + ".")
	return "\n".join(lines)


static func _join(parts: Array, none: String) -> String:
	return none if parts.is_empty() else "; ".join(PackedStringArray(parts))


# --- criar um poder novo ------------------------------------------------------------

## O editor de poderes que o criador de mundos já usa; o que ele aceita vira modelo guardado, e modelo guardado está no catálogo.
func open_editor() -> void:
	if editor != null:
		return
	editor = load(POWER_EDITOR).new()
	host.add_child(editor)
	editor.taken = entries.map(func(p): return String(p.id))
	editor.done.connect(_keep)
	editor.cancelled.connect(close_editor)
	await editor.setup(api, [])


func close_editor() -> void:
	if editor != null:
		editor.queue_free()
		editor = null
		create_button.grab_focus()


func _keep(powers: Array) -> void:
	for p in powers:
		var saved: Dictionary = await api.save_creator_template("power", String(p.Id).left(40), WorldEditor.emit(p))
		if not saved.ok:
			if editor != null:
				editor._say(String(saved.error), Kit.ERROR)
			return
	close_editor()
	search.text = ""
	if not powers.is_empty():
		await load_list(_npc, String(powers.back().Id))


var _npc := -1


## Lê de novo para a pessoa `npc` (a criação de um poder volta a ela).
func open_for(npc: int, select: String = "") -> void:
	_npc = npc
	await load_list(npc, select)
