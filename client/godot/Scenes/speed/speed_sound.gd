extends Node3D
## #1361: o som de quem corre demais, no lugar em que ele está: o ar que estoura no arranque e em cada degrau, o sopro que sobe de tom quando ele vem e desce quando
## se afasta, o chão raspado na freada. Tudo gerado aqui, sempre igual, numa tarefa de fundo: o que não ficou pronto não toca (nunca trava o quadro).

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const RATE := 11025
const SOUND_MPS := 343.0
const NEAR_M := 9.0
const FAR_M := 140.0
const BOOM_NEAR_M := 40.0 ## o estrondo do som se ouve cheio até aqui
const LONG := {"burst": 0.7, "skid": 0.55, "rush": 1.6, "boom": 1.8, "glass": 0.9}

static var _made: Dictionary = {} ## nome -> AudioStreamWAV
static var _task := -1

var own := false ## o corpo de quem joga: o vento dele já soa no ouvido (`speed_feel.gd`)
var played: Array[String] = [] ## o que tocou (os testes leem)
var _hit: AudioStreamPlayer3D
var _rush: AudioStreamPlayer3D
var _skidding := false


func _init(p_own := false) -> void:
	own = p_own
	_hit = _voice()
	_rush = _voice()
	prepare()


static func prepare() -> void:
	if _made.is_empty() and _task < 0:
		_task = WorkerThreadPool.add_task(func() -> void:
			var done := {}
			for name: String in LONG:
				done[name] = _bake(name)
			_ready_all.call_deferred(done))


static func _ready_all(done: Dictionary) -> void:
	WorkerThreadPool.wait_for_task_completion(_task)
	_task = -1
	_made = done


## O ar que estoura: `level` é o degrau novo, 1..4.
func burst(level: int) -> void:
	_hit.unit_size = Grid.units(NEAR_M)
	_play("burst", linear_to_db(clampf(0.35 + 0.16 * level, 0.0, 1.0)), 1.15 - 0.12 * level)


## Passou da velocidade do som: dois estalos colados e o trovão que rola depois.
func boom() -> void:
	_hit.unit_size = Grid.units(BOOM_NEAR_M)
	_play("boom", 0.0, 1.0)


## O vidro de uma casa que quebrou, em `at`: um som só, que se desfaz ao acabar.
static func glass(host: Node3D, at: Vector3) -> void:
	if not _made.has("glass") or not host.is_inside_tree():
		return
	var voice := AudioStreamPlayer3D.new()
	voice.bus = _outside()
	voice.unit_size = Grid.units(NEAR_M)
	voice.max_distance = Grid.units(FAR_M)
	voice.stream = _made.glass
	voice.finished.connect(voice.queue_free)
	host.add_child(voice)
	voice.position = at
	voice.play()


## Um quadro. `at`: onde o corpo está; `way_mps`: para onde e quão rápido vai, em m/s de mundo; `strength` 0..1; `braking` 0..1.
func follow(at: Vector3, way_mps: Vector3, strength: float, braking: float) -> void:
	position = at
	if braking > 0.35 and not _skidding:
		_play("skid", linear_to_db(clampf(braking, 0.2, 0.9)), 1.0)
	_skidding = braking > (0.1 if _skidding else 0.35)
	if own:
		return
	if strength <= 0.02:
		if _rush.playing:
			_rush.stop()
		return
	var camera := get_viewport().get_camera_3d() if is_inside_tree() else null
	_rush.pitch_scale = clampf(shift(at, way_mps, camera.global_position if camera != null else at) * NpcActor.world_share, 0.3, 2.0)
	_rush.volume_db = linear_to_db(clampf(strength, 0.02, 1.0))
	if not _rush.playing and _made.has("rush"):
		_rush.stream = _made.rush
		_rush.play()
		played.append("rush")


## O tom de quem vem (acima de 1) e de quem se vai (abaixo de 1).
static func shift(at: Vector3, way_mps: Vector3, ear: Vector3) -> float:
	var coming := way_mps.dot((ear - at).normalized()) if ear.distance_to(at) > 0.01 else 0.0
	return SOUND_MPS / (SOUND_MPS - clampf(coming * 2.0, -SOUND_MPS * 0.8, SOUND_MPS * 0.5)) # o dobro do real: a 28 m/s o ouvido quase não perceberia


## O mundo em pausa: o que soava fica suspenso.
func hold(on: bool) -> void:
	if _rush.stream_paused != on:
		_rush.stream_paused = on
		_hit.stream_paused = on


func hush() -> void:
	_rush.stop()


func _play(what: String, db: float, pitch: float) -> void:
	if not _made.has(what) or not is_inside_tree():
		return
	_hit.stream = _made[what]
	_hit.volume_db = db
	_hit.pitch_scale = pitch
	_hit.bus = "Near" if own and AudioServer.get_bus_index("Near") >= 0 else _outside()
	_hit.play()
	played.append(what)


func _voice() -> AudioStreamPlayer3D:
	var out := AudioStreamPlayer3D.new()
	out.bus = _outside()
	out.unit_size = Grid.units(NEAR_M)
	out.max_distance = Grid.units(FAR_M)
	out.max_db = 0.0
	add_child(out)
	return out


static func _outside() -> String:
	return "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master"


static func _bake(name: String) -> AudioStreamWAV:
	var count := int(RATE * float(LONG[name]))
	var data := PackedByteArray()
	data.resize(count * 2)
	var low := 0.0
	var mid := 0.0
	var turn := 0.0
	var chimes: Array[Vector3] = [] ## o vidro: quando cada caco bate, o tom e a força
	if name == "glass":
		for n in 22:
			chimes.append(Vector3(0.02 + 0.55 * pow(float((n * 7919) % 97) / 97.0, 1.5), 1900.0 + (n * 6151) % 3300, 0.10 + 0.14 * float((n * 31) % 10) / 10.0))
	var seed_now := 11
	for i in count:
		seed_now = (seed_now * 1103515245 + 12345) & 0x7fffffff
		var raw := float(seed_now) / 0x3fffffff - 1.0
		var t := float(i) / RATE
		var out := 0.0
		if name == "burst": # estalo curto, corpo grave que cai, cauda de ar
			low = lerpf(low, raw, 0.10)
			turn += TAU * lerpf(38.0, 130.0, exp(-t * 14.0)) / RATE
			out = raw * 0.5 * exp(-t * 70.0) + sin(turn) * 0.85 * exp(-t * 7.5) + low * 1.6 * exp(-t * 5.0)
			out *= minf(1.0, (LONG[name] - t) / 0.05)
		elif name == "boom": # a onda em N: sobe e desce de uma vez, na frente e atrás do corpo; depois rola
			low = lerpf(low, raw, 0.05)
			var after := t - 0.09
			out = raw * 0.55 * (exp(-t * 90.0) + (exp(-after * 90.0) if after > 0.0 else 0.0)) + sin(TAU * 41.0 * t) * 0.8 * exp(-t * 5.0) + low * 3.0 * exp(-t * 2.2) * minf(1.0, t / 0.04)
			out *= minf(1.0, (LONG[name] - t) / 0.3)
		elif name == "glass": # o estalo da vidraça e os cacos no chão
			out = raw * 0.45 * exp(-t * 45.0)
			for chime in chimes:
				if t > chime.x:
					out += sin(TAU * chime.y * (t - chime.x)) * chime.z * exp(-(t - chime.x) * 38.0)
		elif name == "skid": # terra raspada: ruído médio, granulado
			low = lerpf(low, raw, 0.45)
			mid = lerpf(mid, low, 0.12)
			out = (low - mid) * (0.7 + 0.3 * sin(t * 210.0) * sin(t * 47.0)) * 1.3 * minf(1.0, t / 0.02) * pow(1.0 - t / LONG[name], 1.4)
		else: # o sopro da passagem, que emenda
			low = lerpf(low, raw, 0.16)
			mid = lerpf(mid, low, 0.03)
			out = (low - mid) * 2.0 * minf(1.0, minf(i, count - i) / 500.0)
		data.encode_s16(i * 2, int(clampf(out, -1.0, 1.0) * 30000.0))
	var made := AudioStreamWAV.new()
	made.format = AudioStreamWAV.FORMAT_16_BITS
	made.mix_rate = RATE
	if name == "rush":
		made.loop_mode = AudioStreamWAV.LOOP_FORWARD
		made.loop_end = count
	made.data = data
	return made
