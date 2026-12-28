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
