extends Control
## #1465: o desenho e a cor de cada assunto da lista de acontecimentos, feitos de traço (a fonte do jogo não tem emoji). O assunto vem da API
## (`told.topic`); um que o cliente não conhece vira um ponto cinza, nunca um erro.

## Na ordem em que o filtro mostra: id da API -> [nome na tela, cor].
const TOPICS := {
	"familia": ["Família", Color("f2a2c0")], "trabalho": ["Trabalho", Color("e6b566")], "crime": ["Crime", Color("f08070")],
	"clima": ["Clima e natureza", Color("8fd08a")], "poderes": ["Poderes", Color("c3a1f5")], "cidade": ["Cidade", Color("8fbdf0")]}
const OTHER := Color("b9c0cc")

var topic := "":
	set(value):
		if value != topic:
			topic = value
			queue_redraw()


func _init(p_topic: String = "") -> void:
	topic = p_topic
	custom_minimum_size = Vector2(18, 18)
	size_flags_vertical = Control.SIZE_SHRINK_BEGIN
	mouse_filter = Control.MOUSE_FILTER_IGNORE


static func color_of(id: String) -> Color:
	return TOPICS[id][1] if TOPICS.has(id) else OTHER


static func name_of(id: String) -> String:
	return TOPICS[id][0] if TOPICS.has(id) else "Outros"


func _draw() -> void:
	var c := color_of(topic)
	draw_set_transform(((size - Vector2(18, 18)) * 0.5).floor())
	match topic:
		"familia": # gente grande e criança
			draw_circle(Vector2(6.5, 5), 2.8, c, true, -1.0, true)
			draw_colored_polygon(PackedVector2Array([Vector2(2, 16), Vector2(3.5, 9.5), Vector2(9.5, 9.5), Vector2(11, 16)]), c)
			draw_circle(Vector2(13.5, 9), 2.1, c, true, -1.0, true)
			draw_colored_polygon(PackedVector2Array([Vector2(12, 16), Vector2(12, 12), Vector2(15.5, 12), Vector2(17, 16)]), c)
		"trabalho": # martelo
			draw_line(Vector2(4, 16), Vector2(11, 7), c, 2.4, true)
			draw_line(Vector2(7, 3), Vector2(15, 10), c, 4.5, true)
		"crime": # aviso
			draw_polyline(PackedVector2Array([Vector2(9, 2), Vector2(16.5, 15.5), Vector2(1.5, 15.5), Vector2(9, 2)]), c, 1.8, true)
			draw_line(Vector2(9, 6.5), Vector2(9, 11), c, 2.0, true)
			draw_circle(Vector2(9, 13.2), 1.1, c)
		"clima": # folha
			draw_colored_polygon(PackedVector2Array([Vector2(3, 14), Vector2(3.5, 8), Vector2(8, 3.5), Vector2(15.5, 2.5), Vector2(14.5, 9.5), Vector2(10, 14)]), c)
			draw_line(Vector2(2, 16), Vector2(11, 7), Color(0.05, 0.06, 0.09, 0.8), 1.3, true)
		"poderes": # estrela
			var points := PackedVector2Array()
			for i in 10:
				points.append(Vector2(9, 9.5) + Vector2.from_angle(-PI / 2 + i * PI / 5) * (8.0 if i % 2 == 0 else 3.4))
			draw_colored_polygon(points, c)
		"cidade": # casa
			draw_colored_polygon(PackedVector2Array([Vector2(1.5, 9), Vector2(9, 2), Vector2(16.5, 9)]), c)
			draw_rect(Rect2(3.5, 9, 4, 7), c)
			draw_rect(Rect2(10.5, 9, 4, 7), c)
			draw_rect(Rect2(3.5, 9, 11, 2.5), c)
		_:
			draw_circle(Vector2(9, 9), 3, c)
