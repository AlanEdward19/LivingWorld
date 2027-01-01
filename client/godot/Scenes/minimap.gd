extends Control
## Minimapa do mundo: terreno, rios, cidades, NPCs visíveis e o ponto de vista da câmera.
## Clicar leva a câmera até lá (só navegação local; nada é enviado ao servidor).
## #225: marca quem você controla ou segue (anel laranja), cada cidade (losango dourado com o nome) e traz uma legenda embaixo.

signal pan_requested(point: Vector3)

const FrameCost := preload("res://Contract/frame_cost.gd")

const SIZE := Vector2(210, 210)
const LEGEND_H := 22.0 ## faixa da legenda, abaixo do mapa
const FOCUS_COLOR := Color("ff9d3b")
const CITY_COLOR := Color("ffcf4a")
const CAMERA_COLOR := Color("5fd0ff")
const LEGEND := [["focus", "você/seguido"], ["city", "cidade"], ["camera", "vista"], ["npc", "pessoas"]]

var store
var camera_target := Vector3.ZERO
var focus_point := Vector3.INF ## #225: onde está quem você controla ou segue (INF = ninguém)
var focus_is_player := false
var playing := false: ## quem joga não vê onde cada um está, e clicar aqui não leva a câmera para longe do corpo
	set(on):
		playing = on
		mouse_filter = Control.MOUSE_FILTER_IGNORE if on else Control.MOUSE_FILTER_STOP
		queue_redraw()
var _texture_rect: TextureRect
var _scale := 1.0
var _origin := Vector2.ZERO


func _init() -> void:
	custom_minimum_size = SIZE + Vector2(0, LEGEND_H)
	size = custom_minimum_size
	mouse_filter = Control.MOUSE_FILTER_STOP
	_texture_rect = TextureRect.new()
	_texture_rect.stretch_mode = TextureRect.STRETCH_SCALE
	_texture_rect.texture_filter = CanvasItem.TEXTURE_FILTER_NEAREST
	_texture_rect.set_anchors_preset(Control.PRESET_FULL_RECT)
	_texture_rect.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_texture_rect.show_behind_parent = true # #225: o terreno por baixo das marcas (filho desenhava por cima e as escondia)
	add_child(_texture_rect)


const REDRAW_EVERY := 0.25
var _npcs_dirty := false
var _redraw_clock := 0.0


func bind(p_store) -> void:
	store = p_store
	store.reloaded.connect(func(_kind): rebuild())
	store.npc_changed.connect(func(_a, _b, _c, _d): _npcs_dirty = true)
	store.npc_removed.connect(func(_id): _npcs_dirty = true)
	store.cities_changed.connect(func(): queue_redraw())


## #536: o mapa só é repintado quando o terreno ou os rios mudam (`terrain_rev`; o Store troca o dicionário inteiro, nunca mexe nele):
## antes, cada retrato (mundo ou cidade) repintava célula a célula, 30–80 ms no quadro da troca de vista na metrópole. No jogo a pintura
## vai numa tarefa em segundo plano; nos testes, na hora.
var _painted: Array = [-1, Vector2i.ZERO, 0]
var _painting := 0


func rebuild() -> void:
	if store == null or store.terrain.is_empty():
		return
	var map: Vector2i = store.map_size
	var painted := [int(store.terrain_rev), map, store.terrain.size()]
	if painted == _painted:
		queue_redraw()
		return
	_painted = painted
	var terrain: Dictionary = store.terrain
	var rivers: Dictionary = store.rivers
	if FrameCost.unbounded_slices or not is_inside_tree():
		_show(_paint(map, terrain, rivers), map)
		return
	_painting += 1
	var mine := _painting
	var box: Array = [null]
	var task := WorkerThreadPool.add_task(func() -> void: box[0] = _paint(map, terrain, rivers))
	_paint_tasks.append(task)
	while not WorkerThreadPool.is_task_completed(task) and is_inside_tree():
		await get_tree().process_frame
	if not _paint_tasks.has(task):
		return # o minimapa saiu da cena: `_exit_tree` já uniu a tarefa
	_paint_tasks.erase(task)
	WorkerThreadPool.wait_for_task_completion(task)
	if mine == _painting and is_inside_tree():
		_show(box[0], map)


var _paint_tasks: Array[int] = []


## #536: ao sair, une as pinturas em andamento (nenhuma tarefa fica solta no WorkerThreadPool no fim do processo).
func _exit_tree() -> void:
	for task in _paint_tasks:
		WorkerThreadPool.wait_for_task_completion(task)
	_paint_tasks.clear()


static func _paint(map: Vector2i, terrain: Dictionary, rivers: Dictionary) -> Image:
	var image := Image.create(map.x, map.y, false, Image.FORMAT_RGBA8)
	for cell in terrain:
		var color := Color("6f9e57") if terrain[cell] == 1 else Color("93a66a") # #222: tons próximos: o chão salpicado não vira ruído
		if rivers.has(cell):
			color = Color("4a86b8")
		image.set_pixelv(cell, color)
	return image


func _show(image: Image, map: Vector2i) -> void:
	_texture_rect.texture = ImageTexture.create_from_image(image)
	_layout(map)
	queue_redraw()


func _layout(map: Vector2i) -> void:
	_scale = minf(SIZE.x / map.x, SIZE.y / map.y)
	_origin = (SIZE - Vector2(map) * _scale) / 2.0
	_texture_rect.position = _origin
	_texture_rect.size = Vector2(map) * _scale


## Célula do mundo (float) -> posição no minimapa.
func to_minimap(world_point: Vector3) -> Vector2:
	return _origin + Vector2(world_point.x, world_point.z) * _scale


func to_world(minimap_point: Vector2) -> Vector3:
	var cell := (minimap_point - _origin) / _scale
	return Vector3(cell.x, 0, cell.y)


## Chamado a cada quadro pelo app: só redesenha quando a câmera andou (antes: 500 pontos refeitos todo quadro).
func set_camera_target(point: Vector3) -> void:
	if point.is_equal_approx(camera_target):
		return
	camera_target = point
	queue_redraw()


## #225: quem você controla ou segue (INF solta). Só redesenha quando o ponto anda um quarto de célula (o app chama todo quadro).
func set_focus(point: Vector3, is_player: bool = false) -> void:
	if is_player == focus_is_player and ((point == Vector3.INF and focus_point == Vector3.INF)
			or (point != Vector3.INF and focus_point != Vector3.INF and point.distance_squared_to(focus_point) < 0.0625)):
		return
	focus_point = point
	focus_is_player = is_player
	queue_redraw()


## #225: as cidades marcadas: no mapa-múndi todas; dentro de uma cidade, ela. [{name, cell}]
func city_marks() -> Array:
	var out: Array = []
	if store == null:
		return out
	for id in store.cities:
		var info: Dictionary = store.cities[id]
		out.append({"name": String(info.get("name", "")), "cell": info.get("location", Vector2i.ZERO)})
	if out.is_empty() and not store.city.is_empty():
		out.append({"name": String(store.city.get("name", "")), "cell": store.city.get("location", Vector2i.ZERO)})
	return out


## Pessoas que andaram: no máximo REDRAW_EVERY por segundo (com o mundo rodando chegam ~40 deltas/s).
func _process(delta: float) -> void:
	_redraw_clock += delta
	if _npcs_dirty and _redraw_clock >= REDRAW_EVERY:
		_npcs_dirty = false
		_redraw_clock = 0.0
		queue_redraw()


func _gui_input(event: InputEvent) -> void:
	if event is InputEventMouse and event.position.y > SIZE.y:
		return # a legenda não é mapa
	var pressed: bool = event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT
	var dragging: bool = event is InputEventMouseMotion and (event.button_mask & MOUSE_BUTTON_MASK_LEFT)
	if pressed or dragging:
		pan_requested.emit(to_world(event.position))
		accept_event()


func _draw() -> void:
	draw_rect(Rect2(Vector2(0, SIZE.y), Vector2(size.x, LEGEND_H)), Color(0, 0, 0, 0.55)) # fundo só da legenda: o mapa fica por baixo
	draw_rect(Rect2(Vector2.ZERO, SIZE), Color(1, 1, 1, 0.25), false, 1.5)
	if store == null:
		_draw_legend()
		return
	for id in store.cities:
		var rect: Rect2i = store.cities[id].bounds
		draw_rect(Rect2(_origin + Vector2(rect.position) * _scale, Vector2(rect.size) * _scale), CITY_COLOR, false, 1.5)
	for id in store.npcs if not playing else {}:
		var cell: Vector2i = store.npcs[id].cell
		draw_rect(Rect2(_origin + (Vector2(cell) + Vector2(0.5, 0.5)) * _scale - Vector2(1.5, 1.5), Vector2(3, 3)), Color("ffffff"))
	var font := ThemeDB.fallback_font
	for mark in city_marks():
		var at := to_minimap(Vector3(float(mark.cell.x) + 0.5, 0, float(mark.cell.y) + 0.5))
		_diamond(at, 5.0, CITY_COLOR)
		if String(mark.name) != "":
			var text_at := Vector2(clampf(at.x + 7.0, 2.0, SIZE.x - 60.0), clampf(at.y - 6.0, 12.0, SIZE.y - 4.0))
			draw_string_outline(font, text_at, tr(String(mark.name)), HORIZONTAL_ALIGNMENT_LEFT, -1, 11, 3, Color(0, 0, 0, 0.85))
			draw_string(font, text_at, tr(String(mark.name)), HORIZONTAL_ALIGNMENT_LEFT, -1, 11, Color.WHITE)
	var marker := to_minimap(camera_target)
	draw_rect(Rect2(marker - Vector2(9, 9), Vector2(18, 18)), CAMERA_COLOR, false, 2.0)
	if focus_point != Vector3.INF:
		var at := to_minimap(focus_point)
		draw_circle(at, 6.0, Color(0, 0, 0, 0.6))
		draw_circle(at, 4.5, FOCUS_COLOR)
		draw_arc(at, 7.5, 0.0, TAU, 20, Color.WHITE if focus_is_player else FOCUS_COLOR, 1.5)
	_draw_legend()


func _diamond(at: Vector2, r: float, color: Color) -> void:
	draw_colored_polygon(PackedVector2Array([at + Vector2(0, -r), at + Vector2(r, 0), at + Vector2(0, r), at + Vector2(-r, 0)]), color)
	draw_polyline(PackedVector2Array([at + Vector2(0, -r), at + Vector2(r, 0), at + Vector2(0, r), at + Vector2(-r, 0), at + Vector2(0, -r)]), Color(0, 0, 0, 0.8), 1.0)


## #225: a legenda numa faixa embaixo do mapa: o símbolo e a palavra de cada marca.
func _draw_legend() -> void:
	var font := ThemeDB.fallback_font
	var x := 6.0
	var y := SIZE.y + LEGEND_H / 2.0
	for entry in LEGEND:
		if playing and entry[0] == "npc":
			continue
		var at := Vector2(x + 4.0, y)
		match String(entry[0]):
			"focus":
				draw_circle(at, 4.0, FOCUS_COLOR)
			"city":
				_diamond(at, 4.0, CITY_COLOR)
			"camera":
				draw_rect(Rect2(at - Vector2(4, 4), Vector2(8, 8)), CAMERA_COLOR, false, 1.5)
			"npc":
				draw_rect(Rect2(at - Vector2(1.5, 1.5), Vector2(3, 3)), Color.WHITE)
		draw_string(font, Vector2(x + 11.0, y + 4.0), tr(String(entry[1])), HORIZONTAL_ALIGNMENT_LEFT, -1, 10, Color(1, 1, 1, 0.9))
		x += 11.0 + font.get_string_size(tr(String(entry[1])), HORIZONTAL_ALIGNMENT_LEFT, -1, 10).x + 8.0
