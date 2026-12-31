extends "res://tests/test_base.gd"
## #1188: o que se segura continua na mão (ou pousado no chão) quando o corpo faz outra coisa: troca de ferramenta, morte, pausa, cambalear,
## poder, levantar, gesto, trabalhar com carga, sentar, beber, vestir e passar mal.

const Hold := preload("res://tests/test_grips_1188.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Grid := preload("res://Scenes/grid.gd")
const Props := preload("res://Scenes/npc_props.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Body := preload("res://Scenes/loose/loose_body.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const LyingPeople := preload("res://Scenes/render/lying_people.gd")
const MAN := {"age": 30, "sex": "Male", "height_cm": 175}
const NEAR := Hold.NEAR_M

var kit: Hold = Hold.new()


func _worker(kind: String, load: Dictionary = {}) -> NpcActor:
	kit.tree = tree
	var actor: NpcActor = kit._actor(MAN, kind, false, {} if load.is_empty() else {"held": {"item_id": 4, "design_id": int(load.id), "pose": "hold"}})
	if not load.is_empty():
		actor.set_held_design(load)
	if kind == "":
		actor.set_action(0, null)
	return actor


func _run(actor: NpcActor, steps: int, dt := 0.05) -> void:
	for step in steps:
		actor.advance(dt)


## A palma mais perto da peça (m).
func _near(actor: NpcActor, piece: Node3D) -> float:
	if piece == actor._held:
		return minf(Hold.skin_gap(piece, Hold.palm(actor, 0)), Hold.skin_gap(piece, Hold.palm(actor, 1)))
	return minf(Hold.gap(piece, Hold.palm(actor, 0)), Hold.gap(piece, Hold.palm(actor, 1)))


## O ponto mais baixo da peça (m).
func _low(piece: Node3D) -> float:
	var low := INF
	for part: MeshInstance3D in piece.get_children() if piece.get_child_count() > 0 else [piece]:
		for p in part.mesh.get_faces():
			low = minf(low, (part.global_transform * p).y * Grid.cell_meters)
	return low


func _on_floor(piece: Node3D) -> bool:
	return absf(_low(piece)) < 0.01


func test_the_tool_changes_even_while_it_is_put_away() -> void:
	var actor := _worker("hoe")
	_run(actor, 20)
	actor._tool_ready = false
	actor._sync_props()
	actor._set_tool_kind("axe")
	actor._tool_ready = true
	actor._sync_props()
	var other := Node3D.new()
	var axe := Props.tool(other, "axe")
	eq(actor._tool.get_child(1).mesh.get_aabb(), axe.get_child(1).mesh.get_aabb(), "quem racha lenha tem o machado, não a enxada")
	other.free()
	actor.free()


func test_the_fingers_close_only_around_something() -> void:
	var actor := _worker("hoe")
	_run(actor, 20)
	for i in 2:
		eq(actor._rig._hand_nodes[i].mesh, NpcMesh.fist(actor._rig._hand_size), "as duas mãos fechadas na enxada")
	actor.set_action(0, null)
	_run(actor, 20)
	for i in 2:
		eq(actor._rig._hand_nodes[i].mesh, NpcMesh.hand(actor._rig._hand_size), "vazias, abertas")
	actor.free()


func test_who_dies_drops_it_on_the_ground_beside_the_body() -> void:
	var loads := kit._loads()
	for case: Array in [["hoe", {}], ["spear", {}], ["", loads["balde (alça)"]], ["", loads["caixa grande"]], ["", loads["tocha (fina)"]]]:
		var actor := _worker(case[0], case[1])
		_run(actor, 30)
		var street := Node3D.new()
		tree.root.add_child(street)
		var people := LyingPeople.new()
		people.layer = street
		people.ground_of = func(_p: Vector3) -> float: return 0.0
		var piece: Node3D = actor._tool if case[0] != "" else actor._held
		var hand := piece.global_transform
		people.take(1003, {"at": Vector2(actor.position.x, actor.position.z) / Grid.CELL, "way": Vector2(1, 0), "building": -1}, actor)
		var tag := "%s%s" % [case[0], case[1].get("id", "")]
		var props: Array = people.bodies[1003].props
		check(props.size() == 1 and not piece.visible, "%s: a mão se abriu" % tag)
		if props.size() == 1:
			check(props[0].node.global_transform.is_equal_approx(hand), "%s: sai da mão" % tag)
			var low := 0.0
			for step in 180:
				people.step(1.0 / 30.0)
				low = minf(low, _low(props[0].node))
			check(low > -0.01, "%s: entra %.1f cm no chão" % [tag, -low * 100.0])
			check(not people.busy() and _low(props[0].node) < 0.03, "%s: parou no chão (%.1f cm)" % [tag, _low(props[0].node) * 100.0])
			check(props[0].node.global_position.distance_to(people.bodies[1003].body.middle()) * Grid.cell_meters < 2.0, "%s: perto do corpo" % tag)
		people.clear()
		street.free()
		if is_instance_valid(actor):
			actor.free()


## #1361: a etiqueta de quem morreu não diz o que ele fazia ("À toa").
func test_the_label_of_the_dead_is_only_the_name() -> void:
	var actor := _worker("", {})
	actor.set_display_name("Elias")
	actor.label_text = "À toa"
	actor.set_hovered(true)
	check("À toa" in actor.label_text_shown(), "vivo: %s" % actor.label_text_shown())
	var street := Node3D.new()
	tree.root.add_child(street)
	var people := LyingPeople.new()
	people.layer = street
	people.ground_of = func(_p: Vector3) -> float: return 0.0
	people.take(1003, {"at": Vector2(4.5, 4.5), "way": Vector2(1, 0), "building": -1}, actor)
	eq(actor.label_text_shown().strip_edges(), "Elias")
	people.clear()
	street.free()
	if is_instance_valid(actor):
		actor.free()


func test_in_a_paused_world_the_piece_that_arrives_is_in_the_hand() -> void:
	var loads := kit._loads()
	for name: String in loads:
		var actor := _worker("", kit._design(9300, [{"shape": "box", "size": [0.1, 0.1, 0.1], "offset": [0, 0.05, 0], "axis": "", "material": 1}]))
		_run(actor, 10)
		NpcActor.frozen = true
		actor.advance(0.05)
		actor.set_held_design(loads[name])
		actor.advance(0.05)
		check(actor._held.visible and _near(actor, actor._held) < NEAR, "%s, em pausa: a %.1f cm da mão" % [name, _near(actor, actor._held) * 100.0])
		NpcActor.frozen = false
		actor.free()


## Cada ferramenta e cada carga, com o que mexe nos braços depois da pose.
func test_staggering_flying_and_getting_up_keep_it_in_the_hand() -> void:
	var loads := kit._loads()
	for case: Array in [["hoe", {}], ["hammer", {}], ["", loads["balde (alça)"]], ["", loads["caixa grande"]], ["", loads["tocha (fina)"]]]:
		for what: String in ["sway", "fly", "glide", "dash", "hover", "rise"]:
			var actor := _worker(case[0], case[1])
			_run(actor, 30)
			var piece: Node3D = actor._tool if case[0] != "" else actor._held
			if what == "rise":
				actor.loose = Body.new(actor)
				actor.loose.ground_of = func(_p: Vector3) -> float: return 0.0
				actor.loose.kick(Vector3.RIGHT, 1.5)
				for step in 60:
					actor.loose.fall(1.0 / 30.0, actor.position, 0.0, false, 6.5)
			elif what != "sway":
				actor.power = PowerBody.new(actor)
				actor.power.strike_pose(what)
				actor.power.lift = 0.6 if what != "dash" else 0.0
			var far := 0.0
			for step in 30:
				if what == "sway":
					actor.sway = Vector3(0.3, 0.0, 0.25) * sin(step / 30.0 * PI)
				elif what == "rise":
					actor.loose.rise(1.0, actor.position)
					actor.loose.weight = 1.0 - (step + 1) / 30.0
				actor.advance(0.02)
				if piece.is_visible_in_tree():
					far = maxf(far, _near(actor, piece))
			check(far < NEAR, "%s%s, %s: a %.1f cm da mão" % [case[0], case[1].get("id", ""), what, far * 100.0])
			actor.loose = null
			actor.power = null
			actor.free()


func test_a_gesture_takes_the_load_along_without_a_jump() -> void:
	var loads := kit._loads()
	for name: String in loads:
		for gesture: String in ["reach", "give", "drink", "push", "work", "talk"]:
			var actor := _worker("", loads[name])
			_run(actor, 20)
			actor.play_gesture(gesture, 1.2)
			var jump := 0.0; var far := 0.0; var deep := 0.0; var between := 0
			var last := actor._held.global_position
			for step in 200:
				actor.advance(1.0 / 120.0)
				jump = maxf(jump, actor._held.global_position.distance_to(last) * Grid.cell_meters)
				last = actor._held.global_position
				var gap := _near(actor, actor._held)
				if gap >= NEAR and name == "caixa grande" and gesture in ["reach", "push", "work"]: # o gesto pede as duas mãos: vai ao chão e volta
					between += 0 if _on_floor(actor._held) else 1
				else:
					far = maxf(far, gap)
				if step % 10 == 0:
					deep = maxf(deep, Hold.inside(actor, actor._held))
			var tag := "%s, gesto %s" % [name, gesture]
			check(jump < 0.06, "%s: salta %.1f cm num quadro de 8 ms" % [tag, jump * 100.0])
			check(far < NEAR, "%s: a %.1f cm da mão" % [tag, far * 100.0])
			check(between <= 72, "%s: %d quadros de 8 ms entre a mão e o chão" % [tag, between])
			check(deep < 0.02, "%s: entra %.1f cm no corpo" % [tag, deep * 100.0])
			actor.free()


func test_who_works_with_a_load_sets_it_down_or_keeps_it_in_the_other_hand() -> void:
	var loads := kit._loads()
	for kind: String in Hold.TOOLS:
		for name: String in loads:
			for tight in [false, true]:
				var actor := _worker(kind, loads[name])
				if tight: # cercado por todos os lados: não há onde pousar
					var here := Vector2(actor.position.x, actor.position.z)
					actor.street_around = func(_who) -> Dictionary: return {"walls": [Rect2(here - Vector2(2, 2), Vector2(4, 4))] as Array[Rect2], "things": [] as Array[Rect2]}
				_run(actor, 20)
				var tag := "%s com %s%s" % [kind, name, ", sem lugar" if tight else ""]
				var bad := 0.0; var tool := 0.0; var gone := 0; var hit := 0.0; var moved := 0.0
				var at := actor._held.global_position
				for step in 40:
					actor.advance(0.05)
					gone += 0 if actor._held.is_visible_in_tree() and actor._tool.is_visible_in_tree() else 1
					tool = maxf(tool, _near(actor, actor._tool))
					if not _on_floor(actor._held):
						bad = maxf(bad, _near(actor, actor._held))
					elif step % 5 == 0:
						moved = maxf(moved, at.distance_to(actor._held.global_position))
						hit = maxf(hit, Hold.inside(actor, actor._held))
				check(gone == 0, "%s: a carga e a ferramenta não somem" % tag)
				check(bad < NEAR, "%s: nem no chão nem na mão (%.1f cm)" % [tag, bad * 100.0])
				check(tool < NEAR, "%s: a ferramenta a %.1f cm da mão" % [tag, tool * 100.0])
				check(moved < 0.001 and hit <= 0.0, "%s: pousada, fica parada e fora do corpo" % tag)
				if kind in Hold.TWO:
					check(_on_floor(actor._held) != tight, "%s: pousada se há lugar" % tag)
				actor.free()


func test_who_sits_drinks_dresses_or_is_sick_does_not_have_the_load_in_the_body() -> void:
	var loads := kit._loads()
	for name: String in loads:
		for use: String in ["sit", "drink", "dress", "retch", "read"]:
			var actor := _worker("", loads[name])
			actor.set_use_motion(use)
			_run(actor, 30)
			var deep := 0.0; var bad := 0.0; var gone := 0
			for step in 40:
				actor.advance(0.05)
				gone += 0 if actor._held.is_visible_in_tree() else 1
				deep = maxf(deep, Hold.inside(actor, actor._held))
				if not _on_floor(actor._held):
					bad = maxf(bad, _near(actor, actor._held))
			check(gone == 0 and deep < 0.01 and bad < NEAR, "%s, %s: entra %.1f cm no corpo, a %.1f cm da mão ou do chão" % [name, use, deep * 100.0, bad * 100.0])
			actor.free()


func test_a_wide_box_is_held_from_below() -> void:
	for wide: float in [0.5, 0.8, 1.2]:
		var actor := _worker("", kit._design(9200 + int(wide * 10), [{"shape": "box", "size": [wide, 0.4, 0.5], "offset": [0, 0.2, 0], "axis": "", "material": 1}]))
		_run(actor, 20)
		for i in 2:
			var far := Hold.skin_gap(actor._held, Hold.palm(actor, i))
			check(far < NEAR, "caixa de %.1f m: a mão %d a %.1f cm" % [wide, i, far * 100.0])
		check(Hold.inside(actor, actor._held) < 0.01, "caixa de %.1f m fora do corpo" % wide)
		actor.free()
