extends "res://tests/test_base.gd"
## #1092: a atualização grande é lida, conferida e interpretada fora do quadro, e a ordem das mensagens não muda.

const O := preload("res://tests/observable_fixtures.gd")
const PacketQueue := preload("res://Contract/packet_queue.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const DeltaPrep := preload("res://Store/delta_prep.gd")
const Ground := preload("res://Store/city_ground.gd")
const Store := preload("res://Store/world_store.gd")

static var _read_on := 0


static func _note_thread(_data: Variant) -> void:
	_read_on = OS.get_thread_caller_id()


func _packet(name: String, bytes: int) -> PackedByteArray:
	return JSON.stringify({"name": name, "fill": "x".repeat(bytes)}).to_utf8_buffer()


func _all(queue: PacketQueue) -> Array:
	var names: Array = []
	for _i in 600:
		var got := queue.take()
		while not got.is_empty():
			names.append(got[0].name)
			got = queue.take()
		if not queue.waiting():
			break
		await tree.process_frame
	return names


func test_a_small_message_waits_for_the_big_one_ahead_of_it() -> void:
	var queue := PacketQueue.new()
	queue.push(_packet("a", 10))
	queue.push(_packet("b", PacketQueue.BIG_BYTES))
	queue.push(_packet("c", 10))
	queue.push(_packet("d", PacketQueue.BIG_BYTES))
	queue.push(_packet("e", 10))
	eq(await _all(queue), ["a", "b", "c", "d", "e"], "a ordem de chegada")


func test_the_big_message_is_read_off_the_main_thread() -> void:
	var queue := PacketQueue.new()
	queue.read_ahead = _note_thread
	_read_on = 0
	queue.push(_packet("grande", PacketQueue.BIG_BYTES))
	eq(await _all(queue), ["grande"])
	check(_read_on != 0 and _read_on != OS.get_main_thread_id(), "lida numa tarefa, não no quadro")


func test_a_prepared_update_leaves_the_same_store() -> void:
	var delta := O.delta({
		"npcUpserts": [{"id": {"value": 7}, "city": null, "location": {"x": 4, "y": 4}, "currentAction": 2, "observable": {"name": "Ana", "pregnancy": 0.4}}],
		"buildingUpserts": [{"id": {"value": 91}, "buildingTypeId": 2, "location": {"x": 6, "y": 6}, "orientation": 1, "floors": 2, "value": 10,
			"groundFootprint": [{"cell": {"x": 0, "y": 0}, "material": 1}]}],
		"roadUpserts": [{"cell": {"x": 9, "y": 9}, "city": {"value": "city-a"}, "surface": 1, "users": 3, "novo": 5}]})
	var plain := Store.new()
	plain.apply_snapshot(O.city())
	var ahead := Store.new()
	ahead.apply_snapshot(O.city())
	var ready: Dictionary = delta.duplicate(true)
	DeltaPrep.prepare(ready.payload)
	check(ready.payload.roadUpserts[0].has(Ground.READY) and ready.payload.buildingUpserts[0].has(Ground.READY) and ready.payload.npcUpserts[0].has(Ground.READY), "os três já vêm interpretados")
	plain.apply_delta(delta)
	ahead.apply_delta(ready)
	eq(ahead.npcs, plain.npcs)
	eq(ahead.buildings, plain.buildings)
	eq(ahead.roads, plain.roads)
	check(plain.roads.has(Vector2i(9, 9)) and plain.buildings.has(91), "a atualização entrou")


func test_an_update_out_of_contract_is_still_refused() -> void:
	var raw := {"toCursor": {}, "payload": {"npcUpserts": [{"sem": "id"}]}}
	CursorStream._read_delta(raw, "visual-delta", DeltaPrep.prepare)
	check(raw.has(CursorStream.CHECKED_KEY) and not raw[CursorStream.CHECKED_KEY].is_empty(), "as divergências vão com ela")
	check(not raw.payload.npcUpserts[0].has(Ground.READY), "e nada dela é interpretado")


## O canal fechou (outra cidade, outro mundo) com uma mensagem grande ainda em leitura: ela não chega a ninguém.
func test_a_message_of_a_closed_channel_is_never_delivered() -> void:
	var transport := preload("res://Contract/http_transport.gd")
	var channel = transport.WsChannel.new()
	var got: Array = []
	channel.message.connect(func(data: Variant) -> void: got.append(data))
	channel._queue.push(_packet("velha", PacketQueue.BIG_BYTES))
	channel.close()
	for _i in 30:
		channel._deliver()
		await tree.process_frame
	eq(got, [])
	check(not channel._queue.waiting(), "e nada fica na fila")
