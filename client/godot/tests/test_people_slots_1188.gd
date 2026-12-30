extends "res://tests/test_base.gd"
## #1188: quem tem a malha cheia, quem espera a vez e quem volta a ser desenhado, pelo caminho do jogo (o NpcRenderer): fora da tela ninguém posa.

const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const ADULT := {"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 168, "profession_name": "Lavrador"}


class FakeStore:
	var npcs := {}
	var lying := {}
	var last_tick := 0


func _actor(id: int, at := Vector3.ZERO, parent: Node = null) -> Node3D:
	var actor := NpcActor.new()
	(parent if parent != null else tree.root).add_child(actor)
	actor.setup(id, Vector2i.ZERO, 5, ActionLabels.new(), {})
	actor.apply_observable(ADULT)
	actor.position = at; actor._from = at; actor._to = at
	return actor


func _street(spots: Array) -> NpcRenderer:
	var renderer := NpcRenderer.new()
	renderer.store = FakeStore.new()
	tree.root.add_child(renderer)
	for i in spots.size():
		renderer.nodes[i + 1] = _actor(i + 1, spots[i], renderer)
	return renderer


func _camera(at: Vector3) -> Camera3D:
	var cam := Camera3D.new()
	tree.root.add_child(cam)
	cam.position = at
	cam.far = 500.0
	cam.make_current()
	return cam


## Quadros de verdade até `done` ou o fim do tempo.
func _run(renderer: NpcRenderer, seconds: float, done := func() -> bool: return false) -> void:
	var until := Time.get_ticks_msec() + int(seconds * 1000.0)
	while Time.get_ticks_msec() < until and not done.call():
		renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, false, false)
		await tree.create_timer(0.005).timeout


## Quem sai da tela larga a vaga da malha cheia para quem chega perto, e a própria malha cheia pouco depois; de volta à tela, ela retorna.
func test_who_leaves_the_screen_gives_the_place_to_who_comes_close() -> void:
	var cam := _camera(Vector3(0, 0.6, 0))
	var renderer := _street([Vector3(-0.35, 0, -1.3), Vector3(0.35, 0, -1.3), Vector3(-0.35, 0, 1.4), Vector3(0.35, 0, 1.4)])
	var level := func(id: int) -> int: return renderer.nodes[id].skin.level
	await _run(renderer, 8.0, func() -> bool: return level.call(1) == 0 and level.call(2) == 0)
	eq([level.call(1), level.call(2)], [0, 0], "os dois à vista têm a cheia")
	cam.rotation.y = PI
	var ahead := [renderer.nodes[3], renderer.nodes[4]]
	await _run(renderer, 8.0, func() -> bool: return level.call(3) == 0 and level.call(4) == 0)
	eq([level.call(3), level.call(4)], [0, 0], "virada a câmera, os outros dois a recebem")
	check(ahead.all(func(n): return n.skin.visible), "e estão à vista")
	await _run(renderer, PersonSkin.HIDDEN_S + 4.0, func() -> bool: return level.call(1) == 1 and level.call(2) == 1)
	eq([level.call(1), level.call(2)], [1, 1], "quem ficou para trás devolve a cheia e fica com a média")
	cam.rotation.y = 0.0
	renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, false, false)
	check(renderer.nodes[1].skin.visible and renderer.nodes[1].skin.level <= 1, "ao virar de volta, no primeiro quadro já há corpo, no pior caso a média")
	await _run(renderer, 8.0, func() -> bool: return level.call(1) == 0 and level.call(2) == 0)
	eq([level.call(1), level.call(2)], [0, 0], "e a cheia volta")
	renderer.free()
	cam.free()


## A primeira pessoa e a figura de longe largam a vaga na hora.
func test_the_place_is_free_at_once_for_who_is_no_longer_drawn() -> void:
	for leave: Callable in [func(n): n.set_far(true), func(n): n.set_bubble(true), func(n): n.set_first_person(true); n.skin.sync()]:
		var actor := _actor(3)
		actor.skin.refit(0, true)
		PersonSkin._near_ones[actor.skin] = 0.9
		leave.call(actor)
		check(not PersonSkin._near_ones.has(actor.skin), "largou a vaga")
		actor.free()


## Da bolha se volta para a figura de longe sem o corpo novo parado junto dela.
func test_out_of_the_bubble_the_far_figure_is_alone() -> void:
	var actor := _actor(3)
	actor.skin.refit(0, true)
	actor.set_far(true)
	actor.set_bubble(true)
	check(not actor.skin.visible, "na bolha, só a bolha")
	actor.set_bubble(false)
	check(actor.far_lod and not actor.skin.visible and actor._torso.layers == 1, "de volta, só a figura de longe")
	actor.set_bubble(true)
	actor.set_far(false)
	check(not actor.skin.visible, "de perto, mas ainda na bolha")
	actor.set_bubble(false)
	check(actor.skin.visible and actor._torso.layers == 0, "fora dela, só o corpo novo, no mesmo quadro")
	actor.free()


## O molde sai da memória pela linha principal sem esperar quem o lê noutra linha, e nunca no meio de uma montagem.
func test_the_mold_is_never_dropped_under_who_is_reading_it() -> void:
	Mold.load_once()
	Mold._used = -100000
	var held := [false]
	var thread := Thread.new()
	thread.start(func() -> void:
		Mold._gate.lock()
		held[0] = true
		OS.delay_msec(400)
		Mold._gate.unlock())
	while not held[0]:
		OS.delay_msec(1)
	var began := Time.get_ticks_msec()
	Mold.rest_if_idle()
	check(Time.get_ticks_msec() - began < 200, "a principal não espera a leitura: %d ms" % (Time.get_ticks_msec() - began))
	check(not Mold.pieces.is_empty(), "e o molde fica")
	thread.wait_to_finish()
	var outs: Array = []
	var jobs: Array = []
	for i in 40:
		outs.append({})
		jobs.append(WorkerThreadPool.add_task(PersonSkin._work.bind(Form.of({"sex": "Male", "age": 20 + i, "height_cm": 170.0, "wear": {"top": "tunic"}, "cut": "short"}), 1, outs[i])))
	while not jobs.all(func(job): return WorkerThreadPool.is_task_completed(job)):
		Mold._gate.lock()
		Mold._used = -100000 # parado há muito: o molde sai sempre que ninguém o usa
		Mold._gate.unlock()
		Mold.rest_if_idle()
	for job in jobs:
		WorkerThreadPool.wait_for_task_completion(job)
	check(outs.all(func(o): return o.has("mesh") and o.mesh.get_surface_count() == 1), "todas as malhas saíram")


## Quem corre por poder posa em todo quadro, por pequeno que seja na tela; quem anda a pé, não.
func test_a_far_power_runner_poses_every_frame() -> void:
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _street([Vector3(0, 0, -14), Vector3(2, 0, -14)])
	renderer.powers_on = true
	renderer._beat = 1.0 / 60.0
	var runner = renderer.nodes[1]
	for id in renderer.nodes:
		renderer.nodes[id].skin.refit(2, true)
		renderer.nodes[id].glide_to(renderer.nodes[id].position + Vector3(0, 0, -20), 20.0)
	runner.power = PowerBody.new(runner)
	var posed := {1: 0, 2: 0}
	for frame in 30:
		var before := {1: renderer.nodes[1]._clock, 2: renderer.nodes[2]._clock}
		renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, false, false)
		for id in posed:
			posed[id] += int(renderer.nodes[id]._clock > before[id])
	check(runner.is_moving() and runner.skin._seen_frac < 0.09, "corre e é pequeno na tela (%.3f)" % runner.skin._seen_frac)
	eq(runner.skin.pace(), 0, "e o corpo novo acompanha cada pose")
	eq(posed[1], 30, "o corredor posa nos 30 quadros")
	check(posed[2] < 25, "quem anda, não: %d" % posed[2])
	renderer.free()
	cam.free()


## Escondida, a roupa trocada enquanto outra montagem corria não se perde; e a montagem jogada fora ao sair da árvore é pedida outra vez.
func test_a_change_while_hidden_or_out_of_the_tree_is_not_lost() -> void:
	var actor := _actor(3)
	actor.skin.refit(0, true)
	actor.visible = false
	PersonSkin._sent_at = -100; PersonSkin._bid = 0.0
	PersonSkin._building = actor # a vez é de outra pessoa
	actor.skin.due = true
	actor.skin.rest_hidden()
	check(actor.skin._job < 0 and actor.skin.due, "sem começar, o pedido continua")
	PersonSkin._building = null
	actor.skin.rest_hidden()
	check(actor.skin._job >= 0 and not actor.skin.due, "a que começou já o leva")
	tree.root.remove_child(actor)
	check(actor.skin._job < 0 and actor.skin.due and actor.skin.level == -1, "ao sair da árvore pede de novo")
	actor.free()


## A muleta de quem morreu some de longe junto com o corpo.
func test_what_supports_the_dead_has_the_limit_of_the_body() -> void:
	var actor := _actor(3)
	actor.look = {"person": {"missing": [{"limb": "leg", "side": "L", "level": 1.4, "aid": "crutch"}]}}
	actor.seen_u = 60.0
	actor.skin.refit(1, true)
	check(actor.skin.fig.aids != null, "tem muleta")
	for part: GeometryInstance3D in actor.skin.fig.find_children("*", "GeometryInstance3D", true, false):
		eq(part.visibility_range_end, 60.0, String(part.name))
	actor.free()
