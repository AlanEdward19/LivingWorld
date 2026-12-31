extends "res://tests/test_base.gd"
## #1361: quem viu passar reage como o motor disse, uma vez só, olha para o caminho, e o chapéu que o vento levou volta para a cabeça.

const Scene := preload("res://Scenes/dev/speed_scene.gd")
const Notice := preload("res://Scenes/speed/speed_notice.gd")


func _street() -> Scene:
	var scene := Scene.new()
	scene.build(tree, "")
	scene.add(1, Vector2(2, 8))
	scene.add(2, Vector2(12, 8.7))
	return scene


func _said(kind: String, at: float, more := {}) -> Dictionary:
	return {"kind": kind, "x": 14.0, "y": 8.0, "atMs": at}.merged(more)


func test_each_reaction_has_its_own_body_and_plays_once() -> void:
	var scene := _street()
	var actor = scene.world_view.npc_nodes[2]
	Notice.tell(scene.world_view, actor, _said("startle", 1000.0))
	eq(actor.defense_playing(), "recoil", "o susto dá um passo atrás")
	check(actor.glancing() and actor.gaze_at.x > 13.0, "olha para onde passou")
	actor._clock += 3.0
	Notice.tell(scene.world_view, actor, _said("startle", 1000.0))
	eq(actor.defense_playing(), "", "o mesmo aviso não repete o susto")
	check(not actor.glancing(), "e a cabeça volta")
	Notice.tell(scene.world_view, actor, _said("fear", 9000.0))
	eq(actor.defense_playing(), "block", "o medo ergue os braços")
	check(scene.world_view.get_node_or_null("SpeedNotice") == null, "sem chapéu nem comentário, nó nenhum")
	scene.free_all()


func test_the_hat_flies_lands_and_comes_back() -> void:
	var scene := _street()
	var actor = scene.world_view.npc_nodes[2]
	actor.look["outfit"] = 0
	actor._set_hat("straw")
	check(actor._hat != null and actor._hat.visible, "tem chapéu")
	Notice.tell(scene.world_view, actor, _said("startle", 1000.0, {"gust": true, "talks": true}))
	var mine = scene.world_view.get_node("SpeedNotice")
	check(not actor._hat.visible, "o vento o levou")
	var flying: Node3D = mine._hats[0].node
	var head := flying.global_position.y
	mine.step(0.2)
	check(flying.global_position.y > head - 0.2, "sai pelo alto")
	mine.step(1.0)
	check(flying.global_position.y < actor.global_position.y + 0.1, "assenta no chão: %.2f" % flying.global_position.y)
	check(flying.global_position.distance_to(actor.global_position) < 2.5, "perto do dono")
	mine.step(0.5)
	eq(actor.gesture_playing(), "talk", "depois comenta")
	mine.step(3.0)
	check(actor._hat.visible, "e ele o põe de volta")
	scene.free_all()
