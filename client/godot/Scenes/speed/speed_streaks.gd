extends RefCounted
## #1163: o rastro de quem corre rápido demais para o olho comum (`blur` do observável). O corpo some e fica uma esteira pelo caminho que ele fez; quem
## joga e corre também (o mundo devagar) o vê inteiro. Sem ninguém assim, nenhum nó nem conta por quadro.

const Grid := preload("res://Scenes/grid.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")

const PIECES := 14
const LASTS_S := 0.35 ## segundos de mundo que a esteira dura
const STEP_U := 0.35
const TINT := Color(0.86, 0.9, 0.96, 0.75)

var parent: Node3D
var _runs: Dictionary = {} ## id -> {actor, node, points: [[posição, segundos]], on}
static var _material: StandardMaterial3D


func _init(where: Node3D) -> void:
	parent = where


func busy() -> bool:
	return not _runs.is_empty()


func observe(id: int, actor, on: bool) -> void:
	var run: Variant = _runs.get(id)
	if run == null:
		if not on or actor == null or actor.driven:
			return
		run = {"actor": actor, "node": _ribbon(), "points": [], "pieces": 0, "on": true}
		_runs[id] = run
	if run.actor != actor:
		forget(id)
		observe(id, actor, on)
		return
	run.on = on


func forget(id: int) -> void:
	var run: Variant = _runs.get(id)
	if run == null:
		return
	_runs.erase(id)
	run.node.queue_free()
	if is_instance_valid(run.actor):
		run.actor.blurred = false


func clear() -> void:
	for id in _runs.keys():
		forget(id)


func drawn(id: int) -> int:
	return _runs[id].pieces if _runs.has(id) else 0


## `now_s`: segundos do relógio do mundo.
func step(now_s: float) -> void:
	for id: int in _runs.keys():
		var run: Dictionary = _runs[id]
		if not is_instance_valid(run.actor):
			_runs.erase(id)
			run.node.queue_free()
			continue
		var actor = run.actor
		var seen: bool = NpcActor.world_share < 1.0
		var moving: bool = actor.is_moving()
		actor.blurred = run.on and moving and not seen
		var points: Array = run.points
		if run.on and moving and actor.is_visible_in_tree() and (points.is_empty() or points[-1][0].distance_to(actor.position) > STEP_U):
			points.append([actor.position, now_s])
			if points.size() > PIECES + 1:
				points.pop_front()
		while not points.is_empty() and (now_s - points[0][1] > LASTS_S or now_s < points[0][1]):
			points.pop_front()
		if points.is_empty() and not run.on:
			forget(id)
			continue
		_draw(run, points)


func _draw(run: Dictionary, points: Array) -> void:
	var mesh: ImmediateMesh = run.node.mesh
	mesh.clear_surfaces()
	run.pieces = maxi(0, points.size() - 1)
	if run.pieces == 0:
		return
	var tall: float = 0.95 * run.actor.scale.y
	mesh.surface_begin(Mesh.PRIMITIVE_TRIANGLES)
	for i in points.size() - 1: # três faixas de altura: some em cima e embaixo, cheia no meio
		var a := float(i) / (points.size() - 1)
		var b := float(i + 1) / (points.size() - 1)
		for band in 2:
			var low := 0.08 + 0.46 * band
			var high := low + 0.46
			var rows := [[points[i][0], a, low], [points[i + 1][0], b, low], [points[i + 1][0], b, high], [points[i][0], a, low], [points[i + 1][0], b, high], [points[i][0], a, high]]
			for row: Array in rows:
				var full: bool = is_equal_approx(row[2], 0.54)
				mesh.surface_set_color(Color(TINT, TINT.a * row[1] * row[1] if full else 0.0))
				var middle: float = 0.5 + (row[2] - 0.5) * (0.5 + 0.5 * row[1])
				mesh.surface_add_vertex(row[0] + Vector3(0, tall * middle, 0))
	mesh.surface_end()


func _ribbon() -> MeshInstance3D:
	if _material == null:
		_material = StandardMaterial3D.new()
		_material.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		_material.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		_material.cull_mode = BaseMaterial3D.CULL_DISABLED
		_material.vertex_color_use_as_albedo = true
	var node := MeshInstance3D.new()
	node.mesh = ImmediateMesh.new()
	node.material_override = _material
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(node)
	return node
