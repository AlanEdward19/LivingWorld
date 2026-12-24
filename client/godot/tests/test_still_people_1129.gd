extends "res://tests/test_base.gd"
## #1129: no mundo a 1 h por segundo o véu do pulo (#782) fica ligado o tempo todo. Quem está parado não paga por ele: não passa pela
## conta do pulo nem reescreve a transformação do corpo; quem some e volta troca a transparência em poucos degraus.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const SkipVeil := preload("res://Scenes/skip_veil.gd")
const Grid := preload("res://Scenes/grid.gd")
const FRAME := 1.0 / 160.0


class Counted extends "res://Scenes/npc_actor.gd":
	var looks := 0 ## vezes que a conta do pulo olhou este boneco
	var writes := 0 ## vezes que a transformação dele foi escrita

	func trip_left() -> float:
		looks += 1
		return super()

	func _notification(what: int) -> void:
		if what == NOTIFICATION_LOCAL_TRANSFORM_CHANGED:
			writes += 1


func _body() -> Counted:
	var actor := Counted.new()
	tree.root.add_child(actor)
	actor.setup(7, Vector2i(2, 2), 4, null)
	actor.set_notify_local_transform(true)
	NpcActor.world_tick = 10.0
	NpcActor.world_skips = true
	NpcActor.world_leaps = true
	return actor


func _done(actor: Counted) -> void:
	NpcActor.world_skips = false
	NpcActor.world_leaps = false
	NpcActor.world_tick = 0.0
	actor.free()


func _run(actor: Counted, frames: int) -> void:
	for i in frames:
		actor.advance_motion(FRAME)


func _row(from_x: int, to_x: int) -> Array:
	return range(from_x, to_x + 1).map(func(x): return Vector2i(x, 2))


func test_who_stands_still_does_not_pay_for_the_skip() -> void:
	var actor := _body()
	_run(actor, 30)
	eq(actor.looks, 0, "parado: a conta do pulo não o olha")
	eq(actor.writes, 0, "nem a transformação dele é escrita")
	actor.move_to(Vector2i(40, 2), 0.1)
	_run(actor, 1)
	check(actor.looks > 0 and actor.veil != null, "quem teria de saltar é olhado, e some")
	_done(actor)


func test_who_finished_the_route_does_not_pay_either() -> void:
	var actor := _body()
	actor.set_route(_row(2, 40), 9.0, 9.9)
	_run(actor, 400) # some, espera e volta, com o mundo ainda correndo
	check(actor.veil == null and actor.visible and actor.walk.done, "de volta à vista no fim da rota")
	actor.looks = 0
	actor.writes = 0
	_run(actor, 30)
	eq(actor.looks, 0, "a rota acabada não é conta a fazer")
	eq(actor.writes, 0, "nem transformação a escrever")
	NpcActor.world_tick = 9.5 # o relógio do mundo voltou: a rota deixou de estar acabada
	var stood := actor.position
	_run(actor, 1)
	check(actor.looks > 0 and actor.veil != null and actor.position.is_equal_approx(stood), "e aí some em vez de saltar")
	_done(actor)


func test_the_fade_takes_few_steps_and_ends_whole() -> void:
	var actor := _body()
	actor.move_to(Vector2i(40, 2), 0.1)
	var seen := {}
	for i in 400:
		actor.advance_motion(FRAME)
		seen[actor._torso.transparency] = true
	check(seen.size() > 3 and seen.size() <= int(SkipVeil.FADE_STEPS) + 1, "%d valores de transparência" % seen.size())
	check(actor.veil == null, "voltou")
	for part in actor.find_children("*", "GeometryInstance3D", true, false):
		eq(part.transparency, 0.0, "inteiro: %s" % part.name)
	_done(actor)


## Uma rota inteira que cabe num quadro só, com a pessoa voltando à vista: acaba no quadro em que começa, e ainda assim é um salto.
func test_a_route_done_in_one_frame_while_coming_back_is_a_leap() -> void:
	var actor := _body()
	actor.move_to(Vector2i(12, 2), 0.1)
	for i in 400:
		actor.advance_motion(FRAME)
		if actor.veil != null and actor.veil.phase == SkipVeil.IN:
			break
	check(actor.veil != null and actor.veil.phase == SkipVeil.IN, "voltando à vista")
	var stood := actor.position
	actor.set_route(_row(12, 40), 9.0, 9.9)
	_run(actor, 1)
	check(actor.veil != null and actor.veil.phase == SkipVeil.OUT and actor.position.is_equal_approx(stood), "some de onde estava em vez de saltar")
	_done(actor)


## No jogo há a sonda do chão: parado no plano não a consulta nem refaz conta; o que muda nele, ou no terreno, vale no quadro seguinte.
func test_who_is_settled_wakes_up_when_anything_changes() -> void:
	var actor := _body()
	NpcActor.world_skips = false # também fora do pulo
	NpcActor.world_leaps = false
	var zone := {Vector2i(9, 9): true}
	actor.ground_zone = zone
	actor.ground_probe = func(_at: Vector3) -> float: return -0.2
	_run(actor, 3)
	check(actor._calm and actor.position.y == 0.0, "parado no plano: assentado")
	actor.writes = 0
	_run(actor, 30)
	eq(actor.writes, 0, "e nada a escrever")
	zone[Vector2i(2, 2)] = true # o terreno entrou e a célula dele é a margem
	actor._frozen_at = Vector3.INF
	_run(actor, 1)
	check(actor.position.y < -0.1 and not actor._calm, "desce para o chão medido (%.2f)" % actor.position.y)
	zone.erase(Vector2i(2, 2))
	_run(actor, 3)
	check(actor.position.y == 0.0 and actor._calm, "e volta ao plano")
	actor.rotation.y = 1.0
	_run(actor, 2)
	check(actor._calm and actor._calm_at == actor.transform, "virou: assenta de novo como ficou")
	actor.move_to(Vector2i(3, 2), 0.1)
	_run(actor, 8)
	check(actor.position.x > 2.6, "e sai do lugar quando há passo a dar")
	_done(actor)


## No plano, com a sonda do chão e fora do pulo: assentado, `advance_motion` sai logo na primeira conta.
func _settled_body() -> Counted:
	var actor := _body()
	NpcActor.world_skips = false
	NpcActor.world_leaps = false
	NpcActor.world_rate = 0.0 # sem relógio: um segundo de quadro é um segundo de mundo
	actor.ground_zone = {}
	actor.ground_probe = func(_at: Vector3) -> float: return NAN
	_run(actor, 3)
	return actor


func _rests(actor: Counted, why: String) -> void:
	actor.writes = 0
	_run(actor, 30)
	check(actor._calm, "%s: assentado" % why)
	eq(actor.writes, 0, "%s: nada a escrever" % why)


## #653: dar passagem é desenho por cima do lugar dele: anda, para sem escrever nada, e volta quando já não é preciso.
func test_who_gave_way_rests_there_and_comes_back() -> void:
	var actor := _settled_body()
	var home := actor.position
	_rests(actor, "no lugar dele")
	actor.aside_goal = Vector3(0.2, 0, 0)
	_run(actor, 1)
	check(actor.position.x > home.x and actor.position.x < home.x + 0.1, "começa a afastar-se, sem saltar (%.3f)" % (actor.position.x - home.x))
	_run(actor, 400)
	check(actor.position.is_equal_approx(home + Vector3(0.2, 0, 0)), "deu passagem")
	_rests(actor, "a dar passagem")
	actor.aside_goal = Vector3.ZERO
	_run(actor, 400)
	check(actor.position.is_equal_approx(home), "voltou ao lugar")
	_rests(actor, "de volta")
	_done(actor)


## #653: a chegada ao lugar dele na célula: parado ali não escreve nada, e tudo o que muda a rota ou o lugar o põe de novo a andar.
func test_who_arrived_at_the_post_rests_and_wakes_up_with_the_route() -> void:
	var actor := _settled_body()
	actor.set_spread(Vector3(0.2, 0, 0.1))
	actor.set_route(_row(2, 6), 10.0, 10.01)
	for i in 60:
		NpcActor.world_tick += 0.0002
		_run(actor, 1)
	_run(actor, 400)
	var post := Grid.to_world(Vector2i(6, 2)) + actor.spread
	check(actor.walk.done and actor.position.is_equal_approx(post), "no posto")
	check(actor.at_rest(), "parado no ponto desenhado, que não é o da rota")
	_rests(actor, "no posto")
	actor.aside_goal = Vector3(0, 0, 0.2)
	_run(actor, 400)
	check(actor.position.is_equal_approx(post + Vector3(0, 0, 0.2)), "dá passagem no fim da rota")
	_rests(actor, "a dar passagem no posto")
	actor.aside_goal = Vector3.ZERO
	_run(actor, 400)
	actor.set_spread(Vector3(-0.2, 0, 0))
	_run(actor, 400)
	post = Grid.to_world(Vector2i(6, 2)) + actor.spread
	check(actor.position.is_equal_approx(post), "outro lugar na mesma célula")
	_rests(actor, "no lugar novo")
	actor.walk.from_tick = NpcActor.world_tick - 0.005 # a hora da rota mudou (`npc_renderer._keep_place`): já não chegou
	_run(actor, 1)
	check(not actor.walk.done and actor.position.distance_to(post) > 0.5, "a chegada vista antes não o prende")
	NpcActor.world_tick += 0.02
	_run(actor, 400)
	_rests(actor, "chegou outra vez")
	actor.frozen = true # a rota chega com o mundo em pausa, e o relógio volta a andar
	actor.set_route(range(6, 1, -1).map(func(x): return Vector2i(x, 2)), NpcActor.world_tick, NpcActor.world_tick + 0.01)
	_run(actor, 5)
	check(actor.position.is_equal_approx(post), "em pausa não anda")
	actor.frozen = false
	NpcActor.world_tick += 0.005
	_run(actor, 1)
	check(actor.position.x < post.x - 0.5, "e ao retomar segue a rota nova")
	_done(actor)


## #653: na cidade é `tick` que pergunta se a pessoa está parada; a resposta poupa a chamada do movimento, e tudo o que a acorda ainda a acorda.
func test_tick_says_who_rests_and_any_change_wakes_them() -> void:
	var actor := _settled_body()
	actor.writes = 0
	check(actor.tick(FRAME, true, false) and actor.tick(FRAME, false, false), "parado: diz que sim, perto e longe")
	eq(actor.writes, 0, "e nada a escrever")
	actor.aside_goal = Vector3(0.2, 0, 0)
	check(not actor.tick(FRAME, true, false) and actor.position.x > actor._to.x, "dá passagem: anda")
	actor.aside_goal = Vector3.ZERO
	for i in 400:
		actor.tick(FRAME, true, false)
	check(actor.tick(FRAME, true, false), "voltou a parar")
	actor._frozen_at = Vector3.INF
	check(not actor.tick(FRAME, true, false), "o terreno mudou: volta a olhar o chão")
	actor.tick(FRAME, true, false)
	actor.set_route(_row(2, 6), NpcActor.world_tick, NpcActor.world_tick + 0.01)
	check(not actor.tick(FRAME, true, false), "com rota não está parado")
	_done(actor)


## #653: longe da margem a pergunta pelo relevo é feita uma vez por célula. O relevo que chega (`world_view._reground`) e a célula ao lado dele valem logo.
func test_who_walks_on_dry_ground_asks_once_per_cell_and_still_finds_the_bank() -> void:
	var actor := _body()
	NpcActor.world_skips = false
	NpcActor.world_leaps = false
	var zone := {Vector2i(9, 2): true}
	actor.ground_zone = zone
	actor.ground_probe = func(_at: Vector3) -> float: return -0.2
	actor.set_route(_row(2, 12), 10.0, 10.1)
	var dry := 0
	while actor.position.x < 5.0:
		NpcActor.world_tick += 0.0005
		_run(actor, 1)
		dry += int(actor._dry_cell == Grid.to_cell(actor.position))
	check(dry > 10 and actor.position.y == 0.0, "na rua: %d quadros sem perguntar" % dry)
	while actor.position.x < 9.4:
		NpcActor.world_tick += 0.0002
		_run(actor, 1)
		if Grid.to_cell(actor.position).x >= 8:
			eq(actor._dry_cell, NpcActor.NO_CELL, "ao lado da margem pergunta em todo quadro")
	check(actor.position.y < -0.1, "na margem pisa no chão medido (%.2f)" % actor.position.y)
	zone.clear()
	_run(actor, 3)
	check(actor.position.y == 0.0, "sem relevo, de volta ao plano")
	zone[Grid.to_cell(actor.position)] = true
	actor._frozen_at = Vector3.INF
	_run(actor, 1)
	check(actor.position.y < -0.1, "o relevo que chega na célula seca vale no quadro seguinte (%.2f)" % actor.position.y)
	_done(actor)
