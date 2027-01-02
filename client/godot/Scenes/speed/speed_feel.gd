extends RefCounted
## #1164: correr muito acima de uma pessoa, na tela. O motor diz quanto do tempo o mundo anda (`worldScale`, #1163): a chuva, a neve, a fumaça, a água e o gesto
## dos outros vão nessa escala; o corpo abre um túnel nas gotas, levanta poeira e risca o ar; o som de fora abafa e o próprio passo e o vento vêm à frente; a
## câmera abre e inclina. Nasce quando alguém passa da corrida comum e se desfaz quando ele para. O mundo não sabe de nada disto.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const SpeedRain := preload("res://Scenes/speed/speed_rain.gd")
const Streaks := preload("res://Scenes/speed/speed_streaks.gd")
const Trail := preload("res://Scenes/speed/speed_trail.gd")
const Look := preload("res://Scenes/speed/speed_look.gd")
const Clock := preload("res://Scenes/speed/speed_clock.gd")
const Gauge := preload("res://Scenes/speed/speed_gauge.gd")
const SnareMarks := preload("res://Scenes/speed/snare_marks.gd")

const FAST_MPS := 9.0 ## a partir daqui a tela sente a corrida
const FULL_MPS := 24.0
const FAR_MPS := 240.0 ## a câmera acaba de abrir
const EASE_IN := 40.0 ## 1/s: o mundo já está devagar no quadro em que o poder acende
const EASE := 7.0 ## 1/s: a escala da tela alcança a do motor sem salto
const REST_S := 1.0
const LOOK_S := 0.15
const STEP_S := 1.0 / 75.0 ## o rastro, as linhas e a chuva não ganham nada em mudar mais vezes que isto por segundo
const POLL_S := 0.5 ## enquanto o mundo anda devagar, o relógio relê o motor a cada tanto (a escala nova já vem com a pose do corpo)
const FOV := 22.0
const CAM_OUT := 5.0 ## 1/s: a câmera abre com a velocidade
const CAM_BACK := 2.2 ## e volta devagar quando ele freia
const LEAN := 0.05
const TUNNEL_S := 0.4 ## segundos de mundo que as gotas levam para fechar o caminho
const NEAR := "Near"
const PUNCH_S := 0.32 ## o tranco do arranque e de cada degrau: só no borrão da borda da tela, nunca na câmera nem no corpo
const BANK := 0.38 ## rad: o quanto o corpo cai para dentro da curva

const LINES := preload("res://shaders/speed/screen.gdshader")
const PLAIN_LINES := preload("res://shaders/speed/screen_plain.gdshader") ## as linhas sem o borrão da borda: não relê a tela
const CALM_S := 1.0 / 30.0 ## o que não segue o corpo (medidor, avisos, som, a força das luzes) se atualiza a este passo

var app
var target := 1.0 ## a escala que o motor disse
var share := 1.0 ## a da tela agora
var pace := 0.0 ## m/s de mundo do corpo do jogador
var weight := 0.0 ## 0..1
var root: Node3D
var canvas: CanvasLayer
var lines: ColorRect
var warning: Label ## o que segura a corrida, dito na tela
var gauge: Gauge ## #1361: o teto e o fôlego de quem corre
var breath: AudioStreamPlayer
var fed := 1.0
var trail: Trail ## a passagem de quem joga: imagens, fitas, descargas, luz, poeira e risco da freada (`speed_trail.gd`)
var look = null ## a aparência do poder, em dado
var rain: SpeedRain
var wind: AudioStreamPlayer
var _weather: Array = [] ## [nó, a escala que ele tinha]: a chuva e a neve
var _particles: Array = [] ## as outras: [nó, a escala que ele tinha]
var _path: Array = [] ## [posição, segundos de mundo]
var _world_s := 0.0
var _last := Vector3.INF
var _yaw := 0.0
var _heading := 0.0 ## o rumo do corpo no quadro anterior
var _still := 0.0
var _held := 0.0 ## s de quadros que ainda não contaram
var _due := 0.0 ## s: o que já se deve à próxima vez; fica abaixo de zero quando ela veio meio quadro antes
var _look_in := 0.0 ## s até olhar de novo se a forma trocou o poder
var _slips := false
var _calm_s := 0.0 ## s desde a última vez do que se atualiza devagar
var _share_seen := NAN ## a escala que as partículas têm
var _share_heard := NAN ## e a que o som tem
var _weight_heard := NAN
var _poll := 0.0
var _phase := 0.0
var _lines_said: Array = [] ## o que as linhas da tela já sabem e quase nunca muda
var _slowing := 0.0 ## 0..1: o quanto freia
var _pace_was := 0.0
var _punch := 0.0
var _cam := 0.0 ## 0..1: o quanto a câmera abriu
var _step_was := 0
var _head := Vector2(0.5, 0.45) ## o ponto da tela para onde o corpo vai
var _worn = null ## o corpo que está com a pose da corrida
var _thaw := 0.0 ## s: acabou a pausa e o corpo ainda não voltou a andar
var _filter: AudioEffectLowPassFilter
var _pitch: AudioEffectPitchShift
static var _noise: AudioStreamWAV
static var _gasp: AudioStreamWAV
static var looks: Dictionary = {} ## `Presentation.runs` do cenário: id -> `speed_look.gd` (`power_wire.gd` põe e tira)


## A aparência da corrida de alguém, pelo que o motor diz dele; nulo = só o ar deslocado.
static func look_of(app, id: int) -> Variant:
	if looks.is_empty() or not "store" in app or app.store == null:
		return null
	return looks.get(app.store.npcs.get(id, {}).get("obs", {}).get("run", ""))


static func attach(app) -> void:
	detach(app)
	Clock.halted = func() -> bool: return is_instance_valid(app.player_hud) and app.player_hud.clock_stopped()
	app.player_hud.scale_heard = func(scale: float, at_ms: float) -> void: _changed(app, scale, at_ms)
	app.player_hud.snares_heard = func(near: Array) -> void:
		if is_instance_valid(app.world_view):
			SnareMarks.show(app.world_view, near)
	var npcs = app.world_view.npcs
	if not looks.is_empty(): # os sons ficam prontos antes do primeiro arranque
		Trail.Sound.prepare()
	npcs.streaks_wanted = func() -> void:
		npcs.streaks = Streaks.new(app.world_view)
		npcs.streaks.settings = app.settings
		npcs.streaks.look_of = func(id: int) -> Variant: return look_of(app, id)


static func detach(app) -> void:
	Clock.halted = Callable()
	if app.speed_feel != null:
		app.speed_feel.undo()
	if app.world_view == null or not is_instance_valid(app.world_view):
		return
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
	var hud = app.player_hud
	return hud != null and hud.is_active and (hud.run_mps > FAST_MPS or hud.run_mps > 0.0 and hud.run_fed < 0.97 or hud.run.full and hud.run_ceiling > 0.0) # fraco demais para correr também se vê, com o porquê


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
				var weather = app.world_view.weather
				(_weather if weather != null and weather.is_ancestor_of(node) else _particles).append([node, node.speed_scale])


static func _slow_down(entries: Array, to: float) -> void:
	for entry in entries:
		if is_instance_valid(entry[0]):
			entry[0].speed_scale = entry[1] * to


func body() -> Variant:
	var hud = app.player_hud
	return app.world_view.npc_nodes.get(hud.npc_id) if hud != null and hud.is_active else null


func step(delta: float) -> void:
	if delta <= 0.0:
		return
	_camera(delta)
	_held += delta
	_due += delta
	if _due < STEP_S - delta * 0.5: # acima de 75 quadros por segundo, só a câmera e o que está colado ao corpo andam em todos
		if trail != null:
			trail.stay_close()
		return
	_due = clampf(_due - STEP_S, -STEP_S, STEP_S * 0.5) # a sobra conta para a próxima vez: a 90 ou a 100 quadros também dá 75
	delta = _held
	_held = 0.0
	share = lerpf(share, target, 1.0 - exp(-(EASE_IN if target < share else EASE) * delta))
	if absf(share - target) < 0.004:
		share = target
	NpcActor.world_share = share
	var stopped := Clock.stopped()
	var moment := 0.0 if stopped else delta ## em pausa, a tela segura tudo como estava: não é freada
	_world_s += moment * share
	if share != _share_seen: # a chuva e a neve, em volta dos olhos, a cada quadro; as dezenas de fumaças, sem pressa
		_slow_down(_weather, share)
		if _calm_s + delta >= CALM_S:
			_share_seen = share
			_slow_down(_particles, share)
	var water = app.world_view.terrain.water
	if share < 1.0 and water != null and water.material != null:
		water.lag += delta * (1.0 - share)
		water.material.set_shader_parameter("lag", water.lag)
	if stopped:
		_thaw = 0.3
	else:
		_thaw = maxf(0.0, _thaw - delta)
		_measure(delta)
	_pass_by(moment, delta)
	_air(moment)
	_calm_s += delta
	var slips: bool = app.player_hud != null and app.player_hud.run_skid > 0.05
	if _calm_s >= CALM_S or slips != _slips: # o aviso da queda não espera
		_slips = slips
		_limits(_calm_s)
		_sound()
		_calm_s = 0.0
	for one: AudioStreamPlayer in [wind, breath]:
		if one != null and one.stream_paused != stopped:
			one.stream_paused = stopped
	_poll += delta
	if target < 1.0 and _poll >= POLL_S and app.clock_panel != null:
		_poll = 0.0
		app.clock_panel.refresh()
	_still = _still + delta if target >= 1.0 and share >= 1.0 and weight < 0.01 and _cam < 0.01 and rain.weight <= 0.0 and not wanted(app) else 0.0
	if _still > REST_S:
		undo()


## O relógio de quem joga a 2× ou 3×: o corpo anda mais na tela, não corre mais no mundo.
func _quick() -> float:
	return maxf(app.player_hud.clock_pace(), 0.01) if app.player_hud != null else 1.0


## O corpo que quem joga deixou (outra pessoa, ninguém) volta a ficar em pé.
func _unbend() -> void:
	if is_instance_valid(_worn) and _worn._rig != null:
		_worn._rig.rush = 0.0
		_worn._rig.bank = 0.0
	_worn = null


func _measure(delta: float) -> void:
	var actor = body()
	var now := 0.0
	if actor != null:
		if _last != Vector3.INF and _last.distance_to(actor.position) < 6.0:
			now = Vector2(actor.position.x - _last.x, actor.position.z - _last.z).length() / Grid.units(1.0) / delta / maxf(share * _quick(), 0.01)
		_last = actor.position
	else:
		_last = Vector3.INF
	if _thaw > 0.0 and now < 0.1 and app.player_hud.run_mps > 0.0:
		return
	pace = lerpf(pace, now, 1.0 - exp(-10.0 * delta))
	weight = smoothstep(FAST_MPS, FULL_MPS, pace)


## A passagem do próprio corpo, no relógio do mundo: com ele quase parado, o rastro fica suspenso atrás de quem corre.
func _pass_by(delta: float, seen: float) -> void:
	var actor = body()
	_look_in -= seen
	if "store" in app and (_look_in <= 0.0 or not is_same(_worn, actor)): # a forma trocou o poder: outra aparência
		_look_in = LOOK_S
		look = look_of(app, app.player_hud.npc_id)
	if trail != null and (trail._actor != actor or (look != null and trail.look != look)):
		trail.reparent(app.world_view)
		trail.let_go()
		trail = null
	if not is_same(_worn, actor):
		_unbend()
		_worn = actor
		_slowing = 0.0
		_pace_was = 0.0
		_heading = actor.rotation.y if actor != null else 0.0
	if actor == null:
		return
	if trail == null:
		trail = Trail.new(actor, look, true)
		trail.shadowing = true
		trail.world = app.world_view
		root.add_child(trail)
	var world_dt := delta * share * _quick()
	var falling := (_pace_was - pace) / maxf(maxf(delta, 0.0001) * maxf(share, 0.01) * _quick(), 0.001) # m/s² de mundo
	_pace_was = pace
	_slowing = lerpf(_slowing, clampf((falling - 12.0) / 40.0, 0.0, 1.0) if pace > 1.5 and weight < 0.98 else 0.0, 1.0 - exp(-16.0 * delta))
	trail.calm = app.settings != null and app.settings.reduce_flash
	trail.lines = app.settings.speed_lines if app.settings != null else 1.0
	if app.world_view.weather != null:
		trail.set_day(app.world_view.weather.glow)
	trail.fed = fed
	trail.follow(world_dt, pace > FAST_MPS * 0.75, _slowing, delta)
	var now := int(floor(trail.step))
	if now > _step_was:
		_punch = 1.0
	_step_was = now
	_punch = maxf(0.0, _punch - delta / PUNCH_S)
	if actor._rig != null and delta > 0.0:
		var rush := clampf(trail.step / 3.0, 0.0, 1.0)
		actor._rig.rush = lerpf(rush * lerpf(0.55, 1.0, fed), -0.9, _slowing) # na freada o corpo se joga para trás; com fome, não se deita mais na corrida
		var turned := angle_difference(_heading, actor.rotation.y) / delta
		actor._rig.bank = lerpf(actor._rig.bank, clampf(-turned * 0.12, -BANK, BANK) * rush, 1.0 - exp(-9.0 * delta))
	_heading = actor.rotation.y


var _cause := "" ## o que o aviso diz, enquanto ele está à vista


## O que segura quem corre, sem abrir menu: a respiração pesa, o rastro falha e o aviso diz o porquê e o que fazer.
func _limits(delta: float) -> void:
	var hud = app.player_hud
	var dry: bool = hud != null and hud.run_held == "energy" and hud.run_fed < 0.97 # falta energia ao poder, não ao corpo: ele não ofega
	fed = lerpf(fed, hud.run_fed if hud != null and not dry else 1.0, 1.0 - exp(-3.0 * delta))
	var short := fed < 0.97 or dry
	var loose: bool = hud != null and hud.run_ceiling > 0.0 and hud.run_grip < 0.9
	if hud != null and hud.run_ceiling > 0.0:
		if gauge == null:
			gauge = Gauge.new()
			canvas.add_child(gauge)
		var kept: Variant = hud.get("run_kept") # #1456: parado, a que ele segura
		gauge.slow = hud.world_scale
		gauge.show_run(maxf(hud.run_mps, kept if kept != null else 0.0), hud.run_ceiling, hud.run_left_s, delta, hud.run_breath, hud.run.pace if hud.run.full else 100, hud.run_held == "hunger")
	elif gauge != null:
		gauge.visible = false
	var play: Variant = hud.get("power_play") if hud != null else null
	if play != null and is_instance_valid(play):
		play.view.gauged = gauge != null and gauge.visible
	var skids: bool = hud != null and hud.run_skid > 0.05
	if (short or loose or skids) and warning == null:
		_build_hunger()
	if warning == null:
		return
	warning.visible = short or loose or skids
	if loose and not short:
		warning.text = "Chão escorregadio: vire aos poucos, ou você cai."
		warning.modulate = Color("bfe8ff")
	if short:
		if hud != null and hud.run_held != "": # #1361: a causa que passou não vira outra enquanto o aviso some
			_cause = warning_of(hud.run_held, fed)
		warning.text = _cause
		warning.modulate = Color("ffd27a") if fed > 0.3 else Color("ff8a6b")
		breath.volume_db = linear_to_db(clampf((1.0 - fed) * 0.6, 0.0001, 0.6))
		breath.pitch_scale = lerpf(1.35, 0.9, fed)
		if not breath.playing:
			breath.play()
	else:
		_cause = ""
		if breath.playing:
			breath.stop()
	if skids: # o aviso da queda vence os outros: é o que ele ainda pode evitar
		warning.text = "Derrapando! Abra a curva, ou você cai."
		warning.modulate = Color("ffd27a").lerp(Color("ff8a6b"), hud.run_skid)


## O aviso do que segura a corrida.
static func warning_of(why: String, left: float) -> String:
	match why:
		"cold":
			return "O frio enrijece o corpo: você corre menos. Procure abrigo."
		"tired":
			return "Exausto: as pernas não respondem. Durma antes de correr assim."
		"weakness":
			return "Algo aqui corta a sua força. Afaste-se."
		"breath":
			return "Sem fôlego: a velocidade cai. Vá devagar ou pare, que ele volta sozinho."
		"energy":
			return "A energia do poder acabou: sem ela você corre menos. Espere ela voltar."
		"hunger":
			return "Faminto: a corrida está falhando. Coma alguma coisa." if left > 0.3 else "Sem forças. Pare e coma, ou você vai desmaiar."
	return ""


func _build_hunger() -> void:
	warning = Label.new()
	warning.set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
	warning.grow_horizontal = Control.GROW_DIRECTION_BOTH
	warning.grow_vertical = Control.GROW_DIRECTION_BEGIN
	warning.offset_bottom = -206 # acima do medidor, com folga
	warning.add_theme_font_size_override("font_size", 22)
	warning.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.85))
	warning.add_theme_constant_override("outline_size", 7)
	warning.mouse_filter = Control.MOUSE_FILTER_IGNORE
	canvas.add_child(warning)
	breath = AudioStreamPlayer.new()
	breath.stream = _breathing()
	breath.bus = NEAR
	root.add_child(breath)


## Os efeitos da corrida estão na tela: a lente (`lens.gd`) cede a vez. No Completo o borrão é o da corrida, nunca há dois; no Leve não há nenhum
## (o da lente custa 0,06 a 0,09 ms por quadro a quem corre, e a leve foi medida sem ele).
func rules_the_view() -> bool:
	return weight > 0.01


func _air(delta: float) -> void:
	var actor = body()
	var lines_on: float = weight * (app.settings.speed_lines if app.settings != null else 1.0)
	_phase += delta * (0.8 + 1.6 * weight)
	lines.visible = lines_on > 0.01
	var camera := root.get_viewport().get_camera_3d()
	if lines.visible:
		var size: Vector2 = lines.get_viewport_rect().size
		if camera != null and trail != null and actor != null: # as linhas fogem do ponto para onde o corpo vai, não do meio da tela
			var ahead: Vector3 = actor.global_position + trail._way * 30.0 + Vector3(0, 0.8, 0)
			if not camera.is_position_behind(ahead):
				_head = _head.lerp((camera.unproject_position(ahead) / size).clamp(Vector2(0.15, 0.2), Vector2(0.85, 0.75)), 1.0 - exp(-8.0 * delta))
		var m: ShaderMaterial = lines.material
		var plain := not Look.full
		if (m.shader == PLAIN_LINES) != plain:
			m.shader = PLAIN_LINES if plain else LINES
			_lines_said = []
		m.set_shader_parameter("strength", lines_on)
		m.set_shader_parameter("smear", weight * (app.settings.speed_view if app.settings != null else 1.0) * (0.55 + 0.45 * _punch))
		m.set_shader_parameter("phase", _phase)
		m.set_shader_parameter("head", _head)
		var rest := [0.0 if app.settings != null and app.settings.reduce_flash else 0.06, look.colors[0] if look != null else Color(0.93, 0.96, 1.0), size.x / maxf(size.y, 1.0)]
		if rest != _lines_said:
			_lines_said = rest
			m.set_shader_parameter("fringe", rest[0])
			m.set_shader_parameter("tint", rest[1])
			m.set_shader_parameter("aspect", rest[2])
	_carve(actor)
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
	var open: float = (0.6 * weight + 0.4 * smoothstep(FULL_MPS, FAR_MPS, pace)) * (app.settings.speed_view if app.settings != null else 1.0)
	_cam = move_toward(lerpf(_cam, open, 1.0 - exp(-(CAM_OUT if open > _cam else CAM_BACK) * delta)), open, 0.2 * delta)
	rig.speed_fov = FOV * _cam
	rig.speed_lean = lerpf(rig.speed_lean, clampf(turned * 0.03, -LEAN, LEAN) * how_much, 1.0 - exp(-6.0 * delta))
	if how_much <= 0.0 and absf(rig.speed_lean) < 0.0005:
		rig.speed_lean = 0.0


func _sound() -> void:
	if share == _share_heard and absf(weight - _weight_heard) < 0.01 and (weight > 0.02) == wind.playing:
		return
	_share_heard = share
	_weight_heard = weight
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
	_slow_down(_weather + _particles, 1.0)
	if is_instance_valid(app.world_view) and is_instance_valid(rain):
		rain.give_back(app.world_view.weather)
	if is_instance_valid(trail): # o risco da freada e a poeira ficam no mundo depois que a tela volta ao normal
		if is_instance_valid(app.world_view) and app.world_view.is_inside_tree():
			trail.reparent(app.world_view)
			trail.let_go()
		trail = null
	_unbend()
	if is_instance_valid(app.rig):
		app.rig.speed_fov = 0.0
		app.rig.speed_lean = 0.0
	if is_instance_valid(app.feedback):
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
	made.shader = LINES
	lines.material = made
	canvas.add_child(lines)
	root.add_child(canvas)


func _build_air() -> void:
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


## A respiração de quem está no fim das forças: puxa e solta, o mesmo ruído com duas alturas.
static func _breathing() -> AudioStreamWAV:
	if _gasp != null:
		return _gasp
	const RATE := 11025
	const LONG := 1.15
	var count := int(RATE * LONG)
	var data := PackedByteArray()
	data.resize(count * 2)
	var low := 0.0
	var high := 0.0
	var seed_now := 7
	for i in count:
		seed_now = (seed_now * 1103515245 + 12345) & 0x7fffffff
		var raw := float(seed_now) / 0x3fffffff - 1.0
		var t := float(i) / count
		var inward := t < 0.42
		var k := t / 0.42 if inward else (t - 0.46) / 0.46
		low = lerpf(low, raw, 0.34 if inward else 0.17)
		high = lerpf(high, low, 0.05)
		var shape := pow(sin(clampf(k, 0.0, 1.0) * PI), 1.4) * (0.7 if inward else 1.0)
		data.encode_s16(i * 2, int(clampf((low - high) * 1.9 * shape, -1.0, 1.0) * 30000.0))
	_gasp = AudioStreamWAV.new()
	_gasp.format = AudioStreamWAV.FORMAT_16_BITS
	_gasp.mix_rate = RATE
	_gasp.loop_mode = AudioStreamWAV.LOOP_FORWARD
	_gasp.loop_end = count
	_gasp.data = data
	return _gasp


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
