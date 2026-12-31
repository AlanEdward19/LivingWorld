extends Control
## #689: o que se lê sobre o cosmos: nomes no lugar certo (sem um em cima do outro), a escada de escalas à direita e a ficha do clique.

const Scale := preload("res://Scenes/cosmos/cosmos_scale.gd")
const Names := preload("res://Scenes/cosmos/cosmos_names.gd")
const Text := preload("res://Scenes/cosmos/cosmos_text.gd")
const Card := preload("res://Scenes/cosmos/cosmos_card.gd")
const Orders := preload("res://Scenes/cosmos/cosmos_orders.gd")
const Voyage := preload("res://Scenes/cosmos/cosmos_voyage.gd")
const HINT := "Roda: aproximar e afastar  ·  Arrastar: girar  ·  Clique: dados e viagem  ·  Esc: voltar"
const MAX_LABELS := 26
const CROWD_PX := 20.0
const PLACE_H := 32.0
const PATH_SIZE := 15
const WAY_S := 0.5 ## um nome pode chegar depois: os textos se conferem também de tempo em tempo
const JOIN := "  ›  "
const MARGIN := Vector2(110.0, 210.0) ## a seta para onde se está fica fora do título, da ficha e da escada
const ORDERS_END := 24.0 ## o que sobra embaixo do painel de quem administra

var view
var card
var orders: Orders = null ## #1181: só para quem administra
var _oversee: Button = null
var labels: Array = [] ## [{text, at, strong}] do último quadro (testes leem)
var _ladder: VBoxContainer
var _rungs: Array = []
var _title: Label
var _measure: Label
var _hint: Label
var here_button: Button ## #1376: sempre à vista longe do mapa: volta para onde o personagem está
var house_button: Button ## e a casa dele, se fica em outro corpo
var marker_box := Rect2() ## o nome na borda da tela que aponta para onde se está; sem área = não há
var _marker := {}
var _arrow: Control ## o desenho dela, num nó próprio: anda sem se redesenhar
var _drawn: Array = [] ## como foi desenhada: [nome, direção, sob o ponteiro]
var _path: RichTextLabel
var _path_text := ""
var _way_key: Array = [] ## de que foram feitos os textos do caminho e do botão: iguais, não se refazem a cada quadro
var _way_age := -INF
var _called := "" ## o nome de onde se está
var _called_wide := 0.0
var _age := 0.0
var _saying := 0.0 ## segundos que o aviso ainda fica


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	if view.host.ui_theme() != null:
		theme = view.host.ui_theme()
	_title = _label(24, Color(0.96, 0.97, 1.0))
	_measure = _label(15, Color(0.72, 0.80, 0.95))
	_hint = _label(14, Color(0.72, 0.80, 0.95))
	_hint.text = HINT
	_path = RichTextLabel.new()
	_path.bbcode_enabled = true
	_path.fit_content = true
	_path.scroll_active = false
	_path.autowrap_mode = TextServer.AUTOWRAP_OFF
	_path.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_path.add_theme_font_size_override("normal_font_size", PATH_SIZE)
	_path.add_theme_color_override("font_outline_color", Color(0.0, 0.01, 0.04, 0.85))
	_path.add_theme_constant_override("outline_size", 6)
	add_child(_path)
	_arrow = Control.new()
	_arrow.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_arrow.draw.connect(_draw_marker)
	add_child(_arrow)
	here_button = _place_button(func() -> void: view.go_here())
	house_button = _place_button(func() -> void: view.go_place(view.house()))
	_ladder = VBoxContainer.new()
	_ladder.add_theme_constant_override("separation", 4)
	add_child(_ladder)
	for i in range(Scale.RUNGS.size() - 1, -1, -1): # do mais longe, em cima, à casa
		var rung: Array = Scale.RUNGS[i]
		var button := Button.new()
		button.text = rung[0]
		button.focus_mode = Control.FOCUS_NONE
		button.toggle_mode = true
		button.custom_minimum_size = Vector2(108, 30)
		button.pressed.connect(func() -> void: view.go_level(rung[1]))
		_ladder.add_child(button)
		_rungs.append(button)
	card = Card.new()
	card.view = view
	add_child(card)


## Abre e fecha o painel de administrador; fechado, a vista volta a mostrar só o que se vê daqui.
func oversee(on: bool) -> void:
	if on and orders == null:
		orders = Orders.new()
		orders.view = view
		add_child(orders)
	_oversee.set_pressed_no_signal(on)
	orders.visible = on
	view.release_craft()
	card.hide_card()
	view.data.oversee(on)
	orders.fill()


## O botão de quem administra existe enquanto há uma viagem; com a última, ele e o painel somem.
func _offer_orders(some: bool) -> void:
	if some and _oversee == null:
		_oversee = Button.new()
		_oversee.text = "Viagens (admin)"
		_oversee.tooltip_text = "Mostra o que ninguém deste mundo sabe: quem vem, de onde e com que chance"
		_oversee.toggle_mode = true
		_oversee.focus_mode = Control.FOCUS_NONE
		_oversee.toggled.connect(oversee)
		add_child(_oversee)
	elif not some and _oversee != null:
		_oversee.queue_free()
		_oversee = null
		if orders != null:
			orders.queue_free()
			orders = null


## Chegou outra leitura das naves.
func crafts_changed() -> void:
	_offer_orders(view.data.underway > 0)
	if orders != null and orders.visible:
		orders.fill()
	if card.shown.get("kind", "") == "craft":
		if view.craft_of(card.shown.id).is_empty():
			card.hide_card()
		else:
			card.show_for(card.shown)


func _place_button(action: Callable) -> Button:
	var button := Button.new()
	button.focus_mode = Control.FOCUS_NONE
	button.custom_minimum_size.y = PLACE_H
	button.pressed.connect(action)
	add_child(button)
	return button


## O caminho, o botão de volta e a seta na borda.
func _show_way(u: float, top: float) -> void:
	var rung := Scale.rung(u)
	var place: Dictionary = view.here()
	var living: Dictionary = view.house()
	var key := [view.model.universe_id, view.model.system_id, view.model.body_id, rung, size.x, view.host.has_character(), place, living]
	if key != _way_key or _age - _way_age > WAY_S:
		_way_key = key
		_way_age = _age
		_write_way(rung, place, living)
	_path.position = Vector2(_side() + 24.0, top + 54.0)
	here_button.visible = rung > 0 or not view.at_place(place)
	here_button.position = Vector2(_side() + 24.0, top + 82.0)
	house_button.visible = here_button.visible and living != place
	house_button.position = here_button.position + Vector2(here_button.size.x + 8.0, 0.0)
	card.position = Vector2(_side() + 24.0, top + (82.0 + PLACE_H + 8.0 if here_button.visible else 82.0))
	_marker = view.pointer_here(_marker_room())
	marker_box = Rect2()
	if not _marker.is_empty():
		_marker["text"] = _called
		marker_box = Rect2(_marker.at - Vector2(_called_wide, 30.0) * 0.5, Vector2(_called_wide, 30.0))
		_arrow.position = marker_box.position
		var look := [_called, _marker.way.snapped(Vector2(0.01, 0.01)), view.hovered.get("kind", "") == "here"]
		if look != _drawn:
			_drawn = look
			_arrow.queue_redraw()
	_arrow.visible = not _marker.is_empty()


func _write_way(rung: int, place: Dictionary, living: Dictionary) -> void:
	var text := ""
	var font := get_theme_default_font()
	for step in fit_path(view.path(), rung, size.x - _side() * 2.0 - 48.0, func(t: String) -> float: return font.get_string_size(tr(t), HORIZONTAL_ALIGNMENT_LEFT, -1, PATH_SIZE).x):
		var name: String = step[0].replace("[", "[lb]")
		text += (JOIN if text != "" else "") + ("[color=#ffe0a0]%s[/color]" if step[1] == rung else "[color=#a9b8d6]%s[/color]") % name
	if text != _path_text:
		_path_text = text
		_path.text = text
	_called = view.place_called(place)
	_called_wide = font.get_string_size(tr(_called), HORIZONTAL_ALIGNMENT_LEFT, -1, 15).x + 44.0
	var label := ("Onde estou (%s)" if view.host.has_character() else "Voltar para %s") % _called
	if here_button.text != label:
		here_button.text = label
		here_button.reset_size()
	if living != place:
		house_button.text = "Casa (%s)" % view.place_called(living)


## O caminho que cabe em `room` pixels: saem primeiro as pontas mais longe do lugar de agora, com "…" no lugar delas.
static func fit_path(steps: Array, rung: int, room: float, wide: Callable) -> Array:
	var now := 0
	for i in steps.size():
		if steps[i][1] == rung:
			now = i
	var first := 0
	var last := steps.size() - 1
	while true:
		var out := steps.slice(first, last + 1)
		if first > 0:
			out.push_front(["…", -1])
		if last < steps.size() - 1:
			out.append(["…", -1])
		if first == last or wide.call(JOIN.join(out.map(func(step: Array) -> String: return step[0]))) <= room:
			return out
		if last - now >= now - first:
			last -= 1
		else:
			first += 1
	return []


## #1442: no ultrawide os textos e botões ficam na área central, como no resto do jogo.
func _side() -> float:
	return preload("res://Scenes/menu/menu_kit.gd").side_room(size)


## Onde a seta pode ficar: fora do título, da escada e da ficha aberta.
func _marker_room() -> Rect2:
	var left: float = card.position.x + card.size.x + MARGIN.x if card.visible else _side() + MARGIN.x
	return Rect2(left, MARGIN.y, maxf(size.x - _side() - left - 170.0 - 70.0, 1.0), maxf(size.y - MARGIN.y - 70.0, 1.0))


func _draw_marker() -> void:
	if _marker.is_empty():
		return
	var hot: bool = _drawn[2]
	var tint := Color(1.0, 0.86, 0.5)
	var box := Rect2(Vector2.ZERO, marker_box.size)
	_arrow.draw_rect(box, Color(0.05, 0.08, 0.16, 0.92 if hot else 0.72))
	_arrow.draw_rect(box, Color(tint, 1.0 if hot else 0.6), false, 1.5)
	var tip := Vector2(17.0, 15.0)
	var way: Vector2 = _marker.way
	if way == Vector2.ZERO:
		_arrow.draw_circle(tip, 5.0, tint)
	else:
		var side := way.orthogonal() * 5.5
		_arrow.draw_colored_polygon(PackedVector2Array([tip + way * 11.0, tip - way * 8.0 + side, tip - way * 4.0, tip - way * 8.0 - side]), tint)
	_arrow.draw_string(get_theme_default_font(), Vector2(33.0, 20.0), tr(_marker.text), HORIZONTAL_ALIGNMENT_LEFT, -1, 15, Color.WHITE if hot else tint)


func _label(size_px: int, color: Color) -> Label:
	var label := Label.new()
	label.add_theme_font_size_override("font_size", size_px)
	label.add_theme_color_override("font_color", color)
	label.add_theme_color_override("font_outline_color", Color(0.0, 0.01, 0.04, 0.85))
	label.add_theme_constant_override("outline_size", 6)
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(label)
	return label


## Um aviso no lugar da linha de ajuda, por alguns segundos.
func say(what: String) -> void:
	_hint.text = what
	_saying = 6.0


func hush() -> void:
	_hint.text = HINT
	_saying = 0.0


func follow(delta: float) -> void:
	_age += delta
	if _saying > 0.0:
		_saying -= delta
		if _saying <= 0.0:
			_hint.text = HINT
	var u: float = view.camera.level
	modulate.a = smoothstep(0.03, 0.14, u)
	_title.text = view.place_name()
	_measure.text = "%s  ·  altura da vista: %s" % [view.scale_name(), Text.length(view.model.real_height(view.camera.height, u))]
	var top := 66.0
	_title.position = Vector2(_side() + 24.0, top)
	_measure.position = Vector2(_side() + 24.0, top + 32.0)
	_hint.position = Vector2(_side() + 24.0, size.y - 38.0)
	_hint.modulate.a = 1.0 if _saying > 0.0 else 1.0 - 0.6 * smoothstep(12.0, 16.0, _age)
	_ladder.position = Vector2(size.x - _side() - 132.0, (size.y - _ladder.size.y) * 0.5)
	_show_way(u, top)
	card.tick()
	if _oversee != null:
		_oversee.position = Vector2(size.x - _side() - 24.0 - _oversee.size.x, top)
		if orders != null:
			orders.position = Vector2(size.x - _side() - 156.0 - orders.size.x, top + 44.0)
			if orders.visible:
				orders.tick()
				orders.fit(size.y - orders.position.y - ORDERS_END)
	for i in _rungs.size():
		_rungs[i].set_pressed_no_signal(Scale.RUNGS.size() - 1 - i == Scale.rung(u))
	_collect(u)
	queue_redraw()


## Quem ganha nome: o que está sob o cursor sempre; o resto por importância, sem sobrepor.
func _collect(u: float) -> void:
	var wanted: Array = [] # [importância, texto, ponto, raio, presença, forte]
	var hovered: Dictionary = view.hovered
	for id in view.bodies.on_screen:
		var s: Dictionary = view.bodies.on_screen[id]
		var hot: bool = hovered.get("id", "") == id
		if String(id).begins_with("incursion:"):
			wanted.append([80.0, view.name_of({"kind": "body", "id": id}), s.at, s.px, s.show, hot])
			continue
		var b: Dictionary = view.model.body(id)
		var alone: bool = id == view.model.body_id and u < 1.6
		if (s.px > size.y * 0.16 or alone) and not hot: # o corpo que enche a tela já está no título
			continue
		wanted.append([(200.0 if hot else 0.0) + (60.0 if b.is_star else 0.0) + log(b.radius), view.model.body_name(id), s.at, s.px, s.show, hot])
	for id in view.heavens.seen:
		var hot: bool = hovered.get("id", "") == id
		var label: String = view.name_of({"kind": "star", "id": id})
		if hot or Names.given(view.data.neighbour(id).get("name", ""), id) or id == view.data.universe.system:
			var s: Dictionary = view.heavens.seen[id]
			wanted.append([200.0 if hot else (90.0 if id == view.data.universe.system else 50.0), label, s.at, 9.0, s.show, hot])
	for id in view.multiverse.seen:
		var s: Dictionary = view.multiverse.seen[id]
		wanted.append([200.0 if hovered.get("id", "") == id else 40.0, view.name_of({"kind": "universe", "id": id}), s.at, s.px * 1.08, s.show, hovered.get("id", "") == id])
	var points: Array[Rect2] = [] # com naves no céu, um nome também não tapa o ponto de outra coisa
	if view.craft != null:
		var picked: String = view.picked_craft()
		var lit := PackedVector2Array()
		for id in view.craft.seen:
			if view.craft.seen[id].show >= 0.2:
				lit.append(view.craft.seen[id].at)
		for i in wanted.size():
			if wanted[i][4] >= 0.2 and wanted[i][3] < size.y * 0.16:
				points.append(_spot(wanted[i][2], wanted[i][3]))
		for c in view.data.crafts:
			if view.craft.seen.has(c.id):
				var s: Dictionary = view.craft.seen[c.id]
				var hot: bool = hovered.get("id", "") == c.id
				if s.show < 0.2:
					continue
				if not hot and c.id != picked and _crowded(s.at, lit): # um bolo de luzes: um nome só, em cima dele, não diz qual é
					points.append(_spot(s.at, s.px * 0.5))
					continue
				wanted.append([400.0 if hot else (300.0 if c.id == picked else 150.0), Voyage.label(c, view.now_ms), s.at, s.px, s.show, hot or c.id == picked])
				points.append(_spot(s.at, s.px * 0.5))
	if u < 0.62:
		for city in view.host.cities():
			if view.lights.seen.has(city.id):
				var s: Dictionary = view.lights.seen[city.id]
				wanted.append([float(city.people), city.name, s.at, s.px, s.show * (1.0 - smoothstep(0.42, 0.62, u)), hovered.get("id", "") == city.id])
	wanted.sort_custom(func(a, b): return a[0] > b[0] or a[0] == b[0] and a[1] < b[1]) # empate decidido sempre igual: o nome não pisca
	labels.clear()
	var used: Array[Rect2] = [Rect2(_ladder.position, _ladder.size).grow(6.0), Rect2(Vector2(_side() + 16.0, 60), Vector2(460, 126)), Rect2(Vector2(_side() + 16.0, size.y - 44.0), Vector2(700, 40)), Rect2(Vector2(_side(), size.y - 88.0), Vector2(430, 88))] # a ajuda e, sobre ela, os Acontecimentos
	if card.visible:
		used.append(card.get_rect())
	if marker_box.has_area():
		used.append(marker_box)
	if orders != null and orders.visible:
		used.append(orders.get_rect())
	if _oversee != null:
		used.append(_oversee.get_rect())
	var font := get_theme_default_font()
	for w in wanted:
		if w[4] < 0.2 or labels.size() >= MAX_LABELS:
			continue
		var width: float = font.get_string_size(tr(w[1]), HORIZONTAL_ALIGNMENT_LEFT, -1, 15).x
		var box := Rect2(w[2] + Vector2(-width * 0.5, minf(w[3], 260.0) + 7.0), Vector2(width, 18.0))
		if box.end.y > size.y - 8.0:
			box.position.y = w[2].y - w[3] - 26.0
		var free := box.position.x > 4.0 and box.end.x < size.x - 4.0 and box.position.y > 56.0
		for other in used:
			if other.intersects(box.grow(3.0)):
				free = false
		if free and not w[5]: # a escolhida e a apontada passam na frente
			var own := _spot(w[2], 0.0).get_center()
			for point in points:
				if point.intersects(box) and not point.get_center().is_equal_approx(own):
					free = false
					break
		if free:
			used.append(box)
			labels.append({"text": w[1], "at": box.position + Vector2(0.0, 14.0), "strong": w[5], "alpha": w[4]})


static func _crowded(at: Vector2, lit: PackedVector2Array) -> bool:
	var close := 0
	for other in lit:
		if other.distance_squared_to(at) < CROWD_PX * CROWD_PX:
			close += 1
			if close > 2: # ela e mais duas
				return true
	return false


static func _spot(at: Vector2, radius: float) -> Rect2:
	return Rect2(at, Vector2.ZERO).grow(radius + 2.0)


func _draw() -> void:
	var font := get_theme_default_font()
	for l in labels:
		var tint := Color(1.0, 0.93, 0.72) if l.strong else Color(0.83, 0.89, 1.0)
		tint.a = l.alpha * (1.0 if l.strong else 0.86)
		draw_string_outline(font, l.at, tr(l.text), HORIZONTAL_ALIGNMENT_LEFT, -1, 15, 5, Color(0.0, 0.01, 0.04, 0.8 * tint.a))
		draw_string(font, l.at, tr(l.text), HORIZONTAL_ALIGNMENT_LEFT, -1, 15, tint)
	if view.hovered.is_empty():
		return
	for group in [view.craft.seen if view.craft != null else {}, view.lights.seen, view.multiverse.seen, view.heavens.seen, view.bodies.on_screen]:
		if group.has(view.hovered.id):
			var s: Dictionary = group[view.hovered.id]
			if s.px < size.y * 0.4:
				draw_arc(s.at, maxf(s.px + 5.0, 11.0), 0.0, TAU, 48, Color(1.0, 0.86, 0.5, 0.75 * s.show), 1.5, true)
			return
