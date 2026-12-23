extends RefCounted
## #689: a cola entre a visão do cosmos e o jogo: relógio, luz do dia, mapa, cidades e a câmera do mapa. Só lê o jogo; o que muda (o 3D do
## mapa parado enquanto está coberto) é desfeito em `release_map`.

const Grid := preload("res://Scenes/grid.gd")
const Palette_ := preload("res://Scenes/render/palette.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const Textures := preload("res://Scenes/cosmos/cosmos_textures.gd")
const HOUR_MS := 3.6e6

var app
var base_ms := NAN ## hora do universo quando ele foi lido, e o tique do jogo naquele momento
var base_tick := 0.0
var _held := false
var _covered := false
var _tasks: Array[int] = []


func _init(p_app) -> void:
	app = p_app


## A visão segue valendo? (mesma regra da porta)
func still_allowed() -> bool:
	return app.rig != null and app.rig.mode == app.rig.ISO and app.store.kind == "World"


func start_clock(universe_ms: float) -> void:
	base_ms = universe_ms
	base_tick = app.day_cycle._tick


## Hora do universo: a do motor na leitura, mais o que o relógio do jogo andou (interpolado) desde então.
func now_ms() -> float:
	var tick: float = app.day_cycle._tick
	return tick * HOUR_MS if is_nan(base_ms) else base_ms + (tick - base_tick) * HOUR_MS


func hour() -> float:
	return app.day_cycle.hour


func daylight() -> float:
	return app.day_cycle.daylight()


func muted() -> bool:
	return app.ambience != null and app.ambience.muted


func ui_theme() -> Theme:
	return app._ui.theme if app._ui != null else null


func world_name() -> String:
	return "Mundo"


func render_scale() -> float:
	return clampf(app.get_viewport().scaling_3d_scale, 0.25, 1.0)


func map_height() -> float:
	return app.rig.max_size * Grid.cell_meters


func _middle() -> Vector2:
	return Vector2(app.store.map_size) * 0.5


func map_camera() -> Dictionary:
	return {"yaw": app.rig.yaw, "offset": (Vector2(app.rig.target.x, app.rig.target.z) - _middle()) * Grid.cell_meters}


func cities() -> Array:
	var out: Array = []
	var middle := _middle()
	for id in app.store.cities:
		var c: Dictionary = app.store.cities[id]
		var box: Rect2i = c.bounds
		var at := (Vector2(box.position) + Vector2(box.size) * 0.5 - middle) * Grid.cell_meters
		out.append({"id": id, "name": c.name, "east": at.x, "south": at.y, "half": maxf(maxf(box.size.x, box.size.y) * 0.5 * Grid.cell_meters, 4.0), "people": float(c.get("population", 0))})
	return out


## Com o cosmos na frente, a câmera do mapa segue a mesma altura até ele sumir; coberto, o 3D dele não é desenhado nem processado.
func hold_map(_u: float, height_m: float, covered: bool) -> void:
	if not _held:
		_held = true
		app.rig.set_process(false)
		app.rig.set_process_unhandled_input(false)
	if not covered:
		app.rig.camera.size = maxf(height_m / Grid.cell_meters, 0.01)
	if covered != _covered:
		_covered = covered
		app.get_viewport().disable_3d = covered
		var mode := Node.PROCESS_MODE_DISABLED if covered else Node.PROCESS_MODE_INHERIT
		for layer in [app.world_view, app.sky_life]:
			if layer != null:
				layer.process_mode = mode


func release_map() -> void:
	if not _held or not is_instance_valid(app) or app.rig == null:
		return
	_held = false
	_covered = false
	if app.is_inside_tree():
		app.get_viewport().disable_3d = false
	for layer in [app.world_view, app.sky_life]:
		if layer != null and is_instance_valid(layer):
			layer.process_mode = Node.PROCESS_MODE_INHERIT
	app.rig.set_process(true)
	app.rig.set_process_unhandled_input(true)
	app.rig.camera.size = app.rig.zoom_size


## O mapa visto do alto, pintado fora do quadro: as cores do terreno do jogo e os rios, para o chão não trocar de cara na passagem.
func paint_ground(done: Callable) -> void:
	var size: Vector2i = app.store.map_size
	var terrain: Dictionary = app.store.terrain
	var rivers: Dictionary = app.store.rivers
	if size.x <= 0 or size.y <= 0 or terrain.is_empty():
		return
	var box: Array = [null, null]
	var task := WorkerThreadPool.add_task(func() -> void:
		var painted := paint(size, terrain, rivers)
		box[0] = painted[0]
		box[1] = painted[1])
	while not WorkerThreadPool.is_task_completed(task):
		await Engine.get_main_loop().process_frame
	WorkerThreadPool.wait_for_task_completion(task)
	var color: Color = box[1]
	done.call({"texture": ImageTexture.create_from_image(box[0]), "size": Vector2(size) * Grid.cell_meters, "color": Vector3(color.r, color.g, color.b)})


## [imagem sRGB com mipmaps, cor média linear].
static func paint(size: Vector2i, terrain: Dictionary, rivers: Dictionary) -> Array:
	var colors: Array[Color] = []
	for c in WorldView.TERRAIN_COLORS:
		colors.append(Palette_.earthy(c))
	var image := Image.create(size.x, size.y, false, Image.FORMAT_RGB8)
	image.fill(colors[0])
	for cell in terrain:
		if cell.x >= 0 and cell.y >= 0 and cell.x < size.x and cell.y < size.y:
			var base: Color = colors[int(terrain[cell]) % colors.size()]
			image.set_pixel(cell.x, cell.y, base * (0.94 + 0.12 * float(posmod(hash(cell), 97)) / 97.0))
	for cell in rivers:
		if cell is Vector2i and cell.x >= 0 and cell.y >= 0 and cell.x < size.x and cell.y < size.y:
			image.set_pixel(cell.x, cell.y, colors[4])
	var tiny: Image = image.duplicate()
	tiny.resize(1, 1, Image.INTERPOLATE_TRILINEAR)
	var side := Vector2i(clampi(size.x * 3, 16, Textures.MAP_SIDE), clampi(size.y * 3, 16, Textures.MAP_SIDE))
	image.resize(side.x, side.y, Image.INTERPOLATE_CUBIC)
	image.convert(Image.FORMAT_RGBA8)
	image.generate_mipmaps()
	return [image, tiny.get_pixel(0, 0).srgb_to_linear()]
