extends VBoxContainer
## #1369: os pedidos de socorro que quem joga ouve ou vê (`alerts`, em `GET /players/{id}/powers`): o que é, a que distância, para que lado e quanto falta. Quem ouve de longe por um poder recebe
## mais. O motor decide quem percebe; aqui só se mostra. Pergunta só enquanto há emergência na cena (`store.emergencies`).

const NumText := preload("res://Scenes/num_text.gd")
const ASK_S := 1.5
const MANY := 3
const TONES := {"ledge": Color("ffd27a"), "plane": Color("ff8a4a")}
const ALARM := Color("ff6b5a")

var app
var alerts: Array = []
var _left := 0.5
var _asking := false
var _told := {} ## ids já anunciados
var _news := -1


static func attach(owner, layer: Node) -> VBoxContainer:
	var made := new()
	made.name = "EmergencyView"
	made.app = owner
	layer.add_child(made)
	return made


func _init() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	offset_top = 102
	add_theme_constant_override("separation", 4)


func _process(delta: float) -> void:
	if app.player_hud == null:
		return
	var some: bool = app.player_hud.is_active and app.store.emergencies.values().any(func(one: Dictionary) -> bool: return one.kind != "flight")
	if not some and alerts.is_empty() and _left <= -30.0:
		return
	var above: Node = get_parent().get_node_or_null("SecretView")
	offset_top = maxf(102.0, maxf((app.player_frame.top_end() if app.player_frame != null else app.toasts.bottom()) + 6.0, above.get_rect().end.y + 6.0 if above != null and above.visible else 0.0))
	_left -= delta
	if not alerts.is_empty():
		_turn()
	if _asking or _left > 0.0 or not app.player_hud.is_active or not some and alerts.is_empty() and _told.is_empty():
		return
	_ask()


func _ask() -> void:
	_asking = true
	var response: Dictionary = await app.api.player_powers(app.player_hud.player_id)
	if not is_inside_tree():
		return
	_asking = false
	_left = ASK_S
	if response.ok and response.body is Dictionary:
		tell(response.body)


func tell(powers: Dictionary) -> void:
	alerts = powers.alerts.slice(0, MANY) if powers.get("alerts") is Array else []
	for one in alerts:
		if not _told.has(int(one.id)):
			_told[int(one.id)] = true
			if app.toasts != null:
				app.toasts.push(String(one.text))
	var news: Variant = powers.get("news")
	if news is Dictionary and int(news.id) != _news:
		_news = int(news.id)
		if app.toasts != null:
			app.toasts.push(String(news.text))
	if alerts.is_empty():
		_told.clear()
	_draw_rows()


func _draw_rows() -> void:
	while get_child_count() > alerts.size():
		var last := get_child(-1)
		remove_child(last)
		last.queue_free()
	while get_child_count() < alerts.size():
		add_child(_row())
	for i in alerts.size():
		var one: Dictionary = alerts[i]
		var row := get_child(i)
		var tone: Color = TONES.get(String(one.kind), ALARM)
		row.get_node("Line/Arrow").add_theme_color_override("font_color", tone)
		row.get_node("Line/Text").text = String(one.text)
		row.get_node("Line/Far").text = far_text(one)
		row.get_node("Line/Far").add_theme_color_override("font_color", tone)
	_turn()


static func far_text(one: Dictionary) -> String:
	var meters := int(one.get("meters", 0))
	var out := "aqui" if meters < 4 else ("%d m" % meters if meters < 1000 else NumText.decimal(meters / 1000.0, 1, false) + " km")
	var high := int(one.get("heightM", 0))
	return out + (" · %d m de altura" % high if high >= 6 else "")


func _row() -> PanelContainer:
	var panel := PanelContainer.new()
	panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	panel.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
	var back := StyleBoxFlat.new()
	back.bg_color = Color(0.09, 0.05, 0.05, 0.72)
	back.set_corner_radius_all(12)
	back.content_margin_left = 12
	back.content_margin_right = 14
	back.content_margin_top = 4
	back.content_margin_bottom = 5
	panel.add_theme_stylebox_override("panel", back)
	var line := HBoxContainer.new()
	line.name = "Line"
	line.add_theme_constant_override("separation", 10)
	panel.add_child(line)
	for part in ["Arrow", "Text", "Far"]:
		var label := Label.new()
		label.name = part
		label.add_theme_font_size_override("font_size", 15)
		line.add_child(label)
	var arrow: Label = line.get_node("Arrow")
	arrow.text = "▲"
	arrow.custom_minimum_size = Vector2(18, 18)
	arrow.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	return panel


## A seta gira com a câmera: para cima é em frente.
func _turn() -> void:
	var eye := get_viewport().get_camera_3d()
	if eye == null:
		return
	var ahead := -eye.global_basis.z
	var facing := atan2(ahead.x, -ahead.z)
	for i in mini(get_child_count(), alerts.size()):
		var arrow: Label = get_child(i).get_node("Line/Arrow")
		arrow.pivot_offset = arrow.size * 0.5
		arrow.rotation = deg_to_rad(float(alerts[i].get("fromDeg", 0.0))) - facing
