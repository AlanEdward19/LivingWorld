extends Control
## Criar famílias e pessoas (estilo "criar um sim"): famílias à esquerda, a pessoa escolhida à direita
## (nome, sexo, idade, profissão, personalidade, parentesco). Só monta dados; o cenário final é gerado pelo
## WorldEditor e validado pelo servidor.

signal done(families: Array)
signal cancelled()

const WorldEditor := preload("res://Scenes/world_editor.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const GENE_LABELS := ["Tom da pele", "Tom do cabelo", "Cabelo ondulado", "Porte"]
const TRAIT_LABELS := ["Extroversão", "Amabilidade", "Disciplina", "Estabilidade", "Abertura", "Ambição", "Lealdade", "Altruísmo", "Impulsividade", "Aversão a risco"]

const TEMPLATE_SHELF := "res://Scenes/creator/template_shelf.gd"
const PLAN_EDITOR := "res://Scenes/creator/plan_editor.gd"

var api ## #46: com ele, dá para guardar e usar famílias como modelo
var scenario := "" ## o rascunho do mundo novo: com ele, dá para desenhar a casa (no mundo já rodando, não)
var shelf: Control
var plan_button: Button
var plan_editor: Control
var families: Array = []
var professions: Dictionary = {} ## id (int) -> nome
var settlements: Array[String] = []
var family_index := 0
var member_index := 0

var tree_list: ItemList
var name_edit: LineEdit
var sex_pick: OptionButton
var age_spin: SpinBox
var profession_pick: OptionButton
var settlement_pick: OptionButton
var spouse_pick: OptionButton
var mother_pick: OptionButton
var father_pick: OptionButton
var sliders: Array[HSlider] = []
var custom_personality: CheckBox
var custom_appearance: CheckBox
var gene_sliders: Array[HSlider] = []
var skills: Dictionary = {} ## id (int) -> nome das habilidades que o período declara
var skill_spins: Dictionary = {} ## id -> SpinBox (nível inicial 0–100; 0 = sem habilidade)
var skills_box: VBoxContainer
var preview_actor: Node3D
var message: Label
var _rows: Array = [] ## linhas da lista: [família, membro]
var _loading := false
var _rng := RandomNumberGenerator.new()


func _ready() -> void:
	_rng.randomize()
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var shade := ColorRect.new()
	shade.color = Color("0b1020")
	shade.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(shade)
	var center := CenterContainer.new()
	center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(center)
	var box := VBoxContainer.new()
	box.custom_minimum_size.x = 980
	box.add_theme_constant_override("separation", 10)
	center.add_child(box)
	var title := Label.new()
	title.text = "Criar famílias"
	title.add_theme_font_size_override("font_size", 34)
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(title)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 16)
	box.add_child(row)

	var left := VBoxContainer.new()
	left.custom_minimum_size.x = 300
	row.add_child(left)
	tree_list = ItemList.new()
	tree_list.custom_minimum_size = Vector2(300, 380)
	tree_list.item_selected.connect(_on_row_selected)
	left.add_child(tree_list)
	_button("+ Família", left, add_family)
	_button("+ Pessoa nesta família", left, add_member)
	_button("Remover pessoa", left, remove_member)
	plan_button = _button("Desenhar a casa…", left, draw_home)
	plan_button.visible = scenario != ""

	var right := VBoxContainer.new()
	right.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	right.add_theme_constant_override("separation", 4)
	row.add_child(right)
	name_edit = _line("Nome", right, LineEdit.new())
	name_edit.text_changed.connect(func(_t): _store())
	sex_pick = _line("Sexo", right, OptionButton.new())
	sex_pick.add_item("Mulher")
	sex_pick.add_item("Homem")
	sex_pick.item_selected.connect(func(_i): _store())
	age_spin = _line("Idade", right, SpinBox.new())
	age_spin.min_value = 0
	age_spin.max_value = 120
	age_spin.value_changed.connect(func(_v): _store())
	profession_pick = _line("Profissão", right, OptionButton.new())
	profession_pick.item_selected.connect(func(_i): _store())
	settlement_pick = _line("Mora em", right, OptionButton.new())
	settlement_pick.item_selected.connect(func(_i): _store())
	spouse_pick = _line("Cônjuge", right, OptionButton.new())
	spouse_pick.item_selected.connect(func(_i): _store())
	mother_pick = _line("Mãe", right, OptionButton.new())
	mother_pick.item_selected.connect(func(_i): _store())
	father_pick = _line("Pai", right, OptionButton.new())
	father_pick.item_selected.connect(func(_i): _store())
	custom_personality = CheckBox.new()
	custom_personality.text = "Personalidade própria (desmarcado = sorteada pelo mundo)"
	custom_personality.toggled.connect(func(_on): _store())
	right.add_child(custom_personality)
	for i in 10:
		var line := HBoxContainer.new()
		right.add_child(line)
		var label := Label.new()
		label.text = TRAIT_LABELS[i]
		label.custom_minimum_size.x = 130
		line.add_child(label)
		var slider := HSlider.new()
		slider.min_value = 0
		slider.max_value = 100
		slider.step = 1
		slider.value = 50
		slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		slider.value_changed.connect(func(_v): _store())
		line.add_child(slider)
		sliders.append(slider)
	_button("Sortear personalidade", right, roll_personality)

	custom_appearance = CheckBox.new()
	custom_appearance.text = "Aparência própria (desmarcado = herdada ou sorteada pelo mundo)"
	custom_appearance.toggled.connect(func(_on): _store())
	right.add_child(custom_appearance)
	for i in GENE_LABELS.size():
		var gene_line := HBoxContainer.new()
		right.add_child(gene_line)
		var gene_label := Label.new()
		gene_label.text = GENE_LABELS[i]
		gene_label.custom_minimum_size.x = 130
		gene_line.add_child(gene_label)
		var gene_slider := HSlider.new()
		gene_slider.min_value = 0
		gene_slider.max_value = 100
		gene_slider.step = 1
		gene_slider.value = 50
		gene_slider.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		gene_slider.value_changed.connect(func(_v): _store())
		gene_line.add_child(gene_slider)
		gene_sliders.append(gene_slider)
	_button("Sortear aparência", right, roll_appearance)
	skills_box = VBoxContainer.new()
	right.add_child(skills_box)
	right.add_child(_build_preview())

	message = Label.new()
	message.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	message.modulate = Color("e08a8a")
	box.add_child(message)
	if api != null:
		shelf = load(TEMPLATE_SHELF).new()
		shelf.kind = "family"
		shelf.api = api
		shelf.current = func() -> String: return "" if families.is_empty() else WorldEditor.family_block(families[family_index])
		shelf.used.connect(use_template)
		shelf.said.connect(say)
		box.add_child(shelf)
		shelf.load_list()
	var actions := HBoxContainer.new()
	actions.add_theme_constant_override("separation", 12)
	box.add_child(actions)
	_button("Cancelar", actions, func(): cancelled.emit()).size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_button("Concluir", actions, finish).size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_rebuild_skills()
	_refresh()


func _button(text: String, parent: Control, action: Callable) -> Button:
	var button := Button.new()
	button.text = text
	button.pressed.connect(action)
	parent.add_child(button)
	return button


func _line(label_text: String, parent: Control, control: Control) -> Control:
	var line := HBoxContainer.new()
	parent.add_child(line)
	var label := Label.new()
	label.text = label_text
	label.custom_minimum_size.x = 130
	line.add_child(label)
	control.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	line.add_child(control)
	return control


## Prévia 3D do boneco com a aparência escolhida (o mesmo ator do mundo, num viewport próprio).
func _build_preview() -> Control:
	var container := TextureRect.new()
	container.custom_minimum_size = Vector2(160, 190)
	var viewport := SubViewport.new()
	viewport.size = Vector2i(160, 190)
	viewport.transparent_bg = true
	preload("res://Scenes/menu/menu_kit.gd").sharp_port(container, viewport)
	var camera := Camera3D.new()
	viewport.add_child(camera)
	camera.position = Vector3(0, 0.75, 2.1)
	var light := DirectionalLight3D.new()
	light.rotation_degrees = Vector3(-35, 25, 0)
	viewport.add_child(light)
	preview_actor = NpcActor.new()
	viewport.add_child(preview_actor)
	preview_actor.setup(0, Vector2i.ZERO, -1, null)
	preview_actor.full_rig = true # #230: o mesmo corpo articulado do mundo
	return container


## Habilidades iniciais: um campo de nível por habilidade que o período declara (some se não declara nenhuma).
func _rebuild_skills() -> void:
	for child in skills_box.get_children():
		child.queue_free()
	skill_spins.clear()
	skills_box.visible = not skills.is_empty()
	for skill_id in skills:
		var line := HBoxContainer.new()
		skills_box.add_child(line)
		var label := Label.new()
		label.text = "Habilidade: %s" % skills[skill_id]
		label.custom_minimum_size.x = 200
		line.add_child(label)
		var spin := SpinBox.new()
		spin.min_value = 0
		spin.max_value = 100
		spin.value_changed.connect(func(_v): _store())
		line.add_child(spin)
		skill_spins[skill_id] = spin


## #46: Esc fecha como "Cancelar" (o editor de planta aberto por cima trata o dele antes).
func _unhandled_input(event: InputEvent) -> void:
	if is_visible_in_tree() and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		cancelled.emit()


## Define o catálogo (profissões, assentamentos e habilidades) e as famílias de partida; chamado antes de mostrar.
func setup(p_families: Array, p_professions: Dictionary, p_settlements: Array[String], p_skills: Dictionary = {}) -> void:
	families = p_families.duplicate(true)
	professions = p_professions
	settlements = p_settlements
	skills = p_skills
	if is_node_ready():
		_rebuild_skills()
	family_index = 0
	member_index = 0
	if is_node_ready():
		_refresh()


func new_member(adult: bool = true) -> Dictionary:
	var profession := int(professions.keys()[0]) if not professions.is_empty() else 0
	return {"name": "Pessoa %d" % (_member_total() + 1), "sex": "Female", "age": 28 if adult else 6,
		"profession": profession, "personality": null, "spouse": -1, "mother": -1, "father": -1,
		"appearance": null, "skills": {}}


func _member_total() -> int:
	var total := 0
	for family in families:
		total += family.members.size()
	return total


func add_family() -> void:
	families.append({"settlement": "", "members": [new_member()]})
	family_index = families.size() - 1
	member_index = 0
	_refresh()


## #46: traz a família de um modelo, inteira (pessoas, laços e a casa desenhada).
func use_template(block: String) -> void:
	var family := WorldEditor.family_from_block(block)
	if family.is_empty():
		say("Este modelo não é uma família.", false)
		return
	families.append(family)
	family_index = families.size() - 1
	member_index = 0
	_refresh()
	say("Família do modelo acrescentada.", true)


func say(text: String, good: bool) -> void:
	message.text = text
	message.modulate = Color("9fe0a8") if good else Color("e08a8a")


## A casa da família escolhida, desenhada (ou de volta à que o jogo escolhe).
func draw_home() -> void:
	if families.is_empty():
		return
	var family: Dictionary = families[family_index]
	plan_editor = load(PLAN_EDITOR).new()
	add_child(plan_editor)
	plan_editor.done.connect(func(plan: Dictionary): family["plan"] = plan; _close_plan())
	plan_editor.cleared.connect(func(): family.erase("plan"); _close_plan())
	plan_editor.cancelled.connect(_close_plan)
	plan_editor.setup(api, scenario, family.get("plan", {}), "A casa da família %d" % (family_index + 1))


func _close_plan() -> void:
	plan_editor.queue_free()
	plan_editor = null
	_refresh()


func add_member() -> void:
	if families.is_empty():
		add_family()
		return
	families[family_index].members.append(new_member(false))
	member_index = families[family_index].members.size() - 1
	_refresh()


func remove_member() -> void:
	if families.is_empty():
		return
	var members: Array = families[family_index].members
	members.remove_at(member_index)
	for person in members: # índices de parentesco acima do removido descem; o que apontava para ele zera
		for link in ["spouse", "mother", "father"]:
			if person[link] == member_index:
				person[link] = -1
			elif person[link] > member_index:
				person[link] -= 1
	if members.is_empty():
		families.remove_at(family_index)
	family_index = clampi(family_index, 0, maxi(families.size() - 1, 0))
	member_index = 0
	_refresh()


func roll_personality() -> void:
	if families.is_empty():
		return
	custom_personality.set_pressed_no_signal(true)
	for slider in sliders:
		slider.set_value_no_signal(_rng.randi_range(10, 90))
	_store()


func roll_appearance() -> void:
	if families.is_empty():
		return
	custom_appearance.set_pressed_no_signal(true)
	for slider in gene_sliders:
		slider.set_value_no_signal(_rng.randi_range(0, 100))
	_store()


func _on_row_selected(index: int) -> void:
	family_index = _rows[index][0]
	member_index = _rows[index][1]
	_load_form()


func _current() -> Dictionary:
	return families[family_index].members[member_index] if not families.is_empty() else {}


## Lista à esquerda e formulário à direita a partir do estado.
func _refresh() -> void:
	tree_list.clear()
	_rows.clear()
	for f in families.size():
		tree_list.add_item("Família %d%s" % [f + 1, " · casa desenhada" if families[f].get("plan") is Dictionary else ""])
		tree_list.set_item_disabled(tree_list.item_count - 1, true)
		_rows.append([f, -1])
		for m in families[f].members.size():
			tree_list.add_item("   %s (%d)" % [families[f].members[m].name, int(families[f].members[m].age)])
			_rows.append([f, m])
			if f == family_index and m == member_index:
				tree_list.select(tree_list.item_count - 1)
	_load_form()


func _load_form() -> void:
	_loading = true
	var has_person := not families.is_empty()
	for control in [name_edit, sex_pick, age_spin, profession_pick, settlement_pick, spouse_pick, mother_pick, father_pick, custom_personality, custom_appearance]:
		if control is LineEdit or control is SpinBox:
			control.set("editable", has_person)
		else:
			control.set("disabled", not has_person)
	if has_person:
		var person := _current()
		name_edit.text = person.name
		sex_pick.select(0 if person.sex == "Female" else 1)
		age_spin.set_value_no_signal(person.age)
		profession_pick.clear()
		for id in professions:
			profession_pick.add_item(String(professions[id]), int(id))
		profession_pick.select(maxi(profession_pick.get_item_index(int(person.profession)), 0))
		settlement_pick.clear()
		settlement_pick.add_item("Vila inicial")
		for settlement_name in settlements:
			settlement_pick.add_item(settlement_name)
		var current_settlement := String(families[family_index].settlement)
		settlement_pick.select(maxi(settlements.find(current_settlement) + 1, 0))
		_fill_relation(spouse_pick, person.spouse)
		_fill_relation(mother_pick, person.mother)
		_fill_relation(father_pick, person.father)
		custom_personality.set_pressed_no_signal(person.personality is Dictionary)
		for i in 10:
			sliders[i].set_value_no_signal(float(person.personality.get(WorldEditor.TRAITS[i], 50)) if person.personality is Dictionary else 50.0)
		custom_appearance.set_pressed_no_signal(person.get("appearance") is Dictionary)
		for i in gene_sliders.size():
			gene_sliders[i].set_value_no_signal(float(person.appearance.get(WorldEditor.GENES[i], 50)) if person.get("appearance") is Dictionary else 50.0)
		for skill_id in skill_spins:
			skill_spins[skill_id].set_value_no_signal(float(person.get("skills", {}).get(skill_id, 0)))
	_loading = false
	_update_preview()


## "Ninguém" + os outros membros da mesma família (o item guarda o índice do membro).
func _fill_relation(pick: OptionButton, current: int) -> void:
	pick.clear()
	pick.add_item("Ninguém", 0)
	var members: Array = families[family_index].members
	for m in members.size():
		if m != member_index:
			pick.add_item(String(members[m].name), m + 1)
	pick.select(maxi(pick.get_item_index(current + 1), 0))


## Formulário -> estado (a cada edição).
func _store() -> void:
	if _loading or families.is_empty():
		return
	var person := _current()
	person.name = name_edit.text
	person.sex = "Female" if sex_pick.selected == 0 else "Male"
	person.age = int(age_spin.value)
	if profession_pick.selected >= 0:
		person.profession = profession_pick.get_item_id(profession_pick.selected)
	families[family_index].settlement = "" if settlement_pick.selected <= 0 else settlements[settlement_pick.selected - 1]
	_apply_relation(person, "spouse", spouse_pick)
	_apply_relation(person, "mother", mother_pick)
	_apply_relation(person, "father", father_pick)
	if custom_personality.button_pressed:
		var traits := {}
		for i in 10:
			traits[WorldEditor.TRAITS[i]] = int(sliders[i].value)
		person.personality = traits
	else:
		person.personality = null
	if custom_appearance.button_pressed:
		var genes := {}
		for i in gene_sliders.size():
			genes[WorldEditor.GENES[i]] = int(gene_sliders[i].value)
		person.appearance = genes
	else:
		person.appearance = null
	var levels := {}
	for skill_id in skill_spins:
		if int(skill_spins[skill_id].value) > 0:
			levels[skill_id] = int(skill_spins[skill_id].value)
	person.skills = levels
	_update_preview()


## Genes do formulário no formato do ator; sem aparência própria, o boneco volta ao sorteio local.
func preview_look() -> Dictionary:
	if not custom_appearance.button_pressed:
		return {}
	return {"skin_tone": int(gene_sliders[0].value), "hair_tone": int(gene_sliders[1].value),
		"hair_curl": int(gene_sliders[2].value), "build": int(gene_sliders[3].value)}


func _update_preview() -> void:
	if preview_actor != null:
		preview_actor.apply_look(preview_look())


## Cônjuge é recíproco: marcar um lado marca o outro (e desfaz o par anterior).
func _apply_relation(person: Dictionary, key: String, pick: OptionButton) -> void:
	var members: Array = families[family_index].members
	var chosen: int = pick.get_item_id(pick.selected) - 1
	if key == "spouse":
		for other in members:
			if other.spouse == member_index:
				other.spouse = -1
		if person.spouse >= 0 and person.spouse < members.size():
			members[person.spouse].spouse = -1
		person.spouse = chosen
		if chosen >= 0:
			members[chosen].spouse = member_index
	else:
		person[key] = chosen


## Mesmas regras que o servidor aplica ao carregar o cenário, para avisar antes; "" se tudo certo.
func validation_error() -> String:
	for f in families.size():
		var members: Array = families[f].members
		if not members.any(func(p: Dictionary) -> bool: return int(p.age) >= 18):
			return "Família %d precisa de ao menos um adulto." % (f + 1)
		for i in members.size():
			var person: Dictionary = members[i]
			if String(person.name).strip_edges() == "":
				return "Família %d: toda pessoa precisa de nome." % (f + 1)
			for link in [["mother", "Female", "Mãe"], ["father", "Male", "Pai"]]:
				var parent_index: int = person[link[0]]
				if parent_index >= 0 and (members[parent_index].sex != link[1] or members[parent_index].age <= person.age):
					return "%s: %s precisa ser mais %s e do sexo certo." % [person.name, link[2], "velha" if link[1] == "Female" else "velho"]
	return ""


func finish() -> void:
	say(validation_error(), false)
	if message.text == "":
		done.emit(families)
