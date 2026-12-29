extends "res://tests/test_base.gd"
## #1188: a medida da mão na peça (`test_grips_1188.gd`) no corpo novo, com a palma e o tronco de cada pessoa.

const PersonSkin := preload("res://Scenes/people/person_skin.gd")


class NewBody extends "res://tests/test_grips_1188.gd":
	func _dress(actor) -> void:
		actor.skin = PersonSkin.put_on(actor)


func _run(what: String) -> void:
	var m := NewBody.new()
	m.tree = tree
	m.call(what, true)
	for f in m.failures:
		check(false, f)


func test_the_tool_is_in_the_hand_of_the_new_body() -> void:
	_run("_measure")


func test_what_is_carried_is_in_the_hand_of_the_new_body() -> void:
	_run("_carry")


## O que o corpo faz depois da pose e o que se faz com carga: a palma desta pessoa continua na peça.
class NewMoves extends "res://tests/test_grips_moves_1188.gd":
	func _init() -> void:
		kit = NewBody.new()


func test_what_is_held_follows_the_new_body_too() -> void:
	for what: String in ["test_staggering_flying_and_getting_up_keep_it_in_the_hand", "test_in_a_paused_world_the_piece_that_arrives_is_in_the_hand", "test_who_works_with_a_load_sets_it_down_or_keeps_it_in_the_other_hand"]:
		var m := NewMoves.new()
		m.tree = tree
		m.call(what)
		for f in m.failures:
			check(false, f)
