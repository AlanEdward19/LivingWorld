extends "res://tests/test_base.gd"
## #1361: a rajada que chega depois de quem corre: atraso pela distância, volta ao repouso, no relógio do mundo, e nada sem corredor.

const Scene := preload("res://Scenes/dev/speed_scene.gd")
const Gusts := preload("res://Scenes/speed/speed_gusts.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")


func _street() -> Scene:
	var scene := Scene.new()
	scene.build(tree, "")
	scene.add(1, Vector2(2, 8))
	scene.add(2, Vector2(12, 8.7)) # ao lado do caminho
	scene.add(3, Vector2(12, 9.9)) # um pouco mais longe
	scene.add(4, Vector2(12, 16)) # do outro lado da rua
	return scene


func _gusts(scene) -> Node:
	return scene.world_view.get_node_or_null("SpeedGusts")


func _one(scene, id: int) -> Variant:
	var gusts := _gusts(scene)
	return gusts.swept.get(scene.world_view.npc_nodes[id].get_instance_id()) if gusts != null else null


func test_the_air_arrives_later_the_farther_it_goes_and_everything_rests_again() -> void:
	var scene := _street()
	var hem: MeshInstance3D = scene.world_view.npc_nodes[2]._rig._hem
	var cloth := hem.material_override
	for i in 60:
		scene.run(Vector2.RIGHT, 1.4, 1.0)
	check(_gusts(scene) == null, "sem corredor, nó nenhum")
	var near: Variant = null
	var mid: Variant = null
	var began := NAN
	for i in 200:
		scene.run(Vector2.RIGHT, 28.0, 0.5)
		if near == null and _one(scene, 2) != null:
			near = _one(scene, 2).duplicate()
			began = _gusts(scene).now
			mid = _one(scene, 3).duplicate()
			break
	check(near != null and mid != null, "quem está perto do caminho a recebe")
	if near == null or mid == null:
		scene.free_all()
		return
	check(near.at > began and mid.at > near.at + 0.05, "chega depois do corredor, e mais tarde a quem está mais longe: %.2f e %.2f s" % [near.at - began, mid.at - began])
	check(near.way.x > 0.0 and near.way.length() > mid.way.length() * 1.2, "puxa para onde ele foi, mais forte de perto: %.2f e %.2f" % [near.way.length(), mid.way.length()])
	check(_one(scene, 4) == null, "do outro lado da rua, nada")
	check(hem.material_override == cloth, "o material da pessoa é o dela o tempo todo")
	check(Gusts.parts_of(scene.world_view.npc_nodes[2]).any(func(part: Array) -> bool: return part[0] == hem and part[1].z > 0.05), "a barra da roupa voa")
	for i in 400:
		scene.run(Vector2.ZERO, 0.0, 1.0)
		await tree.process_frame
	check(_gusts(scene) == null, "passou: o nó se desfaz")
	scene.free_all()


func test_the_cloth_pulls_swings_back_and_rests_in_about_a_second() -> void:
	eq(Gusts.swing(-0.1), 0.0, "antes de chegar, parado")
	var top := 0.0
	var low := 0.0
	for i in 140:
		top = maxf(top, Gusts.swing(i * 0.01))
		low = minf(low, Gusts.swing(i * 0.01))
	check(top > 0.8 and top < 1.1 and low < -0.15 and low > -0.5, "puxa e volta passando um pouco: %.2f e %.2f" % [top, low])
	check(absf(Gusts.swing(1.0)) < 0.05 and Gusts.swing(1.4) == 0.0, "em um segundo está quase quieto: %.3f" % Gusts.swing(1.0))
	var shader := FileAccess.get_file_as_string("res://shaders/speed/gust.gdshaderinc")
	check(shader.contains("2.0 * (1.0 - exp(-14.0 * t)) * exp(-3.2 * t) * cos(5.0 * t) * (1.0 - smoothstep(1.0, 1.4, t))"), "a placa faz a mesma conta")


func test_in_a_world_almost_still_the_cloth_waits_and_answers_when_time_comes_back() -> void:
	var scene := _street()
	for i in 2400: # #1361: o mundo já fica devagar no primeiro quadro: até ela são mais quadros de quem corre
		scene.run(Vector2.RIGHT, 28.0, 0.02)
		if _one(scene, 2) != null:
			break
	check(_one(scene, 2) != null, "passou por ela")
	if _one(scene, 2) == null:
		scene.free_all()
		return
	var at: float = _one(scene, 2).at
	for i in 60: # um segundo de quem corre
		scene.run(Vector2.RIGHT, 28.0, 0.02)
	check(Gusts.swing(_gusts(scene).now - at) < 0.1, "um segundo depois, para ele, o pano mal começou: %.3f" % Gusts.swing(_gusts(scene).now - at))
	var most := 0.0
	for i in 60: # freou: o tempo volta
		scene.run(Vector2.ZERO, 0.0, 1.0)
		if _gusts(scene) != null:
			most = maxf(most, Gusts.swing(_gusts(scene).now - at))
	check(most > 0.8, "o tempo volta e o pano reage de uma vez: %.2f" % most)
	scene.free_all()


func test_the_cloth_of_the_runner_streams_behind_and_goes_on_when_he_brakes() -> void:
	var scene := _street()
	for i in 90:
		scene.run(Vector2.RIGHT, 28.0, 0.5)
	var mine: Dictionary = _gusts(scene)._runners.values()[0]
	check(mine.pull.x < -0.5 and not mine.parts.is_empty(), "para trás na corrida: %.2f" % mine.pull.x)
	var ahead := 0.0
	for i in 40:
		scene.run(Vector2.RIGHT, maxf(28.0 - i * 2.0, 0.0), 1.0)
		if _gusts(scene) != null and not _gusts(scene)._runners.is_empty():
			ahead = maxf(ahead, _gusts(scene)._runners.values()[0].pull.x)
	check(ahead > 0.2, "segue adiante na freada: %.2f" % ahead)
	scene.free_all()
