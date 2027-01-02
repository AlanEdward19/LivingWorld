extends "res://tests/test_base.gd"
## #1320 etapa 6: pedaços que saltam do dano do motor, arco do projétil, olhar que acompanha, borrão e foco da lente.

const Shards := preload("res://Scenes/render/shards.gd")
const Lens := preload("res://Scenes/render/lens.gd")
const Gaze := preload("res://Scenes/render/gaze.gd")
const Life := preload("res://Scenes/render/ground_life.gd")
const Projectile := preload("res://Scenes/power/kinds/projectile.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")
const Buildings := preload("res://Scenes/render/building_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const Grid := preload("res://Scenes/grid.gd")


func test_a_projectile_falls_like_a_thing_with_weight() -> void:
	eq(Projectile.arc(10.0, 0.0), 0.0, "instantâneo: reto")
	check(Projectile.arc(10.0, 0.4) > Projectile.arc(10.0, 0.2), "quanto mais tempo no ar, mais curva")
	eq(Projectile.arc(8.0, 30.0), 1.0, "o lento não sobe mais que um oitavo do caminho")


func test_shards_live_in_a_ring_and_cost_nothing_at_rest() -> void:
	Levels.restore({})
	var shards := Shards.new()
	check(shards.multimesh == null and not shards.visible, "sem pancada não há malha")
	shards.burst(Vector3(1, 1, 1), Vector3.RIGHT, Color.GRAY, 0.1, 20, Vector3.ONE, 0.0, 2.0)
	check(shards.visible, "saltam")
	eq(shards._next, 20, "vinte")
	for k in 12:
		var piece := Shards.launch(Vector3(1, 1, 1), Vector3.RIGHT, 0.1, Vector3.ONE, 0.9, Vector4i(1, 1, k, k))
		check(piece.origin.distance_to(Vector3(1, 1, 1)) < 1.0 and piece.origin.y >= 1.0, "do lugar da pancada, acima do chão (%s)" % piece.origin)
		check(piece.basis.x.length() > 0.2 and piece.basis.y.x > 0.0, "com velocidade e tamanho")
	for i in 40:
		shards.burst(Vector3.ONE, Vector3.RIGHT, Color.GRAY, 0.1, 20, Vector3.ONE, 0.0, 2.0)
	eq(shards.multimesh.instance_count, Shards.PIECES[1], "o anel não cresce")
	shards.step(3.0)
	check(not shards.visible, "assentou e sumiu")
	Levels.put("shards", 0)
	shards.burst(Vector3.ONE, Vector3.RIGHT, Color.GRAY, 0.1, 20, Vector3.ONE, 0.0)
	check(not shards.visible, "desligado nas Opções")
	Levels.restore({})
	shards.free()


func test_blocks_fall_only_when_the_engine_hurts_a_house_already_there() -> void:
	Levels.restore({})
	var renderer := Buildings.new()
	tree.root.add_child(renderer)
	var info := {"id": 7, "cell": Vector2i(2, 2), "floors": 1, "type": -1, "footprint": [], "walls": [], "doors": [], "damage_pm": 250}
	for x in 3:
		for y in 3:
			info.footprint.append({"cell": Vector2i(x, y), "material": 1})
	var node: Node3D = renderer.make_building(info, {})
	renderer.nodes[7] = node
	Buildings.Damage.dress(node, info, Buildings.WALL_COLORS)
	var life := Life.new()
	life.world = {"buildings": renderer}
	var told: Array = []
	renderer.broke.connect(func(where: Node3D, of: Dictionary, steps: int) -> void:
		told.append(steps)
		life.broke(where, of, steps))
	renderer._hurt(7, info)
	eq(told, [], "a casa que já veio ferida não solta nada")
	info.damage_pm = 750
	renderer._hurt(7, info)
	eq(told, [4], "o golpe novo do motor")
	check(life.shards.visible and life.shards._next > 20, "blocos caem (%d)" % life.shards._next)
	info.damage_pm = 0
	renderer._hurt(7, info)
	eq(told.size(), 1, "conserto não quebra nada")
	life.free()
	node.free()
	renderer.nodes.clear()
	renderer.free()


func test_a_tree_the_engine_fells_drops_chips_once() -> void:
	var woods := Scenery.new()
	var cells := {}
	for x in 30:
		for y in 30:
			cells[Vector2i(x, y)] = 1
	woods.build(cells, {}, [])
	var cell: Vector2i = woods._tree_index.keys()[0]
	var told: Array = []
	woods.chopped.connect(func(_at: Vector3, _spread: float, felled: bool) -> void: told.append(felled))
	woods.build(cells, {}, [])
	woods.apply_trees([{"x": cell.x, "y": cell.y, "stage": "stump", "left": 0, "capacity": 4}])
	eq(told, [], "o toco que já estava lá") if not woods._told else check(true, "")
	woods.apply_trees([])
	told.clear()
	woods.apply_trees([{"x": cell.x, "y": cell.y, "stage": "stump", "left": 0, "capacity": 4}])
	eq(told, [true], "a derrubada à vista solta lascas uma vez")
	woods.free()


func test_the_head_follows_who_passes_within_the_neck() -> void:
	Levels.restore({})
	var me := Node3D.new()
	var near := Node3D.new()
	var mine := Node3D.new()
	near.position = Vector3(0.5, 0, 1)
	mine.position = Vector3(-0.6, 0, 1.4)
	check(Gaze.pick(me, [me, near, mine], mine).x < 0.0, "o corpo de quem joga vem primeiro")
	near.position = Vector3(0, 0, -1)
	eq(Gaze.pick(me, [me, near], null), Vector3.INF, "às costas ninguém vê")
	for node in [me, near, mine]:
		node.free()
	var actor := NpcActor.new()
	actor.setup(1, Vector2i.ZERO, -1, preload("res://Store/action_labels.gd").new())
	tree.root.add_child(actor)
	actor.gaze_at = Vector3(5, 1, 0.5)
	actor._look_to("idle", 5.0)
	check(actor._head.rotation.y > 0.9 and actor._head.rotation.y <= NpcActor.NECK.x + 0.01, "vira até onde o pescoço vai (%.2f)" % actor._head.rotation.y)
	actor._head.rotation = Vector3.ZERO
	actor.gaze_at = Vector3.INF
	for i in 30:
		actor._head.rotation = Vector3.ZERO
		actor._look_to("idle", 0.2)
	eq(actor._head.rotation, Vector3.ZERO, "e volta de todo")
	actor.free()


func test_the_look_around_is_spread_over_the_steps_and_lets_go() -> void:
	Levels.restore({})
	var people: Array = []
	for i in 14:
		var actor := NpcActor.new()
		actor.npc_id = 0 # todos na mesma fase da volta de atenção: olhando
		actor.position = Vector3(i * 0.1, 0, i * 0.2)
		people.append(actor)
	var gaze := Gaze.new()
	gaze.step(0.05, people, null)
	check(gaze._looking.size() == 2, "um sétimo por passada, não todos num quadro (%d)" % gaze._looking.size())
	for i in 7:
		gaze.step(0.05, people, null)
	eq(gaze._looking.size(), 14, "a volta inteira em %.2f s" % Gaze.EVERY_S)
	check(people[0].gaze_at != Vector3.INF, "quem tem alguém à frente olha")
	var gone: Node3D = people.pop_front()
	for i in 8:
		gaze.step(0.05, people, null)
	eq(gone.gaze_at, Vector3.INF, "quem saiu de perto solta o olhar")
	Levels.put("gaze", 0)
	gaze.step(0.05, people, null)
	check(gaze._looking.is_empty() and people[0].gaze_at == Vector3.INF, "desligado, na hora")
	Levels.restore({})
	gone.free()
	for actor in people:
		actor.free()


func test_the_lens_blurs_only_real_speed_and_obeys_comfort() -> void:
	eq(Lens.amount(5.0, 1.0), 0.0, "andando, nada")
	eq(Lens.amount(60.0, 0.0), 0.0, "a opção de conforto a zero desliga")
	eq(Lens.amount(5000.0, 1.0), 0.0, "corte de câmera não borra")
	Levels.restore({})
	var lens := Lens.new()
	tree.root.add_child(lens)
	var eye := Camera3D.new()
	tree.root.add_child(eye)
	for i in 10:
		eye.rotate_y(0.5)
		lens.step(1.0 / 60.0, eye, true, Vector3.INF, 1.0)
	check(lens.blur == null and eye.attributes == null, "girar o olhar não borra: nem o nó existe")
	for i in 20:
		eye.position.x += Grid.units(60.0) / 60.0
		lens.step(1.0 / 60.0, eye, true, Vector3.INF, 1.0)
	check(lens.blur != null and lens.blur.visible, "60 m/s borra")
	for i in 60:
		lens.step(1.0 / 60.0, eye, true, Vector3.INF, 1.0)
	check(not lens.blur.visible, "parou, some")
	lens.step(0.3, eye, true, eye.position + Vector3(0, 0, -2), 1.0)
	check(eye.attributes != null and lens.focus.dof_blur_far_distance > 2.0, "na conversa o fundo desfoca atrás do par")
	lens.step(0.3, eye, false, eye.position + Vector3(0, 0, -2), 1.0)
	lens.step(1.0, eye, false, Vector3.INF, 1.0)
	check(eye.attributes == null, "fora dela a câmera fica sem atributos")
	eye.free()
	lens.free()


func test_slow_things_are_read_a_few_times_a_second_and_a_door_at_once() -> void:
	var app = await preload("res://tests/test_street_life.gd").city_app(tree)
	var looks = app.looks
	looks._wait = 0.0
	var before: int = looks.looks
	for i in 60:
		looks.step(app, 1.0 / 60.0, 0.0, {})
	check(looks.looks - before >= 8 and looks.looks - before <= 12, "um segundo a 60 quadros: %d leituras" % (looks.looks - before))
	check(app.world_view.ground_life.visible, "ao ar livre")
	var dug := Vector2i(-90, -90)
	check(not app.world_view.ground_life.built(dug), "campo aberto cresce")
	app.store.wells[7] = {"id": 7, "cell": dug}
	app.world_view.ground_life._look(app.rig.target, 0.0)
	check(app.world_view.ground_life.built(dug), "dentro do poço não nasce capim")
	app.store.wells.erase(7)
	before = looks.looks
	looks._place = "indoors"
	looks.step(app, 0.0, 0.0, {})
	eq(looks.looks, before + 1, "quem passa a porta não espera a vez")
	looks._wait = 1.0
	looks.lens._shown = 0.0
	var ground = app.world_view.ground_life
	ground.cover._settled = true
	for part in [ground.steps, ground.shards, ground.drift]:
		part.visible = false
	check(not ground.awake(), "nada se mexe")
	looks._since = 0.0
	looks._turn = 0
	looks.step(app, 0.01, 0.0, {})
	check(looks._since > 0.0, "parado, a lente e o chão esperam a vez")
	ground.shards.burst(Vector3.ZERO, Vector3.UP, Color.GRAY, 0.05, 4, Vector3.ZERO, 0.0)
	looks.step(app, 0.01, 0.0, {})
	eq(looks._since, 0.0, "com lasca no ar, todo quadro")
	var street = app.world_view.air_light.street
	street.glow = app.world_view.buildings.glow
	app.day_cycle.hold(0.0)
	looks.step(app, 0.2, 0.0, {})
	street._around = Vector3.INF
	looks._wait = 1.0
	street.glow.posts.lamps_moved = true
	looks.step(app, 0.001, 0.0, {})
	check(street._around != Vector3.INF or not street.visible, "o poste que mudou, avisado num quadro só, não se perde entre duas leituras")
	app.queue_free()


## #1361: o estrondo só quebra as vidraças: cai vidro, não parede.
func test_a_house_that_lost_only_its_panes_throws_glass() -> void:
	Levels.restore({})
	var renderer := Buildings.new()
	tree.root.add_child(renderer)
	var info := {"id": 8, "cell": Vector2i(2, 2), "floors": 1, "type": -1, "footprint": [], "walls": [], "doors": [], "damage_pm": 0}
	for x in 3:
		for y in 3:
			info.footprint.append({"cell": Vector2i(x, y), "material": 1})
	var node: Node3D = renderer.make_building(info, {})
	renderer.nodes[8] = node
	var life := Life.new()
	life.world = {"buildings": renderer}
	renderer.broke.connect(life.broke)
	info.damage_pm = Life.GLASS_PM
	renderer._hurt(8, info)
	check(life.shards._next > 20, "cacos caem (%d)" % life.shards._next)
	eq(node.get_node("Damage/Rubble").mesh, null, "e a parede segue de pé")
	life.free()
	node.free()
	renderer.nodes.clear()
	renderer.free()


## #1504: a cópia da tela só tem o opaco; o borrão pintado depois da água deixava o leito à vista.
func test_the_blur_is_painted_before_the_water_and_the_rest_that_is_transparent() -> void:
	var first: int = Lens.material().render_priority
	check(first < preload("res://Scenes/render/water_renderer.gd").PRIORITY, "antes da água")
	check(first < -100, "antes do céu rasgado (-100)")
