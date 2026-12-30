extends Node
## #1361: a rajada que chega depois de quem corre. Quando ele passa ao lado de alguém, essa pessoa recebe uma vez só o rumo, a força e o instante em que o ar chega
## (mais tarde quanto mais longe); saia, barra, manga, capa, cabelo e chapéu balançam na placa (`gust.gdshaderinc`), no relógio do mundo: com ele quase parado, mal
## começam, e reagem todos juntos quando o tempo volta. Em quem corre, o pano fica para trás e segue adiante na freada.
## O nó nasce na primeira passagem e some com a última rajada. O material do boneco não muda: só o que a placa usa enquanto a rajada dura.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Clock := preload("res://Scenes/speed/speed_clock.gd")
const PART := preload("res://shaders/speed/gust_part.gdshader")

const LAST_S := 1.4 ## o balanço inteiro
const AIR_MPS := 14.0 ## a velocidade com que o ar se espalha para os lados
const FIRST_S := 0.05
const MOST := 14 ## pessoas balançando ao mesmo tempo
const PER_FRAME := 2 ## vestir a rajada em alguém custa uma vez: reparte entre quadros
const FAR := 30.0 ## u da câmera: mais longe não se vê
const STRETCH := 0.6 ## u andadas entre uma busca e outra
const STRETCH_S := 0.012 ## s de corrida: muito depressa, o trecho de cada busca é maior (a busca olha o trecho inteiro)
const REST_S := 0.5

var now := 0.0 ## segundos de mundo, só destas rajadas
var swept: Dictionary = {} ## id do nó da pessoa -> {actor, way, at, parts}
var _waiting: Array = []
var _runners: Dictionary = {} ## id do nó de quem corre -> {actor, pull, from, parts}
var _still := 0.0
static var on := true ## só a medida pareada desliga
static var _made: Dictionary = {} ## o material de cada cor


## A cena das rajadas deste mundo; nasce na primeira vez.
static func of(world: Node) -> Node:
	var found := world.get_node_or_null("SpeedGusts")
	if found == null:
		found = load("res://Scenes/speed/speed_gusts.gd").new()
		found.name = "SpeedGusts"
		world.add_child(found)
	return found


## O mesmo balanço da placa: 0 antes de chegar, puxa, volta passando um pouco do lugar e descansa.
static func swing(t: float) -> float:
	if t <= 0.0 or t >= LAST_S:
		return 0.0
	return 2.0 * (1.0 - exp(-14.0 * t)) * exp(-3.2 * t) * cos(5.0 * t) * (1.0 - smoothstep(1.0, LAST_S, t))


static func reach_of(mps: float) -> float:
	return clampf(mps * 0.12, 1.2, 4.0)


static func force_of(mps: float, away: float) -> float:
	return clampf(mps / 26.0, 0.25, 1.4) * pow(clampf(1.0 - away / reach_of(mps), 0.0, 1.0), 0.8)


static func delay_of(away: float) -> float:
	return FIRST_S + away * Grid.cell_meters / AIR_MPS


## Um quadro de quem corre. `pull`: o rumo do pano dele, com a força (para trás na corrida, adiante na freada).
func run(actor, mps: float, on: bool, pull: Vector3) -> void:
	_still = 0.0
	var key: int = actor.get_instance_id()
	var mine: Variant = _runners.get(key)
	if mine == null:
		mine = {"actor": actor, "pull": Vector3.ZERO, "from": actor.position, "parts": [], "whole": null}
		_runners[key] = mine
	mine.last = now
	if not actor.blurred:
		_stream(mine, pull)
	var way: Vector3 = actor.position - mine.from
	way.y = 0.0
	if way.length() < maxf(STRETCH, mps * STRETCH_S):
		return
	if on and way.length() < 8.0:
		_pass(actor, mine.from, way, mps)
	mine.from = actor.position


func _pass(runner, from: Vector3, way: Vector3, mps: float) -> void:
	var length := way.length()
	var dir := way / length
	var reach := reach_of(mps)
	var people: Dictionary = get_parent().npc_nodes
	for id in people:
		var actor = people[id]
		if actor == runner:
			continue
		var to: Vector3 = actor.position - from
		if absf(to.x) > length + reach or absf(to.z) > length + reach or absf(to.y) > 1.5:
			continue
		var along := to.x * dir.x + to.z * dir.z
		if along < 0.0 or along >= length:
			continue
		var side := Vector3(dir.x * along - to.x, 0.0, dir.z * along - to.z) # da pessoa para o caminho
		var away := side.length()
		if away < reach and actor.get_parent() == runner.get_parent():
			_blow(actor, (dir + side / maxf(away, 0.1) * 0.25).normalized() * force_of(mps, away), now + delay_of(away))


## Uma rajada por pessoa: outra só a troca se a primeira já passou ou ainda nem chegou e é mais fraca (nada dá salto).
func _blow(actor, way: Vector3, at: float) -> void:
	var key: int = actor.get_instance_id()
	var before: Variant = swept.get(key)
	if before != null and (now - before.at > 0.0 and now - before.at < LAST_S * 0.8 or now <= before.at and before.way.length() >= way.length()):
		return
	if before == null and swept.size() >= MOST:
		return
	swept[key] = {"actor": actor, "way": way, "at": at if before == null else minf(at, maxf(before.at, now)), "parts": before.parts if before != null else [], "whole": before.whole if before != null else null}
	if not _waiting.has(key):
		_waiting.append(key)


func _process(delta: float) -> void:
	step(delta * Clock.rate())


func step(dt: float) -> void:
	now += dt
	RenderingServer.global_shader_parameter_set("gust_now", now)
	for i in mini(PER_FRAME, _waiting.size()):
		var key: int = _waiting.pop_front()
		var one: Variant = swept.get(key)
		if one != null and is_instance_valid(one.actor) and _seen(one.actor):
			if one.parts.is_empty():
				one.whole = whole_of(one.actor)
				one.parts = parts_of(one.actor)
				for part in one.parts:
					_dress(part)
			for part in one.parts:
				if part[1].w > 0.0:
					_say(part[0], "gust_pull", Vector4(0.0, 0.0, 0.0, part[1].w))
				_say(part[0], "gust", Vector4(one.way.x, one.way.z, one.at, one.actor.global_position.y))
	for key: int in swept.keys():
		var one: Dictionary = swept[key]
		if not is_instance_valid(one.actor):
			swept.erase(key)
		elif _changed(one) and not _waiting.has(key):
			_waiting.append(key)
		elif now - one.at >= LAST_S:
			swept.erase(key)
			_undress(one.parts)
			if _runners.has(key): # quem corre também a levou: veste-se de novo no próximo quadro
				_runners[key].parts = []
				_runners[key].pull = Vector3.ZERO
	for key: int in _runners.keys():
		var mine: Dictionary = _runners[key]
		if not is_instance_valid(mine.actor) or now - mine.last > REST_S:
			_runners.erase(key)
			_undress(mine.parts)
	_still += dt
	if swept.is_empty() and _still > REST_S:
		queue_free()


func _exit_tree() -> void:
	for one in swept.values() + _runners.values():
		_undress(one.parts)
	swept.clear()
	_runners.clear()
	if _made.size() > 256: # agora ninguém os veste
		_made.clear()


func _seen(actor) -> bool:
	if actor.far_lod or not actor.is_visible_in_tree():
		return false
	var camera := get_viewport().get_camera_3d()
	return camera == null or camera.global_position.distance_to(actor.global_position) < FAR


## O pano de quem corre: só as peças soltas, e só quando o vento dele muda.
func _stream(mine: Dictionary, pull: Vector3) -> void:
	if _changed(mine):
		mine.pull = Vector3.ZERO
	if (mine.pull as Vector3).distance_to(pull) < 0.03:
		return
	mine.pull = pull
	if mine.parts.is_empty():
		mine.whole = whole_of(mine.actor)
		mine.parts = parts_of(mine.actor).filter(func(part: Array) -> bool: return part[1].z > 0.0)
		for part in mine.parts:
			_dress(part)
	for part in mine.parts:
		if is_instance_valid(part[0]):
			_say(part[0], "gust_pull", Vector4(pull.x, pull.z, 0.10 * minf(pull.length(), 1.0), part[1].w))
			if part[1].w > 0.0:
				_say(part[0], "gust", Vector4(0.0, 0.0, -10.0, mine.actor.global_position.y))


func _say(node: GeometryInstance3D, what: String, value: Variant) -> void:
	RenderingServer.instance_geometry_set_shader_parameter(node.get_instance(), what, value)


func _dress(part: Array) -> void:
	if part[2] != null: # no corpo de pele e osso o próprio material já sabe da rajada
		RenderingServer.instance_geometry_set_material_override(part[0].get_instance(), part[2].get_rid())
		_say(part[0], "hold", part[1])


func _undress(parts: Array) -> void:
	for part in parts:
		if not is_instance_valid(part[0]):
			continue
		_say(part[0], "gust", Vector4.ZERO)
		_say(part[0], "gust_pull", Vector4.ZERO)
		if part[2] != null:
			var mine: Material = part[0].material_override
			RenderingServer.instance_geometry_set_material_override(part[0].get_instance(), mine.get_rid() if mine != null else RID())


## A malha única do corpo de pele e osso, quando é ele que se desenha; nulo enquanto quem se vê é o boneco de peças.
static func whole_of(actor) -> GeometryInstance3D:
	var skin: Variant = actor.get("skin")
	return skin.gust_mesh() if skin != null and skin.has_method("gust_mesh") else null


## O corpo que se desenha trocou (o novo acabou de ser montado, ou voltou o de peças)? Então o pano vestido já não é o que se vê: larga.
func _changed(one: Dictionary) -> bool:
	if one.parts.is_empty() or one.whole == whole_of(one.actor):
		return false
	_undress(one.parts)
	one.parts = []
	return true


## As peças do corpo que a rajada move: [nó, onde prende e até onde vai, o material dela com a rajada]. Um corpo de uma malha só (`gust_mesh`) entrega a dele.
static func parts_of(actor) -> Array:
	var whole := whole_of(actor)
	if whole != null:
		return [[whole, Vector4(0, 0, 1, (actor._head.global_position.y - actor.global_position.y) + 0.16 * actor.scale.y), null]]
	var out: Array = []
	for node: MeshInstance3D in actor.find_children("*", "MeshInstance3D", true, false):
		if node.mesh == null or node.material_overlay != null:
			continue
		var material: Material = node.material_override if node.material_override != null else node.mesh.surface_get_material(0) if node.mesh.get_surface_count() == 1 else null
		if not material is StandardMaterial3D or material.transparency != BaseMaterial3D.TRANSPARENCY_DISABLED or material.shading_mode == BaseMaterial3D.SHADING_MODE_UNSHADED \
				or material.albedo_texture != null or material.no_depth_test or material.next_pass != null:
			continue
		out.append([node, _hold_of(actor, node), twin(material)])
	return out


## Onde a peça prende, onde fica a ponta e até onde ela voa (u); zero nas que só acompanham o corpo.
static func _hold_of(actor, node: MeshInstance3D) -> Vector4:
	var box := node.mesh.get_aabb()
	var low := box.position.y
	var rig = actor._rig
	if node == actor._hair_mesh:
		var hangs := maxf(0.02 - low, 0.0)
		return Vector4(0.02, low, clampf(hangs * 0.75, 0.0, 0.2), 0.0) if hangs > 0.01 else Vector4.ZERO
	if node == actor._hat: # a aba levanta e o chapéu tomba um pouco
		return Vector4(0.06, box.end.y, 0.05, 0.0)
	if node == actor._coat_node:
		var pin := low + box.size.y * 0.42
		return Vector4(pin, low, 0.17, 0.0)
	if node.has_meta("cape"):
		return Vector4(0.0, low, 0.45 * absf(low), 0.0)
	if rig != null and node == rig._hem:
		return Vector4(0.0, low, clampf(absf(low) * 0.75, 0.08, 0.26), 0.0)
	if node == actor._beard:
		return Vector4(-0.08, low, 0.03, 0.0)
	if node.material_override == actor.sleeve_material() and node != actor._torso and node.get_parent() != actor._torso and box.size.y > box.size.x: # a manga
		return Vector4(box.end.y, low, 0.022, 0.0)
	return Vector4.ZERO


## O material da peça com a rajada: um por aparência, comum a todos.
static func twin(material: StandardMaterial3D) -> ShaderMaterial:
	var glow := material.emission if material.emission_enabled else Color.BLACK
	var key := hash([material.albedo_color, material.roughness, material.metallic, glow, material.emission_energy_multiplier, material.rim_enabled, material.rim, material.rim_tint, material.vertex_color_use_as_albedo])
	if not _made.has(key):
		var out := ShaderMaterial.new()
		out.shader = PART
		out.set_shader_parameter("tone", material.albedo_color)
		out.set_shader_parameter("glow", glow)
		out.set_shader_parameter("glow_energy", material.emission_energy_multiplier)
		out.set_shader_parameter("rough", material.roughness)
		out.set_shader_parameter("metal", material.metallic)
		out.set_shader_parameter("edge", material.rim if material.rim_enabled else 0.0)
		out.set_shader_parameter("edge_tint", material.rim_tint)
		out.set_shader_parameter("painted", 1.0 if material.vertex_color_use_as_albedo else 0.0)
		_made[key] = out
	return _made[key]

