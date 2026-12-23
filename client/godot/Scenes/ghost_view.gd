extends Node3D
## #783: o fantasma que o corpo do jogador vê. O motor diz quem é, em que célula e por quanto tempo, e só a quem o percebe; aqui só se desenha:
## a mesma figura que a pessoa tinha, translúcida, com o que o cliente já tem. Quem só ouve recebe o aviso e o som, sem figura.
## Não é gente do mundo: não entra na lista de vizinhos, então não barra passo nem recebe clique. Sem fantasma não há nó nem custo.

signal noticed(text: String, heard: bool)

const NpcFigure := preload("res://Scenes/npc_figure.gd")
const Grid := preload("res://Scenes/grid.gd")
const Parse := preload("res://Store/observable_parse.gd")
const WorldStore := preload("res://Store/world_store.gd")
const VEIL := 0.55 ## `GeometryInstance3D.transparency` por instância, como a parede que some: sem material novo
const FADE_S := 1.2

var labels
var context: Callable = Callable() ## () -> o dado que veste as figuras do mundo (`figure_context`)
var viewer: Callable = Callable() ## () -> Vector3 do corpo, para onde o fantasma olha
var level: Callable = Callable() ## () -> andar mostrado agora
var figure: Node3D = null
var npc_id := -1
var floor_level := 0
var _fade: Tween


func _init() -> void:
	set_process(false)


func receive(seen: Dictionary) -> void:
	match String(seen.get("how", "")):
		"saw":
			_show(seen)
			noticed.emit(String(seen.get("text", "")), false)
		"heard":
			clear()
			noticed.emit(String(seen.get("text", "")), true)
		"gone":
			_leave()


func clear() -> void:
	if _fade != null:
		_fade.kill()
		_fade = null
	if figure != null:
		remove_child(figure)
		figure.queue_free()
	figure = null
	npc_id = -1
	set_process(false)


func _show(seen: Dictionary) -> void:
	clear()
	npc_id = int(seen.get("npcId", -1))
	floor_level = int(seen.get("floor", 0))
	var cell := Vector2i(int(seen.get("x", 0)), int(seen.get("y", 0)))
	var dress: Dictionary = context.call() if context.is_valid() else {}
	figure = NpcFigure.create(self, npc_id, cell, -1, labels, WorldStore.look_of(seen.get("appearance")), {})
	if seen.get("observable") is Dictionary:
		var obs := Parse.observable(seen.observable)
		figure.apply_observable(obs, dress.get("catalog"))
		figure.set_display_name(String(obs.get("name", "")))
	figure.set_detail(true)
	figure.enable_bed(false)
	figure.position = Grid.to_world(cell, floor_level * Grid.floor_height())
	var toward: Vector3 = viewer.call() - figure.position if viewer.is_valid() else Vector3.ZERO
	if Vector2(toward.x, toward.z).length() > 0.01:
		figure.rest_yaw = atan2(toward.x, toward.z)
		figure.rotation.y = figure.rest_yaw
	for part in figure.find_children("*", "GeometryInstance3D", true, false):
		(part as GeometryInstance3D).cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	_veil(1.0)
	_to(VEIL)
	set_process(true)


func _leave() -> void:
	if figure == null:
		return
	npc_id = -1
	_to(1.0)
	if _fade != null:
		_fade.tween_callback(clear)
	else:
		clear()


func _to(value: float) -> void:
	if _fade != null:
		_fade.kill()
		_fade = null
	if not is_inside_tree():
		_veil(value)
		return
	_fade = create_tween()
	_fade.tween_method(_veil, _veiled, value, FADE_S)


var _veiled := 1.0


func _veil(value: float) -> void:
	_veiled = value
	if figure == null:
		return
	for part in figure.find_children("*", "GeometryInstance3D", true, false):
		(part as GeometryInstance3D).transparency = value


func _process(_delta: float) -> void:
	if figure != null and level.is_valid(): # a casa aberta mostra um andar por vez
		figure.visible = int(level.call()) == floor_level
