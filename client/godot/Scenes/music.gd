extends Node
## #540: a música do jogo (três faixas próprias, `tools/make_audio_music.gd`): uma por vez, escolhida pelo que o mundo mostra quando ela
## começa (chuva ou neve, noite, dia), até o fim, e depois um silêncio em que só o ambiente fala. Nunca troca no meio: com o tempo do
## mundo acelerado o dia vira noite em segundos. Barramento `Music`, com controle próprio nas Opções; M silencia junto com o resto.
## O arquivo é lido fora do fio do desenho (`load_threaded`), só na hora de tocar.

const BUS := "Music"
const FOLDER := "res://audio/"
const TRACKS: Array[String] = ["music_day", "music_night", "music_rain"]
const FIRST_WAIT := 5.0
const PAUSE_MIN := 35.0
const PAUSE_MAX := 95.0
const VOLUME_DB := -9.0

var track := "" ## a que toca agora ("" no silêncio)
var night := false
var falling := false ## cai chuva ou neve
var muted := false
var _wait := FIRST_WAIT
var _loading := ""
var _player: AudioStreamPlayer
var _rng := RandomNumberGenerator.new() ## só o tamanho do silêncio (apresentação)


## O barramento da música (criado uma vez; o volume é das Opções, `game_settings.apply`).
static func ensure_bus() -> int:
	var index := AudioServer.get_bus_index(BUS)
	if index < 0:
		AudioServer.add_bus()
		index = AudioServer.bus_count - 1
		AudioServer.set_bus_name(index, BUS)
		AudioServer.set_bus_send(index, "Master")
	return index


## A faixa que combina com o mundo de agora.
static func pick(is_night: bool, is_falling: bool) -> String:
	return "music_rain" if is_falling else ("music_night" if is_night else "music_day")


func _ready() -> void:
	_rng.randomize()
	ensure_bus()
	_player = AudioStreamPlayer.new()
	_player.bus = BUS
	_player.volume_db = VOLUME_DB
	_player.finished.connect(_rest)
	add_child(_player)


func set_muted(value: bool) -> void:
	muted = value
	if _player != null:
		_player.stream_paused = value


func hush() -> void:
	set_process(false)
	_player.stop()


func _rest() -> void:
	track = ""
	_player.stream = null # a faixa sai da memória no silêncio
	_wait = _rng.randf_range(PAUSE_MIN, PAUSE_MAX)


func _process(delta: float) -> void:
	if muted or track != "":
		return
	if _loading != "":
		match ResourceLoader.load_threaded_get_status(_loading):
			ResourceLoader.THREAD_LOAD_LOADED:
				_player.stream = ResourceLoader.load_threaded_get(_loading)
				track = _loading.get_file().get_basename()
				_loading = ""
				_player.play()
			ResourceLoader.THREAD_LOAD_FAILED, ResourceLoader.THREAD_LOAD_INVALID_RESOURCE:
				_loading = ""
				_wait = PAUSE_MAX
		return
	_wait -= delta
	if _wait <= 0.0:
		_loading = FOLDER + pick(night, falling) + ".res"
		ResourceLoader.load_threaded_request(_loading)


func _exit_tree() -> void:
	if _loading != "": # a leitura pedida precisa ser recolhida antes de o jogo fechar
		ResourceLoader.load_threaded_get(_loading)
		_loading = ""
