extends Node3D
## #912: a incursão (dois universos colidindo, #691) vista da rua. Lê `GET /multiverse/incursions` e mostra só o que vem no dado: quanto o
## outro mundo aparece (`sky`), quanto falta (`progress`), onde os dois se tocam (`contact`) e como acabou (`outcomeKind`). Nenhum nome de
## causa, etapa ou desfecho é conhecido aqui. Sem incursão nada disto existe: nenhum nó, nenhum quadro, nenhum pedido: quem avisa que há
## uma é o status do relógio, que a cidade já lê (`incursion`).

signal told(list: Array, universes: Array) ## o que o motor respondeu, com uma incursão à vista (a porta das linhas ouve: #695)

const Rift := preload("res://Scenes/render/rift_sky.gd")
const City := preload("res://Scenes/render/rift_city.gd")
const Debris := preload("res://Scenes/render/rift_debris.gd")
const Ambience := preload("res://Scenes/ambience.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const SkyLife := preload("res://Scenes/sky_life.gd")
const ClockState := preload("res://Scenes/clock_state.gd")
const WaitLine := preload("res://Scenes/incursion_wait.gd")

const POLL_IDLE := 10.0 ## segundos entre as perguntas com uma incursão avisada que ainda não é deste céu, e com uma à vista
const POLL_ACTIVE := 1.5
const EASE := 0.22 ## quanto de `sky` muda por segundo na tela: a etapa vira num crescendo, não num corte
const ENDING := {"close": 6.0, "merge": 7.0, "shatter": 7.0} ## segundos de cada fim
const GATHER_LEAD := 0.5 ## a luz começa a tomar o céu este tanto de segundos antes da hora marcada (`deadlineMs`), e espera o fim no máximo isto
const GATHER_HOLD := 8.0
const FORESEE := 2.0 ## por quantos segundos o relógio daqui anda sem notícia do servidor
const HUM_DB := -7.0
const SHADOWS_RICH := 2 ## a partir das sombras médias: trincas finas, cidade e a segunda sombra

var app
var api
var seen := {} ## a incursão de agora, lida (`read`); vazio = nenhuma
var sky := 0.0 ## quanto o céu está aberto na tela (0..1), a caminho de `seen.sky`
var progress := 0.0
var ending := "" ## "close", "merge" ou "shatter" enquanto o fim passa
var ending_at := 0.0
var rich := true
var comfort := false ## Opções: sem tremor da câmera, também sem clarão
var pulse := 0.0
var gather := 0.0 ## o clarão da hora da colisão (0..1): o motor para o mundo enquanto decide, e a tela mostra isso, não um congelamento

var _lit := 0.0 ## a hora marcada pela qual a luz da colisão está acesa (0 = apagada), e há quanto tempo (s)
var _gathered := 0.0
var _spent := false ## já acendeu e o motor adiou ou não respondeu: esta incursão não acende de novo (seria um pisca-pisca)
var _world_ms := -1.0 ## a hora do mundo no último status, há quantos segundos ela chegou e quanto o mundo anda por segundo
var _world_age := 0.0
var _world_rate := 0.0
var _timer: Timer
var _asking := false
var _told := false ## o último status disse que há uma incursão neste mundo
var _universe := "" ## o universo aberto
var _kinds := {} ## universo -> "branch" ou "foreign"
var _clock := 0.0
var _next_pulse := 3.0
var _pulse_age := -1.0
var _rift: Rift
var _city: City
var _debris: Debris
var _light: DirectionalLight3D
var _hum: AudioStreamPlayer
var _wait: WaitLine
var _tint := Color.WHITE
var _toward := Vector3(0.0, 0.53, -0.85)
var _held := false ## só captura (passo `rift`): o céu é o do passo, não o do servidor


func _init() -> void:
	name = "IncursionSky"


## O motor do jogo liga o `_process` de quem entra na cena; aqui só há quadro com incursão.
func _ready() -> void:
	set_process(not seen.is_empty() or ending != "")


func _exit_tree() -> void:
	NpcActor.sky_omen = Vector4.ZERO # é de todos os corpos: o próximo mundo começa com o céu de sempre


func setup(p_app) -> void:
	app = p_app
	_timer = Timer.new()
	_timer.one_shot = true
	_timer.timeout.connect(ask)
	add_child(_timer)


## Mundo novo (ou outro servidor). A incursão que se via continua: se quem joga fugiu dela, o fim aparece no céu de onde chegou.
func start(p_api) -> void:
	api = p_api
	_kinds = {}
	_universe = ""
	if _told or not seen.is_empty():
		ask()


## O status do relógio (de segundo em segundo) diz se este mundo colide com outro.
func heard(incursion: bool) -> void:
	var news := incursion and not _told
	_told = incursion
	if news:
		ask()


func ask() -> void:
	if api == null or _held or _asking:
		return
	_asking = true
	var source = api
	var reply: Dictionary = await source.incursions()
	var known: Array = []
	if reply.ok and reply.body is Array and (not seen.is_empty() or reply.body.any(func(raw) -> bool: return not read(raw, "").get("ended", true))):
		# o motor troca o universo aberto sozinho (uma travessia, a fuga de um fim): com incursão à vista, pergunta-se sempre onde se está
		known = _note_universes(await source.universes())
	var job: Variant = null
	if reply.ok and not seen.is_empty():
		var current: Dictionary = await source.multiverse_job()
		job = current.body if int(current.status) == 200 else null
	_asking = false
	if not is_inside_tree():
		return
	if source != api:
		ask()
		return
	if reply.ok:
		take(reply.body)
		if _wait != null:
			_wait.tell(seen, job)
		if reply.body is Array and not known.is_empty():
			told.emit(reply.body, known)
	if int(reply.status) != 404 and (_told or not seen.is_empty()): # sem nenhuma, o próximo aviso é do status. 404: servidor sem multiverso; só outro mundo muda isso
		_timer.start(POLL_ACTIVE if not seen.is_empty() else POLL_IDLE)
	else:
		_timer.stop()


func _note_universes(reply: Dictionary) -> Array:
	var list: Variant = reply.body.get("universes") if reply.body is Dictionary else reply.body
	if not reply.ok or not list is Array:
		return []
	_kinds = {}
	_universe = ""
	for u in list:
		if u is Dictionary:
			_kinds[str(u.get("id"))] = str(u.get("kind", ""))
			if u.get("isCurrent") == true:
				_universe = str(u.get("id"))
	return list


## A lista do motor: a incursão aberta deste universo que mais aparece é a do céu; a que se via e acabou passa pelo seu fim, mesmo visto de
## onde se chegou fugindo. A de dois outros universos não é deste céu, e a que ficou para trás numa viagem some sem fim nenhum.
func take(list: Variant) -> void:
	if not list is Array:
		return
	var best := {}
	var mine := {}
	for raw in list:
		var one := read(raw, _universe)
		if one.is_empty():
			continue
		if one.id == seen.get("id", ""):
			mine = one
		if not one.ended and one.here and (best.is_empty() or one.sky > best.sky):
			best = one
	if best.is_empty():
		if not mine.is_empty() and not mine.ended:
			_finish()
		elif not seen.is_empty() and ending == "":
			_begin_end(ending_of(mine.get("outcome", "")))
		return
	ending = ""
	if best.id != seen.get("id", "") or best.other != seen.other: # quem passou para o outro lado vê, dali, o mundo de onde veio
		_open(best)
	elif best.stage != seen.stage:
		_quake(1.0)
	seen = best
	_place()


## Uma incursão da API no que o céu usa; {} se não dá para ler. Pura.
static func read(raw: Variant, universe: String) -> Dictionary:
	if not raw is Dictionary or raw.get("id") == null:
		return {}
	var pair: Array = raw.get("universes") if raw.get("universes") is Array else []
	var other := ""
	for id in pair:
		if str(id) != universe:
			other = str(id)
	var zone := Vector3.ZERO # x, z e raio
	var contacts: Array = raw.get("contact") if raw.get("contact") is Array else []
	for c in contacts:
		if c is Dictionary and (contacts.size() == 1 or str(c.get("universeId")) == universe):
			zone = Vector3(_num(c.get("x")) + 0.5, _num(c.get("y")) + 0.5, _num(c.get("radius")))
	return {"id": str(raw.id), "stage": str(raw.get("stage", "")), "sky": clampf(_num(raw.get("sky")), 0.0, 1.0), "progress": clampf(_num(raw.get("progress")), 0.0, 1.0),
		"zone": zone, "other": other, "deadline": _num(raw.get("deadlineMs")), "waiting": raw.get("waiting") == true, "days": int(_num(raw.get("daysLeft"))), "owing": raw.get("owing") == true, "here": universe == "" or pair.any(func(id) -> bool: return str(id) == universe), "ended": raw.get("endedMs") != null, "outcome": str(raw.get("outcomeKind")) if raw.get("outcomeKind") != null else ""}


static func _num(value: Variant) -> float:
	return float(value) if value is float or value is int else 0.0


## O jeito de acabar pelo tipo do desfecho (os cinco do motor); tipo que não se conhece fecha o céu. Pura.
static func ending_of(kind: String) -> String:
	match kind.to_lower():
		"merged":
			return "merge"
		"destroyed", "annihilated":
			return "shatter"
	return "close"


## Até onde o céu quebrou para um `sky` do motor (a conta por caco está em `rift_sky.gd`). Pura.
static func reach_of(level: float) -> float:
	return 1.75 * pow(clampf(level, 0.0, 1.0), 1.2)


## Distância do centro do outro planeta: de um disco pequeno (13° de raio) a meio céu (48°). Pura.
static func planet_distance(at: float) -> float:
	return Rift.PLANET_R / sin(deg_to_rad(lerpf(13.0, 48.0, pow(clampf(at, 0.0, 1.0), 0.8))))


## A luz que sai da rachadura: cada universo tem a sua cor, sempre a mesma. Pura.
static func tint_of(universe: String) -> Color:
	return Color.from_hsv(fposmod(0.52 + (absi(universe.hash()) % 1000) / 1000.0 * 0.46, 1.0), 0.62, 1.0)


func _open(one: Dictionary) -> void:
	sky = 0.0
	gather = 0.0
	_lit = 0.0
	_spent = false
	_world_ms = -1.0
	progress = one.progress
	_next_pulse = 4.0
	_tint = tint_of(one.other)
	var backdrop = app.sky_life.backdrop
	var middle: Vector2 = backdrop.map_rect.get_center()
	var way := Vector2(one.zone.x, one.zone.y) - middle # o outro mundo vem do lado em que os dois se tocam
	if way.length() < 4.0:
		way = Vector2.from_angle(float(absi(String(one.id + one.other).hash()) % 628) / 100.0)
	way = way.normalized() * cos(deg_to_rad(32.0))
	_toward = Vector3(way.x, sin(deg_to_rad(32.0)), way.y)
	_build(one)
	set_process(true)


func _build(one: Dictionary) -> void:
	_drop()
	var across := Vector3.UP.cross(_toward).normalized()
	var over := _toward.cross(across)
	var luck := absi(one.other.hash()) % 997
	var ground: Vector3 = app.sky_life.backdrop.material.get_shader_parameter("average")
	var land := Color(ground.x, ground.y, ground.z)
	if _kinds.get(one.other, "") != "branch": # um universo estranho tem outras cores; uma linha da mesma história é a nossa terra
		land = Color.from_hsv(fposmod(_tint.h + 0.42, 1.0), 0.4, 0.42)
	_rift = Rift.new()
	_city = City.new()
	_debris = Debris.new()
	for node: GeometryInstance3D in [_rift, _city, _debris]:
		add_child(node)
		_feed(node, {"rift": _tint, "toward": _toward, "side": across, "over": over, "shard_seed": float(luck) * 0.37})
	_feed(_rift, {"other_sky": Color.from_hsv(fposmod(_tint.h - 0.2, 1.0), 0.55, 1.0), "other_land": land, "other_sea": Color.from_hsv(fposmod(_tint.h * 0.4 + 0.36, 1.0), 0.65, 0.3)})
	_feed(_debris, {"soil": Color(ground.x, ground.y, ground.z).lerp(Color("6b5a48"), 0.6)})
	_city.build(luck)
	_city.basis = Basis(across, over, _toward)
	_light = DirectionalLight3D.new()
	_light.light_color = _tint
	_light.light_energy = 0.0
	_light.directional_shadow_mode = DirectionalLight3D.SHADOW_ORTHOGONAL
	_light.directional_shadow_max_distance = 60.0
	add_child(_light)
	_light.look_at_from_position(Vector3.ZERO, -_toward)
	_hum = AudioStreamPlayer.new()
	add_child(_hum)
	_wait = WaitLine.new()
	_wait.app = app
	var layer: Node = app.player_frame.get_parent() # #1435: a camada do HUD, para entrar na pilha do alto da tela (`PlayerFrame.STACK`)
	layer.add_child(_wait)
	layer.move_child(_wait, app.toasts.get_index()) # abaixo dos avisos, do menu e da cortina


static func _feed(node: GeometryInstance3D, values: Dictionary) -> void:
	for key in values:
		node.material_override.set_shader_parameter(key, values[key])


func _place() -> void:
	if _debris != null:
		_feed(_debris, {"zone": seen.zone})


func _begin_end(how: String) -> void:
	ending = how
	ending_at = 0.0
	_quake(1.0)


## A terra treme e o céu clareia (de zero a um); o motor manda a etapa, o intervalo entre um tremor e outro é só apresentação.
func _quake(power: float) -> void:
	_pulse_age = 0.0
	_next_pulse = lerpf(15.0, 5.0, sky)
	if app.rig != null and not comfort:
		app.rig.shake_enabled = true
		app.rig.add_shake(lerpf(0.25, 0.75, sky) * power)
	if power >= 1.0 and app.ambience != null:
		app.ambience.thunder(0.0)


func _process(delta: float) -> void:
	if seen.is_empty() and ending == "":
		_finish()
		return
	var settings = app.settings
	comfort = settings != null and not settings.shake
	rich = settings == null or settings.shadows >= SHADOWS_RICH
	if not app.sky_life.paused or ending != "":
		_clock += delta
		_next_pulse -= delta
		if _next_pulse <= 0.0 and sky > 0.2:
			_quake(0.6)
	pulse = 0.0
	if _pulse_age >= 0.0:
		_pulse_age += delta * 0.55
		pulse = 0.0 if comfort else SkyLife.flash_at(_pulse_age)
		if _pulse_age > SkyLife.FLASH_SECONDS:
			_pulse_age = -1.0
	var burst := 0.0
	var veil := 0.0
	var reach := 0.0
	_gather(delta)
	if ending == "":
		sky = move_toward(sky, float(seen.sky), EASE * delta)
		progress = lerpf(progress, float(seen.progress), 1.0 - exp(-1.2 * delta))
		reach = reach_of(sky)
	else:
		ending_at += delta
		var t := clampf(ending_at / float(ENDING[ending]), 0.0, 1.0)
		var shape := end_shape(ending, t, sky)
		reach = shape.reach
		burst = shape.burst
		veil = shape.veil
		progress = shape.near * float(seen.progress)
		if t >= 1.0:
			_finish()
			return
	_draw(reach, burst, maxf(veil, gather) * (0.55 if comfort else 1.0))


## A hora marcada chega entre uma pergunta e outra: a tela a prevê pelo relógio que já tem. Uma vez acesa, a luz não volta atrás porque o relógio
## daqui estava adiantado; só o fim, a pausa, o adiamento e o prazo a tiram, e só a pausa a deixa voltar.
func _gather(delta: float) -> void:
	var stopped: bool = app.sky_life.paused or ClockState.stopped(app.player_frame.clock_state())
	_world_age += delta
	if app.world_ms != _world_ms:
		_world_rate = maxf(app.world_ms - _world_ms, 0.0) / maxf(_world_age, 0.1) if _world_ms >= 0.0 else 0.0
		_world_ms = app.world_ms
		_world_age = 0.0
	if stopped: # parado, o mundo não anda; ao voltar, a conta recomeça do que o servidor disser
		_world_rate = 0.0
		_world_age = 0.0
	var here: float = _world_ms + _world_rate * minf(_world_age, FORESEE)
	if _lit > 0.0:
		_gathered += delta
		if ending != "" or stopped:
			_lit = 0.0
		elif _gathered > GATHER_HOLD or seen.deadline != _lit or seen.owing:
			_lit = 0.0
			_spent = true
	elif ending == "" and not stopped and not _spent and due(seen, here, _world_rate):
		_lit = seen.deadline
		_gathered = 0.0
	gather = move_toward(gather, 1.0 if _lit > 0.0 else 0.0, delta * (2.5 if _lit > 0.0 else 0.8))


## É a hora da colisão? Não quando o outro universo não chega a tempo (`owing`): aí o motor adia. `daysLeft` não serve: até o prazo vale pelo menos 1. Pura.
static func due(one: Dictionary, world_ms: float, rate: float) -> bool:
	return one.get("deadline", 0.0) > 0.0 and not one.get("owing", false) and world_ms + rate * GATHER_LEAD >= one.deadline


## O fim em `t` (0..1) para quem estava com `level` de céu aberto: fechar cicatriza de fora para dentro; fundir cobre tudo de luz e limpa;
## despedaçar abre o resto e se desfaz. Pura.
static func end_shape(how: String, t: float, level: float) -> Dictionary:
	var full := reach_of(level)
	match how:
		"merge":
			var white := smoothstep(0.0, 0.4, t) * (1.0 - smoothstep(0.5, 1.0, t))
			return {"reach": lerpf(full, 3.6, smoothstep(0.0, 0.4, t)) if t < 0.45 else 0.0, "burst": 0.0, "veil": white, "near": 1.0, "light": 1.0 - smoothstep(0.45, 1.0, t)}
		"shatter":
			return {"reach": lerpf(full, 3.6, smoothstep(0.0, 0.35, t)), "burst": smoothstep(0.3, 1.0, t), "veil": 0.0, "near": 1.0, "light": 1.0 - smoothstep(0.4, 1.0, t)}
	return {"reach": full * (1.0 - smoothstep(0.0, 0.95, t)), "burst": 0.0, "veil": 0.0, "near": 1.0 - 0.5 * smoothstep(0.2, 1.0, t), "light": 1.0 - smoothstep(0.1, 1.0, t)}


func light_level() -> float:
	return sky if ending == "" else sky * float(end_shape(ending, clampf(ending_at / float(ENDING[ending]), 0.0, 1.0), sky).light)


func _draw(reach: float, burst: float, veil: float) -> void:
	var level := light_level()
	var cycle = app.day_cycle
	var dark: float = 1.0 - cycle.daylight()
	var far := planet_distance(progress)
	var look := {"reach": reach, "burst": burst, "rich": rich, "dark": dark, "ground_light": cycle.backdrop.material.get_shader_parameter("ground_light"),
		"star_dir": cycle.sun.basis.z.normalized()}
	_feed(_rift, look)
	_feed(_rift, {"planet_d": far, "clock": _clock, "pulse": pulse, "veil": veil,
		"horizon": cycle.environment.background_color, "drift": app.sky_life._drift, "cover_here": float(cycle.sky.get("cover", cycle.CLEAR_COVER))})
	var eye: Camera3D = get_viewport().get_camera_3d()
	var street: bool = eye != null and eye.projection == Camera3D.PROJECTION_PERSPECTIVE
	_city.visible = rich and street and far - Rift.PLANET_R < City.NEAR and reach > 0.0 and _city.ready_to_draw()
	if _city.visible:
		_city.position = eye.global_position + _toward * far # muito longe: não se chega perto dela andando
		_feed(_city, look)
	_debris.visible = level > 0.3 and float(seen.zone.z) > 0.0 and not app.stage.active
	if _debris.visible:
		_feed(_debris, {"center": app.rig.target, "lifts": Debris.lifts_around(app.rig.target), "clock": _clock, "amount": smoothstep(0.3, 1.0, level) * (1.0 if rich else 0.4)})
	_light.visible = level > 0.02
	_light.shadow_enabled = rich
	_light.light_energy = level * lerpf(0.42, 0.5, dark) * (1.0 + pulse * 1.4)
	cycle.set_omen(level, _tint, pulse * level * 0.6 + veil)
	NpcActor.sky_omen = Vector4(_toward.x, _toward.y, _toward.z, 0.0 if app.stage.active else level)
	_sound(level)


## O ronco grave do céu: nasce com a aproximação e cresce com ela; mudo cala.
func _sound(level: float) -> void:
	if app.ambience == null or app.ambience.muted or level < 0.02:
		_hum.stop()
		return
	_hum.volume_db = HUM_DB + linear_to_db(level) - (8.0 if app.stage.active else 0.0) + pulse * 4.0
	if not _hum.playing:
		_hum.stream = Ambience.sound("rift")
		_hum.play()


func _finish() -> void:
	seen = {}
	ending = ""
	sky = 0.0
	pulse = 0.0
	gather = 0.0
	_drop()
	set_process(false)
	app.day_cycle.set_omen(0.0, _tint, 0.0)
	NpcActor.sky_omen = Vector4.ZERO


func _drop() -> void:
	for node: Node in [_rift, _city, _debris, _light, _hum, _wait]:
		if node != null:
			node.queue_free()
	_rift = null
	_city = null
	_debris = null
	_light = null
	_hum = null
	_wait = null


## Só captura e teste: o céu de `list` (a forma da API), sem perguntar ao servidor. `now`: já no ponto, sem o crescendo.
func hold(list: Array, now := false) -> void:
	_held = true
	take(list)
	if now and not seen.is_empty():
		sky = float(seen.sky)
		progress = float(seen.progress)
