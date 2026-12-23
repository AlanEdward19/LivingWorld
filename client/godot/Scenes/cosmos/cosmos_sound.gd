extends Node
## #689: o som de cada escala: sopro alto sobre o planeta, zumbido grave no sistema, um acorde aberto na galáxia e um coro desafinado no
## multiverso. Quatro laços sintetizados uma vez fora do quadro (parciais com ciclos inteiros: o laço não estala) e cruzados pelo zoom.

const RATE := 16000
const SECONDS := 6.0
const BASE_DB := -17.0
const SILENT_DB := -60.0
## [parciais: ciclos por laço, volume, ciclos do tremor, profundidade], uma lista por escala
const VOICES := {
	"planet": [[330, 0.30, 1, 0.5], [331, 0.26, 2, 0.6], [495, 0.16, 3, 0.7], [662, 0.10, 2, 0.8], [1322, 0.035, 5, 1.0], [1984, 0.022, 7, 1.0]],
	"system": [[165, 0.42, 1, 0.3], [166, 0.34, 1, 0.4], [248, 0.20, 2, 0.6], [330, 0.13, 3, 0.7], [331, 0.10, 2, 0.8], [990, 0.018, 5, 1.0]],
	"galaxy": [[220, 0.26, 1, 0.4], [330, 0.22, 2, 0.6], [440, 0.17, 1, 0.7], [555, 0.13, 3, 0.8], [660, 0.10, 2, 0.8], [1110, 0.05, 4, 1.0], [1665, 0.03, 5, 1.0], [2220, 0.018, 7, 1.0]],
	"multiverse": [[137, 0.40, 1, 0.5], [139, 0.36, 2, 0.5], [206, 0.22, 3, 0.7], [291, 0.17, 2, 0.8], [412, 0.12, 3, 0.9], [583, 0.08, 5, 1.0], [1237, 0.03, 4, 1.0]]}
const WINDOWS := {"planet": [0.15, 0.55, 1.25, 1.65], "system": [1.35, 1.75, 2.25, 2.6], "galaxy": [2.3, 2.75, 3.25, 3.6], "multiverse": [3.25, 3.7, 9.0, 10.0]}

static var _streams := {}

var players := {}
var _task := -1


## Volume 0..1 de cada voz no nível `u`.
static func mix(u: float) -> Dictionary:
	var out := {}
	for key in WINDOWS:
		var w: Array = WINDOWS[key]
		out[key] = smoothstep(w[0], w[1], u) * (1.0 - smoothstep(w[2], w[3], u))
	return out


static func render(voice: String) -> PackedByteArray:
	var frames := int(RATE * SECONDS)
	var sum := PackedFloat32Array()
	sum.resize(frames)
	var step := TAU / frames
	for p in VOICES[voice]:
		var tone: float = p[0] * SECONDS * step # os números da tabela são hertz: vezes os segundos dão ciclos inteiros
		var sway: float = p[2] * step
		var shift := float(int(p[0]) % 7)
		for i in frames:
			sum[i] += sin(tone * i) * p[1] * (1.0 - p[3] * (0.5 + 0.5 * sin(sway * i + shift)))
	var bytes := PackedByteArray()
	bytes.resize(frames * 2)
	for i in frames:
		bytes.encode_s16(i * 2, int(clampf(sum[i] * 0.55, -1.0, 1.0) * 32767.0))
	return bytes


func _ready() -> void:
	if _streams.size() == VOICES.size():
		_start()
		return
	_task = WorkerThreadPool.add_task(func() -> void:
		var made := {}
		for key in VOICES:
			made[key] = render(key)
		_made = made)


var _made := {}


func _start() -> void:
	if not _made.is_empty():
		for key in _made:
			var wav := AudioStreamWAV.new()
			wav.format = AudioStreamWAV.FORMAT_16_BITS
			wav.mix_rate = RATE
			wav.data = _made[key]
			wav.loop_mode = AudioStreamWAV.LOOP_FORWARD
			wav.loop_end = int(RATE * SECONDS)
			_streams[key] = wav
		_made = {}
	for key in VOICES:
		var player := AudioStreamPlayer.new()
		player.stream = _streams[key]
		player.volume_db = SILENT_DB
		add_child(player)
		players[key] = player


func follow(u: float, _model, muted: bool, delta: float) -> void:
	if players.is_empty():
		if _task >= 0 and WorkerThreadPool.is_task_completed(_task):
			WorkerThreadPool.wait_for_task_completion(_task)
			_task = -1
			_start()
		return
	var want := mix(u)
	for key in players:
		var player: AudioStreamPlayer = players[key]
		var volume: float = 0.0 if muted else want[key]
		var goal := BASE_DB + linear_to_db(volume) if volume > 0.004 else SILENT_DB
		player.volume_db = move_toward(player.volume_db, goal, 45.0 * delta)
		if player.volume_db > SILENT_DB + 1.0 and not player.playing:
			player.play()
		elif player.volume_db <= SILENT_DB + 0.5 and player.playing:
			player.stop()


func _exit_tree() -> void:
	if _task >= 0:
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1
