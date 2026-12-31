extends PanelContainer
## A lista de acontecimentos (ADR-0047 etapa 3, #1465): frase inteira com o ícone e a cor do assunto, a hora em palavras numa linha à parte, o
## importante em cima e a miudeza recolhida; vários iguais viram uma frase que abre para ver cada um. Clicar leva à pessoa ou ao lugar.
## Quem conduz um corpo vê só as notícias do personagem (`/players/{id}/diary?news=true`: o que ele viu ou lhe contaram, dito pelo motor);
## quem observa vê tudo, marcado. As contas ficam em `event_story.gd`; crime só de registro nunca mostra o texto narrado.

const Story := preload("res://Scenes/event_story.gd")
const TopicIcon := preload("res://Scenes/topic_icon.gd")
const Parse := preload("res://Store/observable_parse.gd")

signal event_chosen(id: int)
signal next_requested()
signal watch_toggled(on: bool)

const SHOWN := 10 ## notícias mostradas (fora a miudeza e o que se abriu)
const SMALL_SHOWN := 20
const OPEN_SHOWN := 30 ## quantas de um grupo aberto
const HEIGHT_SHARE := 0.5 ## a lista ocupa no máximo esta parte da altura da tela; o resto rola
const REFRESH_S := 2.0 ## a hora em palavras envelhece mesmo sem notícia nova
const NEWS_S := 5.0
const ADMIN_MARK := "visão de administrador"

var app ## quem diz se há um personagem conduzido; nulo nos testes soltos
var registry
var date_of: Callable = func(tick: int) -> String: return "tick %d" % tick
var rows: Array = [] ## id do acontecimento de cada linha mostrada, na ordem (-1 = o título da miudeza)
var lines: Array = [] ## o que cada linha é: {kind: "event"|"group"|"item"|"small", id, key, text, when, topic}
var topic := "" ## o assunto escolhido no filtro ("" = tudo)
var news: Dictionary = {} ## as notícias do personagem: id -> acontecimento
var news_order: Array = []
var next_button: Button
var watch_button: Button
var filters: Dictionary = {} ## id do assunto -> botão
var _body: VBoxContainer ## o que abre e fecha
var _scroll: ScrollContainer
var _list: VBoxContainer
var _collapse: Button
var _mark: Label
var _open: Dictionary = {} ## chave dos grupos abertos
var _small_open := false
var _known: Dictionary = {}
var _reader := "" ## de quem é a lista agora: "" = quem observa, ou o id do jogador
var _clock := 0.0
var _news_clock := NEWS_S
var _asking := false


func _init() -> void:
	custom_minimum_size = Vector2(360, 0)
	var box := VBoxContainer.new()
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	_collapse = Button.new() # #222: começa recolhida (uma linha); abre ao clicar
	_collapse.flat = true
	_collapse.pressed.connect(func(): set_open(not _body.visible))
	header.add_child(_collapse)
	var spacer := Control.new()
	spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	header.add_child(spacer)
	next_button = Button.new()
	next_button.text = "Próximo"
	next_button.tooltip_text = "Vai até o próximo acontecimento e abre a ficha dele"
	next_button.pressed.connect(func(): next_requested.emit())
	header.add_child(next_button)
	watch_button = Button.new()
	watch_button.text = "Assistir"
	watch_button.toggle_mode = true
	watch_button.tooltip_text = "A câmera acompanha sozinha o que está acontecendo"
	watch_button.toggled.connect(func(on: bool): watch_toggled.emit(on))
	header.add_child(watch_button)
	_body = VBoxContainer.new()
	_body.visible = false
	box.add_child(_body)
	_mark = Label.new()
	_mark.text = "Visão de administrador: tudo o que acontece no mundo"
	_mark.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_mark.add_theme_font_size_override("font_size", 13)
	_mark.add_theme_color_override("font_color", Color("ffd27a"))
	_body.add_child(_mark)
	_body.add_child(_filter_bar())
	_scroll = ScrollContainer.new()
	_scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	_body.add_child(_scroll)
	_list = VBoxContainer.new()
	_list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_list.add_theme_constant_override("separation", 6)
	_list.minimum_size_changed.connect(_fit)
	_scroll.add_child(_list)
	_title()
	_show_tools()


func _filter_bar() -> Control:
	var bar := HFlowContainer.new()
	var group := ButtonGroup.new()
	for id in [""] + TopicIcon.TOPICS.keys():
		var button := Button.new()
		button.toggle_mode = true
		button.button_group = group
		button.button_pressed = id == ""
		button.tooltip_text = "Todos os assuntos" if id == "" else "Só %s" % TopicIcon.name_of(id).to_lower()
		if id == "":
			button.text = "Tudo"
		else:
			button.custom_minimum_size = Vector2(38, 30)
			var icon := TopicIcon.new(id)
			icon.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
			button.add_child(icon)
		button.pressed.connect(func(): set_topic(id))
		filters[id] = button
		bar.add_child(button)
	return bar


var unseen := 0 ## #222: quantos chegaram com a lista recolhida (o título avisa; nada aparece no meio da tela)


func set_open(on: bool) -> void:
	_body.visible = on
	unseen = 0
	_show_tools()
	refresh()


func set_topic(id: String) -> void:
	topic = id
	filters[id].set_pressed_no_signal(true)
	refresh()


## O personagem conduzido lê só as notícias dele.
func is_players() -> bool:
	return _reader != ""


func _title() -> void:
	var text := "▾ Acontecimentos" if _body.visible else "▸ Acontecimentos"
	if not _body.visible:
		if not is_players():
			text += " · " + ADMIN_MARK
		if unseen > 0:
			text += " (%d %s)" % [unseen, "novo" if unseen == 1 else "novos"]
	_collapse.text = text
	_mark.visible = not is_players()


func set_watching(on: bool) -> void:
	watch_button.set_pressed_no_signal(on)
	_show_tools()


## #1190: recolhida, só a linha do título; "Próximo" e "Assistir" aparecem com a lista aberta (ou assistindo, para dar como parar).
## Fechada, os dois seguem no menu ☰ e nas teclas N e V. #1465: são de quem observa: passeiam por tudo, não pelo que o personagem sabe.
func _show_tools() -> void:
	next_button.visible = _body.visible and not is_players()
	watch_button.visible = (_body.visible and not is_players()) or watch_button.button_pressed


func _process(delta: float) -> void:
	_sync_reader()
	if is_players() and not app.player_mode:
		_news_clock += delta
		if _news_clock >= NEWS_S:
			_news_clock = 0.0
			ask_news()
	if not visible or not _body.visible:
		return
	_clock += delta
	if _clock >= REFRESH_S:
		refresh()


## Entrou ou saiu de um corpo: a lista troca inteira, sem misturar o que o personagem sabe com o que só quem observa vê.
func _sync_reader() -> void:
	var hud = app.player_hud if app != null else null
	var now: String = String(hud.player_id) if hud != null and hud.is_active else ""
	if now == _reader:
		return
	_reader = now
	news = {}
	news_order = []
	_open = {}
	_known = {}
	unseen = 0
	_news_clock = NEWS_S
	refresh()
	_show_tools()


func ask_news() -> void:
	if _asking or app.api == null or not app.api.has_method("player_news"):
		return
	_asking = true
	var reader := _reader
	var response: Dictionary = await app.api.player_news(reader)
	_asking = false
	if reader == _reader and response.ok and response.body is Dictionary:
		set_news(response.body.get("news", []))


## As notícias que o motor disse que o personagem tem (a lista inteira a cada leitura).
func set_news(raw: Variant) -> void:
	news = {}
	news_order = []
	for item in raw if raw is Array else []:
		var event := Parse.event(item, -1 - news_order.size())
		news[int(event.id)] = event
		news_order.append(int(event.id))
	refresh()


func _events() -> Dictionary:
	return news if is_players() else registry.events


func _order() -> Array:
	return news_order if is_players() else registry.event_order


func _now() -> int:
	var now := -1
	if registry != null and registry.store != null:
		now = int(registry.store.last_tick)
	for id in _order():
		now = maxi(now, int(_events().get(id, {}).get("tick", 0)))
	return now


func _hours_per_day() -> float:
	return float(app.day_cycle.hours_per_day) if app != null and app.day_cycle != null else 24.0


func _when(now: int, tick: int) -> String:
	if app == null or app.day_cycle == null:
		return Story.when_text(now, tick, 24.0)
	return Story.when_text(now, tick, app.day_cycle.hours_per_day, app.day_cycle.days_per_month, app.day_cycle.months_per_year)


## Refaz as linhas (quando chega notícia, ao abrir, ao filtrar e, com a lista aberta, a cada `REFRESH_S`; nada por quadro).
func refresh() -> void:
	_sync_reader()
	_clock = 0.0
	var now := _now()
	_count_unseen()
	var all := Story.lines(registry, _events(), _order(), now, _hours_per_day(), topic)
	lines = []
	var small := all.filter(func(g): return g.small)
	for group in all.filter(func(g): return not g.small).slice(0, SHOWN):
		_add_group(group, now)
	if not small.is_empty():
		var total: int = small.reduce(func(sum: int, g: Dictionary) -> int: return sum + int(g.count), 0)
		lines.append({"kind": "small", "id": -1, "key": "", "topic": "", "when": "",
			"text": ("▾ " if _small_open else "▸ ") + ("Mais uma coisa miúda" if total == 1 else "Mais %d coisas miúdas" % total)})
		if _small_open:
			for group in small.slice(0, SMALL_SHOWN):
				_add_group(group, now)
	rows = lines.map(func(l): return int(l.id))
	_title()
	_draw_rows()
	_show()


func _add_group(group: Dictionary, now: int) -> void:
	var several: bool = group.ids.size() > 1
	var open: bool = several and _open.has(group.key)
	lines.append({"kind": "group" if several else "event", "id": int(group.ids[0]), "key": group.key, "topic": group.topic,
		"text": group.text, "when": _when(now, int(group.tick)) + ((" · ver menos" if open else " · ver cada uma") if several else _source(int(group.ids[0])))})
	if not open:
		return
	for id in group.ids.slice(0, OPEN_SHOWN):
		var event: Dictionary = _events()[id]
		var count := Story.count_of(event)
		lines.append({"kind": "item", "id": int(id), "key": group.key, "topic": group.topic,
			"text": Story.text_of(registry, event) if count == 1 else Story.many_text(registry, event, count), "when": _when(now, int(event.tick)) + _source(int(id))})


## Como o personagem soube: "você viu", "Ana contou para você".
func _source(id: int) -> String:
	var source := String(Story.told(_events().get(id, {})).get("source", ""))
	return " · " + source if source != "" else ""


func _count_unseen() -> void:
	var known := {}
	for id in _order():
		known[id] = true
		if not _known.has(id) and not _body.visible and not Story.is_small(_events().get(id, {})):
			unseen += 1
	_known = known


## AD-197p: na 3ª e na 1ª pessoa a tela é da cena.
func _show() -> void:
	visible = not (app != null and app.player_mode) and (not _order().is_empty() or watch_button.button_pressed)


## AD-189: com o mundo rodando chega acontecimento a quase todo delta: as linhas são reaproveitadas e só muda o que mudou.
func _draw_rows() -> void:
	while _list.get_child_count() > lines.size():
		var extra := _list.get_child(_list.get_child_count() - 1)
		_list.remove_child(extra)
		extra.queue_free()
	while _list.get_child_count() < lines.size():
		_list.add_child(Row.new(_choose))
	for i in lines.size():
		var event: Dictionary = _events().get(lines[i].id, {})
		(_list.get_child(i) as Row).put(i, lines[i], date_of.call(int(event.tick)) if not event.is_empty() else "")
	_fit()


## A lista cresce com o que tem até a parte dela da tela; daí em diante rola.
func _fit() -> void:
	if _scroll != null:
		var limit := (get_viewport_rect().size.y if is_inside_tree() else 720.0) * HEIGHT_SHARE
		_scroll.custom_minimum_size.y = minf(_list.get_combined_minimum_size().y, limit)
	offset_top = offset_bottom # cresce para cima a partir do canto, e encolhe também


func _choose(index: int) -> void:
	if index >= lines.size():
		return
	var line: Dictionary = lines[index]
	match String(line.kind):
		"small":
			_small_open = not _small_open
			refresh()
		"group":
			if _open.has(line.key):
				_open.erase(line.key)
			else:
				_open[line.key] = true
			refresh()
		_:
			if is_players():
				app.goto_news(news.get(line.id, {}))
			else:
				event_chosen.emit(int(line.id))


func row(index: int) -> Row:
	return _list.get_child(index) as Row if index < _list.get_child_count() else null


func row_text(index: int) -> String:
	return row(index).button.text if index < _list.get_child_count() else ""


func row_when(index: int) -> String:
	return row(index).when.text if index < _list.get_child_count() else ""


## Uma linha: o ícone do assunto, a frase inteira (quebra, nunca corta) e, embaixo e apagada, a hora em palavras.
class Row extends HBoxContainer:
	var icon: TopicIcon
	var button: Button
	var when: Label
	var _pad: Control
	var _index := 0

	func _init(choose: Callable) -> void:
		_pad = Control.new()
		add_child(_pad)
		icon = TopicIcon.new()
		add_child(icon)
		var column := VBoxContainer.new()
		column.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		column.add_theme_constant_override("separation", 0)
		add_child(column)
		button = Button.new()
		button.flat = true
		button.alignment = HORIZONTAL_ALIGNMENT_LEFT
		button.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		for state in ["normal", "hover", "pressed", "focus"]:
			var box := StyleBoxFlat.new()
			box.bg_color = Color(1, 1, 1, 0.0 if state == "normal" else 0.08)
			box.set_corner_radius_all(4)
			box.content_margin_left = 4
			box.content_margin_right = 4
			button.add_theme_stylebox_override(state, box)
		button.pressed.connect(func(): choose.call(_index))
		column.add_child(button)
		when = Label.new()
		when.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		when.add_theme_font_size_override("font_size", 12)
		when.add_theme_color_override("font_color", Color(0.78, 0.82, 0.88))
		var margin := MarginContainer.new()
		margin.add_theme_constant_override("margin_left", 4)
		margin.add_child(when)
		column.add_child(margin)

	func put(index: int, line: Dictionary, date: String) -> void:
		_index = index
		icon.topic = line.topic
		icon.visible = line.kind != "small"
		_pad.visible = line.kind == "item"
		_pad.custom_minimum_size.x = 14
		if button.text != line.text:
			button.text = line.text
		var tip: String = ("" if line.kind == "small" else "%s · %s" % [TopicIcon.name_of(line.topic), date]) if date != "" else ""
		if button.tooltip_text != tip:
			button.tooltip_text = tip
		if when.text != line.when:
			when.text = line.when
		(when.get_parent() as Control).visible = line.when != ""
