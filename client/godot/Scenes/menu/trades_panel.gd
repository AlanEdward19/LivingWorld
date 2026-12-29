extends VBoxContainer
## #96: ofícios e habilidades próprios no "Personalizar" do Novo mundo. Cada linha é um ofício do rascunho (`wizard.draft`): nome nas duas
## formas, onde se trabalha, salário, a habilidade que ele pratica (nova ou uma que o lugar já tem) e como ela é. Uma chave deixa ofícios novos
## nascerem da prática com o tempo. Só escreve o cenário: quem aceita ou recusa é o servidor, dizendo o campo.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const NumText := preload("res://Scenes/num_text.gd")

const MAX_WAGE := 10000

var wizard ## NewWorldWizard: dono do rascunho e dos nomes de ofício, habilidade e local
var emerge_check: CheckButton
var rows: VBoxContainer
var _places: Array = [] ## [ofício da linha, seletor de lugar dela]


func _ready() -> void:
	emerge_check = CheckButton.new()
	emerge_check.text = "Ofícios novos podem nascer do trabalho das pessoas"
	emerge_check.tooltip_text = "Quem passa anos juntando dois saberes, ou vivendo da obra ou da pesca, pode criar um ofício que ninguém escreveu"
	emerge_check.focus_mode = Control.FOCUS_ALL
	emerge_check.toggled.connect(func(on: bool): wizard.edit(WorldEditor.with_emergent_trades(wizard.draft, on)))
	add_child(emerge_check)
	Kit.text("Seus ofícios: nome (dele e dela), onde trabalha, salário por mês e o que se aprende nele", self, 14)
	rows = VBoxContainer.new()
	add_child(rows)
	Kit.button("+ Ofício", self, add_trade)


## Refaz as linhas a partir do rascunho, sem disparar a edição.
func sync() -> void:
	if rows == null or wizard.draft == "":
		return
	emerge_check.set_pressed_no_signal(WorldEditor.trades_emerge(wizard.draft))
	for child in rows.get_children():
		child.queue_free()
	_places.clear()
	for trade in WorldEditor.read_trades(wizard.draft):
		wizard.professions[trade.id] = trade.name # a família criada à mão já pode ter este ofício
		wizard.skills[trade.skill] = trade.skill_name if trade.skill_name != "" else wizard.skills.get(trade.skill, "")
		_row(trade)


## Os tipos de prédio mudaram (#46: nasceu, saiu, trocou de nome ou recebeu um ofício): relê onde cada um trabalha, sem refazer as linhas.
## Sem isto a próxima edição da linha gravaria o lugar de antes.
func sync_places() -> void:
	for entry in _places:
		entry[0].location = maxi(WorldEditor.trade_place(wizard.draft, int(entry[0].id)), 0)
		_fill_place(entry[1], int(entry[0].location))


func _fill_place(place: OptionButton, location: int) -> void:
	place.clear()
	for type_id in WorldEditor.building_types(wizard.draft):
		place.add_item(wizard.workplace_name(type_id), type_id)
	if place.item_count > 0:
		place.select(maxi(place.get_item_index(location), 0))


func add_trade() -> void:
	var places: Array[int] = WorldEditor.building_types(wizard.draft)
	var wages := WorldEditor.read_trades(wizard.draft).size()
	apply({"id": -1, "name": "Ofício novo %d" % (wages + 1), "location": places[0] if not places.is_empty() else 0, "wage": _usual_wage(),
		"skill": WorldEditor.NEW_SKILL, "skill_name": "Habilidade nova %d" % (wages + 1), "physical": true, "learn_rate": 1.0})


## Grava a linha no rascunho e refaz a lista.
func apply(trade: Dictionary) -> void:
	wizard.edit(WorldEditor.with_trade(wizard.draft, trade, wizard.skills.keys()))
	sync()
	wizard.custom.building_types.sync()


func remove_trade(id: int) -> void:
	for family in WorldEditor.read_households(wizard.draft):
		for member in family.members:
			if int(member.profession) == id:
				wizard.show_error("%s tem este ofício na família que você criou. Troque o ofício dela antes de tirar." % String(member.name))
				return
	var skill := -1
	for trade in WorldEditor.read_trades(wizard.draft):
		if trade.id == id:
			skill = trade.skill
	wizard.edit(WorldEditor.without_trade(wizard.draft, id))
	wizard.professions.erase(id)
	if skill >= WorldEditor.FIRST_OWN_SKILL and not WorldEditor.read_trades(wizard.draft).any(func(t): return t.skill == skill):
		wizard.skills.erase(skill)
	sync()
	wizard.custom.building_types.sync()


## O salário do meio dos ofícios do lugar, para o novo não nascer nem rico nem pobre.
func _usual_wage() -> int:
	var wages = WorldEditor._parse(wizard.draft, "WageByProfession")
	var values: Array = wages.values() if wages is Dictionary else []
	values.sort()
	return int(values[values.size() / 2]) if not values.is_empty() else 100


func _row(trade: Dictionary) -> void:
	var box := VBoxContainer.new()
	box.name = "Trade%d" % trade.id
	rows.add_child(box)
	var first := Kit.row(box, 6)
	_text_field(first, trade, "name", "Ferreiro", "Nome do ofício")
	_text_field(first, trade, "name_female", "Ferreira", "O nome quando é uma mulher (vazio: o jogo escreve)")
	var place := OptionButton.new()
	_fill_place(place, int(trade.location))
	_places.append([trade, place])
	place.tooltip_text = "Onde este ofício trabalha"
	place.item_selected.connect(func(index: int): _change(trade, {"location": place.get_item_id(index)}))
	first.add_child(place)
	var wage := SpinBox.new()
	wage.max_value = MAX_WAGE
	wage.tooltip_text = "Salário por mês"
	wage.set_value_no_signal(trade.wage)
	wage.value_changed.connect(func(v: float): _change(trade, {"wage": int(v)}))
	first.add_child(wage)
	var remove := Button.new()
	remove.text = "✕"
	remove.tooltip_text = "Tirar este ofício"
	remove.pressed.connect(remove_trade.bind(int(trade.id)))
	first.add_child(remove)

	var second := Kit.row(box, 6)
	var skill := OptionButton.new()
	skill.tooltip_text = "O que se aprende praticando este ofício"
	skill.add_item("Habilidade própria", 0)
	for id in wizard.skills:
		if int(id) < WorldEditor.FIRST_OWN_SKILL:
			skill.add_item(String(wizard.skills[id]), int(id) + 1) # +1: o id 0 é uma habilidade de verdade
	var own: bool = trade.skill >= WorldEditor.FIRST_OWN_SKILL
	skill.select(0 if own else maxi(skill.get_item_index(trade.skill + 1), 0))
	skill.item_selected.connect(func(index: int):
		var id := skill.get_item_id(index) - 1
		_change(trade, {"skill": id if id >= 0 else WorldEditor.NEW_SKILL, "skill_name": "" if id >= 0 else "Saber de %s" % String(trade.name).to_lower()}))
	second.add_child(skill)
	if not own:
		return # a habilidade do lugar já tem as suas regras
	_text_field(second, trade, "skill_name", "Forja", "Nome da habilidade")
	var third := Kit.row(box, 6)
	Kit.text("Aprende-se em ritmo", third, 14).autowrap_mode = TextServer.AUTOWRAP_OFF
	third.add_child(NumText.localize_spin(_pace_spin(trade)))
	var physical := CheckBox.new()
	physical.text = "Pede força do corpo"
	physical.tooltip_text = "Cai com a velhice, como a força; desmarcado, é saber da cabeça e fica"
	physical.set_pressed_no_signal(trade.physical)
	physical.toggled.connect(func(on: bool): _change(trade, {"physical": on}))
	third.add_child(physical)


func _pace_spin(trade: Dictionary) -> SpinBox:
	var spin := SpinBox.new()
	spin.min_value = 0.1
	spin.max_value = 3.0
	spin.step = 0.1
	spin.prefix = "×"
	spin.tooltip_text = "Quão depressa se aprende: 1 = como as outras"
	spin.set_value_no_signal(trade.learn_rate)
	spin.value_changed.connect(func(v: float): _change(trade, {"learn_rate": snappedf(v, 0.1)}))
	return spin


func _text_field(parent: Control, trade: Dictionary, key: String, example: String, hint: String) -> void:
	var edit := LineEdit.new()
	edit.name = key
	edit.text = String(trade[key])
	edit.placeholder_text = example
	edit.tooltip_text = hint
	edit.max_length = 32
	edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	edit.custom_minimum_size.x = 110
	edit.text_submitted.connect(func(_text: String): _commit(edit, trade, key, hint))
	edit.focus_exited.connect(_commit.bind(edit, trade, key, hint)) # método, não lambda: fechar a tela tira o foco do campo já indo embora
	parent.add_child(edit)


func _commit(edit, trade: Dictionary, key: String, hint: String) -> void:
	if not is_instance_valid(edit) or edit.is_queued_for_deletion() or not is_inside_tree():
		return
	var text: String = edit.text.strip_edges()
	if text == String(trade[key]):
		return
	if text == "" and key != "name_female":
		edit.text = String(trade[key])
		wizard.show_error("%s não pode ficar vazio." % hint)
		return
	_change(trade, {key: text})


## Uma mudança na linha: grava sem refazer a lista (o foco e o cursor ficam), menos quando a habilidade muda de tipo.
func _change(trade: Dictionary, changes: Dictionary) -> void:
	trade.merge(changes, true)
	if changes.has("skill"):
		apply(trade)
		return
	wizard.edit(WorldEditor.with_trade(wizard.draft, trade, wizard.skills.keys()))
	wizard.professions[trade.id] = trade.name
	if changes.has("location"):
		wizard.custom.building_types.sync()
	elif changes.has("name"):
		wizard.custom.building_types.rename_trade(int(trade.id))
	if trade.skill_name != "":
		wizard.skills[trade.skill] = trade.skill_name
