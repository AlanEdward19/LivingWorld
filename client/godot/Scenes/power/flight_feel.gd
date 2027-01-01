extends Node3D
## #1369: voar, na tela de quem joga. A arrancada levanta poeira do chão e abre a câmera; no ar o vento cresce com a velocidade, as mãos riscam o céu e
## a câmera deita na curva; a freada fecha a câmera; o pouso forte abre um anel de pó. Só lê a altura e a pose que o motor já deu (`power_body.gd`).
## Dorme enquanto ninguém com poder está à vista (`power_wire.gd` o acorda); com a corrida extrema na tela, a câmera e as linhas são dela.

const VAPOR := preload("res://shaders/power/vapor.gdshader")
const BOOM_MPS := 200.0 ## perto do som o ar condensa em volta do corpo
const CONE_S := 0.7
const Grid := preload("res://Scenes/grid.gd")
const SpeedFeel := preload("res://Scenes/speed/speed_feel.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const LINES := preload("res://shaders/speed/screen_plain.gdshader")

const OFF_GROUND_U := 0.12 ## u: acima disto saiu do chão
const WIND_MPS := 4.0 ## m/s desenhados: daqui para cima se ouve o vento
const FULL_MPS := 30.0
const RIBBON_MPS := 12.0 ## as mãos começam a riscar o ar
const FOV := 13.0 ## graus: o quanto a velocidade abre a câmera
const KICK := 7.0 ## graus: o tranco da arrancada; a freada e o pouso puxam para dentro
const KICK_BACK := 3.4 ## 1/s
const LEAN := 0.09 ## rad: o quanto a câmera deita na curva
const EASE := 6.0
const HARD_FALL_MPS := 7.0 ## caindo mais depressa que isto, o pouso levanta pó
const JUMP_U := 6.0 ## u num quadro: foi um corte de cena, não um voo
const POINTS := 16 ## pontos de cada risco
const POINT_S := 0.03
const RING_S := 0.55
const BITS := 7
const DUST := Color("b9a585")

var app
var layer
var weight := 0.0 ## 0..1: o quanto o voo se sente
var kick := 0.0 ## graus
var up := false ## o corpo está no ar por voo
var pace := 0.0 ## m/s desenhados, em qualquer direção
var fall := 0.0 ## m/s para baixo
var takeoffs := 0
var landings := 0
var ring: MeshInstance3D
var canvas: CanvasLayer
var lines: ColorRect
var ribbons: MeshInstance3D
var wind: AudioStreamPlayer
var booms := 0 ## quantas vezes estourou a barreira
var cone: MeshInstance3D
var _cone_left := 0.0
var _boomed := false
var _ring_left := 0.0
var _ring_size := 1.0
var _last := Vector3.INF
var _was := 0.0
var _yaw := 0.0
var _phase := 0.0
var _point_s := 0.0
var _trail: Array = [[], []] ## os pontos por onde cada mão passou, do mais novo ao mais velho
var _ruling := false ## a câmera está com o voo


static func attach(owner, power_layer) -> Node3D:
	var made := new()
	made.name = "FlightFeel"
	made.app = owner
	made.layer = power_layer
	power_layer.add_child(made)
	made.set_process(false)
	return made


## Alguém com poder entrou à vista (ou o último saiu).
func wake(on: bool) -> void:
	if not on:
		_rest()
	set_process(on)


func _process(delta: float) -> void:
	var started := Time.get_ticks_usec()
	step(delta)
	FrameCost.add("flight_feel", started)


## O corpo que quem joga conduz, se ele tem poder à vista.
func _mine() -> Variant:
	var hud = app.player_hud
	if hud == null or not hud.is_active:
		return null
	var actor = app.world_view.npc_nodes.get(hud.npc_id)
	return actor if actor != null and is_instance_valid(actor) and actor.power != null else null


func step(delta: float) -> void:
	if delta <= 0.0:
		return
	var actor = _mine()
	if actor == null:
		if _last != Vector3.INF:
			_rest()
		return
	var at: Vector3 = actor.power.drawn_at()
	var moved := at - _last if _last != Vector3.INF else Vector3.ZERO
	_last = at
	if moved.length() > JUMP_U:
		moved = Vector3.ZERO
		_trail = [[], []]
	var air: Dictionary = _air(actor)
	var flies: bool = air.get("kind", "") == "flight" or up and actor.power.lift > OFF_GROUND_U and air.is_empty()
	var high: bool = flies and actor.power.lift > OFF_GROUND_U
	if not up and not high and weight <= 0.0 and kick == 0.0 and _ring_left <= 0.0 and _cone_left <= 0.0:
		_give_camera_back()
		if ribbons != null and ribbons.visible:
			ribbons.visible = false
			_trail = [[], []]
		return # no chão, nada disto custa mais que esta conta
	var now := moved.length() / Grid.units(1.0) / delta
	var sinks := maxf(-moved.y / Grid.units(1.0) / delta, 0.0)
	pace = lerpf(pace, now, 1.0 - exp(-10.0 * delta))
	_barrier(actor, moved, high, delta)
	if high and not up:
		_take_off(actor)
	elif up and not high:
		_land(actor)
	fall = lerpf(fall, sinks, 1.0 - exp(-14.0 * delta))
	up = high
	var goal := smoothstep(WIND_MPS, FULL_MPS, pace) if up else 0.0
	if up and weight - goal > 0.35 and kick > -1.0: # freou de repente no ar
		kick = -KICK * 0.6
	weight = move_toward(lerpf(weight, goal, 1.0 - exp(-EASE * delta)), goal, 0.15 * delta)
	kick = move_toward(lerpf(kick, 0.0, 1.0 - exp(-KICK_BACK * delta)), 0.0, 0.4 * delta)
	_camera(delta)
	_wind_lines(delta)
	_ribbons(actor, delta)
	_sound()
	_spread(delta)


## Encostou na velocidade do som: o vapor abre em cone, o estrondo sacode quem está embaixo e a câmera leva o tranco. Uma vez por arrancada.
func _barrier(actor, moved: Vector3, high: bool, delta: float) -> void:
	if high and pace > BOOM_MPS and not _boomed:
		_boomed = true
		booms += 1
		kick = KICK * 1.5
		_cone_left = CONE_S
		if cone == null:
			_build_cone()
		layer.thump(_last, 0.45)
	elif pace < BOOM_MPS * 0.6:
		_boomed = false
	if _cone_left <= 0.0:
		return
	_cone_left = maxf(0.0, _cone_left - delta)
	cone.visible = _cone_left > 0.0
	var age := 1.0 - _cone_left / CONE_S
	(cone.material_override as ShaderMaterial).set_shader_parameter("age", age)
	var way := moved.normalized() if moved.length() > 0.001 else cone.basis.y.normalized()
	var wide: float = (1.0 + 1.6 * age) * actor.scale.x
	cone.global_transform = Transform3D(Basis(Quaternion(Vector3.UP, way)).scaled(Vector3(wide, wide, wide)), _last + Vector3(0, 0.5 * actor.scale.y, 0) - way * 0.35 * wide)


func _build_cone() -> void:
	cone = MeshInstance3D.new()
	var shape := CylinderMesh.new()
	shape.top_radius = 0.22
	shape.bottom_radius = 1.15
	shape.height = 1.1
	shape.cap_top = false
	shape.cap_bottom = false
	shape.radial_segments = 40
	cone.mesh = shape
	cone.top_level = true
	cone.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var skin := ShaderMaterial.new()
	skin.shader = VAPOR
	cone.material_override = skin
	add_child(cone)


func _air(actor) -> Dictionary:
	if app.store == null:
		return {}
	return app.store.npcs.get(app.player_hud.npc_id, {}).get("power", {}).get("air", {})


func _calm() -> bool:
	return app.settings != null and app.settings.reduce_flash


func _share(of: String) -> float:
	return float(app.settings.get(of)) if app.settings != null else 1.0


## Saiu do chão: o pó foge em roda dos pés e a câmera abre.
func _take_off(actor) -> void:
	takeoffs += 1
	kick = KICK
	_burst(actor.position, 1.0)
	layer.thump(actor.position, 0.16)


## Pousou. Descer devagar não levanta nada; o tranco e o som do pouso forte são do diretor.
func _land(actor) -> void:
	landings += 1
	if fall >= HARD_FALL_MPS:
		kick = -KICK * clampf(fall / 20.0, 0.4, 1.0)
		_burst(actor.position, clampf(fall / 14.0, 0.7, 2.2))


func _burst(at: Vector3, size: float) -> void:
	if ring == null:
		_build_ring()
	var ground: float = layer.height_under(at)
	ring.position = Vector3(at.x, ground + 0.06, at.z)
	ring.visible = true
	_ring_left = RING_S
	_ring_size = size
	if layer.bits.is_valid():
		for i in BITS:
			var out := Vector3.RIGHT.rotated(Vector3.UP, TAU * i / BITS)
			layer.bits.call(ring.position + out * 0.3, (out + Vector3(0, 0.7, 0)) * 1.6 * size, DUST, 0.03 * size)


func _build_ring() -> void:
	ring = MeshInstance3D.new()
	var shape := TorusMesh.new()
	shape.inner_radius = 0.72
	shape.outer_radius = 1.0
	shape.rings = 28
	shape.ring_segments = 6
	ring.mesh = shape
	ring.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	var skin := StandardMaterial3D.new()
	skin.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	skin.albedo_color = Color(DUST, 0.0)
	ring.material_override = skin
	add_child(ring)


func _spread(delta: float) -> void:
	if _ring_left <= 0.0:
		return
	_ring_left = maxf(0.0, _ring_left - delta)
	var t := 1.0 - _ring_left / RING_S
	var wide := lerpf(0.25, 2.4 * _ring_size, 1.0 - pow(1.0 - t, 3.0))
	ring.scale = Vector3(wide, wide * 0.35, wide)
	(ring.material_override as StandardMaterial3D).albedo_color.a = 0.5 * pow(1.0 - t, 1.5)
	ring.visible = _ring_left > 0.0


## A corrida extrema escreve na mesma câmera: enquanto ela está na tela, o voo não mexe nela.
func _camera(delta: float) -> void:
	var turned := angle_difference(_yaw, app.rig.view_yaw) / delta
	_yaw = app.rig.view_yaw
	if app.speed_feel != null:
		_ruling = false
		return
	_ruling = true
	var much := _share("speed_view")
	app.rig.speed_fov = (FOV * weight + (0.0 if _calm() else kick)) * much
	app.rig.speed_lean = lerpf(app.rig.speed_lean, clampf(turned * 0.05, -LEAN, LEAN) * weight * much, 1.0 - exp(-5.0 * delta))


func _give_camera_back() -> void:
	if _ruling and app.speed_feel == null and is_instance_valid(app.rig):
		app.rig.speed_fov = 0.0
		app.rig.speed_lean = 0.0
	_ruling = false


func _wind_lines(delta: float) -> void:
	var strength := weight * weight * 0.8 * _share("speed_lines") if app.speed_feel == null else 0.0
	if lines == null:
		if strength <= 0.01:
			return
		_build_lines()
	lines.visible = strength > 0.01
	if not lines.visible:
		return
	_phase += delta * (0.6 + 1.4 * weight)
	var size: Vector2 = lines.get_viewport_rect().size
	var skin: ShaderMaterial = lines.material
	skin.set_shader_parameter("strength", strength)
	skin.set_shader_parameter("phase", _phase)
	skin.set_shader_parameter("aspect", size.x / maxf(size.y, 1.0))


func _build_lines() -> void:
	canvas = CanvasLayer.new()
	canvas.layer = 1 # por baixo da interface
	lines = ColorRect.new()
	lines.set_anchors_preset(Control.PRESET_FULL_RECT)
	lines.mouse_filter = Control.MOUSE_FILTER_IGNORE
	var skin := ShaderMaterial.new()
	skin.shader = LINES
	lines.material = skin
	canvas.add_child(lines)
	add_child(canvas)


## Dois riscos finos de vapor atrás das mãos, que somem na ponta.
func _ribbons(actor, delta: float) -> void:
	var drawn := smoothstep(RIBBON_MPS, FULL_MPS, pace) if up else 0.0
	if ribbons == null:
		if drawn <= 0.0:
			return
		_build_ribbons()
	_point_s += delta
	if _point_s >= POINT_S:
		_point_s = 0.0
		var side: Vector3 = actor.basis.x.normalized() * 0.24 * actor.scale.x
		var hand: Vector3 = _last + Vector3(0, 0.75 * actor.scale.y, 0)
		for i in 2:
			if drawn > 0.0:
				_trail[i].push_front([hand + side * (1.0 if i == 0 else -1.0), drawn])
			if _trail[i].size() > (POINTS if drawn > 0.0 else 0):
				_trail[i].pop_back()
	var mesh: ImmediateMesh = ribbons.mesh
	mesh.clear_surfaces()
	ribbons.visible = _trail[0].size() > 2
	if not ribbons.visible:
		return
	for points: Array in _trail:
		mesh.surface_begin(Mesh.PRIMITIVE_TRIANGLE_STRIP)
		for k in points.size():
			var fade := 1.0 - float(k) / (points.size() - 1)
			mesh.surface_set_color(Color(0.95, 0.97, 1.0, 0.34 * fade * points[k][1]))
			mesh.surface_add_vertex(points[k][0] + Vector3(0, 0.022 * fade, 0))
			mesh.surface_set_color(Color(0.95, 0.97, 1.0, 0.0))
			mesh.surface_add_vertex(points[k][0] - Vector3(0, 0.022 * fade, 0))
		mesh.surface_end()


func _build_ribbons() -> void:
	ribbons = MeshInstance3D.new()
	ribbons.mesh = ImmediateMesh.new()
	ribbons.top_level = true
	ribbons.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	ribbons.custom_aabb = AABB(Vector3.ONE * -4096.0, Vector3.ONE * 8192.0)
	var skin := StandardMaterial3D.new()
	skin.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	skin.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	skin.vertex_color_use_as_albedo = true
	skin.cull_mode = BaseMaterial3D.CULL_DISABLED
	ribbons.material_override = skin
	add_child(ribbons)


func _sound() -> void:
	var loud := maxf(weight * 0.4, absf(kick) / KICK * 0.12) if app.speed_feel == null else 0.0
	if wind == null:
		if loud <= 0.01:
			return
		wind = AudioStreamPlayer.new()
		wind.stream = SpeedFeel._wind_noise()
		wind.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master"
		add_child(wind)
	wind.volume_db = linear_to_db(maxf(loud, 0.0001))
	wind.pitch_scale = 0.65 + 0.75 * weight
	if loud > 0.01 and not wind.playing:
		wind.play()
	elif loud <= 0.01 and wind.playing:
		wind.stop()


func _rest() -> void:
	_give_camera_back()
	weight = 0.0
	kick = 0.0
	pace = 0.0
	fall = 0.0
	up = false
	_last = Vector3.INF
	_trail = [[], []]
	_ring_left = 0.0
	if ring != null:
		ring.visible = false
	_cone_left = 0.0
	_boomed = false
	if cone != null:
		cone.visible = false
	if ribbons != null:
		ribbons.visible = false
	if lines != null:
		lines.visible = false
	if wind != null:
		wind.stop()


func _exit_tree() -> void:
	_give_camera_back()
