extends Node
## #695: o som da passagem, gerado por código numa thread: o mundo se desfaz (sopro que desce, sinos ao contrário), o vão (um coro grave em
## laço) e o mundo se refaz (sopro que sobe, sinos que se abrem). Sem arquivo de som.

const RATE := 22050
const VOLUME_DB := -13.0
const KINDS := ["undo", "between", "remake"]
const BELLS := [392.0, 523.25, 659.25, 783.99, 1046.5]

static var _streams := {}

var muted := false
var _voices := {}
var _made := {}
var _task := -1
var _wanted := "" ## pedido antes de o som ficar pronto


static func samples(kind: String) -> PackedFloat32Array:
	match kind:
		"undo": return _sweep(1.7, 1500.0, 150.0, true)
		"remake": return _sweep(2.4, 170.0, 1700.0, false)
	return _choir(4.0)


## Ruído filtrado que desliza de `from_hz` a `to_hz`, com sinos: crescendo de trás para a frente (`backwards`) ou soando e morrendo.
static func _sweep(seconds: float, from_hz: float, to_hz: float, backwards: bool) -> PackedFloat32Array:
	var n := int(seconds * RATE)
	var out := PackedFloat32Array()
	out.resize(n)
	var state := 690695
	var low := 0.0
	var band := 0.0
	for i in n:
		var t := float(i) / RATE
		var u := t / seconds
		state = (state * 1103515245 + 12345) & 0x7fffffff
		var white := float((state >> 8) & 0xffff) / 32768.0 - 1.0
		var f := 2.0 * sin(PI * lerpf(from_hz, to_hz, u * u if backwards else sqrt(u)) / RATE)
		var high := white - low - 0.35 * band
		band += f * high
		low += f * band
		out[i] = band * 0.30 * sin(PI * minf(u * 1.02, 1.0))
	for b in BELLS.size():
		var hz: float = BELLS[BELLS.size() - 1 - b] if backwards else BELLS[b]
		var start := seconds * 0.12 * b
		for i in range(int(start * RATE), n):
			var t := float(i) / RATE - start
			var env := exp(-(seconds - start - t) * 3.4) * minf((seconds - start - t) * 60.0, 1.0) if backwards else exp(-t * 2.3) * minf(t * 90.0, 1.0)
			out[i] += (sin(TAU * hz * t) + 0.35 * sin(TAU * hz * 2.756 * t)) * env * 0.075
	for i in mini(n, 400): # sem estalo na ponta
		out[n - 1 - i] *= i / 400.0
	return out


## Parciais com ciclos inteiros no laço: a emenda não se ouve.
static func _choir(seconds: float) -> PackedFloat32Array:
	var n := int(seconds * RATE)
	var out := PackedFloat32Array()
	out.resize(n)
	for part in [[98, 0.20, 1], [98.5, 0.16, 2], [147, 0.12, 3], [196, 0.09, 1], [246.75, 0.05, 2], [392.25, 0.028, 3], [587, 0.012, 5]]:
		var tone: float = TAU * roundf(part[0] * seconds) / n
		var sway: float = TAU * part[2] / n
		for i in n:
			out[i] += sin(tone * i) * part[1] * (0.6 + 0.4 * sin(sway * i + part[0]))
	return out


static func pack(data: PackedFloat32Array) -> PackedByteArray:
	var bytes := PackedByteArray()
	bytes.resize(data.size() * 2)
	for i in data.size():
		bytes.encode_s16(i * 2, int(clampf(data[i], -1.0, 1.0) * 32000.0))
	return bytes


func _ready() -> void:
	for kind in KINDS:
		var voice := AudioStreamPlayer.new()
		voice.volume_db = VOLUME_DB
		add_child(voice)
		_voices[kind] = voice
	if _streams.size() < KINDS.size():
		_task = WorkerThreadPool.add_task(func():
			for kind in KINDS:
				_made[kind] = pack(samples(kind)))
	set_process(_task >= 0)


func _process(_delta: float) -> void:
	if WorkerThreadPool.is_task_completed(_task):
		_collect()


func _collect() -> void:
	WorkerThreadPool.wait_for_task_completion(_task)
	_task = -1
	set_process(false)
	for kind in _made:
		var wav := AudioStreamWAV.new()
		wav.format = AudioStreamWAV.FORMAT_16_BITS
		wav.mix_rate = RATE
		wav.data = _made[kind]
		if kind == "between":
			wav.loop_mode = AudioStreamWAV.LOOP_FORWARD
			wav.loop_end = wav.data.size() / 2
		_streams[kind] = wav
	_made = {}
	if _wanted != "":
		play(_wanted)


func play(kind: String) -> void:
	_wanted = kind
	if muted or not _streams.has(kind):
		return
	var voice: AudioStreamPlayer = _voices[kind]
	voice.stream = _streams[kind]
	voice.volume_db = VOLUME_DB
	voice.play()
	if kind == "remake" and _voices.between.playing:
		create_tween().tween_property(_voices.between, "volume_db", -60.0, 1.2)


## O coro sozinho, tão alto quanto `force` (0..1): 0 = cala. Usado antes de o mundo se desfazer (#1167).
func swell(force: float) -> void:
	var voice: AudioStreamPlayer = _voices.get("between")
	if voice == null or muted:
		return
	if force <= 0.0:
		voice.stop()
		return
	if not voice.playing and _streams.has("between"):
		voice.stream = _streams.between
		voice.play()
	voice.volume_db = lerpf(-42.0, VOLUME_DB, sqrt(force))


func _exit_tree() -> void:
	if _task >= 0:
		WorkerThreadPool.wait_for_task_completion(_task)
		_task = -1
