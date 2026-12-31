extends VBoxContainer
## #1435: a vida do personagem em capítulos, no alto da aba "Metas", e o cartaz que abre cada capítulo. Só mostra o que o motor diz
## (`GET /players/{id}/campaign`): o que já aconteceu, o que falta e onde. Nada prende: fazer fora da ordem conta, e largar não custa.

const Goals := preload("res://Scenes/goals_panel.gd")
const EVERY_S := 8.0
const BANNER_S := 7.0
const GOLD := Color("ffe9a6")
const SOFT := Color(1, 1, 1, 0.68)
const OK := Color("8fdc9a")

var hud ## player_hud.gd
var chapters: Array = []
var at := -1 ## o capítulo de agora
var body := -2 ## a pessoa de quem são os capítulos
var banner: PanelContainer
var asking := false
var _clock := EVERY_S
var _fade: Tween
var _shown := 0


## Chamado a cada volta das metas (`player_hud.gd`): cria o livro na primeira e o mantém em dia.
static func follow(p_hud, delta: float) -> void:
	if p_hud.frame == null or p_hud.api == null:
		return
	var book = p_hud.frame.get_meta("campaign_book") if p_hud.frame.has_meta("campaign_book") else null
	if not is_instance_valid(book):
		var page: Control = p_hud.frame.goals
		if not page.get_parent() is VBoxContainer:
			return # a página ainda não está na janela da pessoa
		book = new()
		book.hud = p_hud
		book.name = "campaign"
		p_hud.frame.set_meta("campaign_book", book)
		page.get_parent().add_child(book)
		page.get_parent().move_child(book, page.get_index())
		page.visibility_changed.connect(book.sync)
	book.step(delta)


func _init() -> void:
	visible = false
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	add_theme_constant_override("separation", 6)


func step(delta: float) -> void:
	if body != int(hud.npc_id): # outro corpo, outra vida
		body = int(hud.npc_id)
		chapters = []
		at = -1
		_clock = EVERY_S
		_fill()
	_clock += delta
	if _clock < EVERY_S or asking:
		return
	_clock = 0.0
	await ask()


func ask() -> void:
	asking = true
	var who := body
	var path := "/players/%s/campaign" % String(hud.player_id).uri_encode()
	var response: Dictionary = await hud.api.transport.request("GET", path, null, hud.api._player_headers())
	asking = false
	if who != body or int(response.get("status", 0)) != 200 or not response.get("body") is Dictionary:
		return
	take(response.body)


func take(reply: Dictionary) -> void:
	var before := at
	chapters = reply.get("chapters", []) if reply.get("chapters") is Array else []
	if chapters.is_empty():
		_clock = -60.0 # este corpo vive sem capítulos: pergunta de novo só de vez em quando (o poder da história pode chegar)
		at = -1
	else:
		at = int(reply.get("at", 0))
	if at >= 0 and at != before and (before >= 0 or fresh()):
		_announce(before)
	_fill()


## A história ainda não começou: só então o cartaz do capítulo aparece ao abrir o jogo. Quem volta a um mundo não o vê de novo.
func fresh() -> bool:
	return at == 0 and not (chapters[0].get("goals", []) as Array).any(func(g: Dictionary) -> bool: return bool(g.get("done", false)) or float(g.get("count", 0.0)) > 0.0)


## "Capítulo 2: Um de nós"; com a história toda vivida, o fim.
func title_of(i: int) -> String:
	return "Capítulo %d: %s" % [i + 1, String(chapters[i].name)] if i < chapters.size() else "A história seguiu: agora ela é toda sua"


func _announce(before: int) -> void:
	if not is_instance_valid(banner):
		banner = PanelContainer.new()
		var style := StyleBoxFlat.new()
		style.bg_color = Color(0.05, 0.06, 0.09, 0.9)
		style.set_corner_radius_all(12)
		style.set_content_margin_all(18)
		style.border_width_bottom = 3
		style.border_color = GOLD
		banner.add_theme_stylebox_override("panel", style)
		banner.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
		banner.grow_horizontal = Control.GROW_DIRECTION_BOTH
		banner.offset_top = 110
		banner.mouse_filter = Control.MOUSE_FILTER_IGNORE
		hud.frame.add_child(banner)
	for child in banner.get_children():
		banner.remove_child(child)
		child.queue_free()
	var lines := VBoxContainer.new()
	lines.mouse_filter = Control.MOUSE_FILTER_IGNORE
	banner.add_child(lines)
	if before >= 0 and before < chapters.size() and before < at:
		_text(lines, "✓ %s" % String(chapters[before].name), 15, OK, 480)
	_text(lines, title_of(at), 24, GOLD, 480)
	if at < chapters.size():
		_text(lines, String(chapters[at].text), 16, Color.WHITE, 480)
	for child: Label in lines.get_children():
		child.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	banner.modulate.a = 1.0
	banner.visible = true
	if _fade != null:
		_fade.kill()
	_fade = banner.create_tween() # o relógio do cartaz é dele: a tela pausada ou outra aba não o congela
	_fade.tween_interval(BANNER_S - 1.0)
	_fade.tween_property(banner, "modulate:a", 0.0, 1.0)
	_fade.tween_callback(banner.hide)


func sync() -> void:
	visible = hud.frame.goals.visible and not chapters.is_empty()


static func goal_text(goal: Dictionary) -> String:
	var text := "%s %s" % ["✓" if bool(goal.get("done", false)) else "○", String(goal.get("text", ""))]
	if bool(goal.get("done", false)):
		return text
	if float(goal.get("times", 1.0)) > 1.0:
		text += " · %d de %d" % [int(goal.get("count", 0)), int(goal.times)]
	var step: Variant = goal.get("step")
	if step is Dictionary:
		var where := Goals.step_text(step)
		if where != "":
			text += " → " + where
	return text


func _fill() -> void:
	sync()
	var now := hash([chapters, at])
	if now == _shown:
		return
	_shown = now
	for child in get_children():
		remove_child(child)
		child.queue_free()
	if chapters.is_empty():
		return
	_text(self, title_of(at), 19, GOLD)
	if at < chapters.size():
		var chapter: Dictionary = chapters[at]
		_text(self, String(chapter.text), 15, Color.WHITE)
		var goals: Array = chapter.get("goals", [])
		if int(chapter.get("needed", goals.size())) < goals.size():
			_text(self, "Faça %d destes, na ordem que quiser:" % int(chapter.needed), 13, SOFT)
		for goal: Dictionary in goals:
			_text(self, goal_text(goal), 15, OK if bool(goal.get("done", false)) else Color.WHITE)
	var past: Array = chapters.slice(0, at).map(func(c: Dictionary) -> String: return String(c.name))
	if not past.is_empty():
		_text(self, "Já vividos: " + ", ".join(past), 13, SOFT)
	_text(self, "Você pode largar a história quando quiser: ela espera.", 13, SOFT)


static func _text(parent: Control, content: String, size: int, color: Color, width := 120.0) -> void:
	var label := Label.new()
	label.text = content
	label.add_theme_font_size_override("font_size", size)
	label.add_theme_color_override("font_color", color)
	label.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	label.custom_minimum_size.x = width
	label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	parent.add_child(label)
