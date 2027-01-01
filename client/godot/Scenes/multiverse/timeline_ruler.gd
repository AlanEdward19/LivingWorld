extends Control
## #695: a régua do tempo. Cada traço embaixo é um instante gravado (só neles dá para chegar), cada losango em cima é um fato marcante, cada
## seta é uma linha que nasceu dali. Clique ou arraste escolhe; a roda aproxima; ←/→ anda um instante; PgUp/PgDn, um fato; Home/End, as pontas.

signal picked(at_ms: int)

const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const SIDE := 36.0
const LINE_Y := 118.0
const FACT_Y := 92.0
const LABEL_ROWS := 3
const FONT := 15 ## o tamanho das datas e dos fatos
const STEPS := [1, 5, 10] ## dias; depois meses e anos

var calendar := {"hours": 24, "days": 30, "months": 12}
var dated := true ## #1167: falso = quem olha não sabe que dia é: a régua conta para trás a partir de agora
var instants: Array[int] = [] ## em ordem
var facts: Array = []
var branches: Array = [] ## {atMs, name}
var now_ms := 0
var selected := -1 ## o instante escolhido (índice)
var from_ms := 0.0 ## a janela à vista
var to_ms := 1.0
var hover := {}
var _dragging := false


func _init() -> void:
	custom_minimum_size = Vector2(600, 172)
	focus_mode = Control.FOCUS_ALL
	clip_contents = true
	resized.connect(queue_redraw)
	focus_entered.connect(queue_redraw)
	focus_exited.connect(queue_redraw)


func show_line(p_instants: Array, p_facts: Array, p_branches: Array, p_now: int, p_calendar: Dictionary) -> void:
	calendar = p_calendar
	now_ms = p_now
	facts = p_facts
	branches = p_branches
	instants.assign(p_instants.filter(func(ms): return int(ms) < p_now).map(func(ms): return int(ms)))
	instants.sort()
	hover = {}
	from_ms = instants[0] if not instants.is_empty() else 0.0
	to_ms = maxf(now_ms, from_ms + 1.0)
	selected = -1
	if not instants.is_empty():
		select(instants.size() - 1)
	queue_redraw()


func at_ms() -> int:
	return instants[selected] if selected >= 0 else -1


func select(index: int) -> void:
	if instants.is_empty():
		return
	index = clampi(index, 0, instants.size() - 1)
	if index == selected:
		return
	selected = index
	_keep_in_view()
	queue_redraw()
	picked.emit(instants[index])


## O último instante gravado até `ms`: é nele que se chega.
func instant_until(ms: float) -> int:
	return maxi(0, instants.bsearch(int(ms), false) - 1)


## O instante cujo traço está mais perto (o clique mira o traço, não o que vem antes).
func nearest(ms: float) -> int:
	var before := instant_until(ms)
	return before + 1 if before + 1 < instants.size() and absf(instants[before + 1] - ms) < absf(instants[before] - ms) else before


## Um pouco antes do fato: voltar é para poder mudá-lo.
func select_fact(entry: Dictionary) -> void:
	select(instant_until(float(entry.atMs) - 1.0))


func step_fact(direction: int) -> void:
	var here := at_ms()
	var goals: Array = facts.map(func(f): return instant_until(float(f.atMs) - 1.0)).filter(func(i): return (instants[i] - here) * direction > 0)
	if not goals.is_empty():
		select(goals.min() if direction > 0 else goals.max())


func x_of(ms: float) -> float:
	return SIDE + (ms - from_ms) / (to_ms - from_ms) * (size.x - SIDE * 2.0)


func ms_of(x: float) -> float:
	return from_ms + (x - SIDE) / maxf(size.x - SIDE * 2.0, 1.0) * (to_ms - from_ms)


func zoom(factor: float, around: float) -> void:
	var first: float = instants[0] if not instants.is_empty() else 0.0
	var day: float = calendar.hours * 3600000.0
	var whole := maxf(now_ms - first, 1.0)
	var width := clampf((to_ms - from_ms) * factor, minf(day * 6.0, whole), whole)
	var share := (around - from_ms) / (to_ms - from_ms)
	from_ms = clampf(around - width * share, first, first + whole - width)
	to_ms = from_ms + width
	queue_redraw()


func _keep_in_view() -> void:
	var at := float(at_ms())
	var width := to_ms - from_ms
	if at < from_ms:
		from_ms = at
	elif at > to_ms:
		from_ms = at - width
	to_ms = from_ms + width


func _gui_input(event: InputEvent) -> void:
	if event is InputEventMouseButton:
		match event.button_index:
			MOUSE_BUTTON_WHEEL_UP:
				zoom(0.8, ms_of(event.position.x))
			MOUSE_BUTTON_WHEEL_DOWN:
				zoom(1.25, ms_of(event.position.x))
			MOUSE_BUTTON_LEFT:
				_dragging = event.pressed
				if event.pressed:
					grab_focus()
					var entry := fact_at(event.position)
					if entry.is_empty():
						select(nearest(ms_of(event.position.x)))
					else:
						select_fact(entry)
			_:
				return
		accept_event()
	elif event is InputEventMouseMotion:
		if _dragging:
			select(nearest(ms_of(event.position.x)))
		else:
			var entry := fact_at(event.position)
			if entry != hover:
				hover = entry
				tooltip_text = "%s\n%s" % [Words.fact(entry), Words.date(int(entry.atMs), calendar) if dated else "há " + Words.span(now_ms - int(entry.atMs), calendar)] if not entry.is_empty() else ""
				queue_redraw()
	elif event is InputEventJoypadButton and event.pressed and event.button_index in [JOY_BUTTON_DPAD_LEFT, JOY_BUTTON_DPAD_RIGHT]:
		select(selected + (1 if event.button_index == JOY_BUTTON_DPAD_RIGHT else -1))
		accept_event()
	elif event is InputEventKey and event.pressed:
		match event.keycode:
			KEY_LEFT: select(selected - 1)
			KEY_RIGHT: select(selected + 1)
			KEY_PAGEUP: step_fact(-1)
			KEY_PAGEDOWN: step_fact(1)
			KEY_HOME: select(0)
			KEY_END: select(instants.size() - 1)
			KEY_EQUAL, KEY_KP_ADD: zoom(0.8, at_ms())
			KEY_MINUS, KEY_KP_SUBTRACT: zoom(1.25, at_ms())
			_: return
		accept_event()


func fact_at(point: Vector2) -> Dictionary:
	var best := {}
	var reach := 9.0
	if absf(point.y - FACT_Y) > 14.0:
		return best
	for entry in facts:
		var gap := absf(x_of(float(entry.atMs)) - point.x)
		if gap < reach:
			reach = gap
			best = entry
	return best


## Os fatos cujo nome cabe, do mais pesado ao mais leve, sem um cobrir o outro: [{fact, x, row, text}].
func labels(font: Font, font_size: int) -> Array:
	var taken: Array = []
	for _i in LABEL_ROWS:
		taken.append([])
	var out: Array = []
	var ordered := facts.duplicate()
	ordered.sort_custom(func(a, b): return float(a.significance) > float(b.significance) or (float(a.significance) == float(b.significance) and int(a.id) < int(b.id)))
	var said := {}
	for entry in ordered:
		var x := x_of(float(entry.atMs))
		if x < SIDE - 4.0 or x > size.x - SIDE + 4.0:
			continue
		var text := tr(Words.short_fact(entry))
		if text.length() > 34:
			text = text.left(33).strip_edges() + "…"
		if said.has(text): # #1453: a mesma frase duas vezes não diz mais que uma; o losango do outro continua lá
			continue
		var width := font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, font_size).x
		var left := x + 5.0
		if left + width > size.x - 4.0: # não cabe à direita do traço: vai para a esquerda dele, nunca por cima
			left = maxf(x - width - 7.0, 4.0)
		for row in LABEL_ROWS:
			if taken[row].all(func(span): return left > span.y + 10.0 or left + width < span.x - 10.0):
				taken[row].append(Vector2(left, left + width))
				said[text] = true
				out.append({"fact": entry, "x": x, "left": left, "row": row, "text": text})
				break
	return out


func _draw() -> void:
	var font := get_theme_default_font()
	var right := size.x - SIDE
	draw_rect(Rect2(Vector2.ZERO, size), Color(0.03, 0.045, 0.08, 0.85))
	if has_focus():
		draw_rect(Rect2(Vector2.ONE, size - Vector2(2, 2)), Color(Kit.GOLD, 0.5), false, 1.5)
	_draw_dates(font)
	draw_line(Vector2(SIDE, LINE_Y), Vector2(right, LINE_Y), Color("5b7fb0"), 3.0, true)
	var last := -10.0
	for ms in instants:
		var x := x_of(ms)
		if x >= SIDE - 1.0 and x <= right + 1.0 and x - last >= 3.0:
			draw_line(Vector2(x, LINE_Y - 4.0), Vector2(x, LINE_Y + 4.0), Color("a9c4e6", 0.7), 1.0)
			last = x
	var cursor := x_of(at_ms()) if selected >= 0 else -1.0
	var from := 14.0 # o traço da escolha começa abaixo dos nomes que cruzaria
	for entry in labels(font, FONT):
		var hot: bool = entry.fact == hover
		var top: float = 22.0 + entry.row * 19.0
		if cursor > entry.left - 3.0 and cursor < entry.left + font.get_string_size(entry.text, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT).x + 3.0:
			from = maxf(from, top + 6.0)
		draw_line(Vector2(entry.x, top + 3.0), Vector2(entry.x, FACT_Y - 6.0), Color(1, 1, 1, 0.16), 1.0)
		draw_string(font, Vector2(entry.left, top), entry.text, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT, Color.WHITE if hot else Color(1, 1, 1, 0.78))
	for entry in facts:
		var x := x_of(float(entry.atMs))
		if x >= SIDE - 1.0 and x <= right + 1.0:
			_diamond(Vector2(x, FACT_Y), 3.5 + clampf(float(entry.significance), 0.0, 1.0) * 3.5 + (2.0 if entry == hover else 0.0),
				Color("8fa6c4") if bool(entry.inherited) else Kit.GOLD)
	for branch in branches:
		var x := x_of(float(branch.atMs))
		if x >= SIDE - 1.0 and x <= right + 1.0:
			draw_polyline(PackedVector2Array([Vector2(x, LINE_Y), Vector2(x + 7, LINE_Y + 12), Vector2(x + 20, LINE_Y + 12)]), Color("c79bff"), 2.0, true)
	var now_x := x_of(now_ms)
	if now_x <= right + 1.0:
		draw_circle(Vector2(now_x, LINE_Y), 6.0, Color("9fe0a8"))
	if selected >= 0:
		var x := x_of(at_ms())
		draw_line(Vector2(x, from), Vector2(x, LINE_Y + 10.0), Color(Kit.GOLD, 0.9), 2.0, true)
		_diamond(Vector2(x, LINE_Y), 8.0, Kit.GOLD)


func _draw_dates(font: Font) -> void:
	var day: float = calendar.hours * 3600000.0
	var month: float = day * calendar.days
	var year: float = month * calendar.months
	var room := maxf(size.x - SIDE * 2.0, 1.0)
	var steps: Array = STEPS.map(func(d): return d * day)
	steps.append_array([month, month * 3.0, month * 6.0, year, year * 2.0, year * 5.0, year * 10.0, year * 25.0, year * 50.0, year * 100.0])
	var step: float = steps[-1]
	for candidate in steps:
		if (to_ms - from_ms) / candidate * 104.0 <= room:
			step = candidate
			break
	var free := size.x - 4.0 # #1453: até onde uma data cabe sem tocar na vizinha
	if x_of(now_ms) <= size.x - SIDE + 1.0:
		var wide := font.get_string_size("hoje", HORIZONTAL_ALIGNMENT_LEFT, -1, FONT).x
		var left := minf(x_of(now_ms) - wide / 2.0, size.x - wide - 6.0)
		draw_string(font, Vector2(left, LINE_Y + 38.0), "hoje", HORIZONTAL_ALIGNMENT_LEFT, -1, FONT, Color("9fe0a8"))
		free = left - 10.0
	var used := 0.0
	var last := ""
	var at := ceilf(from_ms / step) * step if dated else now_ms - floorf((now_ms - from_ms) / step) * step
	while at <= to_ms:
		var x := x_of(at)
		var p := Words.parts(int(at), calendar)
		var text := "ano %d" % p.year if step >= year or (p.month == 1 and p.day == 1) else ("mês %d" % p.month if step >= month else "%d/%d" % [p.day, p.month])
		if not dated:
			text = "" if at >= now_ms else "há " + Words.span(int(now_ms - at), calendar)
		draw_line(Vector2(x, LINE_Y), Vector2(x, LINE_Y + 9.0), Color(1, 1, 1, 0.35), 1.0)
		text = tr(text)
		var wide := font.get_string_size(text, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT).x
		var left := maxf(x - wide / 2.0, 6.0)
		if text != "" and text != last and left >= used and left + wide <= free:
			draw_string(font, Vector2(left, LINE_Y + 38.0), text, HORIZONTAL_ALIGNMENT_LEFT, -1, FONT, Color(1, 1, 1, 0.75))
			used = left + wide + 12.0
			last = text
		at += step


func _diamond(at: Vector2, radius: float, color: Color) -> void:
	draw_colored_polygon(PackedVector2Array([at + Vector2(0, -radius), at + Vector2(radius, 0), at + Vector2(0, radius), at + Vector2(-radius, 0)]), color)
