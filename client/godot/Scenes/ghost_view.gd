extends Node3D
## #783: o fantasma que o corpo do jogador vê. O motor diz quem é, em que célula e por quanto tempo, e só a quem o percebe; aqui só se desenha:
## a mesma figura que a pessoa tinha, translúcida, com o que o cliente já tem. Quem só ouve recebe o aviso e o som, sem figura.
## Com o motor pulando o tempo (#950) uma hora é uma fração de segundo: nem figura, nem aviso, nem som; ao fim do pulo vale o que ainda está lá.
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
var skipping: Callable = Callable() ## () -> o motor está pulando o tempo do jogador
var figure: Node3D = null
var body_id := -1 ## o corpo que o percebe
var npc_id := -1
var floor_level := 0
var _fade: Tween
var _now := {} ## a aparição em curso, como o motor a disse
var _held := false ## em curso, mas calada pelo pulo do tempo


func _init() -> void:
	set_process(false)


func receive(seen: Dictionary) -> void:
	if quiet():
		clear()
		if String(seen.get("how", "")) != "gone":
			_hold(seen)
		return
	match String(seen.get("how", "")):
		"saw":
			_show(seen)
			_now = seen
			noticed.emit(String(seen.get("text", "")), false)
		"heard":
			clear()
			noticed.emit(String(seen.get("text", "")), true)
		"gone":
			_leave()


func quiet() -> bool:
	return skipping.is_valid() and bool(skipping.call())


## Trocou de corpo: só fica o que é do corpo novo (o canal pode tê-lo dito antes da resposta da troca).
func keep_for(npc: int) -> void:
	if body_id != npc:
		clear()


func _hold(seen: Dictionary) -> void:
	_now = seen
	_held = true
	body_id = int(seen.get("body", -1))
	set_process(true)


func clear() -> void:
	_now = {}
	_held = false
	body_id = -1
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
	body_id = int(seen.get("body", -1))
	floor_level = int(seen.get("floor", 0))
	var cell := Vector2i(int(seen.get("x", 0)), int(seen.get("y", 0)))
	var dress: Dictionary = context.call() if context.is_valid() else {}
	figure = NpcFigure.create(self, npc_id, cell, -1, labels, WorldStore.with_face(WorldStore.look_of(seen.get("appearance")), Parse.observable(seen.get("observable"))), {})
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
		clear()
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
	var seen := _now
	if _held and not quiet():
		clear()
		receive(seen)
	elif not _held and figure != null and quiet(): # o pulo começou com ele na tela
		var leaving := npc_id < 0
		clear()
		if not leaving:
			_hold(seen)
	if figure != null and level.is_valid(): # a casa aberta mostra um andar por vez
		figure.visible = int(level.call()) == floor_level
