extends Node
## Ambiente sonoro: camadas em laço (vento, chuva, chuva no telhado, água corrente, grilos, gente conversando) e chamados soltos
## (pássaros, coruja, trovão), todos sintetizados pelo projeto e gravados em `res://audio/` (#540, `tools/make_audio.gd`; nada de terceiros).
## O volume de cada camada sai de `mix`, só do que o motor e a cena dizem: luz do dia, tempo (chuva, vento, temperatura), o rio e as
## pessoas perto do ponto de vista, dentro ou fora de casa. Camada calada fica parada (sem custo). A música mora em `music.gd`.
## Sons de ação vêm do catálogo (arquivo ou procedural). M silencia tudo. Só apresentação.

const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const Look := preload("res://Scenes/render/weather_look.gd")
const Music := preload("res://Scenes/music.gd")

const FOLDER := "res://audio/"
const FADE_SECONDS := 2.0
const SFX_RATE := 22050
const MUTED_DB := -80.0
const WIND_DB := -10.0
## Camada em laço -> volume cheio (dB). O vento é o `_player`, que nunca para.
const LAYERS := {"rain": -8.0, "rain_roof": -9.0, "stream": -12.0, "crickets": -12.0, "murmur": -13.0}
const EASE := 0.9 ## quanto de um nível (0..1) muda por segundo: a chuva que começa entra em cerca de um segundo
const BIRDS: Array[String] = ["bird_1", "bird_2", "bird_3"]
const CALL_DB := -13.0
const THUNDER_DB := -5.0
const OUTSIDE := {"indoors": false, "river": 0.0, "people": 0, "close": 1.0}

var muted := false
var daylight := 1.0
var weather: Dictionary = {}
var place: Dictionary = OUTSIDE ## o que há em volta do ponto de vista (`soundscape.gd`)
var catalog = AssetCatalog.new()
var period := "day"
var period_fade := 1.0 ## 0 logo após trocar de período, 1 estável
var now := {} ## testável: camada -> nível de agora (0..1), a caminho do que `mix` pede
var music: Music
var _previous_light := 1.0
var _sfx_cache: Dictionary = {}
var _sfx: AudioStreamPlayer
var _player: AudioStreamPlayer ## vento em laço
var _loops: Dictionary = {} ## camada -> AudioStreamPlayer
var _chirp: AudioStreamPlayer ## pássaros e coruja
var _thunder: AudioStreamPlayer
var _thunder_in := -1.0 ## segundos até o trovão do último relâmpago (-1 = nenhum)
var _thunder_far := 0.0
var _chirp_timer := 0.0
var _rng := RandomNumberGenerator.new()
static var _streams: Dictionary = {} ## nome -> AudioStream, lido uma vez por execução


## Níveis 0–1 de cada camada para uma luz do dia (0 noite, 1 meio-dia).
static func levels(light: float) -> Dictionary:
	return {
		"wind": 0.25 + 0.2 * (1.0 - light),
		"birds": clampf((light - 0.3) / 0.7, 0.0, 1.0),
		"crickets": clampf((0.5 - light) / 0.5, 0.0, 1.0),
	}


## #540: o nível de cada camada para a hora, o tempo do motor e o lugar. Pura. Sem tempo do motor (`weather` vazio), só a hora conta.
static func mix(light: float, now_weather: Dictionary, here: Dictionary) -> Dictionary:
	var out := levels(light)
	var fall := Look.falling(now_weather)
	var known := not now_weather.is_empty()
	var celsius := float(now_weather.get("now_c", 18.0)) if known else 18.0
	var rain := 0.0
	if fall.kind == "rain" or bool(fall.hail):
		rain = lerpf(0.4, 1.0, float(fall.ratio))
	var inside := bool(here.indoors)
	var close := clampf(float(here.close), 0.0, 1.0) # de longe, o que é pequeno não se ouve
	out.wind *= clampf(0.7 + float(now_weather.get("wind", 3.0)) / 9.0, 0.7, 2.2) * (0.4 if inside else 1.0)
	out.birds *= (1.0 - rain * 0.9) * smoothstep(-6.0, 9.0, celsius) * close * (0.35 if inside else 1.0)
	out.crickets *= (1.0 - rain * 0.8) * smoothstep(8.0, 15.0, celsius) * close * (0.3 if inside else 1.0)
	out.rain = rain * (0.12 if inside else lerpf(0.6, 1.0, close))
	out.rain_roof = rain if inside else 0.0
	out.stream = clampf(float(here.river), 0.0, 1.0) * close * (0.2 if inside else 1.0)
	out.murmur = clampf((int(here.people) - 2) / 10.0, 0.0, 1.0) * close * (0.3 if inside else 1.0)
	return out


func _ready() -> void:
	_rng.randomize()
	_sfx = _voice(-18.0)
	_player = _voice(0.0)
	_player.stream = wind_stream()
	_player.volume_db = _wind_db()
	_player.play()
	for name_of: String in LAYERS:
		_loops[name_of] = _voice(MUTED_DB)
		now[name_of] = 0.0
	_chirp = _voice(CALL_DB)
	_thunder = _voice(THUNDER_DB)
	music = Music.new()
	add_child(music)


func _voice(db: float) -> AudioStreamPlayer:
	var voice := AudioStreamPlayer.new()
	voice.volume_db = db
	add_child(voice)
	return voice


## O som gravado `name_of` (`res://audio/<nome>.res`), lido uma vez.
static func sound(name_of: String) -> AudioStream:
	if not _streams.has(name_of):
		_streams[name_of] = load(FOLDER + name_of + ".res")
	return _streams[name_of]


static func wind_stream() -> AudioStreamWAV:
	return sound("wind")


func _wind_db() -> float:
	return MUTED_DB if muted else WIND_DB + linear_to_db(maxf(mix(daylight, weather, place).wind, 0.001))


## #540: o tempo do motor (chuva, vento, temperatura): a chuva do relógio é a que se ouve.
func set_weather(p_weather: Dictionary) -> void:
	weather = p_weather
	if music != null:
		music.falling = Look.falling(weather).kind != ""


## #540: o relâmpago de agora; o trovão chega depois, mais tarde e mais surdo quanto mais longe (`far` 0..1, até ~3 km).
func thunder(far: float) -> void:
	if muted:
		return # ligar o som depois não traz um trovão atrasado
	_thunder_far = far
	_thunder_in = 0.4 + far * 7.0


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
		music.set_muted(value)
	if muted:
		_thunder_in = -1.0
		for name_of in _loops:
			now[name_of] = 0.0
			_loops[name_of].stop()
		for voice: AudioStreamPlayer in [_chirp, _thunder]:
			if voice != null:
				voice.stop()


## O jogo vai fechar (ou voltar ao menu): cala tudo já, com quadros de sobra para o áudio soltar os sons antes do fim do programa.
func hush() -> void:
	set_muted(true)
	set_process(false)
	_player.stop()
	_sfx.stop()
	music.hush()


func _process(delta: float) -> void:
	period_fade = minf(period_fade + delta / FADE_SECONDS, 1.0)
	if _player == null or muted:
		return
	var want := mix(daylight, weather, place)
	music.night = daylight < 0.15
	_player.volume_db = WIND_DB + linear_to_db(maxf(want.wind, 0.001))
	for name_of: String in LAYERS:
		_step_layer(name_of, float(want[name_of]) * (period_fade if name_of == "crickets" else 1.0), delta)
	if _thunder_in >= 0.0:
		_thunder_in -= delta
		if _thunder_in < 0.0:
			_thunder.stream = sound("thunder_far" if _thunder_far > 0.35 else "thunder_near")
			_thunder.volume_db = THUNDER_DB - _thunder_far * 8.0 - (6.0 if bool(place.indoors) else 0.0)
			_thunder.pitch_scale = _rng.randf_range(0.9, 1.1)
			_thunder.play()
	_chirp_timer -= delta
	if _chirp_timer <= 0.0:
		_call(want)


func _step_layer(name_of: String, want: float, delta: float) -> void:
	var level: float = now[name_of]
	if level == want:
		return
	level = move_toward(level, want, EASE * delta)
	now[name_of] = level
	var voice: AudioStreamPlayer = _loops[name_of]
	if level < 0.004:
		voice.stop()
		return
	voice.volume_db = float(LAYERS[name_of]) + linear_to_db(level)
	if not voice.playing:
		if voice.stream == null:
			voice.stream = sound(name_of)
		voice.play(_rng.randf() * voice.stream.get_length()) # o laço não começa sempre no mesmo ponto


## Um pássaro de dia, uma coruja de vez em quando à noite.
func _call(want: Dictionary) -> void:
	var birds: float = want.birds * period_fade
	var owls: float = levels(daylight).crickets * period_fade * float(place.close) * (1.0 - float(want.rain) * 0.9)
	if birds >= owls:
		_chirp_timer = _rng.randf_range(2.6, 8.0) / maxf(birds, 0.12)
		if birds > 0.05:
			_say(BIRDS[_rng.randi_range(0, BIRDS.size() - 1)], _rng.randf_range(0.88, 1.16), CALL_DB + linear_to_db(birds) - _rng.randf_range(0.0, 8.0))
	else:
		_chirp_timer = _rng.randf_range(25.0, 80.0)
		if owls > 0.3:
			_say("owl", _rng.randf_range(0.93, 1.05), CALL_DB + linear_to_db(owls) - _rng.randf_range(2.0, 9.0))


func _say(name_of: String, pitch: float, db: float) -> void:
	_chirp.stream = sound(name_of)
	_chirp.pitch_scale = pitch
	_chirp.volume_db = db
	_chirp.play()
