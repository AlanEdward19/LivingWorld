extends "res://tests/test_base.gd"
## #536: trocar de vista (mundo ↔ cidade), entrar no mundo e abrir o modo comprar sem quadro parado nem salto de câmera.

const HttpTransport := preload("res://Contract/http_transport.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const LateFree := preload("res://Contract/late_free.gd")
const Store := preload("res://Store/world_store.gd")
const GroundRenderer := preload("res://Scenes/render/ground_renderer.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const CityGround := preload("res://tests/test_city_ground.gd")
const FurnitureThumb := preload("res://Scenes/furniture_thumb.gd")
const BuyTests := preload("res://tests/test_buy_mode.gd")
const ObjectFactory := preload("res://Scenes/object_factory.gd")

const CHUNKS := 240


## Servidor de uma resposta só, em `Transfer-Encoding: chunked` com CHUNKS pedaços (como o ASP.NET manda o retrato do mundo).
class ChunkedServer:
	var listener := TCPServer.new()
	var peer: StreamPeerTCP
	var port := 0
	var sent := false
	var request := ""

	func start() -> bool:
		for candidate in range(5536, 5590):
			if listener.listen(candidate, "127.0.0.1") == OK:
				port = candidate
				return true
		return false

	func poll() -> void:
		if peer == null and listener.is_connection_available():
			peer = listener.take_connection()
		if peer == null or sent:
			return
		peer.poll()
		if peer.get_available_bytes() > 0:
			request += peer.get_utf8_string(peer.get_available_bytes())
		if not request.contains("\r\n\r\n"):
			return
		var out := "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n"
		for i in CHUNKS:
			var piece := ("[" if i == 0 else ",") + str(i) + ("]" if i == CHUNKS - 1 else "")
			out += "%x\r\n%s\r\n" % [piece.to_utf8_buffer().size(), piece]
		out += "0\r\n\r\n"
		peer.put_data(out.to_utf8_buffer())
		sent = true


func test_a_chunked_snapshot_arrives_in_a_few_frames_not_one_chunk_per_frame() -> void:
	var server := ChunkedServer.new()
	check(server.start(), "porta livre")
	var transport = HttpTransport.new()
	tree.root.add_child(transport)
	transport.base_url = "http://127.0.0.1:%d" % server.port
	var frames := [0]
	var pump := func():
		if server.sent:
			frames[0] += 1 # só a leitura conta (conectar numa máquina carregada leva quadros que não são do problema)
			OS.delay_msec(16) # um quadro de jogo (60 fps): o quadro do teste sem tela, vazio, dura microssegundos
		server.poll()
	tree.process_frame.connect(pump)
	var response: Dictionary = await transport.request("GET", "/visual/subscribe?scope=World")
	tree.process_frame.disconnect(pump)
	eq([response.status, (response.body as Array).size()], [200, CHUNKS], "a resposta inteira chega")
	check(frames[0] < CHUNKS / 4, "em poucos quadros (%d), não um pedaço por quadro (o retrato de 4 MB levava 12 s)" % frames[0])
	server.listener.stop()
	transport.queue_free()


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
