extends "res://tests/test_base.gd"
## #448: o povoado recém-fundado, sem prédio e com limites de 3×3, abre com o terreno ao redor e as pessoas, sem transformação não
## finita. A causa: entrar na cidade antes do snapshot do mundo chegar cancelava a assinatura do mundo (sem mapa, sem terreno; as
## nuvens em fmod(x, 0) = NaN). E, com as árvores na altura do motor (#214), a copa da floresta em volta tapava o povoado inteiro na
## vista isométrica: a árvore que tapa o foco é recortada da vista.

const T := preload("res://tests/test_inspector.gd")
const App := preload("res://Scenes/app.gd")
const Grid := preload("res://Scenes/grid.gd")
const Busy := preload("res://tests/test_busy.gd")

const MAP := 48
const AT := Vector2i(20, 20) ## o canto do povoado


## O snapshot do mundo demora alguns quadros (o mapa grande de verdade leva segundos): dá tempo de pedir a cidade antes.
class SlowWorld extends "res://tests/fake_transport.gd":
	var world_frames := 0
	var world_asked := 0

	func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
		if path.begins_with("/visual/subscribe?scope=World"):
			world_asked += 1
			for _i in world_frames:
				await Engine.get_main_loop().process_frame
		return super(method, path, body, extra_headers)


static func world() -> Dictionary:
	var env := T.world()
	env.payload.width = MAP
	env.payload.height = MAP
	env.payload.cities[0].bounds = {"x": AT.x, "y": AT.y, "width": 3, "height": 3}
	env.payload.cities[0].location = {"x": AT.x + 1, "y": AT.y + 1}
	var entries: Array = []
	for x in MAP:
		for y in MAP:
			entries.append({"key": {"x": x, "y": y}, "value": {"id": 0}})
	env.payload.layers = {"Terrain": {"isModeled": true, "payload": entries}}
	return env


## O povoado sem nenhum prédio: só os limites e as pessoas.
static func settlement() -> Dictionary:
	var env := T.city()
	env.payload.buildings = []
	env.payload.bounds = {"x": AT.x, "y": AT.y, "width": 3, "height": 3}
	env.payload.location = {"x": AT.x + 1, "y": AT.y + 1}
	env.payload.livingState.npcs[0].location = {"x": AT.x, "y": AT.y + 1}
	env.payload.livingState.npcs[1].location = {"x": AT.x + 2, "y": AT.y + 1}
	env.payload.livingState.processes = []
	return env


static func transport(world_frames: int) -> Object:
	var fake := SlowWorld.new()
	var base = T.transport()
	fake.routes = base.routes
	fake.world_frames = world_frames
	fake.on("GET /visual/subscribe?scope=World", {"status": 200, "body": world()})
	fake.on("GET /visual/subscribe?scope=City", {"status": 200, "body": settlement()})
	fake.on("GET /world/info", {"status": 200, "body": {"name": "w", "periodId": "p1", "technologyAxes": [],
		"scale": {"cellMeters": 1.5, "floorMeters": 3.0, "trees": Busy.ENGINE_TREES}}}) # árvores de 8 a 25 m, como no motor (#214)
	return fake


static func finite(xf: Transform3D) -> bool:
	return xf.origin.is_finite() and xf.basis.x.is_finite() and xf.basis.y.is_finite() and xf.basis.z.is_finite()


## Toda transformação desenhada (nó 3D e instância de multimalha) é finita: o que o servidor de render recusa com `!v.is_finite()`.
static func non_finite(node: Node, out: Array = []) -> Array:
	if node is Node3D and not finite((node as Node3D).transform):
		out.append(str(node.get_path()))
	if node is MultiMeshInstance3D and (node as MultiMeshInstance3D).multimesh != null:
		var multi: MultiMesh = (node as MultiMeshInstance3D).multimesh
		if multi.transform_format == MultiMesh.TRANSFORM_3D:
			for i in multi.instance_count:
				if not finite(multi.get_instance_transform(i)):
					out.append("%s#%d" % [node.get_path(), i])
					break
	for child in node.get_children():
		non_finite(child, out)
	return out


## Liga o app e pede o povoado enquanto o snapshot do mundo ainda está a caminho (o `Continuar` seguido de `city:<id>`).
func _enter_before_the_world(world_frames: int) -> Node:
	var fake = transport(world_frames)
	var app := App.new()
	tree.root.add_child(app)
	app.start(fake, false)
	check(await wait_until(func(): return fake.world_asked > 0), "preparado: o mundo foi pedido")
	await app.enter_scope("City", "city-a")
	await wait_until(func(): return app.store.kind == "City" and app.world_view.terrain.terrain_root != null, 120)
	for _i in 3:
		await tree.process_frame
	return app


var _scale_before: Array = []


func _keep_scale() -> void:
	_scale_before = [Grid.cell_meters, Grid.floor_meters, Grid.trees]


## A escala é estática: sem isto, o teste que parava num erro dobrava o andar das casas dos seguintes.
func after() -> void:
	_restore_scale()


func _restore_scale() -> void:
	if _scale_before.is_empty():
		return
	Grid.cell_meters = _scale_before[0]
	Grid.floor_meters = _scale_before[1]
	Grid.trees = _scale_before[2]
	_scale_before = []


## As pessoas que uma copa (não recortada) tapa na vista da câmera: o raio da câmera (paralelo, ortográfica) até o meio do corpo passa
## pelo cone da copa (largo na base, ponta em cima) antes de chegar à pessoa.
static func hidden_people(app: Node, include_cut: bool) -> Array:
	var scenery = app.world_view.terrain.scenery
	var view: Vector3 = -app.rig.camera.global_transform.basis.z.normalized()
	var out: Array = []
	for id in app.world_view.npc_nodes:
		var body: Vector3 = (app.world_view.npc_nodes[id] as Node3D).global_position + Vector3(0, Grid.units(0.9), 0)
		var eye := body - view * 200.0
		for i in scenery._foot.size():
			if scenery._hidden.has(i) or (scenery._cut.has(i) and not include_cut):
				continue
			var foot := Vector3(scenery._foot[i].x, 0.0, scenery._foot[i].y)
			var near: PackedVector3Array = Geometry3D.get_closest_points_between_segments(eye, body, foot + Vector3(0, scenery._base[i], 0),
				foot + Vector3(0, scenery._top[i], 0))
			var width: float = scenery._spread[i] * (scenery._top[i] - near[1].y) / maxf(scenery._top[i] - scenery._base[i], 0.001)
			if near[0].distance_to(near[1]) < width and near[0].distance_to(body) > 0.3:
				out.append(id)
				break
	return out


func test_the_canopy_that_would_hide_the_settlement_is_cut_from_the_iso_view_and_comes_back_on_the_map() -> void:
	_keep_scale()
	var app = await T.make_app(tree, transport(0))
	await app.enter_scope("City", "city-a")
	check(await wait_until(func(): return app.store.kind == "City" and app.world_view.npc_nodes.size() == 2), "preparado: o povoado com as duas pessoas")
	for _i in 3:
		await tree.process_frame
	var scenery = app.world_view.terrain.scenery
	check(scenery.tree_count() > 100, "preparado: floresta em volta (%d árvores)" % scenery.tree_count())
	check(not hidden_people(app, true).is_empty(), "preparado: sem o recorte, a copa da floresta tapa as pessoas")
	eq(hidden_people(app, false), [], "com o recorte, nenhuma copa tapa as pessoas do povoado")
	var cut: int = scenery.cut_count()
	check(cut > 0 and cut < scenery.tree_count() / 4, "só as árvores na frente do foco são recortadas: %d de %d" % [cut, scenery.tree_count()])
	eq(non_finite(app), [], "o tronco recortado segue finito")
	await app.enter_scope("World", "")
	check(await wait_until(func(): return app.store.kind == "World" and scenery.cut_count() == 0), "no mapa do mundo a floresta volta inteira")
	app.queue_free()
	_restore_scale()


func test_entering_a_settlement_before_the_world_arrives_still_draws_the_map_and_the_people() -> void:
	_keep_scale()
	var app = await _enter_before_the_world(20)
	eq(app.store.kind, "City", "o povoado ficou em foco")
	eq(app.store.city.get("bounds"), Rect2i(AT, Vector2i(3, 3)), "limites de 3×3")
	eq(app.store.buildings.size(), 0, "sem prédio")
	eq(app.store.map_size, Vector2i(MAP, MAP), "o mapa do mundo chegou mesmo com a cidade pedida antes")
	check(app.world_view.terrain.terrain_root != null, "o chão ao redor é desenhado (antes: tudo preto)")
	eq(app.world_view.npc_nodes.size(), 2, "as duas pessoas do povoado aparecem")
	eq(non_finite(app), [], "nenhuma transformação não finita (antes: as nuvens em NaN)")
	var shade = app.sky_life.shade
	app.day_cycle.hold(12.0)
	app.sky_life.advance(1.0)
	check(shade.darkness > 0.0 and shade.told.is_finite() and shade.drift().is_finite(), "ao meio-dia a sombra das nuvens anda, finita: %s" % shade.told)
	check(app.world_view.terrain.ground_material.get_shader_parameter("cloud_noise") != null, "e o chão do mapa de verdade a recebe, em cada vértice dele")
	var reach: AABB = app.world_view.terrain.ground_mesh.get_aabb()
	check(reach.size.x >= MAP - 1 and reach.size.z >= MAP - 1, "que é o mapa inteiro: %s" % reach)
	app.queue_free()
	_restore_scale()
