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
