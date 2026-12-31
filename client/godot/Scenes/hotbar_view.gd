extends Control
## #1452: o desenho da barra de atalhos (`hotbar.gd`): os 9 espaços com ícone, número da tecla, quantidade e recarga, e o nome do que está na mão.
## A mesma vista, com `editing`, fica na aba da mochila: arrastar troca, o botão direito tira e o número sobre o que se aponta o põe ali.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const PowerHud := preload("res://Scenes/power/power_hud.gd")
const Icons := preload("res://Scenes/power/power_icons.gd")
const SLOT := 46.0
const GAP := 5.0
const PAD := 7.0
const NAME_H := 20.0
const GOLD := Color("ffe9a6")

var bar: Node = null ## hotbar.gd
var editing := false
var _boxes: Array[StyleBoxFlat] = []


func _init(p_bar: Node, p_editing := false) -> void:
	bar = p_bar
	editing = p_editing
	name = "HotbarView"
	mouse_filter = Control.MOUSE_FILTER_STOP if editing else Control.MOUSE_FILTER_IGNORE
	custom_minimum_size = Vector2(PlayPrefs.SLOTS * (SLOT + GAP) - GAP + PAD * 2.0, SLOT + PAD * 2.0 + NAME_H)
	for look in [[Color(0.05, 0.06, 0.09, 0.78), 0, Color.TRANSPARENT], [Color(0.12, 0.14, 0.19, 0.92), 1, Color(1, 1, 1, 0.16)], [Color(0.24, 0.2, 0.1, 0.96), 3, GOLD]]:
		var box := StyleBoxFlat.new()
		box.bg_color = look[0]
		box.set_corner_radius_all(9)
		box.set_border_width_all(look[1])
		box.border_color = look[2]
		_boxes.append(box)
	bar.changed.connect(queue_redraw)
	set_process(false)


func slot_rect(i: int) -> Rect2:
	return Rect2(PAD + i * (SLOT + GAP), NAME_H + PAD, SLOT, SLOT)


func slot_at(at: Vector2) -> int:
	for i in PlayPrefs.SLOTS:
		if slot_rect(i).grow(GAP / 2.0).has_point(at):
			return i
	return -1


## O que está na mão, dito em cima da barra; sem nada, as mãos livres.
func title() -> String:
	var slot: String = bar.current()
	if slot == "":
		return "Mãos livres" if bar.chosen >= 0 else ""
	var shown: Dictionary = bar.entry_of(slot)
	return "%s · %s" % [shown.title, String(shown.why).to_lower()] if shown.dim and shown.why != "" and shown.ready_ms <= 0.0 else shown.title


func _process(_delta: float) -> void:
	queue_redraw()


func _draw() -> void:
	var font := get_theme_default_font()
	draw_style_box(_boxes[0], Rect2(0, NAME_H, size.x if size.x > 0.0 else custom_minimum_size.x, SLOT + PAD * 2.0))
	var moving := false
	for i in PlayPrefs.SLOTS:
		var rect := slot_rect(i)
		var shown: Dictionary = bar.entry(i)
		var on: bool = i == bar.chosen and bar.loose == ""
		draw_style_box(_boxes[2 if on else 1], rect)
		if not shown.is_empty():
			moving = _draw_entry(shown, rect, font) or moving
		var key := PlayPrefs.key_name(PlayPrefs.code("slot_%d" % (i + 1)))
		draw_string_outline(font, rect.position + Vector2(5, 14), key, HORIZONTAL_ALIGNMENT_LEFT, SLOT - 8.0, 12, 4, Color(0, 0, 0, 0.85))
		draw_string(font, rect.position + Vector2(5, 14), key, HORIZONTAL_ALIGNMENT_LEFT, SLOT - 8.0, 12, GOLD if on else Color(1, 1, 1, 0.8))
	var text: String = tr(title() if bar.said == "" or editing else bar.said)
	if text != "":
		draw_string_outline(font, Vector2(0, NAME_H - 5.0), text, HORIZONTAL_ALIGNMENT_CENTER, custom_minimum_size.x, 15, 5, Color(0, 0, 0, 0.85))
		draw_string(font, Vector2(0, NAME_H - 5.0), text, HORIZONTAL_ALIGNMENT_CENTER, custom_minimum_size.x, 15, Color.WHITE if bar.said == "" or editing else PowerHud.WARN)
	if is_processing() != moving:
		set_process(moving) # só a recarga e a carga correndo pedem quadro


## Verdadeiro = algo nele corre.
func _draw_entry(shown: Dictionary, rect: Rect2, font: Font) -> bool:
	var alpha := 0.34 if shown.dim or shown.ready_ms > 0.0 else 1.0
	var tint: Color = shown.colors[0]
	var center := rect.get_center() + Vector2(0, 2)
	match String(shown.kind):
		"form":
			Icons.figure(self, center, SLOT * 0.34, tint, alpha, true)
		"item":
			_draw_item(shown.thing, center, alpha)
		"":
			draw_string(font, center + Vector2(-SLOT / 2.0, 7), "?", HORIZONTAL_ALIGNMENT_CENTER, SLOT, 20, Color(1, 1, 1, alpha))
		_:
			Icons.draw(self, shown.kind, center, SLOT * 0.31, shown.colors, alpha)
	if shown.get("active", false):
		draw_circle(rect.end - Vector2(8, 8), 4.0, Color("7fd68a"))
	if shown.count >= 0:
		var many := str(shown.count)
		draw_string_outline(font, Vector2(rect.position.x, rect.end.y - 5.0), many, HORIZONTAL_ALIGNMENT_RIGHT, SLOT - 5.0, 13, 4, Color(0, 0, 0, 0.85))
		draw_string(font, Vector2(rect.position.x, rect.end.y - 5.0), many, HORIZONTAL_ALIGNMENT_RIGHT, SLOT - 5.0, 13, Color(1, 1, 1, maxf(alpha, 0.6)))
	var charge := _charge(shown.slot)
	if charge >= 0.0: # #1452: carregando: o anel fecha quando está pronto para soltar
		draw_arc(rect.get_center(), SLOT * 0.44, -PI / 2.0, -PI / 2.0 + TAU * charge, 32, tint.lightened(0.4), 4.0, true)
	if shown.ready_ms <= 0.0:
		return charge >= 0.0
	var part := clampf(shown.ready_ms / maxf(shown.total_ms, 1.0), 0.0, 1.0)
	draw_rect(Rect2(rect.position + Vector2(1, 1 + (SLOT - 2.0) * (1.0 - part)), Vector2(SLOT - 2.0, (SLOT - 2.0) * part)), Color(0, 0, 0, 0.5))
	var left := PowerHud.seconds(shown.ready_ms)
	draw_string_outline(font, center + Vector2(-SLOT / 2.0, 6), left, HORIZONTAL_ALIGNMENT_CENTER, SLOT, 15, 5, Color(0, 0, 0, 0.85))
	draw_string(font, center + Vector2(-SLOT / 2.0, 6), left, HORIZONTAL_ALIGNMENT_CENTER, SLOT, 15, Color.WHITE)
	return true


## 0..1 do preparo do poder segurado neste espaço; -1 = não está sendo segurado.
func _charge(slot: String) -> float:
	var play = bar.hud.power_play if bar.hud != null else null
	if play == null or not is_instance_valid(play) or play.grip == "" or slot != bar.POWER + play.grip:
		return -1.0
	var windup: float = play.view.find(play.grip).get("windup_ms", 0.0)
	return 1.0 if windup <= 0.0 else clampf((Time.get_ticks_msec() - play.grip_at) * play.view.rate / windup, 0.02, 1.0)


## As cores e os desenhos por tipo (`hotbar.gd.thing_of`); tipo que esta versão não conhece é o embrulho.
const THINGS := {"drink": Color("9fd0ff"), "food": Color("e3ab5c"), "meat": Color("d5675a"), "fish": Color("8fc3cf"), "fuel": Color("b07a45"),
	"wood": Color("b07a45"), "stone": Color("a9afb8"), "cloth": Color("d8c7a0"), "light": Color("ffd76a")}


func _draw_item(thing: String, at: Vector2, alpha: float) -> void:
	var r := SLOT * 0.24
	var color := Color(THINGS.get(thing, Color("e0a43a")), alpha)
	var dark := color.darkened(0.3)
	match thing:
		"drink":
			draw_circle(at + Vector2(0, r * 0.3), r * 0.75, color)
			draw_colored_polygon(PackedVector2Array([at + Vector2(0, -r * 1.2), at + Vector2(r * 0.68, r * 0.02), at + Vector2(-r * 0.68, r * 0.02)]), color)
		"food": # o pão
			draw_circle(at + Vector2(-r * 0.45, 0), r * 0.7, color)
			draw_circle(at + Vector2(r * 0.45, 0), r * 0.7, color)
			draw_rect(Rect2(at + Vector2(-r * 1.15, 0), Vector2(r * 2.3, r * 0.75)), color)
			for x in [-0.55, 0.0, 0.55]:
				draw_line(at + Vector2(r * (x - 0.12), -r * 0.35), at + Vector2(r * (x + 0.12), r * 0.15), dark, 2.0, true)
		"meat": # o pernil com o osso
			draw_line(at + Vector2(r * 0.2, r * 0.2), at + Vector2(r, r), Color(0.95, 0.92, 0.85, alpha), 4.0, true)
			draw_circle(at + Vector2(r, r), 3.0, Color(0.95, 0.92, 0.85, alpha))
			draw_circle(at + Vector2(-r * 0.2, -r * 0.2), r * 0.85, color)
		"fish":
			draw_colored_polygon(PackedVector2Array([at + Vector2(-r * 1.1, 0), at + Vector2(-r * 0.3, -r * 0.6), at + Vector2(r * 0.6, 0), at + Vector2(-r * 0.3, r * 0.6)]), color)
			draw_colored_polygon(PackedVector2Array([at + Vector2(r * 0.4, 0), at + Vector2(r * 1.15, -r * 0.6), at + Vector2(r * 1.15, r * 0.6)]), dark)
			draw_circle(at + Vector2(-r * 0.65, -r * 0.08), 1.6, Color(0, 0, 0, alpha))
		"fuel", "wood": # a lenha e a tora: três cortadas; a madeira de obra, tábuas
			if thing == "wood":
				for y in [-0.75, -0.1, 0.55]:
					draw_rect(Rect2(at + Vector2(-r * 1.1, r * y), Vector2(r * 2.2, r * 0.48)), color if y != -0.1 else dark)
			else:
				for spot in [Vector2(-0.52, 0.45), Vector2(0.52, 0.45), Vector2(0, -0.45)]:
					draw_circle(at + spot * r, r * 0.5, dark)
					draw_circle(at + spot * r, r * 0.34, color.lightened(0.25))
		"stone":
			draw_colored_polygon(PackedVector2Array([at + Vector2(-r, r * 0.7), at + Vector2(-r * 0.7, -r * 0.4), at + Vector2(0, -r * 0.85), at + Vector2(r * 0.8, -r * 0.3), at + Vector2(r, r * 0.7)]), color)
			draw_colored_polygon(PackedVector2Array([at + Vector2(0, -r * 0.85), at + Vector2(r * 0.8, -r * 0.3), at + Vector2(r, r * 0.7), at + Vector2(r * 0.15, r * 0.7)]), dark)
		"cloth": # o novelo
			draw_circle(at, r * 0.9, color)
			for turn in [0.0, 0.7, 1.4]:
				draw_arc(at + Vector2(r * 0.35, 0).rotated(turn), r * 0.55, turn + 1.6, turn + 4.6, 12, dark, 1.6, true)
		"light": # a vela
			draw_rect(Rect2(at + Vector2(-r * 0.32, -r * 0.15), Vector2(r * 0.64, r * 1.15)), Color(0.95, 0.92, 0.85, alpha))
			draw_circle(at + Vector2(0, -r * 0.55), r * 0.3, color)
			draw_colored_polygon(PackedVector2Array([at + Vector2(0, -r * 1.25), at + Vector2(r * 0.27, -r * 0.6), at + Vector2(-r * 0.27, -r * 0.6)]), color)
		_: # um embrulho: a coisa sem papel próprio (o nome e o número dizem qual)
			draw_colored_polygon(PackedVector2Array([at + Vector2(-r, -r * 0.5), at + Vector2(0, -r), at + Vector2(r, -r * 0.5), at + Vector2(0, 0)]), color.lightened(0.25))
			draw_colored_polygon(PackedVector2Array([at + Vector2(-r, -r * 0.5), at, at + Vector2(0, r), at + Vector2(-r, r * 0.5)]), color)
			draw_colored_polygon(PackedVector2Array([at + Vector2(r, -r * 0.5), at, at + Vector2(0, r), at + Vector2(r, r * 0.5)]), color.darkened(0.25))


## --- arrumar: só na mochila ----------------------------------------------------------------------------------------------------------------------

func _gui_input(event: InputEvent) -> void:
	if not editing or not event is InputEventMouseButton or not event.pressed:
		return
	var i := slot_at(event.position)
	if i >= 0 and event.button_index == MOUSE_BUTTON_RIGHT:
		bar.remove(i)
		accept_event()


func _get_drag_data(at: Vector2) -> Variant:
	var i := slot_at(at) if editing else -1
	if i < 0 or bar.slots[i] == "":
		return null
	set_drag_preview(preview(bar.entry(i).title))
	return {"slot": bar.slots[i], "from": i}


func _can_drop_data(at: Vector2, data: Variant) -> bool:
	return editing and data is Dictionary and data.has("slot") and slot_at(at) >= 0


func _drop_data(at: Vector2, data: Variant) -> void:
	var i := slot_at(at)
	if data.has("from"):
		bar.swap(int(data.from), i)
	else:
		bar.put(i, data.slot)


func _get_tooltip(at: Vector2) -> String:
	var i := slot_at(at) if editing else -1
	return "" if i < 0 or bar.slots[i] == "" else "%s\nArraste para trocar de lugar · botão direito tira" % bar.entry(i).title


static func preview(text: String) -> Control:
	var label := Label.new()
	label.text = text
	label.add_theme_color_override("font_outline_color", Color.BLACK)
	label.add_theme_constant_override("outline_size", 6)
	return label
