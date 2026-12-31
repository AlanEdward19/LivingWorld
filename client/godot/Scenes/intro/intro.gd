extends CanvasLayer
## #1374: a introdução de cinema por cima do menu, que se monta e procura o mundo embaixo dela: a abertura não espera. Qualquer tecla,
## clique ou botão do controle a encerra. Inteira na primeira vez; depois, só o fim (a porta e a logo). O filme é `intro_film.gd`.

signal finished()

const Film := preload("res://Scenes/intro/intro_film.gd")
const Music := preload("res://Scenes/music.gd")
const UserDir := preload("res://Contract/user_dir.gd")
const MEMORY := "intro.cfg" ## guarda que a inteira já passou, ao lado de settings.cfg
const TRACK := "res://audio/intro.res"
const VOLUME_DB := -5.0
const OUT := 0.45 ## a introdução some neste tempo, no fim ou no pulo
const SLOWEST := 0.1 ## um quadro lento não come um pedaço do filme
const HINT_AT := 1.2

var film := Film.new()
var short := false ## da segunda vez em diante
var memory_path := ""
var leaving := false
var _hint: Label
var _player: AudioStreamPlayer
var _old_msaa: Viewport.MSAA


## Toca no jogo de verdade: nem nas execuções de desenvolvimento (`--steps`, que não passam por aqui) nem sem janela.
static func wanted() -> bool:
	return DisplayServer.get_name() != "headless"


func _init() -> void:
	layer = 100


func _ready() -> void:
	if memory_path == "":
		memory_path = UserDir.file(MEMORY)
	var memory := ConfigFile.new()
	short = memory.load(memory_path) == OK and bool(memory.get_value("intro", "seen", false))
	_old_msaa = get_viewport().msaa_2d
	if RenderingServer.get_current_rendering_method() != "gl_compatibility": # lá não existe, e o motor reclama
		get_viewport().msaa_2d = Viewport.MSAA_4X # as portas são curvas grandes
	add_child(film)
	film.mouse_filter = Control.MOUSE_FILTER_STOP # o menu embaixo não acende com o mouse
	film.at = Film.DOOR if short else 0.0
	_hint = Label.new()
	_hint.text = "Qualquer tecla pula"
	_hint.modulate.a = 0.0
	_hint.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT, Control.PRESET_MODE_MINSIZE, 22)
	film.add_child(_hint)
	_player = AudioStreamPlayer.new()
	Music.ensure_bus()
	_player.bus = Music.BUS
	_player.volume_db = VOLUME_DB
	add_child(_player)
	ResourceLoader.load_threaded_request(TRACK)


func _process(delta: float) -> void:
	_music()
	if leaving:
		return
	film.at += minf(delta, SLOWEST)
	_hint.modulate.a = 0.0 if short else 0.6 * smoothstep(HINT_AT, HINT_AT + 0.6, film.at) * (1.0 - smoothstep(Film.DOOR - 1.0, Film.DOOR, film.at))
	if film.at >= Film.LENGTH:
		leave()


## A música entra quando acaba de ser lida, no ponto em que o filme está.
func _music() -> void:
	if _player.stream != null or leaving or ResourceLoader.load_threaded_get_status(TRACK) != ResourceLoader.THREAD_LOAD_LOADED:
		return
	_player.stream = ResourceLoader.load_threaded_get(TRACK)
	_player.play(film.at)


func _input(event: InputEvent) -> void:
	var pressed: bool = (event is InputEventKey and event.pressed and not event.echo) or (event is InputEventMouseButton and event.pressed) \
			or (event is InputEventJoypadButton and event.pressed) or (event is InputEventScreenTouch and event.pressed)
	if pressed:
		get_viewport().set_input_as_handled() # nem o aperto que pula nem o segundo, no sumiço, escolhem algo no menu
		leave()


## Fim ou pulo: some por cima do título já montado.
func leave() -> void:
	if leaving:
		return
	leaving = true
	var memory := ConfigFile.new()
	memory.set_value("intro", "seen", true)
	memory.save(memory_path)
	var tween := create_tween().set_parallel()
	tween.tween_property(film, "modulate:a", 0.0, OUT)
	tween.tween_callback(func(): set_process_input(false); film.hide()).set_delay(OUT) # o menu já responde; só a música termina
	tween.tween_property(_player, "volume_db", -50.0, OUT * 2.0)
	tween.chain().tween_callback(func(): finished.emit(); queue_free())


func _exit_tree() -> void:
	get_viewport().msaa_2d = _old_msaa
	if _player.stream == null: # a leitura pedida precisa ser recolhida antes de o jogo fechar
		ResourceLoader.load_threaded_get(TRACK)
	_player.stop() # fechar com a música tocando deixava a faixa presa
