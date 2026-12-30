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
