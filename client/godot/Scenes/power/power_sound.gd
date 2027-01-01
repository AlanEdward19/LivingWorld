extends Node
## #692: toca o som dos poderes no lugar em que acontecem. As camadas (`power_synth.gd`) são geradas fora do quadro, numa tarefa de fundo:
## a que ainda não ficou pronta não toca (nunca trava o jogo). Vozes fixas: uma reserva para os golpes, outra para o que se sustenta.

const Synth := preload("res://Scenes/power/power_synth.gd")
const Grid := preload("res://Scenes/grid.gd")
const HELD: Array[String] = ["aura", "beam", "tether", "shield", "sky", "portal", "breath"] ## o que soa enquanto dura

const VOICES := 10
const DRONES := 5 ## sustentações ao mesmo tempo: as mais perto de quem ouve; a do corpo do jogador sempre
const RANK_S := 0.25 ## de quanto em quanto tempo se vê quem está mais perto
const STAY := 0.8 ## quem já soa conta como mais perto: duas à mesma distância não ficam se revezando
const SWAP_RATE := 8.0 ## 1/s: a voz que troca de dono sai e entra sem estalo
const NEAR_M := 7.0 ## até aqui o volume é o do dado
const FAR_M := 110.0 ## daqui em diante não se ouve
const DRONE_DB := -13.0 ## a sustentação fica por baixo dos golpes
const THUMP := {"id": "thump", "wave": "sine", "baseHz": 62.0, "sweep": 0.0, "noise": 0.45, "gain": 0.8} ## quem pousa com força

static var _made: Dictionary = {} ## som|camada -> AudioStreamWAV (da sessão)

const OPEN_HZ := 7000.0
const WALL_HZ := 1200.0 ## o que passa da primeira parede; cada uma a mais corta mais
const WALL_DB := -11.0
const WALLS_MAX := 3

var layer
var played: Array = [] ## [id do som, camada, onde] dos últimos toques (testes)
var _voices: Array[AudioStreamPlayer3D] = []
var _next := 0
var _drones: Array = [] ## [voz, efeito, volume 0..1, a quem ela passa]
var _held: Array = [] ## todo efeito que se sustenta e tem som, com ou sem voz
var _rank_in := 0.0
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
		voice.attenuation_filter_cutoff_hz = OPEN_HZ
		voice.max_db = 3.0
		add_child(voice)
		if i < VOICES:
			_voices.append(voice)
		else:
			_drones.append([voice, null, 0.0, null])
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
	voice.volume_db = linear_to_db(maxf(float(sound.gain), 0.001)) + more_db + _behind(voice, layer.walls_to.call(at) if layer.walls_to.is_valid() else 0)
	voice.play()


## #722: atrás de parede o som perde o agudo e o volume. Devolve os dB a somar.
static func _behind(voice: AudioStreamPlayer3D, walls: int) -> float:
	walls = mini(walls, WALLS_MAX)
	voice.attenuation_filter_cutoff_hz = OPEN_HZ if walls == 0 else WALL_HZ / walls
	return WALL_DB * walls


func _hold(fx) -> void:
	_held.append(fx)
	_rank()
	set_process(true)


func _process(delta: float) -> void:
	_work()
	if not _held.is_empty():
		_rank_in -= delta
		if _rank_in <= 0.0:
			_rank()
	var busy := not _queue.is_empty() or _task >= 0 or not _held.is_empty()
	for slot in _drones:
		if slot[1] != null:
			busy = true
			_drone(slot, delta)
	if not busy:
		set_process(false)


## Quem fica com as vozes: o corpo do jogador e depois os mais perto de quem ouve. Voz livre começa já; a de quem perdeu a vez passa.
func _rank() -> void:
	_rank_in = RANK_S
	_held = _held.filter(func(fx) -> bool: return layer.find(fx.id) == fx)
	var gap := {}
	for fx in _held:
		gap[fx] = -1.0 if fx.mine else layer.away(fx)
	for slot in _drones:
		slot[3] = null
		if gap.get(slot[1], -1.0) > 0.0:
			gap[slot[1]] *= STAY
	var order := _held.duplicate()
	order.sort_custom(func(a, b) -> bool: return gap[a] < gap[b] or (gap[a] == gap[b] and a.id < b.id))
	var chosen := order.slice(0, DRONES)
	for fx in chosen:
		fx.walls = layer.walls_to.call(fx.from) if layer.walls_to.is_valid() else 0
	var sounding: Array = _drones.map(func(slot: Array) -> Variant: return slot[1])
	var waiting: Array = chosen.filter(func(fx) -> bool: return not sounding.has(fx))
	for slot in _drones:
		if waiting.is_empty():
			break
		if slot[1] == null:
			_give(slot, waiting.pop_front(), 1.0) # começa junto do efeito, que já entra aos poucos
		elif not chosen.has(slot[1]):
			slot[3] = waiting.pop_front()


func _give(slot: Array, fx, level: float) -> void:
	slot[0].stop()
	slot[0].stream = null
	slot[1] = fx
	slot[2] = level
	slot[3] = null


## A sustentação segue o efeito, entra e sai com ele, e engrossa com a carga.
func _drone(slot: Array, delta: float) -> void:
	var voice: AudioStreamPlayer3D = slot[0]
	var fx = slot[1]
	slot[2] = move_toward(slot[2], 0.0 if slot[3] != null else 1.0, SWAP_RATE * delta)
	if layer.find(fx.id) == null or slot[2] <= 0.0:
		_give(slot, slot[3], 0.0)
		if slot[3] == null and slot[1] == null:
			_rank_in = 0.0 # a vaga vai para o próximo mais perto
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
	voice.volume_db = linear_to_db(maxf(float(fx.data.sound.gain) * fx.presence() * slot[2] * (1.0 + 0.6 * fx.charge), 0.001)) + DRONE_DB + _behind(voice, fx.walls)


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
