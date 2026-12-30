extends "res://tests/test_base.gd"
## #561: os quadros residuais da troca de vista e da entrada no jogo. Cada teste falha se a causa voltar: ler a malha de volta da placa
## (1,6 ms a um quadro inteiro por forma), soltar os programas de desenho aquecidos, o aquecimento sem a pessoa de perto, e a cena, a
## interface e os sons montados num quadro só.

const MeshArrays := preload("res://Scenes/render/mesh_arrays.gd")
const Merge := preload("res://Scenes/render/building_mesh.gd")
const NpcMesh := preload("res://Scenes/npc_mesh.gd")
const Props := preload("res://Scenes/npc_props.gd")
const Prewarm := preload("res://Scenes/render/prewarm.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const FaunaRenderer := preload("res://Scenes/render/fauna_renderer.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const Feedback := preload("res://Scenes/feedback.gd")
const Synth := preload("res://Scenes/feedback_synth.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")


## Triângulos soltos lidos da placa (o caminho antigo), para comparar.
static func _read_loose(mesh: Mesh) -> Array:
	var arrays := mesh.surface_get_arrays(0)
	var v: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	var n: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
	var index = arrays[Mesh.ARRAY_INDEX]
	if index == null or (index as PackedInt32Array).is_empty():
		return [v, n]
	var ov := PackedVector3Array()
	var on := PackedVector3Array()
	for k in index as PackedInt32Array:
		ov.append(v[k])
		on.append(n[k])
	return [ov, on]


## Tolerância 0,005: a normal guardada na placa é comprimida (octaédrica, 16 bits) e volta com ~0,001 de arredondamento.
func _same(a: Array, b: Array, what: String) -> void:
	eq((a[0] as PackedVector3Array).size(), (b[0] as PackedVector3Array).size(), "%s: mesmo número de vértices" % what)
	var worst := 0.0
	for k in mini((a[0] as PackedVector3Array).size(), (b[0] as PackedVector3Array).size()):
		worst = maxf(worst, (a[0][k] - b[0][k]).length())
		worst = maxf(worst, (a[1][k] - b[1][k]).length())
	check(worst < 0.005, "%s: posições e normais iguais às da placa (desvio %.5f)" % [what, worst])


func test_box_and_prism_come_from_the_scaled_template_identical_to_the_card() -> void:
	for size in [Vector3(1, 2, 3), Vector3(0.04, 0.3, 2.5), Vector3(5.1, 0.1, 0.07)]:
		var box := BoxMesh.new()
		box.size = size
		_same(MeshArrays.loose(box), _read_loose(box), "caixa %s" % size)
	for ltr in [0.0, 0.5, 1.0]:
		var prism := PrismMesh.new()
		prism.size = Vector3(3.2, 1.4, 2.0)
		prism.left_to_right = ltr
		_same(MeshArrays.loose(prism), _read_loose(prism), "telhado %s" % ltr)


func test_a_new_box_size_or_a_built_person_never_reads_back_from_the_card() -> void:
	MeshArrays.loose(BoxMesh.new()) # os moldes (lidos uma vez na sessão; no jogo, atrás da tela de entrada)
	MeshArrays.loose(PrismMesh.new())
	var before := MeshArrays.readbacks
	for k in 30:
		var box := BoxMesh.new()
		box.size = Vector3(0.1 + k * 0.137, 1.0 + k * 0.05, 0.3)
		Merge._shape(box)
	var hair := NpcMesh.hair("curly")
	var nose := NpcMesh.nose()
	MeshArrays.loose(hair)
	MeshArrays.loose(NpcMesh.swell_front(NpcMesh.lathe([Vector2(0.1, 0), Vector2(0.12, 0.2), Vector2(0, 0.3)], 8), 0.1, 0.1, 0.02))
	eq(MeshArrays.readbacks, before, "caixa de tamanho novo e peças do corpo montadas por código não leem da placa")
	_same(MeshArrays.loose(hair), _read_loose(hair), "cabelo juntado")
	_same(MeshArrays.loose(nose), _read_loose(nose), "nariz juntado")


func test_a_fauna_form_keeps_its_shape_without_reading_back() -> void:
	MeshArrays.loose(BoxMesh.new())
	var before := MeshArrays.readbacks
	var mesh := FaunaRenderer.form_mesh("quad")
	eq(MeshArrays.readbacks, before, "a forma do animal junta as caixas pelas listas")
	eq(mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX].size() > 0, true, "a forma tem vértices")


func test_the_prewarm_covers_the_near_person_and_a_building_and_keeps_its_materials() -> void:
	var camera := Camera3D.new()
	tree.root.add_child(camera)
	var buildings := BuildingRenderer.new()
	tree.root.add_child(buildings)
	var holder := Node3D.new()
	camera.add_child(holder)
	for item in Prewarm.steps(holder, null, buildings):
		item.call()
	var people := holder.find_children("*", "Node3D", false, false).filter(func(n): return "near_detail" in n)
	check(people.any(func(p): return p.near_detail), "a pessoa do aquecimento é vista de perto (esqueleto, rosto, objeto na mão)")
	check(holder.find_children("Building_*", "Node3D", false, false).size() > 0, "o prédio de exemplo é desenhado peça a peça")
	var wounds := holder.find_children("*", "MeshInstance3D", true, false).filter(func(n): return n.material_override is ShaderMaterial and n.material_override.shader == preload("res://shaders/power/structure_wound.gdshader") and n.mesh != null)
	check(not wounds.is_empty(), "#1361: a parede ferida também (a primeira batida de quem corre a compilava no meio da corrida)")
	Prewarm.keep(holder)
	var rim: Array = Prewarm.kept.filter(func(m): return m is BaseMaterial3D and m.rim_enabled and not m.vertex_color_use_as_albedo)
	check(not rim.is_empty(), "o material de contorno da pessoa fica guardado (o programa dele não é solto com o boneco)")
	check(Prewarm.kept.has(buildings.window_material), "o da janela acesa também")
	camera.free()
	buildings.free()


func test_the_world_view_built_layer_by_layer_is_the_same_as_built_at_once() -> void:
	var whole := WorldView.new()
	var staged := WorldView.new(true)
	eq(staged.get_child_count(), 0, "por camadas: nasce vazio")
	var frames := 0
	while staged.build_next():
		frames += 1
	check(frames >= 4, "uma camada por quadro (%d)" % frames)
	eq(staged.get_children().map(func(n): return n.name), whole.get_children().map(func(n): return n.name), "as mesmas camadas, na mesma ordem")
	whole.free()
	staged.free()


func test_the_sounds_are_synthesized_one_per_frame_in_the_game() -> void:
	var was := FrameCost.unbounded_slices
	FrameCost.unbounded_slices = false
	Feedback._synthesized.clear()
	var fb := Feedback.new()
	tree.root.add_child(fb)
	eq(Feedback._synthesized.size(), 0, "nada gerado no quadro em que o retorno nasce")
	await tree.process_frame
	check(Feedback._synthesized.size() <= 2, "um som por quadro")
	check(await wait_until(func(): return Feedback._synthesized.size() == Synth.KINDS.size(), 60), "todos prontos em poucos quadros")
	fb.free()
	FrameCost.unbounded_slices = was


func test_frame_usec_counts_only_the_current_frame() -> void:
	FrameCost.add("t561", Time.get_ticks_usec() - 5000)
	check(FrameCost.frame_usec() >= 5000, "o trabalho medido neste quadro conta")
	await tree.process_frame
	eq(FrameCost.frame_usec(), 0, "no quadro seguinte, zerado")


## As fatias de prédios, pessoas e chão dividem um teto por quadro (cada uma com o seu, somavam 50+ ms num quadro da troca de cidade).
func test_the_slices_share_one_budget_per_frame() -> void:
	await tree.process_frame
	eq(FrameCost.slice_ms(8.0), 8.0, "quadro vazio: a fatia inteira")
	FrameCost.add("t561", Time.get_ticks_usec() - 12000)
	check(FrameCost.slice_ms(8.0) <= FrameCost.FRAME_SLICE_MS - 12.0 + 0.01, "depois de 12 ms de outra etapa, só o que sobra")
	FrameCost.add("t561", Time.get_ticks_usec() - 20000)
	eq(FrameCost.slice_ms(8.0), FrameCost.MIN_SLICE_MS, "quadro cheio: o mínimo (ao menos uma peça anda)")
