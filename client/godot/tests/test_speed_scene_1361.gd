extends "res://tests/test_base.gd"
## #1361: o que a cena de quem corre a toda não pode mostrar: o corpo some na freada, o anel fica para trás, a árvore tapa a vista.

const Fall := preload("res://Scenes/dev/fall_scene.gd")
const People := preload("res://Scenes/loose/loose_people.gd")
const Path := preload("res://Scenes/loose/loose_path.gd")
const Wire := preload("res://Scenes/loose/loose_wire.gd")
const Hud := preload("res://Scenes/player_hud.gd")
const Body := preload("res://Scenes/player_body.gd")
const Ring := preload("res://Scenes/aim_highlight.gd")
const Rig := preload("res://Scenes/camera_rig.gd")
const Veil := preload("res://Scenes/render/arm_veil.gd")
const Streaks := preload("res://Scenes/speed/speed_streaks.gd")
const Grid := preload("res://Scenes/grid.gd")

const FRAME := 1.0 / 60.0


## A freada a 190 m/s: a notícia do motor chega com o corpo já metros adiante; ele corre até lá em vez de saltar.
func test_the_braking_body_never_jumps() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var actor := scene.add(1, Vector2(4.5, 4.5))
	var people = scene.people
	var from: Vector3 = actor.position
	var start: float = scene.clock - 60.0
	var raw := {"how": "step", "cause": "skid", "startMs": start, "landMs": start + 300.0, "upMs": start + 300.0, "wayY": 1, "x": 4.5, "y": 4.5, "h": 0, "speed": 190,
		"legs": [{"kind": "slide", "endMs": start + 300.0, "x": 4.5, "y": 18.0, "h": 0}]}
	people.observe(1, actor, Path.parse(raw), scene.clock)
	var first := (Path.at(Path.parse(raw), scene.clock).at as Vector2).y * Grid.CELL - from.z
	check(first > People.JUMP_U * 0.5, "a notícia chega atrasada: %.1f u" % first)
	check(first > People.JUMP_U, "além do que se alcançava antes")
	people.step(FRAME * 0.1, scene.clock)
	check(actor.position.distance_to(from) < first * 0.5, "o corpo não salta: andou %.1f de %.1f u" % [actor.position.distance_to(from), first])
	scene.free_all()


## O corredor que outro jogador vê vem um trecho atrás do motor: ao cair ou ser lançado, vai até lá em vez de saltar. Quem o motor põe noutro lugar aparece lá.
func test_the_runner_another_sees_falls_without_a_jump() -> void:
	for case: Array in [[11.0, 11.0, true], [11.0, 13.5, true], [11.0, 40.0, false], [0.0, 8.0, false]]:
		var scene := Fall.new()
		scene.build(tree)
		var actor := scene.add(1, Vector2(4.5, 4.5))
		var from: Vector3 = actor.position
		if case[0] > 0.0:
			actor.dash_to(Vector2i(4, 4 + int(case[0] / Grid.CELL)), 1.0 / 3600.0)
		var y: float = 4.5 + case[1] / Grid.CELL
		var raw := {"how": "fall", "cause": "trip", "startMs": scene.clock, "landMs": scene.clock + 300.0, "upMs": scene.clock + 3000.0, "wayY": 1, "x": 4.5, "y": y, "h": 0, "speed": 12,
			"legs": [{"kind": "slide", "endMs": scene.clock + 300.0, "x": 4.5, "y": y + 1.0, "h": 0}]}
		scene.people.observe(1, actor, Path.parse(raw), scene.clock)
		scene.people.step(FRAME, scene.clock)
		var moved: float = actor.position.distance_to(from)
		check((moved < case[1] * 0.25) == case[2], "trecho de %.0f, notícia a %.1f u: andou %.1f no quadro" % [case[0], case[1], moved])
		scene.free_all()


class App:
	var player_hud
	var settings = null


## A pose que o motor mediu antes de o impacto acabar ainda tem o corpo no começo da freada: não o puxa de volta.
func test_an_old_pose_does_not_pull_the_body_back() -> void:
	var hud := Hud.new()
	hud.npc_id = 7
	hud.is_active = true
	hud.body = Body.new()
	hud.body.pos = Vector2(4.5, 9.0)
	hud.fine = hud.body.pos
	var app := App.new()
	app.player_hud = hud
	Wire._carry(app, 7, Vector2(4.5, 18.5), 10300.0)
	hud.apply_pose({"atMs": 10250, "fx": 4.5, "fy": 9.0, "speedMps": 0.0})
	check(hud.fine.distance_to(Vector2(4.5, 18.5)) < 0.01, "ficou onde a freada acabou: %s" % hud.fine)
	hud.apply_pose({"atMs": 10400, "fx": 4.5, "fy": 9.0, "speedMps": 0.0})
	check(hud.fine.distance_to(Vector2(4.5, 9.0)) < 0.01, "a de depois manda: %s" % hud.fine)
	Wire._carry(app, 7, Vector2(4.5, 18.5), 900000.0)
	hud.apply_pose({"atMs": 10500, "fx": 4.5, "fy": 9.0, "speedMps": 0.0})
	check(hud.fine.distance_to(Vector2(4.5, 9.0)) < 0.01, "a hora de outro mundo não prende o corpo")
	hud.free()


## O corpo de quem joga nunca vira o borrão que os outros veem.
func test_the_players_own_body_is_never_a_blur() -> void:
	var scene := Fall.new()
	scene.build(tree)
	var actor := scene.add(1, Vector2(4.5, 4.5))
	var streaks := Streaks.new(scene.holder)
	streaks.observe(1, actor, true)
	check(streaks._runs.has(1), "o de outro corre em borrão")
	actor.driven = true
	streaks.observe(1, actor, true)
	check(not streaks._runs.has(1) and not actor.blurred and actor.visible, "ao ser conduzido, volta inteiro")
	streaks.clear()
	scene.free_all()


func test_the_aim_ring_goes_with_who_is_aimed_at() -> void:
	var ring := Ring.new()
	tree.root.add_child(ring)
	var who := Node3D.new()
	tree.root.add_child(who)
	ring.show_at("person", 3, Ring.spot(Vector2.ZERO, who.position, 0.0), who)
	who.position = Vector3(9, 0, 4)
	ring._process(FRAME)
	check(ring.position.distance_to(Vector3(9, 0.05, 4)) < 0.001, "o anel vai junto: %s" % ring.position)
	ring.clear()
	check(ring.body == null, "e solta quem não é mais o alvo")
	ring.free()
	who.free()


## A árvore só se abre na 3ª pessoa, até o corpo; de cima e na 1ª pessoa fica inteira.
func test_the_trees_open_between_the_camera_and_the_body() -> void:
	var rig := Rig.new()
	tree.root.add_child(rig)
	var who := Node3D.new()
	tree.root.add_child(who)
	rig.set_mode(Rig.THIRD)
	rig.follow(who)
	for i in 30:
		rig._process(FRAME)
	check(Veil.told() > 1.5 and Veil.told() < 6.0, "a distância da câmera ao corpo: %.2f" % Veil.told())
	rig.set_mode(Rig.FIRST)
	rig._process(FRAME)
	eq(Veil.told(), 0.0, "na 1ª pessoa nada se abre")
	rig.set_mode(Rig.THIRD)
	rig._process(FRAME)
	rig.set_mode(Rig.ISO)
	rig._apply()
	eq(Veil.told(), 0.0, "nem de cima")
	rig.free()
	who.free()
	for code: String in [preload("res://Scenes/render/leaf_material.gd").make(true).shader.code, preload("res://Scenes/render/bark_material.gd").make().shader.code]:
		check(code.contains("discard") and not code.contains("VEIL_"), "a folha e o tronco se abrem")
	check(preload("res://Scenes/render/leaf_material.gd").make().shader.code.contains("lw_arm > 0.0"), "e a copa de longe se recolhe")
