extends "res://tests/test_base.gd"
## #1188: o que a pessoa segura está na mão dela. Mede o desenho: do meio da palma ao cabo (ou à alça) da peça, em cada ferramenta × corpo ×
## instante do gesto; e nenhuma ponta da peça dentro da cabeça ou do tronco. O corpo novo passa pela mesma medida em `test_people_grips_1188.gd`.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const Grid := preload("res://Scenes/grid.gd")
const TOOLS := ["hoe", "axe", "pick", "rod", "peel", "spear", "staff", "scale", "needle", "hammer"]
const TWO := ["hoe", "axe", "pick", "rod", "peel"] ## cabo comprido: as duas mãos
const NEAR_M := 0.03
const BODIES := {
	"alto": {"age": 34, "sex": "Male", "height_cm": 200}, "baixo": {"age": 29, "sex": "Female", "height_cm": 148},
	"gordo": {"age": 45, "sex": "Male", "height_cm": 172, "person": {"body": {"fat": 1.0, "fat_belly": 1.0}}},
	"forte": {"age": 30, "sex": "Male", "height_cm": 180, "person": {"body": {"muscle_arms": 1.0, "muscle_trunk": 1.0, "frame": 1.0}}},
	"criança": {"age": 9, "sex": "Female", "stage": "Child", "height_cm": 130}, "idoso": {"age": 80, "sex": "Male", "stage": "Elder", "height_cm": 165},
	"outra proporção": {"age": 50, "sex": "Male", "height_cm": 135, "person": {"species": {"head": 1.22, "leg": 0.84, "girth": 1.42}}},
	"canhoto": {"age": 30, "sex": "Male", "height_cm": 175, "person": {"left_handed": true}},
	"sem a mão direita": {"age": 40, "sex": "Male", "height_cm": 175, "person": {"missing": [{"limb": "arm", "side": "R", "level": 1.4}]}},
}


func _actor(body: Dictionary, kind: String, new_skin: bool, extra: Dictionary = {}) -> NpcActor:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1003, Vector2i.ZERO, 2, null, {})
	var seen := {"stage": "Adult", "profession_id": 1, "profession_name": ""}
	seen.merge(body, true)
	seen.merge(extra, true)
	seen.erase("person")
	actor.apply_observable(seen)
	actor.look = actor.look.duplicate()
	actor.look["person"] = body.get("person", {})
	if kind != "":
		actor._set_tool_kind(kind)
	actor.set_detail(true)
	if new_skin:
		_dress(actor)
	return actor


func _dress(_actor: NpcActor) -> void: # o corpo novo (`test_people_grips_1188.gd`)
	pass


## Sem câmera por perto o corpo novo ainda não foi montado: aí se mede o boneco, que é quem faz a pose.
static func new_body(actor: NpcActor) -> bool:
	return actor.skin != null and actor.skin.fig != null


## O meio da palma `i` (0 = o lado −x do corpo, a direita dele) no mundo.
static func palm(actor: NpcActor, i: int) -> Vector3:
	if new_body(actor):
		return actor.skin.global_transform * actor.skin.palm(i)
	return actor._rig._hands[i].global_transform * Vector3(0, -0.04, 0)


## A menor distância (m) de `at` ao eixo comprido de alguma parte de `prop` (caixa ou cilindro).
static func gap(prop: Node3D, at: Vector3) -> float:
	var best := INF
	var parts: Array = prop.get_children() if prop.get_child_count() > 0 else [prop]
	for part: MeshInstance3D in parts:
		var box := part.mesh.get_aabb()
		var axis := box.get_longest_axis_index()
		var half := Vector3.ZERO
		half[axis] = box.size[axis] * 0.5
		var a := part.global_transform * (box.get_center() - half)
		var b := part.global_transform * (box.get_center() + half)
		best = minf(best, Geometry3D.get_closest_point_to_segment(at, a, b).distance_to(at))
	return best * Grid.cell_meters


## Quanto (m) a peça entra na cabeça ou no tronco (elipsoides por dentro da malha).
static func inside(actor: NpcActor, prop: Node3D) -> float:
	var worst := 0.0
	var solids: Array = []
	if new_body(actor):
		solids = actor.skin.solids()
	else:
		solids = [Transform3D(actor._head.global_basis * Basis.from_scale(Vector3(0.11, 0.13, 0.11)), actor._head.global_position),
			Transform3D(actor._torso.global_basis * Basis.from_scale(actor._torso.mesh.get_aabb().size * Vector3(0.42, 0.46, 0.42)), actor._torso.global_transform * actor._torso.mesh.get_aabb().get_center())]
	for part: MeshInstance3D in prop.get_children() if prop.get_child_count() > 0 else [prop]:
		for p in part.mesh.get_faces():
			for solid: Transform3D in solids:
				var q: Vector3 = solid.affine_inverse() * (part.global_transform * p)
				if q.length() < 1.0:
					worst = maxf(worst, (1.0 - q.length()) * solid.basis.get_scale().z * Grid.cell_meters)
	return worst


func _measure(new_skin: bool) -> void:
	for body: String in BODIES:
		for kind: String in TOOLS:
			var actor := _actor(BODIES[body], kind, new_skin)
			var one_hand := body.begins_with("sem")
			var far := [0.0, 0.0]
			var deep := 0.0
			var shown := 0
			for step in 60:
				actor.advance(0.05)
				if new_body(actor):
					actor.skin.follow()
				if step < 12 or actor._tool == null or not actor._tool.is_visible_in_tree():
					continue
				shown += 1
				var gaps := [gap(actor._tool, palm(actor, 0)), gap(actor._tool, palm(actor, 1))]
				if one_hand:
					gaps[0] = gaps[1] # a mão que falta não conta
				gaps.sort()
				far = [maxf(far[0], gaps[0]), maxf(far[1], gaps[1])]
				deep = maxf(deep, inside(actor, actor._tool))
			var tag := "%s, corpo %s (%s)" % [kind, body, "novo" if new_skin else "de hoje"]
			check(shown > 20, "%s: a ferramenta aparece" % tag)
			check(far[0] < NEAR_M, "%s: a mão está a %.1f cm do cabo" % [tag, far[0] * 100.0])
			if kind in TWO:
				check(far[1] < NEAR_M, "%s: a segunda mão está a %.1f cm do cabo" % [tag, far[1] * 100.0])
			check(deep < 0.01, "%s: a peça entra %.1f cm no corpo" % [tag, deep * 100.0])
			actor.free()


func test_the_tool_is_in_the_hand_of_the_doll_of_today() -> void:
	_measure(false)


## O que se leva: pela alça, fechado na mão ou nos dois lados; parado e andando (sentado e o resto: `test_grips_moves_1188.gd`).
func _design(id: int, parts: Array) -> Dictionary:
	return {"id": id, "materials": [{"id": 1, "color": "#8b5a2b"}], "parts": parts, "usePoints": [{"name": "hold", "offset": [-0.6, 0.0, 0.0], "facing": 90.0, "pose": "walk"}]}


func _loads() -> Dictionary:
	return {"balde (alça)": _design(9101, [{"shape": "cylinder", "size": [0.14, 0.26], "offset": [0, 0.13, 0], "axis": "y", "material": 1},
			{"shape": "cylinder", "size": [0.012, 0.24], "offset": [0, 0.36, 0], "axis": "x", "material": 1}]),
		"caixa grande": _design(9102, [{"shape": "box", "size": [0.3, 0.25, 0.4], "offset": [0, 0.125, 0], "axis": "", "material": 1}]),
		"tocha (fina)": _design(9103, [{"shape": "cylinder", "size": [0.02, 0.5], "offset": [0, 0.25, 0], "axis": "y", "material": 1}])}


## Da palma à superfície (caixa) da peça, em m; por dentro também conta: a mão enterrada na caixa não a segura.
static func skin_gap(prop: MeshInstance3D, at: Vector3) -> float:
	var box := prop.mesh.get_aabb()
	var q := prop.global_transform.affine_inverse() * at
	if box.has_point(q):
		var a := q - box.position
		var b := box.end - q
		var deep := minf(minf(minf(a.x, b.x), minf(a.y, b.y)), minf(a.z, b.z))
		return deep * prop.global_transform.basis.get_scale().x * Grid.cell_meters
	return (prop.global_transform * q.clamp(box.position, box.end)).distance_to(at) * Grid.cell_meters


func _carry(new_skin: bool) -> void:
	var loads := _loads()
	for body: String in BODIES:
		for name: String in loads:
			for walks in [false, true]:
				var actor := _actor(BODIES[body], "", new_skin, {"held": {"item_id": 4, "design_id": int(loads[name].id), "pose": "hold"}})
				actor.set_held_design(loads[name])
				actor.set_action(0, null)
				if walks:
					actor.glide_to(actor.position + Vector3(0, 0, 4), 5.0)
				var far := 0.0; var deep := 0.0; var low := 0.0; var second := 0.0
				for step in 50:
					actor.advance(0.05)
					if new_body(actor):
						actor.skin.follow()
					if step < 8:
						continue
					check(actor._held.is_visible_in_tree(), "%s: à vista" % name)
					var gaps := [skin_gap(actor._held, palm(actor, 0)), skin_gap(actor._held, palm(actor, 1))]
					gaps.sort()
					far = maxf(far, gaps[0]); second = maxf(second, gaps[1])
					deep = maxf(deep, inside(actor, actor._held))
					low = maxf(low, -(actor._held.global_transform * actor._held.mesh.get_aabb()).position.y * Grid.cell_meters)
				var tag := "%s, corpo %s%s (%s)" % [name, body, ", andando" if walks else "", "novo" if new_skin else "de hoje"]
				check(far < NEAR_M, "%s: a mão está a %.1f cm" % [tag, far * 100.0])
				if name == "caixa grande" and not body.begins_with("sem"):
					check(second < NEAR_M, "%s: a segunda mão está a %.1f cm" % [tag, second * 100.0])
				check(deep < 0.01, "%s: entra %.1f cm no corpo" % [tag, deep * 100.0])
				check(low < 0.01, "%s: entra %.1f cm no chão" % [tag, low * 100.0])
				actor.free()


func test_what_is_carried_is_in_the_hand_of_the_doll_of_today() -> void:
	_carry(false)


## Sem mão nenhuma, nada flutua ao lado da pessoa.
func test_without_hands_nothing_is_held() -> void:
	var none := {"age": 40, "sex": "Male", "height_cm": 175, "person": {"missing": [{"limb": "arm", "side": "R", "level": 1.4}, {"limb": "arm", "side": "L", "level": 1.4}]}}
	var actor := _actor(none, "hoe", false, {"held": {"item_id": 4, "design_id": 9101, "pose": "hold"}})
	for step in 20:
		actor.advance(0.05)
	check(not actor._tool.visible and not actor._held.visible, "a ferramenta e o balde não aparecem")
	actor.free()
