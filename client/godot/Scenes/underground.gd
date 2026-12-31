extends Node3D
## #308 (ADR-0072): ver embaixo do chão. **Corte** (U): o mapa cortado de oeste a leste na linha do que se olhava, com as camadas do motor
## (solo, rocha, veio, gruta, lençol) e a lavra das minas; a câmera olha de frente e o plano de corte é o plano próximo dela, então a serra
## de trás continua à vista. **Gruta** (G, ou clique na boca): andar por dentro em primeira pessoa, com uma lamparina, só nas células que o
## motor diz que são gruta. É leitura de quem assiste: não move corpo nenhum. Custo zero fechado (nem processa, nem pede nada).

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const Solid := preload("res://Scenes/render/solid_material.gd")
const Grid := preload("res://Scenes/grid.gd")
const NumText := preload("res://Scenes/num_text.gd")
const Strata := preload("res://Scenes/render/strata.gd")
const CaveMesh := preload("res://Scenes/render/cave_mesh.gd")
const CavePlaces := preload("res://Scenes/cave_places.gd")
const NpcFigure := preload("res://Scenes/npc_figure.gd")

enum {CLOSED, SECTION, CAVE}

const LAYER := 1 << 14 ## a gruta fica numa camada só dela: a câmera de dentro não desenha o mundo de fora
const AWAY := 20.0 ## a câmera do corte fica a isto do plano
const EYE_M := 1.6
const WALK_MPS := 1.4
const RUN_MPS := 3.2
const LOOK := 0.0032 ## rad por pixel
const LOOK_AGAIN := 1.0 ## s entre uma conferida e outra de quem dorme na gruta aberta
const STEP_WAIT := 0.12 ## s parado antes de pedir o corte da linha nova

var app
var state := CLOSED
var section: Dictionary = {} ## a última resposta de `/world/section`
var row := 0 ## a linha de células do corte
var at := Vector2.ZERO ## dentro da gruta: onde se está, em células
var yaw := 0.0
var pitch := 0.0
var cells: Dictionary = {} ## a galeria aberta: célula -> piso
var _camera := Camera3D.new()
var _drawn := Node3D.new()
var _size := 60.0
var _panel: PanelContainer
var _title: Label
var _under: Label
var _told_pad := false
const LEFT := 12.0
var _legend: GridContainer
var _wait := -1.0
var _asked := 0
var _lamp: OmniLight3D
var _bob := 0.0
var _black: Environment
var mouth_index := -1 ## a gruta aberta
var figures: Dictionary = {} ## id -> boneco de quem está na gruta aberta (na camada dela)
var _look_in := 0.0


func _init() -> void:
	name = "Underground"
	add_child(_drawn)
	add_child(_camera)


func _ready() -> void: # o motor liga os dois ao entrar na árvore: fechado, nada roda
	set_process(false)
	set_process_input(false)


func bind(p_app, ui: Control) -> void:
	app = p_app
	_panel = PanelContainer.new()
	_panel.visible = false
	_panel.set_anchors_and_offsets_preset(Control.PRESET_TOP_LEFT)
	_panel.position = Vector2(LEFT, 60)
	_panel.custom_minimum_size = Vector2(250, 0)
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var column := VBoxContainer.new()
	column.add_theme_constant_override("separation", 6)
	_panel.add_child(column)
	_title = Label.new()
	column.add_child(_title)
	_under = Label.new()
	_under.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_under.custom_minimum_size = Vector2(236, 0)
	_under.add_theme_font_size_override("font_size", 14)
	column.add_child(_under)
	_legend = GridContainer.new()
	_legend.columns = 2
	column.add_child(_legend)
	ui.add_child(_panel)


func is_open() -> bool:
	return state != CLOSED


func close() -> void:
	if state == CLOSED:
		return
	state = CLOSED
	_asked += 1
	set_process(false)
	set_process_input(false)
	_clear()
	_panel.visible = false
	app.rig.camera.make_current()


func _clear() -> void:
	for child in _drawn.get_children():
		child.queue_free()
	_lamp = null
	figures.clear()
	mouth_index = -1


# --- o corte ----------------------------------------------------------------------------------------------------------------------------------

## Abre (ou fecha) o corte na linha para onde a vista olha.
func toggle_section(line := -1) -> bool:
	if state == SECTION and line < 0:
		close()
		return false
	if not Grid.hilly():
		app.toasts.push("Este mundo é plano: não há corte do chão para ver.")
		return false
	var focus := Vector2(app.rig.target.x, app.rig.target.z)
	close()
	row = clampi(line if line >= 0 else Grid.to_cell(app.rig.target).y, 0, Grid.hill_ny - 2)
	state = SECTION
	_camera.environment = null
	_camera.cull_mask = 0xFFFFF
	_camera.projection = Camera3D.PROJECTION_ORTHOGONAL
	_camera.near = AWAY - 0.02
	_camera.far = AWAY + 400.0
	_camera.rotation = Vector3.ZERO
	_size = 48.0
	_camera.size = _size
	_camera.position = Vector3(focus.x, Grid.lift_at(focus.x, focus.y) - 2.0, 0)
	_panel.visible = true
	_place_cut()
	set_process(true)
	set_process_input(true)
	await _load()
	return state == SECTION


func _place_cut() -> void:
	_camera.position.z = (row + 0.5) * Grid.CELL + AWAY
	_title.text = "Corte do chão · linha %d" % row


func _load() -> void:
	_asked += 1
	var mine := _asked
	var response: Dictionary = await app.api.world_section(row)
	if mine != _asked or state != SECTION or not response.ok:
		return
	section = response.body
	_draw_section()
	_camera.make_current() # só troca de vista com o corte pronto


func _draw_section() -> void:
	_clear()
	var plane := (row + 0.5) * Grid.CELL
	for data in [Strata.section_arrays(section), Strata.mine_arrays(section, app.world_view.mines.mine_list)]:
		var instance := MeshInstance3D.new()
		instance.mesh = Strata.mesh_of(data)
		var material := StandardMaterial3D.new()
		material.vertex_color_use_as_albedo = true
		material.vertex_color_is_srgb = true
		material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		material.disable_fog = true
		material.cull_mode = BaseMaterial3D.CULL_DISABLED
		instance.material_override = material
		instance.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		instance.position.z = plane - 0.06 # logo atrás do plano próximo
		_drawn.add_child(instance)
	_fill_legend()


func _fill_legend() -> void:
	for child in _legend.get_children():
		child.queue_free()
	var seen := {}
	for column in section.columns:
		for layer in column.layers:
			seen.get_or_add(Strata.name_of(layer, ore_name(layer)), Strata.color_of(layer))
	seen["Lençol freático"] = Strata.TABLE
	if not app.world_view.mines.mine_list.is_empty():
		seen["Mina aberta"] = Strata.TIMBER
	for text: String in seen:
		var swatch := ColorRect.new()
		swatch.color = seen[text]
		swatch.custom_minimum_size = Vector2(18, 14)
		swatch.size_flags_vertical = Control.SIZE_SHRINK_CENTER
		_legend.add_child(swatch)
		var label := Label.new()
		label.text = text
		label.add_theme_font_size_override("font_size", 14)
		_legend.add_child(label)


static func ore_name(layer: Dictionary) -> String:
	var given = layer.get("resourceName")
	return String(given) if given != null and String(given) != "" else "Minério"


## O que está sob o ponto da tela, em palavras.
func reading_at(screen: Vector2) -> String:
	if section.is_empty():
		return "Abrindo o corte…"
	var point := _camera.project_ray_origin(screen)
	var x := Grid.to_cell(point).x
	var meters := point.y * Grid.cell_meters
	if x < 0 or x >= section.columns.size():
		return "Fora do mapa"
	var column: Dictionary = section.columns[x]
	var found := Strata.layer_at(section, x, meters)
	if found.is_empty():
		return "%s · chão a %.0f m" % ["Ar" if meters > float(column.heightMeters) else "Rocha funda", float(column.heightMeters)]
	var wet := " · molhada" if float(found.depth) >= float(column.waterTableMeters) else ""
	return "%s · %s m embaixo do chão%s" % [Strata.name_of(found.layer, ore_name(found.layer)), NumText.decimal(float(found.depth)), wet]


func move_cut(steps: int) -> void:
	var next := clampi(row + steps, 0, Grid.hill_ny - 2)
	if next == row:
		return
	row = next
	_place_cut()
	_wait = STEP_WAIT


# --- a gruta ----------------------------------------------------------------------------------------------------------------------------------

## Entra na boca `index`; sem índice, na mais perto de para onde a vista olha.
func explore(index := -1) -> bool:
	if state == CAVE and index < 0:
		close()
		return false
	var mouths: Array = app.world_view.mines.mouths
	if mouths.is_empty():
		app.toasts.push("Não há gruta conhecida neste mundo.")
		return false
	if index < 0:
		var focus := Grid.to_cell(app.rig.target)
		index = 0
		for i in mouths.size():
			if mouths[i].distance_squared_to(focus) < mouths[index].distance_squared_to(focus):
				index = i
	close()
	var mouth: Vector2i = mouths[index]
	var floors := Marshalls.base64_to_raw(String(app.relief_view.caveFloors))
	cells = CaveMesh.gallery(floors, int(app.relief_view.width), mouth)
	if cells.is_empty():
		return false
	state = CAVE
	var instance := MeshInstance3D.new()
	instance.mesh = CaveMesh.build(cells, float(app.relief_view.caveHeightMeters), mouth)
	var material := Solid.make(Solid.Detail.ROCK) # #1320: rocha com relevo, sem a chuva nem a neve de fora
	material.set_shader_parameter("linear_colors", 1.0)
	material.set_shader_parameter("open_sky", 0.0)
	instance.material_override = material
	instance.layers = LAYER
	_drawn.add_child(instance)
	var foot := Grid.flat(mouth, cells[mouth])
	var day := OmniLight3D.new() # a claridade que entra pela boca
	day.light_color = Color("cfe3ff")
	day.light_energy = 0.8
	day.omni_range = Grid.units(9.0)
	day.position = foot + Vector3(0, Grid.units(3.2), 0)
	day.light_cull_mask = LAYER
	day.layers = LAYER
	_drawn.add_child(day)
	var sky := MeshInstance3D.new() # o céu visto pelo buraco
	var disc := PlaneMesh.new()
	disc.size = Vector2.ONE * Grid.CELL * 1.7
	disc.flip_faces = true
	sky.mesh = disc
	var bright := StandardMaterial3D.new()
	bright.albedo_color = Color("bcd8f2")
	bright.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	bright.disable_fog = true
	sky.material_override = bright
	sky.layers = LAYER
	sky.position = foot + Vector3(0, Grid.units(float(app.relief_view.caveHeightMeters) + CaveMesh.CHIMNEY_M * 0.95), 0)
	_drawn.add_child(sky)
	_lamp = OmniLight3D.new()
	_lamp.light_color = Color("ffd3a0")
	_lamp.light_energy = 0.7
	_lamp.omni_range = Grid.units(9.0)
	_lamp.omni_attenuation = 1.2
	_lamp.light_cull_mask = LAYER
	_lamp.layers = LAYER
	_drawn.add_child(_lamp)
	if _black == null:
		_black = Environment.new()
		_black.background_mode = Environment.BG_COLOR
		_black.background_color = Color.BLACK
		_black.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
		_black.ambient_light_color = Color("5a6478")
		_black.ambient_light_energy = 0.12
		_black.tonemap_mode = Environment.TONE_MAPPER_ACES
	_black.ssao_enabled = Levels.on("ssao")
	_black.ssao_radius = 0.7
	_black.ssao_intensity = 1.7
	_camera.environment = _black
	_camera.cull_mask = LAYER
	_camera.projection = Camera3D.PROJECTION_PERSPECTIVE
	_camera.near = 0.03
	_camera.far = 200.0
	_camera.fov = 75.0
	mouth_index = index
	_lay_mats()
	_show_people()
	at = Vector2(mouth) + Vector2(0.5, 0.5)
	yaw = _toward_the_deep(mouth)
	pitch = -0.05
	for child in _legend.get_children():
		child.queue_free()
	_tell_cave()
	_panel.visible = true
	set_process(true)
	set_process_input(true)
	_stand()
	_camera.make_current()
	return true


## As camas de palha: um lugar por pessoa, onde o motor diz que se dorme.
func _lay_mats() -> void:
	var straw := StandardMaterial3D.new()
	straw.albedo_color = Color("b59a5a")
	straw.roughness = 1.0
	for cell: Vector2i in CavePlaces.beds:
		if CavePlaces.beds[cell] != mouth_index:
			continue
		var mat := MeshInstance3D.new()
		var box := BoxMesh.new()
		box.size = Vector3(Grid.units(0.9), Grid.units(CavePlaces.MAT_M), Grid.units(1.95))
		mat.mesh = box
		mat.material_override = straw
		mat.layers = LAYER
		mat.position = Grid.flat(cell, cells[cell] + Grid.units(CavePlaces.MAT_M) * 0.5)
		mat.rotation.y = CavePlaces.yaw_of(cell)
		_drawn.add_child(mat)


## Quem está na gruta agora, no seu lugar: um boneco por pessoa na camada da gruta (o do mundo fica sob o morro, fora desta vista).
func _show_people() -> void:
	var npcs: Dictionary = app.store.npcs
	var here := CavePlaces.sleepers(mouth_index, npcs)
	for id in figures.keys():
		if not here.has(id):
			figures[id].queue_free()
			figures.erase(id)
	for id in here:
		var info: Dictionary = npcs[id]
		if not figures.has(id):
			var actor = NpcFigure.create(_drawn, int(id), info.cell, int(info.action), app.labels, info.get("look", {}), app.world_view.npcs.figure_context())
			actor.on_hills = false
			actor.set_detail(true)
			figures[id] = actor
		var figure = figures[id]
		if figure.action != int(info.action):
			figure.set_action(int(info.action), app.labels)
		figure.position = Grid.flat(info.cell, cells[info.cell] + Grid.units(CavePlaces.MAT_M))
		figure.rest_yaw = CavePlaces.yaw_of(info.cell)
		figure.rotation.y = figure.rest_yaw
		_only_here(figure)
	_title.text = "Gruta · galeria de %d m² · %s" % [roundi(cells.size() * Grid.cell_meters * Grid.cell_meters), app.world_view.mines.shelter_text(mouth_index, npcs, app.store.names)]


## Todas as peças do boneco na camada da gruta (as que nascem com a pose, na conferida seguinte).
func _only_here(node: Node) -> void:
	if node is VisualInstance3D:
		node.layers = LAYER
	for child in node.get_children():
		_only_here(child)


## O rumo da boca para o meio da galeria.
func _toward_the_deep(mouth: Vector2i) -> float:
	var total := Vector2.ZERO
	for cell: Vector2i in cells:
		total += Vector2(cell - mouth)
	return atan2(-total.x, -total.y) if total != Vector2.ZERO else 0.0


func walk(move: Vector2, delta: float, running := false) -> void:
	if move == Vector2.ZERO:
		return
	var step := move.normalized().rotated(-yaw) * (RUN_MPS if running else WALK_MPS) / Grid.cell_meters * minf(delta, 0.1)
	var before := at
	at = CaveMesh.slide(cells, at, step)
	_bob += before.distance_to(at) * Grid.cell_meters * TAU / 1.5 # um balanço por passada


func _stand() -> void:
	var eye := Grid.units(EYE_M) + sin(_bob) * Grid.units(0.03)
	_camera.position = Vector3(at.x * Grid.CELL, CaveMesh.floor_at(cells, at) + eye, at.y * Grid.CELL)
	_camera.rotation = Vector3(pitch, yaw, 0)
	if _lamp != null:
		_lamp.position = _camera.position + _camera.basis * Vector3(0.12, -0.1, 0.05)
		_lamp.light_energy = 0.7 + 0.06 * sin(Time.get_ticks_msec() * 0.011) + 0.05 * sin(Time.get_ticks_msec() * 0.027)


func _process(delta: float) -> void:
	if app.player_mode: # assumiu um corpo: a vista é dele
		close()
		return
	_panel.global_position.x = app.world_window.get_global_rect().end.x + LEFT if app.world_window != null and app.world_window.visible else LEFT # a janela do mundo é da mesma coluna
	if state == CAVE:
		if _told_pad != PlayPrefs.on_pad:
			_tell_cave()
		walk(Input.get_vector("ui_left", "ui_right", "ui_up", "ui_down") if not _wasd() else _wasd_vector(), delta, PlayPrefs.held("run"))
		_stand()
		for figure in figures.values():
			figure.advance(delta)
		_look_in += delta
		if _look_in >= LOOK_AGAIN:
			_look_in = 0.0
			_show_people()
		return
	if _wait >= 0.0:
		_wait -= delta
		if _wait < 0.0:
			_load()
	_camera.size = lerpf(_camera.size, _size, 1.0 - exp(-12.0 * delta))
	if get_viewport() != null and _camera.current:
		_under.text = "%s\nArraste move · rodinha aproxima · W e S levam o corte para o norte e para o sul · Esc fecha" % reading_at(get_viewport().get_mouse_position())


func _tell_cave() -> void:
	_told_pad = PlayPrefs.on_pad
	_under.text = PlayPrefs.fill("{move} anda · B sai" if _told_pad else "{move} anda ({run} corre), o mouse com o botão direito olha · Esc sai")


func _wasd_vector() -> Vector2:
	return Vector2(float(PlayPrefs.held("right")) - float(PlayPrefs.held("left")), float(PlayPrefs.held("back")) - float(PlayPrefs.held("forward")))


func _wasd() -> bool:
	return _wasd_vector() != Vector2.ZERO


## Aberto, o teclado e o mouse da cena são daqui; o clique num painel segue do painel.
func _input(event: InputEvent) -> void:
	if state == CLOSED or app.modal.active or (app.pause_menu != null and app.pause_menu.is_open()):
		return
	if event is InputEventKey:
		var focus := get_viewport().gui_get_focus_owner()
		if not event.pressed or focus is LineEdit or focus is TextEdit: # quem digita num campo não anda nem fecha
			return
		var steps: Dictionary = PlayPrefs.step_keys()
		if event.keycode == KEY_ESCAPE:
			close()
		elif PlayPrefs.is_key(event, "watch_section"):
			toggle_section()
		elif PlayPrefs.is_key(event, "watch_cave"):
			explore()
		elif steps.has(event.keycode):
			if state == SECTION:
				var way: Vector2i = steps[event.keycode]
				_camera.position.x += _size * 0.04 * way.x
				if way.y != 0:
					move_cut(way.y)
		elif not PlayPrefs.is_key(event, "run"):
			return
		_taken()
	elif event is InputEventMouseMotion:
		if state == CAVE and event.button_mask & MOUSE_BUTTON_MASK_RIGHT:
			yaw = wrapf(yaw - event.relative.x * LOOK, -PI, PI)
			pitch = clampf(pitch - event.relative.y * LOOK, -1.2, 1.2)
			_taken()
		elif state == SECTION and event.button_mask != 0:
			var scale := _camera.size / maxf(get_viewport().get_visible_rect().size.y, 1.0)
			_camera.position += Vector3(-event.relative.x, event.relative.y, 0) * scale
			_taken()
	elif event is InputEventMouseButton and state == SECTION and event.pressed and event.button_index in [MOUSE_BUTTON_WHEEL_UP, MOUSE_BUTTON_WHEEL_DOWN]:
		_size = clampf(_size * (0.85 if event.button_index == MOUSE_BUTTON_WHEEL_UP else 1.18), 8.0, 220.0)
		_taken()


func _taken() -> void:
	if is_inside_tree():
		get_viewport().set_input_as_handled()
