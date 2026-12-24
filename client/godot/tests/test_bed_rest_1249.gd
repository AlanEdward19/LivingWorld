extends "res://tests/test_base.gd"
## #1249: quem deita encosta. Em toda cama do catálogo e na cama própria, do mais alto ao mais baixo e a criança, o quadril e os ombros ficam
## a no máximo 2 cm do que está embaixo deles, e a coxa, o pé e a cabeça a no máximo 3, sem entrar mais de 2 cm (no travesseiro a cabeça
## afunda até 10). O tronco não se ergue para a cabeça alcançar o travesseiro: quem dobra é o pescoço.

const Rooms := preload("res://tests/test_no_clipping.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const ClipProbe := preload("res://Scenes/clip_probe.gd")
const ClipWatch := preload("res://Scenes/clip_watch.gd")
const BedRest := preload("res://Scenes/bed_rest.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Grid := preload("res://Scenes/grid.gd")

const AIR_M := 0.03
const SUNK_M := 0.02
const BACK_AIR_M := 0.02 ## o quadril e os ombros
const NECK_DEG := 28.0 ## além disto o queixo encosta no peito
const TRUNK_DEG := 8.1
const RESTING := ["coxa", "pé", "cabeça"]
const BACK := ["quadril das costas", "ombros"]
const WHO := {
	"alto": {"stage": "Adult", "age": 34, "sex": "Male", "height_cm": 194},
	"médio": {"stage": "Adult", "age": 40, "sex": "Male", "height_cm": 170},
	"baixa": {"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 146},
	"idosa": {"stage": "Elder", "age": 78, "sex": "Female", "height_cm": 155},
	"criança": {"stage": "Child", "age": 9, "sex": "Female", "height_cm": 128},
}
const SLEEPWEAR := {"kind": "sleep", "name": "Pijama", "color": "8fa6c8", "dirt": 0, "condition": 100}


## As camas de todos os catálogos (toda peça com um uso deitado) e os usos dela.
func _beds() -> Array:
	var out: Array = []
	for name in DirAccess.get_files_at(ProjectSettings.globalize_path("res://").path_join("../../scenarios/catalog")):
		var doc: Variant = JSON.parse_string(FileAccess.get_file_as_string(ProjectSettings.globalize_path("res://").path_join("../../scenarios/catalog").path_join(name))) if name.ends_with(".json") else null
		for descriptor in (doc.get("Objects", doc.get("objects", [])) if doc is Dictionary else []):
			for use in (descriptor.get("uses") if descriptor.get("uses") is Array else []):
				if UseMotion.base_of(String(use.get("pose", ""))) == UseMotion.LIE:
					out.append([descriptor, String(use.id)])
	return out


## Por parte do corpo, o vão (m; negativo = entrou) até o topo do que está sob cada ponto; o pé que passa da beira não tem o que o sustente.
func _gaps(actor, boxes: Array) -> Dictionary:
	var out := {}
	var inv: Transform3D = actor._body.global_transform.affine_inverse()
	var crown: Vector3 = actor._head.global_transform.basis.y
	var neck: Vector3 = actor._head.global_transform * Vector3(0, BedRest.NECK_Y, 0)
	for found in ClipProbe.body_meshes(actor):
		var part := found as MeshInstance3D
		var label := ClipProbe.part_label(actor, part)
		var middle := part.global_transform * part.mesh.get_aabb().get_center()
		var over := boxes.any(func(box): return middle.x > box.world.position.x and middle.x < box.world.end.x and middle.z > box.world.position.z and middle.z < box.world.end.z)
		for p in ClipProbe.mesh_points(part.mesh):
			var w := part.global_transform * p
			if label == "cabeça" and (part.global_transform * p - neck).dot(crown) < 0.0:
				continue # o cabelo comprido e o pé do pescoço ficam dentro do travesseiro e da gola
			if label in BACK + ["tronco"]:
				var along: float = ((inv * w).y - actor.hip_y) / (actor.HEAD_AT.y - actor.hip_y)
				label = BACK[0] if along < 0.5 else (BACK[1] if along > 0.6 else "tronco")
			var top := -INF
			for box in boxes:
				var at: AABB = box.world
				if w.x > at.position.x and w.x < at.end.x and w.z > at.position.z and w.z < at.end.z:
					top = maxf(top, at.end.y)
			if top > -INF and (over or w.y < top):
				out[label] = minf(float(out.get(label, INF)), (w.y - top) * Grid.cell_meters)
	return out


func _rests(actor, boxes: Array, why: String, hands := true) -> void:
	var gaps := _gaps(actor, boxes)
	for label in RESTING + (["mão"] if hands else []):
		check(float(gaps.get(label, 0.0)) <= AIR_M, "%s: %s a %.1f cm do que o sustenta" % [why, label, float(gaps.get(label, 0.0)) * 100.0])
	for label in BACK:
		check(float(gaps.get(label, INF)) <= BACK_AIR_M, "%s: %s a %.1f cm do que os sustenta" % [why, label, float(gaps.get(label, INF)) * 100.0])
	check(gaps.has("cabeça"), "%s: cabeça em cima da cama" % why)
	var rise := absf(rad_to_deg(actor._body.rotation.x) + 90.0)
	check(rise <= TRUNK_DEG, "%s: o tronco se ergue %.1f graus" % [why, rise])
	var nod := rad_to_deg(actor._body.rotation.x + actor._head.rotation.x) + 90.0
	check(nod <= NECK_DEG, "%s: o pescoço dobra %.1f graus" % [why, nod])
	for label in gaps:
		check(float(gaps[label]) >= -(ClipProbe.PILLOW_M if label == "cabeça" else SUNK_M), "%s: %s entrou %.1f cm" % [why, label, -float(gaps[label]) * 100.0])


func _settle(actors: Array) -> void:
	NpcActor.frozen = false
	for i in 30:
		for actor in actors:
			actor.advance(0.05)


func test_every_body_rests_on_every_bed_of_the_catalogue() -> void:
	var rooms := Rooms.new()
	rooms.tree = tree
	var beds := _beds()
	check(beds.size() >= 8, "as camas dos catálogos (%d usos)" % beds.size())
	for bed in beds:
		for name in WHO:
			var view: Node3D = rooms._view(bed[0], [rooms._occupant(7, Rooms.SLEEP if bed[1] == "sleep" else Rooms.IDLE, bed[0].id, bed[1])])
			var actor = view.occupant_nodes[7]
			actor.apply_observable(WHO[name])
			actor.apply_outfit(SLEEPWEAR)
			_settle([actor])
			_rests(actor, rooms._boxes(view), "%s/%s, %s" % [bed[0].id, bed[1], name], bed[1] == "sleep") # abraçados, a mão está no outro
			view.free()


func test_a_couple_rests_side_by_side() -> void:
	var rooms := Rooms.new()
	rooms.tree = tree
	for bed in _beds():
		if bed[1] != "sleep" or int(bed[0].uses.filter(func(use): return use.id == "sleep")[0].get("sleeps", 1)) < 2:
			continue
		var view: Node3D = rooms._view(bed[0], [rooms._occupant(7, Rooms.SLEEP, bed[0].id, "sleep"), rooms._occupant(8, Rooms.SLEEP, bed[0].id, "sleep")])
		for pair in [[7, "alto"], [8, "baixa"]]:
			view.occupant_nodes[pair[0]].apply_observable(WHO[pair[1]])
			view.occupant_nodes[pair[0]].apply_outfit(SLEEPWEAR)
		_settle(view.occupant_nodes.values())
		for pair in [[7, "alto"], [8, "baixa"]]:
			_rests(view.occupant_nodes[pair[0]], rooms._boxes(view), "%s em casal, %s" % [bed[0].id, pair[1]])
		view.free()


func test_who_lies_at_the_edge_keeps_both_legs_on_the_bed() -> void: # abraçados, os lugares ficam na beira: a perna de fora caía 10 cm pelo lado
	var rooms := Rooms.new()
	rooms.tree = tree
	var couples := 0
	for bed in _beds():
		if not String(bed[1]).begins_with("cuddle"):
			continue
		couples += 1
		var view: Node3D = rooms._view(bed[0], [rooms._occupant(7, Rooms.IDLE, bed[0].id, bed[1]), rooms._occupant(8, Rooms.IDLE, bed[0].id, bed[1])])
		for pair in [[7, "alto"], [8, "baixa"]]:
			view.occupant_nodes[pair[0]].apply_observable(WHO[pair[1]])
			view.occupant_nodes[pair[0]].apply_outfit(SLEEPWEAR)
		_settle(view.occupant_nodes.values())
		for pair in [[7, "alto"], [8, "baixa"]]:
			var legs: Array = view.occupant_nodes[pair[0]]._legs
			var apart := absf(legs[0].global_position.y - legs[1].global_position.y) * Grid.cell_meters
			check(apart <= SUNK_M, "%s/%s, %s: uma perna %.1f cm abaixo da outra" % [bed[0].id, bed[1], pair[1], apart * 100.0])
		view.free()
	check(couples > 0, "há cama em que se deita abraçado")


func test_every_body_rests_on_its_own_bed_and_the_sick_one_near_and_far() -> void:
	for name in WHO:
		for sick in [false, true]:
			for near in [true, false]:
				var actor := NpcActor.new()
				tree.root.add_child(actor)
				actor.setup(5, Vector2i(0, 0), Rooms.IDLE if sick else Rooms.SLEEP, ActionLabels.new())
				actor.apply_observable(WHO[name].merged({"bedridden": sick}))
				actor.apply_outfit(SLEEPWEAR)
				actor.enable_bed(not sick)
				actor.set_detail(near)
				_settle([actor])
				for part in (actor._sickbed.get_children() if sick else []):
					part.visible = not bool(part.get_meta("cover", false)) # a coberta de quem está doente fica por cima do corpo
				var bed := ClipWatch._own_bed(actor)
				check(not bed.is_empty(), "%s, de cama=%s: há uma cama embaixo" % [name, sick])
				_rests(actor, bed, "cama própria, %s, de cama=%s, perto=%s" % [name, sick, near])
				actor.free()
