extends HBoxContainer
## #1368: o catálogo de poderes na tela: a lista à esquerda, com procura, e à direita o que o escolhido faz, custa, o que o enfraquece e de onde pode ter
## vindo. Serve à ficha da pessoa e ao criador de personagem. Tudo vem do servidor (`GET /powers/catalog`): nenhum poder é conhecido aqui.

signal chosen(power: Dictionary, origin: String) ## o botão do poder à vista
signal loaded()
signal refused(text: String) ## #1435: não coube mais um marcado
signal picks_changed() ## #1435: marcou, desmarcou ou mudou a origem ou o domínio de um marcado

const Icons := preload("res://Scenes/power/power_icons.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const POWER_EDITOR := "res://Scenes/creator/power_editor.gd" ## lido só quando a pessoa pede para criar
const WorldEditor := preload("res://Scenes/world_editor.gd")
const FROM := {"world": "Já existe neste mundo", "own": "Criado por você"}
const ICON := 24 ## pontos
const BOX := 28 ## a faixa da caixa de marcar, à esquerda do desenho
const MAX_PICKED := 12 ## com quantos poderes o motor deixa alguém chegar (CharacterSpec.MaxPowers)
const PLAIN := {"áàâã": "a", "éê": "e", "í": "i", "óôõ": "o", "ú": "u", "ç": "c"} ## quem procura não precisa do acento

var api
var host: Control ## a tela inteira em que o editor de poder abre por cima
var entries: Array = []
var origins: Array = []
var types: Array = [] ## os grupos da lista, em ordem: {id, name, color}
var may_give := false
var has: Array = [] ## os ids dos poderes da pessoa consultada
var error := ""
var loading := false ## a primeira leitura ainda não voltou
var showing: Callable = func(_power: Dictionary) -> bool: return true ## quais entram na lista
var boxes := false ## #1435: cada linha leva uma caixa: um clique nela, dois na linha, Enter ou A marcam; dá para levar vários
var arriving := false ## a pessoa ainda vai chegar: vale a licença de quem cria um personagem, não a de quem conduz o mundo
var picked: Array = [] ## os marcados, em ordem de nome: {id, name, origin, mastery, chosen: o jogador escolheu o nível}
var levels: Array = [] ## os níveis de domínio que o servidor tem, do menor ao maior: {id, name, text}; vazio num servidor sem eles
var top_mastery := "" ## o maior nível que o servidor deixa escolher; vazio = ele não deixa (ou ainda não sabe) escolher, e a escolha nem aparece
var action_of: Callable = func(_power: Dictionary) -> String: return "Escolher" ## o texto do botão
var with_origin := true
var editor: Control

var search: LineEdit
var type_pick: OptionButton
var list: ItemList
var create_button: Button
var left_out: Label ## o que um pacote trouxe com defeito e ficou de fora
var heading: Label
var preview: ScrollContainer
var details: Label
var facts: GridContainer ## #1435: os números do poder, lidos do motor: o nome do dado à esquerda, o valor à direita
var more: Label ## o que custa, o que enfraquece, de onde vem
var retry: Button
var origin_row: Control
var origin_pick: OptionButton
var origin_text: Label
var level_box: Control ## #1435: quanto a pessoa já domina este poder ao chegar
var level_pick: OptionButton
var level_text: Label
var _level_chosen := false ## o jogador mexeu no nível do poder à vista: trocar a origem não desfaz a escolha dele
var action: Button
var _shown: Array = []
var _rows: Array = [] ## o que há em cada linha: o poder, ou {} no nome do grupo
var _room := ImageTexture.create_from_image(Image.create_empty(ICON, ICON, false, Image.FORMAT_RGBA8)) ## guarda o lugar do desenho
var _wide_room := ImageTexture.create_from_image(Image.create_empty(BOX + ICON, ICON, false, Image.FORMAT_RGBA8))
var _click_x := 0.0 ## onde o botão desceu na lista; o Godot avisa o clique com o lugar do mouse, que pode já ser outro
var _on_box := false ## o último clique foi na caixa: o segundo de um clique duplo não marca outra vez
var _asked := 0
var _pad_events := {} ## ação do Godot -> o botão do controle ligado a ela enquanto isto está à vista


func _init() -> void:
	add_theme_constant_override("separation", 16)
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	size_flags_vertical = Control.SIZE_EXPAND_FILL
	var left := VBoxContainer.new()
	left.custom_minimum_size.x = 250
	add_child(left)
	search = LineEdit.new()
	search.placeholder_text = "Procurar: correr, voar, curar…"
	search.clear_button_enabled = true
	search.text_changed.connect(func(_t: String): _fill())
	search.text_submitted.connect(func(_t: String): list.grab_focus())
	left.add_child(search)
	type_pick = OptionButton.new()
	type_pick.custom_minimum_size.y = 36
	type_pick.item_selected.connect(func(_i: int): _fill())
	left.add_child(type_pick)
	list = ItemList.new()
	list.custom_minimum_size = Vector2(250, 240)
	list.size_flags_vertical = Control.SIZE_EXPAND_FILL
	list.draw.connect(_draw_icons)
	list.item_selected.connect(func(_i: int): _show_details())
	list.item_clicked.connect(_on_click)
	list.item_activated.connect(func(_i: int): _on_activated())
	list.gui_input.connect(_on_list_key)
	left.add_child(list)
	create_button = Kit.button("Criar um poder novo…", left, open_editor)
	left_out = Kit.text("", left, 13, Kit.ERROR)
	left_out.custom_minimum_size.x = 250
	left_out.max_lines_visible = 4
	left_out.visible = false
	var right := VBoxContainer.new()
	right.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	right.add_theme_constant_override("separation", 8)
	add_child(right)
	heading = Kit.text("", right, 21, Kit.GOLD)
	var scroll := ScrollContainer.new()
	preview = scroll
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.custom_minimum_size.y = 150
	right.add_child(scroll)
	scroll.draw_focus_border = true
	scroll.gui_input.connect(_on_text_key.bind(scroll))
	scroll.get_v_scroll_bar().changed.connect(func(): scroll.focus_mode = Control.FOCUS_ALL if _hidden_lines(scroll) > 1.0 else Control.FOCUS_NONE) # só para o que não cabe
	var about := VBoxContainer.new()
	about.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	about.add_theme_constant_override("separation", 10)
	scroll.add_child(about)
	details = Kit.text("", about, 17, Color(1, 1, 1, 0.95))
	facts = GridContainer.new()
	facts.columns = 2
	facts.add_theme_constant_override("h_separation", 18)
	facts.add_theme_constant_override("v_separation", 3)
	about.add_child(facts)
	more = Kit.text("", about, 15)
	retry = Kit.button("Tentar de novo", right, func(): load_list(_read_for, _read_select))
	retry.visible = false
	origin_row = HBoxContainer.new()
	origin_row.add_theme_constant_override("separation", 14)
	right.add_child(origin_row)
	var from := _half(origin_row, "De onde veio")
	origin_pick = OptionButton.new()
	origin_pick.custom_minimum_size.y = 38
	origin_pick.item_selected.connect(func(_i: int): _origin_changed())
	from.add_child(origin_pick)
	origin_text = Kit.text("", from, 14)
	level_box = _half(origin_row, "Quanto já domina")
	level_pick = OptionButton.new()
	level_pick.custom_minimum_size.y = 38
	level_pick.item_selected.connect(func(_i: int):
		_level_chosen = true
		_retune())
	level_box.add_child(level_pick)
	level_text = Kit.text("", level_box, 14)
	action = Kit.big_button("", right, press, 46)


static func _half(row: Control, heading_text: String) -> VBoxContainer:
	var half := VBoxContainer.new()
	half.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	half.size_flags_stretch_ratio = 1.0
	half.custom_minimum_size.x = 200
	row.add_child(half)
	Kit.text(heading_text, half, 15)
	return half


# --- marcar vários (#1435) ---------------------------------------------------------------

func _on_click(at: int, _where: Vector2, button: int) -> void:
	_on_box = boxes and button == MOUSE_BUTTON_LEFT and _click_x < BOX + 4
	if _on_box and at < _rows.size() and not _rows[at].is_empty():
		toggle(_rows[at])


func _on_activated() -> void:
	if not boxes:
		_to_right()
	elif not _on_box:
		toggle(power())
	_on_box = false


func pick_at(id: String) -> int:
	for i in picked.size():
		if String(picked[i].id) == id:
			return i
	return -1


## Marca ou desmarca; os marcados ficam em ordem de nome.
func toggle(p: Dictionary) -> void:
	if p.is_empty() or not may_give:
		return
	var at := pick_at(String(p.id))
	if at >= 0:
		picked.remove_at(at)
	elif picked.size() < MAX_PICKED:
		var shown := String(p.id) == String(power().get("id", ""))
		var from := origin() if shown else String(p.origins[0]) if not p.origins.is_empty() else ""
		picked.append({"id": String(p.id), "name": String(p.name), "origin": from, "mastery": level() if shown else start_level(from) if has_levels(p) else "", "chosen": shown and _level_chosen})
		picked.sort_custom(func(a, b): return plain(a.name).naturalnocasecmp_to(plain(b.name)) < 0)
	else:
		refused.emit("Uma pessoa chega com no máximo %d poderes: desmarque um para marcar “%s”." % [MAX_PICKED, p.name])
		return
	list.queue_redraw()
	_show_details()
	picks_changed.emit()


func clear_picks() -> void:
	picked = []
	list.queue_redraw()
	if not power().is_empty():
		_show_details()


## Este poder se treina, e o servidor deixa escolher o começo. O que age sozinho não tem nível.
func has_levels(p: Dictionary) -> bool:
	return levels.size() > 1 and top_mastery != "" and p.get("trains", true) != false


## O nível que o motor daria a quem ganha o poder assim, até onde o servidor deixa.
func start_level(from: String) -> String:
	var ids: Array = levels.map(func(l): return String(l.id))
	var at := 0
	for o in origins:
		if String(o.id) == from:
			at = maxi(ids.find(String(o.get("mastery", ""))), 0)
	var top := ids.find(top_mastery)
	return ids[at if top < 0 else mini(at, top)] if not ids.is_empty() else ""


## O nível à vista; vazio quando não há o que escolher: o motor decide.
func level() -> String:
	return String(level_pick.get_item_metadata(level_pick.selected)) if level_box.visible and level_pick.selected >= 0 else ""


## O que se manda ao servidor de um poder marcado: o domínio só quando foi escolhido.
static func to_send(p: Dictionary) -> Dictionary:
	var out := {"id": p.id, "origin": p.origin}
	if String(p.get("mastery", "")) != "":
		out["mastery"] = p.mastery
	return out


## O nome do marcado, com o nível quando foi escolhido: "Voo (Mestre)".
func pick_name(p: Dictionary) -> String:
	for l in levels:
		if String(l.id) == String(p.get("mastery", "")):
			return "%s (%s)" % [p.name, l.name]
	return String(p.name)


func _origin_changed() -> void:
	if not _level_chosen:
		_show_level(start_level(origin()))
	_retune()


func _show_level(id: String) -> void:
	for i in level_pick.item_count:
		if String(level_pick.get_item_metadata(i)) == id:
			level_pick.select(i)


## Trocou a origem ou o domínio do que está à vista: se já está marcado, a escolha dele muda junto.
func _retune() -> void:
	_say_origin()
	var at := pick_at(String(power().get("id", "")))
	if at >= 0:
		picked[at].origin = origin()
		picked[at].mastery = level()
		picked[at].chosen = _level_chosen
		picks_changed.emit()


## O domínio com que se chega com este poder: cada poder tem o seu.
func _list_levels(p: Dictionary) -> void:
	level_pick.clear()
	level_box.visible = has_levels(p)
	var at := pick_at(String(p.id))
	var over := false # já passou do que o administrador deixa
	for l in levels:
		level_pick.add_item(String(l.name))
		var i := level_pick.item_count - 1
		level_pick.set_item_metadata(i, String(l.id))
		level_pick.set_item_disabled(i, over)
		over = over or String(l.id) == top_mastery
	_level_chosen = at >= 0 and bool(picked[at].get("chosen", false))
	_show_level(String(picked[at].get("mastery", "")) if at >= 0 else start_level(origin()))


# --- teclado e controle ---------------------------------------------------------------

const PAD := {"ui_accept": JOY_BUTTON_A, "ui_cancel": JOY_BUTTON_B} ## o Godot só os liga ao teclado; no jogo eles são outra coisa


## A confirma e B volta só enquanto o catálogo está à vista (vale também para a lista de origens, que abre em janela própria).
func _notification(what: int) -> void:
	if what == NOTIFICATION_VISIBILITY_CHANGED or what == NOTIFICATION_ENTER_TREE:
		_use_pad(is_visible_in_tree())
	elif what == NOTIFICATION_EXIT_TREE:
		_use_pad(false)


func _use_pad(on: bool) -> void:
	if on == not _pad_events.is_empty():
		return
	for name in PAD:
		if on:
			var event := InputEventJoypadButton.new()
			event.button_index = PAD[name]
			event.device = -1
			_pad_events[name] = event
			InputMap.action_add_event(name, event)
		else:
			InputMap.action_erase_event(name, _pad_events[name])
	if not on:
		_pad_events.clear()


func _to_right() -> void:
	if not power().is_empty():
		(origin_pick if origin_row.visible and not origin_pick.disabled else action).grab_focus()


## A lista prende as setas: na ponta dela, a de cima vai ao filtro e a de baixo ao botão de criar; a da direita, ao que se faz com o escolhido.
func _on_list_key(event: InputEvent) -> void:
	if event is InputEventMouseButton:
		_click_x = event.position.x
		return
	if not event is InputEventMouse:
		_on_box = false # o Enter depois de um clique na caixa marca como sempre
	var at := list.get_selected_items()
	var to: Control = null
	if event.is_action_pressed("ui_up", true) and (_shown.is_empty() or not at.is_empty() and _rows[at[0]] == _shown_first()):
		to = type_pick if type_pick.visible else search
	elif event.is_action_pressed("ui_down", true) and (at.is_empty() or at[0] == _rows.size() - 1) and create_button.is_visible_in_tree() and not create_button.disabled:
		to = create_button
	elif event.is_action_pressed("ui_right"):
		_to_right()
		list.accept_event()
	if to != null:
		to.grab_focus()
		list.accept_event()


func _shown_first() -> Dictionary:
	for p in _rows:
		if not p.is_empty():
			return p
	return {}


static func _hidden_lines(scroll: ScrollContainer) -> float:
	return scroll.get_v_scroll_bar().max_value - scroll.get_v_scroll_bar().page


## A prévia que não cabe rola com as setas; na ponta, a seta segue para o vizinho.
func _on_text_key(event: InputEvent, scroll: ScrollContainer) -> void:
	var by := 40 * (int(event.is_action_pressed("ui_down", true)) - int(event.is_action_pressed("ui_up", true)))
	if by != 0 and (scroll.scroll_vertical < _hidden_lines(scroll) if by > 0 else scroll.scroll_vertical > 0):
		scroll.scroll_vertical += by
		scroll.accept_event()


## O editor cobre a tela: o foco não passa para o que está atrás dele.
func _keep_focus(owner_now: Control) -> void:
	if editor != null and editor.is_inside_tree() and not editor.is_ancestor_of(owner_now):
		_into_editor.call_deferred()


func _into_editor() -> void:
	if editor != null:
		var first: Array = Kit.focusables(editor)
		if not first.is_empty():
			first[0].grab_focus()


func _enter_tree() -> void:
	get_viewport().gui_focus_changed.connect(_keep_focus)


func _exit_tree() -> void:
	get_viewport().gui_focus_changed.disconnect(_keep_focus)


## Lê o catálogo; com `npc`, também o que a pessoa já tem. `select` = o id a deixar à vista.
func load_list(npc: int = -1, select: String = "") -> void:
	_asked += 1
	var mine := _asked
	_read_for = npc
	_read_select = select
	error = ""
	loading = entries.is_empty()
	if loading:
		create_button.disabled = true
		type_pick.visible = false
		_show_details()
	var response: Dictionary = await api.powers_to_give(npc)
	if mine != _asked or not is_instance_valid(list):
		return
	var body: Dictionary = response.body if response.ok and response.body is Dictionary else {}
	loading = false
	error = "" if response.ok else "O jogo não respondeu, e o catálogo de poderes não foi lido." if int(response.status) == 0 else "Não deu para ler o catálogo de poderes (erro %d)." % int(response.status)
	entries = body.get("powers", [])
	origins = body.get("origins", [])
	types = body.get("types", [])
	var bad: Array = body.get("skipped", [])
	left_out.visible = not bad.is_empty()
	left_out.text = "" if bad.is_empty() else "Ficou de fora: %s%s" % [bad[0], "" if bad.size() == 1 else " (e mais %d)" % (bad.size() - 1)]
	_list_types()
	may_give = bool(body.get("mayArrive", body.get("mayGive", false)) if arriving else body.get("mayGive", false))
	levels = body.get("mastery", []) if body.get("mastery") is Array else []
	top_mastery = String(body.masteryMax) if body.get("masteryMax") != null else ""
	has = body.get("has", []) if body.get("has") is Array else []
	create_button.disabled = not bool(body.get("mayGive", false))
	_fill(select)
	loaded.emit()


func power() -> Dictionary:
	var at := list.get_selected_items()
	return _rows[at[0]] if not at.is_empty() and at[0] < _rows.size() else {}


func origin() -> String:
	return String(origin_pick.get_item_metadata(origin_pick.selected)) if origin_pick.selected >= 0 else ""


## Põe à vista o poder `id`; false se a lista não o tem.
func pick(id: String, from: String = "") -> bool:
	for i in _rows.size():
		if not _rows[i].is_empty() and String(_rows[i].id) == id: # o nome do grupo não é um poder
			list.select(i)
			list.ensure_current_is_visible()
			_show_details()
			for at in origin_pick.item_count:
				if String(origin_pick.get_item_metadata(at)) == from:
					origin_pick.select(at)
					_origin_changed()
			return true
	return false


func press() -> void:
	if not power().is_empty() and not action.disabled:
		chosen.emit(power(), origin())


## Refaz as marcas e o botão sem ler de novo.
func sync() -> void:
	_fill()


## O que faz quase o mesmo que outro só aparece para quem já o tem; e então o outro, se tem o mesmo nome, não se oferece de novo.
func _offered(p: Dictionary) -> bool:
	return String(p.id) in has or String(p.get("sameAs", "")) == "" and not entries.any(func(o): return String(o.get("sameAs", "")) == String(p.id) and String(o.name) == String(p.name) and String(o.id) in has)


func _fill(select: String = "") -> void:
	var before := select if select != "" else String(power().get("id", ""))
	var wanted := plain(search.text.strip_edges())
	var only := type_shown()
	_shown = entries.filter(func(p): return showing.call(p) and _offered(p) and (only == "" or type_of(p) == only) and (wanted == "" or wanted in _words(p)))
	_shown.sort_custom(func(a, b): return plain(a.name).naturalnocasecmp_to(plain(b.name)) < 0)
	_rows = []
	list.clear()
	for t in types if not types.is_empty() else [{}]:
		var here: Array = _shown if types.is_empty() else _shown.filter(func(p): return type_of(p) == String(t.id))
		if here.is_empty():
			continue
		if not types.is_empty():
			var at := list.add_item(String(t.name), null, false)
			list.set_item_disabled(at, true)
			list.set_item_custom_fg_color(at, _color(t))
			_rows.append({})
		for p in here:
			list.add_item(String(p.name), _wide_room if boxes else _room)
			_rows.append(p)
	if not _shown.is_empty() and not pick(before):
		pick(String(_rows.filter(func(p): return not p.is_empty())[0].id))
		list.get_v_scroll_bar().value = 0
	_show_details()


## O tipo do poder; o que o servidor não disser, ou que a lista não conheça, vai para o último grupo.
func type_of(p: Dictionary) -> String:
	var id := String(p.get("type", ""))
	return id if types.is_empty() or types.any(func(t): return String(t.id) == id) else String(types.back().id)


## O tipo escolhido no filtro; vazio = todos.
func type_shown() -> String:
	return String(type_pick.get_item_metadata(type_pick.selected)) if type_pick.selected > 0 else ""


func _list_types() -> void: # só os que têm algum poder, com a escolha de antes
	var before := type_shown()
	type_pick.clear()
	type_pick.add_item("Todos os tipos")
	for t in types:
		if entries.any(func(p): return type_of(p) == String(t.id)):
			type_pick.add_item(String(t.name))
			type_pick.set_item_metadata(type_pick.item_count - 1, String(t.id))
			if String(t.id) == before:
				type_pick.select(type_pick.item_count - 1)
	type_pick.visible = type_pick.item_count > 2


static func _color(t: Dictionary) -> Color:
	return Color.from_string(String(t.get("color", "")), Color.WHITE)


## O desenho de cada poder na linha dele, na cor do tipo.
func _draw_icons() -> void:
	var down := list.get_v_scroll_bar().value
	for i in _rows.size():
		var box := list.get_item_rect(i, false)
		var mid := box.position + Vector2(ICON * 0.5 + 4.0, box.size.y * 0.5 - down)
		if _rows[i].is_empty() or mid.y < -ICON or mid.y > list.size.y + ICON:
			continue
		var id := type_of(_rows[i])
		var color := Color.WHITE
		for t in types:
			if String(t.id) == id:
				color = _color(t)
		if boxes:
			_draw_box(mid, pick_at(String(_rows[i].id)) >= 0)
			mid.x += BOX
		list.draw_set_transform(mid, 0.0, Vector2.ONE * ICON / 40.0) # os desenhos são feitos para um botão maior
		Icons.draw(list, String(_rows[i].get("icon", "")), Vector2.ZERO, 14.0, [color, color.darkened(0.25), color.lightened(0.5)], 1.0)
	list.draw_set_transform(Vector2.ZERO)


func _draw_box(mid: Vector2, on: bool) -> void:
	list.draw_set_transform(Vector2.ZERO)
	var box := Rect2(mid - Vector2(8, 8), Vector2(16, 16))
	list.draw_rect(box, Kit.GOLD if on else Color(1, 1, 1, 0.08))
	list.draw_rect(box, Kit.GOLD if on else Color(1, 1, 1, 0.65), false, 1.5)
	if on:
		list.draw_polyline(PackedVector2Array([mid + Vector2(-4.5, 0), mid + Vector2(-1.5, 3.5), mid + Vector2(5, -4)]), Color(0.1, 0.08, 0.03), 2.2, true)


static func plain(text: String) -> String:
	var out := text.to_lower()
	for accents: String in PLAIN:
		for letter in accents:
			out = out.replace(letter, PLAIN[accents])
	return out


static func _words(p: Dictionary) -> String:
	return plain(" ".join([p.name, p.description] + (p.does as Array) + (p.get("find", []) as Array)))


func _show_details() -> void:
	var p := power()
	var none := p.is_empty()
	heading.text = "" if none else String(p.name)
	details.text = ("Carregando os poderes…" if loading else error if error != "" else "Nenhum poder com essas palavras." if search.text != "" else "Nenhum poder aqui.") if none else describe(p)
	_show_facts(p)
	retry.visible = error != ""
	action.visible = not none
	origin_row.visible = not none and with_origin
	if none:
		return
	action.text = String(action_of.call(p))
	action.disabled = not may_give
	var at := pick_at(String(p.id))
	var chosen_from := String(picked[at].origin) if at >= 0 else ""
	origin_pick.clear()
	for o in origins:
		if String(o.id) in p.origins:
			origin_pick.add_item(String(o.name))
			origin_pick.set_item_metadata(origin_pick.item_count - 1, String(o.id))
			if String(o.id) == chosen_from:
				origin_pick.select(origin_pick.item_count - 1)
	_list_levels(p) # depois da origem: o nível de começo sai dela
	_say_origin()


func _say_origin() -> void:
	var id := origin()
	for o in origins:
		if String(o.id) == id:
			origin_text.text = String(o.description)
	for l in levels:
		if level_pick.selected >= 0 and String(l.id) == String(level_pick.get_item_metadata(level_pick.selected)):
			level_text.text = String(l.text)
	if top_mastery != "" and not levels.is_empty() and String(levels.back().id) != top_mastery:
		level_text.text += " Neste mundo o administrador deixa chegar até “%s”." % String(levels.filter(func(l): return String(l.id) == top_mastery).map(func(l): return l.name).front())


func _show_facts(p: Dictionary) -> void:
	for child in facts.get_children():
		facts.remove_child(child)
		child.queue_free()
	more.text = "" if p.is_empty() else conditions(p)
	for fact in p.get("facts", []):
		var label := Kit.text(String(fact.label), facts, 15)
		label.autowrap_mode = TextServer.AUTOWRAP_OFF
		var value := Kit.text(String(fact.value), facts, 15, Kit.GOLD)
		value.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	facts.visible = facts.get_child_count() > 0


static func describe(p: Dictionary) -> String:
	return String(p.description) if not p.get("facts", []).is_empty() else "%s\n\nO que faz: %s." % [p.description, _join(p.does, "nada que se veja")] # servidor sem os dados à parte


static func conditions(p: Dictionary) -> String:
	var lines: Array[String] = []
	lines.append("Quanto custa: %s." % _join(p.costs, "nada"))
	lines.append("Enfraquece com: %s." % _join(p.weakTo, "nada conhecido"))
	if String(p.brings) != "":
		lines.append("Traz junto: %s." % String(p.brings))
	lines.append("Funciona sempre, sem precisar usar." if bool(p.passive) else "Só age quando a pessoa usa.")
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
	_into_editor()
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
	type_pick.select(0)
	if not powers.is_empty():
		await load_list(_npc, String(powers.back().Id))


var _npc := -1
var _read_for := -1 ## o que a última leitura pediu, para tentar de novo
var _read_select := ""


## Lê de novo para a pessoa `npc` (a criação de um poder volta a ela).
func open_for(npc: int, select: String = "") -> void:
	_npc = npc
	await load_list(npc, select)
