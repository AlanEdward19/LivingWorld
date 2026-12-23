extends Node3D
## #926: prova por imagem da névoa baixa (só desenvolvimento; precisa de placa ou de renderizador por software, não roda com `--headless`):
##   godot --path client/godot res://tools/mist_proof.tscn -- out=<pasta>
## Uma parede faz sombra sobre a névoa, com um pedaço de rio ao lado. Lê os pontos da imagem e sai com 1 se algo falhar.

const Mist := preload("res://Scenes/render/dawn_mist.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const SUNNY := Vector3(4.0, 0.0, 14.0) ## fora da sombra da parede
const SHADE := Vector3(9.5, 0.0, 14.0) ## atrás dela
const RIVER := Vector3(16.0, 0.0, 14.0)

var _failed := false
var _out := ""
var _camera: Camera3D
var _mist: Mist
var _view: SubViewport


func _ready() -> void:
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("out="):
			_out = arg.trim_prefix("out=")
	_view = SubViewport.new() # tamanho próprio: a janela do jogo estica a imagem
	_view.size = Vector2i(960, 540)
	_view.render_target_update_mode = SubViewport.UPDATE_ALWAYS
	add_child(_view)
	var sun := DirectionalLight3D.new()
	sun.rotation = Vector3(-deg_to_rad(12.0), deg_to_rad(90.0), 0) # baixo, vindo de +x
	sun.light_energy = 1.0
	sun.shadow_enabled = true
	sun.directional_shadow_max_distance = 120.0
	_view.add_child(sun)
	var world := WorldEnvironment.new()
	world.environment = Environment.new()
	world.environment.background_mode = Environment.BG_COLOR
	world.environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	world.environment.ambient_light_color = Color(0.5, 0.5, 0.5)
	world.environment.ambient_light_energy = 0.3
	_view.add_child(world)
	_box(Vector3(20, 0.1, 20), Vector3(10, -0.15, 10), Color(0.12, 0.14, 0.1))
	_box(Vector3(0.4, 1.4, 4), Vector3(11.5, 0.7, 14), Color(0.4, 0.3, 0.2))
	var water := Water.new()
	_view.add_child(water)
	var cells := {}
	for y in 10:
		cells[preload("res://Scenes/grid.gd").to_cell(RIVER) + Vector2i(0, y - 5)] = true
	water.rebuild(cells)
	_mist = Mist.new()
	_view.add_child(_mist)
	_mist.set_land({}, Rect2(0, 0, 20, 20))
	var even := Image.create(4, 4, false, Image.FORMAT_R8) # névoa por igual: só a luz varia
	even.fill(Color.WHITE)
	_mist.material.set_shader_parameter("noise", ImageTexture.create_from_image(even))
	_mist.in_city = true
	_camera = Camera3D.new()
	_view.add_child(_camera)
	_camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	_camera.size = 22.0
	_camera.look_at_from_position(Vector3(10, 30, 24), Vector3(10, 0, 10))
	_camera.make_current()
	await _prove("cima")
	_camera.projection = Camera3D.PROJECTION_PERSPECTIVE
	_camera.look_at_from_position(Vector3(10, 1.7, 26), Vector3(10, 0.2, 10))
	await _prove("rua")
	get_tree().quit(1 if _failed else 0)


func _box(size: Vector3, at: Vector3, color: Color) -> void:
	var made := MeshInstance3D.new()
	made.mesh = BoxMesh.new()
	made.mesh.size = size
	made.material_override = StandardMaterial3D.new()
	made.material_override.albedo_color = color
	made.position = at
	_view.add_child(made)


## O quanto a névoa clareia cada ponto, contra a mesma cena sem ela.
func _prove(view: String) -> void:
	var calm := {"precipitation": "none", "wind": 0.0, "wet_pm": 500}
	var closed := {"precipitation": "rain", "intensity": "light", "wind": 0.0, "wet_pm": 500}
	var bare := await _shot(view + "-sem", {}, 6.0)
	var open := await _shot(view + "-sol", calm, 6.0)
	var gray := await _shot(view + "-fechado", closed, 6.0)
	var sunny := open[0] - bare[0]
	var shade := open[1] - bare[1]
	var river := open[2] - bare[2]
	print("%s: névoa ao sol +%d, na sombra +%d, no rio +%d; céu fechado: ao sol +%d, na sombra +%d (de 255)" % [view, sunny, shade, river, gray[0] - bare[0], gray[1] - bare[1]])
	_check(sunny > shade + 5.0, view + ": o raio: a névoa ao sol acende mais do que na sombra da parede")
	_check(river > sunny * 0.7, view + ": a névoa cobre o rio como cobre o chão")
	_check(gray[0] - bare[0] <= gray[1] - bare[1] + 2.0, view + ": céu fechado não faz faixa")


func _shot(label: String, weather: Dictionary, hour: float) -> Array[float]:
	_mist.apply(weather, hour, 6.0, 18.0)
	for i in 4:
		await RenderingServer.frame_post_draw
	var image := _view.get_texture().get_image()
	if _out != "":
		image.save_png(_out.path_join("mist-%s.png" % label))
	var read: Array[float] = []
	for point: Vector3 in [SUNNY, SHADE, RIVER]:
		var at := Vector2i(_camera.unproject_position(point + Vector3(0, Mist.STREET_HEIGHT, 0))) # na altura da névoa, não do chão
		var sum := 0.0
		for y in range(-3, 4):
			for x in range(-3, 4):
				sum += image.get_pixelv(at + Vector2i(x, y)).get_luminance()
		read.append(sum / 49.0 * 255.0)
	return read


func _check(ok: bool, what: String) -> void:
	print(("  ok   " if ok else "  FALHOU ") + what)
	_failed = _failed or not ok
