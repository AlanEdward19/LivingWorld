extends RefCounted
## #689: o que os testes do cosmos dividem: o servidor de exemplo (grade pequena, para ser rápido), a vista montada em passo fixo e a
## medida do salto entre dois quadros. O exemplo tem o formato das rotas; nenhum teste depende de servidor.

const Data := preload("res://Scenes/cosmos/cosmos_data.gd")
const Sample := preload("res://Scenes/cosmos/cosmos_sample.gd")
const View := preload("res://Scenes/cosmos/cosmos_view.gd")
const Model := preload("res://Scenes/cosmos/cosmos_model.gd")
const CosmosCamera := preload("res://Scenes/cosmos/cosmos_camera.gd")
const Host := preload("res://tests/fake_cosmos_host.gd")
const M := preload("res://Scenes/cosmos/cosmos_math.gd")
const DT := 1.0 / 60.0

static var _cache := {}


## Resposta do servidor de exemplo; `without` tira rotas (por prefixo), como num servidor que ainda não as tem.
static func answer(path: String, without: Array = []) -> Dictionary:
	for prefix in without:
		if path.begins_with(prefix):
			return {"status": 404, "body": null}
	if not _cache.has(path):
		if path.begins_with("/planet/") and Sample.answer(path.get_slice("?", 0).replace("/surface", "/weather"), 0.0) != null:
			_cache[path] = Sample.surface(48, 24) if path.get_slice("?", 0).ends_with("/surface") else Sample.weather(16, 8)
		else:
			_cache[path] = Sample.answer(path, 1.0e10)
	var body: Variant = _cache[path]
	return {"status": 200 if body != null else 404, "body": body.duplicate(true) if body != null else null}


static func data(without: Array = [], calls: Array = []) -> RefCounted:
	return Data.new(func(path: String) -> Dictionary:
		calls.append(path)
		return answer(path, without))


## Câmera e modelo sem tela: a conta pura do enquadramento.
static func camera(d, host = Host.new()) -> RefCounted:
	var model := Model.new(d)
	model.map_height = host.map_height()
	model.anchor(d.universe.id, d.universe.system, d.universe.body)
	var out := CosmosCamera.new(model)
	var from: Dictionary = host.map_camera()
	out.map_yaw = from.yaw
	out.map_offset = from.offset
	out.need_system = func(id: String) -> void: d.system(id)
	out.place(host.now_ms(), host.hour())
	return out


## A vista inteira na árvore, parada (o teste chama `step`), com tudo o que o servidor de exemplo dá já lido.
static func view(tree: SceneTree, without: Array = []) -> Node:
	var d = data(without)
	await d.open()
	var out := View.new()
	out.setup(d, Host.new())
	tree.root.add_child(out)
	out.camera.zoom(1.0) # como o jogo faz: sem subir, a vista nova pousaria no mapa
	var limit := Time.get_ticks_msec() + 20000
	while Time.get_ticks_msec() < limit and not (out.ready_to_show and settled(d, without)):
		await tree.process_frame
	out.set_process(false)
	return out


static func settled(d, without: Array) -> bool:
	return (without.has("/planet/") or (d.surfaces.has(d.universe.body) and d.weathers.has(d.universe.body))) \
		and (without.has("/multiverse/") or not d.incursions.is_empty()) and (without.has("/cosmos/events") or not d.events.is_empty()) and not d.neighbours.is_empty()


## Põe a câmera num lugar (sem viagem) e desenha um quadro.
static func put(v: Node, level: float, body := "") -> void:
	if body != "":
		v.model.anchor(v.data.universe.id, v.data.universe.system, body)
	v.camera.route = {}
	v.camera.level = level
	v.camera.goal = level
	v.camera.rest() # sem o embalo da abertura: conforme a pressa da máquina ele ainda empurrava a câmera um milésimo
	v.step(DT)


## O que a câmera mostrou num quadro: para medir o salto até o próximo.
static func shot(c) -> Dictionary:
	var m = c.model
	var home: bool = m.on_home_body()
	var at: PackedFloat64Array = m.positions[m.body_id] if m.at_home() else PackedFloat64Array([0.0, 0.0, 0.0])
	return {"level": c.level, "height": c.height, "basis": c.basis, "body": m.body_id, "system": m.system_id, "universe": m.universe_id, "drawn": m.squeeze(m.system_reach(), 1.0),
		"ground": c.ground if home else Basis.IDENTITY, "from_body": M.add(c.focus, at, -1.0), "from_star": M.add(c.focus, m.home_offset)}


## Salto entre dois quadros, o que o olho vê: {pan: quanto o ponto do meio da tela andou sobre a cena (alturas da tela), turn: graus,
## zoom: décadas}. A cena é o chão enquanto a câmera gira com ele, o corpo em foco até a escala do sistema e, dali para cima, as estrelas.
static func jump(a: Dictionary, b: Dictionary) -> Dictionary:
	var with_ground: bool = b.level < 0.90
	var key := "from_body" if b.level < 1.6 else "from_star"
	var from := M.to3(a[key], 1.0 / b.height)
	var turned: Basis = a.basis
	if with_ground:
		var carry: Basis = b.ground * a.ground.inverse()
		from = carry * from
		turned = carry * turned
	var side: Vector3 = b.basis.inverse() * (from - M.to3(b[key], 1.0 / b.height))
	return {"scene": key, "pan": Vector2(side.x, side.y).length(), "turn": rad_to_deg((turned.inverse() * b.basis).orthonormalized().get_rotation_quaternion().get_angle()), "zoom": absf(log(b.height / a.height) / log(10.0))}
