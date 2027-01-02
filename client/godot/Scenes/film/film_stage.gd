extends CanvasLayer
## #1369: passa um filme do cenário por cima do jogo, num mundo só dele (a vila não aparece nem pesa atrás). Pula com Esc, Espaço, Enter ou o botão; cada filme passa uma
## vez por mundo (`user://filmes_vistos.cfg`). Aqui é só imagem: quem faz o mundo esperar é o `film_quiet.gd`.

const Book := preload("res://Scenes/film/film_book.gd")
const FilmSet := preload("res://Scenes/film/film_set.gd")
const TEXT_SIZE := 36
const TEXT_MIN := 24 ## a frase comprida encolhe até aqui antes de pedir a terceira linha
const LINE_MAX := 1180.0 ## largura de uma linha: na tela larga o olho não atravessa a sala
const BREATH_S := 0.9 ## a imagem primeiro, a frase depois
const SOFT_S := 0.7 ## entrada e saída da frase
const LETTERS_S := 17.0 ## letras que se leem por segundo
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
var _wait := 0.0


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
		bar.anchor_top = 0.0 if edge == 0 else 0.86
		bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
		add_child(bar)
	_veil.set_anchors_preset(Control.PRESET_FULL_RECT)
	_veil.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_veil.color = Color.BLACK
	add_child(_veil)
	_label(_text, TEXT_SIZE, 0.86, 0.995)
	_text.autowrap_mode = TextServer.AUTOWRAP_OFF # as linhas saem de `lines`
	_text.auto_translate_mode = Node.AUTO_TRANSLATE_MODE_DISABLED # `_say` já traduz a frase inteira, antes de quebrar
	_text.add_theme_color_override("font_color", Color("f6efe0"))
	_text.add_theme_color_override("font_shadow_color", Color(0, 0, 0, 0.75))
	_text.add_theme_constant_override("shadow_offset_y", 3)
	_text.add_theme_constant_override("line_spacing", 2)
	_label(_title, 54, 0.13, 0.31) # no alto: embaixo está quem o filme mostra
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
	_say(film.shots[index])
	_dress()


## A frase do plano, no idioma da tela, em até duas linhas equilibradas; encolhe só se não couber.
func _say(shot: Dictionary) -> void:
	var said := tr(shot.text)
	var font := _text.get_theme_font("font")
	var room := minf(LINE_MAX, (_text.size.x if _text.size.x > 0.0 else LINE_MAX))
	var size := TEXT_SIZE
	_text.text = lines(said, font, size, room)
	var high := _text.size.y if _text.size.y > 0.0 else INF # com a interface ampliada a faixa é mais baixa
	while size > TEXT_MIN and (_widest(_text.text, font, size) > room or _text.text.count("\n") * 2.0 + _text.text.split("\n").size() * font.get_height(size) > high):
		size -= 2
		_text.text = lines(said, font, size, room)
	_text.add_theme_font_size_override("font_size", size)
	_text.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART if _widest(_text.text, font, size) > room else TextServer.AUTOWRAP_OFF
	_wait = wait_of(said, shot.seconds)


static func _widest(text: String, font: Font, size: int) -> float:
	var most := 0.0
	for line in text.split("\n"):
		most = maxf(most, font.get_string_size(line, HORIZONTAL_ALIGNMENT_LEFT, -1, size).x)
	return most


## Quebra em duas linhas quando a frase é longa, de preferência no fim de uma oração, e perto do meio.
static func lines(text: String, font: Font, size: int, room: float) -> String:
	var whole := _widest(text, font, size)
	if whole <= minf(room, size * 21.0) or "\n" in text:
		return text
	var best := text
	var least := INF
	for i in text.length():
		if text[i] != " " or text[i - 1] in ["—", "–"]:
			continue
		var head := _widest(text.left(i), font, size)
		var tail := _widest(text.substr(i + 1), font, size)
		var cost := absf(head - tail) / whole
		if text[i - 1] in [".", "!", "?", "…", "”"]:
			cost -= 0.42
		elif text[i - 1] in [",", ";", ":"]:
			cost -= 0.16
		if maxf(head, tail) > room:
			cost += maxf(head, tail) / room * 4.0
		if cost < least:
			least = cost
			best = text.left(i) + "\n" + text.substr(i + 1)
	return best


## Quanto a frase espera depois da imagem: o respiro encolhe quando o plano é curto para o texto dele.
static func wait_of(text: String, seconds: float) -> float:
	return clampf(seconds - SOFT_S * 2.0 - text.length() / LETTERS_S, 0.0, BREATH_S)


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
	_text.modulate.a = smoothstep(0.0, 1.0, clampf(minf(time - _wait, float(shot.seconds) - 0.15 - time) / SOFT_S, 0.0, 1.0))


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
