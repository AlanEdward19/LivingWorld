extends "res://tests/test_base.gd"

const CursorStream := preload("res://Contract/cursor_stream.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Fx := preload("res://tests/fixtures.gd")


func _stream(transport) -> Array:
	var stream = CursorStream.new(transport, tree)
	stream.validate_shapes = false
	var delays: Array = []
	stream.sleeper = func(seconds: float): delays.append(seconds)
	return [stream, delays]


func _online(snapshot: Dictionary = Fx.snapshot()) -> Array:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": snapshot})
	var pair := _stream(transport)
	return [transport, pair[0], pair[1]]


func test_snapshot_then_ordered_deltas() -> void:
	var setup := _online()
	var transport = setup[0]
	var stream = setup[1]
	var events: Array = []
	stream.snapshot_received.connect(func(_e): events.append("snapshot"))
	stream.delta_applied.connect(func(e): events.append(int(e.toCursor.sequence)))

	await stream.subscribe("World")
	transport.channels[0].push(Fx.delta(0, 1))
	transport.channels[0].push(Fx.delta(1, 2))

	eq(events, ["snapshot", 1, 2], "snapshot antes dos deltas, em ordem")
	eq(stream.state, "online")
	eq(int(stream.cursor.sequence), 2)


## #249: o snapshot que o servidor manda ao abrir o canal repete o da assinatura (custava um quadro de ~100 ms para ler): o canal
## nasce pedindo para descartá-lo, e o que escapar entre os dois vira lacuna e replay (o contrato de sempre).
func test_the_channel_asks_to_skip_the_snapshot_the_server_repeats_on_open_and_a_gap_still_replays() -> void:
	var setup := _online()
	var transport = setup[0]
	var stream = setup[1]
	var applied: Array = []
	stream.delta_applied.connect(func(e): applied.append(int(e.toCursor.sequence)))
	transport.on("GET /visual/replay", {"status": 200, "body": [Fx.delta(0, 1), Fx.delta(1, 2)]})
	await stream.subscribe("World")
	eq(transport.channels[0].skip_first_snapshot, true, "o canal descarta o snapshot de abertura sem ler")
	transport.channels[0].push(Fx.delta(2, 3)) # o delta que escapou entre a assinatura e o canal: lacuna
	await tree.process_frame
	eq(applied, [1, 2, 3], "o replay traz o que faltou e o delta que mostrou a lacuna entra depois (#679)")


func test_gap_triggers_replay_and_the_early_delta_waits_its_turn() -> void:
	var setup := _online()
	var transport = setup[0]
	var stream = setup[1]
	var applied: Array = []
	stream.delta_applied.connect(func(e): applied.append(e))
	transport.on("GET /visual/replay", {"status": 200, "body": [Fx.delta(0, 1), Fx.delta(1, 2)]})

	await stream.subscribe("World")
	transport.channels[0].push(Fx.delta(2, 3)) # lacuna: o cliente está em 0

	eq(transport.count_calls("GET /visual/replay"), 1, "uma chamada de replay")
	check(transport.calls.any(func(c): return "sinceSequence=0" in c and "sinceMs=36000000" in c), "replay parte do último cursor aplicado")
	eq(Fx.sequences(applied), [1, 2, 3], "o delta fora de ordem não foi aplicado diretamente: esperou o replay (#679)")
	eq(int(stream.cursor.sequence), 3)


func test_city_recovery_fetches_a_fresh_snapshot_when_the_replay_cannot_fill_a_gap() -> void:
	var transport := FakeTransport.new()
	var stream = _stream(transport)[0]
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot(0, null, "City"), "text": "small"})
	transport.on("GET /visual/replay", {"status": 200, "body": []})
	await stream.subscribe("City", "a")
	check(stream._recent_cities.has(stream._scope_query()), "há um retrato recente que não serve para recuperar a lacuna")
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot(2, null, "City"), "text": "small"})
	transport.channels[0].push(Fx.delta(2, 3))
	await tree.process_frame
	eq(transport.count_calls("GET /visual/subscribe"), 2)
	eq(int(stream.cursor.sequence), 3, "o novo retrato permite aplicar o delta que revelou a lacuna")


func test_channel_drop_reconnects_and_replays() -> void:
	var setup := _online()
	var transport = setup[0]
	var stream = setup[1]
	var delays = setup[2]
	var applied: Array = []
	stream.delta_applied.connect(func(e): applied.append(e))
	transport.on("GET /visual/replay", {"status": 200, "body": [Fx.delta(1, 2)]})

	await stream.subscribe("World")
	transport.channels[0].push(Fx.delta(0, 1))
	transport.channels[0].drop()

	eq(transport.channels.size(), 2, "novo canal aberto após a queda")
	check(transport.calls.any(func(c): return c.begins_with("GET /visual/replay") and "sinceSequence=1" in c), "replay a partir do cursor 1")
	eq(Fx.sequences(applied), [1, 2])
	eq(stream.state, "online")
	eq(delays, [1.0], "uma espera antes de reconectar")


func test_403_is_access_denied_without_payload() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 403, "body": null})
	var stream = _stream(transport)[0]
	var denied: Array = []
	var snapshots: Array = []
	stream.access_denied.connect(func(): denied.append(true))
	stream.snapshot_received.connect(func(e): snapshots.append(e))

	await stream.subscribe("World")

	eq(denied.size(), 1)
	eq(snapshots.size(), 0, "nenhum payload chega à store")
	eq(transport.channels.size(), 0, "nenhum canal aberto")
	eq(stream.state, "denied")


func test_offline_backoff_is_capped() -> void:
	var transport := FakeTransport.new()
	var attempts: Array = []
	transport.on("GET /visual/subscribe", func(_path):
		attempts.append(1)
		if attempts.size() <= 6:
			return {"status": 0, "body": null}
		return {"status": 200, "body": Fx.snapshot()})
	var pair := _stream(transport)
	var stream = pair[0]
	var delays = pair[1]
	var states: Array = []
	stream.connection_changed.connect(func(s, _r): states.append(s))

	await stream.subscribe("World")

	eq(delays, [1.0, 2.0, 4.0, 8.0, 8.0, 8.0], "espera dobra e para em 8 s")
	eq(states[0], "offline")
	eq(states[states.size() - 1], "online")


## #563: o snapshot pedido antes (a cidade do corpo enquanto o mundo baixa) é o que a assinatura usa: um pedido só, o mesmo snapshot e o
## canal aberto como sempre. Pedido antes de outro escopo não serve a este; o que falhou é a 1ª tentativa (espera de reconexão e de novo).
## #563/#536: a conferência do snapshot pedido antes é uma leitura em segundo plano como as outras: entra no recolhedor (o transporte
## une as que restam ao sair; a não unida derrubava o processo na saída) e, unida, o que ela achou ainda vale na assinatura.
func test_the_prefetch_check_is_a_background_read_joined_like_the_others() -> void:
	var transport := FakeTransport.new()
	var big := "x".repeat(CursorStream.THREAD_SHAPE_CHARS)
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot(), "text": big}) # fora do contrato do mundo
	var stream = CursorStream.new(transport, tree)
	stream.delta_check_every = 30 # o jogo (conferência por amostra)
	var errors: Array = []
	stream.contract_error.connect(func(e): errors.append(e))
	var snapshots: Array = []
	stream.snapshot_received.connect(func(e): snapshots.append(e))
	var before: int = CursorStream._tracked
	stream.prefetch("World")
	eq(CursorStream._tracked, before + 1, "a conferência do pedido adiantado está no recolhedor")
	CursorStream.join_reads() # o que o transporte faz ao sair da árvore
	eq(CursorStream._reads.size(), 0, "unida")
	await stream.subscribe("World")
	eq(transport.count_calls("GET /visual/subscribe?scope=World"), 1, "a assinatura usa o pedido de antes")
	eq(errors.size(), 1, "a divergência achada no pedido adiantado é a da assinatura (sem conferir de novo)")
	eq(snapshots.size(), 0, "e o snapshot fora do contrato não entra")


func test_a_prefetched_snapshot_serves_the_next_subscription_of_that_scope_only() -> void:
	var setup := _online()
	var transport = setup[0]
	var stream = setup[1]
	var delays: Array = setup[2]
	var snapshots: Array = []
	stream.snapshot_received.connect(func(e): snapshots.append(e))
	stream.prefetch("City", "c-1")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=c-1"), 1, "o snapshot da cidade já foi pedido")
	await stream.subscribe("World")
	eq(transport.count_calls("GET /visual/subscribe?scope=World"), 1, "o mundo não usa o pedido da cidade")
	await stream.subscribe("City", "c-1")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=c-1"), 1, "a assinatura da cidade usa o pedido de antes")
	eq(snapshots.size(), 2, "um snapshot por assinatura")
	eq(stream.state, "online", "e o canal abre como sempre")
	await stream.subscribe("City", "c-1")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=c-1"), 2, "o pedido de antes vale uma vez só")
	transport.routes.clear()
	transport.on("GET /visual/subscribe", {"status": 0, "body": null}) # o servidor caiu no meio do pedido adiantado
	stream.prefetch("City", "c-2")
	transport.routes.clear()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot()})
	await stream.subscribe("City", "c-2")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=c-2"), 2, "o pedido de antes falhou: pede de novo")
	eq(delays, [1.0], "como uma tentativa que falhou (servidor fora): a espera de reconexão de sempre")
	eq(stream.state, "online")

func test_travel_stores_only_one_snapshot_and_reuses_it_for_the_same_viewer() -> void:
	var setup := _online()
	var transport = setup[0]
	var stream = setup[1]
	stream.viewer = 7
	await stream.prefetch_travel("City", "a")
	await stream.prefetch_travel("City", "a")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=a"), 1, "o mesmo rumo reutiliza a resposta")
	await stream.prefetch_travel("City", "b")
	eq(stream._prefetched.size(), 1, "uma resposta especulativa")
	await stream.subscribe("City", "b")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=b"), 1, "a travessia usa o retrato adiantado")
	await stream.prefetch_travel("City", "a")
	stream.viewer = 8
	await stream.subscribe("City", "a")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=a"), 3, "outro observador faz a própria leitura")


func test_expired_or_failed_travel_reads_do_not_replace_a_live_subscription() -> void:
	var setup := _online()
	var transport = setup[0]
	var stream = setup[1]
	await stream.prefetch_travel("City", "a")
	stream._prefetched[stream._travel_query].at = Time.get_ticks_msec() - CursorStream.PREFETCH_TTL_MS - 1
	await stream.subscribe("City", "a")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=a"), 2, "a resposta vencida não entra")
	transport.routes.clear()
	transport.on("GET /visual/subscribe", {"status": 403, "body": null})
	await stream.prefetch_travel("World", "")
	transport.routes.clear()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot()})
	await stream.subscribe("World")
	eq(transport.count_calls("GET /visual/subscribe?scope=World"), 2, "a negativa antecipada não vale para a assinatura")
	eq(stream.state, "online")


func test_returning_to_a_recent_small_city_keeps_the_original_snapshot_age() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", {"status": 200, "body": Fx.snapshot(), "text": "medida"})
	var stream = _stream(transport)[0]
	stream.viewer = 7
	await stream.subscribe("City", "a")
	var query: String = stream._scope_query()
	var original: int = stream._recent_cities[query].at
	await stream.subscribe("World")
	await stream.subscribe("City", "a")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=a"), 1, "a ida ao mundo não descarta a última cidade pequena")
	eq(stream._recent_cities[query].at, original, "reler não prolonga a validade do retrato")
	await stream.subscribe("World")
	stream._recent_cities[query].at = Time.get_ticks_msec() - CursorStream.PREFETCH_TTL_MS - 1
	await stream.subscribe("City", "a")
	eq(transport.count_calls("GET /visual/subscribe?scope=City&refId=a"), 2, "a volta tardia pede outro retrato")
	await stream.subscribe("City", "b")
	await stream.subscribe("City", "c")
	eq(stream._recent_cities.size(), 2, "visitar três cidades só guarda duas")
	check(not stream._recent_cities.has(query), "a mais antiga sai primeiro")
