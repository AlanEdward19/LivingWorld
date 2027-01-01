extends Node
## Transporte real: HTTP (HTTPRequest) e WebSocket (WebSocketPeer sondado em _process).
## Único ponto do cliente que conhece URL, sockets e bytes.

const Channel := preload("res://Contract/channel.gd")
const Cost := preload("res://Contract/frame_cost.gd")
const LateFree := preload("res://Contract/late_free.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const PacketQueue := preload("res://Contract/packet_queue.gd")
const DroppableRequest := preload("res://Contract/droppable_request.gd")

const DROPPABLE_PATHS := ["/worlds/preview"] ## #106: conta longa que o jogador pode largar no meio (`cancel`)

var base_url := OS.get_environment("LW_API_URL") if OS.get_environment("LW_API_URL") != "" else "http://localhost:5214" ## LW_API_URL: medida de FPS numa porta própria

## #432: a sonda "o mundo está ligado?" desiste depois disto. No Windows, ligar numa porta sem servidor fica em SYN_SENT e o
## HTTPRequest nunca vê a recusa: sem limite, o jogo aberto sem a API parava em "Procurando o mundo…" e nunca a ligava.
const PROBE_PATH := "/simulation/status"
const PROBE_TIMEOUT_S := 3.0
var probe_timeout_s := PROBE_TIMEOUT_S ## #530: as tentativas seguintes são mais curtas para a espera total caber em 10 s

var _channels: Array = []
var _downloads: Array = [] ## #548: [HTTPRequest, caminho, bytes já anunciados] das requisições em andamento
var _droppable: Array = [] ## #106: os pedidos de DROPPABLE_PATHS em andamento
var _tasks: Array[int] = [] ## #542: leituras em segundo plano (WorkerThreadPool) ainda não unidas
var closing := false ## #542: saindo da árvore (o jogo fechou ou voltou ao menu): quem perde o canal não tenta reconectar


class WsChannel extends "res://Contract/channel.gd":
	var peer := WebSocketPeer.new()
	var _announced_close := false
	var _skipped := false
	var _queue := PacketQueue.new() ## #1092: a mensagem grande é lida fora do quadro, sem perder a ordem

	func poll() -> void:
		peer.poll()
		match peer.get_ready_state():
			WebSocketPeer.STATE_OPEN:
				while peer.get_available_packet_count() > 0:
					if skip_first_snapshot and not _skipped:
						_skipped = true
						peer.get_packet() # o snapshot de abertura do canal: já temos o da assinatura
						continue
					_queue.read_ahead = read_ahead
					_queue.push(peer.get_packet())
					_deliver()
				_deliver()
			WebSocketPeer.STATE_CLOSED:
				_deliver()
				if not _announced_close and not _queue.waiting(): # o que já tinha chegado entra antes do aviso da queda
					_announced_close = true
					closed.emit()

	func _deliver() -> void:
		var ready := _queue.take()
		while not ready.is_empty():
			message.emit(ready[0])
			ready = _queue.take()

	func close() -> void:
		_announced_close = true
		_queue.clear()
		peer.close()

	## #542: o transporte saiu: fecha o socket e avisa quem guarda o canal, como uma queda, uma vez só. Quem esperava resposta por ele
	## (um comando do jogador mandado no fechar, como soltar a pausa de popup) é solto com status 0 em vez de ficar preso para sempre.
	func drop() -> void:
		_queue.clear()
		peer.close()
		if not _announced_close:
			_announced_close = true
			closed.emit()

	func send(data) -> bool:
		return is_open() and peer.send_text(JSON.stringify(data)) == OK

	func is_open() -> bool:
		return peer.get_ready_state() == WebSocketPeer.STATE_OPEN


## Cabeçalhos de toda requisição: JSON, token de admin (se houver em LW_ADMIN_TOKEN) e os extras (ex.: X-Admin-Actor).
## Pausa, velocidade e passo são do admin (ADR-0015): play.sh sobe a API com ADMIN_TOKEN e o cliente com o mesmo valor.
func build_headers(extra_headers: Dictionary = {}) -> PackedStringArray:
	var headers := PackedStringArray(["Content-Type: application/json", "Accept: application/json"])
	var admin_token := OS.get_environment("LW_ADMIN_TOKEN")
	if admin_token != "":
		headers.append("X-Admin-Token: " + admin_token)
	headers.append_array(preload("res://lang/lang.gd").header()) # #1373: o morador responde no idioma de quem joga
	for name in extra_headers:
		headers.append("%s: %s" % [name, extra_headers[name]])
	return headers


## #548: o andamento de uma resposta grande (snapshot de cidade ou mundo), para a tela de carga dizer o que acontece de verdade:
## "receiving" a cada quadro com os bytes que já chegaram (`total` = Content-Length, ou -1 se o servidor manda em pedaços) e
## "reading" quando o corpo inteiro chegou e vai ser lido fora do quadro.
signal progress(path: String, phase: String, bytes: int, total: int)

const PROGRESS_MIN_BYTES := 65536 ## resposta menor que isto não anuncia andamento (chega no quadro seguinte)
const DOWNLOAD_CHUNK_BYTES := 1 << 20 ## #548: bloco lido de uma vez de um corpo com Content-Length (o padrão de 64 KB são 64 voltas para 4 MB)


func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
	var verbs := {"GET": HTTPClient.METHOD_GET, "POST": HTTPClient.METHOD_POST, "PUT": HTTPClient.METHOD_PUT, "DELETE": HTTPClient.METHOD_DELETE}
	var headers := build_headers(extra_headers)
	var payload := "" if body == null else JSON.stringify(body)
	if path in DROPPABLE_PATHS:
		return await _droppable_request(verbs[method], path, headers, payload)
	var http := HTTPRequest.new()
	if method == "GET" and path == PROBE_PATH:
		http.timeout = probe_timeout_s
	else:
		# #548: o HTTPRequest no fio principal lê UM pedaço por quadro: escrito aos poucos pelo Kestrel (Transfer-Encoding: chunked,
		# ~4 KB) o mundo da metrópole (4 MB) levava ~1000 quadros (> 17 s) e a cidade média 3 s. Numa thread o download corre fora do
		# quadro; e o snapshot agora vem com Content-Length, lido em blocos de até 1 MB. A sonda segue no quadro (o limite dela, #432).
		http.use_threads = not _is_loose(path)
		http.download_chunk_size = DOWNLOAD_CHUNK_BYTES
	add_child(http)
	if http.request(base_url + path, headers, verbs[method], payload) != OK:
		http.queue_free()
		return {"status": 0, "body": null}
	var watch := [http, path, 0] # #548: `_process` anuncia os bytes que já chegaram (`progress`)
	_downloads.append(watch)
	var done: Array = await http.request_completed
	_downloads.erase(watch)
	http.queue_free()
	if done[0] != HTTPRequest.RESULT_SUCCESS:
		return {"status": 0, "body": null}
	var bytes: PackedByteArray = done[3]
	if bytes.size() >= PROGRESS_MIN_BYTES:
		progress.emit(path, "reading", bytes.size(), bytes.size())
	var started := Time.get_ticks_usec()
	var read: Array = await _read(bytes)
	Cost.add("parse_http", started)
	return {"status": int(done[1]), "body": read[1], "text": read[0]}


## #575: caminhos (começo) que quem pede pode largar no meio (`drop_loose`). Correm sem thread: com ela, `cancel_request` espera o
## servidor responder antes de voltar; sem ela, fecha a conexão na hora.
var loose_paths: Array = []


func _is_loose(path: String) -> bool:
	return loose_paths.any(func(start: String) -> bool: return path.begins_with(start))


## Larga os pedidos soltos em andamento: quem os esperava recebe status 0 na hora. Daqui em diante nenhum caminho é solto.
func drop_loose() -> void:
	for watch in _downloads.duplicate():
		if not watch[0].use_threads and _is_loose(watch[1]):
			watch[0].cancel_request()
			watch[0].request_completed.emit(HTTPRequest.RESULT_REQUEST_FAILED, 0, PackedStringArray(), PackedByteArray())
	loose_paths = []


const THREAD_PARSE_BYTES := 120000 ## #249: corpo maior que isto (snapshot de cidade ou mundo) é lido fora do quadro


func _droppable_request(verb: HTTPClient.Method, path: String, headers: PackedStringArray, payload: String) -> Dictionary:
	var call := DroppableRequest.new()
	if not call.start(base_url, path, verb, headers, payload):
		call.free()
		return {"status": 0, "body": null}
	add_child(call)
	_droppable.append(call)
	var done: Array = await call.finished
	_droppable.erase(call)
	call.queue_free()
	if done[0] == 0:
		return {"status": 0, "body": null}
	var read: Array = await _read(done[1])
	return {"status": done[0], "body": read[1], "text": read[0]}


## #106: desiste dos pedidos em andamento de `path` (só os de DROPPABLE_PATHS): a conexão fecha na hora, o servidor para a conta, e quem esperava recebe status 0.
func cancel(path: String) -> void:
	for call in _droppable.duplicate():
		if call.path == path:
			call.give_up()


## [texto, JSON] da resposta. Os grandes (snapshots: ~170 ms o mundo da cidade média no fio principal) são decodificados e lidos numa
## tarefa em segundo plano e o quadro segue (#548: o texto de 4 MB também saiu do quadro); o resultado é o mesmo de `JSON.parse_string`.
func _read(bytes: PackedByteArray) -> Array:
	if bytes.size() < THREAD_PARSE_BYTES or not is_inside_tree():
		return _decode(bytes)
	var box: Array = []
	var task := WorkerThreadPool.add_task(func() -> void: box.append_array(_decode(bytes)))
	_tasks.append(task)
	while _tasks.has(task) and not WorkerThreadPool.is_task_completed(task):
		await get_tree().process_frame
	if not _tasks.has(task):
		return ["", null] # #542: o transporte saiu (o jogo fechou) e já uniu a tarefa
	_tasks.erase(task)
	WorkerThreadPool.wait_for_task_completion(task)
	return box


static func _decode(bytes: PackedByteArray) -> Array:
	var text := bytes.get_string_from_utf8()
	return [text, JSON.parse_string(text) if text != "" else null]


## `extra_headers` vão no aperto de mão (o canal do jogador leva `Authorization: Bearer`, AD-197a).
func open_channel(path: String, extra_headers: Dictionary = {}):
	var channel := WsChannel.new()
	if not extra_headers.is_empty():
		var handshake := PackedStringArray()
		if OS.get_environment("LW_ADMIN_TOKEN") != "": # #1458: a mente possuída só responde pela conta de quem abriu o servidor
			handshake.append("X-Admin-Token: " + OS.get_environment("LW_ADMIN_TOKEN"))
		for name in extra_headers:
			handshake.append("%s: %s" % [name, extra_headers[name]])
		channel.peer.handshake_headers = handshake
	channel.peer.inbound_buffer_size = 1 << 25 # o snapshot do mundo passa dos 64 KiB padrão
	channel.peer.max_queued_packets = 4096
	channel.peer.connect_to_url(base_url.replace("http", "ws") + path)
	_channels.append(channel)
	return channel


## #542: ao sair da árvore (fechar o jogo ou voltar ao menu), nada de rede fica vivo: cada download em thread é cancelado e a thread
## unida (#548), cada leitura em segundo plano termina e é unida, e cada WebSocket fecha avisando quem o guarda (`closed`), que solta a
## referência e o que esperava. Sem isto o Godot acusava objetos vazados e "resources still in use" ao sair.
func _exit_tree() -> void:
	closing = true
	for watch in _downloads:
		(watch[0] as HTTPRequest).cancel_request() # com use_threads, une a thread do download
	_downloads.clear()
	for call in _droppable.duplicate():
		call.give_up()
	for task in _tasks:
		WorkerThreadPool.wait_for_task_completion(task)
	_tasks.clear()
	LateFree.join() # #536: e as solturas de retratos grandes em andamento
	CursorStream.join_reads() # e as leituras de retrato em segundo plano
	for channel in _channels.duplicate():
		channel.drop()
	_channels.clear()


func _process(_delta: float) -> void:
	for watch in _downloads.duplicate() if not _downloads.is_empty() else []:
		var got: int = (watch[0] as HTTPRequest).get_downloaded_bytes()
		if got >= PROGRESS_MIN_BYTES and got != int(watch[2]):
			watch[2] = got
			progress.emit(watch[1], "receiving", got, (watch[0] as HTTPRequest).get_body_size())
	for channel in _channels.duplicate():
		channel.poll()
		if channel._announced_close:
			_channels.erase(channel)
