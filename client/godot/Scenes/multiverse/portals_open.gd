extends Node
## #1453: os portais abertos que o corpo vê, no lugar em que o motor diz que estão e só enquanto ele diz que estão abertos. Quem anda até um deles viaja: é o
## motor que percebe o passo para dentro. Sem portal à vista não há nó desenhado nem pedido.

signal crossed(portal: Dictionary) ## o corpo passou por ele: o mundo começa a correr
signal closed_unused() ## o que ele abriu se fechou sem ninguém passar

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Grid := preload("res://Scenes/grid.gd")
const Glow := preload("res://Scenes/multiverse/passage_glow.gd")
const PortalDoor := preload("res://Scenes/multiverse/portal_door.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const POLL_S := 0.25
const EDGE := 64.0 ## da borda da tela até a marca
const MIDDLE := 1.2 ## a altura do meio do portal

var app
var data
var player := ""
var universe := "" ## o mundo em que eles estão: a resposta de outro quer dizer que o corpo já passou
var open := {} ## número -> {view, effect}
var line: Label
var mark: Control ## na borda da tela, aponta para o portal que ele abriu e não vê
var _asked := false
var _since := 0.0
var _at_ms := 0.0
var _heard_ms := 0
var _gone := false ## já passou: o resto é do outro lado


func setup(p_app, p_data, p_player: String) -> void:
	name = "PortalsOpen"
	app = p_app
	data = p_data
	player = p_player
	universe = String(data.current().get("id", ""))
	var layer := CanvasLayer.new()
	layer.layer = 39
	add_child(layer)
	var frame := Control.new()
	frame.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	frame.mouse_filter = Control.MOUSE_FILTER_IGNORE
	layer.add_child(frame)
	line = Kit.title("", 20, frame, Color.WHITE)
	line.set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP)
	line.anchor_left = 0.2
	line.anchor_right = 0.8
	line.offset_left = 0
	line.offset_right = 0
	line.offset_top = 96
	line.mouse_filter = Control.MOUSE_FILTER_IGNORE
	line.add_theme_color_override("font_outline_color", Color(0.02, 0.02, 0.06, 0.85))
	line.add_theme_constant_override("outline_size", 7)
	mark = _arrow()
	frame.add_child(mark)


static func _arrow() -> Control:
	var arrow := Control.new()
	arrow.mouse_filter = Control.MOUSE_FILTER_IGNORE
	arrow.visible = false
	for look in [[1.0, Color(0.02, 0.02, 0.06, 0.85)], [0.72, Color.WHITE]]:
		var shape := Polygon2D.new()
		shape.polygon = PackedVector2Array([Vector2(26, 0), Vector2(-16, 22), Vector2(-7, 0), Vector2(-16, -22)])
		shape.scale = Vector2.ONE * look[0]
		shape.color = look[1]
		arrow.add_child(shape)
	return arrow


## O que o motor conta agora (a resposta de `/multiverse/crossing`, peça quem pedir).
func hear(body: Dictionary) -> void:
	if _gone:
		return
	_at_ms = float(body.get("atMs", 0))
	_heard_ms = Time.get_ticks_msec()
	var mine: Variant = body.get("mine")
	var there := String(body.get("universeId", ""))
	if universe == "":
		universe = there
	if bool(body.get("leaving", false)) or mine is Dictionary and String(mine.step) == "pass" or there != "" and there != universe:
		_gone = true
		var through := nearest()
		for number in open:
			_shut(open[number])
		open = {}
		line.visible = false
		mark.visible = false
		crossed.emit(through)
		return
	var seen := {}
	for view in body.get("portals", []):
		var number := int(view.number)
		seen[number] = open.get(number, {"view": view, "effect": 0})
		seen[number].view = view
		if seen[number].effect == 0:
			seen[number].effect = _draw(view)
	var unused := false
	for number in open:
		if not seen.has(number):
			unused = unused or _waits(open[number].view)
			_shut(open[number])
	open = seen
	if unused:
		closed_unused.emit()


static func _waits(view: Dictionary) -> bool:
	return bool(view.mine) and not bool(view.used)


## O que ele abriu ainda espera por ele?
func waiting() -> bool:
	return open.values().any(func(one): return _waits(one.view))


## O portal mais perto do corpo ({} = nenhum).
func nearest() -> Dictionary:
	var me = app.player_actor()
	var best := {}
	var far := INF
	for one in open.values():
		var away: float = place(one.view).distance_to(me.position) if me != null else 0.0
		if away < far:
			far = away
			best = one.view
	return best


## O meio da célula dele, no chão ou no andar em que se abriu.
func place(view: Dictionary) -> Vector3:
	var at := (Vector2(int(view.x), int(view.y)) + Vector2(0.5, 0.5)) * Grid.CELL
	var y: float = app.world_view.ground_at(Vector3(at.x, 0, at.y))
	if is_nan(y):
		y = Grid.lift_at(at.x, at.y)
	return Vector3(at.x, y + int(view.floor) * Grid.floor_height(), at.y)


func _draw(view: Dictionary) -> int:
	var actor = app.player_actor()
	if actor == null or PortalDoor.layer_of(app) == null:
		return 0
	return app.power_layer.play_data(Presentation.parse({"effects": [PortalDoor.LOOK]}).effects[PortalDoor.LOOK.id], {"actor": actor, "to": place(view), "loop": true})


func _shut(one: Dictionary) -> void:
	if one.effect != 0 and is_instance_valid(app) and app.power_layer != null and is_instance_valid(app.power_layer):
		app.power_layer.stop(one.effect)
	one.effect = 0


func _process(delta: float) -> void:
	line.visible = not _gone and not app.modal.active and not app.toasts.held
	line.text = _say()
	_point()
	_since += delta
	if _gone or _asked or _since < POLL_S or open.is_empty():
		return
	_asked = true
	_since = 0.0
	var response: Dictionary = await data.crossing(player)
	_asked = false
	if is_inside_tree() and response.ok:
		hear(response.body)


## Uma linha só: o que fazer e quanto tempo resta.
func _say() -> String:
	var view := nearest()
	if view.is_empty():
		return ""
	var left := ceili((float(view.closesMs) - _at_ms - (Time.get_ticks_msec() - _heard_ms) * Glow.rate(app)) / 1000.0)
	if left <= 0:
		return "O portal está se fechando"
	if not _waits(view):
		return "O portal ainda está aberto · fecha em %d s" % left
	var me = app.player_actor()
	var gap: Vector3 = place(view) - me.position if me != null else Vector3.ZERO
	return "Ande até o portal%s · fecha em %d s" % [side(app.rig.view_yaw, Vector2(gap.x, gap.z)), left]


## A marca na borda: só com o portal dele à espera e fora da tela.
func _point() -> void:
	var view := nearest()
	var eye: Camera3D = app.rig.camera
	var found := {}
	if line.visible and not view.is_empty() and _waits(view) and eye != null and eye.is_inside_tree():
		var middle := place(view) + Vector3.UP * MIDDLE
		found = edge(mark.get_viewport_rect().size, eye.unproject_position(middle), eye.global_transform.affine_inverse() * middle)
	mark.visible = not found.is_empty()
	if mark.visible:
		mark.position = found.at
		mark.rotation = found.turn


## Onde fica a marca e para onde aponta; {} = o portal está à vista. `local`: o portal visto da câmera (z para trás).
static func edge(size: Vector2, at: Vector2, local: Vector3) -> Dictionary:
	if local.z < 0.0 and Rect2(Vector2.ZERO, size).has_point(at):
		return {}
	var way := at - size / 2.0 if local.z < 0.0 else Vector2(local.x, maxf(local.z, 0.01)) # às costas: embaixo, do lado em que se vira mais depressa
	var room := (size / 2.0 - Vector2.ONE * EDGE).max(Vector2.ONE)
	way *= minf(room.x / maxf(absf(way.x), 0.001), room.y / maxf(absf(way.y), 0.001))
	return {"at": size / 2.0 + way, "turn": way.angle()}


## Para onde olha quem vê o mundo com esse giro, e de quão longe do corpo: do olho até ele, em centésimos de célula.
static func facing(yaw: float, back := 1.0) -> Vector2i:
	return Vector2i((Vector2(-sin(yaw), -cos(yaw)) * 100.0 * back).round())


## Para que lado de quem olha ele está; "" = já à frente. Ele se abre onde há chão livre, e pode ser às costas.
static func side(yaw: float, gap: Vector2) -> String:
	var turn := rad_to_deg(Vector2(-sin(yaw), -cos(yaw)).angle_to(gap)) if gap != Vector2.ZERO else 0.0
	return "" if absf(turn) < 35.0 else ", atrás de você" if absf(turn) > 125.0 else ", à sua direita" if turn > 0.0 else ", à sua esquerda"


func _exit_tree() -> void:
	for one in open.values():
		_shut(one)
	open = {}
