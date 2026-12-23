extends CanvasLayer
## #695: a passagem entre dois instantes. Mora acima do App (no Boot): cobre a tela enquanto o mundo de um lado é desmontado e o do outro é
## montado, mostra o andamento da simulação longa e deixa desistir. Só apresentação.

signal cancel_asked()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Sound := preload("res://Scenes/multiverse/passage_sound.gd")
const SHADER := preload("res://Scenes/multiverse/passage.gdshader")
const UNDO_S := 1.6
const REMAKE_S := 2.2
const LAYER := 100
const MAX_STEP := 1.0 / 30.0 ## um quadro lento não faz a transição pular

var sound: Sound
var cover: ColorRect
var title: Label
var detail: Label
var cancel_button: Button
var undone := 0.0
var stage := "desfazer" ## o que se passa por baixo (para medir: `mvgo`)
var _goal := 0.0
var _clock := 0.0
var _progress := -1.0
var _shown_progress := -1.0
var _words: Control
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
	_words.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_words.alignment = BoxContainer.ALIGNMENT_CENTER
	_words.add_theme_constant_override("separation", 10)
	_words.modulate.a = 0.0
	add_child(_words)
	title = Kit.title("", 28, _words, Kit.GOLD)
	detail = Kit.title("", 17, _words, Kit.SOFT)
	var row := CenterContainer.new()
	_words.add_child(row)
	cancel_button = Kit.button("Desistir e ficar", row, func(): cancel_button.disabled = true; cancel_asked.emit())
	cancel_button.visible = false
	sound = Sound.new()
	add_child(sound)


func _ready() -> void:
	_paint()


func _process(delta: float) -> void:
	delta = minf(delta, MAX_STEP)
	_clock += delta
	undone = move_toward(undone, _goal, delta / (UNDO_S if _goal > undone else REMAKE_S))
	_words.modulate.a = smoothstep(0.75, 1.0, undone)
	if _progress >= 0.0:
		_shown_progress = maxf(_shown_progress, 0.0)
		_shown_progress = lerpf(_shown_progress, _progress, 1.0 - exp(-delta * 5.0))
	_paint()


func _paint() -> void:
	var size := get_viewport().get_visible_rect().size
	_material.set_shader_parameter("aspect", size.x / maxf(size.y, 1.0))
	_material.set_shader_parameter("undone", undone * undone * (3.0 - 2.0 * undone))
	_material.set_shader_parameter("clock", _clock)
	_material.set_shader_parameter("progress", _shown_progress)


## Desfaz o mundo à vista; volta quando só resta o vão.
func undo(text: String, backwards: bool = true) -> void:
	_material.set_shader_parameter("turn", -1.0 if backwards else 1.0)
	title.text = text
	detail.text = ""
	_goal = 1.0
	sound.play("undo")
	sound.play("between")
	while undone < 1.0:
		await get_tree().process_frame
	stage = "travessia"


func say(text: String) -> void:
	detail.text = text


func show_progress(share: float, text: String, can_cancel: bool) -> void:
	_progress = clampf(share, 0.0, 1.0)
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


func arrive(text: String) -> void:
	cancel_button.visible = false
	detail.text = text
	if _progress >= 0.0:
		_progress = 1.0


## Refaz o mundo que estiver embaixo e some.
func remake() -> void:
	stage = "refazer"
	cancel_button.visible = false
	_goal = 0.0
	sound.play("remake")
	while undone > 0.0:
		await get_tree().process_frame
	cover.visible = false
	get_tree().create_timer(1.2).timeout.connect(queue_free) # o fim do som


func _input(event: InputEvent) -> void:
	if not cover.visible or event is InputEventMouse:
		return
	if cancel_button.visible and (event.is_action("ui_accept") or event.is_action("ui_cancel")):
		if event.is_action_pressed("ui_cancel"):
			cancel_button.pressed.emit()
		elif event.is_action_pressed("ui_accept") and not cancel_button.disabled:
			cancel_button.pressed.emit()
	get_viewport().set_input_as_handled() # a meio caminho nenhuma tecla é do mundo
