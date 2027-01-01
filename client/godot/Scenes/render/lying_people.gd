extends RefCounted
## #1188: o corpo de quem morreu, no chão onde o motor o tem (`livingState.lying`), até o motor dizer que alguém o levou. Quem morre à vista cai da
## pose em que estava (`loose_body.gd`) e descansa; quem já estava caído quando a vista abriu aparece assentado. Assentado, o corpo sai do quadro: nada
## roda por ele, e de longe a placa o pula (`SEEN_M`). Quem morreu dentro de casa é do interior dela. Só nasce com o primeiro corpo.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Body := preload("res://Scenes/loose/loose_body.gd")
const Prop := preload("res://Scenes/loose/loose_prop.gd")
const BurialSights := preload("res://Scenes/render/burial_sights.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")

const SEEN_M := 90.0
const PUSH_U := 1.6 ## u/s: o tranco no rumo da queda (de quem o matou para ele)
const SETTLE_STEPS := 6 ## passos por quadro de quem se assenta fora da vista
const MOST_S := 4.0 ## um corpo preso num canto não treme para sempre
const REACH_U := 1.6

var layer: Node3D ## onde os corpos ficam
var ground_of := Callable() ## (Vector3) -> altura do chão
var solids_of := Callable() ## (Vector3, alcance) -> Array[AABB]
var bodies: Dictionary = {} ## id -> {actor, body, root, hidden, t}
var _moving: Array = [] ## ids que ainda caem


var sights = null ## #1461: `BurialSights`: quem já foi levado do chão; null até o primeiro
var bearer_of := Callable()


func busy() -> bool:
	return not _moving.is_empty() or sights != null and sights.busy()


## O boneco de quem acaba de morrer (já fora da lista dos vivos): cai daqui.
func take(id: int, info: Dictionary, actor, loose = null) -> void:
	forget(id)
	actor.walk = null
	_lay(id, info, actor, loose, not (actor.far_lod or actor.bubble) and actor.is_visible_in_tree())


## A lista do motor mudou: quem saiu dela some, quem entrou sem boneco nasce caído. `alive` = os bonecos da rua (o do jogador fica com ele).
func sync(lying: Dictionary, alive: Dictionary, labels) -> void:
	for id in bodies.keys():
		if not lying.has(id) or lying[id].stage != "":
			forget(id)
	if sights != null:
		for id in sights.sights.keys():
			if not lying.has(id) or lying[id].stage == "":
				sights.forget(id)
	for id in lying:
		var info: Dictionary = lying[id]
		if info.stage != "":
			if sights == null:
				sights = BurialSights.new()
				sights.layer = layer
				sights.ground_of = _ground
				sights.bearer_of = bearer_of
			sights.show(id, info)
			continue
		if bodies.has(id) or alive.has(id) or int(info.building) >= 0:
			continue
		var actor := NpcActor.new()
		layer.add_child(actor)
		actor.setup(id, Vector2i(info.at.floor()), -1, labels, info.look)
		actor.apply_observable(info.obs)
		if info.obs.get("outfit") != null:
			actor.apply_outfit(info.obs.outfit)
		actor.place(_root(info))
		if info.way != Vector2.ZERO:
			actor.rotation.y = atan2(-info.way.x, -info.way.y) # de frente para quem o derrubou
		_lay(id, info, actor, null, false)


func forget(id: int) -> void:
	var state: Variant = bodies.get(id)
	if state == null:
		return
	bodies.erase(id)
	_moving.erase(id)
	for prop in state.props:
		prop.back()
	if is_instance_valid(state.actor):
		state.actor.loose = null
		state.actor.queue_free()


func clear() -> void:
	for id in bodies.keys():
		forget(id)
	if sights != null:
		sights.clear()


func _root(info: Dictionary) -> Vector3:
	var at := Vector3(info.at.x * Grid.CELL, 0.0, info.at.y * Grid.CELL)
	at.y = _ground(at)
	return at


func _ground(at: Vector3) -> float:
	return ground_of.call(at) if ground_of.is_valid() else Grid.lift_at(at.x, at.z)


func _lay(id: int, info: Dictionary, actor, loose, seen: bool) -> void:
	actor.set_bubble(false)
	actor.set_far(false)
	actor.set_detail(true)
	actor.set_thought("")
	actor.set_label("") # quem morreu não faz nada: a etiqueta é só o nome, sem o que ele fazia (nem "À toa")
	var root := _root(info)
	if not seen:
		actor.position = root
	var body = loose
	if body == null:
		body = Body.new(actor)
		if info.way != Vector2.ZERO:
			body.kick(Vector3(info.way.x, 0.0, info.way.y), PUSH_U)
		else:
			body.kick(actor.global_basis.z.normalized() * -1.0, PUSH_U * 0.5) # sem ninguém a derrubá-lo, as pernas cedem e ele cai de costas
	body.ground_of = _ground
	body.out = true
	body.guard = 0.0
	body.resting = false
	if solids_of.is_valid():
		body.solids.assign(solids_of.call(root, REACH_U))
	actor.loose = body
	actor.visible = seen
	actor.shut_eyes()
	bodies[id] = {"actor": actor, "body": body, "root": root, "hidden": not seen, "from": actor.position, "t": 0.0, "props": _drop(actor, loose, info.way)}
	_moving.append(id)


## #1188: a mão de quem morre se abre: a ferramenta e a carga caem ao lado dele e ficam até o levarem.
func _drop(actor, loose, way: Vector2) -> Array:
	var out: Array = []
	if loose != null: # já caía: a peça, guardada durante a queda, sai de onde a mão está agora
		loose.draw()
	for piece in [actor._tool, actor._held, actor._load]:
		if piece != null and piece.visible:
			out.append(Prop.new(piece, layer, Vector3(way.x, 0.0, way.y), PUSH_U * 0.5))
	return out


func step(dt: float) -> void:
	if sights != null and sights.busy():
		sights.step()
	for id in _moving.duplicate():
		var state: Dictionary = bodies[id]
		var body = state.body
		var turns := SETTLE_STEPS if state.hidden else 1
		var slice := 1.0 / 60.0 if state.hidden else dt
		for turn in turns:
			state.t += slice
			state.actor.position = state.from.lerp(state.root, minf(state.t / 0.4, 1.0))
			body.fall(slice, state.actor.position, 0.0, false, Grid.units(Body.GRAVITY_M))
			for prop in state.props:
				prop.step(slice, Grid.units(Body.GRAVITY_M), body.ground_of, body.solids)
		if body.resting and state.props.all(func(prop) -> bool: return prop.resting) or state.t >= MOST_S:
			_moving.erase(id)
			_rest(state)
		if not state.hidden:
			body.draw()


## #1188: um assentado por quadro confere o tamanho na tela: a malha do corpo segue a câmera que chega perto.
func look() -> void:
	if _turns.is_empty():
		_turns = bodies.keys()
	_check(_turns.pop_back())
	for skin in PersonSkin._near_ones.keys(): # quem pede a malha cheia é medido sempre: senão, entre muitos caídos, perderia a vaga à espera da vez
		if is_instance_valid(skin) and bodies.has(skin.a.npc_id) and bodies[skin.a.npc_id].actor == skin.a:
			_check(skin.a.npc_id)


func _check(id: Variant) -> void:
	var state: Variant = bodies.get(id)
	if state != null and not state.hidden and state.actor.skin != null:
		state.actor.skin.check()


var _turns: Array = [] ## quem ainda não teve a vez nesta volta


func _rest(state: Dictionary) -> void:
	state.body.draw()
	state.actor.visible = true
	state.hidden = false
	state.actor.seen_u = Grid.units(SEEN_M)
	var seen: Array = state.actor.find_children("*", "GeometryInstance3D", true, false)
	for prop in state.props:
		seen.append_array([prop.node] + prop.node.get_children())
	for node in seen.filter(func(n: Node) -> bool: return n is GeometryInstance3D):
		node.visibility_range_end = Grid.units(SEEN_M)
