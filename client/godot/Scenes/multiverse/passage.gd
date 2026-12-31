extends CanvasLayer
## #695/#1453: a travessia entre dois instantes. Não há tela de espera: o mundo à volta de quem viaja corre no tempo (`world_rewind.gd`) por baixo desta
## camada, que só lhe dá a cor e as barras de cinema (`film`), guarda as teclas e, se for preciso esperar, diz por quê numa linha pequena. Quando o
## outro mundo está pronto, a última imagem do de cá (`hold_still`) se dissolve sobre ele (`clear`). Mora acima do App (no Boot). Só apresentação.

signal cancel_asked()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Sound := preload("res://Scenes/multiverse/passage_sound.gd")
const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const SHADER := preload("res://Scenes/multiverse/passage.gdshader")
const FILM_S := 3.0 ## o mundo corre ao menos por isto, para se ver o tempo passar
const BARS_S := 0.6
const FADE_S := 0.8
const LAYER := 100
const MAX_STEP := 1.0 / 30.0 ## um quadro lento não faz a cena pular

var sound: Sound
var cover: ColorRect
var picture: TextureRect ## a última imagem do mundo de onde se saiu
var detail: Label
var hint: Label
var cancel_button: Button
var stage := "correr" ## o que se passa por baixo (para medir: `mvgo`)
var calm := false ## os clarões reduzidos das Opções
var ran := 0.0 ## há quanto tempo o mundo corre
var hurried := false ## quem viaja não quer ver
var _film := 0.0
var _film_goal := 0.0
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
	picture = TextureRect.new()
	picture.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	picture.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	picture.mouse_filter = Control.MOUSE_FILTER_IGNORE
	picture.visible = false
	add_child(picture)
	_words = VBoxContainer.new()
	_words.anchor_left = 0.25
	_words.anchor_right = 0.75
	_words.anchor_top = 0.78
	_words.anchor_bottom = 0.78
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
	hint.offset_top = -36
	hint.offset_bottom = -12
	hint.visible = false
	sound = Sound.new()
	add_child(sound)


func _ready() -> void:
	_paint()


func _process(delta: float) -> void:
	delta = minf(delta, MAX_STEP)
	if _film_goal > 0.0:
		ran += delta
	_film = move_toward(_film, _film_goal, delta / BARS_S)
	_words.modulate.a = move_toward(_words.modulate.a, 1.0 if detail.text != "" else 0.0, delta * 3.0)
	if _progress >= 0.0:
		_bar.value = lerpf(_bar.value, _progress, 1.0 - exp(-delta * 5.0))
	_paint()


func _paint() -> void:
	var size := get_viewport().get_visible_rect().size
	_material.set_shader_parameter("aspect", size.x / maxf(size.y, 1.0))
	_material.set_shader_parameter("film", smoothstep(0.0, 1.0, _film))


## O mundo à vista começa a correr para trás (ou para a frente).
func film(backwards: bool) -> void:
	_material.set_shader_parameter("turn", -1.0 if backwards else 1.0)
	_film_goal = 1.0
	hint.text = "%s: pular" % ("A" if PlayPrefs.on_pad else "Espaço")
	hint.visible = true
	sound.play("undo")
	sound.play("between")


func skip() -> void:
	hurried = true
	hint.visible = false


## Já se viu o tempo passar o bastante?
func seen_enough() -> bool:
	return hurried or ran >= FILM_S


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


## A tela como está agora fica por cima do que vier por baixo.
func hold_still() -> void:
	if DisplayServer.get_name() == "headless": # sem tela não há imagem a guardar
		return
	await RenderingServer.frame_post_draw
	var image := get_viewport().get_texture().get_image()
	if image == null or image.is_empty():
		return
	picture.texture = ImageTexture.create_from_image(image)
	picture.visible = true


## Mostra o mundo que estiver embaixo, e some.
func clear() -> void:
	stage = "chegar"
	arrive()
	hint.visible = false
	_film_goal = 0.0
	if picture.visible: # as barras já estão na imagem que se dissolve
		_film = 0.0
	sound.play("remake")
	var left := 1.0
	while left > 0.0 or _film > 0.0:
		await get_tree().process_frame
		left -= minf(get_process_delta_time(), MAX_STEP) / FADE_S
		picture.modulate.a = smoothstep(0.0, 1.0, left)
	cover.visible = false
	picture.visible = false
	picture.texture = null
	get_tree().create_timer(1.2).timeout.connect(queue_free) # o fim do som


func _input(event: InputEvent) -> void:
	if not cover.visible:
		return
	if hint.visible and not cancel_button.visible and event.is_pressed() and not event.is_echo() and (event.is_action("ui_accept") or event is InputEventMouseButton):
		skip()
	elif event is InputEventMouse:
		return
	elif cancel_button.visible and (event.is_action_pressed("ui_cancel") or event.is_action_pressed("ui_accept") and not cancel_button.disabled):
		cancel_button.pressed.emit()
	get_viewport().set_input_as_handled() # a meio caminho nenhuma tecla é do mundo
