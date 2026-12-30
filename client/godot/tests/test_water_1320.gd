extends "res://tests/test_base.gd"
## #1320 etapa 3: a água por nível das Opções, o espelho do lago (só em "Alta") e o que ele não vê.

const Water := preload("res://Scenes/render/water_renderer.gd")
const Mirror := preload("res://Scenes/render/planar_mirror.gd")
const Levels := preload("res://Scenes/render/visual_levels.gd")


func _lake(side: int) -> Dictionary:
	var cells := {}
	for x in side:
		for y in side:
			cells[Vector2i(x + 4, y + 4)] = true
	return cells


func test_each_level_reads_only_what_it_needs() -> void:
	check(not "texture(" in Water.shader_of(0).code and not "hint_" in Water.shader_of(0).code, "a simples, de fábrica, não lê nada")
	check(not "#define" in Water.shader_of(1).code, "a média não lê a tela")
	check("#define TRUE_REFRACTION" in Water.shader_of(2).code, "a alta lê")
	for part in ["thick", "foam", "bent", "fres", "swell", "near_bank"]:
		check(part in Water.SHADER, part)


## O que a placa compila: sem a parte da "Alta" quando ela não está definida.
static func _reads_back(code: String) -> bool:
	if not "#define TRUE_REFRACTION" in code:
		var kept := RegEx.create_from_string("(?s)#ifdef TRUE_REFRACTION.*?#endif")
		code = kept.sub(code, "", true)
	return "hint_screen_texture" in code or "hint_depth_texture" in code


func test_from_the_factory_nothing_in_the_street_copies_the_screen() -> void:
	Levels.restore({})
	check(not _reads_back(Water.shader_of(1).code) and _reads_back(Water.shader_of(2).code), "a leitura do teste separa a média da alta")
	var app = await preload("res://tests/test_street_life.gd").city_app(tree)
	for i in 5:
		app.looks.step(app, 0.2, 0.0, {})
	var water := Water.new()
	app.world_view.add_child(water)
	var cells := _lake(5)
	cells[Vector2i(30, 30)] = true
	water.rebuild(cells)
	check(water.mesh_instance != null and water.spring_mesh != null, "lago e fonte em cena")
	var seen := 0
	for node in app.world_view.find_children("*", "GeometryInstance3D", true, false):
		if not node.is_visible_in_tree():
			continue
		var all: Array = [node.material_override, node.material_overlay]
		var mesh: Mesh = node.mesh if node is MeshInstance3D else node.multimesh.mesh if node is MultiMeshInstance3D and node.multimesh != null else null
		for k in mesh.get_surface_count() if mesh != null else 0:
			all.append(mesh.surface_get_material(k))
			if node is MeshInstance3D:
				all.append(node.get_surface_override_material(k))
		for one in all:
			if one is ShaderMaterial and one.shader != null:
				seen += 1
				check(not _reads_back(one.shader.code), "%s lê a tela ou a profundidade" % node.name)
			elif one is BaseMaterial3D:
				seen += 1
				check(not one.refraction_enabled and not one.proximity_fade_enabled, "%s lê a tela ou a profundidade" % node.name)
	check(seen > 10, "olhou materiais de verdade (%d)" % seen)
	app.queue_free()


func test_the_level_changes_the_drawn_water_at_once() -> void:
	Levels.restore({})
	var water := Water.new()
	water.rebuild(_lake(5))
	check(water.material.shader == Water.shader_of(0), "de fábrica, a simples")
	Levels.put("water", 1)
	check(water.material.shader == Water.shader_of(1), "média")
	Levels.put("water", 2)
	check(water.material.shader == Water.shader_of(2), "alta")
	Levels.restore({})
	check(water.material.shader == Water.shader_of(0), "e volta")
	water.free()


func test_the_mirror_view_is_the_reflection_of_the_eye() -> void:
	var eye := Transform3D(Basis.from_euler(Vector3(-0.5, 0.7, 0.0)), Vector3(3, 6, 9))
	var seen := Mirror.mirrored(eye, 1.0)
	eq(seen.origin, Vector3(3, -4, 9), "a posição desce o mesmo tanto")
	check(seen.basis.determinant() > 0.99, "a base segue direita")
	check((-seen.basis.z).is_equal_approx(Vector3(-eye.basis.z.x, eye.basis.z.y, -eye.basis.z.z)), "o olhar sobe o que o outro desce")
	var point := Vector3(1.0, 3.0, 2.0) # um ponto e o reflexo dele caem na mesma coluna, com a linha trocada de sinal
	var a := eye.affine_inverse() * Vector3(point.x, 2.0 - point.y, point.z)
	var b := seen.affine_inverse() * point
	check(is_equal_approx(a.x, b.x) and is_equal_approx(a.y, -b.y) and is_equal_approx(a.z, b.z), "%s %s" % [a, b])


func test_there_is_a_mirror_only_with_high_water_and_a_real_lake_in_view() -> void:
	Levels.restore({})
	var world := Node3D.new()
	tree.root.add_child(world)
	var eye := Camera3D.new()
	world.add_child(eye)
	eye.position = Vector3(6, 3, 14)
	eye.look_at(Vector3(6, 0, 6))
	var water := Water.new()
	world.add_child(water)
	water.rebuild(_lake(5))
	var around := Environment.new()
	water.reflect(eye, around)
	check(water.mirror == null, "na média não há espelho nem nó dele")
	Levels.put("water", 2)
	water.reflect(eye, around)
	check(water.mirror != null and water.mirror.active, "na alta, com o lago à vista")
	eq(water.mirror.camera.cull_mask & Mirror.HIDDEN_LAYER, 0, "o espelho não vê rua nem água")
	eq(water.mesh_instance.layers, Mirror.HIDDEN_LAYER, "a água fica na camada escondida")
	const HEAD := preload("res://Scenes/camera_rig.gd").OWN_HEAD_LAYER
	eye.cull_mask &= ~HEAD
	water.reflect(eye, around)
	check(water.mirror.camera.cull_mask & HEAD != 0 and eye.cull_mask & HEAD == 0, "a 1ª pessoa não vê a própria cabeça, o espelho vê")
	eye.projection = Camera3D.PROJECTION_ORTHOGONAL
	eye.size = 17.0
	water.reflect(eye, around)
	check(water.mirror.camera.projection == eye.projection and water.mirror.camera.size == eye.size, "na isométrica o espelho também é paralelo")
	check("PROJECTION_MATRIX[3][3] > 0.5 ? -INV_VIEW_MATRIX[2].xyz" in water.mesh_instance.material_override.shader.code, "e a água segue raios paralelos")
	eye.projection = Camera3D.PROJECTION_PERSPECTIVE
	eye.look_at(Vector3(6, 6, 40))
	water.reflect(eye, around)
	check(not water.mirror.active, "sem lago na tela, não desenha")
	Levels.put("water", 1)
	check(water.mirror == null, "baixou o nível: o nó sai")
	water.rebuild({Vector2i(4, 4): true})
	Levels.put("water", 2)
	water.reflect(eye, around)
	check(water.mirror == null, "fonte e poça não têm espelho")
	Levels.restore({})
	world.free()


func test_a_frozen_lake_has_no_mirror() -> void:
	Levels.restore({})
	var world := Node3D.new()
	tree.root.add_child(world)
	var eye := Camera3D.new()
	world.add_child(eye)
	eye.position = Vector3(6, 3, 14)
	eye.look_at(Vector3(6, 0, 6))
	var water := Water.new()
	world.add_child(water)
	water.rebuild(_lake(5))
	Levels.put("water", 2)
	water.apply_climate({"weather": {"ground": "frozen"}})
	water.reflect(eye, Environment.new())
	check(water.mirror == null, "gelo não espelha")
	Levels.restore({})
	world.free()


func test_a_river_that_falls_mirrors_the_stretch_in_front_of_the_eye() -> void:
	const Relief := preload("res://Scenes/grid.gd")
	var corners := PackedFloat32Array()
	for z in 41:
		for x in 41:
			corners.append(z * Relief.cell_meters * 0.5) # sobe meia unidade por célula
	Relief.use_hills(corners.to_byte_array(), 40, 40)
	Levels.restore({})
	Levels.put("water", 2)
	var world := Node3D.new()
	tree.root.add_child(world)
	var eye := Camera3D.new()
	world.add_child(eye)
	var water := Water.new()
	world.add_child(water)
	var river := {}
	for z in 40:
		for x in range(18, 21):
			river[Vector2i(x, z)] = true
	water.rebuild(river)
	var levels: Array[float] = []
	for z: float in [30.0, 14.0]:
		eye.position = Vector3(19.5, z * 0.5 + 2.0, z)
		eye.rotation = Vector3(-0.3, 0, 0)
		water.reflect(eye, Environment.new())
		levels.append(water.mirror.level)
		check(absf(water.mirror.level - Relief.lift_at(19.5, z - 3.5)) < 0.8, "na altura da água logo adiante")
	check(levels[0] > levels[1] + 6.0, "rio abaixo, espelho mais baixo")
	Levels.restore({})
	Relief.clear_hills()
	world.free()
