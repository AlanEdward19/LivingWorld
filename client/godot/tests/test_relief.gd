extends "res://tests/test_base.gd"
## #308 (ADR-0072): o relevo e o subsolo no cliente: tudo pousa na altura que o motor diz, a malha em blocos tem níveis de detalhe sem
## fresta, o corte mostra a camada certa, a gruta não deixa atravessar a pedra, e o mundo plano fica como era.

const Grid := preload("res://Scenes/grid.gd")
const HillMesh := preload("res://Scenes/render/hill_mesh.gd")
const LampGlow := preload("res://Scenes/render/lamp_glow.gd")
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const SkyLife := preload("res://Scenes/sky_life.gd")
const Strata := preload("res://Scenes/render/strata.gd")
const CaveMesh := preload("res://Scenes/render/cave_mesh.gd")
const MineRenderer := preload("res://Scenes/render/mine_renderer.gd")
const Underground := preload("res://Scenes/underground.gd")
const Scenery := preload("res://Scenes/scenery.gd")
const CityGround := preload("res://tests/test_city_ground.gd")
const AppTest := preload("res://tests/test_app.gd")
const BuildingRenderer := preload("res://Scenes/render/building_renderer.gd")
const CavePlaces := preload("res://Scenes/cave_places.gd")
const CityRenderer := preload("res://Scenes/render/city_renderer.gd")
const NpcRenderer := preload("res://Scenes/render/npc_renderer.gd")
const NpcActor := preload("res://Scenes/npc_actor.gd")
const RouteWalk := preload("res://Scenes/route_walk.gd")
const BuyModeTest := preload("res://tests/test_buy_mode.gd")
const InteriorTest := preload("res://tests/test_interior_view.gd")
const WorldStore := preload("res://Store/world_store.gd")
const Surface := preload("res://Scenes/render/terrain_surface.gd")
const Water := preload("res://Scenes/render/water_renderer.gd")
const TerrainRenderer := preload("res://Scenes/render/terrain_renderer.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const FairStalls := preload("res://Scenes/render/fair_stalls.gd")
const PowerRoom := preload("res://Scenes/power/power_room.gd")
const Damage := preload("res://Scenes/power/structure_damage.gd")

const M := 1.5 ## metros por célula


## Um relevo de `w` × `h` células cuja altura em metros no canto (x, y) é `height_of(x, y)`.
func _hills(w: int, h: int, height_of: Callable) -> void:
	Grid.cell_meters = M
	var corners := PackedFloat32Array()
	for y in h + 1:
		for x in w + 1:
			corners.append(height_of.call(x, y))
	Grid.use_hills(corners.to_byte_array(), w, h)


func test_the_flat_world_has_no_lift_and_pays_nothing() -> void:
	Grid.clear_hills()
	check(not Grid.hilly(), "sem relevo")
	eq(Grid.to_world(Vector2i(3, 4)), Vector3(3.5, 0, 4.5), "a célula no plano de sempre")
	eq(Grid.lift_at(9.0, 9.0), 0.0, "sem altura")
	eq(Grid.laid(Basis.IDENTITY, Vector3(3, 0, 3)), Basis.IDENTITY, "a peça de chão não se inclina")
	Grid.use_hills(PackedByteArray([1, 2, 3, 4]), 5, 5)
	check(not Grid.hilly(), "lista de tamanho errado não vira relevo")
	var mines := MineRenderer.new()
	mines.show_caves([])
	mines.show_mines([])
	eq(mines._mesh.mesh, null, "nenhuma malha")
	mines.free()


func test_everything_stands_on_the_engine_height() -> void:
	_hills(8, 8, func(x, _y): return x * 3.0) # sobe 3 m por célula = 2 unidades
	check(absf(Grid.lift_at(2.25, 5.5) - 4.5) < 0.001, "a altura interpola dentro da célula")
	check(absf(Grid.to_world(Vector2i(2, 5)).y - 5.0) < 0.001, "o centro da célula fica no meio da subida")
	check(absf(Grid.tilt_at(2.5, 5.5).x - 2.0) < 0.001, "a inclinação é a do terreno")
	check(absf(Grid.laid(Basis.IDENTITY, Vector3(2.5, 0, 5.5)).x.y - 2.0) < 0.001, "a peça deitada sobe com a encosta")
	var root := Node3D.new()
	var wall := Node3D.new()
	root.add_child(wall)
	root.set_meta("box", AABB(Vector3.ZERO, Vector3.ONE))
	BuildingRenderer.raise(root, {"cell": Vector2i(2, 5), "footprint": []})
	check(absf(wall.position.y - 5.0) < 0.001 and absf((root.get_meta("box") as AABB).position.y - 5.0) < 0.001, "o prédio e a caixa dele sobem juntos")
	root.free()
	Grid.clear_hills()


## #1320: a margem que desce em degraus na diagonal tem uma luz só: nem o canto nem o meio da célula vira listra.
func test_a_diagonal_bank_has_no_stripes() -> void:
	var n := 33
	var heights := PackedFloat32Array()
	var colors := PackedColorArray()
	var flipped := {}
	for y in n:
		for x in n:
			heights.append(-0.45 if x > 8 + y / 2 else 0.0)
			colors.append(Color.WHITE)
	for y in range(8, 24):
		flipped[Vector2i(8 + y / 2, y)] = true
	var flat := PackedFloat32Array()
	flat.resize(n * n)
	var block: Dictionary = HillMesh.build({"lo": Vector2i.ZERO, "nx": n, "ny": n, "heights": heights, "colors": colors, "centers": {}, "flipped": flipped}, flat)[0]
	var normals: PackedVector3Array = block.mesh.surface_get_arrays(0)[Mesh.ARRAY_NORMAL]
	for off in [-1, 0, 1, 2]:
		for y in range(8, 23):
			var here := normals[y * n + 8 + y / 2 + off]
			check(here.dot(normals[(y + 1) * n + 8 + (y + 1) / 2 + off]) > 0.995, "canto %d da fileira %d acende como o seguinte" % [off, y])
	for cell: Vector2i in block.fans:
		check(normals[block.fans[cell]].dot(normals[cell.y * n + cell.x]) > 0.995, "e o meio da célula %s como o canto dela" % cell)
	check(normals[2 * n + 2].dot(Vector3.UP) > 0.9999, "longe da margem o chão plano fica como era")


func test_the_hill_mesh_has_levels_of_detail_and_keeps_the_heights() -> void:
	_hills(40, 32, func(x, y): return 6.0 * sin(x * 0.4) + 4.0 * cos(y * 0.3))
	var flat := PackedFloat32Array()
	flat.resize(41 * 33)
	var colors := PackedColorArray()
	colors.resize(41 * 33)
	var chunks := HillMesh.build({"nx": 41, "ny": 33, "heights": flat, "colors": colors}, Grid.hills)
	eq(chunks.size(), 2, "um bloco cheio e o resto")
	eq(chunks[0].lods, 4, "o bloco cheio tem quatro níveis além do completo")
	var arrays: Array = chunks[0].mesh.surface_get_arrays(0)
	var vertices: PackedVector3Array = arrays[Mesh.ARRAY_VERTEX]
	for i in range(0, 33 * 33, 37):
		check(absf(vertices[i].y - Grid.lift_at(vertices[i].x, vertices[i].z)) < 0.01, "o vértice %d está na altura do motor" % i)
	# o nível grosso tem bem menos triângulos e não usa vértice que não existe
	var rim := HillMesh._rim(33, 32, 32)
	var full := HillMesh._indices(33, 32, 32, 1, rim, 33 * 33)
	var coarse := HillMesh._indices(33, 32, 32, 8, rim, 33 * 33)
	check(coarse.size() * 7 < full.size(), "o nível de longe custa menos de um sétimo: %d contra %d" % [coarse.size(), full.size()])
	for i in coarse:
		check(i < vertices.size(), "índice dentro da lista")
	Grid.clear_hills()


## O horizonte (#540) continua o chão na altura 0: a encosta da borda desce até ele, sem degrau nem buraco.
func test_the_land_beyond_the_edge_comes_down_to_the_horizon() -> void:
	_hills(20, 16, func(x, y): return 9.0 + x * 0.5 + y * 0.3)
	var flat := PackedFloat32Array()
	flat.resize(21 * 17)
	var colors := PackedColorArray()
	colors.resize(21 * 17)
	colors.fill(Color(0.4, 0.5, 0.3, 1.0))
	var arrays := HillMesh.apron({"nx": 21, "ny": 17, "heights": flat, "colors": colors}, Grid.hills).surface_get_arrays(0)
	var normals: PackedVector3Array = arrays[Mesh.ARRAY_NORMAL]
	var edge := 0
	var rim := 0
	var i := 0
	for v: Vector3 in arrays[Mesh.ARRAY_VERTEX]:
		var off := Vector2(v.x - clampf(v.x, 0.0, 20.0), v.z - clampf(v.z, 0.0, 16.0)).length()
		if off == 0.0:
			edge += 1
			check(absf(v.y - Grid.lift_at(v.x, v.z)) < 0.01, "a borda %s emenda na malha do mapa" % v)
		elif off >= HillMesh.APRON[-1] - 0.01:
			rim += 1
			check(absf(v.y) < 0.001, "o fim %s está na altura do horizonte" % v)
		check(off <= HillMesh.APRON[-1] + 0.01, "a malha acaba onde a névoa e a mata do horizonte começam, nos cantos também: %s" % v)
		check(normals[i].y > 0.0, "a face olha para cima em %s" % v)
		i += 1
	check(edge >= 72 and rim > 72, "a volta inteira (%d na borda, %d no fim)" % [edge, rim])
	Grid.clear_hills()


func test_the_cloud_shadows_pass_over_the_mountain() -> void:
	_hills(20, 16, func(x, _y): return x * 3.0) # até 40 unidades
	var sky := SkyLife.new()
	sky.build(Vector2(20, 16))
	sky.shade.apply(1.0, 0.38, Vector3(0.5, 0.7, 0.3).normalized())
	check(sky.shade.visible, "com sol há mancha de nuvem")
	check("lw_cloud.zw * at.y" in sky.shade.chunk(),
		"#1091: a mancha pousa no ponto visto, em qualquer altura: não há nuvem que a serra atravesse")
	var slope: Vector2 = sky.shade.slope
	check(slope.x < 0.0 and slope.y < 0.0, "e na encosta alta ela anda para o lado do sol: %s" % slope)
	Grid.clear_hills()
	sky.free()


## A luz do lampião (#540) fica no chão da encosta, não enterrada na altura 0.
func test_the_lamp_light_lies_on_the_slope() -> void:
	_hills(30, 30, func(x, _y): return x * 1.5)
	var glow := LampGlow.new()
	glow.posts = LampPosts.new()
	glow.posts._lamps[1] = PackedVector2Array([Vector2(10.5, 4.5)])
	var spots: Array[Transform3D] = glow.places()
	eq(spots.size(), 1, "uma mancha")
	check(absf(spots[0].origin.y - Grid.lift_at(10.5, 4.5)) < 0.001 and spots[0].origin.y > 1.0, "na altura do chão (%.2f)" % spots[0].origin.y)
	check(absf((spots[0].basis * Vector3(1, 0, 0)).y - Grid.tilt_at(10.5, 4.5).x) < 0.001, "deitada na encosta")
	glow.free()
	Grid.clear_hills()


func test_trees_stand_on_the_slope_and_only_where_the_engine_says() -> void:
	_hills(30, 30, func(x, _y): return x * 1.5)
	var terrain := {}
	for x in 30:
		for y in 30:
			terrain[Vector2i(x, y)] = 1
	var bare := PackedByteArray()
	bare.resize(900)
	for i in 900:
		bare[i] = 1 if i % 30 < 15 else 0 # a metade oeste não sustenta árvore
	var scenery := Scenery.new()
	scenery.build(terrain, {}, [], bare, 30)
	check(scenery._tree_index.size() > 5, "há árvores")
	for cell: Vector2i in scenery._tree_index:
		check(cell.x >= 15, "nenhuma árvore em %s, onde o motor diz que não há" % cell)
	scenery.free()
	Grid.clear_hills()


func _layer(kind: String, top: float, bottom: float, rock = null) -> Dictionary:
	return {"kind": kind, "rock": rock, "resourceId": 6 if kind == "ore" else null, "resourceName": "Minério de ferro" if kind == "ore" else null,
		"topMeters": top, "bottomMeters": bottom}


func _section(width := 8) -> Dictionary:
	var columns := []
	for x in width:
		var h := x * 1.0
		columns.append({"heightMeters": h, "waterTableMeters": 5.0, "water": x == 0, "layers": [
			_layer("soil", 0.0, 1.0), _layer("rock", 1.0, 4.0, "limestone"), _layer("ore", 4.0, 6.0, "limestone"), _layer("rock", 6.0, h + 20.0, "shale")]})
	return {"y": 3, "cellMeters": M, "baseMeters": -20.0, "columns": columns}


func test_the_section_reads_the_layer_under_the_pointer() -> void:
	Grid.cell_meters = M
	var section := _section()
	var found := Strata.layer_at(section, 5, 0.5) # coluna a 5 m: 4,5 m embaixo
	eq(Strata.name_of(found.layer, Underground.ore_name(found.layer)), "Minério de ferro", "o veio, com o nome que o motor manda")
	check(absf(found.depth - 4.5) < 0.001, "a profundidade")
	eq(Strata.name_of(Strata.layer_at(section, 5, 3.0).layer), "Calcário", "a rocha de cima")
	eq(Strata.layer_at(section, 5, 6.0), {}, "acima do chão é ar")
	eq(Strata.layer_at(section, 99, 0.0), {}, "fora do mapa")


func test_the_section_mesh_has_no_gap_between_layers_nor_columns() -> void:
	Grid.cell_meters = M
	var section := _section()
	section.columns[3].layers.remove_at(2) # o veio some na coluna 3 (falha): as vizinhas não podem abrir fresta
	section.columns[3].layers[2].topMeters = 4.0
	var data := Strata.section_arrays(section)
	var left := {} # coluna -> [(topo, fundo)] na borda esquerda, na ordem
	for q in data.vertices.size() / 4:
		if data.vertices[q * 4].z == 0.0: # só as camadas (água e lençol ficam à frente)
			left.get_or_add(int(data.vertices[q * 4].x), []).append(Vector2(data.vertices[q * 4].y, data.vertices[q * 4 + 3].y))
	eq(left.size(), 8, "todas as colunas")
	for x: int in left:
		for k in range(1, left[x].size()):
			check(absf(left[x][k].x - left[x][k - 1].y) < 0.001, "coluna %d: a camada %d começa onde a de cima acaba" % [x, k])


func test_the_mine_cut_is_drawn_only_near_the_section() -> void:
	Grid.cell_meters = M
	var cut := {"x": 2, "y": 3, "depthMeters": 4.5, "dug": 1000, "left": 5, "resourceId": 6, "resourceName": "Minério de ferro", "shaft": true}
	var far := cut.duplicate()
	far.y = 9
	eq(Strata.mine_arrays(_section(), [{"cuts": [cut]}]).vertices.size(), 8, "o vão e a escora")
	eq(Strata.mine_arrays(_section(), [{"cuts": [far]}]).vertices.size(), 0, "a lavra de outra linha não entra no corte")
	var renderer := MineRenderer.new()
	renderer.mine_list = [{"workplaceId": 7, "spent": false, "mouth": {"x": 2, "y": 3}, "cuts": [cut]}]
	check("Minério de ferro" in renderer.describe(7) and "4,5 m" in renderer.describe(7), "a dica diz o que se tira e a que fundura: %s" % renderer.describe(7))
	eq(renderer.line_of(7), 3, "o corte que mostra a frente")
	renderer.free()


## Uma gruta em L de 5 × 3 num mapa de 10 × 10, piso a -2 m.
func _floors() -> PackedByteArray:
	var floors := PackedByteArray()
	floors.resize(200)
	for i in 100:
		floors.encode_s16(i * 2, CaveMesh.NONE)
	for cell in [Vector2i(2, 2), Vector2i(3, 2), Vector2i(4, 2), Vector2i(4, 3), Vector2i(4, 4), Vector2i(8, 8)]:
		floors.encode_s16((cell.y * 10 + cell.x) * 2, -200)
	return floors


func test_nobody_walks_through_the_cave_rock() -> void:
	Grid.cell_meters = M
	var cells := CaveMesh.gallery(_floors(), 10, Vector2i(2, 2))
	eq(cells.size(), 5, "só a galeria ligada à boca")
	eq(CaveMesh.gallery(_floors(), 10, Vector2i(0, 0)), {}, "na rocha não há galeria")
	var at := Vector2(2.5, 2.5)
	for _i in 200:
		at = CaveMesh.slide(cells, at, Vector2(0.05, 0.03))
		check(cells.has(Vector2i(at.floor())), "sempre dentro da gruta")
	check(at.x > 4.0 and at.y > 4.0, "desliza na parede e dobra o canto: %s" % at)
	check(absf(CaveMesh.floor_at(cells, at) - Grid.units(-2.0)) < 0.001, "pisa no chão do motor")
	check(CaveMesh.build(cells, 2.6, Vector2i(2, 2)).get_surface_count() == 1, "a galeria é uma malha só")


func _key(app: Node, code: int) -> void:
	var key := InputEventKey.new()
	key.keycode = code
	key.pressed = true
	if app.underground.is_open():
		app.underground._input(key)
	else:
		app._unhandled_input(key)


## A resposta de `/world/relief` de um mapa 10 × 10 que sobe 1 m por célula para leste, com a gruta em L e dois lugares nela.
func _relief_view() -> Dictionary:
	var corners := PackedFloat32Array()
	for y in 11:
		for x in 11:
			corners.append(x * 1.0)
	var none := PackedByteArray()
	none.resize(100)
	return {"version": "v1", "width": 10, "height": 10, "cellMeters": M,
		"corners": Marshalls.raw_to_base64(corners.to_byte_array()), "rock": Marshalls.raw_to_base64(none), "treeless": Marshalls.raw_to_base64(none),
		"caveFloors": Marshalls.raw_to_base64(_floors()), "caveHeightMeters": 2.6, "caveMouths": [{"x": 2, "y": 2}],
		"caveBeds": [[{"x": 4, "y": 2}, {"x": 4, "y": 4}]]}


func _hilly_app() -> Node:
	var transport = AppTest.new()._transport()
	transport.on("GET /world/relief", {"status": 200, "body": _relief_view()})
	transport.on("GET /world/mines", {"status": 200, "body": {"mines": []}})
	transport.on("GET /world/section", {"status": 200, "body": _section(10)})
	var app := AppTest.App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	return app


## A mina como o motor a responde depois da primeira célula: só o poço tem monte (`heap` nulo nas outras), e a esgotada não tem boca.
func test_a_mine_past_its_first_cell_passes_the_contract_and_is_drawn() -> void:
	var app = await _hilly_app()
	check(await wait_until(func(): return Grid.hilly() and app.world_view.mines.caves.size() == 1), "o relevo chegou")
	var mines = app.world_view.mines
	var before: int = mines._mesh.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX].size()
	var cut := {"x": 6, "y": 6, "depthMeters": 1.3, "dug": 1000, "resourceId": 6, "resourceName": "Minério de ferro", "left": 0, "shaft": true,
		"heap": {"x": 8, "y": 8, "radiusMeters": 1.2, "heightMeters": 0.84}}
	var next := {"x": 7, "y": 6, "depthMeters": 1.2, "dug": 1000, "resourceId": 6, "resourceName": null, "left": 3, "shaft": false, "heap": null}
	app.api.transport.on("GET /world/mines", {"status": 200, "body": {"mines": [
		{"workplaceId": 2, "spent": false, "mouth": {"x": 6, "y": 6}, "cuts": [cut, next]}, {"workplaceId": 3, "spent": true, "mouth": null, "cuts": []}]}})
	app.api.validate_shapes = true # como no jogo: a resposta fora do contrato é recusada inteira
	var response: Dictionary = await app.api.world_mines()
	check(response.ok, "o contrato aceita a resposta: %s" % [response.errors])
	await app.refresh_mines()
	eq(mines.mine_list.size(), 2, "as minas chegaram ao desenho")
	eq(mines.mines.keys(), [2], "só a que tem boca responde ao mouse")
	check(mines._mesh.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX].size() > before, "o poço e o monte entraram na malha")
	app.queue_free()
	await tree.process_frame


func test_the_keys_open_the_section_and_the_cave_and_give_the_view_back() -> void:
	old_keys()
	var app = await _hilly_app()
	check(await wait_until(func(): return Grid.hilly() and app.world_view.mines.caves.size() == 1), "o relevo e a boca da gruta chegaram")
	var under = app.underground
	check(not under.is_processing() and not under.is_processing_input(), "fechado desde o começo: nada roda por quadro")
	_key(app, KEY_U)
	check(await wait_until(func(): return under._camera.current), "U abre o corte e a vista passa para ele")
	eq(under.state, Underground.SECTION, "é o corte")
	var row: int = under.row
	_key(app, KEY_S if row < 5 else KEY_W)
	check(under.row != row, "W e S movem a linha do corte")
	check(await wait_until(func(): return app.api.transport.calls.has("GET /world/section?y=%d" % under.row)), "e pede a linha nova")
	_key(app, KEY_ESCAPE)
	check(not under.is_open() and app.rig.camera.current and not under.is_processing(), "Esc devolve a câmera e nada segue rodando")
	_key(app, KEY_G)
	eq(under.state, Underground.CAVE, "G entra na gruta")
	eq(under.cells.size(), 5, "na galeria do motor")
	under.walk(Vector2(0, -1), 0.1)
	check(under.cells.has(Vector2i(under.at.floor())), "anda sem sair dela")
	_key(app, KEY_G)
	check(not under.is_open() and app.rig.camera.current, "G sai")
	_key(app, KEY_G)
	app.player_mode = true
	under._process(0.01)
	check(not under.is_open(), "assumir um corpo fecha a vista de baixo")
	app.player_mode = false
	app.queue_free()
	Grid.clear_hills()


func test_a_flat_world_has_neither_section_nor_cave() -> void:
	old_keys()
	var transport = AppTest.new()._transport()
	var app = AppTest.App.new()
	tree.root.add_child(app)
	await app.start(transport, false)
	_key(app, KEY_U)
	_key(app, KEY_G)
	check(not app.underground.is_open() and app.rig.camera.current, "o mundo plano só avisa")
	check(not transport.calls.any(func(c): return c.begins_with("GET /world/section") or c.begins_with("GET /world/mines")), "e não pede nada do subsolo")
	app.queue_free()


## O transporte falso que segura a resposta do relevo.
class SlowRelief extends "res://tests/fake_transport.gd":
	var held := true

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		var response: Dictionary = super.request(method, path, body, extra_headers)
		while held and path.begins_with("/world/relief"):
			await Engine.get_main_loop().process_frame
		return response


## Um prédio que chega com o pedido do relevo em curso não fica sem patamar: a resposta que vinha pode não o ter, e o cliente pede de novo.
func test_a_building_that_arrives_during_the_relief_request_is_asked_again() -> void:
	var app = await _hilly_app()
	check(await wait_until(func(): return not app._relief_pending), "nada em curso")
	var slow := SlowRelief.new()
	slow.routes = app.api.transport.routes
	app.api.transport = slow
	var before: int = app.api.transport.count_calls("GET /world/relief")
	app.refresh_relief()
	app.refresh_relief() # o segundo prédio, antes da resposta do primeiro
	eq(app.api.transport.count_calls("GET /world/relief"), before + 1, "um pedido por vez")
	slow.held = false
	check(await wait_until(func(): return app.api.transport.count_calls("GET /world/relief") == before + 2 and not app._relief_pending), "e outro depois dele")
	app.queue_free()
	Grid.clear_hills()


## Da serra ao menu e à cidade plana: as alturas são estáticas e não podem ficar do mundo anterior.
func test_leaving_the_hills_for_a_flat_world_flattens_everything() -> void:
	for answer in [{"status": 200, "body": {"version": "", "width": 0, "height": 0, "corners": "", "caveMouths": [], "caveBeds": []}}, {"status": 500, "body": {}}]:
		var hilly = await _hilly_app()
		check(Grid.hilly() and Grid.lift_at(8.0, 5.0) > 1.0, "a serra está de pé")
		eq(CavePlaces.beds.size(), 2, "com os lugares da gruta")
		hilly.queue_free()
		var transport = AppTest.new()._transport()
		transport.on("GET /world/relief", answer)
		var flat = AppTest.App.new()
		tree.root.add_child(flat)
		await flat.start(transport, false)
		check(not Grid.hilly(), "resposta %s: nenhum morro sobra" % answer.status)
		eq(Grid.to_world(Vector2i(8, 5)), Vector3(8.5, 0, 5.5), "gente, casa, câmera e clique no plano")
		eq(CavePlaces.beds, {}, "nem lugar de gruta")
		eq(flat.world_view.mines.caves.size(), 0, "nem boca")
		flat.queue_free()
		await tree.process_frame


func test_the_spoil_heap_is_drawn_where_the_engine_reserved_it() -> void:
	_hills(40, 40, func(x, _y): return x * 0.5)
	var cut := {"x": 10, "y": 10, "depthMeters": 4.5, "dug": 1000, "left": 5, "resourceId": 6, "resourceName": "Ferro", "shaft": true, "heap": null}
	var renderer := MineRenderer.new()
	var mine := {"workplaceId": 7, "spent": true, "mouth": {"x": 10, "y": 10}, "cuts": [cut]}
	renderer.show_mines([mine.duplicate(true)]) # como na leitura do motor: cada resposta é outra lista
	var bare: AABB = renderer._mesh.mesh.get_aabb()
	check(bare.end.x < 13.0, "sem monte do motor, só o poço: %s" % bare)
	cut.heap = {"x": 20, "y": 10, "radiusMeters": 3.0, "heightMeters": 2.1}
	mine.spent = false
	renderer.show_mines([mine.duplicate(true)])
	var box: AABB = renderer._mesh.mesh.get_aabb()
	check(box.end.x > 22.0 and box.end.x < 22.8, "o monte vai até o raio do motor em volta de (20, 10): %s" % box)
	var above := 0.0
	var vertices: PackedVector3Array = renderer._mesh.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	for v in vertices:
		if v.x > 17.9:
			var far := Vector2(v.x - 20.5, v.z - 10.5).length()
			check(far < 2.2, "nada fora do chão marcado: %s" % v)
			above = maxf(above, v.y - Grid.lift_at(v.x, v.z))
	check(absf(above - Grid.units(2.1)) < 0.1, "com a altura do motor: %.2f" % above)
	renderer.free()
	Grid.clear_hills()


## Quem dorme na gruta fica no piso dela, cada um no seu lugar, e não em cima do morro nem dentro da boca.
func test_who_sleeps_in_the_cave_lies_on_its_floor() -> void:
	var view := _relief_view()
	Grid.cell_meters = M
	Grid.use_hills(Marshalls.base64_to_raw(view.corners), 10, 10)
	CavePlaces.use(view)
	var bed := Vector2i(4, 4)
	var renderer := NpcRenderer.new()
	tree.root.add_child(renderer)
	var sleeper := NpcActor.new()
	var outside := NpcActor.new()
	renderer.add_child(sleeper)
	renderer.add_child(outside)
	sleeper.setup(1, bed, 1, null)
	outside.setup(2, Vector2i(6, 6), 1, null)
	renderer.nodes = {1: sleeper, 2: outside}
	renderer._join(1, bed)
	renderer._join(2, Vector2i(6, 6))
	for _i in 200:
		sleeper.advance_motion(0.05)
		outside.advance_motion(0.05)
	var floor_y := Grid.units(-2.0)
	check(absf(sleeper.position.y - floor_y - Grid.units(CavePlaces.MAT_M)) < 0.02, "na cama, no piso da gruta: %.2f" % sleeper.position.y)
	check(absf(outside.position.y - Grid.lift_at(outside.position.x, outside.position.z)) < 0.02, "quem está fora, na encosta")
	var npcs := {1: {"cell": bed, "route": []}, 2: {"cell": Vector2i(6, 6), "route": []}, 3: {"cell": Vector2i(4, 2), "route": [Vector2i(4, 2), Vector2i(3, 2)]}}
	eq(CavePlaces.sleepers(0, npcs), [1], "só quem está parado num lugar dela")
	var mines := MineRenderer.new()
	eq(mines.shelter_text(0, npcs, {1: "Lia"}), "1 de 2 lugares tomados: Lia", "a dica diz quem e quantos")
	eq(mines.shelter_text(0, {}, {}), "2 lugares para dormir, todos vagos", "e quando não há ninguém")
	mines.free()
	renderer.queue_free()
	CavePlaces.use({})
	Grid.clear_hills()


## Quem entra anda na encosta até a boca, desce por ela e segue a galeria: nunca atravessa o morro.
func test_the_way_into_the_cave_goes_down_at_the_mouth() -> void:
	var view := _relief_view()
	Grid.cell_meters = M
	Grid.use_hills(Marshalls.base64_to_raw(view.corners), 10, 10)
	CavePlaces.use(view)
	var cells := [Vector2i(0, 2), Vector2i(1, 2), Vector2i(2, 2), Vector2i(3, 2), Vector2i(4, 2)]
	var placed := CavePlaces.route(cells, {})
	eq(placed[0].count(Vector2i(2, 2)), 2, "a boca é ponto da encosta e do piso")
	for i in placed[0].size():
		var y: float = Grid.lift_of(placed[0][i]) + float(placed[1].get(i, 0.0))
		if i <= 2:
			check(absf(y - Grid.lift_of(placed[0][i])) < 0.001, "ponto %d na encosta" % i)
		else:
			check(y < Grid.units(-1.8), "ponto %d no piso da gruta: %.2f" % [i, y])
	var back: Array = cells.duplicate()
	back.reverse()
	var out := CavePlaces.route(back, {})
	check(float(out[1].get(0, 0.0)) < -1.0 and not out[1].has(out[0].size() - 1), "a volta sai do piso e acaba na encosta")
	eq(CavePlaces.route([Vector2i(7, 7), Vector2i(8, 7)], {1: 0.5}), [[Vector2i(7, 7), Vector2i(8, 7)], {1: 0.5}], "as outras rotas ficam como vieram")
	CavePlaces.use({})
	Grid.clear_hills()


func test_the_open_cave_shows_who_sleeps_in_it() -> void:
	old_keys()
	var app = await _hilly_app()
	app.store.npcs[77] = {"id": 77, "cell": Vector2i(4, 4), "action": 1, "route": []}
	app.store.names[77] = "Lia"
	_key(app, KEY_G)
	var under = app.underground
	eq(under.state, Underground.CAVE, "a gruta abriu")
	check(under.figures.has(77), "a pessoa está na cena da gruta")
	if under.figures.has(77):
		check(absf(under.figures[77].position.y - Grid.units(-2.0 + CavePlaces.MAT_M)) < 0.01, "deitada na cama dela")
	check("Lia" in under._title.text, "e o título diz quem: %s" % under._title.text)
	app.store.npcs.erase(77)
	under._show_people()
	check(not under.figures.has(77), "quem saiu some")
	_key(app, KEY_G)
	app.queue_free()
	CavePlaces.use({})
	Grid.clear_hills()


## A casa fica no patamar do lote: o modo de compra e o forro medem a partir dele.
func test_the_house_on_the_slope_is_edited_and_seen_from_its_own_level() -> void:
	_hills(30, 30, func(_x, _y): return 24.0) # 16 unidades
	var suite = BuyModeTest.new()
	suite.tree = tree
	var made = await suite._mode()
	var mode = made[0]
	var view = made[3]
	check(absf(view.position.y - 16.0) < 0.001, "a casa está no patamar: %s" % view.position)
	check(absf(mode._floor_y() - 16.0) < 0.001, "o piso em obra também: %s" % mode._floor_y())
	var camera: Camera3D = made[4].camera
	camera.global_transform = Transform3D(Basis(Vector3.RIGHT, -PI / 2.0 + 0.01), Vector3(12.0, 30.0, 12.0))
	var hit: Vector3 = mode.floor_point(Vector2(50, 50))
	check(absf(hit.y - 16.0) < 0.01, "o clique cai no piso da casa: %s" % hit)
	suite._free(made)
	var inside = InteriorTest.new()
	var room = InteriorTest.InteriorView.new()
	room.show_interior(inside._info(), Vector2i(10, 10), InteriorTest.ActionLabels.new())
	room.immersive = true
	room.update_ceiling(room.position.y + 1.0)
	check(room.position.y > 15.0 and room.ceiling.visible, "de dentro da casa alta, o forro aparece")
	room.update_ceiling(room.position.y + room.ceiling.position.y + 3.0)
	check(not room.ceiling.visible, "e de cima some")
	room.free()
	Grid.clear_hills()


## #838: o fim da perna anterior entra na frente da rota nova já na altura do chão dele, sem somar a encosta duas vezes nem cair ao plano.
func test_the_tail_of_the_last_walk_stays_on_the_slope() -> void:
	_hills(20, 20, func(x, _y): return x * 1.5)
	var first := RouteWalk.new()
	var cells := [Vector2i(2, 5), Vector2i(3, 5), Vector2i(4, 5), Vector2i(5, 5), Vector2i(6, 5)]
	check(first.setup(cells, 0.0, 10.0, Grid.to_world(cells[0])), "a primeira perna")
	first.cursor = 1
	var next_cells := [Vector2i(6, 5), Vector2i(6, 6), Vector2i(6, 7)]
	var tail: PackedVector3Array = first.tail_to(next_cells)
	eq(tail.size(), 2, "faltam dois pontos antes do fim dela")
	var second := RouteWalk.new()
	check(second.setup(next_cells, 10.0, 20.0, Grid.to_world(cells[1]), {}, tail), "a segunda")
	for point in second.points:
		check(absf(point.y - Grid.lift_at(point.x, point.z)) < 0.01, "no chão da encosta: %s" % point)
	Grid.clear_hills()


## Um lote nivelado muda o chão: quem está parado e quem anda voltam a pisar nele.
func test_people_follow_the_ground_when_it_is_levelled() -> void:
	_hills(20, 20, func(x, _y): return x * 1.0)
	var renderer := NpcRenderer.new()
	tree.root.add_child(renderer)
	var still := NpcActor.new()
	renderer.add_child(still)
	still.setup(1, Vector2i(8, 8), 5, null)
	renderer.nodes = {1: still}
	check(absf(still.position.y - Grid.lift_at(still.position.x, still.position.z)) < 0.01, "de pé na encosta")
	renderer.keep_heights()
	_hills(20, 20, func(_x, _y): return 12.0)
	renderer.reseat()
	check(absf(still.position.y - 8.0) < 0.01, "parado, volta ao chão novo: %s" % still.position)
	renderer.queue_free()
	Grid.clear_hills()


func test_the_city_sign_and_outline_stand_on_the_slope() -> void:
	_hills(30, 30, func(x, _y): return x * 3.0)
	var cities := CityRenderer.new()
	tree.root.add_child(cities)
	var store := WorldStore.new()
	store.kind = "World"
	store.cities = {"c": {"id": "c", "name": "Alto", "population": 4, "location": Vector2i(10, 10), "bounds": Rect2i(5, 5, 10, 8),
		"density": {"inside": 4, "outdoors": 0, "pooled": 0, "temperature": 3.0, "actions": []}}}
	cities.rebuild(store)
	var root: Node3D = cities.nodes["c"]
	var label: Label3D = root.get_node("CityLabel")
	cities.set_zoom(22.0)
	check(label.position.y > Grid.lift_of(Vector2i(10, 10)) + 1.0, "a placa fica acima do chão: %s" % label.position.y)
	check(not root.get_node("CityPlane").visible, "a chapa plana não corta a encosta")
	var bars := root.get_node("CityOutline").get_children()
	eq(bars.size(), 4, "os quatro lados")
	for bar: MeshInstance3D in bars:
		var points: PackedVector3Array = bar.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
		for v in points:
			var at := bar.transform * v
			var ground := Grid.lift_at(bar.position.x + (v.x if absf(v.x) > 0.5 else 0.0), bar.position.z + (v.z if absf(v.z) > 0.5 else 0.0))
			check(at.y > ground - 0.01 and at.y < ground + 1.0, "o contorno segue o chão: %s sobre %.2f" % [at, ground])
	cities.queue_free()
	Grid.clear_hills()


## O chão de `w` × `h` células de grama com água nas células `wet`.
func _ground(w: int, h: int, wet: Array) -> Dictionary:
	var terrain := {}
	var rivers := {}
	for y in h:
		for x in w:
			terrain[Vector2i(x, y)] = 1
	for cell: Vector2i in wet:
		rivers[cell] = true
	return Surface.build(terrain, rivers, TerrainRenderer.TERRAIN_COLORS)


## #611 na serra: o rio de uma célula só desce no meio dela. A malha em blocos tem esse meio em todo nível de detalhe, sem furo nem sobra.
func test_a_narrow_river_is_dug_into_the_slope_at_every_distance() -> void:
	_hills(40, 32, func(x, y): return 6.0 * sin(x * 0.3) + 0.4 * y)
	var river: Array = range(32).map(func(y: int) -> Vector2i: return Vector2i(13, y))
	river.append_array([Vector2i(20, 20), Vector2i(21, 19)]) # duas em diagonal: a quina de terra entre elas
	var data := _ground(40, 32, river)
	check(not data.flipped.is_empty(), "há quina baixada na terra")
	var block: Dictionary = HillMesh.build(data, Grid.hills)[0]
	var vertices: PackedVector3Array = block.mesh.surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	var middles := {}
	for cell: Vector2i in block.fans:
		var k: int = block.fans[cell]
		middles[cell.y * 32 + cell.x] = k
		var v := vertices[k]
		check(absf(v.y - Grid.lift_at(v.x, v.z) - Surface.height_in(data, cell, 0.5, 0.5)) < 0.001, "o meio de %s é a encosta mais a margem" % cell)
	for cell: Vector2i in river:
		check(block.fans.has(cell), "a célula com água tem o meio dela")
		var v := vertices[block.fans[cell]]
		check(v.y < Grid.lift_at(v.x, v.z) + Water.LEVEL, "o leito fica sob a água em %s" % cell)
	var rim := HillMesh._rim(33, 32, 32)
	for step in [1, 2, 4, 8, 16]:
		var drawn := HillMesh._indices(33, 32, 32, step, rim, 33 * 33 + middles.size(), middles)
		var area := 0.0
		var used := {}
		for i in range(0, drawn.size(), 3):
			var a := vertices[drawn[i]]
			var b := vertices[drawn[i + 1]]
			var c := vertices[drawn[i + 2]]
			area += absf((b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x)) * 0.5
			used[drawn[i + 2]] = true
		check(absf(area - 32.0 * 32.0) < 0.01, "nível %d: cobre o bloco uma vez só (%.2f)" % [step, area])
		check(drawn[drawn.size() - 1] != 0, "nível %d: a lista não sobra" % step)
		for k: int in middles.values():
			check(used.has(k), "nível %d: o leito %d continua desenhado" % [step, k])
	Grid.clear_hills()


## Quem lê o chão (pés, objetos, detector) recebe a encosta mais a margem; o corpo na água pisa o leito, e fora do centro da célula pisa a encosta.
func test_the_ground_under_the_feet_is_the_slope_and_the_bank() -> void:
	_hills(20, 20, func(x, _y): return x * 0.3)
	var terrain := TerrainRenderer.new()
	terrain._surface = _ground(20, 20, range(20).map(func(y: int) -> Vector2i: return Vector2i(6, y)))
	terrain._fill_relief()
	var dry := Vector3(10.3, 0, 8.7)
	check(absf(terrain.height_at(dry) - Grid.lift_at(dry.x, dry.z)) < 0.001, "na terra, a encosta")
	var wet := Grid.to_world(Vector2i(6, 8))
	check(terrain.height_at(wet) < Grid.lift_at(wet.x, wet.z) + Water.LEVEL, "na água, o leito dela")
	NpcActor.frozen = false
	var renderer := NpcRenderer.new()
	tree.root.add_child(renderer)
	var bodies: Array = []
	for cell in [Vector2i(6, 8), Vector2i(12, 8)]:
		var actor := NpcActor.new()
		renderer.add_child(actor)
		actor.ground_zone = terrain.relief
		actor.ground_probe = terrain.height_at
		actor.setup(bodies.size() + 1, cell, 5, null)
		check(not actor.in_air(), "parado na encosta, não está no ar")
		for _i in 30:
			actor.advance_motion(0.05)
		bodies.append(actor)
	check(bodies[0].position.y < Grid.lift_at(bodies[0].position.x, bodies[0].position.z) - 0.02, "desceu para o leito")
	check(not bodies[0].in_air(), "e pisa nele")
	bodies[1].set_spread(Vector3(0.35, 0, 0.2), 0.1)
	for _i in 10:
		bodies[1].advance_motion(0.05)
	var at: Vector3 = bodies[1].position
	check(absf(at.x - 12.85) < 0.01, "foi para o lado da célula")
	check(absf(at.y - Grid.lift_at(at.x, at.z)) < 0.005, "e pisa a encosta dali: %.3f" % (at.y - Grid.lift_at(at.x, at.z)))
	bodies[0].driven = true
	bodies[0].set_fine(Vector2(9.2, 8.5)) # sai do rio de uma vez, morro acima
	bodies[0].advance_motion(0.5)
	at = bodies[0].position
	check(absf(at.y - Grid.lift_at(at.x, at.z)) < 0.01, "o corpo do jogador sai da margem na altura da encosta: %.3f" % (at.y - Grid.lift_at(at.x, at.z)))
	renderer.queue_free()
	terrain.free()
	Grid.clear_hills()


## A rua que chega à quina do rio a levanta também na malha em blocos (na divisa de dois deles inclusive).
func test_a_street_lifts_the_corner_of_the_river_on_the_slope() -> void:
	_hills(40, 20, func(x, _y): return x * 0.8)
	var terrain := TerrainRenderer.new()
	terrain._surface = _ground(40, 20, [Vector2i(31, 9), Vector2i(32, 10)])
	terrain._blocks = HillMesh.build(terrain._surface, Grid.hills)
	terrain._fill_relief()
	eq(terrain.quoin_count(), 1, "uma quina, na divisa dos blocos")
	var corner := Vector3(32, 0, 10)
	check(terrain.height_at(corner) < Grid.lift_at(32, 10) - 0.05, "baixada")
	terrain.fit_shore(func(cell: Vector2i) -> bool: return cell == Vector2i(32, 9))
	check(absf(terrain.height_at(corner) - Grid.lift_at(32, 10)) < 0.001, "a rua a pôs na altura da encosta")
	terrain.free()
	Grid.clear_hills()


## Fora do mapa o chão lido é o da encosta que desce até o horizonte: a água do rio que sai dele não fica no ar.
func test_the_height_beyond_the_edge_follows_the_apron() -> void:
	_hills(20, 16, func(_x, _y): return 12.0)
	check(absf(Grid.lift_at(20.0, 8.0) - 8.0) < 0.001, "na borda, a altura dela")
	var last := 8.0
	for far in range(1, 25):
		var y := Grid.lift_at(20.0 + far, 8.0)
		check(y <= last + 0.0001, "só desce (%d unidades)" % far)
		last = y
	check(absf(last) < 0.001, "até o plano do horizonte")
	var data := _ground(20, 16, [])
	for v: Vector3 in HillMesh.apron(data, Grid.hills).surface_get_arrays(0)[Mesh.ARRAY_VERTEX]:
		if v.z >= 0.0 and v.z <= 16.0:
			check(absf(v.y - Grid.lift_at(v.x, v.z)) < 0.01, "a mesma da malha em %s" % v)
	Grid.clear_hills()


## #641 na serra: o braço da câmera sobe com a encosta atrás do corpo e para antes de entrar nela; no plano nada muda.
func test_the_camera_arm_sees_the_hill_behind_the_body() -> void:
	var head := Vector3(10.5, 0, 10.5)
	var path := Vector3(0, 0.4, 2.2)
	check(CameraRig.slide(head + Vector3.UP, path, [], 0.1).is_equal_approx(path), "no plano o caminho é o pedido")
	eq(CameraRig.reach(head + Vector3.UP, head + Vector3.UP + path, [], 0.1), 1.0, "e livre")
	for steep in [0.3, 1.0, 2.0, 8.0]: # unidades por célula: do morro manso ao barranco
		_hills(24, 24, func(_x, y): return maxf(y - 10.0, 0.0) * steep * M)
		var eye := head + Vector3(0, Grid.lift_at(head.x, head.z) + 1.1, 0)
		var way := CameraRig.slide(eye, path, [], 0.1)
		var k := CameraRig.reach(eye, eye + way, [], 0.05)
		check(k > 0.0, "sobra braço (%.1f)" % steep)
		for i in 21:
			var at := eye + way * k * i / 20.0
			check(at.y > Grid.lift_at(at.x, at.z), "inclinação %.1f: o ponto %d do braço fica fora do morro" % [steep, i])
		var rig := CameraRig.new()
		var body := Node3D.new()
		rig.add_child(body)
		body.position = Vector3(head.x, Grid.lift_at(head.x, head.z), head.z)
		rig.blockers = func() -> Array: return []
		rig.set_mode(rig.THIRD)
		rig.follow(body)
		for frame in 240:
			rig.yaw = frame * TAU / 120.0
			rig.pitch = deg_to_rad(-15.0)
			rig._process(1.0 / 60.0)
			var spot: Vector3 = (rig.transform * rig._pivot.transform * rig.camera.transform).origin
			check(spot.y > Grid.lift_at(spot.x, spot.z) + 0.02, "inclinação %.1f, quadro %d: a câmera fora do morro" % [steep, frame])
		rig.free()
	Grid.clear_hills()


## O que o poder mede e quebra está na altura do prédio: paredes, telhado e feridas no patamar do lote.
func test_powers_and_damage_meet_the_building_on_its_terrace() -> void:
	_hills(30, 30, func(_x, _y): return 24.0) # 16 unidades
	var made := BuildingRenderer.new()
	tree.root.add_child(made)
	var footprint: Array = []
	for x in 4:
		for y in 3:
			footprint.append({"cell": Vector2i(x, y), "material": 1})
	var node: Node3D = made.make_building({"id": 5, "cell": Vector2i(10, 10), "floors": 1, "type": 0, "footprint": footprint, "walls": [], "doors": []}, {})
	made.add_child(node)
	check(absf(float(node.get_meta("level", 0.0)) - 16.0) < 0.001, "a casa está no patamar")
	var solids := PowerRoom.solids_of(node)
	check(solids.size() >= 2, "parede e telhado")
	for solid in solids:
		check((solid[0] as AABB).end.y > 16.5 and (solid[0] as AABB).position.y > 15.5, "o sólido está lá em cima: %s" % solid[0])
		for plane: Plane in solid[3]:
			check(plane.intersects_ray(Vector3(12, 100, 11.5), Vector3.DOWN).y > 16.5, "a água do telhado também")
	Damage.dress(node, {"damage_pm": 600}, BuildingRenderer.WALL_COLORS)
	var wounds: Node3D = node.get_node(Damage.NODE)
	check(absf(wounds.position.y - 16.0) < 0.001, "as feridas ficam no patamar")
	check((wounds.get_node("Wall") as MeshInstance3D).mesh.get_aabb().end.y < 5.0, "montadas no plano, uma vez só")
	made.queue_free()
	Grid.clear_hills()


## #1002: o piso da casa aberta fica no patamar dela, também quando o chão é nivelado com a casa já aberta.
func test_the_floor_of_the_open_house_follows_its_terrace() -> void:
	var app = await CityGround.city_app(tree)
	app.set_process(false)
	var made = app.world_view.buildings
	made.set_opened({4: true})
	var low: float = made.get_node("OpenFloor_4").position.y
	var store = made._store
	_hills(60, 60, func(_x, _y): return 24.0) # 16 unidades
	made.settle(store)
	var boards = made.get_node_or_null("OpenFloor_4")
	check(boards != null and absf(boards.position.y - low - 16.0) < 0.001, "o piso subiu com a casa")
	Grid.clear_hills()
	app.queue_free()


## A mesa da feira fica de nível na encosta, sem pé no ar.
func test_the_fair_stall_stands_on_the_slope() -> void:
	_hills(20, 20, func(x, y): return x * 0.9 + y * 0.3)
	for side in 4:
		var stall := {"cell": Vector2i(8, 8), "side": side}
		var xf := FairStalls.place(stall)
		var rect := FairStalls.ground_rect(stall)
		var low := INF
		for corner in [rect.position, rect.end, Vector2(rect.position.x, rect.end.y), Vector2(rect.end.x, rect.position.y)]:
			low = minf(low, Grid.lift_at(corner.x, corner.y))
		check(absf(xf.origin.y - low) < 0.01, "lado %d: no ponto mais baixo do chão dela" % side)
		check(xf.basis.y.normalized().is_equal_approx(Vector3.UP), "e de nível")
	Grid.clear_hills()


## #782 na serra: quem some no pulo do tempo volta pisando a encosta, no lugar dele na célula.
func test_the_skip_puts_people_back_on_the_slope() -> void:
	_hills(20, 20, func(x, y): return x * 1.5 + y * 0.6)
	NpcActor.frozen = false
	var actor := NpcActor.new()
	tree.root.add_child(actor)
	actor.setup(1, Vector2i(4, 4), 5, null)
	actor.spread = Vector3(0.3, 0, -0.3)
	actor.move_to(Vector2i(12, 9), 5.0)
	actor.settle(0.05)
	var goal := Grid.to_world(Vector2i(12, 9)) + actor.spread
	check(Vector2(actor.position.x - goal.x, actor.position.z - goal.z).length() < 0.001, "no lugar dele na célula: %s" % actor.position)
	check(absf(actor.position.y - Grid.lift_at(actor.position.x, actor.position.z)) < 0.005, "no chão da encosta")
	actor.queue_free()
	Grid.clear_hills()


## #308: a vista isométrica com o alvo no fundo do vale: nenhum ponto do morro que cai na tela fica atrás do plano de corte da câmera.
func test_the_hill_in_front_is_never_cut_by_the_camera() -> void:
	Grid.clear_hills()
	var rig := CameraRig.new()
	rig.fit_to_map(128)
	rig.set_zoom(60.0)
	eq(rig.camera.position, Vector3(0, 0, 80), "no mundo plano a câmera fica onde sempre esteve")
	eq(rig.camera.far, 400.0, "e vê até onde via")
	_hills(128, 128, func(x: int, y: int) -> float: return 58.0 if absi(x - 64) + absi(y - 64) > 12 else 0.0)
	for zoom: float in [22.0, 48.0, 67.0, 179.0]:
		for turn in 4:
			rig.target = Vector3(64, 0, 64)
			rig.yaw = turn * PI / 2.0 + PI / 4.0
			rig.set_zoom(zoom)
			var pivot: Node3D = rig.camera.get_parent()
			var see: Transform3D = (rig.transform * pivot.transform * rig.camera.transform).affine_inverse()
			var cut := 0
			var seen := 0
			for y in range(0, 129, 2):
				for x in range(0, 129, 2):
					var p: Vector3 = see * Vector3(x, Grid.lift_at(x, y), y)
					if absf(p.y) > zoom * 0.5 or absf(p.x) > zoom * 0.9:
						continue
					seen += 1
					cut += int(-p.z < rig.camera.near or -p.z > rig.camera.far)
			check(seen > 5 and cut == 0, "zoom %d, giro %d: %d de %d pontos cortados" % [zoom, turn, cut, seen])
	Grid.clear_hills()
	rig.set_zoom(60.0)
	eq(rig.camera.position, Vector3(0, 0, 80), "de volta ao plano, a câmera volta")
	eq(rig.camera.far, 400.0, "e a vista também")
	rig.free()


## #308: a pedra do piso não sobe por dentro da cama de palha nem do pé de quem anda; só afunda um pouco.
func test_the_cave_floor_never_rises_through_a_bed_or_a_foot() -> void:
	Grid.cell_meters = M
	var cells := CaveMesh.gallery(_floors(), 10, Vector2i(2, 2))
	var points: PackedVector3Array = CaveMesh.build(cells, 2.6, Vector2i(2, 2)).surface_get_arrays(0)[Mesh.ARRAY_VERTEX]
	var floor_y := Grid.units(-2.0)
	var seen := 0
	var highest := -1.0
	var lowest := 0.0
	for p in points:
		if p.y > floor_y + Grid.units(0.4): # acima disso é parede ou teto
			continue
		seen += 1
		highest = maxf(highest, p.y - floor_y)
		lowest = minf(lowest, p.y - floor_y)
	check(seen > 100 and highest < 0.001, "nenhuma pedra do piso passa da altura em que se pisa (%.2f m)" % (highest * M))
	check(lowest > -Grid.units(0.06), "e ninguém flutua mais de 6 cm (%.2f m)" % (lowest * M))
