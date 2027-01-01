extends Node
## #1453: a troca de mundo sem tela de espera. O App de onde se saiu continua à vista, a correr no tempo, enquanto o de lá é montado escondido no mesmo
## lugar; pronto, o de cá para na hora de lá, a última imagem dele se dissolve sobre o novo, e ele sai aos poucos, já fora da vista. Vive no Boot só
## durante a troca. Só apresentação: o motor já está do outro lado.

const Dismantle := preload("res://Scenes/multiverse/dismantle.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Grid := preload("res://Scenes/grid.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const SLICE_MS := 3 ## por quadro, com quem joga já no mundo novo
const RISE_S := 1.1
const RISE_REACH := 45.0 ## só o que está perto o bastante para se ver nascer
const RISE_MOST := 16

var old
var next
var passage
var _wanted := {} ## o que o mundo novo já quer mostrar -> se é para mostrar


func _init(p_old, p_passage) -> void:
	name = "TwoWorlds"
	process_priority = 1000 # depois de todos: ninguém mostra nada antes da hora
	old = p_old
	passage = p_passage


## O App antigo deixa de falar com o servidor e de ouvir quem joga; só o desenho dele segue.
func leave() -> void:
	old.popup_hold.release()
	old.api.close_player_channel()
	_run(Node.PROCESS_MODE_ALWAYS)
	old.process_mode = Node.PROCESS_MODE_DISABLED


## O desenho do mundo de cá, que ainda se vê, segue ou para com o resto dele.
func _run(mode: Node.ProcessMode) -> void:
	for part in [old.world_view, old.day_cycle, old.sky_life, old.rig, old.multiverse.rewind]:
		if part != null:
			part.process_mode = mode


## O App novo nasce sem aparecer. Chamado antes de ele entrar na árvore.
func veil(p_next) -> void:
	next = p_next
	next.child_entered_tree.connect(_hide)


func _hide(node: Node) -> void:
	if node is Node3D or node is CanvasLayer:
		_wanted[node] = node.visible
		node.visible = false
	else: # um nó sem desenho próprio pode trazer a tela dele: o aviso de um portal
		for part in node.get_children():
			_hide(part)


func _process(_delta: float) -> void:
	if next == null or not is_instance_valid(next) or not is_instance_valid(old):
		return
	for node in _wanted:
		if is_instance_valid(node) and node.visible:
			_wanted[node] = true
			node.visible = false
	var eye: Camera3D = old.rig.camera
	if eye.is_inside_tree() and not eye.current: # a câmera do mundo novo se faz valer ao nascer
		eye.make_current()
	var rewind = old.multiverse.rewind
	if rewind != null and rewind.there.is_empty() and next.store != null and not next.store.climate.is_empty():
		rewind.there = {"climate": next.store.climate, "weather": Season.weather_of(next.store.climate)}


## O mundo de cá para, e o de lá toma o lugar dele. Volta com o novo à vista, por baixo da imagem do antigo.
func turn() -> void:
	var rewind = old.multiverse.rewind
	if rewind != null and next.day_cycle != null:
		await rewind.settle(next.day_cycle.hour)
	await passage.hold_still()
	var from := {"yaw": old.rig.yaw, "built": old.store.buildings.duplicate(), "same": old.store.kind == next.store.kind}
	next.child_entered_tree.disconnect(_hide)
	set_process(false)
	_run(Node.PROCESS_MODE_INHERIT)
	for part in old.get_children():
		if part is WorldEnvironment:
			part.free() # o primeiro da árvore é o que vale: o do mundo novo só entra quando este sai
		elif part is Node3D or part is CanvasLayer:
			part.visible = false
	for node in _wanted:
		if is_instance_valid(node):
			node.visible = _wanted[node]
	_wanted = {}
	if rewind != null:
		rewind.hush(false)
	next.rig.camera.make_current()
	if next.player_hud != null and next.player_hud.is_active:
		next.rig.yaw = next.behind_body_yaw(from.yaw)
		next.rig.view_yaw = next.rig.yaw
	if from.same:
		_rise(from.built)


## O que aqui já existe e lá ainda não se ergue à vista.
func _rise(before: Dictionary) -> void:
	var buildings = next.world_view.buildings
	var eye: Vector3 = next.rig.target
	var fresh: Array = next.store.buildings.keys().filter(func(id): return not before.has(id) and buildings.nodes.has(id) and buildings.batches.has(id) and buildings.nodes[id].position.distance_to(eye) < RISE_REACH * Grid.CELL)
	fresh.sort_custom(func(a, b): return buildings.nodes[a].position.distance_squared_to(eye) < buildings.nodes[b].position.distance_squared_to(eye))
	for id in fresh.slice(0, RISE_MOST):
		var node: Node3D = buildings.nodes[id]
		buildings.batches.set_mode(id, true, false, true)
		node.scale.y = 0.001
		var up := node.create_tween()
		up.tween_property(node, "scale:y", 1.0, RISE_S).set_trans(Tween.TRANS_CUBIC).set_ease(Tween.EASE_OUT)
		up.tween_callback(func(): if is_instance_valid(buildings): buildings.batches.set_mode(id, false, false, true))


## O mundo antigo sai aos poucos, fora da vista. O que ele guarda em comum com todos (o tempo parado, o céu da fenda) é do novo e fica como está.
func dismiss() -> void:
	var frozen: bool = NpcActor.frozen
	var omen: Vector4 = NpcActor.sky_omen
	await Dismantle.run(old, SLICE_MS)
	NpcActor.frozen = frozen
	NpcActor.sky_omen = omen
	if is_instance_valid(next) and next.day_cycle != null:
		next.day_cycle.hold(next.day_cycle.held_hour) # a sombra das nuvens e a luz molhada, ditas de novo
	queue_free()
