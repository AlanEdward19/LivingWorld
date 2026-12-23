extends "res://tests/test_base.gd"
## #1129: no mundo a 1 h por segundo o véu do pulo (#782) fica ligado o tempo todo. Quem está parado não paga por ele: não passa pela
## conta do pulo nem reescreve a transformação do corpo; quem some e volta troca a transparência em poucos degraus.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const SkipVeil := preload("res://Scenes/skip_veil.gd")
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
