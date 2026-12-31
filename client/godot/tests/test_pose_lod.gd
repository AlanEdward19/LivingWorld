extends "res://tests/test_base.gd"
## #564 (AD-394): perto da multidão o cliente caía a 25-38 FPS: a vila de até 150 pessoas posava todo mundo a cada quadro, até quem
## estava atrás da câmera (~150 poses por quadro), e na cidade de mais de 150 a vista de gente (3ª pessoa) tirava braços e pernas de
## quem estava colado no corpo (o zoom da isométrica valia ali). Agora o LOD da pose é pelo tamanho na tela.

const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const PoseLod := preload("res://Scenes/render/pose_lod.gd")
const FarMerge := preload("res://Scenes/render/npc_far_merge.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")


class FakeStore:
	var npcs := {}
	var lying := {}
	var last_tick := 0


var _camera: Camera3D


## Câmera de gente (perspectiva, 70°) na origem olhando para -Z, ou isométrica (ortogonal) com `size` de altura vista.
func _view(ortho: bool = false, size: float = 22.0) -> void:
	_camera = Camera3D.new()
	tree.root.add_child(_camera)
	_camera.projection = Camera3D.PROJECTION_ORTHOGONAL if ortho else Camera3D.PROJECTION_PERSPECTIVE
	_camera.fov = 70.0
	_camera.size = size
	_camera.far = 500.0
	_camera.position = Vector3(0, 1, 0)
	_camera.make_current()


## `spots` = posições; ids de 1 em diante. Todos parados no lugar.
func _crowd(spots: Array) -> NpcRenderer:
	var renderer := NpcRenderer.new()
	renderer.store = FakeStore.new()
	tree.root.add_child(renderer)
	for i in spots.size():
		var actor := NpcActor.new()
		renderer.add_child(actor)
		actor.setup(i + 1, Vector2i(0, 0), 5, null)
		actor.position = spots[i]
		renderer.nodes[i + 1] = actor
	return renderer


func _done(renderer: NpcRenderer) -> void:
	renderer.free()
	_camera.free()


## Os de perto (3), a multidão longe (120, a 35-60 unidades na frente) e quem está atrás da câmera (20).
func _plaza() -> Array:
	var spots := [Vector3(-1, 0, -4), Vector3(0, 0, -5), Vector3(1.5, 0, -6)]
	for i in 120:
		spots.append(Vector3(-15.0 + (i % 12) * 2.5, 0, -35.0 - (i / 12) * 2.5))
	for i in 20:
		spots.append(Vector3(-5.0 + i * 0.5, 0, 12.0))
	return spots


func test_near_people_pose_every_frame_far_ones_within_budget_and_none_behind_the_camera() -> void:
	_view()
	var renderer := _crowd(_plaza())
	var clocks := {}
	for id in renderer.nodes:
		clocks[id] = renderer.nodes[id]._clock
	var posed_far := {}
	var worst_frame := 0
	for frame in 40:
		FrameCost.reset()
		var before := {}
		for id in renderer.nodes:
			before[id] = renderer.nodes[id]._clock
		renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, false, false)
		worst_frame = maxi(worst_frame, int(FrameCost.count.get("npc_pose", 0)))
		for id in [1, 2, 3]:
			check(renderer.nodes[id]._clock > before[id], "quadro %d: quem está perto (%d) posa todo quadro" % [frame, id])
		for id in range(4, 124):
			if renderer.nodes[id]._clock > before[id]:
				posed_far[id] = true
	check(worst_frame <= 3 + PoseLod.BUDGET, "no máximo %d poses por quadro (3 de perto + %d de longe); veio %d" % [3 + PoseLod.BUDGET, PoseLod.BUDGET, worst_frame])
	eq(posed_far.size(), 120, "a multidão de longe segue animada (ninguém congelado): pessoas posadas em 40 quadros")
	for id in range(124, 144):
		eq(renderer.nodes[id]._clock, clocks[id], "atrás da câmera (%d) não posa" % id)
	_done(renderer)


## #1188: acima de 125 FPS os de perto se revezam: cada um posa mais de 60 vezes por segundo, nunca todos no mesmo quadro, e o tempo da pose é
## o mesmo. O corpo do jogador e o selecionado posam em todo quadro.
func test_above_125_fps_near_people_take_turns_and_lose_no_time() -> void:
	eq([30.0, 60.0, 120.0, 160.0, 280.0].map(func(fps): return PoseLod.skip_for(1.0 / fps)), [1, 1, 1, 2, 3], "de quantos em quantos quadros")
	_view()
	var spots: Array = []
	for i in 8:
		spots.append(Vector3(-2.0 + i * 0.5, 0, -5))
	var renderer := _crowd(spots)
	renderer._beat = 1.0 / 160.0
	renderer.nodes[1].driven = true
	renderer.selected = 2
	var posed := {}
	var began := {}
	for id in renderer.nodes:
		began[id] = renderer.nodes[id]._clock
	var most := 0
	for frame in 160:
		var before := {}
		for id in renderer.nodes:
			before[id] = renderer.nodes[id]._clock
		renderer.advance(1.0 / 160.0, Vector3.ZERO, 200.0, false, false)
		most = maxi(most, renderer.full_posed)
		for id in renderer.nodes:
			posed[id] = int(posed.get(id, 0)) + int(renderer.nodes[id]._clock > before[id])
	eq([posed[1], posed[2]], [160, 160], "o jogador e o selecionado: todo quadro")
	for id in range(3, 9):
		check(posed[id] >= 79, "%d: %d poses em 1 s" % [id, posed[id]])
		check(absf(renderer.nodes[id]._clock - began[id] - 1.0) < 0.02, "%d: o tempo não se perde (%.3f s)" % [id, renderer.nodes[id]._clock - began[id]])
	check(most <= 5, "os dois de sempre e metade dos outros por quadro; veio %d" % most)
	_done(renderer)


## #1188: acima de 60 FPS a fila de quem não está perto se divide pelos quadros: ninguém fica para trás e nenhum quadro leva a multidão inteira.
func test_above_60_fps_the_far_queue_is_spread_and_nobody_starves() -> void:
	eq([30.0, 60.0, 120.0, 240.0, 1000.0].map(func(fps): return PoseLod.spread_for(1.0 / fps)), [1, 1, 2, 4, 6], "por quantos quadros")
	_view()
	var renderer := _crowd(_plaza())
	renderer._beat = 1.0 / 240.0
	var last := {}
	var longest := 0
	var most := 0
	for frame in 240:
		var before := {}
		for id in range(4, 124):
			before[id] = renderer.nodes[id]._clock
		renderer.advance(1.0 / 240.0, Vector3.ZERO, 200.0, false, false)
		if frame >= 40: # a fila já assentou
			most = maxi(most, renderer.lod_posed)
		for id in range(4, 124):
			if renderer.nodes[id]._clock > before[id]:
				longest = maxi(longest, frame - int(last.get(id, 0)))
				last[id] = frame
	eq(last.size(), 120, "todos posam")
	for id in last:
		longest = maxi(longest, 239 - int(last[id]))
	check(longest <= 24, "ninguém espera mais de 0,1 s (24 quadros); veio %d" % longest)
	check(most <= 20, "as poses se espalham pelos quadros; veio %d" % most)
	_done(renderer)


func test_person_view_in_a_crowd_keeps_limbs_near_and_far_figure_far() -> void:
	_view()
	var spots := _plaza()
	for i in 40: # mais de 150 pessoas: a multidão (AD-189)
		spots.append(Vector3(-20.0 + i, 0, -80.0))
	var renderer := _crowd(spots)
	renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, true, false) # o zoom da isométrica ficou longe (far_zoom) ao entrar no corpo
	for id in [1, 2, 3]:
		check(not renderer.nodes[id].far_lod, "colado no corpo (%d): com braços e pernas" % id)
		check(renderer.nodes[id]._arms[0].visible and renderer.nodes[id]._legs[0].visible, "os braços e as pernas de %d aparecem" % id)
	for id in range(144, 184):
		check(renderer.nodes[id].far_lod, "a 80 unidades (%d): figura de longe" % id)
	_done(renderer)


func test_iso_far_zoom_still_draws_the_far_figure_for_everyone() -> void:
	_view(true, 30.0)
	_camera.rotation = Vector3(-PI / 2.0, 0, 0) # de cima
	_camera.position = Vector3(0, 40, 0)
	var spots := []
	for i in 160:
		spots.append(Vector3(-10.0 + (i % 16) * 1.3, 0, -8.0 + (i / 16) * 1.6))
	var renderer := _crowd(spots)
	renderer.advance(1.0 / 60.0, Vector3.ZERO, 45.0, true, false)
	var far := 0
	for id in renderer.nodes:
		far += 1 if renderer.nodes[id].far_lod else 0
	eq(far, 160, "isométrica de longe na multidão: todos são a figura de longe (como antes)")
	_done(renderer)


func test_walking_closer_brings_limbs_back_and_drops_the_merged_mesh_in_the_same_frame() -> void:
	_view()
	var spots := []
	for i in 160:
		spots.append(Vector3(-20.0 + (i % 40), 0, -70.0 - (i / 40) * 2.0))
	var renderer := _crowd(spots)
	renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, true, false)
	renderer.far_merge.step(renderer.nodes, true, 1000000) # junta todo mundo (o orçamento do quadro faria isso em ~30 quadros)
	var walker: NpcActor = renderer.nodes[1]
	check(walker.far_lod and walker._body.get_node_or_null(FarMerge.NODE) != null, "controle: de longe, juntado na malha")
	walker.position = Vector3(0, 0, -4)
	renderer.advance(1.0 / 60.0, Vector3.ZERO, 200.0, true, false)
	check(not walker.far_lod, "chegou perto: braços e pernas de volta")
	var merged := walker._body.get_node_or_null(FarMerge.NODE) as MeshInstance3D
	check(merged == null or not merged.visible, "e a malha juntada sumiu no mesmo quadro (sem corpo duplo)")
	eq(walker._torso.layers, 1, "o tronco volta a se desenhar")
	_done(renderer)


func test_stride_by_screen_size_and_hysteresis() -> void:
	eq(PoseLod.stride_for(0.2, true), 1, "grande na tela: todo quadro")
	eq(PoseLod.stride_for(0.2, false), 1, "grande e parado: todo quadro também")
	eq(PoseLod.stride_for(0.05, true), 2, "médio")
	eq(PoseLod.stride_for(0.03, true), 3, "pequeno")
	eq(PoseLod.stride_for(0.01, true), 4, "muito pequeno")
	eq(PoseLod.stride_for(0.01, false), 8, "muito pequeno e parado: a respiração é lenta")
	check(PoseLod.far_for(PoseLod.FAR_FRAC * 0.9, false), "abaixo do limiar vira figura de longe")
	check(PoseLod.far_for(PoseLod.FAR_FRAC * 1.1, true), "já de longe: fica até passar a histerese")
	check(not PoseLod.far_for(PoseLod.FAR_FRAC * 1.1, false), "de perto: não vira de longe logo acima do limiar")


func test_screen_fraction_off_screen_behind_and_by_distance() -> void:
	_view()
	var lod := PoseLod.new()
	lod.begin(_camera, 16.0 / 9.0)
	check(lod.screen_frac(Vector3(0, 0, -5), 1.0) > lod.screen_frac(Vector3(0, 0, -20), 1.0), "mais perto, maior na tela")
	eq(lod.screen_frac(Vector3(0, 0, 10), 1.0), 0.0, "atrás da câmera: fora da tela")
	eq(lod.screen_frac(Vector3(60, 0, -5), 1.0), 0.0, "muito ao lado: fora da tela")
	check(lod.screen_frac(Vector3(4, 0, -5), 1.0) > 0.0, "na borda, com a margem do braço: na tela")
	check(lod.screen_frac(Vector3(0, 0, -5), 0.5) < lod.screen_frac(Vector3(0, 0, -5), 1.0), "criança menor na tela")
	lod.begin(null, 1.0)
	eq(lod.screen_frac(Vector3(0, 0, 10), 1.0), 1.0, "sem câmera: todos na tela (o raio de antes decide)")
	_camera.free()


## #692: quem voa alto está na tela onde é desenhado: com o chão fora do quadro, o corpo segue posando na altura dele.
func test_a_flying_body_is_seen_where_it_is_drawn() -> void:
	_view()
	_camera.position = Vector3(0, 12, 0)
	var renderer := _crowd([Vector3(0, 0, -5), Vector3(1, 0, -5)])
	var flyer = renderer.nodes[1]
	renderer.powers_on = true # como o diretor avisa
	flyer.power = preload("res://Scenes/power/power_body.gd").new(flyer)
	flyer.power.strike_pose("hover", true)
	flyer.power.lift = 11.5 / flyer.scale.y
	var grounded: float = renderer.nodes[2]._clock
	renderer.advance(1.0 / 60.0, Vector3(0, 12, 0), 200.0, false, false)
	check(absf(flyer._body.global_position.y - 12.0) < 0.8, "desenhado no alto (%.2f)" % flyer._body.global_position.y)
	eq(renderer.nodes[2]._clock, grounded, "quem ficou no chão, fora da tela, não posa")
	_done(renderer)
