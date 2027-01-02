extends Node3D
## #1361: a passagem de uma pessoa que corre demais, vista por qualquer um: o borrão com a silhueta e as cores dela, as imagens que ficam, as fitas e descargas do
## poder (`speed_look.gd`), a luz que ela joga em volta, a poeira e o vento que chegam depois, o risco da freada. Tudo no relógio do mundo: para quem o vê devagar,
## também isto fica suspenso no ar. Um nó por corredor; some quando o último rastro se apaga.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Body := preload("res://Scenes/speed/speed_body.gd")
const Look := preload("res://Scenes/speed/speed_look.gd")
const Sound := preload("res://Scenes/speed/speed_sound.gd")
const Gusts := preload("res://Scenes/speed/speed_gusts.gd")
const Clock := preload("res://Scenes/speed/speed_clock.gd")
const BODY := preload("res://shaders/speed/body.gdshader")
const WAKE := preload("res://shaders/speed/wake.gdshader")
const DEBRIS := preload("res://shaders/speed/debris.gdshader")
const BURST := preload("res://shaders/speed/burst.gdshader")

const POSES := 5 ## instantes da passada guardados; cada um é um desenho
const ECHOES := 5
const SMEAR := 4 ## cópias ralas logo atrás do corpo de agora: o borrão
const ROOM := ECHOES + SMEAR + 1
const UNLIT := 1 << 16 ## camada das silhuetas: a luz do próprio rastro as lavaria de branco
const TONES: Array[String] = ["skin_tone", "hair_tone", "top_tone", "pants_tone", "shoe_tone", "leather_tone", "apron_tone", "linen_tone", "eye_tone", "hat_tone"]
const ECHO_S := 0.42
const POINTS := 48
const STEP_U := 0.55
const FOAM_U := 0.45
const DEBRIS_S := 1.8
const SKID_S := 4.0
const GONE_S := 0.35 ## s de quem olha: parou, a luz some. Com o mundo devagar ela ficava pendurada no ar por muitos segundos
const APART_U := 1.0 ## u além do passo do quadro: ponto mais longe que isto é de outra corrida, e a fita não os liga
const BOOM_SIZE := 9.0 ## o anel de quem passa do som: abre bem mais que o de um degrau
const BURST_S := 0.3 ## segundos de quem olha, não do mundo: com ele quase parado, o anel taparia o chão
const BOLTS := 8
const SMOOTH := 14.0
const BEATS := 14.0 ## por segundo de mundo
const CALM_BEATS := 2.5 ## «Reduzir clarões»: por segundo de quem olha, e o rastro inteiro muda junto
const SIGN_S := 0.4
const LIGHT_S := 1.0 / 30.0 ## s: a força das luzes muda a este passo; o lugar da que segue o corpo, a cada quadro

var look: Look
var calm := false ## «Reduzir clarões»: a luz e o brilho baixam, a descarga muda devagar
var lines := 1.0 ## a opção das linhas de velocidade
const SEEN := 0.12 ## #1396: a luz mais fraca que isto o dia esconde, e ela custava 0,14 ms por quadro acesa: nem acende
var shadowing := false ## o corpo está inteiro à vista (quem joga, ou quem o acompanha com os olhos): só as imagens e as fitas
var fed := 1.0 ## 0..1: com fome o rastro e as descargas falham
var mps := 0.0
var step := 0.0 ## o degrau de agora, 0..4
var pieces := 0 ## imagens à vista (os testes leem)

var world: Node ## a cena com `npc_nodes`: quem está perto leva a rajada (`speed_gusts.gd`); nula, ninguém
var _actor
var _loose := false ## sem dono: apaga-se sozinho
var _day := 1.0
var _poses: Array = [] ## [MultiMesh, contagem deste quadro]
var _pose_at := -1.0
var _pose_phase := 0.0
var _figures: Array[MeshInstance3D] = [] ## corpo de pele e osso: as imagens, todas da mesma malha
var _drawn := 0
var _bones: ShaderMaterial
var _echoes: Array = [] ## {at: Transform3D, born, pose}
var _next_pose := 0
var _parts: Dictionary = {} ## as peças do corpo já lidas: só a primeira imagem as busca
var _points := PackedVector4Array() ## por onde passou: posição e instante
var _marks := PackedVector4Array() ## e ali: força, freada, distância andada, 0
var _calm_said := -1
var _light_s := 0.0
var _lit := false ## a luz segue o corpo
var _day_said := NAN
var _spots_new := true
var _spots := PackedVector4Array()
var _ways := PackedVector4Array()
var _slot := 0
var _walked := 0.0
var _last := Vector3.INF
var _echo_from := 0.0
var _clock := 0.0
var _fades := 0.0 ## o relógio das fitas, descargas e imagens: o do mundo enquanto ele corre; parado, o de quem olha
var _beats := 0.0 ## quantas vezes as fitas e as descargas já mudaram de caminho
var _sign := 0 ## o que ele vestia e levava quando as imagens foram tiradas
var _sign_seen := 0
var _signed_at := -1.0
var _way := Vector3.FORWARD
var _wake: MeshInstance3D
var _debris: MultiMeshInstance3D
var _burst: MeshInstance3D
var _burst_age := 10.0
var _burst_step := 0
var _lamp: OmniLight3D
var _after: OmniLight3D
var _shapes: Node3D
var sound: Sound
var _skin: ShaderMaterial
var _debris_until := -1.0
var _high := 0.0 ## u acima do chão em que o corpo está desenhado: no pulo e no voo o rastro sai dele, não da sombra
var _tall_said := 0.0
const OFF_U := 0.12
var _wet := false ## corre sobre a água: em vez de poeira, espuma e respingo
static var _strip: ArrayMesh
static var _ring: ArrayMesh


func _init(actor, p_look = null, own := false) -> void:
	_actor = actor
	look = p_look if p_look != null else Look.new()
	name = "SpeedTrail"
	top_level = true
	_spots.resize(POINTS)
	_ways.resize(POINTS)
	_spots.fill(Vector4(0, -100, 0, -1000))
	_build()
	sound = Sound.new(own)
	add_child(sound)


func _ready() -> void: # o motor liga o `_process` sozinho ao entrar na árvore: enquanto alguém corre, quem chama `follow` é o dono
	set_process(_loose)


## Quem corria parou, ou saiu de cena: o que ficou no ar e no chão se apaga sozinho, e o nó some.
func let_go() -> void:
	if _wet and is_instance_valid(_actor):
		_actor.skim(false)
	_wet = false
	_actor = null
	_loose = true
	sound.hush()
	if done():
		queue_free()
		return
	set_process(true)


func _process(delta: float) -> void:
	follow(delta * Clock.rate(), false, 0.0, 0.0 if Clock.stopped() else delta)
	if done():
		queue_free()


## Um quadro. `dt`: segundos de mundo; `on`: corre muito agora; `braking`: 0..1 o quanto freia.
func follow(dt: float, on: bool, braking := 0.0, seen_dt := NAN) -> void: # `seen_dt`: segundos de quem olha
	if braking < 0.02: # a freada se desfaz aos poucos e nunca chega a zero: o rastro ficava preso a quem já estava parado
		braking = 0.0
	_clock += dt
	var watched := seen_dt if not is_nan(seen_dt) else dt / maxf(NpcActor.world_share, 0.01)
	_burst_age += watched
	_beats += minf(dt * BEATS, watched * CALM_BEATS) if calm else dt * BEATS
	sound.hold(Clock.stopped())
	var there: bool = _actor != null and is_instance_valid(_actor) and _actor.is_inside_tree()
	var goes: bool = (on or braking > 0.0) and _actor != null and is_instance_valid(_actor) and _last.distance_squared_to(_actor.position + Vector3(0, _high, 0)) > 0.0001 # o corpo anda mesmo, e não só a medida dele, que se desfaz aos poucos
	var hangs := not goes and dt > 0.0 and (not _echoes.is_empty() or not _points.is_empty() and _fades - _points[-1].w < look.lasts)
	_fades += maxf(dt, watched * look.lasts / GONE_S) if hangs else dt
	if there and dt > 0.0:
		_high = _actor.air_lift()
		var at: Vector3 = _actor.position + Vector3(0, _high, 0)
		var moved := at - _last if _last != Vector3.INF else Vector3.ZERO
		if moved.length() > 8.0 and not _actor.dashing() and _actor.walk == null: # outro lugar (porta, viagem): não risca o caminho
			_points.clear()
			_marks.clear()
			moved = Vector3.ZERO
		if (on or braking > 0.0) and not _points.is_empty() and Vector3(_points[-1].x, _points[-1].y, _points[-1].z).distance_to(at) > moved.length() + STEP_U + APART_U: # #1361: voltou a correr noutro lugar
			_points.clear()
			_marks.clear()
		var flat := Vector3(moved.x, 0, moved.z)
		mps = lerpf(mps, flat.length() * Grid.cell_meters / dt, 1.0 - exp(-SMOOTH * dt))
		if flat.length() > 0.002:
			var to := flat.normalized()
			_way = _way.lerp(to, 1.0 - exp(-18.0 * dt)).normalized() if _way.dot(to) > -0.9 else to
		_last = at
		_walked += flat.length()
		step = look.step_at(mps) if on else maxf(0.0, step - dt * 6.0)
		var wet: bool = (on or braking > 0.0) and _high <= OFF_U and world != null and world.has_method("over_water") and world.over_water(at)
		if wet != _wet:
			_wet = wet
			_actor.skim(wet)
		if on or braking > 0.0:
			_mark(at, braking)
			_steps(at)
		if on and not _actor.far_lod:
			_catch_pose()
		if world != null and Gusts.on and (on or braking > 0.02 or world.has_node("SpeedGusts")):
			Gusts.of(world).run(_actor, mps, on and step >= 1.0, _way * ((braking * 1.1 - _force() * (1.0 - braking)) if on or braking > 0.0 else 0.0))
		if not Clock.stopped(): # suspenso, o som diz que não toca: aqui ele recomeçaria
			sound.follow(at, _way * mps, _force() * fed if on else 0.0, braking)
	_forget()
	_draw_shapes(on and there)
	_draw_wake(there and (on or braking > 0.0))
	_draw_air()
	_keep_clear()
	_draw_light(on and there, watched)


func done() -> bool:
	return _points.is_empty() and _echoes.is_empty() and _clock > _debris_until and _burst_age > BURST_S


func _force() -> float:
	return clampf(step / 3.0, 0.0, 1.25)


func _mark(at: Vector3, braking: float) -> void:
	if _points.is_empty() or Vector3(_points[-1].x, _points[-1].y, _points[-1].z).distance_to(at) > (STEP_U if braking <= 0.0 else 0.25):
		_points.append(Vector4(at.x, at.y, at.z, _fades))
		_marks.append(Vector4(_force(), braking, _walked, _high))
		if _points.size() > POINTS - 1:
			_drop_point()
		_spots_new = true
		if _wet and _points.size() > 1 and _ways[_slot - 1].w < 0.0: # a toda, um quadro anda metros: a espuma não pode ter buracos
			var last := Vector3(_points[-2].x, at.y, _points[-2].z)
			var gaps := mini(int(last.distance_to(at) / FOAM_U), 8)
			for i in range(1, gaps + 1):
				_lay(last.lerp(at, float(i) / (gaps + 1)), -1.0)
		_lay(at, -1.0 if _wet else braking)
		_debris_until = _clock + DEBRIS_S
	if not _poses.is_empty() and step >= 1.6 and _walked - _echo_from > lerpf(1.5, 2.3, clampf(step - 2.0, 0.0, 1.0)):
		_echo_from = _walked
		_next_pose = (_next_pose + 1) % _poses.size()
		_echoes.append({"at": _where(), "born": _fades, "pose": _next_pose})
		if _echoes.size() > ECHOES:
			_echoes.pop_front()


func _lay(at: Vector3, kind: float) -> void:
	if _high > OFF_U: # no ar não há poeira
		return
	_spots[_slot] = Vector4(at.x, at.y, at.z, _clock)
	_ways[_slot] = Vector4(_way.x, _way.z, clampf(step / 3.0, 0.0, 1.0), kind)
	_slot = (_slot + 1) % POINTS


func _where() -> Transform3D:
	return Transform3D(Basis(Vector3.UP, atan2(_way.x, _way.z)).scaled(_actor.scale), _actor.position + Vector3(0, _high, 0))


## O arranque e cada degrau novo estouram o ar.
func _steps(at: Vector3) -> void:
	var now := int(floor(step))
	if now > _burst_step and _burst_age > (0.36 if calm else 0.12):
		_burst_age = 0.0
		_burst.position = at
		_burst.rotation.y = atan2(_way.x, _way.z)
		_burst.material_override.set_shader_parameter("size", BOOM_SIZE if now >= 4 else 1.5 + 0.7 * now)
		_burst.material_override.set_shader_parameter("power", (0.45 if calm else 0.8) * (0.7 + 0.15 * now))
		_burst_step = now
		if now >= 4:
			sound.boom()
		else:
			sound.burst(now)
	elif step < _burst_step - 0.3:
		_burst_step = now


## Guarda a passada em alguns instantes: feito uma vez por corrida, um por quadro.
func _catch_pose() -> void:
	if _clock - _signed_at > SIGN_S:
		_signed_at = _clock
		var now := Body.sign_of(_actor)
		if now != _sign and (_sign == 0 or now == _sign_seen): # dois olhares iguais: um piscar não conta
			if _sign != 0: # pegou alguém no colo, trocou de roupa: as imagens são outras
				_drop_poses()
			_sign = now
		_sign_seen = now
	if _poses.size() >= POSES or _clock - _pose_at < 0.03:
		return
	if _poses.is_empty() and not Body.read_ahead(_actor):
		return
	var rig = _actor._rig
	if rig != null and rig.active: # só passada cheia, e cada instante numa parte diferente dela
		var turned := fposmod(rig.phase - _pose_phase, TAU)
		if rig.gait < 0.85 or rig.run < 0.7 or (not _poses.is_empty() and turned < TAU / POSES * 0.8 and _clock - _pose_at < 0.25):
			return
		if rig.rush < 0.8 * clampf(step / 3.0, 0.0, 1.0) and _walked < 40.0: # ainda se deita na corrida: a imagem sairia em pé
			return
		_pose_phase = rig.phase
	_pose_at = _clock
	if Body.skinned(_actor):
		_catch_skin()
		return
	var mesh := Body.of(_actor, _parts)
	if mesh != null:
		_poses.append(_pile(mesh))


func _drop_poses() -> void:
	_poses.clear()
	_echoes.clear()
	_figures.clear()
	_parts.clear()
	_next_pose = 0
	for node in _shapes.get_children():
		node.queue_free()


## Um instante da passada desenhado várias vezes: [MultiMesh, contagem deste quadro, corpo de osso ou nulo].
func _pile(mesh: ArrayMesh) -> Array:
	var many := MultiMesh.new()
	many.transform_format = MultiMesh.TRANSFORM_3D
	many.use_custom_data = true
	many.mesh = mesh
	many.instance_count = ROOM
	many.visible_instance_count = 0
	var node := MultiMeshInstance3D.new()
	node.multimesh = many
	node.material_override = _skin
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	node.layers = UNLIT
	node.extra_cull_margin = 4.0
	_shapes.add_child(node)
	return [many, 0, {}]


## No corpo de pele e osso cada instante guarda uma cópia dos ossos, e poucas figuras repartidas entre os instantes mostram as imagens.
func _catch_skin() -> void:
	var now := Body.instant(_actor)
	if now.is_empty():
		return
	var entry: Array = _pile(now.rest) if now.rest != null else [null, 0, {}]
	entry[2] = now
	now.body.visible = false
	now.body.material_override = _bone_skin()
	_shapes.add_child(now.body)
	_poses.append(entry)
	while _figures.size() < ROOM:
		var figure := MeshInstance3D.new()
		figure.mesh = now.body.mesh
		figure.custom_aabb = now.body.custom_aabb
		figure.extra_cull_margin = 4.0
		figure.material_override = _bone_skin()
		figure.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		figure.layers = UNLIT
		figure.visible = false
		for tone in TONES:
			figure.set_instance_shader_parameter(tone, now.body.get_instance_shader_parameter(tone))
		_shapes.add_child(figure)
		_figures.append(figure)


func _bone_skin() -> ShaderMaterial:
	if _bones == null:
		_bones = ShaderMaterial.new()
		_bones.shader = preload("res://shaders/speed/body_skin.gdshader")
		for key in ["glow_color", "glow"]:
			_bones.set_shader_parameter(key, _skin.get_shader_parameter(key))
	return _bones


func _forget() -> void:
	while not _echoes.is_empty() and _fades - _echoes[0].born > ECHO_S:
		_echoes.pop_front()
	while not _points.is_empty() and _fades - _points[0].w > (SKID_S if _marks[0].y > 0.05 else look.lasts):
		_drop_point()


func _drop_point() -> void:
	_points.remove_at(0)
	_marks.remove_at(0)


func _draw_shapes(on: bool) -> void:
	for pose in _poses:
		pose[1] = 0
	_drawn = 0
	pieces = 0
	for echo in _echoes:
		var age: float = clampf((_fades - echo.born) / ECHO_S, 0.0, 1.0)
		if shadowing and _fades - echo.born < 0.05: # colada ao corpo inteiro, só o sujaria
			continue
		_put(echo.pose, echo.at, Color((1.0 - age) * 0.62, 0.10 + 0.25 * age, 0.35 + 0.65 * age, float(echo.pose) * 0.37))
	if on and not shadowing and not _poses.is_empty(): # o corpo de agora: a silhueta esticada para trás
		var pose := int(_clock * 16.0) % _poses.size()
		var here := _where()
		var gap := clampf((mps - 6.0) * 0.012, 0.04, 0.26) # u entre uma cópia e a outra
		for k in range(SMEAR, 0, -1): # da mais longe para a mais perto: a pessoa nítida por cima
			_put(pose, here.translated(-_way * gap * k * (1.0 + 0.25 * k)), Color(0.5 * pow(0.62, k - 1), gap * 1.6, 0.06 * k, 0.1 * k))
		_put(pose, here, Color(1.0, 0.0, 0.0, 0.0)) # nítida: quem escorre são as cópias
	for pose in _poses:
		if pose[0] != null and pose[0].visible_instance_count != pose[1]:
			pose[0].visible_instance_count = pose[1]
	for i in _figures.size():
		_figures[i].visible = i < _drawn


func _put(pose: int, at: Transform3D, how: Color) -> void:
	var entry: Array = _poses[pose]
	if entry[1] >= ROOM:
		return
	if entry[0] != null:
		entry[0].set_instance_transform(entry[1], at)
		entry[0].set_instance_custom_data(entry[1], how)
	if not entry[2].is_empty() and _drawn < _figures.size():
		var figure: MeshInstance3D = _figures[_drawn]
		figure.transform = at * entry[2].at
		var big: float = maxf(entry[2].at.basis.get_scale().z, 0.001)
		figure.set_instance_shader_parameter("how", Vector4(how.r, how.g / big, how.b, how.a))
		RenderingServer.instance_attach_skeleton(figure.get_instance(), entry[2].body._skel)
		_drawn += 1
	entry[1] += 1
	pieces += 1


func _draw_wake(live: bool) -> void:
	var count := _points.size()
	_wake.visible = count > 0 and count + int(live) >= 2
	if not _wake.visible:
		return
	var points := _points.duplicate()
	var marks := _marks.duplicate()
	var end := Vector3(_points[-1].x, _points[-1].y, _points[-1].z)
	var long := _marks[-1].z - _marks[0].z ## o caminho andado: nenhum ponto está mais longe que isto do último
	if live:
		var at: Vector3 = _actor.position + Vector3(0, _high, 0)
		long += end.distance_to(at)
		end = at
		points.append(Vector4(at.x, at.y, at.z, _fades))
		marks.append(Vector4(_force(), _marks[-1].y, _walked, _high))
		count += 1
	points.resize(POINTS)
	marks.resize(POINTS)
	var box := AABB(end, Vector3.ZERO).grow(long + 3.0)
	if not _wake.custom_aabb.encloses(box): # com folga: mudar a caixa a cada vez custa ao desenho
		_wake.custom_aabb = box.grow(6.0)
	var m: ShaderMaterial = _wake.material_override
	m.set_shader_parameter("points", points)
	m.set_shader_parameter("marks", marks)
	m.set_shader_parameter("count", count)
	m.set_shader_parameter("now", _fades)
	m.set_shader_parameter("beats", _beats)
	if live and absf(_actor.scale.y - _tall_said) > 0.01:
		_tall_said = _actor.scale.y
		m.set_shader_parameter("tall", _actor.body_top() * 0.93)
	if int(calm) != _calm_said:
		_calm_said = int(calm)
		m.set_shader_parameter("apart", 0.0 if calm else 7.0)
		m.set_shader_parameter("bright", 0.55 if calm else 1.0)
	var cough := 1.0 if fed >= 1.0 else lerpf(0.4, 1.0, fed) if calm else clampf(0.25 + 0.75 * fed + 0.5 * sin(_clock * 9.0) * sin(_clock * 23.0) * (1.0 - fed), 0.0, 1.0) # falha como motor sem combustível
	m.set_shader_parameter("power", look.intensity * (0.45 + 0.55 * lines) * cough)
	m.set_shader_parameter("density", look.discharge * clampf(step - 1.0, 0.0, 1.0) * lerpf(0.25, 1.0, fed))


func _draw_air() -> void:
	_debris.visible = _clock < _debris_until
	if _debris.visible:
		var m: ShaderMaterial = _debris.material_override
		if _spots_new:
			_spots_new = false
			m.set_shader_parameter("spots", _spots)
			m.set_shader_parameter("ways", _ways)
		m.set_shader_parameter("now", _clock)
		if not _debris.custom_aabb.has_volume() or _debris.custom_aabb.get_center().distance_to(_last) > 15.0:
			_debris.custom_aabb = AABB(_last - Vector3.ONE * 50.0, Vector3.ONE * 100.0)
	var t := _burst_age / BURST_S
	_burst.visible = t >= 0.0 and t < 1.0
	if _burst.visible:
		_burst.material_override.set_shader_parameter("t", t)


## Quem joga vê o próprio corpo de costas: o rastro se abre na frente dele.
func _keep_clear() -> void:
	var at: Vector3 = _actor.position + Vector3(0, 0.55 * _actor.scale.y + _high, 0) if shadowing and _actor != null and is_instance_valid(_actor) else Vector3.ZERO
	var keep := Vector4(at.x, at.y, at.z, 1.0 if at != Vector3.ZERO else 0.0)
	for node: GeometryInstance3D in [_wake, _debris, _burst]:
		if node.visible:
			node.material_override.set_shader_parameter("keep", keep)
	if pieces > 0:
		_skin.set_shader_parameter("keep", keep)
		if _bones != null:
			_bones.set_shader_parameter("keep", keep)


func _draw_light(on: bool, watched: float) -> void:
	_light_s += watched
	if _light_s >= LIGHT_S:
		var dim: float = (0.5 if calm else 1.0) * lerpf(1.0, 0.03 if shadowing else 0.25, _day) # de dia a luz do rastro só tinge; à noite ela é que mostra a rua
		var want: float = look.light * clampf(step - 1.0, 0.0, 1.6) * dim if on else 0.0
		want = want if want >= SEEN else 0.0
		var now := lerpf(_lamp.light_energy, want, 1.0 - exp(-26.0 * _light_s))
		_light_s = 0.0
		if now != _lamp.light_energy:
			_lamp.light_energy = now
			_lamp.visible = now > 0.02
		# a segunda luz fica no caminho, meio rastro atrás, e se apaga com ele
		var left := 0.0
		if _points.size() > 4 and Look.full:
			var half := _points.size() / 2
			var back := _points[half]
			left = look.light * 0.6 * clampf(1.0 - (_fades - back.w) / look.lasts, 0.0, 1.0) * _marks[half].x * dim
			left = left if look.light * dim >= SEEN else 0.0
			if left > 0.02:
				_after.position = Vector3(back.x, back.y + 0.6, back.z)
		if left != _after.light_energy:
			_after.light_energy = left
			_after.visible = left > 0.02
	_lit = on
	_place_lamp()


func _place_lamp() -> void:
	if _lit and _lamp.visible and is_instance_valid(_actor):
		_lamp.position = _actor.position + Vector3(0, 0.4 + _high, 0) - _way * 1.7


## Nos quadros em que o resto espera: a luz e o vão em volta do corpo andam com ele.
func stay_close() -> void:
	_keep_clear()
	_place_lamp()


## A luz do dia de agora: a poeira não brilha à noite.
func set_day(value: float) -> void:
	if absf(value - _day_said) < 0.004:
		return
	_day_said = value
	_day = clampf(value, 0.0, 1.0)
	_debris.material_override.set_shader_parameter("day", value)
	_wake.material_override.set_shader_parameter("day", smoothstep(0.35, 0.8, _day))


func _build() -> void:
	_skin = ShaderMaterial.new()
	_skin.shader = BODY
	_skin.set_shader_parameter("glow_color", look.colors[0])
	_skin.set_shader_parameter("glow", look.intensity)
	_shapes = Node3D.new()
	add_child(_shapes)
	_wake = MeshInstance3D.new()
	_wake.mesh = _strips()
	var m := ShaderMaterial.new()
	m.shader = WAKE
	m.set_shader_parameter("form", Look.FORMS.find(look.form))
	m.set_shader_parameter("main_color", look.colors[0])
	m.set_shader_parameter("edge_color", look.colors[1])
	m.set_shader_parameter("core_color", look.colors[2])
	m.set_shader_parameter("width", look.width)
	m.set_shader_parameter("jag", look.jag)
	m.set_shader_parameter("bands", float(look.bands))
	m.set_shader_parameter("last", look.lasts)
	m.set_shader_parameter("skid_last", SKID_S)
	_wake.material_override = m
	_debris = MultiMeshInstance3D.new()
	_debris.multimesh = _pieces_mesh()
	_debris.material_override = ShaderMaterial.new()
	_debris.material_override.shader = DEBRIS
	_debris.material_override.set_shader_parameter("lit", look.colors[0])
	_burst = MeshInstance3D.new()
	_burst.mesh = _rings()
	_burst.material_override = ShaderMaterial.new()
	_burst.material_override.shader = BURST
	_burst.material_override.set_shader_parameter("main_color", look.colors[0])
	_burst.custom_aabb = AABB(Vector3.ONE * -BOOM_SIZE, Vector3.ONE * BOOM_SIZE * 2.0)
	for node in [_wake, _debris, _burst]:
		node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		node.visible = false
		add_child(node)
	_lamp = _light(5.5)
	_after = _light(4.5)


func _light(reach: float) -> OmniLight3D:
	var out := OmniLight3D.new()
	out.light_color = look.colors[0]
	out.omni_range = reach
	out.omni_attenuation = 1.2
	out.light_specular = 0.2
	out.light_cull_mask = 0xFFFFF & ~UNLIT
	out.light_energy = 0.0
	out.shadow_enabled = false
	out.visible = false
	add_child(out)
	return out


static func _pieces_mesh() -> MultiMesh:
	var quad := QuadMesh.new()
	quad.size = Vector2.ONE
	var out := MultiMesh.new()
	out.transform_format = MultiMesh.TRANSFORM_3D
	out.use_custom_data = true
	out.mesh = quad
	out.instance_count = POINTS * 4
	for i in POINTS * 4:
		out.set_instance_transform(i, Transform3D())
		out.set_instance_custom_data(i, Color(i % POINTS, 0.0 if i < POINTS * 2 else 1.0, fposmod(i * 0.754877, 1.0), 0.0))
	return out


## As fitas (até 8 alturas), as descargas, o clarão e os dois riscos no chão, numa malha comum a todos.
static func _strips() -> ArrayMesh:
	if _strip != null:
		return _strip
	var out := {"v": [], "uv": [], "uv2": [], "i": []}
	var heights := [0.90, 0.10, 0.62, 0.36, 0.76, 0.22, 0.50, 0.98]
	var sides := [0.0, 0.07, -0.16, 0.12, 0.17, -0.08, 0.0, 0.03]
	for i in 8:
		_ribbon(out, 141, Vector3(heights[i], sides[i], 1.0 if i % 2 == 0 else 0.65), 0, float(i) / 8.0)
	for i in BOLTS:
		_ribbon(out, 9, Vector3(0, 0, 0.8), 1, float(i) / BOLTS)
	_ribbon(out, 47, Vector3(0, 0, 0.75), 2, 0.0)
	for side in [-0.08, 0.08]:
		_ribbon(out, 94, Vector3(0, side, 0.05), 3, 0.5 + side)
	_strip = _made(PackedVector3Array(out.v), PackedVector2Array(out.uv), PackedVector2Array(out.uv2), PackedInt32Array(out.i))
	return _strip


static func _ribbon(out: Dictionary, parts: int, place: Vector3, kind: int, seed_of: float) -> void:
	var base: int = out.v.size()
	for i in parts + 1:
		for side in 2:
			out.v.append(place)
			out.uv.append(Vector2(float(i) / parts, side))
			out.uv2.append(Vector2(kind, seed_of))
		if i < parts:
			var a := base + i * 2
			out.i.append_array([a, a + 1, a + 2, a + 1, a + 3, a + 2])


static func _rings() -> ArrayMesh:
	if _ring != null:
		return _ring
	var v := PackedVector3Array()
	var uv := PackedVector2Array()
	var uv2 := PackedVector2Array()
	var order := PackedInt32Array()
	for kind in 2:
		for row in 5:
			for i in 49:
				v.append(Vector3.ZERO)
				uv.append(Vector2(i / 48.0, row / 4.0))
				uv2.append(Vector2(kind, 0))
		for row in 4:
			for i in 48:
				var a: int = kind * 245 + row * 49 + i
				order.append_array(PackedInt32Array([a, a + 1, a + 49, a + 1, a + 50, a + 49]))
	_ring = _made(v, uv, uv2, order)
	return _ring


static func _made(v: PackedVector3Array, uv: PackedVector2Array, uv2: PackedVector2Array, order: PackedInt32Array) -> ArrayMesh:
	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = v
	arrays[Mesh.ARRAY_TEX_UV] = uv
	arrays[Mesh.ARRAY_TEX_UV2] = uv2
	arrays[Mesh.ARRAY_INDEX] = order
	var out := ArrayMesh.new()
	out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	return out
