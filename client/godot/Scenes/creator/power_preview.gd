extends SubViewportContainer
## #1440: a prévia viva do criador de poderes: um boneco usa o poder, sem parar, num pedaço de rua. O corpo, o desenho, a pose e o som são os do jogo (`PowerLayer`,
## `PowerDirector`, `SpeedTrail`); as distâncias, as velocidades e os tempos são os números do próprio poder. Mundo 3D próprio; escondida, não custa nada.

signal left_hands()

const Model := preload("res://Scenes/creator/power_model.gd")
const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerLayer := preload("res://Scenes/power/power_layer.gd")
const PowerDirector := preload("res://Scenes/power/power_director.gd")
const PowerSound := preload("res://Scenes/power/power_sound.gd")
const SpeedTrail := preload("res://Scenes/speed/speed_trail.gd")
const SpeedLook := preload("res://Scenes/speed/speed_look.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Grid := preload("res://Scenes/grid.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")

const CASTER := 7
const FOE := 12
const NEAR_M := 9.0 ## o alvo fica à distância que o poder alcança, até aqui: mais longe não caberia na cena
const PATH_M := 18.0 ## o mesmo para o salto, o balanço e a corrida
const LEAD_S := 0.7
const REST_S := 1.5
const FULL := 100.0
const FOV := 46.0
const WALK_M := 3.0 ## por segundo, com o poder nas mãos
const HEARD := 2 ## o som toca nas primeiras vezes depois de uma mudança; depois a cena segue muda

var power: Dictionary = {}
var part: Dictionary = {}
var layer
var director
var caster
var foe
var health := FULL ## a do alvo, com o dano do poder
var uses := 0
var note: Label
var _viewport: SubViewport
var _stage: Node3D
var _camera: Camera3D
var _over: Control
var _wall: Node3D
var _trail
var _sound
var _clock := 0.0
var _began := 0.0
var _hit := false
var _move := "" ## como o corpo se move: "", flight, leap, tether, run
var _kick := 0.0
var _from := Vector3.ZERO
var _path := 0.0
var _gap := 0.0
var _shown := Vector3(3, 0, 0) ## o que a câmera tem de mostrar: largura, altura e raio do que explode
var _said := 0.0
var _heard := 0
var hands := false ## "Experimentar": quem usa é a pessoa, quando quer e de onde quer
var steer := 0.0 ## para que lado anda, além do teclado e do controle (roteiros e testes)
var _using := false
var _ready_at := 0.0
var _help: Label


func _init() -> void:
	stretch = true
	custom_minimum_size = Vector2(560, 380)
	size_flags_horizontal = Control.SIZE_EXPAND_FILL
	size_flags_vertical = Control.SIZE_EXPAND_FILL
	_viewport = SubViewport.new()
	_viewport.own_world_3d = true
	_viewport.audio_listener_enable_3d = true
	_viewport.msaa_3d = Viewport.MSAA_2X
	add_child(_viewport)
	_stage = Node3D.new()
	_viewport.add_child(_stage)
	_build_stage()
	layer = PowerLayer.new()
	layer.catalog = Presentation.parse({})
	layer.daylight = func() -> float: return 0.55
	layer.ground_at = func(_p: Vector3) -> float: return 0.0
	layer.clock_ms = func() -> float: return _clock * 1000.0
	layer.fov_cb = func(v: float) -> void: _kick = v
	layer.eye = func() -> Vector3: return _camera.position
	_stage.add_child(layer)
	layer.process_mode = Node.PROCESS_MODE_DISABLED # o relógio é o daqui
	var calm: bool = GameSettings.load_from().reduce_flash # "Reduzir clarões" vale aqui também
	layer.calm_of = func() -> bool: return calm
	director = PowerDirector.new(layer)
	director.node_of = func(id: int): return foe if id == FOE else caster
	_over = Control.new()
	_over.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	_over.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_over.draw.connect(_draw_over)
	add_child(_over)
	note = Label.new()
	note.add_theme_font_size_override("font_size", 16)
	note.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.8))
	note.add_theme_constant_override("outline_size", 5)
	note.position = Vector2(14, 10)
	_over.add_child(note)
	_help = note.duplicate()
	_help.text = "← →  andar     Espaço, clique ou A  usar     Esc  sair"
	_help.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_LEFT)
	_help.position = Vector2(14, -34)
	_help.visible = false
	_over.add_child(_help)
	focus_exited.connect(let_go)
	resized.connect(_frame)
	set_process(false)


func _build_stage() -> void:
	var world := WorldEnvironment.new()
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color("4a5674")
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color("7d8aab")
	env.ambient_light_energy = 0.5
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.tonemap_exposure = 0.95
	env.glow_enabled = true # como no jogo (app_ui.gd)
	env.glow_intensity = 0.6
	env.glow_bloom = 0.0
	env.glow_hdr_threshold = 1.0
	env.glow_blend_mode = Environment.GLOW_BLEND_MODE_SCREEN
	world.environment = env
	_stage.add_child(world)
	var sun := DirectionalLight3D.new()
	sun.rotation_degrees = Vector3(-32, 38, 0)
	sun.light_energy = 0.75
	sun.light_color = Color("ffd2ab")
	sun.shadow_enabled = true
	_stage.add_child(sun)
	_box(_stage, Vector3(120, 0.2, 60), Vector3(0, -0.1, 0), Color("6f7a52"))
	_box(_stage, Vector3(120, 0.02, 3.4), Vector3(0, 0.0, 0), Color("8c7a62"))
	for i in 11:
		var high := 2.4 + 0.4 * (i % 2)
		_box(_stage, Vector3(3.0, high, 2.4), Vector3(-22.0 + i * 4.4, high * 0.5, -4.6), Color("b59f7e") if i % 2 == 0 else Color("a88868"))
		_box(_stage, Vector3(3.3, 0.25, 2.7), Vector3(-22.0 + i * 4.4, high + 0.1, -4.6), Color("7a4632"))
	_wall = Node3D.new() # o prédio em que o fio do balanço prende
	_stage.add_child(_wall)
	_box(_wall, Vector3(3.4, 9.0, 3.0), Vector3(0, 4.5, 0), Color("9a8a78"))
	_box(_wall, Vector3(3.7, 0.3, 3.3), Vector3(0, 9.1, 0), Color("7a4632"))
	_camera = Camera3D.new()
	_stage.add_child(_camera)
	_camera.current = true


static func _box(on: Node3D, size: Vector3, at: Vector3, color: Color) -> void:
	var node := MeshInstance3D.new()
	var box := BoxMesh.new()
	box.size = size
	node.mesh = box
	var material := StandardMaterial3D.new()
	material.albedo_color = color
	material.roughness = 0.95
	node.material_override = material
	node.position = at
	on.add_child(node)


func _person(id: int):
	var actor = NpcActor.new()
	_stage.add_child(actor)
	actor.setup(id, Vector2i.ZERO, 5, ActionLabels.new(), {})
	actor.apply_observable({"age": 28, "sex": "Male" if id == CASTER else "Female", "stage": "Adult"})
	actor.set_detail(true)
	return actor


func _ready() -> void:
	caster = _person(CASTER)
	foe = _person(FOE)
	_sound = PowerSound.new()
	_sound.setup(layer)
	_stage.add_child(_sound)
	set_process(not power.is_empty())


## Mostra este poder. `p_part`: o pedaço dele que se vê (`PowerModel.parts`); vazio = o que o criador não conhece, e só o desenho aparece.
func show_power(p_power: Dictionary, p_part: Dictionary) -> void:
	var before: Variant = power.get("Look")
	var kept: bool = String(part.get("card", {}).get("id", "")) == String(p_part.get("card", {}).get("id", "")) and before == p_power.get("Look")
	_heard = 0
	power = p_power.duplicate(true)
	part = p_part.duplicate(true)
	_tell()
	if kept and not power.is_empty(): # só os números mudaram: vale do próximo uso em diante
		return
	director.clear()
	layer.clear()
	layer.catalog = Presentation.parse(power.get("Look", {}))
	if _sound != null:
		_sound.prepare()
	if _trail != null:
		_trail.queue_free()
		_trail = null
	health = FULL
	uses = 0
	_began = _clock - LEAD_S * 0.4
	_hit = false
	if caster != null:
		_place()
	set_process(is_inside_tree() and not power.is_empty())


func _tell(why := "") -> void:
	note.text = why
	if why != "" or hands:
		return
	if Model.effect_of(power).is_empty():
		note.text = "Este poder não se vê de fora."
	elif value("alcance", 0.0) > NEAR_M and String(power.Effects[part.at]).begins_with("combat."):
		note.text = "O alvo está a %d m. O poder chega a %d m." % [roundi(NEAR_M), roundi(value("alcance", 0.0))]


# --- com o poder nas mãos ------------------------------------------------------------

func take_hands() -> void:
	if part.is_empty() or caster == null:
		return
	hands = true
	_using = false
	_ready_at = 0.0
	_heard = 0
	health = FULL
	uses = 0
	_help.visible = true
	focus_mode = Control.FOCUS_ALL
	grab_focus()
	director.clear()
	layer.clear()
	_place()
	_tell()


func let_go() -> void:
	if not hands:
		return
	hands = false
	_help.visible = false
	focus_mode = Control.FOCUS_NONE
	health = FULL
	uses = 0
	_began = _clock
	_hit = false
	_place()
	_tell()
	left_hands.emit()


## Usa o poder agora. O que o jogo recusaria (longe demais, ainda recarregando) é recusado aqui, com o motivo.
func use() -> void:
	if not hands or _using:
		return
	if _clock < _ready_at:
		return # a contagem já está à vista
	var away: float = Grid.cell_meters * absf(foe.position.x - caster.position.x)
	if foe.visible and away > value("alcance", 1000.0) + 0.05:
		_tell("Longe demais: o alvo está a %d m e o poder chega a %d m." % [ceili(away), floori(value("alcance", 0.0))])
		return
	_tell()
	if health <= 1.0:
		health = FULL
	_using = true
	_hit = false
	_from = caster.position
	caster.rotation.y = PI * 0.5
	_began = _clock - LEAD_S
	_ready_at = _clock + float((power.get("Cast") if power.get("Cast") is Dictionary else {}).get("CooldownMs", 0)) / 1000.0


func _walk(dt: float) -> void:
	var side := steer
	if has_focus():
		side += Input.get_axis("ui_left", "ui_right") + float(Input.is_physical_key_pressed(KEY_D)) - float(Input.is_physical_key_pressed(KEY_A))
	side = clampf(side, -1.0, 1.0)
	var going := absf(side) > 0.2 and not _using
	caster.routed = going
	caster.stepping = going
	if not going:
		return
	var edge: float = foe.position.x - Grid.units(0.9) if foe.visible else Grid.units(3.0) - (_path * 0.5)
	var start: float = -(maxf(_path, _gap)) * 0.5 - Grid.units(1.0)
	caster.position.x = clampf(caster.position.x + side * Grid.units(WALK_M) * dt, start, maxf(edge, start))
	caster.rotation.y = PI * 0.5 * signf(side)


func _gui_input(event: InputEvent) -> void:
	if not hands:
		return
	if event.is_action_pressed("ui_cancel"):
		accept_event()
		let_go()
	elif event.is_action_pressed("ui_accept") or (event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT):
		accept_event()
		use()
	elif event.is_action("ui_left") or event.is_action("ui_right") or event.is_action("ui_up") or event.is_action("ui_down"):
		accept_event() # anda, não troca de botão


func value(id: String, fallback: float) -> float:
	return float(part.get("values", {}).get(id, fallback))


func _place() -> void:
	var card := String(part.get("card", {}).get("id", ""))
	var token := String(power.Effects[part.at]) if not part.is_empty() else ""
	_move = {"movement.ascend": "flight", "movement.leap": "leap", "movement.tether": "tether", "movement.sprint": "run", "movement.glide": "glide"}.get(token.get_slice(":", 0), "")
	var reach := value("alcance", NEAR_M)
	_path = Grid.units(minf(reach, PATH_M)) if _move in ["leap", "tether"] else Grid.units(PATH_M) if _move in ["run", "glide"] else 0.0
	var gap := Grid.units(clampf(reach, 2.5, NEAR_M)) if token.begins_with("combat.") else Grid.units(3.0)
	if token.begins_with("npc.health"):
		gap = Grid.units(1.4)
	if hands and token.begins_with("combat."): # começa fora do alcance: chegar perto faz parte
		gap += Grid.units(2.0)
	_gap = gap
	var alone: bool = _move != "" or token.begins_with("attribute.")
	foe.visible = not alone
	_wall.visible = _move == "tether"
	_from = Vector3(-(_path if _path > 0.0 else gap) * 0.5, 0, 0.3)
	_stand(caster, _from, PI * 0.5)
	_stand(foe, Vector3(gap * 0.5, 0, 0.3), -PI * 0.5)
	_wall.position = Vector3(0, 0, -3.4)
	var wide := maxf(_path, gap)
	var up := 0.0
	if _move == "flight":
		up = Grid.units(minf(value("altura", 10.0), 12.0))
	elif _move == "leap":
		up = Grid.units(minf(value("altura", 5.0), 16.0))
	elif _move == "tether":
		up = 4.5
	elif _move == "glide":
		up = Grid.units(8.0)
	var blast := Grid.units(value("raio", 0.0))
	_shown = Vector3(wide, up, blast)
	_frame()


## Quem usa e o alvo cabem inteiros, com folga dos lados, na largura que o quadro tiver.
func _frame() -> void:
	if _camera == null or not _camera.is_inside_tree():
		return
	var side := tan(deg_to_rad(FOV * 0.5)) * (size.x / size.y if size.x > 0.0 and size.y > 0.0 else 1.2)
	var far := maxf(3.4, maxf((_shown.x * 0.5 + Grid.units(1.3)) / side, _shown.y * 0.95)) + _shown.z * 0.7
	_camera.fov = FOV
	_camera.position = Vector3(far * 0.12, 1.1 + far * 0.1, far + 0.6)
	_camera.look_at(Vector3(0, 0.62 + _shown.y * 0.42, 0))


func _stand(actor, at: Vector3, yaw: float) -> void:
	actor.position = at
	actor._from = at
	actor._to = at
	actor.rotation.y = yaw


func _process(delta: float) -> void:
	if not is_visible_in_tree() or caster == null:
		return
	var dt := minf(delta, 0.05)
	_clock += dt
	var t := _clock - _began - LEAD_S if not hands or _using else -LEAD_S
	var cast: Dictionary = power.get("Cast") if power.get("Cast") is Dictionary else {}
	var windup := float(cast.get("WindupMs", 0)) / 1000.0
	var flight := 0.0
	if value("velocidade", 0.0) > 0.0 and _move == "":
		flight = Grid.cell_meters * absf(foe.position.x - caster.position.x) / value("velocidade", 1.0)
	var out := windup + flight
	var lasts := maxf(windup + float(cast.get("DurationMs", 0)) / 1000.0, out)
	var travel := _travel_s()
	var hold := minf(value("tempo", 0.0), 2.5)
	if t >= 0.0:
		_act(t, windup, out, maxf(lasts, travel), travel)
		if t >= out and not _hit:
			_land()
	else:
		director.observe(CASTER, caster, _state([], {}), _clock * 1000.0)
	if _move == "run":
		_run(t, dt)
	var over := maxf(maxf(lasts, travel), out + hold)
	if hands:
		if _using and t > over:
			_using = false
			if _move != "":
				_place()
		if _move != "run" or not _using:
			_walk(dt)
		var left := _ready_at - _clock
		if left > 0.0 and not _using:
			note.text = "Recarregando: %s s" % String.num(left, 1).replace(".", ",")
		elif note.text.begins_with("Recarregando"):
			note.text = ""
	elif t > over + REST_S:
		_began = _clock
		_hit = false
		_heard += 1
		if health <= 1.0:
			health = FULL
		_place()
	director.step(dt, _clock * 1000.0)
	for actor in [caster, foe]:
		if actor.visible:
			actor.animate(dt)
	layer.advance(dt)
	_viewport.audio_listener_enable_3d = _heard < HEARD
	_camera.fov = FOV + _kick * 0.5
	_said = maxf(_said - dt, 0.0)
	_over.queue_redraw()


func _travel_s() -> float:
	match _move:
		"flight": return 3.2
		"leap": return clampf(sqrt(value("altura", 5.0)) * 0.55, 0.5, 2.6)
		"glide": return clampf(Grid.cell_meters * _path / maxf(value("velocidade", 10.0), 1.0), 0.8, 3.0)
		"tether": return clampf(Grid.cell_meters * _path / maxf(value("velocidade", 10.0), 1.0), 0.8, 3.0)
		"run": return PATH_M / maxf(value("velocidade", 10.0), 1.0)
	return 0.0


func _state(casts: Array, air: Dictionary) -> Dictionary:
	return {"manifested": false, "form": "", "charge": 0.0, "energy": 0.0, "energy_max": 0.0, "casts": casts, "air": air}


func _act(t: float, windup: float, out: float, lasts: float, travel: float) -> void:
	var start := (_began + LEAD_S) * 1000.0
	var now := _clock * 1000.0
	var id: Variant = (power.get("Cast") if power.get("Cast") is Dictionary else {}).get("EffectId")
	var casts: Array = []
	if id != null and String(id) != "" and t <= lasts + 0.05:
		var self_made: bool = not foe.visible
		var one := {"effect": String(id), "start": start, "duration": lasts * 1000.0, "release": start + windup * 1000.0, "hit": start + out * 1000.0,
			"target": -1 if self_made else FOE, "has_cell": false, "cell": Vector2i.ZERO}
		if _move == "leap" or _move == "flight":
			one.hit = 0.0
		casts.append(one)
	var air := {}
	var going := t - windup
	if _move != "" and _move != "run" and going >= 0.0 and going <= travel:
		var high := value("altura", 4.0)
		air = {"kind": _move, "start": start + windup * 1000.0, "end": start + (windup + travel) * 1000.0, "height": 0.0, "apex": 0.0, "from_height": 0.0, "to_height": 0.0}
		if _move == "flight":
			air.height = minf(minf(high, 12.0), value("velocidade", 5.0) * maxf(going, 0.05)) if going < travel - 0.9 else 0.0
			caster.position = _from + Vector3(sin(going * 0.9) * 1.6 - _from.x * smoothstep(0.0, 1.5, going), 0, 0)
		else:
			air.apex = minf(high, 16.0) if _move == "leap" else 3.0
			if _move == "glide":
				air.kind = "leap" # o motor o leva como um salto que só desce
				air.from_height = minf(Grid.cell_meters * _path / maxf(value("planeio", 3.0), 1.0), 8.0)
				air.apex = air.from_height / 4.0
			caster.position = _from + Vector3(_path * going / travel, 0, 0)
			if _move == "tether":
				air["hold"] = Vector3(_wall.position.x, 8.4 * Grid.cell_meters, -1.9)
	director.observe(CASTER, caster, _state(casts, air), now)


func _run(t: float, dt: float) -> void:
	if _trail == null:
		var runs: Array = power.get("Look", {}).get("runs", [])
		_trail = SpeedTrail.new(caster, SpeedLook.parse(runs[0] if not runs.is_empty() else null))
		_stage.add_child(_trail)
	var going: bool = t >= 0.0 and t <= _travel_s()
	caster.routed = going
	caster.stepping = going
	caster.running = going
	if going:
		caster.position = _from + Vector3(Grid.units(value("velocidade", 10.0)) * t, 0, 0)
	_trail.follow(dt, going)


## O golpe chegou: a vida do alvo muda no que o poder diz.
func _land() -> void:
	_hit = true
	uses += 1
	_said = 1.3
	var head := String(power.Effects[part.at]).get_slice(":", 0) if not part.is_empty() else ""
	if head in ["combat.projectile", "combat.beam", "combat.burst"]:
		health = maxf(health - roundf(value("forca", 0.0)), 0.0)
	elif head.begins_with("npc.health") or head.begins_with("area"):
		health = minf(health + value("forca", 0.0), FULL) if uses > 1 else minf(30.0 + value("forca", 0.0), FULL)


func _draw_over() -> void:
	if hands:
		_over.draw_rect(Rect2(Vector2.ONE, _over.size - Vector2.ONE * 2.0), Color("f0c75e"), false, 2.0)
	if part.is_empty() or foe == null or not foe.visible or not is_inside_tree():
		return
	var head := String(power.Effects[part.at]).get_slice(":", 0)
	var hurts: bool = head in ["combat.projectile", "combat.beam", "combat.burst"]
	var heals: bool = head.begins_with("npc.health") or head.begins_with("area")
	var at := _camera.unproject_position(foe.position + Vector3(0, 1.5, 0)) * (_over.size / Vector2(_viewport.size))
	var font := get_theme_default_font()
	if hurts or heals:
		var shown := health if uses > 0 or hurts else 30.0
		var box := Rect2(at - Vector2(42, 5), Vector2(84, 9))
		_over.draw_rect(box.grow(2), Color(0, 0, 0, 0.55))
		_over.draw_rect(Rect2(box.position, Vector2(box.size.x * shown / FULL, box.size.y)), Color("7fdc8a") if shown > 50.0 else Color("ffcf5a") if shown > 20.0 else Color("ff6a5a"))
	if _said > 0.0 and head != "":
		var text := "−%d" % roundi(value("forca", 0.0)) if hurts else "+%d" % roundi(value("forca", 0.0)) if heals else "preso por %s s" % String.num(value("tempo", 0.0), 1).replace(".", ",") if head == "combat.grab" else ""
		if hurts and health <= 1.0:
			text += "  caiu"
		_over.draw_string_outline(font, at + Vector2(-60, -14 - (1.3 - _said) * 22.0), text, HORIZONTAL_ALIGNMENT_CENTER, 120, 22, 6, Color(0, 0, 0, 0.8 * minf(_said * 2.0, 1.0)))
		_over.draw_string(font, at + Vector2(-60, -14 - (1.3 - _said) * 22.0), text, HORIZONTAL_ALIGNMENT_CENTER, 120, 22, Color(1, 0.95, 0.85, minf(_said * 2.0, 1.0)))
