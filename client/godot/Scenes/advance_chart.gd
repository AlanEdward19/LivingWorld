extends Control
## #1466: o gráfico do resumo de «Avançar até»: em cima, quanta gente havia; embaixo, quem nasceu (para cima) e quem morreu (para baixo) desde o ponto anterior.
## São duas medidas com escalas próprias, por isso duas faixas e não dois eixos na mesma. O mouse diz a data e os números do ponto.

const NumText := preload("res://Scenes/num_text.gd")
const LINE_COLOR := Color("338ced")
const BIRTH_COLOR := Color("338ced")
const DEATH_COLOR := Color("e76624")
const INK := Color("eef2f7")
const FAINT := Color(1, 1, 1, 0.16)
const LEFT := 64.0 ## px dos números do eixo
const TITLE := 20.0
const GAP := 10.0
const SPLIT := 0.55 ## a parte da altura que é da faixa de cima

var points: Array = [] ## [{atMs, people, births, deaths}]
var date_of: Callable = func(ms: float) -> String: return str(ms)
var hovered := -1


func _init() -> void:
	custom_minimum_size = Vector2(520, 220)
	mouse_filter = Control.MOUSE_FILTER_STOP
	mouse_exited.connect(func(): _hover(-1))


func show_points(list: Array) -> void:
	points = list
	hovered = -1
	queue_redraw()


## A faixa de cima e a de baixo, sem título nem eixo.
func bands() -> Array:
	var width := maxf(size.x - LEFT - 8.0, 1.0)
	var top := (size.y - GAP) * SPLIT
	return [Rect2(LEFT, TITLE, width, maxf(top - TITLE, 1.0)), Rect2(LEFT, top + GAP + TITLE, width, maxf(size.y - top - GAP - TITLE - 4.0, 1.0))]


## O x do ponto, pelo tempo dele: pontos juntados não esticam a linha.
func x_of(index: int) -> float:
	var band: Rect2 = bands()[0]
	var from := float(points[0].atMs)
	return band.position.x + band.size.x * (float(points[index].atMs) - from) / maxf(float(points[-1].atMs) - from, 1.0)


func people_y(index: int) -> float:
	var band: Rect2 = bands()[0]
	return band.end.y - band.size.y * float(points[index].people) / _most("people")


func _most(field: String) -> float:
	return maxf(1.0, points.reduce(func(most: float, p: Dictionary) -> float: return maxf(most, float(p[field])), 0.0))


func nearest(x: float) -> int:
	var best := -1
	for i in points.size():
		if best < 0 or absf(x_of(i) - x) < absf(x_of(best) - x):
			best = i
	return best


func text_of(index: int) -> String:
	var p: Dictionary = points[index]
	return "%s\n%s pessoas\n%s nasceram, %s morreram" % [date_of.call(float(p.atMs)), NumText.integer(int(p.people)), NumText.integer(int(p.births)), NumText.integer(int(p.deaths))]


func _gui_input(event: InputEvent) -> void:
	if event is InputEventMouseMotion:
		_hover(nearest(event.position.x))


func _hover(index: int) -> void:
	if index == hovered:
		return
	hovered = index
	tooltip_text = text_of(index) if index >= 0 else ""
	queue_redraw()


func _draw() -> void:
	if points.size() < 2:
		return
	var font := get_theme_default_font()
	var bands_now := bands()
	var top: Rect2 = bands_now[0]
	var low: Rect2 = bands_now[1]
	draw_string(font, Vector2(LEFT, 14), "Gente no mundo", HORIZONTAL_ALIGNMENT_LEFT, -1, 13, INK)
	_axis(font, top.position.y, NumText.integer(int(_most("people"))))
	_axis(font, top.end.y, "0")
	var line := PackedVector2Array()
	for i in points.size():
		line.append(Vector2(x_of(i), people_y(i)))
	draw_polyline(line, LINE_COLOR, 2.0, true)

	var most := maxf(_most("births"), _most("deaths"))
	var middle := low.get_center().y
	var half := low.size.y * 0.5
	var title_y := low.position.y - 6.0
	_key(font, Vector2(LEFT, title_y), BIRTH_COLOR, "Nasceram")
	_key(font, Vector2(LEFT + 100, title_y), DEATH_COLOR, "Morreram")
	_axis(font, low.position.y, NumText.integer(int(most)))
	_axis(font, middle, "0")
	for i in range(1, points.size()): # o ponto 0 é o começo: nada se passou ainda
		var wide := clampf(x_of(i) - x_of(i - 1) - 2.0, 1.0, 14.0)
		var x := x_of(i) - wide
		var up := half * float(points[i].births) / most
		var down := half * float(points[i].deaths) / most
		if up > 0.0:
			draw_rect(Rect2(x, middle - 1.0 - up, wide, up), BIRTH_COLOR)
		if down > 0.0:
			draw_rect(Rect2(x, middle + 1.0, wide, down), DEATH_COLOR)
	if hovered >= 0 and hovered < points.size():
		var at := x_of(hovered)
		draw_line(Vector2(at, top.position.y), Vector2(at, low.end.y), Color(1, 1, 1, 0.45), 1.0)
		draw_circle(Vector2(at, people_y(hovered)), 5.0, INK)
		draw_circle(Vector2(at, people_y(hovered)), 4.0, LINE_COLOR)


func _axis(font: Font, y: float, text: String) -> void:
	draw_line(Vector2(LEFT, y), Vector2(size.x - 8.0, y), FAINT, 1.0)
	draw_string(font, Vector2(0, y + 5.0), text, HORIZONTAL_ALIGNMENT_RIGHT, LEFT - 8.0, 12, Color(INK, 0.8))


func _key(font: Font, at: Vector2, color: Color, text: String) -> void:
	draw_rect(Rect2(at.x, at.y - 9.0, 10, 10), color)
	draw_string(font, at + Vector2(15, 0), text, HORIZONTAL_ALIGNMENT_LEFT, -1, 13, INK)
