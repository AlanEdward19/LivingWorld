extends "res://tests/test_base.gd"
## #1361: o aquecimento dos desenhos nunca aparece para quem joga: nada dele vive no mundo da tela, e ao acabar não sobra nada.

const Prewarm := preload("res://Scenes/render/prewarm.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const ActionLabels := preload("res://Store/action_labels.gd")


func test_nothing_of_the_warm_up_is_in_the_world_of_the_screen() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	for item in Prewarm.steps(holder, ActionLabels.new()):
		item.call()
	var seen := 0
	for node in holder.find_children("*", "VisualInstance3D", true, false):
		seen += 1
		check(node.get_world_3d() != camera.get_world_3d(), "%s (%s) está na tela de quem joga" % [node.name, node.get_class()])
	check(seen > 20, "as peças foram desenhadas: %d" % seen)
	for layer in holder.find_children("*", "CanvasLayer", true, false):
		check(layer.get_viewport() != camera.get_viewport(), "as linhas também não")
	check(holder.get_viewport().get_camera_3d() != null, "a vista escondida tem câmera")
	check(camera.get_node_or_null("Prewarm") != null, "quem espera o fim do aquecimento o acha pelo nome")
	camera.free()


func test_when_it_ends_nothing_is_left() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	Prewarm._drive(holder, [func(): holder.add_child(MeshInstance3D.new())])
	for i in 600:
		await tree.process_frame
		if camera.get_node_or_null("Prewarm") == null:
			break
		await tree.create_timer(0.01).timeout
	check(camera.get_child_count() == 0, "a vista escondida se desfaz")
	camera.free()


## #1188: o corpo novo travava a tela ao aparecer de cima, meio transparente ou junto de um abajur: cada um é outro desenho para a placa.
func test_the_warm_up_draws_the_new_body_the_ways_the_game_does() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	for item in Prewarm.steps(holder, ActionLabels.new()):
		item.call()
	var paint: Material = preload("res://Scenes/people/person_figure.gd").body_material()
	var bodies := holder.find_children("*", "MeshInstance3D", true, false).filter(func(n): return n.mesh != null and n.mesh.get_surface_count() > 0 and n.mesh.surface_get_material(0) == paint)
	check(bodies.size() >= 2 and bodies.all(func(n): return n.transparency > 0.0), "meio transparente")
	check(holder.find_children("*", "MeshInstance3D", true, false).any(func(n): # #1396: era o desenho que travava a primeira vez que alguém sumia
		var cloth := n.material_override as StandardMaterial3D
		return cloth != null and cloth.rim_enabled and cloth.emission_enabled and n.transparency > 0.0 and n.is_visible_in_tree() and n.mesh == NpcMesh.torso("male")), "a camisa meio transparente")
	holder.get_meta(Prewarm.WHOLE).call() # como `_drive` faz no outro ambiente
	check(bodies.any(func(n): return n.transparency == 0.0) and bodies.any(func(n): return n.transparency > 0.0), "o corpo inteiro e o meio transparente")
	check(holder.find_children("*", "OmniLight3D", true, false).any(func(n): return n.shadow_enabled and n.omni_shadow_mode == OmniLight3D.SHADOW_DUAL_PARABOLOID), "com a sombra do abajur")
	var port := holder.get_viewport() as SubViewport
	var air := Environment.new()
	air.ssao_enabled = true
	port.find_world_3d().environment = air
	check(Prewarm._other_air(holder) and not port.find_world_3d().environment.ssao_enabled, "e sem a oclusão, como de cima")
	check(air.ssao_enabled, "o ambiente do jogo não muda")
	camera.free()


## #1188: na primeira vez da máquina a placa leva segundos para preparar o corpo: o aviso está escrito um quadro antes de ele vir à vista.
func test_the_notice_is_up_before_the_body_is_drawn() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	var said: Array = [""]
	holder.set_meta(Prewarm.NOTICE, func(text: String) -> void: said.append(text))
	var eye := holder.get_viewport().get_camera_3d()
	var paint: Material = preload("res://Scenes/people/person_figure.gd").body_material()
	var told := -1
	var shown := -1
	var i := 0
	for item in Prewarm.steps(holder, ActionLabels.new()):
		item.call()
		if told < 0 and said.size() > 1:
			told = i
		if shown < 0:
			for node in holder.find_children("*", "MeshInstance3D", true, false):
				if node.mesh != null and node.mesh.get_surface_count() > 0 and node.mesh.surface_get_material(0) == paint and not eye.is_position_behind(node.global_position):
					shown = i
		i += 1
	check(told >= 0 and shown >= told + 2, "aviso no item %d, corpo à vista no %d" % [told, shown])
	check(said[1].begins_with("Preparando as pessoas"), said[1])
	check(said[-1] == "" and holder.get_meta(Prewarm.PEOPLE, false), "acabou: o aviso sai e o mundo pode abrir")
	camera.free()


func test_the_world_waits_for_the_people_and_only_for_them() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	var opened := [false]
	(func(): await Prewarm.wait_people(holder); opened[0] = true).call()
	for i in 3:
		await tree.process_frame
	check(not opened[0], "sem o desenho das pessoas o mundo não abre")
	check(holder.get_meta(Prewarm.HURRY, false), "e o aquecimento se apressa")
	holder.set_meta(Prewarm.PEOPLE, true)
	for i in 3:
		await tree.process_frame
	check(opened[0], "com ele, abre")
	camera.free()
	await Prewarm.wait_people(null)


func test_only_the_first_time_is_called_the_first_time() -> void:
	const FirstDraw := preload("res://Scenes/render/first_draw.gd")
	var at := OS.get_temp_dir().path_join("desenho-teste-%d.cfg" % OS.get_process_id())
	check(FirstDraw.text(at) == FirstDraw.FIRST, "nunca feito")
	FirstDraw.done(at)
	check(FirstDraw.text(at) == FirstDraw.TEXT, "já feito nesta placa")
	DirAccess.remove_absolute(at)


func test_a_stage_that_changes_does_not_hide_the_notice() -> void:
	var screen := preload("res://Scenes/menu/loading_screen.gd").new()
	tree.root.add_child(screen)
	screen.set_notice("aviso")
	screen.set_stage(3)
	check(screen.stage_label.text == "aviso", "o aviso fica")
	screen.set_notice("")
	check(screen.stage_label.text == screen.STAGES[3], "e devolve a etapa")
	screen.free()


## #1188: na primeira vez da máquina o título não para com o menu à vista: a vila dele fica com os bonecos e o corpo novo se prepara fora da vista.
func test_the_title_never_waits_for_the_new_body() -> void:
	const MenuPeople := preload("res://Scenes/menu/menu_people.gd")
	var village: Dictionary = preload("res://Scenes/menu/menu_village.gd").bundled()
	for first in [true, false]:
		var people := MenuPeople.new(village)
		people._plain = first
		tree.root.add_child(people)
		check(people.add_one(), "há lugar para alguém")
		check((people.walkers[0].actor.skin == null) == first, "primeira vez %s" % first)
		people.free()


## #1188: quem espera pelas pessoas para abrir o mundo não fica sem elas por causa do prazo.
func test_the_limit_waits_for_the_people() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	holder.set_meta(Prewarm.NOTICE, Callable())
	var ran := [0]
	var items: Array[Callable] = []
	for i in 40:
		items.append(func():
			ran[0] += 1
			if ran[0] == 10: holder.set_meta(Prewarm.PEOPLE, true))
	Prewarm._drive(holder, items, 0)
	var began := Time.get_ticks_msec()
	while camera.get_node_or_null("Prewarm") != null and Time.get_ticks_msec() - began < 12000:
		await tree.process_frame
	check(ran[0] == 10, "parou assim que as pessoas ficaram prontas: %d" % ran[0])
	camera.free()


func test_a_slow_machine_does_not_keep_the_hidden_view_drawing() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	var ran := [0]
	var items: Array[Callable] = []
	for i in 400:
		items.append(func(): ran[0] += 1; OS.delay_msec(5))
	var began := Time.get_ticks_msec()
	Prewarm._drive(holder, items, 100)
	while camera.get_node_or_null("Prewarm") != null and Time.get_ticks_msec() - began < 12000:
		await tree.process_frame
	check(ran[0] > 0 and ran[0] < 400, "parou no prazo, no meio do trabalho: %d de 400" % ran[0])
	check(camera.get_child_count() == 0, "passado o prazo a vista some, mesmo com peças por aquecer")
	camera.free()


## Quem some ou volta aos poucos é outro desenho para a placa: a primeira pessoa a esmaecer, ao fim da corrida, travava o jogo compilando-o.
func test_a_person_who_fades_was_already_drawn_fading() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, "Prewarm")
	for item in Prewarm.steps(holder, ActionLabels.new()):
		item.call()
	var people := holder.get_children().filter(func(n): return n is Prewarm.NpcActor)
	check(people.size() == 2, "a de perto e a de longe: %d" % people.size())
	for person in people:
		var parts: Array = person.find_children("*", "GeometryInstance3D", true, false)
		check(parts.size() > 0, "a pessoa tem peças")
		for part in parts:
			check(part.transparency > 0.0 and part.transparency < 1.0, "%s aquece esmaecendo: %.2f" % [part.name, part.transparency])
	var others := holder.get_children().filter(func(n): return n is GeometryInstance3D and n.transparency > 0.0)
	check(others.any(func(n): return n is Label3D and n.no_depth_test) and others.any(func(n): return n is Label3D and not n.no_depth_test), "o nome também")
	check(others.any(func(n): return n is MeshInstance3D and n.mesh is ArrayMesh and not (n.mesh.surface_get_format(0) & Mesh.ARRAY_FORMAT_INDEX)), "e a peça sem lista de índices")
	camera.free()


func test_entering_another_world_does_not_pile_up_materials() -> void:
	var was: Array = Prewarm.kept.duplicate()
	for i in 2:
		await _warmed("Prewarm", StandardMaterial3D.new())
		eq(Prewarm.kept.size(), 1, "só os do mundo de agora")
	Prewarm.kept = was


## O dos poderes e o do céu acabam quando calha: soltar o que o mundo guardou faria a primeira casa aberta compilar de novo (#561).
func test_the_warm_up_of_the_powers_does_not_drop_what_the_world_kept() -> void:
	var was: Array = Prewarm.kept.duplicate()
	var floor_paint := StandardMaterial3D.new()
	var spark := StandardMaterial3D.new()
	await _warmed("Prewarm", floor_paint)
	await _warmed("PowerPrewarm", spark)
	check(Prewarm.kept.has(floor_paint), "o do mundo continua guardado")
	check(Prewarm.kept.has(spark), "e o do poder também")
	Prewarm.kept = was


func _warmed(title: String, material: Material) -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var holder := Prewarm.booth(camera, title)
	Prewarm._drive(holder, [func(): Prewarm._swatch(holder, material, 0)])
	var began := Time.get_ticks_msec()
	while camera.get_node_or_null(title) != null and Time.get_ticks_msec() - began < 12000:
		await tree.process_frame
	camera.free()
