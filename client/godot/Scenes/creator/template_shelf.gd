extends HFlowContainer
## #46: os modelos salvos de um tipo (família, planta, poder ou tipo de prédio): guardar o que se montou com um nome, usar e apagar.
## O servidor guarda o texto do bloco sem mudar nada; usar um modelo dá o mesmo que montar à mão. Na coluna estreita, o guardar desce de linha.

signal used(block: String) ## o texto do bloco escolhido
signal said(text: String, good: bool)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const MAX_NAME := 40

var api
var kind := ""
var current: Callable ## devolve o texto do bloco de agora ("" = nada para guardar)
var list: Array = []
var pick: OptionButton
var use_button: Button
var drop_button: Button
var name_edit: LineEdit
var _asked_to_drop := ""


func _init() -> void:
	add_theme_constant_override("h_separation", 6)
	add_theme_constant_override("v_separation", 6)
	pick = OptionButton.new()
	pick.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	pick.fit_to_longest_item = false
	pick.clip_text = true
	pick.custom_minimum_size.x = 220
	pick.item_selected.connect(func(_i): _forget_question(); _sync_use())
	add_child(pick)
	use_button = Kit.button("Usar", self, use)
	use_button.tooltip_text = "Traz o modelo escolhido para cá"
	drop_button = Kit.button("Apagar", self, drop)
	name_edit = LineEdit.new()
	name_edit.placeholder_text = "Nome do modelo"
	name_edit.max_length = MAX_NAME
	name_edit.custom_minimum_size.x = 170
	name_edit.text_submitted.connect(func(_t): save())
	add_child(name_edit)
	Kit.button("Guardar modelo", self, save)
	_fill()


func load_list() -> void:
	if api == null:
		return
	var response: Dictionary = await api.creator_templates(kind)
	if not is_inside_tree() and not is_node_ready():
		return
	list = response.body if response.ok and response.body is Array else []
	_fill()


func _fill() -> void:
	pick.clear()
	for item in list:
		pick.add_item(String(item.name) + (" (estragado)" if item.get("error") != null else ""))
	if list.is_empty():
		pick.add_item("Nenhum modelo guardado")
	pick.disabled = list.is_empty()
	_sync_use()
	drop_button.disabled = list.is_empty()
	_forget_question()


## O arquivo que o servidor não aceita fica à vista com o motivo: só dá para apagar.
func _sync_use() -> void:
	var item: Dictionary = list[pick.selected] if pick.selected >= 0 and pick.selected < list.size() else {}
	var why = item.get("error")
	use_button.disabled = item.is_empty() or why != null
	use_button.tooltip_text = "Traz o modelo escolhido para cá" if why == null else "Este modelo não serve: %s" % String(why)
	pick.tooltip_text = "" if why == null else use_button.tooltip_text


func use() -> void:
	if not use_button.disabled:
		used.emit(String(list[pick.selected].block))


func save() -> void:
	var wanted := name_edit.text.strip_edges()
	var block: String = current.call()
	if block == "":
		said.emit("Não há nada para guardar ainda.", false)
		return
	if wanted == "":
		said.emit("Dê um nome ao modelo.", false)
		name_edit.grab_focus()
		return
	var response: Dictionary = await api.save_creator_template(kind, wanted, block)
	if not response.ok:
		said.emit(response.error, false)
		return
	name_edit.text = ""
	await load_list()
	for i in list.size():
		if String(list[i].name) == wanted:
			pick.select(i)
	_sync_use()
	said.emit("Modelo “%s” guardado: dá para usar em qualquer mundo novo." % wanted, true)


## Apagar pede um segundo clique: não tem volta.
func drop() -> void:
	if pick.selected < 0 or pick.selected >= list.size():
		return
	var item: Dictionary = list[pick.selected]
	if _asked_to_drop != String(item.id):
		_asked_to_drop = String(item.id)
		drop_button.text = "Apagar mesmo?"
		return
	var response: Dictionary = await api.delete_creator_template(String(item.id))
	said.emit("Modelo “%s” apagado." % String(item.name) if response.ok else response.error, response.ok)
	await load_list()


func _forget_question() -> void:
	_asked_to_drop = ""
	drop_button.text = "Apagar"
