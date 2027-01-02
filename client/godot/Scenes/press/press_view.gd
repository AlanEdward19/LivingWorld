extends PanelContainer
## #1566: o jornal do mundo. Só desenha o que o motor diz (`GET /players/{id}/press`), no meio em que a pessoa pode ler agora (papel, TV, computador,
## celular, arauto, mural), e devolve o verbo (`interact {kind:"press"}`). Fechado, não pergunta nem desenha nada.

const Lang := preload("res://lang/lang.gd")
const Moving := preload("res://Scenes/pictures/moving_pictures.gd")
const SIZE := Vector2(720, 660)
const CHANNELS := {"paper": "No papel", "tv": "Na televisão", "computer": "No computador", "phone": "No celular", "crier": "Pelo arauto", "board": "No mural"}
const VERBS := {"pay": "Pagar", "refuse": "Recusar", "report": "Denunciar", "confront": "Confrontar", "confess": "Contar à família e recusar",
	"publish": "Publicar", "guard": "Guardar o segredo", "blackmail": "Cobrar para calar", "sale": "Vender a informação"}
## Fundo, letra e letra de apoio de cada meio: o papel é claro, a tela é escura, o mural é de madeira.
const LOOKS := {"paper": [Color("efe6d2"), Color("221c14"), Color("5c5142")], "screen": [Color("0f1a2b"), Color("f1f5fb"), Color("a9bddb")], "board": [Color("4a3524"), Color("f6ead2"), Color("d8c19c")]}
const LACKS := [Color("c2452d"), Color("7a1206"), Color("ffb39e")] ## o aviso da chantagem: vale o que mais se lê nesta página
const SERIFS := ["Georgia", "Times New Roman", "Noto Serif", "Liberation Serif", "DejaVu Serif", "serif"]

signal warning(text: String)

var api
var player_of: Callable
var date_of := func(_ms: float) -> String: return ""
var is_open := false
var known_for := "" ## o jogador de quem o motor já disse se há jornal
var exists := false
var data: Dictionary = {}
var outlet_id := ""
var channel := ""
var number := -1 ## a edição à vista; -1 = a mais nova
var note := ""
var busy := false
var _told := {} ## as edições que o motor já sabe que foram lidas
var _list: VBoxContainer
var _tabs: HFlowContainer
var _ways: HBoxContainer
var _head: Label
var _motto: Label
var _rule: VBoxContainer
var _back: StyleBoxFlat


func _init() -> void:
	name = "Press"
	visible = false
	custom_minimum_size = SIZE
	set_anchors_preset(Control.PRESET_CENTER)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	grow_vertical = Control.GROW_DIRECTION_BOTH
	_back = StyleBoxFlat.new()
	_back.set_corner_radius_all(6)
	_back.set_content_margin_all(18)
	_back.shadow_size = 12
	_back.shadow_color = Color(0, 0, 0, 0.45)
	add_theme_stylebox_override("panel", _back)
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 8)
	add_child(box)
	var top := HBoxContainer.new()
	box.add_child(top)
	_tabs = HFlowContainer.new() # muitos jornais: as abas quebram a linha, e a página não alarga
	_tabs.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	top.add_child(_tabs)
	var shut := _button("Fechar", func(): close())
	shut.name = "close"
	shut.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	top.add_child(shut)
	_head = _label("", 34)
	_head.name = "head"
	_head.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(_head)
	_motto = _label("", 14)
	_motto.name = "motto"
	_motto.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	box.add_child(_motto)
	_rule = VBoxContainer.new()
	_rule.name = "rule"
	_rule.add_theme_constant_override("separation", 3)
	box.add_child(_rule)
	_ways = HBoxContainer.new()
	box.add_child(_ways)
	var scroll := ScrollContainer.new()
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	box.add_child(scroll)
	_list = VBoxContainer.new()
	_list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_list.add_theme_constant_override("separation", 8)
	scroll.add_child(_list)


func _notification(what: int) -> void:
	if what == NOTIFICATION_TRANSLATION_CHANGED and is_open: # a matéria vem nas duas línguas: trocar o idioma troca o texto
		_draw_page()


func toggle() -> void:
	if is_open:
		close()
	else:
		open()


func open() -> bool:
	if busy:
		return false
	note = ""
	number = -1
	if not await _read():
		return false
	if _lacks_photo() and Moving.refresh.is_valid():
		busy = true
		await Moving.refresh.call() # a edição acabou de sair, e quem aparece nela ainda não veio
		busy = false
	is_open = true
	visible = true
	_draw_page()
	return true


func _lacks_photo() -> bool:
	for of: Dictionary in data.outlets:
		for edition: Dictionary in of.editions:
			for article: Dictionary in edition.articles:
				if article.get("photo") != null and not Moving.people.has(int(article.photo)):
					return true
	return false


func close() -> void:
	is_open = false
	visible = false


## Pergunta ao motor, sem aviso na tela, se há jornal para quem se conduz agora: é o que mostra ou esconde o botão.
func ask() -> void:
	if not busy:
		await _read(true)


func forget() -> void:
	busy = false # trocou de mundo: a pergunta pendente era do outro
	known_for = ""
	exists = false


func _read(quiet := false) -> bool:
	busy = true
	var player: String = player_of.call()
	var reply: Dictionary = await api.player_press(player)
	busy = false
	var ok: bool = int(reply.status) == 200 and reply.body is Dictionary and reply.body.get("outlets") is Array and reply.body.get("deals") is Array
	if int(reply.status) in [200, 404]:
		known_for = player
		exists = ok and not (reply.body.outlets.is_empty() and reply.body.deals.is_empty())
	if not ok:
		if not quiet:
			warning.emit("Não há jornal para ler agora.")
		return false
	data = reply.body
	return true


func act(verb: String, id: int) -> void:
	if busy:
		return
	busy = true
	var reply: Dictionary = await api.player_interact(player_of.call(), "press", id, verb)
	busy = false
	var done := int(reply.status) == 200
	if done:
		await _read()
	note = "" if done and verb.begins_with("read:") else String(reply.body.get("note", "")) if done and reply.body is Dictionary else _why(reply)
	if is_open:
		_draw_page()


func outlet() -> Dictionary:
	var all: Array = data.get("outlets", [])
	for one in all:
		if one.id == outlet_id:
			return one
	for one in all: # o primeiro que dá para ler
		if not one.channels.is_empty():
			return one
	return {} if all.is_empty() else all[0]


## A edição à vista e a posição dela na lista (da mais nova à mais velha).
func edition(of: Dictionary) -> int:
	var all: Array = of.get("editions", [])
	for i in all.size():
		if int(all[i].no) == number:
			return i
	return -1 if all.is_empty() else 0


# --- a página --------------------------------------------------------------------------------------------------------------------------------------

func _draw_page() -> void:
	var of := outlet()
	var ways: Array = of.get("channels", [])
	if not channel in ways:
		channel = "" if ways.is_empty() else String(ways[0])
	_masthead(of)
	for box in [_tabs, _ways, _list, _rule]:
		for child in box.get_children():
			box.remove_child(child)
			child.queue_free()
	_draw_rule()
	for one in data.get("outlets", []):
		var tab := _button(String(one.name), func(): _turn(String(one.id), -1))
		tab.name = "outlet_" + String(one.id)
		tab.toggle_mode = true
		tab.button_pressed = one.id == of.get("id")
		_tabs.add_child(tab)
	for way in ways:
		var pick := _button(CHANNELS.get(way, way), func():
			channel = way
			_draw_page())
		pick.name = "way_" + String(way)
		pick.toggle_mode = true
		pick.button_pressed = way == channel
		_ways.add_child(pick)
	if note != "":
		_list.add_child(_ink(_label(note, 16), 2))
	for deal in data.get("deals", []):
		_deal(deal)
	if of.is_empty():
		return
	if ways.is_empty():
		_list.add_child(_ink(_label("Daqui não dá para ler este jornal. O de papel se compra na cidade dele; a televisão e o computador ficam em casa.", 16), 2))
		return
	var at := edition(of)
	if at < 0:
		_list.add_child(_ink(_label("Ainda não saiu nenhuma edição.", 16), 2))
		return
	_edition(of, at)


## O alto da página: cada jornal com o nome, a letra e o lema dele.
func _masthead(of: Dictionary) -> void:
	_back.bg_color = _look()[0]
	_head.text = String(of.get("name", ""))
	_face(_ink(_head, 1))
	_head.add_theme_font_size_override("font_size", 40 if _own().get("heavy", false) else 34)
	if _page() != null:
		_head.add_theme_color_override("font_color", Color(String(_page().name)))
	_motto.text = _said(_own(), "motto")
	_motto.visible = _motto.text != ""
	_ink(_motto, 2)


func _draw_rule() -> void:
	_rule.visible = _page() != null
	if not _rule.visible:
		return
	for height in {"thick": [7], "double": [4, 1]}.get(String(_own().get("rule", "")), [1]):
		var line := ColorRect.new()
		line.color = Color(String(_page().name))
		line.custom_minimum_size = Vector2(0, height)
		_rule.add_child(line)


func _edition(of: Dictionary, at: int) -> void:
	var page: Dictionary = of.editions[at]
	var row := HBoxContainer.new()
	_list.add_child(row)
	var older := _button("‹ Anterior", func(): _turn(String(of.id), int(of.editions[at + 1].no)))
	older.name = "older"
	older.disabled = at + 1 >= of.editions.size()
	row.add_child(older)
	var when := _ink(_label("%s  ·  nº %d  ·  %s" % [String(of.city), int(page.no), date_of.call(float(page.ms))], 14), 2)
	when.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	when.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	row.add_child(when)
	var newer := _button("Seguinte ›", func(): _turn(String(of.id), int(of.editions[at - 1].no)))
	newer.name = "newer"
	newer.disabled = at == 0
	row.add_child(newer)
	_list.add_child(HSeparator.new())
	for article in page.articles:
		var cover := bool(article.cover)
		var title := _ink(_label(_said(article, "title"), 30 if cover else 19), 1)
		_face(title)
		title.name = "title_%d" % int(article.id)
		_list.add_child(title)
		if article.get("body") == null:
			continue
		if article.get("byline") != null:
			_list.add_child(_ink(_label("Por %s" % String(article.byline), 13), 2))
		var body := _ink(_label(_said(article, "body"), 17 if cover else 15), 1)
		if article.get("photo") != null and Moving.people.has(int(article.photo)):
			_list.add_child(_illustrated(int(article.photo), body, Vector2(168, 210) if cover else Vector2(96, 120)))
		else:
			_list.add_child(body)
		if cover:
			_list.add_child(HSeparator.new())
	if not bool(page.read):
		var buy := _button("Comprar por %d moedas" % int(of.price), func(): act("read:" + String(of.id), int(page.no)))
		buy.name = "buy"
		_list.add_child(buy)
	else:
		_seen(String(of.id), int(page.no))


## No jornal do povo escondido a foto se mexe: a pessoa da matéria ao lado do texto.
func _illustrated(who: int, body: Label, size: Vector2) -> HBoxContainer:
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 14)
	var photo := ColorRect.new()
	photo.name = "photo_%d" % who
	photo.custom_minimum_size = size
	photo.size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	photo.material = Moving.material({"who": who, "masked": false}, false, true)
	row.add_child(photo)
	body.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	row.add_child(body)
	return row


## A chantagem recebida, ou o segredo que a repórter descobriu: cada saída é um botão, e quem diz quais existem é o motor.
func _deal(deal: Dictionary) -> void:
	var text := "%s sabe quem você é e quer %d moedas para calar. Responda até %s." % [deal.who, int(deal.amount), date_of.call(float(deal.dueMs))] if bool(deal.victim) \
		else "Você descobriu quem é %s: %s. O que faz com isso?" % [deal.persona, deal.who]
	var label := _label(text, 17)
	label.add_theme_color_override("font_color", _warning())
	_list.add_child(label)
	var row := HFlowContainer.new()
	_list.add_child(row)
	for verb in deal.verbs:
		var button := _button(VERBS.get(verb, verb), func(): act(String(verb), int(deal.id)))
		button.name = "deal_" + String(verb)
		button.focus_mode = Control.FOCUS_ALL # quem joga no controle também responde
		row.add_child(button)
		if row.get_child_count() == 1 and get_viewport() != null and get_viewport().gui_get_focus_owner() == null:
			button.grab_focus.call_deferred()
	_list.add_child(HSeparator.new())


## Ler de graça (TV, celular, mural) também é ler: o motor fica sabendo uma vez por edição, e quem se joga passa a saber da notícia.
func _seen(id: String, no: int) -> void:
	var mark := "%s:%s:%d" % [known_for, id, no]
	if _told.has(mark):
		return
	_told[mark] = true
	var reply: Dictionary = await api.player_interact(player_of.call(), "press", no, "read:" + id)
	if int(reply.status) != 200: # não chegou ao motor: tenta de novo quando a página voltar à tela
		_told.erase(mark)


func _turn(id: String, no: int) -> void:
	outlet_id = id
	number = no
	note = ""
	_draw_page()


## A cara própria deste jornal (dado do mundo); vazia = a página comum do meio.
func _own() -> Dictionary:
	var own: Variant = outlet().get("look")
	return own if own is Dictionary else {}


func _page() -> Variant:
	return _own().get("screen" if channel in ["tv", "computer", "phone"] else "paper") if not channel in ["board", "crier"] else null


func _warning() -> Color:
	var back: Color = _look()[0]
	var best: Color = LACKS[0]
	for one: Color in LACKS:
		if contrast(one, back) > contrast(best, back):
			best = one
	return best


static func contrast(a: Color, b: Color) -> float:
	var one := a.srgb_to_linear().get_luminance() + 0.05
	var two := b.srgb_to_linear().get_luminance() + 0.05
	return maxf(one, two) / minf(one, two)


## A letra do nome e das manchetes.
func _face(label: Label) -> Label:
	var heavy := bool(_own().get("heavy", false))
	if not bool(_own().get("serif", false)) and not heavy:
		label.remove_theme_font_override("font")
		return label
	var font := SystemFont.new()
	font.font_names = PackedStringArray(SERIFS if bool(_own().get("serif", false)) else ["Arial", "Liberation Sans", "sans-serif"])
	font.font_weight = 800 if heavy else 400
	label.add_theme_font_override("font", font)
	return label


func _look() -> Array:
	if _page() != null:
		var back := Color(String(_page().back))
		var ink := Color(String(_page().ink))
		return [back, ink, ink.lerp(back, 0.15)]
	return LOOKS["screen" if channel in ["tv", "computer", "phone"] else "board" if channel in ["board", "crier"] else "paper"]


func _ink(label: Label, tone: int) -> Label:
	label.add_theme_color_override("font_color", _look()[tone])
	return label


## O texto já vem do motor nas duas línguas: o inglês vai marcado, para o tradutor não mexer nele.
static func _said(article: Dictionary, key: String) -> String:
	return String(article.get(key, "")) if Lang.current == Lang.PT else Lang.speech(String(article.get(key + "En", article.get(key, ""))))


static func _why(reply: Dictionary) -> String:
	var body: Variant = reply.get("body")
	var text := String(body.get("error", "")) if body is Dictionary else ""
	text = text.get_slice(" press: ", 1) if text.contains(" press: ") else text
	return "Não deu certo." if text == "" else text[0].to_upper() + text.substr(1)


static func _label(text: String, size: int) -> Label:
	var label := Label.new()
	label.text = text
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.add_theme_font_size_override("font_size", size)
	return label


static func _button(text: String, pressed: Callable) -> Button:
	var button := Button.new()
	button.text = text
	button.focus_mode = Control.FOCUS_NONE
	button.pressed.connect(pressed)
	return button
