extends "res://tests/test_base.gd"
## #548: o HTTPRequest no fio principal lê UM pedaço por quadro. O Kestrel escrevia o snapshot aos poucos (Transfer-Encoding: chunked,
## ~4 KB) e o mundo da metrópole (4 MB, ~1000 pedaços) não abria em 20 s; a cidade média levava 3 s. Um servidor local de verdade
## responde dos dois jeitos (em pedaços, como antes, e inteiro com Content-Length, como o /visual/subscribe agora); com o quadro do jogo
## custando o que custa, o corpo inteiro tem de chegar em poucos quadros.

const HttpTransport := preload("res://Contract/http_transport.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const Session := preload("res://Scenes/session.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const ShapeValidator := preload("res://Contract/shape_validator.gd")

const CHUNK := 4077 ## o pedaço que o Kestrel mandava (cabeçalho `fed`)
const CELLS := 41000 ## ~650 KB de corpo (~160 pedaços): a cidade de uma vila pequena
const FRAME_MS := 16 ## o quadro do jogo não é de graça: cada quadro do teste custa isto no fio principal (60 FPS)


## Corpo JSON de ~650 KB (com acento: o texto é UTF-8 de verdade).
static func _body() -> PackedByteArray:
	var cells: Array[String] = []
	for i in CELLS:
		cells.append("célula %05d" % i)
	return JSON.stringify({"payload": {"cells": cells}}).to_utf8_buffer()


## Servidor de uma conexão só, numa thread: lê o pedido e responde em pedaços de 4 KB (`chunked`) ou inteiro com Content-Length.
class SnapshotServer:
	const CRLF := "\r\n"

	var listener := TCPServer.new()
	var port := 0
	var body: PackedByteArray
	var chunked := true
	var thread := Thread.new()

	func start(p_body: PackedByteArray, p_chunked: bool) -> bool:
		body = p_body
		chunked = p_chunked
		for candidate in range(5470, 5500):
			if listener.listen(candidate, "127.0.0.1") == OK:
				port = candidate
				thread.start(_serve)
				return true
		return false

	func _serve() -> void:
		var waited := 0
		while not listener.is_connection_available() and waited < 10000:
			OS.delay_msec(1)
			waited += 1
		var peer := listener.take_connection()
		if peer == null:
			return
		var request := ""
		while not request.ends_with(CRLF + CRLF) and waited < 20000:
			peer.poll()
			if peer.get_available_bytes() > 0:
				request += peer.get_utf8_string(peer.get_available_bytes())
			else:
				OS.delay_msec(1)
				waited += 1
		var head := "HTTP/1.1 200 OK" + CRLF + "Content-Type: application/json; charset=utf-8" + CRLF + "Connection: close" + CRLF
		if not chunked:
			peer.put_data((head + "Content-Length: %d" % body.size() + CRLF + CRLF).to_ascii_buffer())
			peer.put_data(body)
		else:
			peer.put_data((head + "Transfer-Encoding: chunked" + CRLF + CRLF).to_ascii_buffer())
			var at := 0
			while at < body.size():
				var piece := body.slice(at, mini(at + CHUNK, body.size()))
				var framed := ("%x" % piece.size() + CRLF).to_ascii_buffer()
				framed.append_array(piece)
				framed.append_array(CRLF.to_ascii_buffer())
				peer.put_data(framed)
				at += CHUNK
			peer.put_data(("0" + CRLF + CRLF).to_ascii_buffer())
		OS.delay_msec(200) # deixa o cliente ler antes de fechar
		peer.disconnect_from_host()

	func stop() -> void:
		thread.wait_to_finish()
		listener.stop()


## Pede o snapshot ao servidor local com cada quadro custando FRAME_MS; devolve [resposta, quadros, andamentos anunciados].
func _download(body: PackedByteArray, chunked: bool) -> Array:
	var server := SnapshotServer.new()
	check(server.start(body, chunked), "porta livre para o servidor local")
	var transport = HttpTransport.new()
	tree.root.add_child(transport)
	transport.base_url = "http://127.0.0.1:%d" % server.port
	var phases: Array = []
	transport.progress.connect(func(path: String, phase: String, bytes: int, total: int) -> void: phases.append([path, phase, bytes, total]))
	var frames := [0]
	var busy_frame := func() -> void:
		frames[0] += 1
		OS.delay_msec(FRAME_MS)
	tree.process_frame.connect(busy_frame)
	var response: Dictionary = await transport.request("GET", "/visual/subscribe?scope=World")
	tree.process_frame.disconnect(busy_frame)
	server.stop()
	transport.queue_free()
	eq(response.status, 200, "a resposta chegou inteira")
	if response.body is Dictionary:
		eq(response.body.payload.cells.size(), CELLS, "e o JSON é o que saiu do servidor")
		eq(response.body.payload.cells[CELLS - 1], "célula %05d" % (CELLS - 1), "até o fim, com acento")
	return [response, frames[0], phases]


func test_a_snapshot_written_in_4kb_chunks_no_longer_costs_one_frame_per_chunk() -> void:
	var body := _body()
	var chunks := ceili(body.size() / float(CHUNK))
	var got: Array = await _download(body, true)
	check(chunks > 150, "o corpo vai em %d pedaços" % chunks)
	check(got[1] < chunks / 2, "%d pedaços chegaram em %d quadros (no fio principal era 1 pedaço por quadro)" % [chunks, got[1]])


func test_a_snapshot_with_content_length_arrives_in_a_few_frames_and_says_its_size() -> void:
	var body := _body()
	var got: Array = await _download(body, false)
	check(got[1] < ceili(body.size() / float(CHUNK)) / 8, "650 KB inteiros chegaram em %d quadros" % got[1])
	var reading: Array = got[2].filter(func(p): return p[1] == "reading")
	eq(reading, [["/visual/subscribe?scope=World", "reading", body.size(), body.size()]], "anuncia uma vez que passou a ler, com o tamanho de verdade")
	for receiving in got[2].filter(func(p): return p[1] == "receiving"):
		eq(receiving[3], body.size(), "o que está chegando sabe o total (Content-Length): a barra anda de verdade")


func test_the_stream_relays_only_the_progress_of_its_own_scope() -> void:
	var transport = HttpTransport.new()
	var stream = CursorStream.new(transport, tree)
	stream.scope_kind = "City"
	stream.ref_id = "c1"
	var seen: Array = []
	stream.progress.connect(func(phase: String, bytes: int, total: int) -> void: seen.append([phase, bytes, total]))
	transport.progress.emit("/visual/subscribe?scope=City&refId=c1&mode=Spectator", "receiving", 200000, -1)
	transport.progress.emit("/visual/subscribe?scope=Interior&refId=7&mode=Spectator", "receiving", 90000, -1)
	transport.progress.emit("/npcs", "reading", 70000, 70000)
	eq(seen, [["receiving", 200000, -1]], "só o snapshot deste escopo")
	transport.free()


func test_the_loading_screen_says_how_much_of_the_world_arrived() -> void:
	eq(Session.progress_text("receiving", 2300000, -1), "Recebendo o mundo… 2,3 MB", "sem o tamanho total, quanto já chegou")
	eq(Session.progress_text("receiving", 1000000, 4100000), "Recebendo o mundo… 1,0 MB de 4,1 MB", "com o tamanho, quanto falta")
	eq(Session.progress_text("reading", 4118216, 4118216), "Lendo o mundo (4,1 MB)…", "chegou: agora lendo")


## #548: conferir o snapshot grande contra o contrato custava 1,4 s num quadro só (mundo da metrópole). Ele é conferido fora do quadro:
## a resposta chega num quadro e o snapshot entra depois, com o mesmo veredito (o que cumpre entra, o que não cumpre é descartado).
func test_a_big_snapshot_is_checked_against_the_contract_off_the_frame_it_arrived_in() -> void:
	var big_text := " ".repeat(CursorStream.THREAD_SHAPE_CHARS)
	var answered: Array = []
	var transport := FakeTransport.new()
	transport.on("GET /visual/subscribe", func(_path: String) -> Dictionary:
		answered.append(Engine.get_process_frames())
		return {"status": 200, "body": _sample_for(ShapeValidator.load_shape("world-subscribe")), "text": big_text})
	var stream = CursorStream.new(transport, tree)
	var arrived: Array = []
	var errors: Array = []
	stream.snapshot_received.connect(func(_e): arrived.append(Engine.get_process_frames()))
	stream.contract_error.connect(func(e): errors.append(e))
	await stream.subscribe("World")
	eq(errors, [], "o snapshot fiel ao contrato não acusa divergência")
	eq(arrived.size(), 1, "e entra")
	if arrived.size() == 1:
		check(arrived[0] > answered[0], "num quadro depois do que trouxe a resposta (conferido em segundo plano)")
	stream.close()

	var bad := FakeTransport.new()
	bad.on("GET /visual/subscribe", {"status": 200, "body": {"payload": {}}, "text": big_text})
	var rejected = CursorStream.new(bad, tree)
	var bad_snapshots: Array = []
	var bad_errors: Array = []
	rejected.snapshot_received.connect(func(e): bad_snapshots.append(e))
	rejected.contract_error.connect(func(e): bad_errors.append(e))
	await rejected.subscribe("World")
	eq(bad_snapshots.size(), 0, "o grande fora do contrato continua descartado")
	eq(bad_errors.size(), 1, "e o erro de contrato é anunciado")


## #798: a tarefa pode acabar antes de o fio principal perguntar por ela (a máquina ocupada tira o processador dele bem ali). Trabalho
## vazio, muitas vezes no mesmo quadro, faz isso acontecer de propósito: nenhuma espera pode terminar no quadro em que começou.
func test_a_read_that_ends_at_once_still_enters_on_a_later_frame() -> void:
	var stream = CursorStream.new(FakeTransport.new(), tree)
	var asked := Engine.get_process_frames()
	var ended: Array[int] = []
	var wait_for_read := func() -> void:
		await stream._joined_off_frame(func() -> void: pass)
		ended.append(Engine.get_process_frames())
	const READS := 2000
	for i in READS:
		wait_for_read.call()
	eq(ended.size(), 0, "de %d leituras, as que entraram no próprio quadro da resposta:" % READS)
	check(await wait_until(func(): return ended.size() == READS), "todas as leituras terminam")
	check(ended.all(func(frame): return frame > asked), "e cada uma num quadro depois do pedido")
	stream.close()


## Resposta mínima fiel ao contrato (como em test_shape_validator.gd).
static func _sample_for(shape: Variant) -> Variant:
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
