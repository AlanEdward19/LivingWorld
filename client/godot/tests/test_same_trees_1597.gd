extends "res://tests/test_base.gd"
## #1597: a cada 5 s o jogo parava ~0,25 s relendo a lista inteira das árvores. A lista que não mudou não volta, não é conferida nem
## redesenhada; a que mudou chega inteira.

const S := preload("res://tests/test_street_life.gd")
const HttpTransport := preload("res://Contract/http_transport.gd")

var _server: TCPServer
var _peers: Array = [] ## [conexão, primeira linha do pedido]


func _open() -> Node:
	_peers = []
	_server = TCPServer.new()
	eq(_server.listen(0, "127.0.0.1"), OK, "porta livre")
	var transport := HttpTransport.new()
	transport.base_url = "http://127.0.0.1:%d" % _server.get_local_port()
	tree.root.add_child(transport)
	return transport


func _shut(transport: Node) -> void:
	transport.free()
	_server.stop()
	_peers = []


## Deixa o mundo correr por `ms`, guardando o que chega ao servidor.
func _run(ms: int) -> void:
	var until := Time.get_ticks_msec() + ms
	while Time.get_ticks_msec() < until:
		_hear()
		await tree.process_frame


func _hear() -> void:
	while _server.is_connection_available():
		_peers.append([_server.take_connection(), ""])
	for one in _peers:
		one[0].poll()
		if one[1] == "" and one[0].get_available_bytes() > 0:
			one[1] = one[0].get_utf8_string(one[0].get_available_bytes()).get_slice(" HTTP/", 0)


func test_an_unchanged_answer_comes_without_a_body_and_keeps_its_mark() -> void:
	var transport := _open()
	var got: Array = []
	var ask := func(extra: Dictionary) -> void: got.append(await transport.request("GET", "/world/trees", null, extra))
	ask.call({})
	await _run(150)
	_peers[0][0].put_data("HTTP/1.1 200 OK\r\nETag: \"abc\"\r\nContent-Length: 12\r\nConnection: close\r\n\r\n{\"trees\":[]}".to_ascii_buffer())
	await _run(150)
	eq(got[0].get("etag"), "\"abc\"", "a marca chega com a resposta")
	ask.call({"If-None-Match": "\"abc\""})
	await _run(150)
	_peers[1][0].put_data("HTTP/1.1 304 Not Modified\r\nETag: \"abc\"\r\n\r\n".to_ascii_buffer())
	await _run(150)
	eq(got.size(), 2, "a resposta sem corpo também termina o pedido")
	eq(got[1].status, 304, "e diz que nada mudou")
	_shut(transport)


func test_the_app_does_not_draw_again_the_trees_that_did_not_change() -> void:
	var app = await S.city_app(tree)
	var fake = app.api.transport
	fake.headers_of.erase("GET /world/trees")
	app._trees_tag = ""
	fake.on("GET /world/trees", {"status": 200, "etag": "\"a\"", "body": {"trees": [], "clear": [{"x": 1, "y": 1, "w": 1, "h": 1}]}})
	await app.refresh_trees()
	var drawn: Array = app.world_view.terrain.clear_zones
	eq(drawn.size(), 1, "a primeira lista é desenhada")
	fake.on("GET /world/trees", {"status": 304, "body": null})
	await app.refresh_trees()
	eq(fake.headers_of["GET /world/trees"][-1].get("If-None-Match"), "\"a\"", "a pergunta leva a marca da lista desenhada")
	check(is_same(app.world_view.terrain.clear_zones, drawn), "nada mudou: a lista não é reaplicada")
	fake.on("GET /world/trees", {"status": 200, "etag": "\"b\"", "body": {"trees": [], "clear": []}})
	await app.refresh_trees()
	eq(app.world_view.terrain.clear_zones.size(), 0, "a lista que mudou é desenhada")
	eq(app._trees_tag, "\"b\"", "e a marca é a dela")
	app.queue_free()
