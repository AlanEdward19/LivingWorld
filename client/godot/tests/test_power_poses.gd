extends "res://tests/test_base.gd"
## #692: as poses de poder (carregar, disparar, lançar, voar, pairar, planar, balançar, pousar, correr) não põem parte do corpo abaixo do
## chão, entrando, dentro e saindo delas, em qualquer corpo, de perto e de longe, com e sem forma; e a mão vai aonde o efeito nasce.

const Presentation := preload("res://Scenes/power/presentation.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const Poses := preload("res://Scenes/power/power_poses.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const SAMPLE := "res://tests/fixtures/power_presentation.json"

const IDLE := 5
const BODIES := [
	{"stage": "Adult", "age": 34, "sex": "Male", "height_cm": 190},
	{"stage": "Adult", "age": 29, "sex": "Female", "height_cm": 156},
	{"stage": "Elder", "age": 74, "sex": "Female", "height_cm": 160},
	{"stage": "Child", "age": 9, "sex": "Male", "height_cm": 128},
]


func _actor(id: int, body: Dictionary, detail: bool) -> Node3D:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(id, Vector2i(0, 0), IDLE, ActionLabels.new(), {})
	actor.apply_observable(body)
	actor.set_detail(detail)
	actor.advance(0.05)
	actor.power = PowerBody.new(actor)
	return actor


func test_no_part_of_the_body_goes_under_the_ground_in_any_power_pose() -> void:
	NpcActor.frozen = false
	var flat := func(_p: Vector3) -> float: return 0.0
	var forms: Dictionary = Presentation.parse(JSON.parse_string(FileAccess.get_file_as_string(SAMPLE))).forms
	var seen := 0
	for b in BODIES.size():
		for detail in [true, false]:
			for form_id in ["", "solar", "abissal"]:
				var actor := _actor(b * 3 + 1, BODIES[b], detail)
				if form_id != "":
					actor.power.wear(forms[form_id])
				for name in Poses.NAMES:
					# entra (de pé ou andando), fica e sai, na carga cheia e vazia, curvando para os dois lados
					actor.power.strike_pose(name, true)
					actor.power.power = float(seen % 2)
					actor.power.turn = [-2.5, 0.0, 2.5][seen % 3]
					if seen % 2 == 0:
						actor.move_to(Vector2i((seen / 2) % 5, 1), 1.5)
					var worst := 0.0
					var part := ""
					for i in 44:
						if i == 32 and name != "land":
							actor.power.strike_pose("")
						actor.power.step(0.034)
						actor.advance(0.034)
						var r := ClipProbe.probe(actor, flat, [])
						if float(r.floor_m) > worst:
							worst = float(r.floor_m)
							part = "%s no quadro %d" % [r.floor_part, i]
					seen += 1
					if worst > 0.0:
						failures.append("%s corpo %d rig=%s forma '%s': %.1f cm abaixo do chão (%s)" % [name, b, detail, form_id, worst * 100.0, part])
				actor.free()
	eq(seen, BODIES.size() * 2 * 3 * Poses.NAMES.size(), "conferiu cada pose, corpo e forma")


func test_flight_lifts_the_drawing_and_landing_brings_it_back() -> void:
	for detail in [true, false]:
		var actor := _actor(1, BODIES[0], detail)
		var low := _lowest(actor)
		actor.power.lift = 3.0
		actor.power.strike_pose("fly")
		for _i in 40:
			actor.advance(0.034)
		check(_lowest(actor) > low + 2.5, "rig=%s: no ar" % detail)
		eq(actor.position.y, 0.0, "a posição do motor não muda")
		actor.power.lift = 0.0
		actor.power.strike_pose("land", true)
		for _i in 60:
			actor.advance(0.034)
		eq(actor.power.pose, "", "a aterrissagem acaba sozinha")
		check(absf(_lowest(actor) - low) < 0.03, "rig=%s: de volta ao chão (%.3f contra %.3f)" % [detail, _lowest(actor), low])
		check(actor.power.idle(), "e nada mais a mostrar")
		actor.free()


func _lowest(actor: Node3D) -> float:
	var y := INF
	for entry in ClipProbe.body_meshes(actor):
		var mesh_node: MeshInstance3D = entry if entry is MeshInstance3D else entry[0]
		var xf := mesh_node.global_transform
		for p in ClipProbe.mesh_points(mesh_node.mesh):
			y = minf(y, (xf * p).y)
	return y


func test_the_hands_go_to_where_the_effect_is_born() -> void:
	var actor := _actor(1, BODIES[0], true)
	actor.power.strike_pose("fire", true)
	for _i in 12:
		actor.advance(0.034)
	var hands: Vector3 = actor.power_socket("hands")
	check(hands.z > 0.25 * actor.scale.y and hands.y > 0.6 * actor.scale.y, "no disparo as mãos estão à frente do peito (%s)" % hands)
	actor.power.strike_pose("")
	for _i in 30:
		actor.advance(0.034)
	check((actor.power_socket("hands") as Vector3).z < hands.z - 0.1, "e descem depois")
	actor.free()


func test_who_has_no_power_pays_nothing() -> void:
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i(0, 0), IDLE, ActionLabels.new(), {})
	eq(actor.power, null, "nenhum corpo de poder")
	actor.free()
