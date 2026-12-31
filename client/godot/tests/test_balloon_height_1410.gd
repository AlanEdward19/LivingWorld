extends "res://tests/test_base.gd"
## #1410: o balão (humor e ação) nasce logo acima da cabeça de agora: em adulto, criança, sentado e deitado; antes ficava a 1,8 unidade do
## chão (2,7 m), uns 90 cm acima da cabeça. A folga é medida do meio da cabeça ao ponto do texto, que o desenha para cima dele.

const NpcActor := preload("res://Scenes/npc_actor.gd")
const ActionLabels := preload("res://Store/action_labels.gd")

const SLEEP := 1
const IDLE := 5


func _body(action: int, size := 1.0, motion := "") -> Node3D:
	var labels := ActionLabels.new()
	labels.load_from([{"actionType": SLEEP, "label": "Dormindo"}, {"actionType": IDLE, "label": "À toa"}])
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(3, Vector2i(2, 2), action, labels)
	actor.scale = Vector3.ONE * size
	if motion != "":
		actor.set_use_motion(motion)
	actor.advance(0.5)
	actor.set_thought("", "Tranquilo", "8fd18f")
	return actor


func _check(actor: Node3D, who: String) -> void:
	var head: Vector3 = actor.global_transform * (actor._body.transform * actor._head.transform).origin
	var tag: Label3D = actor._mood_tag
	var gap: float = (tag.global_position.y - head.y) / actor.scale.y
	check(gap > 0.18 and gap < 0.3, "%s: o texto nasce logo acima da cabeça (folga %.2f do meio dela)" % [who, gap])
	check(Vector2(tag.global_position.x - head.x, tag.global_position.z - head.z).length() < 0.05, "%s: sobre a cabeça, não ao lado" % who)
	check(tag.offset.y > actor.THOUGHT_LINE_PX / 2.0, "%s: a linha inteira fica acima do ponto, sem cobrir o rosto" % who)
	actor.free()


func test_the_mood_sits_just_above_the_head_of_an_adult_and_of_a_child() -> void:
	_check(_body(IDLE), "adulto")
	_check(_body(IDLE, 0.6), "criança")
	_check(_body(IDLE, 1.12), "corpo alto")


func test_the_mood_follows_the_head_when_the_body_sits_or_lies_down() -> void:
	_check(_body(IDLE, 1.0, "sit"), "sentado")
	_check(_body(SLEEP), "deitado")


func test_the_action_line_stacks_above_the_mood_line() -> void:
	var actor := _body(IDLE)
	actor.set_thought("Tomar banho", "Tranquilo", "8fd18f")
	eq(actor._thought.position, actor._mood_tag.position, "as duas saem do mesmo ponto")
	eq(actor._thought.offset.y - actor._mood_tag.offset.y, actor.THOUGHT_LINE_PX, "a ação uma linha acima do humor")
	actor.free()
