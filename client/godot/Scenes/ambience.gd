extends Node
## Ambiente sonoro procedural (sem arquivos de áudio): vento sempre, pássaros de dia, grilos à noite.
## O volume de cada camada segue a luz do dia; ao mudar de período (noite/amanhecer/dia/entardecer) as
## camadas de pássaros e grilos entram com fade. Sons de ação vêm do catálogo (arquivo ou procedural).
## M silencia. Só apresentação. O vento é um laço pré-sintetizado e os pios são sons curtos disparados: tocar um
## AudioStreamGenerator derruba o Godot no Windows (0xC0000005, corrida com a thread de mixagem) e empurrar amostras em
## GDScript a cada frame custava FPS.

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")

const MIX_RATE := 22050.0
const FADE_SECONDS := 2.0
const SFX_RATE := 22050
const WIND_SECONDS := 4.0
const CHIRP_SECONDS := 0.12
const CHIRP_BASE_PITCH := 3000.0
const BASE_DB := -22.0 # #246: 8 dB abaixo
const MUTED_DB := -80.0

var muted := false
var daylight := 1.0
var catalog = AssetCatalog.new()
var period := "day"
var period_fade := 1.0 ## 0 logo após trocar de período, 1 estável
var _previous_light := 1.0
var _sfx_cache: Dictionary = {}
var _sfx: AudioStreamPlayer
var _player: AudioStreamPlayer ## vento em laço
var _chirp: AudioStreamPlayer ## pássaros/grilos
var _chirp_timer := 0.0
var _rng := RandomNumberGenerator.new()
static var _wind_stream: AudioStreamWAV
static var _chirp_stream: AudioStreamWAV


## Níveis 0–1 de cada camada para uma luz do dia (0 noite, 1 meio-dia).
static func levels(light: float) -> Dictionary:
	return {
		"wind": 0.25 + 0.2 * (1.0 - light),
		"birds": clampf((light - 0.3) / 0.7, 0.0, 1.0),
		"crickets": clampf((0.5 - light) / 0.5, 0.0, 1.0),
	}


func _ready() -> void:
	_rng.randomize()
	_sfx = AudioStreamPlayer.new()
	_sfx.volume_db = -18.0
	add_child(_sfx)
	_player = AudioStreamPlayer.new()
	_player.stream = wind_stream()
	_player.volume_db = _wind_db()
	add_child(_player)
	_player.play()
	_chirp = AudioStreamPlayer.new()
	_chirp.stream = chirp_stream()
	add_child(_chirp)


## Vento: ruído passa-baixa em laço (sintetizado uma vez, compartilhado por todo App).
static func wind_stream() -> AudioStreamWAV:
	if _wind_stream == null:
		var rng := RandomNumberGenerator.new()
		rng.seed = 7 # mesmo vento a cada execução
		var frames := int(WIND_SECONDS * MIX_RATE)
		var bytes := PackedByteArray()
		bytes.resize(frames * 2)
		var noise := 0.0
		for i in frames:
			noise = noise * 0.985 + (rng.randf() - 0.5) * 0.06
			bytes.encode_s16(i * 2, int(clampf(noise * 3.0, -1.0, 1.0) * 32767.0))
		_wind_stream = _wav(bytes, int(MIX_RATE))
		_wind_stream.loop_mode = AudioStreamWAV.LOOP_FORWARD
		_wind_stream.loop_end = frames
	return _wind_stream


## Pio: varredura curta subindo 25% com envelope; a altura de cada pio vem do pitch_scale.
static func chirp_stream() -> AudioStreamWAV:
	if _chirp_stream == null:
		var frames := int(CHIRP_SECONDS * MIX_RATE)
		var bytes := PackedByteArray()
		bytes.resize(frames * 2)
		var phase := 0.0
		for i in frames:
			var left := CHIRP_SECONDS - float(i) / MIX_RATE
			phase += TAU * CHIRP_BASE_PITCH * (1.0 + (1.0 - left / CHIRP_SECONDS) * 0.25) / MIX_RATE
			bytes.encode_s16(i * 2, int(sin(phase) * clampf(left / CHIRP_SECONDS, 0.0, 1.0) * 0.12 * 32767.0))
		_chirp_stream = _wav(bytes, int(MIX_RATE))
	return _chirp_stream


static func _wav(bytes: PackedByteArray, rate: int) -> AudioStreamWAV:
	var wav := AudioStreamWAV.new()
	wav.format = AudioStreamWAV.FORMAT_16_BITS
	wav.mix_rate = rate
	wav.data = bytes
	return wav


func _wind_db() -> float:
	return MUTED_DB if muted else BASE_DB + linear_to_db(maxf(levels(daylight).wind, 0.001))


## Luz do dia vinda do ciclo; troca de período reinicia o fade das camadas.
func set_daylight(light: float) -> void:
	var next := AssetCatalog.period_for(light, light >= _previous_light)
	if absf(light - _previous_light) > 0.0001:
		_previous_light = light
	daylight = light
	if next != period:
		period = next
		period_fade = 0.0


## Toca o som que o catálogo associa à ação; devolve o id tocado ("" se a ação não tem som ou está mudo).
func play_action(action: int) -> String:
	var sound_id: String = catalog.sound_id_for_action(action)
	if sound_id == "" or muted or _sfx == null:
		return ""
	if not _sfx_cache.has(sound_id):
		var stream: AudioStream = catalog.sound_file(sound_id)
		_sfx_cache[sound_id] = stream if stream != null else _synthesize(catalog.sound_spec(sound_id))
	_sfx.stream = _sfx_cache[sound_id]
	_sfx.play()
	return sound_id


## Procedural de fallback: tom com ruído e envelope, 16 bits mono.
static func _synthesize(spec: Dictionary) -> AudioStreamWAV:
	var frames := int(float(spec.get("len", 0.1)) * SFX_RATE)
	var freq := float(spec.get("freq", 440.0))
	var noise := float(spec.get("noise", 0.0))
	var rng := RandomNumberGenerator.new()
	rng.seed = int(freq) # mesmo som a cada execução
	var bytes := PackedByteArray()
	bytes.resize(frames * 2)
	for i in frames:
		var envelope := 1.0 - float(i) / frames
		var value := (sin(TAU * freq * i / SFX_RATE) * (1.0 - noise) + (rng.randf() - 0.5) * 2.0 * noise) * envelope * 0.5
		bytes.encode_s16(i * 2, int(clampf(value, -1.0, 1.0) * 32767.0))
	var wav := AudioStreamWAV.new()
	wav.format = AudioStreamWAV.FORMAT_16_BITS
	wav.mix_rate = SFX_RATE
	wav.data = bytes
	return wav


func set_muted(value: bool) -> void:
	muted = value
	if _player != null:
		_player.volume_db = _wind_db()


func _process(delta: float) -> void:
	period_fade = minf(period_fade + delta / FADE_SECONDS, 1.0)
	if _player == null or muted:
		return
	_player.volume_db = _wind_db()
	var mix := levels(daylight)
	var active: float = maxf(mix.birds, mix.crickets) * period_fade
	_chirp_timer -= delta
	if _chirp_timer <= 0.0:
		_chirp_timer = _rng.randf_range(0.15, 1.4) / maxf(active, 0.05)
		if active > 0.05:
			var pitch := _rng.randf_range(2400.0, 4200.0) if mix.birds >= mix.crickets else 4300.0
			_chirp.pitch_scale = pitch / CHIRP_BASE_PITCH
			_chirp.volume_db = BASE_DB + linear_to_db(active)
			_chirp.play()
