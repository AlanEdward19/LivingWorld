extends PanelContainer
## O que a cultura de um NPC sabe fazer e tem, e o que já perdeu (`GET /cultures/{id}/technologies`, #175). Sem nome (ADR-0013): cada
## peça aparece pelo número do design e pelo que faz; quem sabe, em quantas cidades e quantas peças existem são de agora.
const WorldTime := preload("res://Contract/world_time.gd")

signal closed()
signal warning(text: String)

const FUNCTIONS := {"crossing": "atravessar a água", "carry": "carregar coisas", "haul": "levar carga por terra", "air": "ir pelo ar", "signal": "avisar de longe"} ## o que a sonda diz que a peça faz

var api
var date_of: Callable = func(tick: int) -> String: return "tick %d" % tick
var culture_id := -1
var is_open := false
var technologies: Array = []
var rows: Array = [] ## [{title, detail, lost}]
var empty_text := ""
var _title: Label
var _empty: Label
var _list: VBoxContainer
var _request := 0


func _init() -> void:
	visible = false
	var box := VBoxContainer.new()
	add_child(box)
	var header := HBoxContainer.new()
	box.add_child(header)
	_title = Label.new()
	_title.text = "Tecnologias da cultura"
	_title.add_theme_font_size_override("font_size", 20)
	_title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	header.add_child(_title)
	var close_button := Button.new()
	close_button.text = "Fechar (Esc)"
	close_button.pressed.connect(func(): close())
	header.add_child(close_button)
	_empty = Label.new()
	_empty.modulate = Color(1, 1, 1, 0.8)
	_empty.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_empty.custom_minimum_size.x = 520
	box.add_child(_empty)
	var scroll := ScrollContainer.new()
	scroll.size_flags_vertical = Control.SIZE_EXPAND_FILL
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	box.add_child(scroll)
	_list = VBoxContainer.new()
	_list.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_list.add_theme_constant_override("separation", 10)
	scroll.add_child(_list)


func show_culture(id: int) -> void:
	culture_id = id
	is_open = true
	visible = true
	_clear()
	_request += 1
	var mine := _request
	var response: Dictionary = await api.technologies(id)
	if mine != _request or not is_open:
		return
	_render(response)


func close() -> void:
	if not is_open:
		return
	is_open = false
	visible = false
	_request += 1
	closed.emit()


func _clear() -> void:
	technologies = []
	rows = []
	empty_text = ""
	_empty.text = ""
	for child in _list.get_children():
		_list.remove_child(child)
		child.queue_free()


func _render(response: Dictionary) -> void:
	_clear()
	if response.status == 404:
		_say("Esta cultura não existe mais.")
		return
	if not response.ok:
		var why := "resposta fora do formato esperado" if response.status == 200 else "erro %d" % response.status
		_say("Não foi possível carregar (%s)." % why)
		warning.emit("Não foi possível carregar as tecnologias (%s)." % why)
		return
	technologies = response.body
	if technologies.is_empty():
		_say("Ninguém desta cultura inventou nem aprendeu a fazer nada ainda.")
		return
	for tech in technologies:
		_list.add_child(_tech_node(tech))


func _tech_node(tech: Dictionary) -> Control:
	var lost := bool(tech.lost)
	var box := VBoxContainer.new()
	var use: String = FUNCTIONS.get(String(tech.function), "")
	var title := "Peça de design %d%s" % [int(tech.designId), " · para " + use if use != "" else ""]
	if int(tech.parentId) > 0:
		title += " (a partir da %d)" % int(tech.parentId)
	var head := Label.new()
	head.text = title
	head.add_theme_color_override("font_color", Color("b8b8b8") if lost else Color("ffe9a6"))
	box.add_child(head)
	var since: String = date_of.call(WorldTime.hours_of(tech, "discoveredAtMs"))
	var detail: String
	if lost:
		detail = "De %s · perdida em %s: ninguém mais sabe fazer e não sobrou nenhuma" % [since, date_of.call(WorldTime.hours_of(tech, "lostAtMs"))]
	else:
		detail = "Desde %s · %s · %s · em %s%s" % [since, _count(int(tech.knowers), "pessoa sabe fazer", "pessoas sabem fazer"),
			_count(int(tech.items), "peça", "peças"), _count(int(tech.cities), "cidade", "cidades"), "" if bool(tech.works) else " · não funciona"]
	var info := Label.new()
	info.text = detail
	info.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	info.modulate = Color(1, 1, 1, 0.8)
	box.add_child(info)
	rows.append({"title": title, "detail": detail, "lost": lost})
	return box


static func _count(amount: int, one: String, many: String) -> String:
	return "%d %s" % [amount, one if amount == 1 else many]


func _say(text: String) -> void:
	empty_text = text
	_empty.text = text
