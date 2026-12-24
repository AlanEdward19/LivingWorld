extends "res://tests/test_base.gd"
## #653 com #308: o que quem anda faz de lado (dar passagem, desviar, chegar ao lugar dele na célula) sobe e desce com a encosta, sem afundar
## nem flutuar; e parado na encosta ninguém escreve posição.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const RouteWalk := preload("res://Scenes/route_walk.gd")
const Grid := preload("res://Scenes/grid.gd")
const M := 1.5
const FRAME := 1.0 / 60.0
const NEAR := 0.001


class Counted extends "res://Scenes/npc_actor.gd":
	var writes := 0

	func _notification(what: int) -> void:
		if what == NOTIFICATION_LOCAL_TRANSFORM_CHANGED:
			writes += 1


func _hills(height_of: Callable) -> void:
	Grid.cell_meters = M
	var corners := PackedFloat32Array()
	for y in 21:
		for x in 21:
			corners.append(height_of.call(x, y))
	Grid.use_hills(corners.to_byte_array(), 20, 20)


func _slope(x: int, y: int) -> float:
	return 0.4 * x + 0.9 * y


func _body(cell: Vector2i) -> Counted:
	NpcActor.world_skips = false
	NpcActor.world_leaps = false
	NpcActor.world_rate = 0.0
	NpcActor.world_tick = 10.0
	var actor := Counted.new()
	tree.root.add_child(actor)
	actor.setup(7, cell, 4, null)
	actor.set_notify_local_transform(true)
	actor.ground_zone = {}
	actor.ground_probe = func(_at: Vector3) -> float: return NAN
	return actor


func _done(actor: Counted) -> void:
	actor.free()
	NpcActor.world_tick = 0.0
	Grid.clear_hills()


func _above(actor) -> float:
	return actor.position.y - Grid.lift_at(actor.position.x, actor.position.z)


func _run(actor: Counted, frames: int, tick := 0.0) -> float:
	var worst := 0.0
	for i in frames:
		NpcActor.world_tick += tick
		actor.advance_motion(FRAME)
		worst = maxf(worst, absf(_above(actor)))
	return worst


func test_giving_way_on_a_slope_neither_sinks_nor_floats_and_then_rests() -> void:
	_hills(_slope)
	var actor := _body(Vector2i(6, 6))
	_run(actor, 3)
	var home := actor.position
	actor.aside_goal = Vector3(0.0, 0, 0.4)
	check(_run(actor, 400) < NEAR, "ao afastar-se segue o chão")
	check(actor.position.z > home.z + 0.39 and actor.position.y > home.y + 0.2, "subiu a encosta com o passo (%.2f)" % (actor.position.y - home.y))
	actor.writes = 0
	_run(actor, 30)
	eq(actor.writes, 0, "parado na encosta: nada a escrever")
	check(actor.tick(FRAME, true, false), "e `tick` diz que está parado")
	actor.aside_goal = Vector3.ZERO
	check(_run(actor, 400) < NEAR and actor.position.is_equal_approx(home), "volta ao lugar")
	_done(actor)


func test_walking_dodging_and_arriving_at_the_post_follow_the_slope() -> void:
	_hills(_slope)
	var actor := _body(Vector2i(3, 6))
	actor.set_spread(Vector3(0.1, 0, 0.35))
	_run(actor, 200)
	actor.set_route(range(3, 13).map(func(x): return Vector2i(x, 6)), 10.0, 10.02)
	var worst := _run(actor, 60, 0.0001)
	actor.avoid_goal = Vector3(0, 0, 0.6)
	worst = maxf(worst, _run(actor, 60, 0.0001))
	check(actor.position.z > 6.9, "desviou (%.2f)" % actor.position.z)
	actor.avoid_goal = Vector3.ZERO
	worst = maxf(worst, _run(actor, 300, 0.0001))
	check(worst < NEAR, "em toda a ida os pés ficam no chão (%.4f)" % worst)
	var post := Grid.on_ground(Grid.to_world(Vector2i(12, 6)) + actor.spread)
	check(actor.walk.done and actor.position.distance_to(post) < 0.01, "no lugar dele na célula, no chão dali (%s, %s)" % [actor.position, post])
	actor.writes = 0
	_run(actor, 30)
	eq(actor.writes, 0, "chegou: nada a escrever")
	_done(actor)


## O lote nivelado no meio da ida: o trecho guardado (`_enter`) é refeito com as alturas novas.
func test_the_ground_that_changes_during_the_walk_is_followed() -> void:
	_hills(_slope)
	var actor := _body(Vector2i(3, 6))
	actor.set_route(range(3, 13).map(func(x): return Vector2i(x, 6)), 10.0, 10.02)
	_run(actor, 60, 0.0001)
	var kept := actor.heights_above()
	_hills(func(x: int, y: int) -> float: return _slope(x, y) if x < 5 else 2.0 + 0.2 * y)
	actor.stand_above(kept)
	check(_run(actor, 200, 0.0001) < NEAR, "segue o chão novo")
	check(absf(actor.walk.heading.y) < NEAR, "e o rumo do trecho é o de agora (%.3f)" % actor.walk.heading.y)
	_done(actor)


## Quem já chegou pela rota e descansa: o chão muda por baixo dele, e ele fica no chão novo também no quadro seguinte e ao retomar.
func test_who_arrived_and_rests_follows_the_ground_that_changes() -> void:
	_hills(_slope)
	var actor := _body(Vector2i(3, 6))
	actor.set_route(range(3, 13).map(func(x): return Vector2i(x, 6)), 10.0, 10.02)
	_run(actor, 420, 0.0001)
	check(actor.walk != null and actor.walk.done, "chegou, e a rota segue com ele")
	actor.writes = 0
	_run(actor, 20, 0.0001)
	eq(actor.writes, 0, "descansa")
	var kept := actor.heights_above()
	_hills(func(x: int, y: int) -> float: return 2.0 + 0.2 * x + 0.1 * y)
	actor.stand_above(kept)
	check(_run(actor, 60, 0.0001) < NEAR, "fica no chão novo, também com a rota já acabada (%.3f)" % _above(actor))
	_done(actor)


## Dois na mesma rua, em ladeira, estão ao mesmo nível; quem está no telhado, não.
func test_two_people_on_the_same_slope_are_on_the_same_level() -> void:
	_hills(_slope)
	var low := Grid.to_world(Vector2i(6, 4))
	var high := Grid.to_world(Vector2i(6, 8))
	check(absf(high.y - low.y) > Grid.units(NpcRenderer.LEVEL_M), "controle: a altura absoluta dos dois difere mais que um nível")
	check(absf(NpcRenderer._height(high) - NpcRenderer._height(low)) < NEAR, "acima do chão, nada")
	check(absf(NpcRenderer._height(Grid.to_world(Vector2i(6, 4), 2.0)) - NpcRenderer._height(low)) > Grid.units(NpcRenderer.LEVEL_M), "quem está no telhado, sim")
	Grid.clear_hills()


## O mundo plano: as mesmas posições, sem nenhuma conta de altura.
func test_the_flat_world_is_the_same() -> void:
	Grid.clear_hills()
	Grid.cell_meters = M
	var walk := RouteWalk.new()
	check(walk.setup([Vector2i(1, 1), Vector2i(2, 1), Vector2i(3, 2)], 0.0, 1.0, Grid.to_world(Vector2i(1, 1))), "monta")
	check(walk.ground.is_empty(), "sem alturas guardadas")
	walk.step(0.5)
	eq(walk.position.y, 0.0, "no plano")
