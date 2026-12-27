extends RefCounted
## #1164: correr muito acima de uma pessoa, na tela. O motor diz quanto do tempo o mundo anda (`worldScale`, #1163): a chuva, a neve, a fumaça, a água e o gesto
## dos outros vão nessa escala; o corpo abre um túnel nas gotas, levanta poeira e risca o ar; o som de fora abafa e o próprio passo e o vento vêm à frente; a
## câmera abre, chega perto e inclina. Nasce quando alguém passa da corrida comum e se desfaz quando ele para. O mundo não sabe de nada disto.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const SpeedRain := preload("res://Scenes/speed/speed_rain.gd")
const Streaks := preload("res://Scenes/speed/speed_streaks.gd")

const FAST_MPS := 9.0 ## a partir daqui a tela sente a corrida
const FULL_MPS := 24.0
const EASE := 7.0 ## 1/s: a escala da tela alcança a do motor sem salto
const REST_S := 1.0
const POLL_S := 0.2 ## enquanto o mundo anda devagar, o relógio relê o motor a cada tanto (quem freia não manda comando)
const FOV := 16.0
const LEAN := 0.05
const TUNNEL_S := 0.4 ## segundos de mundo que as gotas levam para fechar o caminho
const NEAR := "Near"

const LINES := """
shader_type canvas_item;
uniform float strength = 0.0;
uniform float phase = 0.0;
uniform float aspect = 1.78;
float hash(float n) { return fract(sin(n * 12.9898) * 43758.5453); }
void fragment() {
	vec2 p = (UV - 0.5) * vec2(aspect, 1.0);
	float r = length(p);
	float turn = atan(p.y, p.x) / TAU + 0.5;
	float seen = 0.0;
	for (int i = 0; i < 2; i++) {
		float many = i == 0 ? 110.0 : 170.0;
		float id = floor(turn * many) + float(i) * 311.0;
		float h = hash(id);
		float across = abs(fract(turn * many) - 0.5) * 2.0;
		float along = fract(r * 0.9 - phase * (0.7 + h) + h * 7.0);
		seen += step(0.74, h) * (1.0 - smoothstep(0.1, 0.6, across)) * smoothstep(0.35, 0.95, along) * (1.0 - smoothstep(0.95, 1.0, along));
	}
	COLOR = vec4(0.93, 0.96, 1.0, clamp(seen, 0.0, 1.0) * smoothstep(0.36, 0.85, r) * strength);
}
"""

var app
var target := 1.0 ## a escala que o motor disse
var share := 1.0 ## a da tela agora
var pace := 0.0 ## m/s de mundo do corpo do jogador
var weight := 0.0 ## 0..1
var root: Node3D
var canvas: CanvasLayer
var lines: ColorRect
var dust: CPUParticles3D
var wisps: CPUParticles3D
var rain: SpeedRain
var wind: AudioStreamPlayer
var _particles: Array = [] ## [nó, a escala que ele tinha]
var _path: Array = [] ## [posição, segundos de mundo]
var _world_s := 0.0
var _last := Vector3.INF
var _yaw := 0.0
var _still := 0.0
var _poll := 0.0
var _phase := 0.0
var _filter: AudioEffectLowPassFilter
var _pitch: AudioEffectPitchShift
static var _noise: AudioStreamWAV


static func attach(app) -> void:
	detach(app)
	app.player_hud.scale_heard = func(scale: float, at_ms: float) -> void: _changed(app, scale, at_ms)
	var npcs = app.world_view.npcs
	npcs.streaks_wanted = func() -> void: npcs.streaks = Streaks.new(app.world_view)


static func detach(app) -> void:
	if app.speed_feel != null:
		app.speed_feel.undo()
	var npcs = app.world_view.npcs
	if npcs != null and npcs.streaks != null:
		npcs.streaks.clear()
		npcs.streaks = null


## A escala que o status do motor trouxe.
static func heard(app, scale: float) -> void:
	if app.player_hud != null:
		app.player_hud.world_scale = scale
	if app.speed_feel == null:
		if scale >= 1.0 or app.world_view == null:
			return
		app.speed_feel = new(app)
	app.speed_feel.target = scale


## A pose do corpo trouxe outra escala: o relógio da tela muda de passo já, no instante do motor, sem esperar a próxima leitura do status.
static func _changed(app, scale: float, at_ms: float) -> void:
	var status: Dictionary = app.clock_panel.status.duplicate() if app.clock_panel != null else {}
	if status.get("loopTicksPerSecond") == null:
		heard(app, scale)
		return
	var before := float(status.worldScale) if status.get("worldScale") != null else 1.0
	status.loopTicksPerSecond = float(status.loopTicksPerSecond) * scale / before
	status.worldScale = scale
	status.atMs = at_ms
	app.clock_panel.status = status
	app._on_clock_status(status)


## O corpo do jogador já corre bastante para a tela sentir, com ou sem escala?
static func wanted(app) -> bool:
	return app.player_hud != null and app.player_hud.is_active and app.player_hud.run_mps > FAST_MPS


func _init(owner) -> void:
	app = owner
	root = Node3D.new()
	root.name = "SpeedFeel"
	app.world_view.add_child(root)
	_build_lines()
	_build_air()
	_build_sound()
	for kind in ["GPUParticles3D", "CPUParticles3D"]:
		for node in app.world_view.find_children("*", kind, true, false):
			if not root.is_ancestor_of(node):
				_particles.append([node, node.speed_scale])


func body() -> Variant:
	var hud = app.player_hud
	return app.world_view.npc_nodes.get(hud.npc_id) if hud != null and hud.is_active else null


func step(delta: float) -> void:
	if delta <= 0.0:
		return
	share = lerpf(share, target, 1.0 - exp(-EASE * delta))
	if absf(share - target) < 0.004:
		share = target
	NpcActor.world_share = share
	_world_s += delta * share
	for entry in _particles:
		if is_instance_valid(entry[0]):
			entry[0].speed_scale = entry[1] * share
	var water = app.world_view.terrain.water
	if share < 1.0 and water != null and water.material != null:
		water.lag += delta * (1.0 - share)
		water.material.set_shader_parameter("lag", water.lag)
	_measure(delta)
	_air(delta)
	_camera(delta)
	_sound()
	_poll += delta
	if target < 1.0 and _poll >= POLL_S and app.clock_panel != null:
		_poll = 0.0
		app.clock_panel.refresh()
	_still = _still + delta if target >= 1.0 and share >= 1.0 and weight < 0.01 and rain.weight <= 0.0 and not wanted(app) else 0.0
	if _still > REST_S:
		undo()


func _measure(delta: float) -> void:
	var actor = body()
	var now := 0.0
	if actor != null:
		if _last != Vector3.INF and _last.distance_to(actor.position) < 6.0:
			now = Vector2(actor.position.x - _last.x, actor.position.z - _last.z).length() / Grid.units(1.0) / delta / maxf(share, 0.01)
		_last = actor.position
	else:
		_last = Vector3.INF
	pace = lerpf(pace, now, 1.0 - exp(-10.0 * delta))
	weight = smoothstep(FAST_MPS, FULL_MPS, pace)


func _air(delta: float) -> void:
	var actor = body()
	var lines_on: float = weight * (app.settings.speed_lines if app.settings != null else 1.0)
	_phase += delta * (0.8 + 1.6 * weight)
	lines.visible = lines_on > 0.01
	if lines.visible:
		var size: Vector2 = lines.get_viewport_rect().size
		lines.material.set_shader_parameter("strength", lines_on * 0.55)
		lines.material.set_shader_parameter("phase", _phase)
		lines.material.set_shader_parameter("aspect", size.x / maxf(size.y, 1.0))
	dust.emitting = actor != null and weight > 0.1
	wisps.emitting = dust.emitting and lines_on > 0.05
	dust.speed_scale = share
	if actor != null and _path.size() > 0:
		var way: Vector3 = actor.position - _path[-1][0]
		way.y = 0.0
		if way.length() > 0.01:
			dust.position = actor.position + Vector3(0, 0.05, 0)
			wisps.position = actor.position + Vector3(0, 0.55 * actor.scale.y, 0) - way.normalized() * 0.5
			wisps.rotation.y = atan2(way.x, way.z)
	_carve(actor)
	var camera := root.get_viewport().get_camera_3d()
	if camera != null:
		rain.step(delta, share, 1.0 if share < 0.97 or weight > 0.02 else 0.0, app.world_view.weather, camera.global_position, _path)


## O caminho aberto na chuva: o que o corpo acabou de andar.
func _carve(actor) -> void:
	if actor != null and weight > 0.02 and (_path.is_empty() or _path[-1][0].distance_to(actor.position) > 0.5):
		_path.append([actor.position, _world_s])
	while not _path.is_empty() and (_world_s - _path[0][1] > TUNNEL_S or _path.size() > 40):
		_path.pop_front()


func _camera(delta: float) -> void:
	var rig = app.rig
	var how_much: float = weight * (app.settings.speed_view if app.settings != null else 1.0)
	var turned := angle_difference(_yaw, rig.view_yaw) / delta
	_yaw = rig.view_yaw
	rig.speed_fov = FOV * how_much
	rig.speed_near = how_much
	rig.speed_lean = lerpf(rig.speed_lean, clampf(turned * 0.03, -LEAN, LEAN) * how_much, 1.0 - exp(-6.0 * delta))
	if how_much <= 0.0 and absf(rig.speed_lean) < 0.0005:
		rig.speed_lean = 0.0


func _sound() -> void:
	var muffled := clampf((1.0 - share) / 0.7, 0.0, 1.0)
	if _filter != null:
		_filter.cutoff_hz = 20000.0 * pow(0.04, muffled)
		_pitch.pitch_scale = lerpf(1.0, 0.62, muffled)
		var bus := AudioServer.get_bus_index("SFX")
		for i in AudioServer.get_bus_effect_count(bus):
			if AudioServer.get_bus_effect(bus, i) in [_filter, _pitch]:
				AudioServer.set_bus_effect_enabled(bus, i, muffled > 0.01)
	if app.feedback != null:
		app.feedback.near_bus = NEAR if muffled > 0.01 else ""
	wind.volume_db = linear_to_db(maxf(weight * 0.35, 0.0001))
	wind.pitch_scale = 0.7 + 0.7 * weight
	if weight > 0.02 and not wind.playing:
		wind.play()
	elif weight <= 0.02 and wind.playing:
		wind.stop()


func undo() -> void:
	NpcActor.world_share = 1.0
	for entry in _particles:
		if is_instance_valid(entry[0]):
			entry[0].speed_scale = entry[1]
	rain.give_back(app.world_view.weather)
	if app.rig != null:
		app.rig.speed_fov = 0.0
		app.rig.speed_near = 0.0
		app.rig.speed_lean = 0.0
	if app.feedback != null:
		app.feedback.near_bus = ""
	var bus := AudioServer.get_bus_index("SFX")
	if bus >= 0 and _filter != null:
		for i in range(AudioServer.get_bus_effect_count(bus) - 1, -1, -1):
			if AudioServer.get_bus_effect(bus, i) in [_filter, _pitch]:
				AudioServer.remove_bus_effect(bus, i)
	if is_instance_valid(root):
		root.queue_free()
	if app.speed_feel == self:
		app.speed_feel = null


func _build_lines() -> void:
	canvas = CanvasLayer.new()
	canvas.layer = 1 # por baixo da interface
	lines = ColorRect.new()
	lines.set_anchors_preset(Control.PRESET_FULL_RECT)
	lines.mouse_filter = Control.MOUSE_FILTER_IGNORE
	lines.visible = false
	var made := ShaderMaterial.new()
	made.shader = Shader.new()
	made.shader.code = LINES
	lines.material = made
	canvas.add_child(lines)
	root.add_child(canvas)


func _build_air() -> void:
	dust = CPUParticles3D.new()
	dust.amount = 48
	dust.lifetime = 0.9
	dust.mesh = _puff(0.3, Color(0.72, 0.64, 0.5, 0.55))
	dust.direction = Vector3.UP
	dust.spread = 70.0
	dust.initial_velocity_min = 0.3
	dust.initial_velocity_max = 0.9
	dust.gravity = Vector3(0, -0.7, 0)
	dust.scale_amount_min = 0.5
	dust.scale_amount_max = 1.4
	dust.emission_shape = CPUParticles3D.EMISSION_SHAPE_SPHERE
	dust.emission_sphere_radius = 0.12
	wisps = CPUParticles3D.new()
	wisps.amount = 14
	wisps.lifetime = 0.35
	var thread := BoxMesh.new()
	thread.size = Vector3(0.008, 0.008, 0.9)
	thread.material = _clear(Color(0.92, 0.95, 1.0, 0.35))
	wisps.mesh = thread
	wisps.direction = Vector3.BACK
	wisps.spread = 0.0
	wisps.gravity = Vector3.ZERO
	wisps.local_coords = true
	wisps.initial_velocity_min = -2.6
	wisps.initial_velocity_max = -1.4
	wisps.emission_shape = CPUParticles3D.EMISSION_SHAPE_BOX
	wisps.emission_box_extents = Vector3(0.35, 0.45, 0.2)
	for made in [dust, wisps]:
		made.emitting = false
		made.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		root.add_child(made)
	rain = SpeedRain.new()
	root.add_child(rain)


func _build_sound() -> void:
	if AudioServer.get_bus_index(NEAR) < 0:
		AudioServer.add_bus()
		AudioServer.set_bus_name(AudioServer.bus_count - 1, NEAR)
		AudioServer.set_bus_send(AudioServer.bus_count - 1, "Master")
	var sfx := AudioServer.get_bus_index("SFX")
	if sfx >= 0:
		AudioServer.set_bus_volume_db(AudioServer.get_bus_index(NEAR), AudioServer.get_bus_volume_db(sfx))
		AudioServer.set_bus_mute(AudioServer.get_bus_index(NEAR), AudioServer.is_bus_mute(sfx))
		_filter = AudioEffectLowPassFilter.new()
		_pitch = AudioEffectPitchShift.new()
		for effect in [_filter, _pitch]:
			AudioServer.add_bus_effect(sfx, effect)
			AudioServer.set_bus_effect_enabled(sfx, AudioServer.get_bus_effect_count(sfx) - 1, false)
	wind = AudioStreamPlayer.new()
	wind.stream = _wind_noise()
	wind.bus = NEAR
	root.add_child(wind)


## O vento no ouvido: um ruído grave que emenda, sempre o mesmo (sem sorteio).
static func _wind_noise() -> AudioStreamWAV:
	if _noise != null:
		return _noise
	const RATE := 11025
	var data := PackedByteArray()
	data.resize(RATE * 2 * 2)
	var low := 0.0
	var seed_now := 1
	for i in RATE * 2:
		seed_now = (seed_now * 1103515245 + 12345) & 0x7fffffff
		low = lerpf(low, float(seed_now) / 0x3fffffff - 1.0, 0.06)
		var fade := minf(1.0, minf(i, RATE * 2 - i) / 600.0)
		data.encode_s16(i * 2, int(clampf(low * 3.0 * fade, -1.0, 1.0) * 32000.0))
	_noise = AudioStreamWAV.new()
	_noise.format = AudioStreamWAV.FORMAT_16_BITS
	_noise.mix_rate = RATE
	_noise.loop_mode = AudioStreamWAV.LOOP_FORWARD
	_noise.loop_end = RATE * 2
	_noise.data = data
	return _noise


static func _puff(size: float, color: Color) -> Mesh:
	var quad := QuadMesh.new()
	quad.size = Vector2(size, size)
	quad.material = _clear(color)
	quad.material.billboard_mode = BaseMaterial3D.BILLBOARD_PARTICLES
	quad.material.albedo_texture = _round()
	return quad


## Uma mancha redonda que some na borda.
static func _round() -> Texture2D:
	var ramp := Gradient.new()
	ramp.colors = PackedColorArray([Color(1, 1, 1, 0.8), Color(1, 1, 1, 0.35), Color(1, 1, 1, 0)])
	ramp.offsets = PackedFloat32Array([0.0, 0.5, 1.0])
	var made := GradientTexture2D.new()
	made.gradient = ramp
	made.width = 32
	made.height = 32
	made.fill = GradientTexture2D.FILL_RADIAL
	made.fill_from = Vector2(0.5, 0.5)
	made.fill_to = Vector2(1.0, 0.5)
	return made


static func _clear(color: Color) -> StandardMaterial3D:
	var made := StandardMaterial3D.new()
	made.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	made.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	made.albedo_color = color
	return made
