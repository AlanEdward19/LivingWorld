extends "res://tests/test_base.gd"
## #47 (ADR-0081): a peça inventada no tamanho que o motor mediu, presa pelo ponto de uso que ele manda.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const DesignMesh := preload("res://Scenes/render/design_mesh.gd")
const ItemRenderer := preload("res://Scenes/render/item_renderer.gd")
const ObjectFactory := preload("res://Scenes/object_factory.gd")
const Describe := preload("res://Scenes/inspector_describe.gd")
const Look := preload("res://Scenes/npc_look.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Grid := preload("res://Scenes/grid.gd")
const HandGrip := preload("res://tests/test_grips_1188.gd")
const CarryScene := preload("res://Scenes/dev/carry_scene.gd")


## Uma caixa de 0,40 x 0,30 x 0,20 m com uma alça de outro material em cima.
func _design(id: int, use: String, offset: Array, facing: float) -> Dictionary:
	return {"id": id, "materials": [{"id": 1, "color": "#8b5a2b"}, {"id": 2, "color": "#3366cc"}],
		"parts": [{"shape": "box", "size": [0.4, 0.3, 0.2], "offset": [0.0, 0.15, 0.0], "axis": "", "material": 1},
			{"shape": "cylinder", "size": [0.02, 0.3], "offset": [0.0, 0.32, 0.0], "axis": "x", "material": 2}],
		"usePoints": [{"name": use, "offset": offset, "facing": facing, "pose": "walk"}],
		"measures": [{"target": "payload-kg", "magnitude": 12.0}, {"target": "volume-l", "magnitude": 8.5}, {"target": "watertight-l", "magnitude": 0.0}]}


func _carrier(design: Dictionary, age := 30, stage := "Adult", cm := 170) -> NpcActor:
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i.ZERO, 2, null)
	actor.apply_observable({"age": age, "stage": stage, "height_cm": cm, "sex": "Female", "carried": [{"resource_id": 2, "quantity": 5, "name": "Trigo"}],
		"held": {"item_id": 4, "design_id": int(design.id), "pose": "hold"}})
	actor.set_detail(true)
	actor.set_held_design(design)
	actor.set_action(0, null) # parada: trabalhando, as mãos estão na ferramenta
	return actor


## A caixa da peça vista de `from`, em metros do mundo.
func _box(actor: NpcActor, from: Node3D) -> AABB:
	var node: MeshInstance3D = actor._held
	return (from.global_transform.affine_inverse() * node.global_transform) * node.mesh.get_aabb()


func test_the_piece_in_the_hand_has_its_real_size_and_is_held_by_its_near_edge() -> void:
	var actor := _carrier(_design(9001, "hold", [-0.65, 0.0, 0.0], 90.0))
	var box := _box(actor, actor._held.get_parent())
	var metre := Grid.units(1.0) / actor.scale.y
	check(box.size.is_equal_approx(Vector3(0.2, 0.34, 0.4) * metre), "0,2 x 0,34 x 0,4 m, comprida para a frente: %s" % (box.size / metre))
	for step in 10:
		actor.advance(0.05)
	var palm: Vector3 = actor._rig._hands[0].global_transform * Vector3(0, -0.04, 0) # #1188: a mão fechada na alça, a outra (a dos gestos) livre
	var handle: Vector3 = actor._held.global_transform * Vector3(0.0, 0.32, 0.0)
	check(palm.distance_to(handle) * Grid.cell_meters < 0.01, "a mão está na alça (%.1f cm)" % (palm.distance_to(handle) * Grid.cell_meters * 100.0))
	check(actor._sack.visible, "na mão, o saco segue nas costas")
	eq(actor._held.mesh.get_surface_count(), 2, "um nó só, uma superfície por material")
	actor.free()


func test_a_child_holds_the_same_piece_with_the_same_size() -> void:
	var design := _design(9002, "hold", [-0.65, 0.0, 0.0], 90.0)
	var adult := _carrier(design)
	var child := _carrier(design, 8, "Child", 125)
	check(child.scale.y < adult.scale.y, "a criança é menor")
	var sizes: Array = [adult, child].map(func(a): return (a._held.global_transform.basis.get_scale() * a._held.mesh.get_aabb().size).y)
	check(absf(sizes[0] - sizes[1]) < 0.001, "a peça não encolhe com quem a leva: %s" % str(sizes))
	eq(adult._held.mesh, child._held.mesh, "a malha é uma por design")
	adult.free()
	child.free()


func test_the_piece_with_a_strap_goes_on_the_back_in_place_of_the_sack() -> void:
	var actor := _carrier(_design(9003, "wear", [-0.2, 0.0, 0.0], 270.0))
	eq(actor._held.get_parent(), actor._body, "presa ao tronco, não à mão")
	var box := _box(actor, actor._body)
	check(box.end.z < 0.0 and box.end.z > -0.2, "encosta nas costas: %s" % box)
	check(box.end.y > 0.7 and box.end.y < 0.9, "na altura do ombro: %s" % box)
	check(not actor._sack.visible, "a carga vai dentro dela, sem saco por cima")
	actor.set_detail(false)
	check(actor._sack.visible and not actor._held.visible, "de longe volta o saco")
	actor.free()


func test_the_piece_that_hauls_stays_on_the_ground_behind_who_pulls() -> void:
	var actor := _carrier(_design(9004, "pull", [0.65, 0.0, 0.0], 90.0))
	eq(actor._held.get_parent(), actor, "não balança com o corpo")
	var box := _box(actor, actor)
	check(absf(box.position.y) < 0.001, "no chão: %s" % box)
	check(box.end.z < 0.0, "atrás de quem puxa: %s" % box)
	actor.free()


## O carro de mão do motor: a tábua no zero e as rodas debaixo dela.
func _cart(id: int) -> Dictionary:
	var cart := _design(id, "pull", [0.0, 0.0, 0.75], 0.0)
	cart.parts = [{"shape": "box", "size": [1.0, 0.04, 0.6], "offset": [0.0, 0.02, 0.0], "axis": "", "material": 1}]
	for x in [0.47, -0.47]:
		cart.parts.append({"shape": "cylinder", "size": [0.15, 0.06], "offset": [x, -0.15, 0.0], "axis": "x", "material": 2})
	return cart


func test_the_wheels_under_the_board_touch_the_ground_pulled_or_left() -> void:
	var actor := _carrier(_cart(9020))
	check(absf(_box(actor, actor).position.y) < 0.001, "puxado, as rodas no chão: %s" % _box(actor, actor))
	actor.free()
	var items := ItemRenderer.new()
	items.design_of = func(_id: int) -> Variant: return _cart(9020)
	var lists := {"box": [], "cylinder": [], "sphere": [], "capsule": []}
	var top := items._measured(9020, Vector3(10.0, 0.0, 10.0), lists)
	for wheel in lists.cylinder:
		check(absf((wheel[0] * AABB(Vector3.ONE * -0.5, Vector3.ONE)).position.y) < 0.001, "largado também")
	check(absf(top - Grid.units(0.34)) < 0.001, "e a altura dele conta a roda: %s" % top)
	items.free()


## Encosta reta: sobe `rise` metros por metro no sentido x (unidades = metros: célula de 1 m).
func _slope(rise: float) -> void:
	var corners := PackedFloat32Array()
	for y in 21:
		for x in 21:
			corners.append(x * Grid.cell_meters * rise)
	Grid.use_hills(corners.to_byte_array(), 20, 20)


## O ponto mais baixo da peça em cada ponta (metros acima do chão dali): [a de trás, a da frente], vista do corpo.
func _gaps(actor: NpcActor) -> Array:
	var node: MeshInstance3D = actor._held
	var box := node.mesh.get_aabb()
	var gaps: Array = []
	for i in 8:
		var corner := box.get_endpoint(i)
		if corner.y < box.position.y + 0.001:
			var at: Vector3 = node.global_transform * corner
			gaps.append((at.y - Grid.lift_at(at.x, at.z)) * Grid.cell_meters)
	return gaps


func test_the_pulled_piece_follows_the_hill_under_it() -> void:
	for turn in [0.0, PI / 2.0, -PI / 2.0, 2.2]: # de través, ladeira acima, ladeira abaixo, na diagonal
		_slope(0.3)
		var actor := _carrier(_design(9010, "pull", [0.65, 0.0, 0.0], 90.0))
		actor.position = Grid.on_ground(Vector3(10.0, 0.0, 10.0))
		actor.rotation.y = turn
		actor._trail_held()
		var gaps := _gaps(actor)
		check(gaps.max() < 0.02 and gaps.min() > -0.02, "rumo %.1f: nem afunda nem flutua: %s" % [turn, gaps])
		actor.rotation.y = turn + 1.0
		actor._trail_held()
		gaps = _gaps(actor)
		check(gaps.max() < 0.02 and gaps.min() > -0.02, "virou e a peça foi junto: %s" % [gaps])
		var laid: Transform3D = actor._held.transform
		actor._footing = 0.0
		actor._trail_held()
		check(not actor._held.transform.is_equal_approx(laid), "fora do chão ela fica rígida com quem a leva")
		actor._footing = 1.0
		actor._trail_held()
		check(actor._held.transform.is_equal_approx(laid), "pousou no mesmo lugar: de volta ao chão")
		actor.free()
		Grid.clear_hills()


func test_the_pulled_piece_follows_the_measured_floor_and_comes_back_to_the_plane() -> void:
	var actor := _carrier(_design(9011, "pull", [0.65, 0.0, 0.0], 90.0))
	var flat: Transform3D = actor._held.transform
	var edge := actor.position.z - 0.25
	actor.ground_probe = func(at: Vector3) -> float: return -0.2 if at.z < edge else NAN # a margem do rio começa atrás da pessoa
	actor.advance_motion(0.1)
	check(actor._held.transform.origin.y < flat.origin.y - 0.1, "a peça desce a margem atrás de quem puxa")
	actor.ground_probe = func(_at: Vector3) -> float: return NAN
	actor.advance_motion(0.1)
	check(actor._held.transform.is_equal_approx(flat), "de volta ao plano")
	actor.free()


func test_a_long_piece_lies_on_the_hill_instead_of_poking_out_of_it() -> void:
	_slope(0.3)
	var items := ItemRenderer.new()
	var raft := {"id": 5, "materials": [], "usePoints": [], "parts": [{"shape": "box", "size": [4.0, 0.2, 1.0], "offset": [0.0, 0.1, 0.0], "material": 1}]}
	items.design_of = func(_id: int) -> Variant: return raft
	var lists := {"box": [], "cylinder": [], "sphere": [], "capsule": []}
	items._measured(5, Grid.on_ground(Vector3(10.0, 0.0, 10.0)), lists)
	var drawn: Transform3D = lists.box[0][0]
	for x in [-0.5, 0.5]:
		var end: Vector3 = drawn * Vector3(x, -0.5, 0.0)
		check(absf(end.y - Grid.lift_at(end.x, end.z)) < 0.02, "a ponta encosta no chão: %s" % end)
	items.free()
	Grid.clear_hills()


func test_swapping_the_piece_returns_to_the_hand_and_the_old_engine_keeps_the_generic_shape() -> void:
	var actor := _carrier(_design(9005, "wear", [-0.2, 0.0, 0.0], 270.0))
	actor.set_held_look("sphere", Color.RED)
	eq(actor.held_pose(), "", "sem ponto de uso não há medida")
	for step in 10:
		actor.advance(0.05)
	var hands := [0, 1].map(func(i): return HandGrip.skin_gap(actor._held, HandGrip.palm(actor, i)))
	check(actor._held.visible and hands.max() < 0.03 and actor._sack.visible, "de volta às mãos: %s" % [hands])
	eq((actor._held.material_override as StandardMaterial3D).albedo_color, Color.RED, "a cor da peça nova")
	eq(DesignMesh.carry_point({"id": 1, "parts": []}), {}, "motor antigo: sem `usePoints`")
	eq(DesignMesh.carry_point(_design(9006, "ride", [0, 0, 0], 90.0)), {}, "a embarcação não vai na mão")
	actor.free()


func test_the_piece_on_the_ground_matches_the_measured_parts() -> void:
	for part in _design(1, "hold", [0, 0, 0], 0.0).parts + [{"shape": "sphere", "size": [0.3], "offset": [0.1, 0.3, 0.0], "material": 1},
			{"shape": "capsule", "size": [0.1, 0.8], "offset": [0.0, 0.1, 0.2], "axis": "x", "material": 1}]:
		var built := ObjectFactory.build_design({"id": 1, "materials": [], "parts": [part]})
		var node: MeshInstance3D = built.get_child(0)
		var real: AABB = node.transform * node.mesh.get_aabb()
		var drawn: AABB = ItemRenderer.part_transform(part) * ItemRenderer.Props.shape_mesh(String(part.shape), 1.0).get_aabb()
		var slack := 0.002 if String(part.shape) in ["box", "cylinder"] else 0.05 * real.size.length() # a esfera do cliente tem poucas faces: a caixa dela é menor que o raio
		check(real.position.distance_to(drawn.position) < slack and real.size.distance_to(drawn.size) < slack, "%s: %s x %s" % [part.shape, real, drawn])
		built.free()


func test_the_texts_say_how_it_is_carried_and_what_it_measures() -> void:
	eq(Describe.measures_text(_design(1, "hold", [0, 0, 0], 0.0).measures), "Mede: leva até 12.0 kg · cabem 8.5 litros", "zero não se diz")
	eq(Describe.measures_text(null), "", "motor antigo")
	eq(Describe.measures_text([{"target": "audible-m", "magnitude": 900.0}]), "Mede: ouve-se a 900.0 m", "a peça que se ouve longe (#187)")
	eq(Describe.measures_text([{"target": "lift-kg", "magnitude": 70.0}]), "Mede: ergue 70.0 kg", "a peça que voa (#178)")
	check("leva uma peça nas costas" in Look.hint_of({"age": 30, "held": {"item_id": 1, "design_id": 2, "pose": "wear"}}), "dica da pessoa")
	check(not "peça" in Look.hint_of({"age": 30, "held": {"item_id": 1, "design_id": 2, "pose": ""}}), "sem pose não inventa")


## O passo que mede o FPS (`stress_carry`) só vale se as peças aparecem mesmo: nas três poses e no chão, e na forma de antes em `before`.
func test_the_measuring_step_shows_the_pieces_in_every_way_and_the_old_shape_for_comparison() -> void:
	for before in [false, true]:
		var app := Node.new()
		var script := GDScript.new()
		script.source_code = "extends Node\nclass Store:\n\tvar objects := {}\n\tvar leavings := {}\n\tvar buildings := {}\nclass View:\n\tvar npcs\n\tvar items\nclass Rig:\n\tconst ISO := 0\n\tvar at := Vector3.INF\n\tfunc set_mode(_m): pass\n\tfunc follow(_n): pass\n\tfunc focus(p): at = p\n\tfunc set_zoom(_z): pass\nvar store := Store.new()\nvar world_view := View.new()\nvar rig := Rig.new()"
		script.reload()
		app.set_script(script)
		var items := ItemRenderer.new()
		var people := ItemRenderer.new() # só o `design_of` dele importa aqui
		items.store = app.store
		app.world_view.npcs = people
		app.world_view.items = items
		CarryScene.set_up(app, 40, before)
		eq(app.store.objects.size(), 10, "uma peça no chão para cada quatro pessoas")
		eq(items._multis.cylinder.multimesh.instance_count, 0 if before else 20, "no chão, as partes medidas; antes, uma forma por peça")
		for cell in [Vector2i.ZERO, Vector2i(29, 29), Vector2i(10, 21)]:
			check(Grid.to_world(CarryScene.near(cell)).distance_to(app.rig.at) < 8.0, "a gente fica junto da câmera")
		var poses := {}
		for i in 3:
			var obs := CarryScene.observable(i)
			poses[obs.held.pose] = DesignMesh.carry_point(people.design_of.call(obs.held.design_id)).get("name", "")
		eq(poses, {"hold": "" if before else "hold", "wear": "" if before else "wear", "pull": "" if before else "pull"}, "uma peça de cada jeito")
		items.free()
		people.free()
		app.free()
