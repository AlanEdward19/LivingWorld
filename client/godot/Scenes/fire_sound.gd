extends Node
## #869: o som do incêndio que o motor diz: o ronco grave das chamas grandes e os estalos da madeira, dos `MAX_FIRES` focos que mais se ouvem dali. O volume
## cai com a distância (o estalo morre antes do ronco) e com cada parede no caminho (o agudo passa menos). Sem fogo não há voz nem conta por quadro: as
## vozes nascem com o primeiro foco que se ouve e somem com o último.

const Ambience := preload("res://Scenes/ambience.gd")
const Grid := preload("res://Scenes/grid.gd")

const MAX_FIRES := 3
const LOOPS := {"roar": "fire_roar", "crackle": "fire_crackle"}
const FULL_DB := {"roar": -7.0, "crackle": -9.0}
const HALF_M := {"roar": 16.0, "crackle": 8.0} ## metros em que o volume cai à metade
const WALL := {"roar": 0.55, "crackle": 0.22} ## quanto passa por uma parede
const EVERY := 0.1 ## segundos entre duas contas
const EASE := 2.5 ## quanto do volume muda por segundo
const SILENT := 0.004

var store
var ear: Callable = Callable() ## -> {"at": Vector2 (células), "close": 0..1, "inside": prédio aberto em foco ou -1}
var muted: Callable = Callable()
var voices: Dictionary = {} ## foco -> {camada: AudioStreamPlayer}
var levels: Dictionary = {} ## foco -> {camada: nível de agora}
var _clock := 0.0


func _init() -> void:
	name = "FireSound"
	set_process(false)


func rebuild() -> void:
	if store != null and not store.fires.is_empty():
		set_process(true)
	elif voices.is_empty():
		set_process(false)


## O nível (0..1) de cada camada para um foco de força `heat` (0..1) a `metres` de quem ouve, com `walls` paredes no meio. Pura.
static func level_of(heat: float, metres: float, walls: int, close: float) -> Dictionary:
	var out := {}
	for layer: String in LOOPS:
		var force := pow(clampf(heat, 0.0, 1.0), 1.1) if layer == "roar" else clampf(0.35 + heat * 0.65, 0.0, 1.0) # o fogo pequeno já estala; o ronco vem com as chamas altas
		var fall := 1.0 / (1.0 + pow(maxf(metres, 0.0) / float(HALF_M[layer]), 2.0))
		out[layer] = force * fall * pow(float(WALL[layer]), walls) * clampf(close, 0.0, 1.0)
	return out


## Paredes entre quem ouve e o foco: a da casa em que se está (se não é a que queima) e a da que queima enquanto as chamas não saíram.
static func walls_between(fire: Dictionary, inside: int) -> int:
	var home := int(fire.building_id)
	if home >= 0 and home == inside:
		return 0
	return (1 if inside >= 0 else 0) + (1 if home >= 0 and int(fire.heat) < 300 else 0)


func _process(delta: float) -> void:
	_clock += delta
	if _clock < EVERY:
		return
	var passed := _clock
	_clock = 0.0
	var want := _wanted()
	for id in want:
		if not voices.has(id):
			_open(id)
	for id in voices.keys():
		var loud := false
		for layer: String in LOOPS:
			var level := move_toward(float(levels[id][layer]), float(want.get(id, {}).get(layer, 0.0)), EASE * passed)
			levels[id][layer] = level
			loud = loud or level > SILENT
			(voices[id][layer] as AudioStreamPlayer).volume_db = float(FULL_DB[layer]) + linear_to_db(maxf(level, 0.0001))
		if not loud and not want.has(id):
			_shut(id)
	if voices.is_empty() and (store == null or store.fires.is_empty()):
		set_process(false)


## Os focos que se ouvem, do mais alto ao mais baixo, até o teto. As vozes que ainda somem contam: nunca há mais que `MAX_FIRES` focos tocando.
func _wanted() -> Dictionary:
	if store == null or not ear.is_valid() or (muted.is_valid() and bool(muted.call())):
		return {}
	var here: Dictionary = ear.call()
	if here.is_empty():
		return {}
	var heard: Array = []
	for fire in store.fires.values():
		var rect := Rect2(fire.rect)
		var near: Vector2 = Vector2(here.at).clamp(rect.position, rect.end)
		var level := level_of(float(fire.heat) / 1000.0, near.distance_to(here.at) * Grid.cell_meters, walls_between(fire, int(here.inside)), float(here.close))
		var loud: float = level.roar + level.crackle
		if loud > SILENT * 4.0:
			heard.append([loud, int(fire.id), level])
	heard.sort_custom(func(a, b): return a[0] > b[0] if a[0] != b[0] else a[1] < b[1])
	var out := {}
	var room := MAX_FIRES
	for id in voices: # quem está saindo ocupa a vaga até calar
		if not heard.slice(0, MAX_FIRES).any(func(h): return h[1] == id):
			room -= 1
	for h in heard.slice(0, MAX_FIRES):
		if voices.has(h[1]) or out.size() < room:
			out[h[1]] = h[2]
	return out


func _open(id: int) -> void:
	voices[id] = {}
	levels[id] = {}
	for layer: String in LOOPS:
		var voice := AudioStreamPlayer.new()
		voice.stream = Ambience.sound(LOOPS[layer])
		voice.volume_db = Ambience.MUTED_DB
		voice.bus = "SFX" if AudioServer.get_bus_index("SFX") >= 0 else "Master" # o volume dos efeitos, nas opções
		voice.pitch_scale = 0.94 + float(hash([id, layer]) & 0xff) / 256.0 * 0.12 # dois focos não soam como um só
		add_child(voice)
		voice.play(float(hash([layer, id]) & 0xff) / 256.0 * voice.stream.get_length())
		voices[id][layer] = voice
		levels[id][layer] = 0.0


func _shut(id: int) -> void:
	for voice: AudioStreamPlayer in voices[id].values():
		voice.stop()
		voice.queue_free()
	voices.erase(id)
	levels.erase(id)


## O jogo vai fechar: cala já.
func hush() -> void:
	set_process(false)
	for id in voices.keys():
		_shut(id)
