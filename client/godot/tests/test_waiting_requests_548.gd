extends "res://tests/test_base.gd"
## #548: o save reaberto congelava o jogo e o computador por minutos. Cada pedido à espera do servidor girava um núcleo inteiro; o servidor
## ficava sem vez, demorava mais, e o relógio do jogador pedia de novo a cada segundo. Aqui um servidor de verdade que demora (ou nunca
## responde) recebe os pedidos: esperar não custa processador, a mesma leitura não se acumula, e o comando do jogador não fica na fila.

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


func _asked() -> Array:
	return _peers.map(func(p) -> String: return p[1])


func _answer(at: int, text := "{}") -> void:
	var body := text.to_utf8_buffer()
	_peers[at][0].put_data(("HTTP/1.1 200 OK\r\nContent-Length: %d\r\n\r\n" % body.size()).to_ascii_buffer())
	_peers[at][0].put_data(body)


## Segundos de processador que este processo já gastou, em todas as threads.
func _cpu_s() -> float:
	var out: Array = []
	if OS.get_name() == "Windows":
		OS.execute("powershell", ["-NoProfile", "-Command", "(Get-Process -Id %d).TotalProcessorTime.TotalSeconds.ToString([cultureinfo]::InvariantCulture)" % OS.get_process_id()], out)
		return String(out[0]).strip_edges().to_float()
	if not FileAccess.file_exists("/proc/self/stat"):
		return -1.0
	var stat := FileAccess.open("/proc/self/stat", FileAccess.READ).get_line().get_slice(") ", 1).split(" ")
	return (stat[11].to_float() + stat[12].to_float()) / 100.0


func test_waiting_for_a_silent_server_costs_no_processor() -> void:
	var transport := _open()
	for i in 4:
		transport.request("GET", "/slow/%d" % i)
	await _run(300)
	eq(_asked().size(), 4, "os quatro chegaram ao servidor")
	var before := _cpu_s()
	if before >= 0.0:
		var began := Time.get_ticks_msec()
		while Time.get_ticks_msec() - began < 2000:
			OS.delay_msec(10) # o quadro do teste não gasta nada: o que aparecer é de quem espera
			await tree.process_frame
		var cores := (_cpu_s() - before) / ((Time.get_ticks_msec() - began) / 1000.0)
		check(cores < 1.0, "quatro pedidos à espera gastam %.2f núcleos (eram quase quatro)" % cores)
	var peers := _peers.duplicate()
	var late := Thread.new() # o servidor só larga as conexões 1,5 s depois: quem esperasse por ele ficaria preso até lá
	late.start(func() -> void:
		OS.delay_msec(1500)
		for one in peers: one[0].disconnect_from_host())
	var started := Time.get_ticks_msec()
	transport.free()
	check(Time.get_ticks_msec() - started < 500, "e sair não espera o servidor (%d ms)" % (Time.get_ticks_msec() - started))
	late.wait_to_finish()
	_server.stop()
	_peers = []


func test_the_same_read_never_piles_up_behind_a_slow_server() -> void:
	var transport := _open()
	var got: Array = []
	var ask := func() -> void: got.append(await transport.request("GET", "/players/p/time"))
	for i in 5:
		ask.call()
		await _run(60)
	eq(_asked(), ["GET /players/p/time"], "cinco pedidos do relógio, um no ar")
	_answer(0, '{"n":1}')
	await _run(200)
	eq(got.size(), 1, "só quem pediu antes fica com a primeira resposta")
	eq(_asked().size(), 2, "os outros quatro dividem uma segunda leitura, mandada depois de pedirem")
	_answer(1, '{"n":2}')
	await _run(200)
	eq(got.map(func(r): return int(r.body.n)), [1, 2, 2, 2, 2], "e recebem a leitura nova")
	_shut(transport)


func test_the_player_command_passes_the_waiting_reads() -> void:
	var transport := _open()
	for i in 9:
		transport.request("GET", "/slow/%d" % i)
	await _run(200)
	eq(_asked().size(), HttpTransport.MAX_READS, "as leituras têm teto")
	transport.request("POST", "/players/p/go", {})
	transport.request("GET", HttpTransport.PROBE_PATH)
	await _run(200)
	eq(_asked().slice(HttpTransport.MAX_READS), ["POST /players/p/go", "GET " + HttpTransport.PROBE_PATH], "o comando e o relógio não esperam por elas")
	_answer(0)
	await _run(200)
	check("GET /slow/4" in _asked(), "a vaga que abre vai para a próxima da fila")
	_shut(transport)


func test_a_cut_answer_is_not_taken_as_whole() -> void:
	var transport := _open()
	var got: Array = []
	var ask := func() -> void: got.append(await transport.request("GET", "/cut"))
	ask.call()
	await _run(150)
	_peers[0][0].put_data("HTTP/1.1 200 OK\r\nContent-Length: 500\r\n\r\n{}".to_ascii_buffer())
	await _run(100)
	_peers[0][0].disconnect_from_host()
	await _run(200)
	eq(got.map(func(r): return r.status), [0], "caiu no meio: sem resposta")
	_shut(transport)


func test_a_server_that_closes_right_after_answering_is_heard() -> void:
	var transport := _open()
	var got: Array = []
	var ask := func() -> void: got.append(await transport.request("GET", "/big"))
	ask.call()
	await _run(150)
	_answer(0, JSON.stringify({"text": "é".repeat(300000)}))
	_peers[0][0].disconnect_from_host()
	await _run(400)
	eq(got.map(func(r): return [r.status, String(r.body.text).length() if r.body is Dictionary else -1]), [[200, 300000]], "inteiro, com a conexão já fechada")
	_shut(transport)
