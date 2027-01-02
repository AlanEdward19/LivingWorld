extends VBoxContainer
## #1371: o mundo mágico no "Personalizar" do Novo mundo: o nome de cada lugar, as lojas da rua, as casas de cada escola, o dinheiro, as palavras da
## família e o trem. Só aparece com um pacote que liga a magia; o que vem com o jogo não está na fileira de pacotes (#1435), e é aqui que se liga. O que fica vazio o mundo sorteia. O que dá para mudar, os exemplos e os limites vêm do
## servidor (`GET /creator/magic`); aqui só se escreve o bloco `Arcana` do rascunho, e quem confere é o servidor.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const WorldEditor := preload("res://Scenes/world_editor.gd")
const JsonRaw := preload("res://Contract/json_raw.gd")
const TemplateShelf := preload("res://Scenes/creator/template_shelf.gd")

const BLOCK := "Arcana"
const OWN_KEYS := ["Enabled", "Names"] ## do pacote e do período: a tela não mexe e o modelo não leva
const KIN := {"Old": "Família toda de magia", "Mixed": "Família dos dois lados", "First": "A primeira pessoa da família", "Outside": "Quem não tem magia"}
const ASK_AFTER := 0.4 ## segundos sem mexer antes de perguntar ao servidor se serve

var wizard ## NewWorldWizard: dono do rascunho
var options: Dictionary = {} ## o que o servidor diz que dá para mudar
var join: CheckBox ## liga o pacote de magia que vem com o jogo; some se a fileira de pacotes já o mostra
var toggle: Button
var body: VBoxContainer
var verdict: Label
var shelf: TemplateShelf
var _sections: Dictionary = {} ## nome -> VBoxContainer
var _asked := 0
var _loading := false


func _ready() -> void:
	visible = false
	join = CheckBox.new()
	join.text = "Magia escondida neste mundo"
	join.add_theme_font_size_override("font_size", 17)
	join.toggled.connect(_join)
	add_child(join)
	toggle = Kit.button("", self, func(): _open(not body.visible))
	body = VBoxContainer.new()
	body.visible = false
	add_child(body)
	Kit.text("O que você deixar vazio, o mundo escolhe sozinho.", body, 14)
	verdict = Kit.text("", body, 14)
	for title in ["Nomes", "Lojas da rua", "Casas das escolas", "Dinheiro", "Família", "Trem"]:
		Kit.text(title, body, 16, Color.WHITE)
		var box := VBoxContainer.new()
		body.add_child(box)
		_sections[title] = box
	shelf = TemplateShelf.new()
	shelf.kind = "magic"
	shelf.current = func() -> String:
		var mine := _edits()
		return "" if mine.is_empty() else WorldEditor.emit(mine)
	shelf.used.connect(use_template)
	shelf.said.connect(func(text: String, good: bool): wizard.say(text, good))
	body.add_child(shelf)
	_open(false)


func _open(on: bool) -> void:
	body.visible = on
	toggle.text = "Mundo mágico ▲" if on else "Mudar o mundo mágico…"
	if on:
		await sync()


## Refaz os campos a partir do rascunho, sem disparar a edição.
func sync() -> void:
	if body == null or wizard.draft == "":
		return
	var on: bool = wizard.pack_picker.names_with(BLOCK) != ""
	var ours := _ours()
	join.visible = not ours.is_empty()
	join.tooltip_text = String(ours.get("description", ""))
	join.set_pressed_no_signal(on)
	toggle.visible = on
	visible = on or join.visible
	if not on:
		body.visible = false
		toggle.text = "Mudar o mundo mágico…"
	if not on or not body.visible:
		return
	if options.is_empty():
		if _loading or wizard.api == null:
			return
		_loading = true
		verdict.text = "Carregando…"
		var response: Dictionary = await wizard.api.creator_magic()
		_loading = false
		if not is_instance_valid(wizard) or is_queued_for_deletion():
			return
		if not response.ok or not response.body is Dictionary:
			verdict.text = "Não deu para ler o que se pode mudar. Feche e abra de novo para tentar outra vez."
			return
		options = response.body
		verdict.text = ""
	if shelf.api == null:
		shelf.api = wizard.api
		shelf.load_list()
	_rebuild()
	_check()


## O pacote do jogo que traz a magia, quando a fileira de pacotes não o mostra.
func _ours() -> Dictionary:
	var picker = wizard.pack_picker
	for pack in picker.available:
		var id := String(pack.id)
		if pack.get("error") == null and BLOCK in pack.get("blocks", []) and picker.boxes.has(id) and not picker.boxes[id].visible:
			return pack
	return {}


func _join(on: bool) -> void:
	var ours := _ours()
	if not ours.is_empty():
		wizard.pack_picker.toggle(String(ours.id), on)
	sync()


func block() -> Dictionary:
	var read = WorldEditor._parse(wizard.draft, BLOCK)
	return read if read is Dictionary else {}


## Só o que a pessoa mudou.
func _edits() -> Dictionary:
	var mine := block()
	for key in OWN_KEYS:
		mine.erase(key)
	return mine


func use_template(text: String) -> void:
	var saved = JSON.parse_string(text)
	if not saved is Dictionary:
		return
	var now := block()
	for key in OWN_KEYS:
		saved.erase(key)
		if now.has(key):
			saved[key] = now[key]
	_write(saved)
	_rebuild()


## Grava um campo do bloco; vazio tira o campo, e o mundo volta a sortear.
func put(key: String, value: Variant) -> void:
	var now := block()
	if (value is Dictionary or value is Array) and value.is_empty():
		now.erase(key)
	else:
		now[key] = value
	_write(now)


func _write(now: Dictionary) -> void:
	wizard.edit(JsonRaw.remove_member(wizard.draft, BLOCK) if now.is_empty() else JsonRaw.set_member(wizard.draft, BLOCK, WorldEditor.emit(now)))
	_check()


func say_name(key: String, text: String) -> void:
	var said: Dictionary = block().get("Say", {})
	if text == "":
		said.erase(key)
	else:
		said[key] = text
	put("Say", said)


## Pergunta ao servidor quando a mão para; a resposta atrasada de uma pergunta velha não vale.
func _check() -> void:
	_asked += 1
	var mine := _asked
	if wizard.api == null or not is_inside_tree():
		return
	await get_tree().create_timer(ASK_AFTER).timeout
	if mine != _asked or not is_inside_tree():
		return
	var edits := _edits()
	var response: Dictionary = await wizard.api.check_creator_block("magic", WorldEditor.emit(edits))
	if mine != _asked or not is_inside_tree():
		return
	var why = response.body.get("error") if response.ok and response.body is Dictionary else response.error
	verdict.text = "" if why == null or String(why) == "" else "Falta acertar: %s" % String(why)
	verdict.modulate = Color(1.0, 0.72, 0.6)


# --- os campos ---------------------------------------------------------------------

func _rebuild() -> void:
	for box in _sections.values():
		for child in box.get_children():
			box.remove_child(child)
			child.queue_free()
	_names(_sections["Nomes"])
	_shops(_sections["Lojas da rua"])
	for i in options.schools.size():
		_houses(_sections["Casas das escolas"], String(options.schools[i]))
	_money(_sections["Dinheiro"])
	_kin(_sections["Família"])
	_train(_sections["Trem"])


func _names(box: Control) -> void:
	var said: Dictionary = block().get("Say", {})
	for entry in options.names:
		var key := String(entry.key)
		var row := _labeled(box, String(entry.title))
		var examples: Array = entry.examples
		var edit := _field(row, key, String(said.get(key, "")), "ex.: %s" % String(examples[0]), func(text: String): say_name(key, text))
		var draw := Button.new()
		draw.text = "Sugerir"
		draw.tooltip_text = "Põe o próximo nome de exemplo"
		draw.pressed.connect(func():
			edit.text = String(examples[(examples.find(edit.text) + 1) % examples.size()])
			edit.set_meta("was", edit.text)
			say_name(key, edit.text))
		row.add_child(draw)


## Duas lojas que disputam o mesmo lugar da rua são as escolhas de um seletor.
func _shops(box: Control) -> void:
	var spots: Dictionary = {}
	for entry in options.names:
		if entry.get("spot") != null:
			spots.get_or_add(String(entry.spot), []).append(entry)
	var wanted: Array = block().get("Shops", [])
	for spot in spots:
		var pick := OptionButton.new()
		pick.name = "shop_" + String(spots[spot][0].key)
		pick.add_item("O mundo escolhe: %s" % " ou ".join(PackedStringArray(spots[spot].map(func(e): return String(e.title).to_lower()))))
		for i in spots[spot].size():
			pick.add_item(String(spots[spot][i].title))
			if String(spots[spot][i].key) in wanted:
				pick.select(i + 1)
		pick.item_selected.connect(func(at: int):
			var mine: Array = spots[spot].map(func(e): return String(e.key))
			var left: Array = block().get("Shops", []).filter(func(k): return not String(k) in mine)
			if at > 0:
				left.append(mine[at - 1])
			put("Shops", left))
		box.add_child(pick)


func _houses(box: Control, school: String) -> void:
	var title := ""
	for entry in options.names:
		if String(entry.key) == school:
			title = String(entry.title)
	var halls := houses_of(school)
	var head := _labeled(box, title)
	if halls.is_empty():
		var start := Kit.button("Escolher as casas", head, func(): set_houses(school, _first_houses(school)))
		start.name = "houses_" + school
		start.tooltip_text = "Sem isto, o mundo sorteia de 3 a 5 casas"
		return
	if halls.size() < int(options.limits.maxHouses):
		Kit.button("+ Casa", head, func(): set_houses(school, houses_of(school) + [_new_house(school, houses_of(school))]))
	Kit.button("Deixar o mundo escolher", head, func(): set_houses(school, []))
	for i in halls.size():
		var hall: Dictionary = halls[i]
		var row := Kit.row(box, 6)
		_field(row, "%s_house_%d" % [school, i], String(hall.Name), "Nome da casa", func(text: String): _change_house(school, i, "Name", text))
		var kind := OptionButton.new()
		kind.tooltip_text = "Quem esta casa chama"
		for entry in options.traits:
			kind.add_item(String(entry.title))
			if String(entry.id) == String(hall.Trait):
				kind.select(kind.item_count - 1)
		kind.item_selected.connect(func(at: int): _change_house(school, i, "Trait", String(options.traits[at].id)))
		row.add_child(kind)
		_field(row, "%s_motto_%d" % [school, i], String(hall.get("Motto", "")), "Lema", func(text: String): _change_house(school, i, "Motto", text), int(options.limits.motto))
		var out := Button.new()
		out.text = "✕"
		out.tooltip_text = "Tirar esta casa"
		out.disabled = halls.size() <= int(options.limits.minHouses)
		out.pressed.connect(func(): set_houses(school, _without(houses_of(school), i)))
		row.add_child(out)


## Do rascunho, na hora: a lista da última montagem da tela não sabe do que foi digitado depois.
func houses_of(school: String) -> Array:
	return block().get("Houses", {}).get(school, [])


static func _without(list: Array, index: int) -> Array:
	return list.slice(0, index) + list.slice(index + 1)


func set_houses(school: String, halls: Array) -> void:
	var all: Dictionary = block().get("Houses", {})
	if halls.is_empty():
		all.erase(school)
	else:
		all[school] = halls
	put("Houses", all)
	_rebuild()


func _change_house(school: String, index: int, field: String, value: String) -> void:
	var all: Dictionary = block().get("Houses", {})
	if all.get(school, []).size() <= index:
		return
	all[school][index][field] = value
	put("Houses", all)


func _first_houses(school: String) -> Array:
	var out: Array = []
	while out.size() < 4:
		out.append(_new_house(school, out))
	return out


## O primeiro exemplo com nome que nenhuma escola usa e traço que nenhuma casa da lista tem.
func _new_house(school: String, halls: Array) -> Dictionary:
	var names: Array = halls.map(func(h): return String(h.Name))
	for other in options.schools:
		if String(other) != school:
			names.append_array(houses_of(String(other)).map(func(h): return String(h.Name)))
	var traits: Array = halls.map(func(h): return String(h.Trait))
	for entry in options.houses:
		if not String(entry.trait) in traits and not String(entry.name) in names:
			return {"Name": String(entry.name), "Trait": String(entry.trait), "Motto": String(entry.motto)}
	var number := halls.size() + 1
	while "Casa %d" % number in names:
		number += 1
	var free: Array = options.traits.filter(func(t): return not String(t.id) in traits)
	return {"Name": "Casa %d" % number, "Trait": String(free[0].id if not free.is_empty() else options.traits[0].id), "Motto": ""}


func _money(box: Control) -> void:
	var pieces: Array = block().get("Coin", [])
	var pick := OptionButton.new()
	pick.name = "coin"
	pick.add_item("O mundo escolhe" if pieces.is_empty() else "Deixar o mundo escolher")
	for set_of in options.coins:
		pick.add_item(", ".join(PackedStringArray(set_of.map(func(p): return String(p.name)))))
	pick.item_selected.connect(func(at: int): set_money([] if at == 0 else options.coins[at - 1].map(func(p): return {"Name": p.name, "Plural": p.plural, "Worth": p.worth})))
	box.add_child(pick)
	if pieces.is_empty():
		return
	Kit.text("Uma, muitas e quanto vale na peça menor (a menor vale 1)", box, 13)
	for i in pieces.size():
		var row := Kit.row(box, 6)
		_field(row, "coin_%d" % i, String(pieces[i].Name), "sol", func(text: String): _change_piece(i, "Name", text))
		_field(row, "coins_%d" % i, String(pieces[i].get("Plural", "")), "sóis", func(text: String): _change_piece(i, "Plural", text))
		row.add_child(_spin(1, int(options.limits.maxWorth), int(pieces[i].Worth), func(v: int): _change_piece(i, "Worth", v)))
		var out := Button.new()
		out.text = "✕"
		out.disabled = pieces.size() <= 1
		out.pressed.connect(func(): set_money(_without(block().get("Coin", []), i)))
		row.add_child(out)
	if pieces.size() < int(options.limits.maxPieces):
		Kit.button("+ Peça", box, func():
			var now: Array = block().get("Coin", [])
			var top: int = now.map(func(p): return int(p.Worth)).max()
			set_money([{"Name": "peça grande", "Plural": "peças grandes", "Worth": mini(top * 10, int(options.limits.maxWorth))}] + now))


func set_money(pieces: Array) -> void:
	put("Coin", pieces)
	_rebuild()


func _change_piece(index: int, field: String, value: Variant) -> void:
	var pieces: Array = block().get("Coin", [])
	if index < pieces.size():
		pieces[index][field] = value
		put("Coin", pieces)


func _kin(box: Control) -> void:
	var words: Dictionary = block().get("Kin", {})
	for field in KIN:
		var example := String(options.kin[0][String(field).to_lower()])
		_field(_labeled(box, KIN[field]), "kin_" + String(field), String(words.get(field, "")), "ex.: %s" % example, func(text: String):
			var now: Dictionary = block().get("Kin", {})
			if text == "":
				now.erase(field)
			else:
				now[field] = text
			put("Kin", now))
	var count := _spin(0, int(options.limits.maxFamilies), int(block().get("Families", options.limits.families)), func(v: int): put("Families", v))
	count.name = "families"
	_labeled(box, "Famílias da vila escondida").add_child(count)


func _train(box: Control) -> void:
	var limits: Dictionary = options.limits
	for entry in [["Price", "Passagem, na peça menor", 0, int(limits.maxFare), int(limits.fare)], ["EveryMinutes", "Minutos entre dois trens", int(limits.minEvery), int(limits.maxEvery), int(limits.every)]]:
		var now: Dictionary = block().get("Train", {})
		var spin := _spin(entry[2], entry[3], int(now.get(entry[0], entry[4])), func(v: int):
			var train: Dictionary = block().get("Train", {})
			train[entry[0]] = v
			put("Train", train))
		spin.name = "train_" + String(entry[0])
		_labeled(box, entry[1]).add_child(spin)


func _labeled(parent: Control, text: String) -> HBoxContainer:
	var row := Kit.row(parent, 6)
	var label := Label.new()
	label.text = text
	label.custom_minimum_size.x = 190
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	row.add_child(label)
	return row


func _spin(low: int, high: int, value: int, on_change: Callable) -> SpinBox:
	var spin := SpinBox.new()
	spin.min_value = low
	spin.max_value = high
	spin.set_value_no_signal(value)
	spin.value_changed.connect(func(v: float): on_change.call(int(v)))
	return spin


func _field(parent: Control, id: String, text: String, example: String, on_text: Callable, longest := 0) -> LineEdit:
	var edit := LineEdit.new()
	edit.name = id
	edit.text = text
	edit.placeholder_text = example
	edit.max_length = longest if longest > 0 else int(options.limits.name)
	edit.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	edit.custom_minimum_size.x = 110
	edit.set_meta("was", text)
	edit.text_submitted.connect(func(_t): _commit(edit, on_text))
	edit.focus_exited.connect(_commit.bind(edit, on_text)) # método, não lambda: fechar a tela tira o foco do campo já indo embora
	parent.add_child(edit)
	return edit


func _commit(edit, on_text: Callable) -> void:
	if not is_instance_valid(edit) or edit.is_queued_for_deletion() or not is_inside_tree():
		return
	var text: String = edit.text.strip_edges()
	if text == String(edit.get_meta("was")):
		return
	edit.set_meta("was", text)
	on_text.call(text)
