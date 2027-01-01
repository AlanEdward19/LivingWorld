extends Control
## #695: as etapas da colisão numa linha, do começo ao choque, com onde se está. Desenhada uma vez por mudança, nunca por quadro.

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Words := preload("res://Scenes/multiverse/multiverse_text.gd")
const COLORS := [Color("7f9bd8"), Color("c58be0"), Color("ff8a6b")]
const HEIGHT := 74.0
const LINE_Y := 30.0

var marks: Array = [] ## {at: 0..1, name, atMs}
var progress := 0.0
var _calendar := {}
var _end_ms := 0


func _ready() -> void:
	custom_minimum_size.y = HEIGHT


func show_stages(incursion: Dictionary, calendar: Dictionary) -> void:
	_calendar = calendar
	_end_ms = int(incursion.deadlineMs)
	var start := int(incursion.startMs)
	var length := maxf(1.0, _end_ms - start)
	marks = incursion.stages.map(func(s): return {"at": clampf((int(s.atMs) - start) / length, 0.0, 1.0), "name": String(s.name), "atMs": int(s.atMs)})
	progress = clampf(float(incursion.progress), 0.0, 1.0)
	queue_redraw()


func _draw() -> void:
	var font := get_theme_default_font()
	var wide := size.x - 24.0
	for i in marks.size():
		var from: float = marks[i].at
		var to: float = marks[i + 1].at if i + 1 < marks.size() else 1.0
		var color: Color = COLORS[mini(i, COLORS.size() - 1)]
		draw_line(Vector2(12 + from * wide, LINE_Y), Vector2(12 + to * wide, LINE_Y), Color(color, 0.28), 10.0)
		if progress > from:
			draw_line(Vector2(12 + from * wide, LINE_Y), Vector2(12 + minf(progress, to) * wide, LINE_Y), color, 10.0)
		draw_string(font, Vector2(12 + from * wide, LINE_Y - 13), tr(marks[i].name), HORIZONTAL_ALIGNMENT_LEFT, (to - from) * wide - 8.0, 16, Color.WHITE if progress >= from and progress < to else Kit.SOFT)
		draw_string(font, Vector2(12 + from * wide, LINE_Y + 28), tr(Words.short_date(marks[i].atMs, _calendar)), HORIZONTAL_ALIGNMENT_LEFT, (to - from) * wide - 8.0, 13, Kit.SOFT)
	draw_string(font, Vector2(12 + wide * 0.8, LINE_Y + 28), tr("choque: %s" % Words.short_date(_end_ms, _calendar)), HORIZONTAL_ALIGNMENT_RIGHT, wide * 0.2, 13, COLORS[-1])
	draw_circle(Vector2(12 + progress * wide, LINE_Y), 9.0, Color.WHITE)
	draw_circle(Vector2(12 + progress * wide, LINE_Y), 5.0, COLORS[-1])
