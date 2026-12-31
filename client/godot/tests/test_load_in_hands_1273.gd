extends "res://tests/test_base.gd"
## #1273: o que vai nas mãos se vê nas mãos, à frente do corpo, e o do recipiente nele; sem o campo do motor, o desenho de antes.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Look := preload("res://Scenes/npc_look.gd")
const DesignMesh := preload("res://Scenes/render/design_mesh.gd")

const WHEAT := {"resourceId": 2, "quantity": 5, "resourceName": "Trigo"}
const WOOD := {"resourceId": 3, "quantity": 8, "resourceName": "Madeira", "inHands": true}


func _basket(id: int, use: String) -> Dictionary:
	return {"id": id, "materials": [{"id": 1, "color": "#8b5a2b"}],
		"parts": [{"shape": "box", "size": [0.4, 0.3, 0.2], "offset": [0.0, 0.15, 0.0], "axis": "", "material": 1}],
		"usePoints": [{"name": use, "offset": [-0.2, 0.0, 0.0], "facing": 270.0, "pose": "walk"}]}


func _tell(actor: NpcActor, carried: Array, held := {}) -> void:
	var raw := {"ageYears": 30, "lifeStage": "Adult", "heightCm": 170, "sex": "Male", "carried": carried}
	if not held.is_empty():
		raw["held"] = held
	actor.apply_observable(Parse.observable(raw))


func _person(carried: Array, design := {}) -> NpcActor:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i.ZERO, 0, null)
	_tell(actor, carried, {"itemId": 4, "designId": int(design.id), "pose": "wear"} if not design.is_empty() else {})
	actor.set_detail(true)
	if not design.is_empty():
		actor.set_held_design(design)
	actor.set_action(0, null)
	_settle(actor)
	return actor


func _settle(actor: NpcActor) -> void:
	for step in 20:
		actor.advance(0.05)


func _box(actor: NpcActor, node: MeshInstance3D) -> AABB:
	return (actor._body.global_transform.affine_inverse() * node.global_transform) * node.mesh.get_aabb()


## Quanto falta da palma `i` até a caixa da carga (unidades da figura).
func _gap(actor: NpcActor, i: int) -> float:
	var palm: Vector3 = actor._load.global_transform.affine_inverse() * (actor._rig._hands[i].global_transform * Vector3(0, -0.04, 0))
	var box := actor._load.mesh.get_aabb()
	return palm.distance_to(palm.clamp(box.position, box.end)) * actor._load.global_transform.basis.get_scale().x


func test_both_loads_show_at_once() -> void:
	for use: String in ["wear", "hold"]:
		var actor := _person([WHEAT, WOOD], _basket(9100 + use.length() * 7 + use.unicode_at(0), use))
		var load := _box(actor, actor._load)
		check(actor._load.visible and load.position.z > 0.08, "%s: a madeira à frente do corpo: %s" % [use, load])
		for i in 2:
			check(_gap(actor, i) < 0.03, "%s: a mão %d na carga (%.3f)" % [use, i, _gap(actor, i)])
		var back := _box(actor, actor._held)
		check(actor._held.visible and actor._held.get_parent() == actor._body and back.end.z < -0.08, "%s: o cesto às costas: %s" % [use, back])
		check(not actor._sack.visible, "%s: o trigo vai dentro dele" % use)
		actor.free()


func test_the_load_follows_the_hands_while_walking_and_stays_from_afar() -> void:
	var actor := _person([WOOD])
	check(actor._sack == null, "nada nas costas")
	actor.move_to(Vector2i(3, 0), 1.0)
	for step in 12:
		actor.advance(0.05)
		check(actor._load.visible and _gap(actor, 0) < 0.03 and _gap(actor, 1) < 0.03, "passo %d: nas mãos (%.3f, %.3f)" % [step, _gap(actor, 0), _gap(actor, 1)])
	actor.set_detail(false)
	actor.advance(0.05)
	check(actor._load.visible and _box(actor, actor._load).position.z > 0.08, "de longe ela segue à frente: %s" % _box(actor, actor._load))
	actor.free()


## #1242: a carga pousada em casa não vem no que o motor manda.
func test_the_load_left_at_home_leaves_the_body_and_the_container_returns_to_the_hand() -> void:
	var actor := _person([WHEAT, WOOD], _basket(9200, "hold"))
	_tell(actor, [WHEAT], {"itemId": 4, "designId": 9200, "pose": "hold"})
	_settle(actor)
	check(actor._load == null, "sem a madeira")
	check(_box(actor, actor._held).end.z > 0.1, "o cesto de volta às mãos: %s" % _box(actor, actor._held))
	check(actor._sack.visible, "o trigo onde estava")
	actor.free()


func test_without_the_field_the_drawing_is_the_old_one() -> void:
	var old := WOOD.duplicate()
	old.erase("inHands")
	var actor := _person([WHEAT, old])
	check(actor._load == null and actor._sack != null, "tudo no saco das costas")
	eq(int(actor.spec.sack.total), 13, "a soma de antes")
	check("carrega 13" in Look.hint_of({"age": 30, "carried": Parse.observable({"carried": [WHEAT, WOOD]}).carried}), "a dica soma as duas")
	actor.free()
