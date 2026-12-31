extends RefCounted
## #1365: a parte grande do modo construção, dentro do modo comprar (`buy_mode.gd`): busca no catálogo, prévia maior, parede em linha, janela, cômodo
## pronto, tipo do cômodo, telhado, andares, desfazer e refazer, a conta do dinheiro e o que falta para morar. Tudo vem de `home.studio` (o motor) e volta
## como verbo de `interact {kind:"home"}`: aqui não se calcula preço nem se decide o que pode.

const NumText := preload("res://Scenes/num_text.gd")
const FurnitureThumb := preload("res://Scenes/furniture_thumb.gd")

const TOOLS := [["line", "Parede em linha"], ["window", "Abrir janela"], ["unwindow", "Fechar janela"], ["room", "Cômodo pronto"], ["kind", "Mudar o tipo do cômodo"]]
const HINTS := {"line": "Escolha quantos trechos e clique onde a parede começa: ela segue para a direita ou para baixo. Se fechar um cômodo, já vem com porta.",
	"window": "Clique numa parede de fora para abrir uma janela.", "unwindow": "Clique numa janela para fechá-la.",
	"room": "Escolha o cômodo e o tamanho e clique no canto de cima, à esquerda. Fora da casa, ele amplia a planta.",
	"kind": "Escolha para que serve e clique no cômodo."}
const EDGE_TOOLS := ["line", "window", "unwindow"]
const REDOES := ["buy", "move", "place", "autoplace", "stash", "sell", "discard", "wall", "open", "door", "shut", "line", "window", "unwindow", "extend", "paint", "room", "kind", "roof", "storey"]
const PREVIEW_PX := 176
const MAX_LINE := 16
const MAX_SIDE := 8
const OK := Color("9fe0b0")
const LACK := Color("f0b48a")
const SOFT := Color(0.78, 0.84, 0.95)

var mode ## o buy_mode.gd dono disto
var query := ""
var affordable := false
var length := 3
var plan_id := ""
var wide := 3
var deep := 3
var kind := ""
var undone: Array[String] = [] ## o que foi desfeito e ainda dá para refazer
var undoing := "" ## o verbo da mudança que o motor vai desfazer agora
var search: LineEdit
var undo_button: Button
var redo_button: Button
var floor_row: HBoxContainer


func _init(p_mode) -> void:
	mode = p_mode


## `home.studio`; {} no mundo sem o modo construção completo.
func data() -> Dictionary:
	var raw: Variant = mode.home.get("studio")
	return raw if raw is Dictionary else {}


# --- barra de cima e busca ------------------------------------------------------------------------------------------------------------------------

func add_top(row: HBoxContainer) -> void:
	floor_row = HBoxContainer.new()
	floor_row.name = "floors"
	row.add_child(floor_row)
	undo_button = _button("Desfazer", func(): undo())
	undo_button.name = "undo"
	row.add_child(undo_button)
	redo_button = _button("Refazer", func(): redo())
	redo_button.name = "redo"
	row.add_child(redo_button)


func add_search(box: VBoxContainer) -> void:
	search = LineEdit.new()
	search.name = "search"
	search.placeholder_text = "Buscar móvel, cômodo ou efeito…"
	search.clear_button_enabled = true
	search.text_changed.connect(func(text: String):
		query = text
		mode._rebuild())
	search.text_submitted.connect(func(_text: String): search.release_focus())
	box.add_child(search)


## Enquanto se escreve na busca, nenhuma tecla é do modo comprar.
func typing() -> bool:
	return search != null and search.is_inside_tree() and search.has_focus()


func refresh() -> void:
	search.visible = mode.tab == "buy"
	var studio := data()
	var last := _text(studio.get("undo"))
	undo_button.visible = not studio.is_empty()
	redo_button.visible = undo_button.visible
	undo_button.disabled = last == ""
	undo_button.tooltip_text = "Desfazer: %s%s (Ctrl+Z)" % [last, " · devolve %d" % int(studio.get("undoBack", 0)) if int(studio.get("undoBack", 0)) > 0 else ""] if last != "" else "Nada para desfazer"
	redo_button.disabled = undone.is_empty()
	redo_button.tooltip_text = "Fazer de novo o que foi desfeito, pelo preço de agora (Ctrl+Y)"
	for child in floor_row.get_children():
		child.free()
	var floors := int(mode.home.get("floors", 1))
	floor_row.visible = floors > 1
	for level in floors if floors > 1 else 0:
		var button := _button("Térreo" if level == 0 else "%dº andar" % level, func(): mode.go_to_floor(level))
		button.name = "floor_%d" % level
		button.toggle_mode = true
		button.button_pressed = level == mode.floor_level
		floor_row.add_child(button)


## O cartão entra na lista? Pela categoria escolhida, pela busca (sem ligar para acento nem maiúscula) e pelo bolso.
func shows(item: Dictionary) -> bool:
	if query == "" and mode.category != "" and String(item.category) != mode.category:
		return false # a busca olha a loja inteira
	if affordable and int(item.get("price", 0)) > int(mode.home.get("wallet", 0)):
		return false
	if query.strip_edges() == "":
		return true
	var text := plain("%s %s %s %s" % [String(item.name), _category_name(String(item.category)), mode.effect_text(item), " ".join(item.get("rooms", []))])
	for word in plain(query).split(" ", false):
		if not text.contains(word):
			return false
	return true


static func plain(text: String) -> String:
	var out := text.to_lower()
	for pair in [["áàâã", "a"], ["éê", "e"], ["í", "i"], ["óôõ", "o"], ["ú", "u"], ["ç", "c"]]:
		for letter in pair[0]:
			out = out.replace(letter, pair[1])
	return out


func _category_name(id: String) -> String:
	for entry in mode.home.get("categories", []):
		if String(entry.id) == id:
			return String(entry.name)
	return id


func add_filter(row: Control) -> void:
	var button := _button("Só o que posso pagar", func():
		affordable = not affordable
		mode._rebuild())
	button.name = "affordable"
	button.toggle_mode = true
	button.button_pressed = affordable
	row.add_child(button)


## A prévia maior do móvel escolhido, com onde ele vai bem e tudo o que ele faz.
func preview(item: Dictionary, column: VBoxContainer) -> void:
	var id := String(item.object)
	if mode.factory != null and mode.descriptors.has(id):
		var thumb: Control = FurnitureThumb.make(mode.factory, mode.descriptors[id], PREVIEW_PX)
		thumb.name = "preview"
		column.add_child(thumb)
	for effect in item.get("effects", []):
		column.add_child(mode._label("%s: %s %s por hora" % [String(effect.get("use", "")), _text(effect.get("needName")), NumText.signed(float(effect.perHour))], 12, SOFT))
	if not item.get("rooms", []).is_empty():
		column.add_child(mode._label("Vai bem em: %s" % ", ".join(item.rooms), 12, SOFT))


# --- ferramentas ----------------------------------------------------------------------------------------------------------------------------------

func add_tools(box: VBoxContainer) -> void:
	var studio := data()
	if studio.is_empty():
		return
	box.add_child(mode._label("Janelas e cômodos", 15, Color("f2d36b")))
	for entry in TOOLS:
		var id := String(entry[0])
		if id in ["window", "unwindow"] and not bool(studio.get("canWindow", false)) or id == "room" and studio.get("plans", []).is_empty():
			continue
		var price := ""
		match id:
			"line": price = " · %d por trecho" % int(mode.home.get("build", {}).get("wall", 0))
			"window": price = " · %d" % int(studio.get("windowPrice", 0))
			"unwindow": price = " · %d" % int(studio.get("windowClose", 0))
		var button := _button(String(entry[1]) + price, func(): choose(id))
		button.name = "tool_" + id
		button.toggle_mode = true
		button.button_pressed = mode.tool == id
		box.add_child(button)
		if mode.tool == id:
			_options(id, box)
	_storeys(studio, box)
	_roofs(studio, box)


func choose(id: String) -> void:
	if id == "room" and plan_id == "":
		_pick_plan(data().get("plans", [])[0])
	if id == "kind" and kind == "" and not data().get("kinds", []).is_empty():
		kind = String(data().kinds[0])
	mode.use_tool(id)


func _options(id: String, box: VBoxContainer) -> void:
	match id:
		"line":
			box.add_child(_stepper("Trechos", "length", length, func(value: int): length = clampi(value, 1, MAX_LINE)))
		"room":
			var flow := HFlowContainer.new()
			for plan in data().get("plans", []):
				var button := _button(String(plan.name), func():
					_pick_plan(plan)
					_changed())
				button.name = "plan_" + String(plan.id)
				button.toggle_mode = true
				button.button_pressed = String(plan.id) == plan_id
				flow.add_child(button)
			box.add_child(flow)
			box.add_child(_stepper("Largura", "wide", wide, func(value: int): wide = clampi(value, 1, MAX_SIDE)))
			box.add_child(_stepper("Fundo", "deep", deep, func(value: int): deep = clampi(value, 1, MAX_SIDE)))
		"kind":
			var kinds := HFlowContainer.new()
			for name: String in data().get("kinds", []):
				var button := _button(name.capitalize(), func():
					kind = name
					_changed())
				button.name = "kind_" + name
				button.toggle_mode = true
				button.button_pressed = name == kind
				kinds.add_child(button)
			box.add_child(kinds)


func _pick_plan(plan: Dictionary) -> void:
	plan_id = String(plan.id)
	wide = int(plan.width)
	deep = int(plan.depth)


func _storeys(studio: Dictionary, box: VBoxContainer) -> void:
	if int(studio.get("maxFloors", 1)) <= 1:
		return
	box.add_child(mode._label("Andares: %d de %d" % [int(mode.home.get("floors", 1)), int(studio.maxFloors)], 15, Color("f2d36b")))
	var up := _button("Levantar mais um andar · %d" % int(studio.get("storeyPrice", 0)), func(): await order("storey:add"))
	up.name = "storey_add"
	up.disabled = int(mode.home.get("floors", 1)) >= int(studio.maxFloors)
	box.add_child(up)
	if int(studio.get("addedFloors", 0)) > 0:
		var down := _button("Tirar o andar de cima", func(): await order("storey:drop"))
		down.name = "storey_drop"
		box.add_child(down)


func _roofs(studio: Dictionary, box: VBoxContainer) -> void:
	if studio.get("roofs", []).is_empty():
		return
	var now := _text(studio.get("roof"))
	box.add_child(mode._label("Telhado", 15, Color("f2d36b")))
	var flow := HFlowContainer.new()
	for roof in studio.roofs:
		var id := String(roof.id)
		var button := _button("%s · %d" % [String(roof.name), int(roof.price)], func(): await order("roof:" + id))
		button.name = "roof_" + id
		button.disabled = id == now
		button.tooltip_text = "É o telhado de agora" if id == now else "Beleza %s nos cômodos do último andar" % NumText.signed(float(roof.beauty))
		button.add_theme_color_override("font_color", Color(String(roof.color)).lightened(0.45))
		flow.add_child(button)
	if now != "":
		var back := _button("O de sempre", func(): await order("roof:original"))
		back.name = "roof_original"
		flow.add_child(back)
	box.add_child(flow)


## Uma obra sem lugar para apontar (telhado, andar): o motor diz se pode antes de cobrar.
func order(verb: String) -> bool:
	mode.verdict = {}
	return await mode.command(verb)


func _stepper(title: String, id: String, value: int, change: Callable) -> Control:
	var row := HBoxContainer.new()
	row.name = "step_" + id
	row.add_child(mode._label(title, 14))
	row.get_child(0).autowrap_mode = TextServer.AUTOWRAP_OFF
	for step: int in [-1, 1]:
		var button := _button("−" if step < 0 else "+", func():
			change.call(value + step)
			_changed())
		button.name = "less" if step < 0 else "more"
		row.add_child(button)
		if step < 0:
			row.add_child(mode._label(str(value), 14))
			row.get_child(-1).autowrap_mode = TextServer.AUTOWRAP_OFF
	return row


func _changed() -> void:
	mode.verdict = {}
	mode.verdict_for = ""
	mode._rebuild()


## O verbo do clique com a ferramenta de agora; "" se ela não é daqui ou falta escolher.
func verb() -> String:
	var tool: String = mode.tool
	var cell: Vector2i = mode.hover
	if tool in EDGE_TOOLS:
		if mode.hover_edge.is_empty():
			return ""
		var edge := "%d:%d:%d:%d:%d" % [mode.floor_level, mode.hover_edge[0], mode.hover_edge[1], mode.hover_edge[2], mode.hover_edge[3]]
		return "line:wall:%s:%d" % [edge, length] if tool == "line" else "%s:%s" % [tool, edge]
	if tool == "room" and plan_id != "":
		return "room:%s:%d:%d:%d:%d:%d" % [plan_id, mode.floor_level, cell.x, cell.y, wide, deep]
	if tool == "kind" and kind != "":
		return "kind:%s:%d:%d:%d" % [kind, mode.floor_level, cell.x, cell.y]
	return ""


## A marca do alvo no chão: {size, at} em células, a partir do canto da casa; {} se a ferramenta não é daqui.
func mark() -> Dictionary:
	var tool: String = mode.tool
	if tool in EDGE_TOOLS and not mode.hover_edge.is_empty():
		var a := Vector2(mode.hover_edge[0], mode.hover_edge[1])
		var b := Vector2(mode.hover_edge[2], mode.hover_edge[3])
		var flat: bool = a.x == b.x # a parede corre ao longo de x
		var run := float(length) if tool == "line" else 1.0
		var middle := (a + b) / 2.0 + Vector2(0.5, 0.5) + (Vector2(run - 1.0, 0.0) if flat else Vector2(0.0, run - 1.0)) / 2.0
		return {"size": Vector3(run if flat else 0.14, 0.6, 0.14 if flat else run), "at": middle, "up": 0.3}
	if tool == "room":
		return {"size": Vector3(wide, 0.05, deep), "at": Vector2(mode.hover) + Vector2(wide, deep) / 2.0, "up": 0.04}
	if tool == "kind":
		return {"size": Vector3(1.0, 0.05, 1.0), "at": Vector2(mode.hover) + Vector2(0.5, 0.5), "up": 0.04}
	return {}


# --- desfazer e refazer ---------------------------------------------------------------------------------------------------------------------------

## O motor aceitou um verbo: guarda para refazer depois de um desfazer. Coisa nova apaga o que havia para refazer.
func note(text: String) -> void:
	if text == "undo":
		if undoing != "":
			undone.append(undoing)
		undoing = ""
	elif text.get_slice(":", 0) in REDOES:
		if not undone.is_empty() and undone[-1] == text:
			undone.pop_back()
		else:
			undone.clear()


func undo() -> void:
	if _text(data().get("undo")) != "":
		undoing = _text(data().get("undoVerb")) # é o motor que diz qual mudança volta: a compra que já saiu da loja, por exemplo, fica
		await order("undo")


func redo() -> void:
	if not undone.is_empty():
		await order(undone[-1])


## Ctrl+Z desfaz; Ctrl+Y ou Ctrl+Shift+Z refaz. Verdadeiro se a tecla era daqui.
func key(event: InputEventKey) -> bool:
	if not event.is_command_or_control_pressed():
		return false
	if event.keycode == KEY_Y or event.keycode == KEY_Z and event.shift_pressed:
		redo()
	elif event.keycode == KEY_Z:
		undo()
	else:
		return false
	return true


# --- a conta e o que falta ------------------------------------------------------------------------------------------------------------------------

func add_account(box: VBoxContainer) -> bool:
	var studio := data()
	if studio.is_empty():
		return false
	var account: Dictionary = studio.account
	box.add_child(mode._label("Dá para morar" if bool(studio.livable) else "Falta para morar", 16, OK if bool(studio.livable) else LACK))
	for need in studio.needs:
		box.add_child(_need(need))
	box.add_child(mode._label("A conta da casa", 16))
	var lines: Array = [["Seu dinheiro", int(account.wallet)]]
	if int(account.household) != int(account.wallet):
		lines.append(["Dinheiro de todos da casa", int(account.household)])
	lines.append_array([["Já gasto em obra", int(account.works)], ["Já gasto em móveis", int(account.furniture)], ["Os móveis revendidos dariam", int(account.resale)]])
	if int(account.toLive) > 0:
		lines.append(["Comprar o que falta", int(account.toLive)])
	for line in lines:
		box.add_child(mode._label("%s: %s" % [line[0], NumText.integer(line[1])], 13, SOFT))
	if int(account.get("short", 0)) > 0:
		box.add_child(mode._label("Ainda faltam %s para isso" % NumText.integer(int(account.short)), 13, LACK))
	return true


## "Cama: 1 de 2": o que falta leva à loja, já na busca certa.
func _need(need: Dictionary) -> Control:
	var have := int(need.have)
	var coming := int(need.get("coming", 0))
	var text := "%s: %d de %d%s" % [String(need.name), have, int(need.need), " (%d a caminho)" % coming if coming > 0 else ""]
	if have >= int(need.need):
		return mode._label("✓ " + text, 13, OK)
	if have + coming >= int(need.need) or _text(need.get("buyName")) == "":
		return mode._label("• " + text, 13, LACK)
	var button := _button("• %s · %s por %d" % [text, _text(need.buyName), int(need.cost)], func(): find(_text(need.buyName)))
	button.name = "need_" + String(need.id)
	button.alignment = HORIZONTAL_ALIGNMENT_LEFT
	button.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	button.tooltip_text = "Ver na loja"
	button.add_theme_font_size_override("font_size", 13)
	return button


func find(text: String) -> void:
	query = text
	search.text = text
	mode.set_tab("buy")


static func _text(value: Variant) -> String:
	return "" if value == null else String(value)


static func _button(text: String, pressed: Callable) -> Button:
	var button := Button.new()
	button.text = text
	button.pressed.connect(pressed)
	return button
