extends "res://tests/test_base.gd"
## #1361: o aquecimento dos desenhos nunca aparece para quem joga: nada dele vive no mundo da tela, e ao acabar não sobra nada.

const Prewarm := preload("res://Scenes/render/prewarm.gd")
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
	check(bodies.any(func(n): return n.transparency == 0.0), "o corpo inteiro")
	check(bodies.any(func(n): return n.transparency > 0.0), "e meio transparente")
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
