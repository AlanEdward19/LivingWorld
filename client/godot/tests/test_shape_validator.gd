extends "res://tests/test_base.gd"

const ShapeValidator := preload("res://Contract/shape_validator.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")
const ApiClient := preload("res://Contract/api_client.gd")


func test_rejects_missing_and_mistyped_fields() -> void:
	var shape = ShapeValidator.load_shape("simulation-status")
	check(shape != null, "contrato simulation-status existe em tests/contracts")
	var good := {}
	for key in shape:
		good[key] = _sample_for(shape[key])

	eq(ShapeValidator.validate(good, shape), [], "resposta fiel ao contrato é aceita")

	var key: String = shape.keys().filter(func(k): return not String(k).ends_with("?"))[0] # o primeiro obrigatório
	var missing := good.duplicate(true)
	missing.erase(key)
	check(not ShapeValidator.validate(missing, shape).is_empty(), "campo ausente é rejeitado")

	var wrong := good.duplicate(true)
	wrong[key] = [] if not (shape[key] is Array) else "texto"
	check(not ShapeValidator.validate(wrong, shape).is_empty(), "tipo diferente é rejeitado")

	# E no fluxo real: snapshot que não cumpre a forma não chega à store.
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": {"payload": {}}})
	var stream = CursorStream.new(transport, tree)
	var snapshots: Array = []
	var errors: Array = []
	stream.snapshot_received.connect(func(e): snapshots.append(e))
	stream.contract_error.connect(func(e): errors.append(e))
	await stream.subscribe("World")
	eq(snapshots.size(), 0, "snapshot fora do contrato é descartado")
	check(errors.size() == 1, "o erro de contrato é anunciado")


## #237: escopo que não existe (404) não é snapshot nem divergência de contrato: o stream avisa `scope_gone`, sem faixa laranja.
func test_stream_404_is_scope_gone_not_a_contract_error() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 404, "body": null})
	var stream = CursorStream.new(transport, tree)
	var snapshots: Array = []
	var errors: Array = []
	var gone: Array = []
	stream.snapshot_received.connect(func(e): snapshots.append(e))
	stream.contract_error.connect(func(e): errors.append(e))
	stream.scope_gone.connect(func(kind, ref): gone.append([kind, ref]))
	await stream.subscribe("Interior", "-1")
	eq(snapshots.size(), 0, "404 não vira snapshot")
	eq(errors.size(), 0, "404 não é divergência de contrato")
	eq(gone, [["Interior", "-1"]], "o escopo sumido é anunciado")
	eq(stream.state, "gone", "o stream para (sem tentar de novo para sempre)")


func test_stream_ignores_a_snapshot_message_with_null_payload() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot()})
	var stream = CursorStream.new(transport, tree)
	stream.validate_shapes = false
	await stream.subscribe("World")
	stream.validate_shapes = true
	var snapshots: Array = []
	var errors: Array = []
	stream.snapshot_received.connect(func(e): snapshots.append(e))
	stream.contract_error.connect(func(e): errors.append(e))
	transport.channels[0].push({"scope": {"kind": 2, "refId": "9"}, "cursor": {"atMs": 1, "scopeKey": "x", "sequence": 1}, "payload": null})
	eq(snapshots.size(), 0, "snapshot sem projeção é ignorado")
	eq(errors.size(), 0, "e não aparece como fora do contrato")


func _sample_for(shape: Variant) -> Variant:
	if shape is Dictionary:
		var out := {}
		for k in shape:
			out[k] = _sample_for(shape[k])
		return out
	if shape is Array:
		return [] if shape.is_empty() else [_sample_for(shape[0])]
	match str(shape):
		"string": return "x"
		"number": return 1
		"boolean": return true
		"[]": return []
		_: return null


func test_api_client_rejects_mistyped_status() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": "sim", "ticksPerSecond": 1.0, "atMs": 1 * 3600000, "tickDeltaMs": 3600000, "year": 0, "playerSpeed": 1}})
	var api := ApiClient.new(transport)
	var errors: Array = []
	api.contract_error.connect(func(_route, e): errors.append(e))

	var response: Dictionary = await api.clock_status()

	eq(response.ok, false, "campo de tipo errado (isPaused como texto) é rejeitado")
	eq(errors.size(), 1, "o erro de contrato é anunciado")

	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 1 * 3600000, "tickDeltaMs": 3600000, "year": 0, "playerSpeed": 1}})
	var good: Dictionary = await api.clock_status()
	eq(good.ok, true, "resposta fiel ao contrato passa")


func test_stream_rejects_mistyped_snapshot() -> void:
	var transport := FakeTransport.new()
	var bad := Fx.snapshot(0, {"width": "trinta", "height": 30, "cities": [], "externalNpcs": [], "activeEvents": [],
		"layers": {}, "portals": [], "livingState": {}}, "World")
	transport.on("GET /visual/subscribe", {"status": 200, "body": bad})
	var stream = CursorStream.new(transport, tree)
	var snapshots: Array = []
	stream.snapshot_received.connect(func(e): snapshots.append(e))

	await stream.subscribe("World")

	eq(snapshots.size(), 0, "snapshot com campo de tipo errado é descartado")


func test_api_client_validates_npc_detail_shape() -> void:
	var shape = ShapeValidator.load_shape("npc-inspect")
	check(shape != null, "contrato npc-inspect existe")
	var good := {}
	for key in shape:
		good[key] = _sample_for(shape[key])
	var transport := FakeTransport.new()
	transport.on("GET /npcs/7", {"status": 200, "body": good})
	var api := ApiClient.new(transport)

	eq((await api.npc_detail(7)).ok, true, "resposta fiel ao contrato passa")

	var broken: Dictionary = good.duplicate(true)
	broken.erase("name")
	transport.on("GET /npcs/7", {"status": 200, "body": broken})
	eq((await api.npc_detail(7)).ok, false, "campo ausente é rejeitado")


func test_stream_discards_a_delta_that_breaks_the_contract() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot()})
	transport.on("GET /visual/replay", {"status": 200, "body": []})
	var stream = CursorStream.new(transport, tree)
	stream.validate_shapes = false # o snapshot sintético não cumpre o contrato; só o delta é julgado
	await stream.subscribe("World")
	stream.validate_shapes = true
	var applied: Array = []
	var errors: Array = []
	stream.delta_applied.connect(func(e): applied.append(e))
	stream.contract_error.connect(func(e): errors.append(e))

	var shape = ShapeValidator.load_shape("visual-delta")
	var good := {}
	for key in shape:
		good[key] = _sample_for(shape[key])
	good.fromCursor.sequence = 0
	good.toCursor.sequence = 1
	transport.channels[0].push(good)
	eq(applied.size(), 1, "delta fiel ao contrato é aplicado")

	var broken: Dictionary = good.duplicate(true)
	broken.fromCursor.sequence = 1
	broken.toCursor.sequence = 2
	broken.payload.erase("npcUpserts")
	transport.channels[0].push(broken)
	eq(applied.size(), 1, "delta sem campo do contrato é descartado")
	eq(errors.size(), 1, "e o erro de contrato é anunciado")


func test_stream_validates_interior_deltas_and_accepts_null_action() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot(0, null, "Interior")})
	transport.on("GET /visual/replay", {"status": 200, "body": []})
	var stream = CursorStream.new(transport, tree)
	stream.validate_shapes = false
	await stream.subscribe("Interior", "7")
	stream.validate_shapes = true
	var applied: Array = []
	var errors: Array = []
	stream.delta_applied.connect(func(e): applied.append(e))
	stream.contract_error.connect(func(e): errors.append(e))

	var shape = ShapeValidator.load_shape("interior-delta")
	var good := {}
	for key in shape:
		good[key] = _sample_for(shape[key])
	good.payload.entered[0].action = null # ação nula é legítima no motor (NPC sem ação)
	good.fromCursor.sequence = 0
	good.toCursor.sequence = 1
	transport.channels[0].push(good)
	eq(applied.size(), 1, "delta de interior com ação nula é aceito")

	var broken: Dictionary = good.duplicate(true)
	broken.fromCursor.sequence = 1
	broken.toCursor.sequence = 2
	broken.payload.erase("exited")
	transport.channels[0].push(broken)
	eq(applied.size(), 1, "delta de interior sem `exited` é descartado")
	eq(errors.size(), 1, "e o erro de contrato é anunciado")


func test_world_info_and_pause_status_shapes_are_frozen() -> void:
	var transport := FakeTransport.new()
	var scale := {"cellMeters": 1.5, "doorMeters": 2.0, "doorWidthMeters": 0.9, "floorMeters": 3.0, "windowMeters": 1.0, "windowSillMeters": 1.0,
		"trees": {"oldYears": 120.0, "youngShare": 0.3, "broadleafSpread": 0.3, "coniferSpread": 0.18, "species": [{"id": "carvalho", "weight": 1.0, "adultMinMeters": 15.0, "adultMaxMeters": 25.0, "adultYears": 40.0, "trunkFraction": 0.4, "conifer": false}]}}
	transport.on("GET /world/info", {"status": 200, "body": {"name": "Vale", "worldId": "11111111-1111-1111-1111-111111111111", "periodId": "", "technologyAxes": ["pace"], "veil": false, "scale": scale}})
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 3 * 3600000, "tickDeltaMs": 3600000, "year": 0, "playerSpeed": 1, "pausedBy": "alan", "pauseReason": "x", "pausedAtMs": 3 * 3600000, "pauseMaxMs": 48 * 3600000}})
	var api := ApiClient.new(transport)
	eq((await api.world_info()).ok, true)
	eq((await api.clock_status()).ok, true, "pausa de admin preenchida passa")
	# #1427: a natureza é opcional (o servidor de antes dela não a manda), mas quando vem tem de cumprir a forma inteira
	var look := {"belly": "ffffff", "body": "bird", "coat": "888888", "ears": 0.0, "flightM": 9.0, "girth": 0.4, "head": 0.3, "heightM": 0.3, "hops": false,
		"hornSize": 0.0, "horns": "none", "leg": 0.3, "lengthM": 0.4, "mark": "222222", "neck": 0.1, "neckUp": 0.5, "runMps": 9.0, "snout": 0.1, "tail": 0.2,
		"tailWidth": 0.1, "walkMps": 1.0, "wingspanM": 1.2}
	var plant := {"accent": "e8d27a", "bloomSeasons": [1], "color": "6a8a3a", "density": 0.5, "evergreen": false, "form": "grass", "heightM": 0.4, "id": "junco",
		"light": "any", "maxSeaDistanceM": null, "maxWaterDistanceM": 6.0, "minSeaDistanceM": null, "patchM": 8.0, "terrains": [1], "widthM": 0.4}
	var nature := {"animals": [{"look": look, "medium": "Air", "species": "gaivota"}], "plants": [plant]}
	var world := {"name": "Vale", "worldId": "11111111-1111-1111-1111-111111111111", "periodId": "", "technologyAxes": ["pace"], "veil": false, "scale": scale, "nature": nature}
	transport.on("GET /world/info", {"status": 200, "body": world})
	eq((await api.world_info()).ok, true, "com a natureza passa")
	var wrong := world.duplicate(true)
	wrong["nature"]["plants"][0]["maxWaterDistanceM"] = "perto"
	transport.on("GET /world/info", {"status": 200, "body": wrong})
	eq((await api.world_info()).ok, false, "distância com tipo errado reprova")
	wrong = world.duplicate(true)
	wrong["nature"]["animals"][0].erase("look")
	transport.on("GET /world/info", {"status": 200, "body": wrong})
	eq((await api.world_info()).ok, false, "bicho sem aparência reprova")
	# #639 (AD-411): a largura da copa do motor faz parte do contrato; sem ela o cliente desenharia a copa por conta própria
	var no_spread := scale.duplicate(true)
	no_spread["trees"].erase("broadleafSpread")
	transport.on("GET /world/info", {"status": 200, "body": {"name": "Vale", "worldId": "11111111-1111-1111-1111-111111111111", "periodId": "", "technologyAxes": ["pace"], "veil": false, "scale": no_spread}})
	eq((await api.world_info()).ok, false, "sem a largura da copa reprova")

	transport.on("GET /world/info", {"status": 200, "body": {"name": "Vale", "worldId": "11111111-1111-1111-1111-111111111111", "technologyAxes": ["pace"], "veil": false, "scale": scale}})
	eq((await api.world_info()).ok, false, "sem periodId reprova")
	transport.on("GET /world/info", {"status": 200, "body": {"name": "Vale", "worldId": "11111111-1111-1111-1111-111111111111", "periodId": "", "technologyAxes": ["pace"], "scale": scale}})
	eq((await api.world_info()).ok, false, "sem dizer se há lugar escondido reprova (#1371)")
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": true, "ticksPerSecond": 1.0, "atMs": 3 * 3600000, "tickDeltaMs": 3600000, "year": 0, "playerSpeed": 1, "pausedBy": 7}})
	eq((await api.clock_status()).ok, false, "pausedBy com tipo errado reprova (opcional tipado)")
	transport.on("GET /simulation/status", {"status": 200, "body": {"isPaused": false, "ticksPerSecond": 1.0, "atMs": 3 * 3600000, "tickDeltaMs": 3600000, "year": 0, "playerSpeed": 1, "pausedBy": null}})
	eq((await api.clock_status()).ok, true, "nulo passa")


## #563: no jogo o snapshot é conferido por amostra de cada lista (o primeiro, o último e os do meio a passo igual; nos testes, tudo):
## o mundo da metrópole (4 MB) levava 1,1 s conferido inteiro antes de poder ser desenhado. A amostra ainda pega lista e campo errados.
func test_the_game_samples_each_list_and_still_catches_a_wrong_shape() -> void:
	var shape := {"items": [{"id": "number", "tags": [{"name": "string"}]}]}
	var items: Array = []
	for i in 2000:
		items.append({"id": i, "tags": [{"name": "a"}, {"name": "b"}]})
	eq(ShapeValidator.validate({"items": items}, shape, "$", 48), [], "fiel ao contrato, com amostra")
	var bad := items.duplicate(true)
	bad[1999] = {"id": "x", "tags": []}
	eq(ShapeValidator.validate({"items": bad}, shape, "$", 48).size(), 1, "o último entra na amostra")
	bad = items.duplicate(true)
	bad[0] = {"tags": [{"name": 3}]}
	eq(ShapeValidator.validate({"items": bad}, shape, "$", 48).size(), 2, "o primeiro também (campo ausente e tipo errado dentro dele)")
	bad = items.duplicate(true)
	bad[1001] = {"tags": []}
	eq(ShapeValidator.validate({"items": bad}, shape, "$", 0).size(), 1, "sem amostra (os testes), todo elemento é conferido")
	var probe := {"items": items}
	var started := Time.get_ticks_usec()
	ShapeValidator.validate(probe, shape, "$", 48)
	var sampled := Time.get_ticks_usec() - started
	started = Time.get_ticks_usec()
	ShapeValidator.validate(probe, shape, "$", 0)
	var whole := Time.get_ticks_usec() - started
	check(sampled * 5 < whole, "a amostra custa uma fração da conferência inteira (%d µs x %d µs)" % [sampled, whole])
	var stream = CursorStream.new(FakeTransport.new(), tree)
	eq(stream._snapshot_sample(), 0, "o stream dos testes confere o snapshot inteiro")
	stream.delta_check_every = 30 # o do jogo (AD-189)
	eq(stream._snapshot_sample(), CursorStream.SNAPSHOT_SAMPLE, "o do jogo, por amostra")
