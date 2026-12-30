extends "res://tests/test_base.gd"
## #1399: depois de um salto da câmera ninguém perto aparece como o boneco antigo, e ninguém fica invisível. #1398: a pele mais escura à sombra e à noite.

const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PersonSkin := preload("res://Scenes/people/person_skin.gd")
const SkinLight := preload("res://Scenes/people/skin_light.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const ADULT := {"stage": "Adult", "age": 30, "sex": "Female", "height_cm": 168, "profession_name": "Lavrador"}
const STREET := Vector3(100, 0, 0)
const FRAME_MS := 60 ## a folga de uma máquina carregada


class FakeStore:
	var npcs := {}
	var lying := {}
	var last_tick := 0


func _street(spots: Array) -> NpcRenderer:
	PersonSkin._sent_at = -100; PersonSkin._bid = 0.0; PersonSkin._building = null; PersonSkin._lines.clear(); PersonSkin._rush = null
	var renderer := NpcRenderer.new()
	renderer.store = FakeStore.new()
	tree.root.add_child(renderer)
	for i in spots.size():
		var actor := NpcActor.new()
		renderer.add_child(actor)
		actor.setup(i + 1, Vector2i.ZERO, 5, ActionLabels.new(), {})
		actor.apply_observable(ADULT)
		actor.position = spots[i]; actor._from = spots[i]; actor._to = spots[i]
		renderer.nodes[i + 1] = actor
	return renderer


func _camera(at: Vector3) -> Camera3D:
	var cam := Camera3D.new()
	tree.root.add_child(cam)
	cam.position = at
	cam.make_current()
	return cam


func _frame(renderer: NpcRenderer) -> void:
	renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, false, false)
	await tree.create_timer(0.004).timeout


func test_after_a_jump_nobody_close_is_a_doll_and_nobody_is_missing_for_long() -> void:
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _street([STREET + Vector3(-1, 0, -4), STREET + Vector3(0, 0, -5), STREET + Vector3(1, 0, -4.5)])
	for f in 5:
		await _frame(renderer)
	cam.position = STREET + Vector3.UP
	var began := Time.get_ticks_msec()
	var gone := {}
	while Time.get_ticks_msec() - began < 6000:
		await _frame(renderer)
		var now := Time.get_ticks_msec()
		for id in renderer.nodes:
			var skin = renderer.nodes[id].skin
			if skin._shy:
				gone[id] = now - began
			elif skin.fig == null:
				check(now - began >= PersonSkin.SHY_MS, "boneco à vista antes do prazo: %d ms" % (now - began))
		if renderer.nodes.values().all(func(n): return n.skin.fig != null and n.skin._coming == 0):
			break
	for id in renderer.nodes:
		var skin = renderer.nodes[id].skin
		check(gone.get(id, 0) <= PersonSkin.SHY_MS + FRAME_MS, "sumida por %d ms" % gone.get(id, 0))
		check(gone.has(id), "não se mostrou com o boneco")
		check(skin.fig != null and skin.visible and skin.fig.mesh_node.transparency == 0.0, "no fim, inteira e com o corpo novo")
	renderer.free()
	cam.free()


## Sem vaga para montar, o boneco volta no prazo.
func test_the_doll_comes_back_if_the_body_takes_too_long() -> void:
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _street([STREET + Vector3(0, 0, -4)])
	var skin = renderer.nodes[1].skin
	await _frame(renderer)
	for i in PersonSkin.LINES:
		PersonSkin._lines.append(self)
	cam.position = STREET + Vector3.UP
	await _frame(renderer)
	check(skin._shy, "no primeiro quadro não há boneco")
	var began := Time.get_ticks_msec()
	while skin._shy and Time.get_ticks_msec() - began < 2000:
		await _frame(renderer)
	var took := Time.get_ticks_msec() - began
	check(not skin._shy and skin.fig == null, "voltou o boneco")
	check(took <= PersonSkin.SHY_MS + FRAME_MS, "em %d ms" % took)
	for f in 10:
		await _frame(renderer)
	check(not skin._shy, "e não some outra vez")
	PersonSkin._lines.clear()
	renderer.free()
	cam.free()


func test_the_player_and_the_chosen_one_never_vanish() -> void:
	for choose: Callable in [func(n): n.driven = true, func(n): n._selected = true, func(n): n.is_self = true]:
		var cam := _camera(Vector3(0, 1, 0))
		var renderer := _street([STREET + Vector3(0, 0, -4), STREET + Vector3(1, 0, -4)])
		choose.call(renderer.nodes[1])
		await _frame(renderer)
		cam.position = STREET + Vector3.UP
		renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, false, false)
		eq([renderer.nodes[1].skin._shy, renderer.nodes[2].skin._shy], [false, true], "só a outra espera sem se mostrar")
		choose.call(renderer.nodes[2])
		await _frame(renderer)
		await _frame(renderer)
		check(not renderer.nodes[2].skin._shy, "escolhida no meio da espera, volta já")
		renderer.free()
		cam.free()


## Quem já estava à vista com o boneco não pisca ao chegar perto andando, nem quem a câmera deixou de olhar por um instante.
func test_who_was_already_seen_does_not_blink() -> void:
	var cam := _camera(Vector3(0, 1, 0))
	var renderer := _street([Vector3(0, 0, -11)])
	var skin = renderer.nodes[1].skin
	for i in PersonSkin.LINES:
		PersonSkin._lines.append(self)
	PersonSkin._building = self
	for f in 60:
		cam.position.z -= 0.1
		await _frame(renderer)
		if f == 30:
			cam.rotation.y = PI
			await _frame(renderer)
			cam.rotation.y = 0.0
		check(not skin._shy, "quadro %d" % f)
	check(cam.position.distance_to(renderer.nodes[1].position) < PersonSkin.CLOSE_M / PersonSkin.UNIT, "e chegou perto")
	PersonSkin._lines.clear(); PersonSkin._building = null
	renderer.free()
	cam.free()


## Sem câmera (a tela que ainda monta o mundo), ninguém some nem dá erro.
func test_without_a_camera_nobody_vanishes() -> void:
	var renderer := _street([Vector3.ZERO, Vector3(1, 0, 0)])
	for f in 3:
		await _frame(renderer)
	check(renderer.nodes.values().all(func(n): return not n.skin._shy), "com o boneco à vista")
	renderer.free()


## A mais perto e no centro primeiro; várias montagens de uma vez, mas nunca mais que o limite, e uma vestida por quadro.
func test_the_closest_in_the_middle_is_built_first_and_a_few_at_once() -> void:
	var cam := _camera(Vector3(0, 1, 0))
	var spots := [STREET + Vector3(4.5, 0, -6), STREET + Vector3(-5, 0, -7), STREET + Vector3(4, 0, -9), STREET + Vector3(-1, 0, -9), STREET + Vector3(0, 0, -3)]
	var renderer := _street(spots)
	await _frame(renderer)
	cam.position = STREET + Vector3.UP
	var started: Array = []; var worn := 0
	for id in renderer.nodes:
		renderer.nodes[id].skin.process_mode = Node.PROCESS_MODE_DISABLED # ninguém recolhe o que ficou pronto: as montagens se acumulam até o limite
	for f in 12:
		for id in renderer.nodes:
			var skin = renderer.nodes[id].skin
			if skin._job < 0:
				skin.due = true
				skin.check()
			if skin._job >= 0 and not started.has(id):
				started.append(id)
		await tree.process_frame
	eq(started.size(), PersonSkin.LINES, "até o limite de uma vez: %s" % [started])
	for id in renderer.nodes:
		renderer.nodes[id].skin.process_mode = Node.PROCESS_MODE_INHERIT
	var began := Time.get_ticks_msec()
	while worn < spots.size() and Time.get_ticks_msec() - began < 8000:
		await _frame(renderer)
		check(PersonSkin._lines.size() <= PersonSkin.LINES, "nunca mais que o limite")
		worn = renderer.nodes.values().filter(func(n): return n.skin.fig != null).size()
	eq(started[0], 5, "a primeira é a que está à frente da câmera: %s" % [started])
	eq(worn, spots.size(), "todas prontas")
	renderer.free()
	cam.free()


## A pele mais escura devolve mais luz do céu do que antes, as outras quase nada, e um tom nunca alcança o seguinte.
func test_the_sky_floor_lifts_the_darkest_skin_and_keeps_the_order() -> void:
	var before := -1.0
	var was := 0.0
	for gene in range(100, -1, -NpcActor.GENE_STEP):
		var skin := NpcActor.ramp_color(NpcActor.SKIN_RAMP, gene)
		var light := SkinLight.light_of(skin)
		var back := SkinLight.returned(skin)
		if gene == 100:
			check(back > light * 2.0, "a mais escura devolve %.3f em vez de %.3f" % [back, light])
		if gene <= 70:
			check(back <= light * (1.12 if gene > 50 else 1.001), "tom %d quase não muda: %.3f e %.3f" % [gene, light, back])
		if before >= 0.0 and light > 0.0:
			check(back - before >= (light - was) * 0.6, "tom %d continua mais claro que o anterior" % gene)
		before = back
		was = light


## Só a luz do lugar: no breu total não sobra nada, e o material leva os mesmos números da conta.
func test_the_floor_is_only_the_light_of_the_place() -> void:
	var cam := _camera(Vector3.ZERO)
	var here := Environment.new()
	here.ambient_light_color = Color.WHITE
	here.ambient_light_energy = 0.4
	cam.environment = here
	SkinLight.follow(cam)
	var lit := SkinLight.ambient.x
	check(lit > 0.2 and lit < 0.4, "a do lugar: %.2f" % lit)
	here.ambient_light_energy = 0.01
	SkinLight.follow(cam)
	check(SkinLight.ambient.x < 0.015, "quase sem luz, quase nada: %.3f" % SkinLight.ambient.x)
	here.ambient_light_energy = 0.0
	SkinLight.follow(cam)
	eq(SkinLight.ambient, Vector3.ZERO, "no breu, nada")
	cam.free()
	var code := FileAccess.get_file_as_string("res://shaders/people/person.gdshaderinc")
	check(code.contains("const float SKY_FLOOR = %s;" % str(SkinLight.FLOOR)) and code.contains("smoothstep(0.0, %s, l)" % str(SkinLight.ENDS)), "o material usa os mesmos números")
