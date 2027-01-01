extends Control
## #1534: a loja de roupas e o guarda-roupa de quem joga. As araras, os preços, o que está solto e os conjuntos vêm do motor na oferta `fashion`
## (`FashionShop.PanelFor`); aqui se olha, se prova no boneco (só na tela) e se pede o verbo que o motor ofereceu. Nada é decidido no cliente.

signal closed()
signal wanted(id: int, verb: String)

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Look := preload("res://Scenes/fashion_look.gd")
const Mirror := preload("res://Scenes/fashion_mirror.gd")

var is_open := false
var panel: Dictionary = {}
var store_id := 0
var mirror: TextureRect
var title: Label
var money: Label
var status: Label
var list: VBoxContainer
var _close_button: Button


func _init() -> void:
	visible = false
	mouse_filter = Control.MOUSE_FILTER_STOP
	var dim := ColorRect.new()
	dim.color = Color(0.02, 0.03, 0.05, 0.62)
	dim.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	add_child(dim)
	var box := Kit.screen(self, 980)
	box.add_theme_constant_override("separation", 10)
	var top := Kit.row(box)
	title = Kit.text("", top, 25, Color.WHITE)
	title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	title.autowrap_mode = TextServer.AUTOWRAP_OFF
	money = Kit.text("", top, 18, Kit.GOLD)
	money.autowrap_mode = TextServer.AUTOWRAP_OFF
	_close_button = Kit.button("Fechar (Esc)", top, close)
	var body := Kit.row(box, 18)
	body.size_flags_vertical = Control.SIZE_EXPAND_FILL
	var scroll := ScrollContainer.new()
	scroll.custom_minimum_size = Vector2(600, 460)
	scroll.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.follow_focus = true
	body.add_child(scroll)
	list = VBoxContainer.new()
	list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	list.add_theme_constant_override("separation", 6)
	scroll.add_child(list)
	mirror = Mirror.new()
	body.add_child(mirror)
	status = Kit.text("", box, 16)
	status.custom_minimum_size.y = 24
	status.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER


## A oferta `fashion` de um alcance lido; {} se não há loja nem guarda-roupa ao alcance.
static func offer_in(offers: Array) -> Dictionary:
	for offer in offers:
		if offer is Dictionary and String(offer.get("kind", "")) == "fashion" and offer.get("fashion") is Dictionary:
			return offer
	return {}


## Abre com a oferta do motor; `who` é o boneco do jogador no mundo, para o espelho (nulo: sem espelho).
func open(offer: Dictionary, who: Node3D = null) -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	is_open = true
	visible = true
	status.text = ""
	mirror.show_person(who)
	fill(offer)
	var first := Kit.first_focusable(list)
	(first if first != null else _close_button).grab_focus()


func fill(offer: Dictionary) -> void:
	store_id = int(offer.get("id", 0))
	panel = offer.get("fashion", {})
	title.text = "Guarda-roupa" if String(panel.get("place", "")) == "home" else String(panel.get("name", ""))
	money.text = "%d moedas" % int(panel.get("money", 0))
	for child in list.get_children():
		list.remove_child(child)
		child.queue_free()
	var racks: Array = _list("racks")
	if not racks.is_empty():
		_heading("Nas araras")
		for item in racks:
			_piece(item, "Comprar", int(item.get("price", 0)))
	var spare: Array = _list("spare")
	if not spare.is_empty():
		_heading("Suas peças soltas")
		for item in spare:
			_piece(item, "Vestir", -1)
	var outfits: Array = _list("outfits")
	if not outfits.is_empty() and String(panel.get("place", "")) == "home":
		_heading("Seus conjuntos")
		for outfit in outfits:
			_outfit(outfit)
	if list.get_child_count() == 0:
		Kit.text("As araras estão vazias. A loja repõe nos próximos dias.", list, 16)


func say(text: String, bad := false) -> void:
	status.text = text
	status.add_theme_color_override("font_color", Kit.ERROR if bad else Kit.OK)


func close() -> void:
	if not is_open:
		return
	is_open = false
	visible = false
	mirror.show_person(null)
	closed.emit()


func _list(key: String) -> Array:
	return panel.get(key) if panel.get(key) is Array else []


func _heading(text: String) -> void:
	Kit.text(text, list, 18, Kit.GOLD)


## Uma peça: a cor, o nome, o tamanho, o estado, o preço e o que dá para fazer. Passar por cima prova no espelho.
func _piece(item: Dictionary, act: String, price: int) -> void:
	var row := _row([item])
	var words := [String(item.get("name", "")), "tamanho %s" % String(item.get("size", ""))]
	if item.get("print") is String and PRINT_TEXT.has(String(item.print)):
		words.insert(1, PRINT_TEXT[String(item.print)])
	if int(item.get("condition", 100)) < 90:
		words.append("de segunda mão (%d%%)" % int(item.condition))
	_words(row, " · ".join(words))
	if price >= 0:
		var tag := Kit.text("%d moedas" % price, row, 16, Kit.GOLD if price <= int(panel.get("money", 0)) else Kit.ERROR)
		tag.autowrap_mode = TextServer.AUTOWRAP_OFF
	var button := _act(row, act, String(item.get("verb", "")), [item])
	button.disabled = price > int(panel.get("money", 0))
	if item.get("return") is String and String(item["return"]) != "":
		_act(row, "Devolver", String(item["return"]), [item])


const PRINT_TEXT := {"stripes": "listrada", "checks": "xadrez", "dots": "de bolinhas", "floral": "florida", "logo": "com estampa"}


func _outfit(outfit: Dictionary) -> void:
	var parts: Array = outfit.get("parts") if outfit.get("parts") is Array else []
	var row := _row(parts)
	var words := [", ".join(parts.map(func(p: Dictionary) -> String: return String(p.get("name", ""))))]
	if not bool(outfit.get("clean", true)):
		words.append("suja")
	_words(row, " · ".join(words))
	if bool(outfit.get("worn", false)):
		Kit.text("no corpo", row, 16, Kit.OK).autowrap_mode = TextServer.AUTOWRAP_OFF
	else:
		_act(row, "Vestir", String(outfit.get("verb", "")), parts, true)


func _row(parts: Array) -> HBoxContainer:
	var row := Kit.row(list, 8)
	for part in parts:
		var swatch := ColorRect.new()
		swatch.color = Look.ink(part)
		swatch.custom_minimum_size = Vector2(22 if parts.size() == 1 else 12, 28)
		swatch.size_flags_vertical = Control.SIZE_SHRINK_CENTER
		swatch.mouse_filter = Control.MOUSE_FILTER_IGNORE
		row.add_child(swatch)
	row.mouse_filter = Control.MOUSE_FILTER_PASS
	return row


func _words(row: HBoxContainer, text: String) -> void:
	var label := Kit.text(text, row, 16, Color.WHITE)
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	label.size_flags_vertical = Control.SIZE_SHRINK_CENTER


func _act(row: HBoxContainer, text: String, verb: String, parts: Array, whole := false) -> Button:
	var button := Kit.button(text, row, func() -> void: wanted.emit(store_id, verb))
	button.set_meta("verb", verb)
	var try_on := func() -> void: mirror.try_on(parts, whole)
	row.mouse_entered.connect(try_on)
	button.mouse_entered.connect(try_on)
	button.focus_entered.connect(try_on)
	return button


func _unhandled_input(event: InputEvent) -> void:
	if visible and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
