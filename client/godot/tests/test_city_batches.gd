extends "res://tests/test_base.gd"
## #527: a cidade grande desenhava cada janela, friso, poste e enfeite como um nó (70 a 90 draw calls por prédio; 30 mil na cidade
## de 400). Agora os prédios opacos de um quadrado vão juntos (sólido, vidro e uma fumaça por quadrado), com a mesma geometria; quem
## precisa de translucidez própria sai do lote e volta.

const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const WorldStore := preload("res://Store/world_store.gd")


## `count` casas 3x3 (parede de madeira, porta no meio da frente, chaminé com fumaça: tipo -1) em fila, a 4 células uma da outra.
static func _store(count: int, lit := false) -> RefCounted:
	var store := WorldStore.new()
	store.kind = "City"
	for i in count:
		var footprint: Array = []
		for y in 3:
			for x in 3:
				footprint.append({"cell": Vector2i(x, y), "material": 2 if Vector2i(x, y) == Vector2i(1, 2) else (3 if Vector2i(x, y) == Vector2i(1, 1) else 1)})
		store.buildings[i + 1] = {"id": i + 1, "type": -1, "cell": Vector2i((i % 10) * 4, (i / 10) * 4), "floors": 2, "orientation": 0, "footprint": footprint}
		store.building_states[i + 1] = {"function": "dwelling", "lit": lit, "residents": [1]}
	return store


func _renderer(store: RefCounted) -> Node3D:
	FrameCost.unbounded_slices = true
	var renderer := BuildingRenderer.new()
	tree.root.add_child(renderer)
	renderer.rebuild(store)
	renderer.batches.flush()
	return renderer


static func _visible_geometry(root: Node) -> Array:
	return root.find_children("*", "GeometryInstance3D", true, false).filter(func(g): return (g as GeometryInstance3D).is_visible_in_tree())


## Triângulos desenhados pelas malhas (com ou sem índice).
static func _triangles(instances: Array) -> int:
	var total := 0
	for node in instances:
		var mesh: Mesh = (node as MeshInstance3D).mesh
		for surface in mesh.get_surface_count():
			var arrays := mesh.surface_get_arrays(surface)
			var indices = arrays[Mesh.ARRAY_INDEX]
			total += ((indices as PackedInt32Array).size() if indices != null and not (indices as PackedInt32Array).is_empty() 				else (arrays[Mesh.ARRAY_VERTEX] as PackedVector3Array).size()) / 3
	return total


func test_forty_houses_draw_as_a_few_lots_instead_of_a_node_per_piece() -> void:
	var renderer := _renderer(_store(40))
	eq(renderer.nodes.size(), 40, "as 40 casas existem (clique, caixa, paredes do corpo)")
	eq(renderer.batches.batched_count(), 40, "todas opacas: todas no lote")
	var drawn := _visible_geometry(renderer)
	check(drawn.size() <= renderer.batches.chunk_count() * 3, "até sólido, vidro e fumaça por quadrado: %d geometrias em %d quadrados" % [drawn.size(), renderer.batches.chunk_count()])
	check(drawn.size() < 40, "menos de uma geometria por casa (antes eram dezenas por casa): %d" % drawn.size())
	renderer.queue_free()


func test_the_lot_keeps_every_piece_windows_lamps_and_chimney_smoke() -> void:
	var renderer := _renderer(_store(1, true))
	var detail: Node3D = renderer.pieces(1) # o mesmo prédio peça a peça
	var pieces := detail.find_children("*", "MeshInstance3D", true, false)
	var windows := pieces.filter(func(p): return String(p.name).begins_with("Window"))
	check(windows.size() > 0 and pieces.size() > 10, "a casa tem janelas e dezenas de peças (%d, %d janelas)" % [pieces.size(), windows.size()])
	var chunk: Node3D = renderer.batches.get_child(0)
	var solid := chunk.get_node("Solid") as MeshInstance3D
	var glass := chunk.get_node("Glass") as MeshInstance3D
	eq(_triangles([solid, glass]), _triangles(pieces), "a geometria do lote é a das peças, sem perder nenhuma")
	eq(glass.mesh.surface_get_material(0), renderer.window_material, "acesa pelo motor: o vidro do lote acende (o ciclo do dia regula o brilho)")
	eq(renderer.lit_count(1), windows.size(), "todas as janelas acesas")
	var smoke := chunk.get_node("Smoke") as GPUParticles3D
	eq(smoke.amount, 12, "a fumaça da chaminé continua (12 partículas por chaminé)")
	check(smoke.visibility_aabb.has_point(renderer.nodes[1].get_meta("chimneys")[0]), "e a caixa de visibilidade cobre a chaminé")
	eq(solid.cast_shadow, GeometryInstance3D.SHADOW_CASTING_SETTING_ON, "o sólido faz sombra como as paredes faziam")
	renderer.queue_free()


func test_the_engine_lights_and_darkens_the_windows_of_the_lot() -> void:
	var renderer := _renderer(_store(2))
	var glass := renderer.batches.get_child(0).get_node("Glass") as MeshInstance3D
	eq(glass.mesh.surface_get_material(0), renderer.dark_window_material, "ninguém acordado: janelas apagadas")
	renderer.set_lit(1, true)
	renderer.batches.flush()
	glass = renderer.batches.get_child(0).get_node("Glass") as MeshInstance3D
	var materials: Array = []
	for surface in glass.mesh.get_surface_count():
		materials.append(glass.mesh.surface_get_material(surface))
	check(materials.has(renderer.window_material) and materials.has(renderer.dark_window_material), "uma casa acesa e a outra apagada no mesmo lote")
	eq(renderer.lit_count(1), int(renderer.nodes[1].get_meta("window_count")), "a acesa conta todas as janelas")
	eq(renderer.lit_count(2), 0)
	renderer.queue_free()


## #189: quem está com o fogo apagado (dado do motor) não fuma; acender e apagar não refaz malha nenhuma.
func test_only_the_chimneys_with_a_fire_burning_smoke_and_no_mesh_is_rebuilt() -> void:
	var store := _store(2)
	store.building_states[2]["heated"] = false
	var renderer := _renderer(store)
	renderer.batches.flush()
	var chunk: Node3D = renderer.batches.get_child(0)
	eq((chunk.get_node("Smoke").get_meta("chimneys") as PackedVector3Array).size(), 1, "duas casas, um fogo aceso: uma chaminé fuma")
	var rebuilds: int = renderer.batches.rebuilds
	renderer.set_heated(2, true)
	renderer.batches.flush()
	eq((chunk.get_node("Smoke").get_meta("chimneys") as PackedVector3Array).size(), 2, "acendeu a outra")
	renderer.set_heated(1, false)
	renderer.set_heated(2, false)
	renderer.batches.flush()
	check(chunk.get_node_or_null("Smoke") == null, "nenhum fogo: nenhuma fumaça")
	eq(renderer.batches.rebuilds, rebuilds, "só a fumaça mudou: nenhuma malha refeita")
	renderer.queue_free()


func test_a_building_that_turns_translucent_leaves_the_lot_and_comes_back_opaque() -> void:
	var renderer := _renderer(_store(3))
	var solid := renderer.batches.get_child(0).get_node("Solid") as MeshInstance3D
	var full := _triangles([solid])
	renderer.set_faded({2: true})
	check(renderer.batches.is_alone(2), "coberto pelo foco: sai do lote")
	solid = renderer.batches.get_child(0).get_node("Solid") as MeshInstance3D
	check(_triangles([solid]) < full, "no mesmo quadro o lote deixa de desenhar o prédio (não aparece em dobro)")
	var own := renderer.nodes[2].get_node("Body") as GeometryInstance3D
	check(own.is_visible_in_tree() and is_equal_approx(own.transparency, renderer.FADE), "o prédio sozinho, translúcido (%s)" % own.transparency)
	renderer.set_faded({})
	check(own.is_visible_in_tree(), "deixou de cobrir: segue desenhado sozinho até o lote ser refeito (nunca some)")
	renderer.batches.flush()
	check(not renderer.batches.is_alone(2) and not own.is_visible_in_tree(), "e volta ao lote")
	solid = renderer.batches.get_child(0).get_node("Solid") as MeshInstance3D
	eq(_triangles([solid]), full, "e o lote volta inteiro")
	renderer.queue_free()


func test_xray_and_the_open_roof_draw_the_building_alone_with_the_roof_nearly_gone() -> void:
	var renderer := _renderer(_store(2))
	renderer.set_xray(true)
	eq(renderer.batches.batched_count(), 0, "raio-x: todos sozinhos, translúcidos")
	var roof := renderer.nodes[1].get_node("Roof") as GeometryInstance3D
	check(roof.is_visible_in_tree() and roof.transparency >= renderer.XRAY_ROOF - 0.001, "o telhado quase some (%s)" % roof.transparency)
	renderer.set_xray(false)
	renderer.batches.flush()
	eq(renderer.batches.batched_count(), 2, "sem raio-x voltam ao lote")
	renderer.set_opened({1: true})
	roof = renderer.nodes[1].get_node("Roof") as GeometryInstance3D
	check(renderer.batches.is_alone(1) and roof.transparency >= renderer.ROOF_OPEN - 0.001, "o corpo do jogador dentro: telhado aberto")
	renderer.queue_free()


func test_the_third_person_cover_fades_only_the_pieces_on_the_line_to_the_body() -> void:
	var renderer := _renderer(_store(1))
	var box: AABB = renderer.nodes[1].get_meta("box")
	var body := box.get_center() + Vector3(0, -box.size.y / 2.0 + 0.5, 0)
	renderer.set_cover_segment(body + Vector3(0, 0, 8.0), body) # câmera ao sul, olhando para o corpo dentro da casa
	renderer.set_faded({1: true})
	var detail := renderer.nodes[1].get_node("Detail") as Node3D
	check(detail.is_visible_in_tree(), "peça a peça enquanto a 3ª pessoa olha através")
	var walls := detail.find_children("*", "MeshInstance3D", true, false)
	var see_through := walls.filter(func(w): return w.transparency > 0.5).size()
	var opaque := walls.filter(func(w): return w.transparency < 0.05).size()
	check(see_through > 0 and opaque > 0, "só o que tapa fica translúcido (%d translúcidas, %d opacas)" % [see_through, opaque])
	var merged_body := renderer.nodes[1].get_node_or_null("Body") as Node3D
	check(merged_body == null or not merged_body.is_visible_in_tree(), "o corpo mesclado não aparece enquanto isso")
	check(renderer.batches.is_alone(1), "nem o lote o desenha")
	renderer.set_faded({})
	renderer.batches.flush()
	check(not detail.is_visible_in_tree() and not renderer.batches.is_alone(1), "deixou de cobrir: de volta ao lote")
	renderer.queue_free()


func test_a_building_hidden_by_the_house_in_focus_leaves_the_lot() -> void:
	var renderer := _renderer(_store(2))
	renderer.nodes[1].visible = false # a casa em foco toma o lugar dele (interior_stage)
	renderer.batches.flush()
	eq(renderer.batches.batched_count(), 1, "o escondido não é desenhado pelo lote")
	renderer.nodes[1].visible = true
	renderer.batches.flush()
	eq(renderer.batches.batched_count(), 2, "volta ao sair da casa")
	renderer.queue_free()


## #1616: o modelo completo avisa quando entra na tela e quando sai (a versão simples da cidade troca por ele); redesenhar não avisa.
func test_the_full_model_tells_when_it_enters_and_leaves_the_screen() -> void:
	var store := _store(2)
	var renderer := _renderer(WorldStore.new())
	var said: Array = []
	renderer.building_shown.connect(func(id: int): said.append("+%d" % id))
	renderer.building_hidden.connect(func(id: int): said.append("-%d" % id))
	renderer.rebuild(store)
	said.sort()
	eq(said, ["+1", "+2"], "os dois entraram")
	renderer.upsert(store.buildings[1], store.building_states[1])
	eq(said.size(), 2, "redesenhar não avisa")
	renderer.remove(1)
	renderer.remove(1)
	eq(said.slice(2), ["-1"], "sair avisa uma vez")
	store.kind = "World"
	renderer.rebuild(store)
	renderer._reap()
	eq(said.slice(3), ["-2"], "sair da cidade avisa quando o prédio some de verdade")
	renderer.queue_free()
