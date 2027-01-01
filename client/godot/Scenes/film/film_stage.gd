extends CanvasLayer
## #1369: passa um filme do cenário por cima do jogo, num mundo só dele (a vila não aparece nem pesa atrás). Pula com Esc, Espaço, Enter ou o botão; cada filme passa uma
## vez por mundo (`user://filmes_vistos.cfg`). O mundo do motor não para nem sabe do filme: é só imagem.

const Book := preload("res://Scenes/film/film_book.gd")
const FilmSet := preload("res://Scenes/film/film_set.gd")
const SEEN := "user://filmes_vistos.cfg"

signal ended

var film: Dictionary
var calm := false
var effect := Callable() ## (id, de, até, nó onde desenhar)
var index := -1
var time := 0.0

var _view := SubViewport.new()
var _set: FilmSet
var _veil := ColorRect.new()
var _text := Label.new()
var _title := Label.new()
var _over := false


static func was_seen(world: String, id: String) -> bool:
	var file := ConfigFile.new()
	file.load(SEEN)
	return bool(file.get_value(world, id, false)) if world != "" else false


static func mark(world: String, id: String) -> void:
	if world == "":
		return
	var file := ConfigFile.new()
	file.load(SEEN)
	file.set_value(world, id, true)
	file.save(SEEN)


## Os filmes que ainda não passaram neste mundo, na ordem do dado.
static func due(films: Array, world: String) -> Array:
	return films.filter(func(one: Dictionary) -> bool: return not was_seen(world, one.id))


func _init() -> void:
	layer = 90
	name = "Film"


func play(p_film: Dictionary) -> void:
	film = p_film
	var box := SubViewportContainer.new()
	box.stretch = true
	box.set_anchors_preset(Control.PRESET_FULL_RECT)
	box.mouse_filter = Control.MOUSE_FILTER_STOP
	add_child(box)
	_view.own_world_3d = true
	_view.msaa_3d = Viewport.MSAA_2X
	box.add_child(_view)
	for edge in 2: # as faixas de cinema
		var bar := ColorRect.new()
		bar.color = Color.BLACK
		bar.set_anchors_preset(Control.PRESET_TOP_WIDE if edge == 0 else Control.PRESET_BOTTOM_WIDE)
		bar.anchor_bottom = 0.09 if edge == 0 else 1.0
		bar.anchor_top = 0.0 if edge == 0 else 0.87
		bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
		add_child(bar)
	_veil.set_anchors_preset(Control.PRESET_FULL_RECT)
	_veil.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_veil.color = Color.BLACK
	add_child(_veil)
	_label(_text, 22, 0.87, 1.0)
	_label(_title, 40, 0.42, 0.58)
	_title.text = film.title
	var skip := Button.new()
	skip.text = "Pular (Espaço)"
	skip.focus_mode = Control.FOCUS_NONE
	skip.anchor_left = 1.0
	skip.anchor_right = 1.0
	skip.offset_left = -170.0
	skip.offset_right = -18.0
	skip.offset_top = 14.0
	skip.offset_bottom = 46.0
	skip.pressed.connect(finish)
	add_child(skip)
	_next()


func _label(label: Label, size: int, top: float, bottom: float) -> void:
	label.set_anchors_preset(Control.PRESET_FULL_RECT)
	label.anchor_top = top
	label.anchor_bottom = bottom
	label.anchor_left = 0.08
	label.anchor_right = 0.92
	label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_outline_color", Color.BLACK)
	label.add_theme_constant_override("outline_size", 6)
	add_child(label)


func _next() -> void:
	index += 1
	time = 0.0
	if index >= film.shots.size():
		finish()
		return
	if _set != null:
		_set.queue_free()
	_set = FilmSet.new()
	_set.calm = calm
	if effect.is_valid():
		var stage := _set
		_set.fire_effect = func(id: String, from: Vector3, to: Vector3) -> void: effect.call(id, from, to, stage)
	_view.add_child(_set)
	_set.build(film.shots[index])
	_text.text = film.shots[index].text
	_dress()


func _process(delta: float) -> void:
	if _over or _set == null:
		return
	time += minf(delta, 0.1) # o quadro que engasga não come o plano
	if time >= film.shots[index].seconds:
		_next()
		return
	_set.at(time)
	_dress()


func _dress() -> void:
	var shot: Dictionary = film.shots[index]
	var fade: float = shot.fade
	var dark := 0.0 if fade <= 0.0 else maxf(1.0 - time / fade, 1.0 - (float(shot.seconds) - time) / fade)
	var white: float = _set.flash(time)
	_veil.color = Color(1, 1, 1, white) if white > dark else Color(0, 0, 0, clampf(dark, 0.0, 1.0))
	_title.modulate.a = clampf(minf(time - 0.6, 4.0 - time), 0.0, 1.0) if index == 0 else 0.0
	_text.modulate.a = clampf(minf(time * 2.0, (float(shot.seconds) - time) * 2.0), 0.0, 1.0)


func _input(event: InputEvent) -> void:
	if _over:
		return
	if event is InputEventJoypadButton:
		if event.pressed and event.button_index in [JOY_BUTTON_A, JOY_BUTTON_B, JOY_BUTTON_START]:
			finish()
		get_viewport().set_input_as_handled()
	if event is InputEventKey:
		if event.pressed and not event.echo and event.keycode in [KEY_ESCAPE, KEY_SPACE, KEY_ENTER]:
			finish()
		get_viewport().set_input_as_handled() # a tecla do filme não move o corpo atrás dele


func finish() -> void:
	if _over:
		return
	_over = true
	ended.emit()
	queue_free()
