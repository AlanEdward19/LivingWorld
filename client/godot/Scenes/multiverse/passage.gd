extends CanvasLayer
## #695/#1453: a travessia entre dois instantes, sem tela de texto: o mundo corre em volta do corpo (`film`), se desfaz (`undo`), quem viaja caminha pelo tempo
## enquanto um mundo sai e o outro é montado, e o de lá se refaz em volta dele (`remake`). Mora acima do App (no Boot). Uma linha pequena só aparece se
## for preciso esperar. Só apresentação.

signal cancel_asked()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Sound := preload("res://Scenes/multiverse/passage_sound.gd")
const Figure := preload("res://Scenes/multiverse/traveler_figure.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const SHADER := preload("res://Scenes/multiverse/passage.gdshader")
const FILM_S := 3.0
const UNDO_S := 1.6
const REMAKE_S := 2.2
const LAYER := 100
const MAX_STEP := 1.0 / 30.0 ## um quadro lento não faz a transição pular
const DAYS_S := 0.42 ## dias por segundo no céu da travessia: um clarear a cada dois segundos e tanto, nunca um pisca-pisca
const CALM_DAYS_S := 0.12
const SEASONS_S := 0.45
const HASTE := 5.0 ## quem pula corre a cena tantas vezes

var sound: Sound
var cover: ColorRect
var figure: Figure = null ## nulo = ninguém conduzido: só o céu
var detail: Label
var hint: Label
var cancel_button: Button
var undone := 0.0
var stage := "desfazer" ## o que se passa por baixo (para medir: `mvgo`)
var calm := false ## os clarões reduzidos das Opções
var seasons := false ## a viagem atravessa estações?
var _goal := 0.0
var _film := 0.0
var _film_goal := 0.0
var _haste := 1.0
var _way := -1.0
var _days := 0.5
var _season := 1.0
var _walked := 0.0
var _progress := -1.0
var _bar: ProgressBar
var _words: VBoxContainer
var _material: ShaderMaterial


func _init() -> void:
	layer = LAYER
	name = "Passage"
	_material = ShaderMaterial.new()
	_material.shader = SHADER
	cover = ColorRect.new()
	cover.material = _material
	cover.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	cover.mouse_filter = Control.MOUSE_FILTER_STOP
	add_child(cover)
	_words = VBoxContainer.new()
	_words.anchor_left = 0.25
	_words.anchor_right = 0.75
	_words.anchor_top = 0.80
	_words.anchor_bottom = 0.80
	_words.add_theme_constant_override("separation", 10)
	_words.modulate.a = 0.0
	add_child(_words)
	detail = Kit.title("", 17, _words, Color.WHITE)
	detail.add_theme_color_override("font_outline_color", Color(0.01, 0.015, 0.04, 0.8))
	detail.add_theme_constant_override("outline_size", 6)
	var row := CenterContainer.new()
	_words.add_child(row)
	_bar = ProgressBar.new()
	_bar.show_percentage = false
	_bar.max_value = 1.0
	_bar.custom_minimum_size = Vector2(260, 6)
	_bar.visible = false
	row.add_child(_bar)
	row = CenterContainer.new()
	_words.add_child(row)
	cancel_button = Kit.button("Desistir e ficar", row, func(): cancel_button.disabled = true; cancel_asked.emit())
	cancel_button.visible = false
	hint = Kit.title("", 14, cover, Color(1, 1, 1, 0.7))
	hint.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_WIDE)
	hint.offset_top = -40
	hint.offset_bottom = -16
	hint.visible = false
	sound = Sound.new()
	add_child(sound)


func _ready() -> void:
	_paint()


func _process(delta: float) -> void:
	delta = minf(delta, MAX_STEP)
	var quick := delta * _haste
	_film = move_toward(_film, _film_goal, quick / 0.6)
	undone = move_toward(undone, _goal, quick / (UNDO_S if _goal > undone else REMAKE_S))
	_days += _way * delta * (CALM_DAYS_S if calm else DAYS_S)
	if seasons:
		_season += _way * delta * SEASONS_S
	_words.modulate.a = smoothstep(0.75, 1.0, undone)
	if _progress >= 0.0:
		_bar.value = lerpf(_bar.value, _progress, 1.0 - exp(-delta * 5.0))
	if figure != null:
		_walked += delta * (Figure.RUN_MPS if figure.runs else Figure.WALK_MPS) * 1.6
		figure.visible = undone > 0.55
		if figure.visible:
			figure.modulate.a = smoothstep(0.55, 0.95, undone)
			figure.position = Vector2(cover.size.x - figure.size.x, cover.size.y - figure.size.y) / 2.0 + Vector2(0, cover.size.y * 0.075)
			figure.step(delta, fposmod(_days, 1.0))
	else:
		_walked += delta
	_paint()


func _paint() -> void:
	var size := get_viewport().get_visible_rect().size
	_material.set_shader_parameter("aspect", size.x / maxf(size.y, 1.0))
	_material.set_shader_parameter("undone", undone * undone * (3.0 - 2.0 * undone))
	_material.set_shader_parameter("film", smoothstep(0.0, 1.0, _film))
	_material.set_shader_parameter("days", fposmod(_days, 1000.0))
	_material.set_shader_parameter("season", fposmod(_season, 4.0))
	_material.set_shader_parameter("walked", _walked)
	_material.set_shader_parameter("calm", 1.0 if calm else 0.0)


## Para onde o tempo corre, e com quem. `hour`: a hora do dia de onde se sai (0..24), para o céu não saltar; `info`: a pessoa como a cena a conhece.
func set_out(backwards: bool, hour := 12.0, info := {}, runs := false) -> void:
	_way = -1.0 if backwards else 1.0
	_days = hour / 24.0
	_material.set_shader_parameter("turn", _way)
	if not info.is_empty():
		figure = Figure.new(int(info.id), info.get("look", {}), info.get("obs", {}), runs, info.get("worn", {}), info.get("cloth"))
		figure.visible = false
		add_child(figure)
		move_child(figure, 1)


## O outro lado entra por este ponto da tela (o portal).
func open_at(point: Vector2) -> void:
	var size := get_viewport().get_visible_rect().size
	_material.set_shader_parameter("door", (point - size / 2.0) / maxf(size.y, 1.0))
	_material.set_shader_parameter("through", 1.0)


## O mundo ainda está à vista, a correr em volta do corpo (quem o faz correr é o `world_rewind.gd`).
func film() -> void:
	_film_goal = 1.0
	hint.text = "%s: pular" % ("A" if PlayPrefs.on_pad else "Espaço")
	hint.visible = true
	sound.play("undo")
	var left := FILM_S
	while left > 0.0:
		await get_tree().process_frame
		left -= minf(get_process_delta_time(), MAX_STEP) * _haste


## Desfaz o mundo à vista; volta quando só resta o tempo passando.
func undo() -> void:
	_goal = 1.0
	if _film_goal == 0.0:
		sound.play("undo")
	sound.play("between")
	while undone < 1.0:
		await get_tree().process_frame
	_film_goal = 0.0
	_film = 0.0
	hint.visible = false
	stage = "travessia"


func skip() -> void:
	_haste = HASTE
	hint.visible = false


func show_progress(share: float, text: String, can_cancel: bool) -> void:
	_progress = clampf(share, 0.0, 1.0)
	_bar.visible = true
	detail.text = text
	if can_cancel and not cancel_button.visible:
		cancel_button.visible = true
		cancel_button.grab_focus()
	elif not can_cancel:
		cancel_button.visible = false


## Algo segura a travessia: diz o quê, sem oferecer saída.
func wait(text: String) -> void:
	cancel_button.visible = false
	detail.text = text


func arrive() -> void:
	cancel_button.visible = false
	_bar.visible = false
	detail.text = ""


## Refaz em volta do corpo o mundo que estiver embaixo, e some.
func remake() -> void:
	stage = "refazer"
	arrive()
	_material.set_shader_parameter("through", 0.0)
	_goal = 0.0
	_film_goal = 0.0
	sound.play("remake")
	while undone > 0.0 or _film > 0.0:
		await get_tree().process_frame
	cover.visible = false
	if figure != null:
		figure.queue_free()
		figure = null
	get_tree().create_timer(1.2).timeout.connect(queue_free) # o fim do som


func _input(event: InputEvent) -> void:
	if not cover.visible:
		return
	if hint.visible and event.is_pressed() and not event.is_echo() and (event.is_action("ui_accept") or event.is_action("ui_cancel") or event is InputEventMouseButton):
		skip()
	elif event is InputEventMouse:
		return
	elif cancel_button.visible and (event.is_action_pressed("ui_cancel") or event.is_action_pressed("ui_accept") and not cancel_button.disabled):
		cancel_button.pressed.emit()
	get_viewport().set_input_as_handled() # a meio caminho nenhuma tecla é do mundo
