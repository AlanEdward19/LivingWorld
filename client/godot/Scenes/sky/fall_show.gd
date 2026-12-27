extends Node3D
## #904: a queda vista do chão: a bola de fogo que desce pelo rumo e na hora do motor, o rastro, a sombra das casas que gira com ela, o toque e o
## estrondo que chega depois. O lugar, a hora, o azimute, a altura e o tamanho são do acontecimento; o relógio é o do mundo: pausado, ela para no ar.
## Nasce quando a queda está para acontecer e morre quando a poeira baixa; o que fica no chão é do `sky_marks.gd`.

signal touched(id: String)
signal over(id: String)

const S := preload("res://Scenes/sky/sky_math.gd")
const Grid := preload("res://Scenes/grid.gd")
const Kit := preload("res://Scenes/power/fx_kit.gd")
const Ambience := preload("res://Scenes/ambience.gd")
const Settings := preload("res://Scenes/menu/game_settings.gd")
const FIREBALL := preload("res://shaders/sky/fireball.gdshader")
const TRAIL := preload("res://shaders/sky/trail.gdshader")
const STRANDS := 9 ## a fita e oito pedaços
const PIECES := 48
const TINT := Color(1.0, 0.62, 0.30)
const DUST := Color(0.50, 0.40, 0.29)
const BURST_S := 5.0 ## fogo e poeira do toque
const STAYS_S := 26.0 ## o rastro no céu, desfazendo-se
const AIRBURST_M := 26000.0 ## quem estoura no ar não chega: a que altura do caminho (o motor não a diz)
const LONGEST_S := 30.0 ## faltando mais que isto (o mundo quase parou), sai do céu e volta na hora dela
const AIR_BIG_M := 3.0 ## o tamanho de quem não veio com um
const WIDE := AABB(Vector3.ONE * -1e5, Vector3.ONE * 2e5)

var event := {}
var host
var ground := Vector3.ZERO ## o lugar, no chão desenhado
var dir := Vector3.UP
var stop := 0.0 ## a que distância do chão (u) ela acaba: 0 = toca
var lead := S.LEAD_S
var left := S.LEAD_S ## segundos de tela até o toque, no ritmo em que ela nasceu: se o mundo freia, ela segue do mesmo ponto, mais devagar
var age := -1.0 ## segundos de tela desde o toque; negativo = ainda vem
var sound_in := -1.0
var clock := 0.0
var ball: MeshInstance3D
var trail: MeshInstance3D
var glare: DirectionalLight3D
var voice: AudioStreamPlayer
var _burst: Array[MeshInstance3D] = []
var _lamp: OmniLight3D
var _flashed := false
var _flash_age := -1.0 ## o clarão tem relógio próprio, como o do relâmpago: pausar não o deixa aceso
var _rate := 0.0 ## horas do mundo por segundo quando ela nasceu; 0 = o mundo estava parado
var news := false


## `news`: só se soube dela depois de cair (#1181): a descida corre agora, no relógio de quem olha. `place`: onde cai (cena). `late`: há quantos segundos de tela já caiu (o mundo saltou por cima do instante). `shade`: a luz dela faz sombra.
func setup(p_event: Dictionary, p_host, place: Vector3, late := -1.0, p_news := false, shade := true) -> void:
	event = p_event
	host = p_host
	name = "Fall"
	ground = place
	dir = S.entry_dir(float(event.data.get("entryAzimuthDeg", 0.0)), float(event.data.get("entryAltitudeDeg", 45.0)))
	stop = Grid.units(AIRBURST_M) if event.type == "airburst" else 0.0
	_rate = host.rate
	lead = S.lead_s(_rate * 3600.0)
	news = p_news
	left = lead if news else INF # no relógio do mundo, o primeiro quadro diz
	ball = _part(Kit.mesh("quad"), FIREBALL, 3)
	trail = _part(_ribbons(), TRAIL, 1)
	glare = DirectionalLight3D.new()
	glare.light_color = Color(1.0, 0.86, 0.70)
	glare.light_energy = 0.0
	glare.light_specular = 0.3
	if not shade or host.daylight() > 0.15 or host.calm():
		glare.set_meta(Settings.NO_SHADOW_META, true) # de dia o sol ganha: a sombra dela não se veria
	else:
		glare.shadow_enabled = true
		glare.directional_shadow_max_distance = 90.0
		if host.app != null and host.app.settings != null:
			host.app.settings.apply_light(glare)
	add_child(glare)
	if late >= 0.0:
		left = 0.0
		_touch(late)


func size_m() -> float:
	var said := float(event.data.get("diameterM", 0.0))
	return said if said > 0.0 else AIR_BIG_M


func energy_mt() -> float:
	return event.magnitude if event.kind == "impact" else 0.0


## Onde ela está agora (cena, no tamanho de verdade).
func at() -> Vector3:
	return ground + dir * (stop + Grid.units(S.gone_m(left, lead)))


func _part(mesh: Mesh, shader: Shader, order: int) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	node.mesh = mesh
	var material := ShaderMaterial.new()
	material.shader = shader
	material.render_priority = order
	material.set_shader_parameter("noise_tex", Kit.noise())
	node.material_override = material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.custom_aabb = WIDE
	add_child(node)
	return node


static var _ribbon: ArrayMesh


static func _ribbons() -> ArrayMesh:
	if _ribbon != null:
		return _ribbon
	var points := PackedVector3Array()
	var uv := PackedVector2Array()
	var uv2 := PackedVector2Array()
	var colors := PackedColorArray()
	var indices := PackedInt32Array()
	for s in STRANDS:
		var luck := Color(S.luck("fita", s, 1), S.luck("fita", s, 2), (s + S.luck("fita", s, 3) * 0.6) / STRANDS, S.luck("fita", s, 4))
		for i in PIECES + 1:
			for y in 2:
				points.append(Vector3(float(i) / PIECES, y, s))
				uv.append(Vector2(float(i) / PIECES, y))
				uv2.append(Vector2(s, 0.0))
				colors.append(luck)
			if i < PIECES:
				var a := points.size() - 2
				indices.append_array([a, a + 1, a + 3, a, a + 3, a + 2])
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = points
	arrays[Mesh.ARRAY_TEX_UV] = uv
	arrays[Mesh.ARRAY_TEX_UV2] = uv2
	arrays[Mesh.ARRAY_COLOR] = colors
	arrays[Mesh.ARRAY_INDEX] = indices
	_ribbon = ArrayMesh.new()
	_ribbon.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return _ribbon


func _process(delta: float) -> void:
	step(delta)


## Um quadro. Separado do `_process` para o teste andar em passo fixo.
func step(delta: float) -> void:
	visible = host.on_the_ground()
	if _rate <= 0.0:
		_rate = host.rate
	if not host.paused:
		clock += delta
	if age < 0.0:
		var before := left
		if news:
			left -= 0.0 if host.paused else delta
		elif _rate > 0.0:
			left = (float(event.start_ms) - host.now_ms()) / S.HOUR_MS / _rate
		if left > before + 1.0 or not news and host.rate > 0.0 and left * _rate / host.rate > LONGEST_S: # o relógio voltou, ou quase parou: quem cuida a chama de novo
			finish()
			return
		if left <= 0.0:
			_touch(0.0)
	elif not host.paused:
		age += delta
	if age >= 0.0:
		_after(delta)
	_draw()
	if age > STAYS_S and sound_in < 0.0 and (voice == null or not voice.playing):
		finish()


## Prende a cena num instante: `seconds` até o toque se negativo, desde ele se positivo (captura e teste).
func pose(seconds: float) -> void:
	set_process(false)
	lead = S.LEAD_S
	clock = 10.0 + seconds
	if seconds < 0.0:
		left = -seconds
		age = -1.0
	else:
		if age < 0.0:
			_touch(0.0)
		age = seconds
		_flash_age = seconds
		_after(0.0)
	_draw()


func finish() -> void:
	set_process(false)
	if _flashed:
		host.flash(0.0)
	over.emit(event.id)


func _touch(late: float) -> void:
	left = 0.0
	age = late
	_flash_age = late
	sound_in = S.sound_after(far_m())
	if sound_in >= 0.0:
		sound_in = maxf(sound_in - late, 0.0)
	if stop <= 0.0 and late < BURST_S:
		_burst_parts()
	touched.emit(event.id)


## Metros de quem olha até o clarão.
func far_m() -> float:
	return host.viewer().distance_to(ground + dir * stop) * Grid.cell_meters


func _after(delta: float) -> void:
	if sound_in >= 0.0 and not host.paused:
		sound_in -= delta
		if sound_in < 0.0:
			_boom()
	_flash_age += delta
	if not host.calm() and (_flash_age < 1.6 or _flashed):
		_flashed = _flash_age < 1.6
		host.flash(flash_now() if _flashed and visible else 0.0)


## O clarão do toque: sobe em um piscar e cai em um segundo e meio; de longe, menos.
func flash_now() -> float:
	return smoothstep(0.0, 0.05, _flash_age + 0.02) * pow(clampf(1.0 - _flash_age / 1.6, 0.0, 1.0), 2.2) * S.flash_at(far_m(), energy_mt()) * lerpf(1.6, 0.6, host.daylight())


## Quem estoura no ar não tem fogo no chão: é a própria bola que incha e se apaga no céu.
func burst_now() -> float:
	return maxf(exp(-age * 1.5) - 0.02, 0.0) if stop > 0.0 else 0.0


func _boom() -> void:
	var m := far_m()
	if visible and not host.calm(): # a opção promete sem clarão nem tremor, como nos poderes
		host.shake(clampf(1.1 - m / 450.0, 0.0, 1.0) + clampf(energy_mt(), 0.0, 0.6))
	if host.muted() or not visible:
		return
	voice = AudioStreamPlayer.new()
	voice.stream = Ambience.sound("skyfall_near" if m < 900.0 else "skyfall_far")
	voice.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master" # o volume de efeitos das Opções
	voice.volume_db = S.loud_db(m, energy_mt()) - (7.0 if host.indoors() else 0.0)
	add_child(voice)
	voice.play()


## Fogo que vira poeira, anel que corre no chão, terra que voa e a brasa no meio: os programas dos efeitos de poder, com o tamanho da queda.
func _burst_parts() -> void:
	for spec in [["puff", "cloud40"], ["puff", "cloud40"], ["glow", "quad"], ["ground", "quad"], ["spark", "cloud40"], ["spark", "cloud40"], ["puff", "cloud16"]]:
		var node := MeshInstance3D.new()
		node.mesh = Kit.mesh(spec[1])
		node.material_override = Kit.own_material(spec[0])
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		node.custom_aabb = AABB(Vector3.ONE * -80.0, Vector3.ONE * 160.0)
		node.set_instance_shader_parameter("c0", TINT)
		node.set_instance_shader_parameter("c1", Color(0.85, 0.26, 0.07))
		node.set_instance_shader_parameter("c2", DUST)
		add_child(node)
		_burst.append(node)
	_lamp = OmniLight3D.new()
	_lamp.light_color = Color(1.0, 0.70, 0.42)
	_lamp.omni_range = 26.0
	_lamp.omni_attenuation = 1.3
	add_child(_lamp)
	_lamp.position = ground + Vector3(0.0, 1.6, 0.0)


## O raio (u) da cova que o motor diz; sem ela, o de quem caiu.
func reach() -> float:
	return clampf(Grid.units(event.crater_m) * 0.5 if event.crater_m > 0.0 else Grid.units(size_m()), 0.6, 40.0)


func _draw() -> void:
	var here := at()
	var bright := S.blaze(left, lead) if age < 0.0 else burst_now()
	ball.visible = bright > 0.0
	if ball.visible:
		ball.position = here
		_put(ball, {"back": dir, "size": clampf(Grid.units(size_m()) * 2.0, 1.4, 90.0), "least": lerpf(0.007, 0.026, bright) * clampf(size_m() / 3.0, 1.0, 3.0) * (1.0 if age < 0.0 else 2.0), "blaze": bright * (0.55 if host.calm() else 1.0), "clock": clock, "tint": Vector3(TINT.r, TINT.g, TINT.b)})
	var push: Vector2 = host.wind()
	var lit: Color = host.light()
	var gone := clampf(age / STAYS_S, 0.0, 1.0)
	trail.visible = gone < 1.0
	_put(trail, {"ground": ground + dir * stop, "dir": dir, "head": (here - ground).length() - stop, "top": Grid.units(S.START_M * 1.02), "wide": clampf(Grid.units(size_m()) * 0.55, 0.45, 30.0), "hot": bright if age < 0.0 else exp(-age * 1.5),
		"age": maxf(age, 0.0), "wind": Vector3(push.x, 0.0, push.y) * 0.9, "smoke": Color(lit.r, lit.g, lit.b), "presence": pow(1.0 - gone, 1.3), "tint": Vector3(TINT.r, TINT.g, TINT.b)})
	var seen: float = S.flash_at(far_m(), energy_mt())
	var strong := bright * bright if age < 0.0 else 1.5 * exp(-_flash_age * 4.5)
	glare.light_energy = strong * seen * lerpf(2.4, 0.7, host.daylight()) * (0.25 if host.calm() else 1.0)
	glare.visible = glare.light_energy > 0.01
	if glare.visible:
		var toward: Vector3 = here - host.viewer()
		toward = (dir if toward.length() < 1.0 else toward.normalized())
		toward.y = maxf(toward.y, 0.10) # rente ao chão a luz já é a do lampião do toque
		glare.basis = Basis.looking_at(-toward.normalized(), Vector3.UP if absf(toward.y) < 0.99 else Vector3.RIGHT)
	_share_shadows(glare.visible and glare.shadow_enabled)
	if not _burst.is_empty():
		_draw_burst()


## A luz dela ainda faz sombra: uma queda de cada vez, para a sombra da lua não ser mexida duas vezes.
func shades() -> bool:
	return glare.shadow_enabled and (age < 0.0 or glare.visible)


var _moon_bias := NAN


## Com duas luzes de sombra o mapa delas se divide, e a da lua, com metade dos pontos, listrava as paredes: mais folga enquanto as duas duram.
func _share_shadows(two: bool) -> void:
	var moon: DirectionalLight3D = host.app._sun if host.app != null else null
	if moon == null or two == not is_nan(_moon_bias):
		return
	if two:
		_moon_bias = moon.shadow_normal_bias
		moon.shadow_normal_bias = _moon_bias * 2.5
	else:
		moon.shadow_normal_bias = _moon_bias
		_moon_bias = NAN


func _exit_tree() -> void:
	_share_shadows(false)


func _draw_burst() -> void:
	var k := clampf(age / BURST_S, 0.0, 1.0)
	if k >= 1.0:
		for node in _burst:
			node.queue_free()
		_burst.clear()
		_lamp.queue_free()
		return
	var r := reach()
	var big := pow(r, 0.7)
	var calm: float = 0.4 if host.calm() else 1.0
	var day: float = host.daylight()
	var floor_ := ground + Vector3(0.0, 0.06, 0.0)
	_piece(0, floor_ + Vector3(0.0, 0.4 * big, 0.0), minf(k * 1.5, 1.0), 1.0, Vector4(1.5 * big, 3.4 * big, 0.0, 0.95 * big), Vector4(1.0, 0.85, 0.0, 0.0), 1.2 * calm)
	_piece(1, floor_, k, 1.0, Vector4(6.5 * big, 0.9 * big, 1.0, 1.35 * big), Vector4(0.0, 0.70, 0.5 * r, 0.0), 1.0)
	_piece(2, floor_ + Vector3(0.0, 0.8 * big, 0.0), clampf(age / 0.30, 0.0, 1.0), pow(1.0 - clampf(age / 0.30, 0.0, 1.0), 1.5) * calm, Vector4(1.0, 5.0 * big, 1.0, 0.0), Vector4.ZERO, 1.3)
	var ring := clampf(age / 1.1, 0.0, 1.0)
	_piece(3, floor_, 1.0 - pow(1.0 - ring, 2.4), (1.0 - ring) * 0.8 * calm, Vector4(1.0, 11.0 * big, 0.0, 0.0), Vector4.ZERO, 0.8)
	_piece(4, floor_ + Vector3(0.0, 0.2, 0.0), clampf(age / 1.7, 0.0, 1.0), 1.0, Vector4(6.0 * big, 5.0 * big, 7.0 * big, 0.30), Vector4.ZERO, 1.5)
	_piece(5, floor_ + Vector3(0.0, 0.2, 0.0), clampf(age / 2.4, 0.0, 1.0), 1.0, Vector4(3.4 * big, 7.0 * big, 8.0 * big, 0.16), Vector4.ZERO, 0.35, 0.05)
	_piece(6, floor_ + Vector3(0.0, 0.5 * big, 0.0), k, 1.0, Vector4(0.9 * big, 9.0 * big, 0.0, 1.25 * big), Vector4(0.25, 0.62, 0.0, 0.0), 1.0)
	for i in [0, 1, 6]:
		(_burst[i].material_override as ShaderMaterial).set_shader_parameter("day", day)
	_lamp.light_energy = (9.0 * exp(-age * 3.2) + 2.2 * exp(-age * 0.7) * (0.8 + 0.2 * sin(clock * 23.0))) * lerpf(1.0, 0.35, day) * calm


func _piece(i: int, where: Vector3, progress: float, presence: float, p0: Vector4, p1: Vector4, shine: float, wide := 0.03) -> void:
	var node := _burst[i]
	node.position = where
	node.set_instance_shader_parameter("fx", Vector4(clock, progress, presence, shine))
	node.set_instance_shader_parameter("misc", Vector4(wide, 0.4, S.luck(event.id, i, 9), 1.0))
	node.set_instance_shader_parameter("p0", p0)
	node.set_instance_shader_parameter("p1", p1)


static func _put(node: MeshInstance3D, values: Dictionary) -> void:
	var m: ShaderMaterial = node.material_override
	for key in values:
		m.set_shader_parameter(key, values[key])
