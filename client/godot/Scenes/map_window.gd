extends PanelContainer
## #1447: o mapa grande de quem joga (M, Y no controle): a parte conhecida da cidade, com a procura, o filtro, a lista de lugares com distância e rumo, e o
## destino, que passa a aparecer no minimapa. Os ajustes do minimapa também moram aqui. Só mostra o que o corpo conhece (`map_places.gd`).

const Places := preload("res://Scenes/map_places.gd")
const Tiles := preload("res://Scenes/map_tiles.gd")
const Overview := preload("res://Scenes/map_overview.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const Grid := preload("res://Scenes/grid.gd")
const Sign := preload("res://Scenes/map_sign.gd")
const Play := preload("res://Scenes/minimap_play.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const MARGIN := 40.0
const SIDE_W := 330.0
const ZOOMS: Array[float] = [0.25, 0.5, 1.0, 2.0, 4.0, 8.0] ## pixels por célula
const START_ZOOM := 3
const TILES_FROM := 2.0 ## daqui para longe, a cidade é uma imagem só
const NAMES_FROM := 2.0 ## deste tamanho em diante os nomes cabem ao lado das marcas
const PICK_PX := 14.0
const DRAG_PX := 4.0
const PAINT_US := 2000
const PICKED := Color("ffffff")
const FILTERS := [["", "Tudo"], ["mine", "Minha casa e trabalho"], ["meal", "Comer e beber"], ["bed", "Dormir"], ["trade", "Ofícios e vendas"]]

var map: Play
var is_open := false
var canvas := Control.new()
var places_list := ItemList.new()
var search := LineEdit.new()
var filter := OptionButton.new()
var chosen := Label.new()
var goal_button := Button.new()
var size_button := OptionButton.new()
var north_button := CheckButton.new()
var centre := Vector2.ZERO ## a célula no meio do mapa
var zoom := START_ZOOM
var all: Array = [] ## todas as marcas conhecidas
var shown: Array = [] ## as que passam pela procura e pelo filtro
var picked := {} ## a marca escolhida
var overview := Overview.new()
var _title: Label
var _press := Vector2.INF
var _dragged := false


func _init(p_map: Play) -> void:
	map = p_map
	visible = false
	overview.unknown = Play.UNKNOWN
	map.tiles.painted.connect(func():
		if is_open:
			canvas.queue_redraw())
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT, Control.PRESET_MODE_MINSIZE, int(MARGIN))
	var back := StyleBoxFlat.new()
	back.bg_color = Color(0.05, 0.06, 0.09, 0.97)
	back.set_corner_radius_all(12)
	back.set_content_margin_all(16)
	add_theme_stylebox_override("panel", back)
	var row := HBoxContainer.new()
	row.add_theme_constant_override("separation", 16)
	add_child(row)
	canvas.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	canvas.clip_contents = true
	canvas.texture_filter = CanvasItem.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS
	canvas.draw.connect(_draw_map)
	canvas.gui_input.connect(_on_map)
	row.add_child(canvas)
	var side := VBoxContainer.new()
	side.custom_minimum_size.x = SIDE_W
	side.add_theme_constant_override("separation", 8)
	row.add_child(side)
	_title = Kit.title("Mapa", 22, side, Kit.GOLD)
	_title.horizontal_alignment = HORIZONTAL_ALIGNMENT_LEFT
	search.placeholder_text = "Procurar um lugar"
	search.clear_button_enabled = true
	search.text_changed.connect(func(_text): refresh())
	side.add_child(search)
	for entry in FILTERS:
		filter.add_item(entry[1])
	filter.item_selected.connect(func(_index): refresh())
	side.add_child(filter)
	places_list.size_flags_vertical = Control.SIZE_EXPAND_FILL
	places_list.allow_search = false # as letras são da tecla do mapa, não da procura da lista
	places_list.item_selected.connect(func(index: int): pick(shown[index], true))
	side.add_child(places_list)
	chosen.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	side.add_child(chosen)
	goal_button.pressed.connect(toggle_goal)
	side.add_child(goal_button)
	var zooms := HBoxContainer.new()
	side.add_child(zooms)
	for entry in [["Aproximar", 1], ["Afastar", -1], ["Onde estou", 0]]:
		var button := Button.new()
		button.text = entry[0]
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
		button.pressed.connect(func(): zoom_by(entry[1]) if entry[1] != 0 else go_to(map.body))
		zooms.add_child(button)
	for text in ["Minimapa: perto", "Minimapa: médio", "Minimapa: longe", "Minimapa: escondido"]:
		size_button.add_item(text)
	size_button.item_selected.connect(map.set_level)
	side.add_child(size_button)
	north_button.text = "Norte sempre em cima no minimapa"
	north_button.toggled.connect(map.set_north)
	side.add_child(north_button)


func toggle() -> void:
	if is_open:
		close()
	elif map.app.store.kind == "City" and map.body.is_finite():
		open()
	else:
		map.app.toasts.push("Aqui não há mapa da cidade.")


func open() -> void:
	is_open = true
	_title.text = "Mapa de %s" % String(map.app.store.city.get("name", ""))
	size_button.select(map.level)
	north_button.set_pressed_no_signal(map.north_up)
	search.text = ""
	filter.select(0)
	picked = {}
	zoom = START_ZOOM
	centre = map.body
	map.places.learn(map.body, 0.0)
	all = map.places.marks(map.body, map.places.shops.keys())
	refresh()
	visible = true
	places_list.grab_focus()


func close() -> void:
	is_open = false
	visible = false
	map.tiles.forget_wanted()
	overview.drop()
	map.ground.queue_redraw()


func _process(_delta: float) -> void:
	if not is_open:
		return
	var started := Time.get_ticks_usec()
	if ZOOMS[zoom] < TILES_FROM:
		if overview.texture == null and not overview.working():
			overview.store = map.app.store
			overview.start(map.tiles.city_area(), map.places.knows_block)
		if overview.step(PAINT_US):
			canvas.queue_redraw()
	elif map.tiles.waiting():
		map.tiles.step(PAINT_US)
	FrameCost.add("mapwindow.step", started)


## A procura olha o nome como está na tela (no idioma do jogador), sem ligar para maiúscula nem acento.
static func plain(text: String) -> String:
	var out := text.to_lower()
	for pair in [["áàâãä", "a"], ["éèêë", "e"], ["íìîï", "i"], ["óòôõö", "o"], ["úùûü", "u"], ["ç", "c"], ["ñ", "n"]]:
		for letter in String(pair[0]):
			out = out.replace(letter, pair[1])
	return out


func refresh() -> void:
	var kind := String(FILTERS[maxi(filter.selected, 0)][0])
	var words := plain(search.text.strip_edges())
	shown = all.filter(func(mark: Dictionary) -> bool:
		return (kind == "" or mark.kind == kind or kind == "mine" and mark.kind in ["home", "work"]) and (words == "" or plain(tr(String(mark.name))).contains(words)))
	places_list.clear()
	for mark in shown:
		places_list.add_item("%s%s · %s" % [tr(String(mark.name)), " " + tr("(fechado)") if mark.closed else "", tr(Places.distance_text(mark.meters))])
		places_list.set_item_auto_translate_mode(places_list.item_count - 1, Node.AUTO_TRANSLATE_MODE_DISABLED)
	if shown.is_empty():
		places_list.add_item("Nada que você conheça com esse nome." if words != "" else "Você ainda não conhece lugares assim.", null, false)
	_say()


func pick(mark: Dictionary, centred := false) -> void:
	picked = mark
	if centred:
		go_to(mark.at)
	var index := shown.find(mark)
	if index >= 0:
		places_list.select(index)
		places_list.ensure_current_is_visible()
	_say()


func _say() -> void:
	goal_button.disabled = picked.is_empty() and map.goal.is_empty()
	goal_button.text = "Tirar o destino" if _is_goal() or picked.is_empty() and not map.goal.is_empty() else "Marcar como destino"
	if picked.is_empty():
		chosen.text = "Escolha um lugar na lista ou no mapa."
	else:
		chosen.text = "%s\n%s em linha reta, %s" % [picked.name, Places.distance_text(picked.meters), Places.way_text(map.body, picked.at)]
	canvas.queue_redraw()


func _is_goal() -> bool:
	return not picked.is_empty() and not map.goal.is_empty() and map.goal.at == picked.at


func toggle_goal() -> void:
	map.set_goal({} if _is_goal() or picked.is_empty() else {"name": picked.name, "at": picked.at})
	_say()


func go_to(cell: Vector2) -> void:
	centre = cell
	canvas.queue_redraw()


func zoom_by(steps: int, around := Vector2.INF) -> void:
	var held := to_cell(around) if around.is_finite() else centre
	zoom = clampi(zoom + steps, 0, ZOOMS.size() - 1)
	if around.is_finite():
		centre += held - to_cell(around) # o ponto sob o cursor fica sob o cursor
	canvas.queue_redraw()


func to_cell(at: Vector2) -> Vector2:
	return centre + (at - canvas.size / 2.0) / ZOOMS[zoom]


func to_map(cell: Vector2) -> Vector2:
	return canvas.size / 2.0 + (cell - centre) * ZOOMS[zoom]


func _on_map(event: InputEvent) -> void:
	if event is InputEventMouseButton:
		if event.button_index == MOUSE_BUTTON_WHEEL_UP and event.pressed:
			zoom_by(1, event.position)
		elif event.button_index == MOUSE_BUTTON_WHEEL_DOWN and event.pressed:
			zoom_by(-1, event.position)
		elif event.button_index == MOUSE_BUTTON_LEFT:
			if event.pressed:
				_press = event.position
				_dragged = false
			elif _press.is_finite():
				_press = Vector2.INF
				if not _dragged:
					pick_at(event.position)
		canvas.accept_event()
	elif event is InputEventMouseMotion and _press.is_finite():
		_dragged = _dragged or event.position.distance_to(_press) > DRAG_PX
		if _dragged:
			go_to(centre - event.relative / ZOOMS[zoom])


## O lugar sob o clique, ou o próprio ponto, se é chão que ele conhece.
func pick_at(at: Vector2) -> void:
	var best := {}
	for mark in shown:
		var far := to_map(mark.at).distance_to(at)
		if far <= PICK_PX and (best.is_empty() or far < to_map(best.at).distance_to(at)):
			best = mark
	if best.is_empty() and map.places.knows_block(Tiles.block_at(to_cell(at))):
		var cell := to_cell(at)
		best = {"kind": "goal", "name": "Ponto no mapa", "at": cell, "meters": Places.meters(map.body, cell), "closed": false, "id": -1}
	if not best.is_empty():
		pick(best)


func _draw_map() -> void:
	if not is_open:
		return
	var started := Time.get_ticks_usec()
	canvas.draw_rect(Rect2(Vector2.ZERO, canvas.size), Play.UNKNOWN)
	var px := ZOOMS[zoom]
	canvas.draw_set_transform(canvas.size / 2.0 - centre * px, 0.0, Vector2.ONE * px)
	if px >= TILES_FROM:
		var seen := Rect2(to_cell(Vector2.ZERO), canvas.size / px).intersection(Rect2(map.tiles.city_area()))
		if seen.has_area():
			map.tiles.draw_on(canvas, seen, map.places.knows_block, px)
	else:
		map.tiles.forget_wanted()
		if overview.texture != null:
			canvas.draw_texture_rect(overview.texture, Rect2(Vector2(overview.area.position), Vector2(overview.texture.get_size()) * overview.per_px), false)
	canvas.draw_set_transform(Vector2.ZERO)
	var font := get_theme_default_font()
	var inside := Rect2(Vector2.ZERO, canvas.size).grow(Sign.R)
	var taken: Array[Rect2] = []
	var drawn: Array = shown.duplicate()
	if not map.goal.is_empty():
		drawn.push_front({"kind": "goal", "name": map.goal.name, "at": map.goal.at, "closed": false})
	for mark in drawn: # do mais perto ao mais longe: quem chega primeiro fica com o lugar
		var at := to_map(mark.at)
		var box := Rect2(at - Vector2.ONE * Sign.R, Vector2.ONE * Sign.R * 2.0)
		if not inside.has_point(at) or taken.any(func(other: Rect2) -> bool: return other.intersects(box)):
			continue
		Sign.draw_mark(canvas, at, mark, font)
		taken.append(box)
		if px < NAMES_FROM:
			continue
		var text := Sign.fit(tr(String(mark.name)), font, 170.0, 13)
		var name_box := Rect2(at + Vector2(Sign.R + 4.0, -9.0), Vector2(font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, 13).x, 18.0))
		if not taken.any(func(other: Rect2) -> bool: return other.intersects(name_box)):
			taken.append(name_box)
			var from := name_box.position + Vector2(0, 14)
			canvas.draw_string_outline(font, from, text, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, 4, Color(0, 0, 0, 0.9))
			canvas.draw_string(font, from, text, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, Color.WHITE)
	if not picked.is_empty():
		canvas.draw_arc(to_map(picked.at), Sign.R + 5.0, 0.0, TAU, 32, PICKED, 2.0, true)
	Sign.draw_arrow(canvas, to_map(map.body), PI / 2.0 - map.heading, Color.WHITE, 11.0)
	canvas.draw_string_outline(font, Vector2(canvas.size.x / 2.0 - 5.0, 20), tr("N"), HORIZONTAL_ALIGNMENT_LEFT, -1, 16, 4, Color(0, 0, 0, 0.9))
	canvas.draw_string(font, Vector2(canvas.size.x / 2.0 - 5.0, 20), tr("N"), HORIZONTAL_ALIGNMENT_LEFT, -1, 16, Color.WHITE)
	FrameCost.add("mapwindow.draw", started)
