extends "res://tests/test_base.gd"
## #536: trocar de vista (mundo ↔ cidade), entrar no mundo e abrir o modo comprar sem quadro parado nem salto de câmera.

const FrameCost := preload("res://Contract/frame_cost.gd")
const LateFree := preload("res://Contract/late_free.gd")
const Store := preload("res://Store/world_store.gd")
const GroundRenderer := preload("res://Scenes/render/ground_renderer.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const CityGround := preload("res://tests/test_city_ground.gd")
const FurnitureThumb := preload("res://Scenes/furniture_thumb.gd")
const BuyTests := preload("res://tests/test_buy_mode.gd")
const ObjectFactory := preload("res://Scenes/object_factory.gd")
const CityBatches := preload("res://tests/test_city_batches.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const Batches := preload("res://Scenes/render/building_batches.gd")
const CityRenderer := preload("res://Scenes/render/city_renderer.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")


## A leitura do retrato em segundo plano é unida mesmo se o stream que a esperava some no meio (o jogo fechou): tarefa nunca unida
## era solta depois de o Godot desligar a linguagem e o processo caía ao sair (CI: exit 134).
func test_a_snapshot_read_in_flight_is_joined_even_if_its_stream_is_dropped() -> void:
	FrameCost.unbounded_slices = false
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": CityGround.world_with_roads()})
	var stream = CursorStream.new(transport, tree)
	stream.validate_shapes = false
	stream.prepare = func(_envelope: Dictionary) -> Callable:
		return func() -> Variant:
			OS.delay_msec(300) # a leitura do retrato grande
			return null
	stream.subscribe("World") # sem esperar: quem a pediu solta o stream logo depois
	check(await wait_until(func(): return not CursorStream._reads.is_empty(), 30), "a leitura está em segundo plano")
	stream = null
	check(await wait_until(func(): return CursorStream._reads.is_empty()), "e é unida sem ninguém esperar por ela")
	FrameCost.unbounded_slices = true


## O retrato lido fora do quadro (o download em thread é da #548: test_snapshot_download.gd).
func test_the_snapshot_read_off_frame_is_adopted_and_matches_the_one_read_on_the_main_thread() -> void:
	for env in [CityGround.world_with_roads(), CityGround.city_with_lot()]:
		var direct := Store.new()
		if Store.scope_name(env.scope.kind) != "World":
			direct.apply_snapshot(CityGround.world_with_roads())
		direct.apply_snapshot(env.duplicate(true))
		var drafted := Store.new()
		if Store.scope_name(env.scope.kind) != "World":
			drafted.apply_snapshot(CityGround.world_with_roads())
		var copy: Dictionary = env.duplicate(true)
		var job: Callable = drafted.prepare_snapshot(copy)
		var out := []
		var task := WorkerThreadPool.add_task(func(): out.append(job.call())) # a leitura roda em outro fio, sem tocar no Store
		WorkerThreadPool.wait_for_task_completion(task)
		copy[Store.DRAFT_KEY] = out[0]
		drafted.apply_snapshot(copy)
		check(is_same(drafted.npcs, out[0].npcs), "o rascunho lido fora do quadro é adotado (troca de referência)")
		eq([drafted.kind, drafted.roads, drafted.npcs, drafted.buildings, drafted.cities, drafted.terrain, drafted.map_size, drafted.city],
			[direct.kind, direct.roads, direct.npcs, direct.buildings, direct.cities, direct.terrain, direct.map_size, direct.city],
			"o mesmo estado que a leitura no fio principal (%s)" % env.scope.kind)


func test_road_cells_are_reused_and_the_packed_buffer_matches_the_per_instance_layout() -> void:
	var store := Store.new()
	store.apply_snapshot(CityGround.world_with_roads())
	var ground := GroundRenderer.new()
	ground.store = store
	ground.rebuild()
	var first: PackedFloat32Array = ground.roads_instance.multimesh.buffer
	eq(ground.cache_hits, 0, "primeira vez: tudo desenhado")
	ground.rebuild()
	eq(ground.cache_hits, ground.drawn_roads.size(), "o mesmo retrato de novo: nenhuma célula refeita")
	eq(ground.roads_instance.multimesh.buffer, first, "e a malha é a mesma")
	var xf := Transform3D(Basis(Vector3.UP, 0.4).scaled(Vector3(0.3, 0.02, 0.7)), Vector3(3.5, 0.014, -2.25))
	# o leiaute documentado do MultiMesh 3D com cor: 3 linhas [base.x.k, base.y.k, base.z.k, origem.k] e depois r, g, b, a
	# (o servidor de render sem tela dos testes não guarda o buffer: confere-se o leiaute, não a leitura de volta)
	var b: PackedFloat32Array = GroundRenderer._packed([[xf, Color(0.2, 0.4, 0.6, 1.0)]])
	eq(b.size(), 16, "16 números por peça")
	var back := Transform3D(Basis(Vector3(b[0], b[4], b[8]), Vector3(b[1], b[5], b[9]), Vector3(b[2], b[6], b[10])), Vector3(b[3], b[7], b[11]))
	check(back.is_equal_approx(xf), "a peça no buffer é a mesma de set_instance_transform")
	check(Color(b[12], b[13], b[14], b[15]).is_equal_approx(Color(0.2, 0.4, 0.6, 1.0)), "e a cor também")
	ground.free()


func test_switching_scope_draws_layer_by_layer_and_the_old_city_leaves() -> void:
	var app = await CityGround.city_app(tree)
	check(app.world_view.buildings.nodes.size() > 0, "a cidade está desenhada")
	FrameCost.unbounded_slices = false
	var seen := {}
	app.store.reloaded.connect(func(kind: String): seen[kind] = [app.world_view.staging, app.world_view.ground.road_pieces])
	await app.enter_scope("World", "")
	check(await wait_until(func(): return seen.has("World")), "o retrato do mundo chegou")
	eq(seen.get("World", [false])[0], true, "as camadas entram uma por quadro, não todas no quadro em que o retrato chega")
	check(await wait_until(func(): return not app.world_view.staging and not app.world_view.ground.drawing()), "e terminam")
	check(await wait_until(func(): return app.world_view.buildings.hiding_count() == 0), "os prédios da cidade saem aos poucos, até o fim")
	eq(app.world_view.buildings.nodes.size(), 0, "nenhum prédio da cidade fica no mundo")
	check(app.world_view.ground.road_pieces > 0, "o chão do mundo foi desenhado")
	FrameCost.unbounded_slices = true
	app.queue_free()


func test_releasing_a_big_snapshot_happens_off_the_main_thread() -> void:
	FrameCost.unbounded_slices = false
	var before := LateFree.dropped
	var big := {}
	for i in 2000:
		big[i] = {"name": "pessoa %d" % i, "cells": [i, i + 1]}
	LateFree.drop(big)
	big = {}
	await tree.process_frame
	await tree.process_frame
	eq(LateFree.dropped, before + 1, "o pacote foi solto numa tarefa do WorkerThreadPool")
	check(await wait_until(func(): return LateFree._tasks.is_empty()), "e a tarefa é recolhida")
	FrameCost.unbounded_slices = true


func test_opening_the_buy_view_rises_smoothly_without_a_camera_jump() -> void:
	var rig := CameraRig.new()
	var body := Node3D.new()
	rig.add_child(body)
	rig.set_mode(rig.THIRD)
	rig.follow(body)
	for i in 30:
		rig._process(0.016)
	var last: Vector3 = rig._world_xf().origin
	rig.set_build_view(true, Vector3(2, 0, 2), 14.0, 0.3)
	var worst := 0.0
	for i in 40:
		rig._process(0.016)
		var now: Vector3 = rig._world_xf().origin
		worst = maxf(worst, now.distance_to(last))
		last = now
	check(worst < 2.0, "nenhum quadro pula (o pior passo foi %.2f; antes, 80 unidades num quadro)" % worst)
	eq(rig.camera.projection, Camera3D.PROJECTION_ORTHOGONAL, "no fim da subida, a vista de comprar de sempre (ortogonal)")
	check(absf(rig.camera.position.z - rig.build_reach()) < 0.01, "à distância que enquadra a casa igual")
	rig.free()


func test_the_buy_catalog_thumbnails_enter_a_few_per_frame() -> void:
	var sofa: Dictionary = BuyTests.SOFA
	var factory := ObjectFactory.new([sofa])
	FrameCost.unbounded_slices = false
	var panel := VBoxContainer.new()
	tree.root.add_child(panel)
	for i in 7:
		panel.add_child(FurnitureThumb.make(factory, sofa, 64))
	var drawn := func() -> int: return panel.get_children().filter(func(t): return t.texture != null).size()
	eq(drawn.call(), 0, "abrir o painel não desenha o catálogo inteiro no mesmo quadro (um mundo 3D por miniatura)")
	await tree.process_frame
	check(drawn.call() <= FurnitureThumb.THUMBS_PER_FRAME, "poucas por quadro (%d)" % drawn.call())
	check(await wait_until(func(): return drawn.call() == 7), "e todas aparecem")
	eq(FurnitureThumb.pending(), 0, "nada fica na fila")
	FrameCost.unbounded_slices = true
	panel.queue_free()


## As regiões das cidades do mapa-múndi ficam guardadas na vista da cidade (escondidas e sem clique) e voltam sem ser refeitas.
func test_the_world_city_regions_are_kept_while_inside_a_city_and_come_back_unchanged() -> void:
	var cities := CityRenderer.new()
	tree.root.add_child(cities)
	var store := Store.new()
	store.kind = "World"
	store.cities = {"city-a": {"id": "city-a", "name": "Acácias", "population": 2, "bounds": Rect2i(10, 14, 3, 3), "location": Vector2i(11, 15),
		"density": {"inside": 1, "outdoors": 0, "pooled": 0, "temperature": 12, "actions": [{"action": -1, "count": 1}]}}}
	cities.rebuild(store)
	var region: Node3D = cities.nodes["city-a"]
	store.kind = "City"
	cities.rebuild(store)
	eq([cities.visible, cities.process_mode], [false, Node.PROCESS_MODE_DISABLED], "na cidade: escondidas e fora da física (sem clique)")
	store.kind = "World"
	cities.rebuild(store)
	check(is_same(cities.nodes["city-a"], region) and cities.visible, "de volta ao mundo: as mesmas, sem refazer")
	store.cities["city-a"].population = 3
	cities.rebuild(store)
	check(not is_same(cities.nodes["city-a"], region), "a cidade mudou: redesenhada")
	cities.queue_free()


## O lote de prédios de um quadrado (juntar vértices e empacotar a malha: 20–40 ms num quadro ao entrar na cidade) é montado numa
## tarefa e entra num quadro seguinte, com o mesmo desenho; refazer já (sair do lote) deixa velho o que estava montando.
func test_a_city_lot_is_assembled_in_the_background_and_a_stale_one_is_dropped() -> void:
	FrameCost.unbounded_slices = true
	var now = BuildingRenderer.new()
	tree.root.add_child(now)
	now.rebuild(CityBatches._store(12))
	now.batches.flush()
	var solid_now := CityBatches._triangles(now.batches.find_children("Solid", "MeshInstance3D", true, false))
	now.queue_free()
	var game = BuildingRenderer.new()
	tree.root.add_child(game)
	game.rebuild(CityBatches._store(12))
	game.set_process(false)
	FrameCost.unbounded_slices = false
	var flushed := func() -> bool:
		game.batches.flush(Batches.FLUSH_MS)
		return game.batches.pending() == 0
	game.batches.flush(Batches.FLUSH_MS)
	eq(game.batches.chunk_count(), 0, "no quadro do flush nenhum lote é montado no fio principal")
	check(game.batches.pending() > 0, "os quadrados estão montando")
	check(await wait_until(flushed), "e entram em quadros seguintes")
	eq(game.batches.batched_count(), 12, "todas as casas no lote")
	eq(CityBatches._triangles(game.batches.find_children("Solid", "MeshInstance3D", true, false)), solid_now, "o mesmo desenho do lote feito na hora")
	var key: Vector2i = game.batches._members.keys()[0]
	var id: int = game.batches._members[key].keys()[0]
	game.batches._dirty[key] = "all"
	game.batches.flush(Batches.FLUSH_MS)
	check(game.batches._jobs.has(key), "o quadrado está montando de novo")
	game.batches.set_mode(id, true, false) # sai do lote já: o que estava montando ficou velho
	check(await wait_until(flushed), "o velho é descartado")
	eq(game.batches.is_alone(id), true, "e a casa que saiu não volta ao lote pelo resultado velho")
	FrameCost.unbounded_slices = true
	game.queue_free()
