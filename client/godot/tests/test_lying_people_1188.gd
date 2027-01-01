extends "res://tests/test_base.gd"
## #1188: quem morre fica caído onde o motor o tem até o motor dizer que o levaram; assentado, nada roda por ele.

const S := preload("res://tests/test_street_life.gd")
const Grid := preload("res://Scenes/grid.gd")
const H := 3600000


func _body(id: int, at: Vector2, way := Vector2(1, 0)) -> Dictionary:
	return {"id": id, "x": at.x, "y": at.y, "wayX": way.x, "wayY": way.y, "diedAtMs": 11 * H, "untilAtMs": 35 * H,
		"observable": {"name": "Ana", "sex": "Female", "ageYears": 30, "lifeStage": "Adult", "heightCm": 165}}


func _run(npcs, seconds: float) -> void:
	for f in int(seconds * 30.0):
		npcs.advance(1.0 / 30.0, Vector3.ZERO, 60.0, false, false)


func test_who_dies_stays_on_the_ground_until_the_engine_takes_the_body() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.set_status(11.0, 1.0 / 3600.0, false)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 60}, "location": {"x": 6, "y": 13}, "currentAction": 0, "city": {"value": "city-a"}}]}))
	_run(npcs, 0.2)
	var actor = npcs.nodes[60]
	app.stream.delta_applied.emit(S.delta(11, {"npcRemoved": [{"value": 60}], "lyingUpserts": [_body(60, Vector2(6.5, 13.5))]}))
	check(not npcs.nodes.has(60), "saiu dos vivos")
	check(npcs.lying != null and npcs.lying.bodies.has(60) and npcs.lying.bodies[60].actor == actor, "é o mesmo boneco, caído")
	_run(npcs, 5.0)
	check(not npcs.lying.busy(), "assentado, nada roda por ele")
	check(is_instance_valid(actor) and actor.visible, "continua à vista")
	var middle: Vector3 = npcs.lying.bodies[60].body.middle()
	var floor_y: float = Grid.lift_at(middle.x, middle.z)
	check(middle.y - floor_y < 0.45, "deitado: %.2f" % (middle.y - floor_y))
	for p: Vector3 in npcs.lying.bodies[60].body.pts:
		check(p.y >= Grid.lift_at(p.x, p.z) - 0.01, "acima do chão: %.3f" % p.y)
	var off := Vector2(middle.x - 6.5 * Grid.CELL, middle.z - 13.5 * Grid.CELL).length() * Grid.cell_meters
	check(off < 1.5, "onde o motor o tem: %.2f m" % off)
	app.stream.delta_applied.emit(S.delta(11, {"lyingRemoved": [60]}))
	check(not npcs.lying.bodies.has(60), "levado")
	app.queue_free()


func test_who_dies_no_longer_counts_in_the_cell_they_left() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.set_status(11.0, 1.0 / 3600.0, false)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 62}, "location": {"x": 6, "y": 13}, "currentAction": 0, "city": {"value": "city-a"}}]}))
	_run(npcs, 0.2)
	var cell: Vector2i = npcs.nodes[62].cell
	npcs._departing[62] = cell # vai sair a pé: até partir, conta na célula de onde sai
	check(npcs.cell_members[cell].has(62), "conta na célula")
	app.stream.delta_applied.emit(S.delta(11, {"npcRemoved": [{"value": 62}], "lyingUpserts": [_body(62, Vector2(6.5, 13.5))]}))
	for at in npcs.cell_members:
		check(not npcs.cell_members[at].has(62), "o morto não conta mais em %s" % at)
	check(not npcs._departing.has(62), "nem espera a vez de sair")
	app.queue_free()


func test_without_the_word_of_the_engine_nobody_is_kept() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 61}, "location": {"x": 6, "y": 13}, "currentAction": 0, "city": {"value": "city-a"}}]}))
	app.stream.delta_applied.emit(S.delta(11, {"npcRemoved": [{"value": 61}]}))
	check(npcs.lying == null, "quem só saiu do escopo não vira corpo")
	app.queue_free()


func test_a_body_already_there_is_born_lying_and_out_of_the_frame() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"lyingUpserts": [_body(77, Vector2(8.5, 13.5), Vector2.ZERO)]}))
	check(npcs.lying.bodies.has(77) and not npcs.lying.bodies[77].actor.visible, "assenta fora da vista")
	_run(npcs, 2.0)
	check(not npcs.lying.busy() and npcs.lying.bodies[77].actor.visible, "aparece assentado")
	app.stream.delta_applied.emit(S.delta(11, {"lyingUpserts": [_body(78, Vector2(9.5, 13.5)).merged({"buildingId": 3})]}))
	check(not npcs.lying.bodies.has(78), "quem morreu dentro é do interior")
	app.queue_free()


## #1461: levado, o corpo não some: vai amortalhado no colo de quem o leva e acaba num túmulo com o nome.
func test_the_body_goes_in_someones_arms_and_ends_in_a_grave_with_the_name() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [{"id": {"value": 63}, "location": {"x": 6, "y": 13}, "currentAction": 0, "city": {"value": "city-a"}}], "lyingUpserts": [_body(77, Vector2(8.5, 13.5))]}))
	_run(npcs, 5.0)
	app.stream.delta_applied.emit(S.delta(11, {"lyingUpserts": [_body(77, Vector2(8.5, 13.5)).merged({"stage": "carried", "bearer": 63})]}))
	check(not npcs.lying.bodies.has(77), "saiu do chão")
	_run(npcs, 0.2)
	var shroud: Node3D = npcs.lying.sights.sights[77].node
	check(shroud.visible and shroud.global_position.distance_to(npcs.nodes[63].global_position) < 1.2, "no colo de quem o leva")
	check(npcs.nodes[63].carries, "que tem os braços ocupados")
	var street = npcs.nodes[63]
	var indoors = load("res://Scenes/npc_actor.gd").new()
	app.world_view.add_child(indoors)
	indoors.setup(63, Vector2i(9, 9), -1, null, {})
	indoors.place(Vector3(9.5, 0, 9.5) * Grid.CELL)
	npcs.figure_of = func(_id: int) -> Variant: return indoors
	street.visible = false
	app.stream.delta_applied.emit(S.delta(11, {"lyingUpserts": [_body(77, Vector2(8.5, 13.5)).merged({"stage": "carried", "bearer": 63, "buildingId": 9})]}))
	_run(npcs, 0.2)
	shroud = npcs.lying.sights.sights[77].node
	check(shroud.is_visible_in_tree() and shroud.global_position.distance_to(indoors.global_position) < 1.2, "na casa aberta, nos braços de quem se vê lá dentro")
	check(indoors.carries and not street.carries, "só esse tem os braços ocupados")
	indoors.visible = false
	_run(npcs, 0.2)
	check(not shroud.visible, "com a casa fechada, não se vê")
	npcs.figure_of = Callable()
	street.visible = true
	app.stream.delta_applied.emit(S.delta(11, {"lyingUpserts": [_body(77, Vector2(8.5, 13.5)).merged({"stage": "carried", "bearer": 63})]}))
	check(street.carries and not indoors.carries, "na rua de novo")
	indoors.free()
	app.stream.delta_applied.emit(S.delta(11, {"lyingUpserts": [_body(77, Vector2(10.5, 13.5)).merged({"stage": "grave", "marker": "stone"})]}))
	check(not npcs.nodes[63].carries and not npcs.lying.busy(), "braços livres, e nada roda pelo túmulo")
	var grave: Node3D = npcs.lying.sights.sights[77].node
	check(absf(grave.position.x - 10.5 * Grid.CELL) < 0.01, "onde o motor o tem")
	check(grave.get_children().any(func(n: Node) -> bool: return n is Label3D and n.text == "Ana"), "com o nome")
	app.stream.delta_applied.emit(S.delta(11, {"lyingRemoved": [77]}))
	check(npcs.lying.sights.sights.is_empty(), "e sai quando o motor o tira")
	app.queue_free()
