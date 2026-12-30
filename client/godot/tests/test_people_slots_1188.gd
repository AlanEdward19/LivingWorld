extends "res://tests/test_base.gd"
## #1188: quem tem a malha cheia, quem espera a vez e quem volta a ser desenhado, pelo caminho do jogo (o NpcRenderer): fora da tela ninguém posa.

const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const Form := preload("res://Scenes/people/person_form.gd")
const Mold := preload("res://Scenes/people/person_mold.gd")
const PowerBody := preload("res://Scenes/power/power_body.gd")
const PoseLod := preload("res://Scenes/render/pose_lod.gd")
const Grid := preload("res://Scenes/grid.gd")
const LyingPeople := preload("res://Scenes/render/lying_people.gd")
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


## Quem saiu da tela não guarda a malha de perto: em 2 s a cheia vira média, sem ninguém pedir a vaga; e virar de volta nunca mostra outra pior.
func test_who_is_long_unseen_lets_the_full_mesh_go_by_itself() -> void:
	var cam := _camera(Vector3(0, 0.6, 0))
	var renderer := _street([Vector3(-0.35, 0, -1.3), Vector3(0.35, 0, -1.3)])
	var levels := func() -> Array: return renderer.nodes.values().map(func(n): return n.skin.level)
	await _run(renderer, 8.0, func() -> bool: return levels.call() == [0, 0])
	eq(levels.call(), [0, 0], "à vista, a cheia")
	cam.rotation.y = PI
	await _run(renderer, PersonSkin.UNSEEN_S * 0.7)
	eq(levels.call(), [0, 0], "quem olha para trás um instante não perde nada")
	await _run(renderer, 6.0, func() -> bool: return levels.call() == [1, 1])
	eq(levels.call(), [1, 1], "depois, a média, e não menos: está a dois passos")
	await _run(renderer, PersonSkin.UNSEEN_S + 0.5)
	eq(levels.call(), [1, 1], "e assim fica")
	renderer.free()
	cam.free()


## Na isométrica, quem ficou fora do quadro fica com a malha leve, e volta a melhorar ao entrar nele; em nenhum quadro some ou volta o boneco.
func test_out_of_the_isometric_frame_the_light_mesh_is_enough() -> void:
	var cam := _camera(Vector3(20, 20, 20))
	cam.projection = Camera3D.PROJECTION_ORTHOGONAL
	cam.size = 4.0
	cam.look_at(Vector3.ZERO)
	var renderer := _street([Vector3.ZERO])
	var skin = renderer.nodes[1].skin
	await _run(renderer, 8.0, func() -> bool: return skin.level == 1)
	eq(skin.level, 1, "no quadro, a média")
	cam.position += Vector3(30, 0, -30)
	await _run(renderer, 8.0, func() -> bool: return skin.level == 2)
	eq([skin.level, skin.visible], [2, true], "longe do quadro, a leve")
	cam.position -= Vector3(30, 0, -30)
	var held := [true]
	await _run(renderer, 8.0, func() -> bool:
		held[0] = held[0] and skin.visible and skin.fig != null and skin.level <= 2
		return skin.level == 1)
	eq([skin.level, held[0]], [1, true], "de volta, a média, sem um quadro com o boneco")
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


## Uma rua de gente com poder, pequena na tela, andando para o fundo a `mps[i]` metros por segundo.
func _walkers(spots: Array, mps: Array) -> NpcRenderer:
	var renderer := _street(spots)
	renderer.powers_on = true
	renderer._beat = 1.0 / 60.0
	for id in renderer.nodes:
		var actor = renderer.nodes[id]
		actor.power = PowerBody.new(actor)
		actor.glide_to(actor.position + Vector3(0, 0, -Grid.units(mps[id - 1]) * 4.0), 4.0)
	return renderer


## Roda `frames` quadros: {id: poses}, e o maior número de poses num quadro em `most[0]`.
func _count(renderer: NpcRenderer, frames: int, most := [0]) -> Dictionary:
	var posed := {}
	for frame in frames:
		var before := {}
		for id in renderer.nodes:
			before[id] = renderer.nodes[id]._clock
		renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, false, false)
		var now := 0
		for id in renderer.nodes:
			var did := int(renderer.nodes[id]._clock > before[id])
			posed[id] = int(posed.get(id, 0)) + did
			now += did
		most[0] = maxi(most[0], now)
	return posed


## Quem corre mais que gente posa em todo quadro, por pequeno que seja na tela; quem tem poder e só caminha, não.
func test_a_far_sprinter_poses_every_frame_and_a_walker_with_powers_does_not() -> void:
	eq(PoseLod.SPRINT_MPS, preload("res://Scenes/speed/speed_feel.gd").FAST_MPS, "a mesma divisa do resto do jogo")
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _walkers([Vector3(0, 0, -14), Vector3(2, 0, -14)], [20.0, 1.4])
	for id in renderer.nodes:
		renderer.nodes[id].skin.refit(2, true)
	_count(renderer, 6) # a velocidade é medida em alguns quadros
	var posed := _count(renderer, 30)
	var runner = renderer.nodes[1]
	check(runner.is_moving() and runner.skin._seen_frac < 0.09, "corre e é pequeno na tela (%.3f)" % runner.skin._seen_frac)
	eq([runner.sprints, runner.skin.pace(), posed[1]], [true, 0, 30], "o corredor posa nos 30 quadros, e o corpo novo com ele")
	check(not renderer.nodes[2].sprints and posed[2] < 25, "quem caminha, não: %d" % posed[2])
	runner.glide_to(runner.position + Vector3(0, 0, -2), 4.0)
	_count(renderer, 20)
	check(not runner.sprints, "freou: volta à fila")
	renderer.free()
	cam.free()


## Quarenta pessoas com poder andando gastam o mesmo que quarenta sem.
func test_a_crowd_of_walkers_with_powers_stays_in_the_budget() -> void:
	var spots: Array = []
	for i in 40:
		spots.append(Vector3(-4.0 + (i % 10) * 0.9, 0, -12.0 - (i / 10)))
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _walkers(spots, spots.map(func(_at): return 1.4))
	var most := [0]
	var posed := _count(renderer, 40, most)
	check(most[0] > 0 and most[0] <= PoseLod.BUDGET, "no máximo %d por quadro; veio %d" % [PoseLod.BUDGET, most[0]])
	check(posed.values().min() > 0, "e ninguém fica parado")
	renderer.free()
	cam.free()


## Muitos correndo ao mesmo tempo: os mais próximos posam sempre, os outros voltam à fila, e a conta do quadro não passa do limite.
func test_only_the_closest_sprinters_pose_every_frame() -> void:
	var spots: Array = []
	for i in 40:
		spots.append(Vector3(-4.0 + (i % 10) * 0.9, 0, -11.0 - i * 0.2))
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _walkers(spots, spots.map(func(_at): return 15.0))
	_count(renderer, 6)
	var most := [0]
	var posed := _count(renderer, 30, most)
	for id in range(1, PoseLod.SPRINTERS + 1):
		eq(posed[id], 30, "o %dº mais próximo" % id)
	eq(renderer.nodes.values().filter(func(n): return n.sprints).size(), PoseLod.SPRINTERS, "só estes")
	check(most[0] <= PoseLod.BUDGET, "no máximo %d por quadro; veio %d" % [PoseLod.BUDGET, most[0]])
	check(posed.values().min() > 0, "os outros seguem na fila, sem congelar")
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


## Entre muitos caídos só se mede, por quadro, quem pede a malha cheia e um dos outros.
func test_a_field_of_the_dead_is_not_measured_whole_every_frame() -> void:
	var cam := _camera(Vector3(0, 1, 8))
	var lying := LyingPeople.new()
	for id in range(1, 31):
		var actor := _actor(id)
		actor.skin.refit(1, true)
		lying.bodies[id] = {"actor": actor, "hidden": false}
	var close = lying.bodies[7].actor
	PersonSkin._near_ones[close.skin] = 0.9
	var seen := {}
	for frame in 30:
		for id in lying.bodies:
			lying.bodies[id].actor.skin._checked = -5000
		PersonSkin._near_ones[close.skin] = 0.9
		lying.look()
		var measured: Array = lying.bodies.keys().filter(func(id): return lying.bodies[id].actor.skin._checked != -5000)
		check(measured.has(7) and measured.size() <= 2, "quadro %d: %s" % [frame, measured])
		for id in measured:
			seen[id] = true
	eq(seen.size(), 30, "e numa volta todos têm a vez")
	for id in lying.bodies:
		lying.bodies[id].actor.free()
	cam.free()


## Com o mundo a 60 segundos por segundo, quem passeia atravessa a tela depressa e continua a não ser corredor: conta o tempo do mundo.
func test_a_fast_clock_makes_nobody_a_sprinter() -> void:
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _walkers([Vector3(0, 0, -14)], [1.4 * 60.0])
	renderer.clock.set_status(0.0, 60.0 / 3600.0, false, 1.0)
	_count(renderer, 10)
	var ran: Array = renderer.nodes[1].ran
	check(NpcActor.world_rate > 0.0 and not ran.is_empty() and ran[3] > 0.5, "o relógio anda, e ela com ele: %s" % [ran])
	check(not renderer.nodes[1].sprints, "1,4 m/s de mundo é passeio (%s)" % [renderer.nodes[1].ran])
	renderer.free()
	cam.free()
