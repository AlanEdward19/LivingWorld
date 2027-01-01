extends "res://tests/test_base.gd"
## #627/#616 (AD-407): dentro da célula e dentro de casa ninguém anda mais depressa que o passo do corpo. A ida ao lugar do uso (sentar,
## deitar, o posto; ir acudir) e o rearranjo de quem divide a célula andam no passo da pessoa (sem perna conhecida, 1,4 m/s) convertido
## pelo ritmo do relógio, como a troca de célula desde a #597: a 1× 1,5 m levam ~1 s (antes 0,5 s fixos, até 9 m/s); a 300× poucos quadros
## (antes os mesmos 0,5 s e 0,35 s reais, lentos demais para o mundo). O retrato da casa que chega de novo no meio da ida não teleporta.

const S := preload("res://tests/test_street_life.gd")
const U := preload("res://tests/test_use_motion.gd")
const Grid := preload("res://Scenes/grid.gd")
const WorldStore := preload("res://Store/world_store.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")

const H := 3600000
const FRAME := 1.0 / 30.0
const ONE_X := 1.0 / 3600.0 ## horas de mundo por segundo real a 1×
const FAST := 300.0 / 3600.0 ## 300×
const IDLE := 5


func _standing(id: int) -> Dictionary:
	return {"id": {"value": id}, "location": {"x": 0, "y": 3}, "currentAction": 2, "city": {"value": "city-a"}, "actionStartedAtMs": 10 * H}


## Três pessoas na mesma célula: a terceira chega e as outras duas se rearrumam. Devolve {id: [metros andados, segundos até parar]}.
func _rearrange(rate: float) -> Dictionary:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.set_status(11, rate, false)
	for id in [4, 5]:
		app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_standing(id)]}))
	for i in 90:
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
	var start := {4: npcs.nodes[4].position, 5: npcs.nodes[5].position}
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_standing(7)]}))
	var out := {4: [0.0, 0.0], 5: [0.0, 0.0]}
	for i in 90:
		npcs.advance(FRAME, Vector3.ZERO, 40.0, false, false)
		for id in out:
			if npcs.nodes[id].is_moving():
				out[id][1] = (i + 1) * FRAME
	for id in out:
		out[id][0] = NpcRenderer.ground_meters(start[id], npcs.nodes[id].position)
	app.queue_free()
	return out


func test_the_rearrangement_in_the_cell_walks_at_the_walking_pace_at_1x() -> void:
	var moves := await _rearrange(ONE_X)
	var longest := 0.0
	for id in moves:
		var meters: float = moves[id][0]
		var seconds: float = moves[id][1]
		longest = maxf(longest, meters)
		if meters < 0.1:
			continue
		check(seconds >= meters / 1.4 - FRAME and seconds <= meters / 1.4 + 2.0 * FRAME,
			"%d: %.2f m em ~%.2f s a 1,4 m/s (veio %.2f s = %.1f m/s)" % [id, meters, meters / 1.4, seconds, meters / maxf(seconds, 0.001)])
	check(longest > 0.8, "o rearranjo de ~0,9 m (a vaga do outro lado): o maior foi %.2f m" % longest)


func test_the_rearrangement_at_300x_takes_a_few_frames() -> void:
	var moves := await _rearrange(FAST)
	for id in moves:
		check(moves[id][1] <= 3.0 * FRAME, "%d: a 300× %.2f m em poucos quadros (veio %.2f s)" % [id, moves[id][0], moves[id][1]])


## A cadeira na sala de teste; o corpo a `meters` do lugar do uso, à toa. Devolve [view, actor, lugar do uso].
func _near_the_chair(rate: float, meters: float) -> Array:
	var u = U.new()
	u.tree = tree
	var chair: Dictionary = u._catalog().filter(func(d): return d.id == "chair")[0]
	var view: Node3D = u._view(chair, [u._occupant(7, IDLE, "chair", "meal")], 0)
	var actor = view.occupant_nodes[7]
	var seat: Vector3 = actor.position
	view.set_occupants([u._occupant(7, IDLE)])
	var renderer := NpcRenderer.new()
	renderer.clock.set_status(11, rate, false)
	view.pace_seconds = renderer.pace_seconds
	view.set_meta("renderer", renderer)
	actor.position = seat + Vector3(0, 0, Grid.units(meters))
	NpcActor.frozen = false
	view.set_occupants([u._occupant(7, IDLE, "chair", "meal")])
	return [view, actor, seat]


func _drop(view: Node3D) -> void:
	view.get_meta("renderer").free()
	view.free()


func test_the_body_walks_to_the_use_at_the_walking_pace_at_1x() -> void:
	var setup := _near_the_chair(ONE_X, 1.5)
	var actor = setup[1]
	check(actor.is_moving(), "vai andando até a cadeira")
	var seconds := 0.0
	var fastest := 0.0
	while actor.is_moving() and seconds < 5.0:
		var before: Vector3 = actor.position
		actor.advance(FRAME)
		seconds += FRAME
		fastest = maxf(fastest, NpcRenderer.ground_meters(before, actor.position) / FRAME)
	check(seconds > 0.95 and seconds < 1.2, "1,5 m até o uso em ~1,07 s a 1× (veio %.2f s; antes 0,5 s)" % seconds)
	check(fastest < 1.6, "nenhum quadro mais rápido que andar: %.2f m/s" % fastest)
	check(actor.position.distance_to(setup[2]) < 0.01, "chegou ao lugar do uso")
	_drop(setup[0])


func test_the_body_walks_to_the_use_in_a_few_frames_at_300x() -> void:
	var setup := _near_the_chair(FAST, 1.5)
	var actor = setup[1]
	var frames := 0
	while actor.is_moving() and frames < 60:
		actor.advance(FRAME)
		frames += 1
	check(frames >= 1 and frames <= 3, "a 300× 1,5 m são poucos quadros (vieram %d; antes 15)" % frames)
	_drop(setup[0])


func test_the_house_snapshot_again_mid_way_does_not_teleport_the_body_to_the_seat() -> void:
	var setup := _near_the_chair(ONE_X, 1.5)
	var view: Node3D = setup[0]
	var actor = setup[1]
	for i in 9: # 0,3 s: um quarto do caminho
		actor.advance(FRAME)
	var before: Vector3 = actor.position
	var yaw: float = actor.rotation.y
	var u = U.new()
	view.set_occupants([u._occupant(7, IDLE, "chair", "meal")]) # o quadro pode ser desenhado antes do passo seguinte
	check(actor.position.is_equal_approx(before), "segue de onde estava, sem aparecer na cadeira (saltou %.2f m)"
		% NpcRenderer.ground_meters(before, actor.position))
	check(is_equal_approx(actor.rotation.y, yaw), "e sem virar de estalo para a mesa")
	actor.advance(FRAME)
	check(actor.is_moving() and actor.position.distance_to(setup[2]) > 0.3, "ainda a caminho da cadeira")
	_drop(view)


## #600: a peça que o #1147 pôs no andar de cima: quem muda de andar para usá-la aparece no andar dela; andando em linha reta atravessaria o piso.
func test_the_body_from_another_floor_does_not_glide_through_the_floor_to_the_use() -> void:
	var setup := _near_the_chair(ONE_X, 0.5)
	var view: Node3D = setup[0]
	var actor = setup[1]
	var u = U.new()
	view.set_occupants([u._occupant(7, IDLE)])
	actor.position = setup[2] + Vector3(0, Grid.floor_height(), Grid.units(0.5))
	view.set_occupants([u._occupant(7, IDLE, "chair", "meal")])
	check(not actor.is_moving(), "sem deslizar de um andar ao outro")
	check(actor.position.distance_to(setup[2]) < 0.01, "no lugar do uso, no andar da peça (a %.2f)" % actor.position.distance_to(setup[2]))
	_drop(view)


## #1460: golpeado dentro de casa, foge correndo de célula em célula (sem aparecer na seguinte), e quem sai pela porta segue na rua de onde estava lá dentro.
func test_who_flees_indoors_runs_and_leaves_from_where_the_figure_was() -> void:
	var u = U.new()
	u.tree = tree
	var chair: Dictionary = u._catalog().filter(func(d): return d.id == "chair")[0]
	for combat: String in ["flee", ""]:
		var view: Node3D = u._view(chair, [u._occupant(7, IDLE)], 0)
		var store := WorldStore.new()
		store.npcs[7] = {"obs": {"combat": combat}}
		view.figure_context["store"] = store
		var actor = view.occupant_nodes[7]
		var from: Vector3 = actor.position
		var next: Dictionary = u._occupant(7, IDLE)
		next.localCell = {"x": 2, "y": 4}
		view.set_occupants([next])
		var goal := from + Vector3(0, 0, Grid.CELL)
		if combat == "":
			check(actor.position.distance_to(goal) < 0.01, "quem não está abalado fica como era")
		else:
			check(actor.position.distance_to(from) < 0.01, "ainda não chegou: vai correndo")
			var walked: float = NpcRenderer.ground_meters(from, goal) / 1.4
			u._settle(actor, walked * 0.7)
			check(actor.position.distance_to(goal) < 0.05, "e chega antes de quem anda")
		var last: Vector3 = actor.position
		view.set_occupants([])
		check(view.left_at.has(7) and view.left_at[7].distance_to(last) < 0.01, "a casa diz de onde ele saiu")
		view.queue_free()


func test_the_street_figure_goes_on_from_the_door_and_the_hidden_one_does_not_stagger() -> void:
	var app = await S.city_app(tree)
	var npcs = app.world_view.npcs
	npcs.clock.set_status(11, ONE_X, false)
	app.stream.delta_applied.emit(S.delta(11, {"npcUpserts": [_standing(4)]}))
	npcs.set_interior_hidden({4: true})
	var door: Vector3 = npcs.nodes[4].position + Vector3(Grid.CELL * 3.0, 0, 0)
	npcs.step_out(4, door)
	npcs.set_interior_hidden({})
	check(npcs.nodes[4].visible, "à vista na rua")
	check(npcs.nodes[4].position.distance_to(door) < 0.05, "de onde o de dentro estava")
	app.queue_free()
