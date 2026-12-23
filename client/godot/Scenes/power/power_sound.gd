extends Node
## #692: toca o som dos poderes no lugar em que acontecem. As camadas (`power_synth.gd`) são geradas fora do quadro, numa tarefa de fundo:
## a que ainda não ficou pronta não toca (nunca trava o jogo). Vozes fixas: uma reserva para os golpes, outra para o que se sustenta.

const Synth := preload("res://Scenes/power/power_synth.gd")
const Grid := preload("res://Scenes/grid.gd")
const HELD: Array[String] = ["aura", "beam", "tether", "shield", "sky", "portal"] ## o que soa enquanto dura

const VOICES := 10
const DRONES := 5 ## sustentações ao mesmo tempo: as mais perto de quem ouve
const NEAR_M := 7.0 ## até aqui o volume é o do dado
const FAR_M := 110.0 ## daqui em diante não se ouve
const DRONE_DB := -13.0 ## a sustentação fica por baixo dos golpes
const THUMP := {"id": "thump", "wave": "sine", "baseHz": 62.0, "sweep": 0.0, "noise": 0.45, "gain": 0.8} ## quem pousa com força

static var _made: Dictionary = {} ## som|camada -> AudioStreamWAV (da sessão)

var layer
var played: Array = [] ## [id do som, camada, onde] dos últimos toques (testes)
var _voices: Array[AudioStreamPlayer3D] = []
var _next := 0
var _drones: Array = [] ## [voz, efeito]
var _queue: Array = [] ## [chave, som, camada]
var _task := -1
var _doing: Array = []


func setup(power_layer) -> void:
	layer = power_layer
	layer.sounded.connect(_on_sounded)
	layer.landed.connect(func(at: Vector3, strength: float): _play(THUMP, "impact", at, linear_to_db(clampf(strength * 2.0, 0.1, 1.0))))


func _ready() -> void:
	for i in VOICES + DRONES:
		var voice := AudioStreamPlayer3D.new()
		voice.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master"
		voice.unit_size = Grid.units(NEAR_M)
		voice.max_distance = Grid.units(FAR_M)
		voice.attenuation_filter_cutoff_hz = 7000.0
		voice.max_db = 3.0
		add_child(voice)
		if i < VOICES:
			_voices.append(voice)
		else:
			_drones.append([voice, null])
	prepare()


## Gera em segundo plano o que o catálogo pode tocar.
func prepare() -> void:
	_ask(THUMP, "impact")
	for effect in layer.catalog.effects.values():
		if effect.sound.is_empty():
			continue
		_ask(effect.sound, String(layer.KINDS[effect.kind].STAGE))
		_ask(effect.sound, "impact")
		if effect.kind in HELD:
			_ask(effect.sound, "loop")
	set_process(true)


static func key_of(sound: Dictionary, stage: String) -> String:
	return "%s|%.1f|%.2f|%.2f|%s" % [sound.wave, sound.baseHz, sound.sweep, sound.noise, stage]


func _ask(sound: Dictionary, stage: String, first: bool = false) -> void:
	var key := key_of(sound, stage)
	if _made.has(key) or (_task >= 0 and _doing[0] == key):
		return
	for job in _queue:
		if job[0] == key:
			return
	if first:
		_queue.push_front([key, sound, stage])
	else:
		_queue.append([key, sound, stage])
	set_process(true)


func _on_sounded(fx, stage: String, at: Vector3) -> void:
	var sound: Dictionary = fx.data.sound
	if sound.is_empty():
		return
	if stage != "loop":
		_play(sound, stage, at)
	if fx.data.kind in HELD and stage != "impact":
		_hold(fx)


func _play(sound: Dictionary, stage: String, at: Vector3, more_db: float = 0.0) -> void:
	played.append([sound.id, stage, at])
	if played.size() > 48:
		played.pop_front()
	var made: Variant = _made.get(key_of(sound, stage))
	if made == null:
		_ask(sound, stage, true)
		return
	if not is_inside_tree() or _voices.is_empty():
		return
	var voice := _voices[_next]
	_next = (_next + 1) % VOICES
	voice.stream = made
	voice.position = at
	voice.volume_db = linear_to_db(maxf(float(sound.gain), 0.001)) + more_db
	voice.play()


func _hold(fx) -> void:
	for slot in _drones:
		if slot[1] == null:
			slot[1] = fx
			slot[0].stream = null
			set_process(true)
			return


func _process(_delta: float) -> void:
	_work()
	var busy := not _queue.is_empty() or _task >= 0
	for slot in _drones:
		if slot[1] != null:
			busy = true
			_drone(slot)
	if not busy:
		set_process(false)


## A sustentação segue o efeito, entra e sai com ele, e engrossa com a carga.
func _drone(slot: Array) -> void:
	var voice: AudioStreamPlayer3D = slot[0]
	var fx = slot[1]
	if layer.find(fx.id) == null:
		voice.stop()
		slot[1] = null
		return
	if voice.stream == null:
		var made: Variant = _made.get(key_of(fx.data.sound, "loop"))
		if made == null:
			_ask(fx.data.sound, "loop", true)
			return
		voice.stream = made
		voice.play()
	voice.position = fx.from
	voice.pitch_scale = 1.0 + 0.35 * fx.charge
	voice.volume_db = linear_to_db(maxf(float(fx.data.sound.gain) * fx.presence() * (1.0 + 0.6 * fx.charge), 0.001)) + DRONE_DB


## Uma camada por vez, fora do quadro.
func _work() -> void:
	if _task >= 0:
		if not WorkerThreadPool.is_task_completed(_task):
			return
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1
		_made[_doing[0]] = _doing[3][0]
	if _queue.is_empty():
		return
	var job: Array = _queue.pop_front()
	var box := [null]
	_doing = [job[0], job[1], job[2], box]
	_task = WorkerThreadPool.add_task(func(): box[0] = Synth.stream(job[1], job[2]), false, "som de poder")


func _exit_tree() -> void:
	if _task >= 0:
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1
