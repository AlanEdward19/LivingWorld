extends Control
## #1453: o anel em volta de quem abre a passagem. Enche por etapas, com a chance no meio da vista e a tecla que desiste sempre à mostra: quem olha para o
## próprio corpo lê tudo. Só desenha; quem conta as etapas é o motor.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Grid := preload("res://Scenes/grid.gd")
const FILLED := ["prepare", "open", "pass"] ## as etapas que o anel conta; a chegada já é do outro lado
const GAP := 0.09 ## radianos entre uma etapa e outra
const LEAST_SHARE := 0.14 ## a etapa curta ainda é um pedaço que se vê
const BREAK_S := 0.6
const WIDE := 460.0

var app
var step := "prepare"
var part := 0.0 ## quanto da etapa já passou (0..1)
var step_label: Label
var risk_label: Label
var notes: Label
var hint: Label
var spans: Array = [] ## [{step, from, to}] em radianos, do alto para a direita
var middle := Vector2.ZERO
var radius := 120.0
var _broken := -1.0


func _init(p_app) -> void:
	app = p_app
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	step_label = _line(24, Kit.GOLD)
	risk_label = _line(17, Color.WHITE)
	notes = _line(16, Color(1, 1, 1, 0.86))
	hint = _line(17, Color.WHITE)


func _line(size: int, color: Color) -> Label:
	var label := Kit.title("", size, self, color)
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	label.add_theme_color_override("font_outline_color", Color(0.01, 0.015, 0.04, 0.85))
	label.add_theme_constant_override("outline_size", 6)
	label.custom_minimum_size.x = WIDE
	return label


## Quanto do anel é de cada etapa: o tempo dela, sem nenhuma sumir.
func set_steps(steps: Array) -> void:
	var timed: Array = steps.filter(func(s): return String(s.step) in FILLED and int(s.ms) > 0)
	if timed.is_empty():
		timed = [{"step": "prepare", "ms": 1}]
	var whole: float = timed.reduce(func(sum, s): return sum + float(s.ms), 0.0)
	var shares: Array = timed.map(func(s): return maxf(float(s.ms) / whole, LEAST_SHARE))
	var total: float = shares.reduce(func(a, b): return a + b, 0.0)
	spans = []
	var at := -PI / 2.0
	for i in timed.size():
		var wide: float = TAU * shares[i] / total
		spans.append({"step": String(timed[i].step), "from": at + GAP / 2.0, "to": at + wide - GAP / 2.0})
		at += wide


## Desistiu ou quebrou: o anel se parte e some.
func break_up() -> void:
	_broken = 0.0
	for label in [risk_label, notes, hint]:
		label.visible = false


func broken() -> bool:
	return _broken >= 0.0


func _process(delta: float) -> void:
	if _broken >= 0.0:
		_broken += delta / BREAK_S
		modulate.a = clampf(1.0 - _broken, 0.0, 1.0)
	else:
		_follow()
	queue_redraw()


## Em volta do corpo; na primeira pessoa, ou sem corpo à vista, em volta da mira.
func _follow() -> void:
	var goal := size / 2.0
	var wide := size.y * 0.2
	var camera: Camera3D = app.rig.camera
	var actor = app.player_actor()
	if actor != null and app.rig.mode != app.rig.FIRST and camera != null and camera.is_inside_tree() and not camera.is_position_behind(actor.global_position):
		var foot := camera.unproject_position(actor.global_position)
		var head := camera.unproject_position(actor.global_position + Vector3.UP * Grid.units(1.8))
		goal = (foot + head) / 2.0
		wide = foot.distance_to(head) * 0.62
	radius = clampf(wide, 84.0, size.y * 0.27)
	middle = Vector2(clampf(goal.x, WIDE / 2.0, maxf(size.x - WIDE / 2.0, WIDE / 2.0)), clampf(goal.y, radius + 86.0, maxf(size.y - radius - 122.0, radius + 86.0)))
	_place(step_label, middle.y - radius - 62.0)
	var y := middle.y + radius + 14.0
	for label: Label in [risk_label, notes, hint]:
		if label.text != "":
			_place(label, y)
			y += label.get_combined_minimum_size().y + 2.0


func _place(label: Label, y: float) -> void:
	label.size = Vector2(WIDE, label.get_combined_minimum_size().y)
	label.position = Vector2(middle.x - WIDE / 2.0, y)


func _draw() -> void:
	var away := maxf(_broken, 0.0) * 46.0
	var reached := false
	for span in spans:
		var centre: Vector2 = middle + Vector2.from_angle((span.from + span.to) / 2.0) * away
		draw_arc(centre, radius, span.from, span.to, 48, Color(0.02, 0.03, 0.08, 0.55), 11.0, true)
		draw_arc(centre, radius, span.from, span.to, 48, Color(1, 1, 1, 0.26), 5.0, true)
		if span.step == step:
			reached = true
			if part > 0.0:
				var to: float = lerpf(span.from, span.to, part)
				draw_arc(centre, radius, span.from, to, 48, Kit.ERROR if broken() else Kit.GOLD, 7.0, true)
				draw_circle(centre + Vector2.from_angle(to) * radius, 7.0, Color.WHITE if not broken() else Kit.ERROR)
		elif not reached:
			draw_arc(centre, radius, span.from, span.to, 48, Kit.ERROR if broken() else Kit.GOLD, 7.0, true)
