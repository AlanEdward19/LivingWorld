extends VBoxContainer
## #46: tipos de prédio próprios no "Personalizar" do Novo mundo: o nome, os móveis que ele recebe e os cômodos que tem. O tipo entra na lista
## dos locais de trabalho; os ofícios que trabalham nele são os do lugar (`LocationTypeByProfession`).

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const TemplateShelf := preload("res://Scenes/creator/template_shelf.gd")

var wizard ## NewWorldWizard
var rows: VBoxContainer
var shelf: TemplateShelf
var _worker_items: Array = [] ## [ofício, botão ou seletor, item do seletor]: onde o nome do ofício aparece
var _old_place: Dictionary = {} ## ofício -> onde trabalhava antes de vir para um tipo próprio


func _ready() -> void:
	Kit.text("Seus tipos de prédio: nome, móveis e cômodos", self, 14)
	rows = VBoxContainer.new()
	add_child(rows)
	Kit.button("+ Tipo de prédio", self, add_type)
	shelf = TemplateShelf.new()
	shelf.kind = "building"
	shelf.current = func() -> String:
		var types: Array = WorldEditor.read_building_types(wizard.draft)
		return "" if types.is_empty() else WorldEditor.building_type_block(types[-1])
	shelf.used.connect(use_template)
	shelf.said.connect(func(text: String, good: bool): wizard.say(text, good))
	add_child(shelf)


func sync() -> void:
	if rows == null or wizard.draft == "":
		return
	if shelf.api == null and wizard.api != null:
		shelf.api = wizard.api
		shelf.load_list()
	for child in rows.get_children():
		child.queue_free()
	_worker_items.clear()
	for trade in WorldEditor.read_trades(wizard.draft):
		wizard.professions[trade.id] = trade.name # quem trabalha ali pode ser um ofício próprio (#96)
	for type in WorldEditor.read_building_types(wizard.draft):
		wizard.location_names[type.id] = type.name
		_row(type)


func add_type() -> void:
	apply({"id": -1, "name": "Prédio novo %d" % (WorldEditor.read_building_types(wizard.draft).size() + 1), "furnishings": [], "rooms": [], "recipe": {}})


func use_template(block: String) -> void:
	var type = JSON.parse_string(block)
	if type is Dictionary and type.has("Name"):
		apply({"id": -1, "name": String(type.Name), "furnishings": type.get("Furnishings", []), "rooms": type.get("Rooms", []), "recipe": type.get("Recipe", {})})


func apply(type: Dictionary) -> void:
	wizard.edit(WorldEditor.with_building_type(wizard.draft, type))
	sync()
	_tell()


func remove_type(id: int) -> void:
	if WorldEditor.read_workplaces(wizard.draft).any(func(w): return int(w.get("LocationTypeId", 0)) == id):
		wizard.show_error("Há um local de trabalho deste tipo. Troque ou tire o local antes de tirar o tipo.")
		return
	var out: String = wizard.draft
	for trade in WorldEditor.trades_at(out, id):
		out = WorldEditor.with_trade_place(out, trade, _place_before(trade))
	wizard.edit(WorldEditor.without_building_type(out, id))
	wizard.location_names.erase(id)
	sync()
	_tell()


## As outras listas da tela que mostram tipos de prédio: os locais de trabalho e os ofícios próprios (#96).
func _tell() -> void:
	wizard.custom.sync_buildings()
	wizard.custom.trades.sync_places()


## Um ofício próprio (#96) mudou de nome: troca o texto no lugar, sem refazer as linhas (quem saiu do campo pode estar clicando numa).
func rename_trade(id: int) -> void:
	for item in _worker_items:
		if item[0] == id and is_instance_valid(item[1]):
			if item[1] is OptionButton:
				item[1].set_item_text(item[2], String(wizard.professions[id]))
			else:
				item[1].text = "%s ✕" % String(wizard.professions[id])


## Para onde o ofício volta quando deixa um tipo próprio: o lugar de antes ou, sem ele, o primeiro tipo do lugar.
func _place_before(trade: int) -> int:
	var own: Array = WorldEditor.read_building_types(wizard.draft).map(func(t): return t.id)
	var places: Array = WorldEditor.building_types(wizard.draft).filter(func(t): return not (t in own))
	return int(_old_place.get(trade, places[0] if not places.is_empty() else 0))


func move_trade(trade: int, type_id: int) -> void:
	var now := WorldEditor.trade_place(wizard.draft, trade)
	if now < WorldEditor.FIRST_OWN_TYPE:
		_old_place[trade] = now
	wizard.edit(WorldEditor.with_trade_place(wizard.draft, trade, type_id))
	sync()
	wizard.custom.trades.sync_places()


func _row(type: Dictionary) -> void:
	var box := VBoxContainer.new()
	rows.add_child(box)
	var first := Kit.row(box, 6)
	var name_edit := LineEdit.new()
	name_edit.text = type.name
	name_edit.max_length = 40
	name_edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	name_edit.text_submitted.connect(func(_t): _rename(name_edit, type))
	name_edit.focus_exited.connect(_rename.bind(name_edit, type))
	first.add_child(name_edit)
	var remove := Button.new()
	remove.text = "✕"
	remove.tooltip_text = "Tirar este tipo de prédio"
	remove.pressed.connect(remove_type.bind(int(type.id)))
	first.add_child(remove)
	var catalog: Dictionary = WorldEditor.furniture(wizard.draft)
	_chips(box, "Móveis", type, "furnishings", catalog.keys(), func(id: String): return WorldEditor.piece_name(catalog, id))
	_chips(box, "Cômodos", type, "rooms", WorldEditor.room_kinds(wizard.draft), func(id: String): return id.capitalize())
	_makes(box, type)
	_workers(box, type)


## O que ele produz, igual a um tipo que o lugar já tem. Sem produzir nada não há renda, e ninguém escolhe trabalhar ali.
func _makes(parent: Control, type: Dictionary) -> void:
	var recipes: Dictionary = WorldEditor.read_recipes(wizard.draft)
	recipes.erase(str(int(type.id)))
	if recipes.is_empty():
		return
	var pick := OptionButton.new()
	pick.add_item("Não produz nada")
	pick.tooltip_text = "Sem produzir, o lugar não dá renda e quase ninguém trabalha nele"
	var keys := recipes.keys()
	for i in keys.size():
		pick.add_item("Produz o mesmo que %s" % String(wizard.location_names.get(int(keys[i]), "o tipo %s" % keys[i])))
		if recipes[keys[i]] == type.recipe:
			pick.select(i + 1)
	pick.item_selected.connect(func(at: int):
		type.recipe = {} if at == 0 else recipes[keys[at - 1]].duplicate(true)
		apply(type))
	parent.add_child(pick)


## Quem trabalha ali: o ofício deixa o lugar de antes e passa a este tipo.
func _workers(parent: Control, type: Dictionary) -> void:
	var flow := HFlowContainer.new()
	parent.add_child(flow)
	var here: Array[int] = WorldEditor.trades_at(wizard.draft, int(type.id))
	var others: Array = wizard.professions.keys().filter(func(id): return not (int(id) in here) and WorldEditor.trade_place(wizard.draft, int(id)) >= 0)
	var add := OptionButton.new()
	add.add_item("+ Quem trabalha ali")
	add.tooltip_text = "O ofício escolhido passa a trabalhar só neste tipo de prédio"
	for id in others:
		add.add_item(String(wizard.professions[id]))
		_worker_items.append([int(id), add, add.item_count - 1])
	add.item_selected.connect(func(at: int):
		if at > 0:
			move_trade(int(others[at - 1]), int(type.id)))
	flow.add_child(add)
	for id in here:
		var chip := Button.new()
		chip.text = "%s ✕" % String(wizard.professions.get(id, "Ofício"))
		_worker_items.append([int(id), chip, 0])
		chip.tooltip_text = "Volta a trabalhar onde trabalhava"
		chip.pressed.connect(func(): move_trade(id, _place_before(id)))
		flow.add_child(chip)
	if not here.is_empty() and type.recipe.is_empty():
		Kit.text("Sem produzir nada, este lugar não dá renda: quase ninguém vai querer trabalhar nele.", parent, 13)


## A lista escolhida em botões (clicar tira) e um seletor que acrescenta.
func _chips(parent: Control, label_text: String, type: Dictionary, key: String, options: Array, label_of: Callable) -> void:
	if options.is_empty():
		return
	var flow := HFlowContainer.new()
	parent.add_child(flow)
	var add := OptionButton.new()
	add.add_item("+ %s" % label_text)
	for id in options:
		add.add_item(label_of.call(String(id)))
	add.item_selected.connect(func(at: int):
		if at > 0:
			type[key] = type[key] + [String(options[at - 1])]
			apply(type))
	flow.add_child(add)
	for i in type[key].size():
		var chip := Button.new()
		chip.text = "%s ✕" % label_of.call(String(type[key][i]))
		chip.tooltip_text = "Tirar"
		chip.pressed.connect(func():
			var left: Array = type[key].duplicate()
			left.remove_at(i)
			type[key] = left
			apply(type))
		flow.add_child(chip)


func _rename(edit, type: Dictionary) -> void:
	if not is_instance_valid(edit) or edit.is_queued_for_deletion() or not is_inside_tree():
		return
	var text: String = edit.text.strip_edges()
	if text == "" or text == String(type.name):
		edit.text = type.name
		return
	type.name = text
	wizard.edit(WorldEditor.with_building_type(wizard.draft, type))
	wizard.location_names[type.id] = text
	_tell()
