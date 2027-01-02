extends Node
## Transporte real: HTTP (DroppableRequest) e WebSocket (WebSocketPeer sondado em _process).
## Único ponto do cliente que conhece URL, sockets e bytes.

const Channel := preload("res://Contract/channel.gd")
const Cost := preload("res://Contract/frame_cost.gd")
const LateFree := preload("res://Contract/late_free.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const PacketQueue := preload("res://Contract/packet_queue.gd")
const DroppableRequest := preload("res://Contract/droppable_request.gd")

## #548: quantos pedidos correm ao mesmo tempo. As leituras (GET) têm um teto menor: sobra sempre vaga para o comando do jogador e para
## a sonda do relógio, que passam na frente da fila.
const MAX_RUNNING := 6
const MAX_READS := 4

var base_url := OS.get_environment("LW_API_URL") if OS.get_environment("LW_API_URL") != "" else "http://localhost:5214" ## LW_API_URL: medida de FPS numa porta própria

## #432: a sonda "o mundo está ligado?" desiste depois disto. No Windows, ligar numa porta sem servidor fica em SYN_SENT e o
## HTTPRequest nunca vê a recusa: sem limite, o jogo aberto sem a API parava em "Procurando o mundo…" e nunca a ligava.
const PROBE_PATH := "/simulation/status"
const PROBE_TIMEOUT_S := 3.0
var probe_timeout_s := PROBE_TIMEOUT_S ## #530: as tentativas seguintes são mais curtas para a espera total caber em 10 s

var _channels: Array = []
var _calls: Array = [] ## #548: os DroppableRequest em andamento e os que esperam vaga, na ordem em que foram pedidos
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


func request(method: String, path: String, body: Variant = null, extra_headers: Dictionary = {}) -> Dictionary:
	var verbs := {"GET": HTTPClient.METHOD_GET, "POST": HTTPClient.METHOD_POST, "PUT": HTTPClient.METHOD_PUT, "DELETE": HTTPClient.METHOD_DELETE}
	var headers := build_headers(extra_headers)
	var payload := "" if body == null else JSON.stringify(body)
	var call = _waiting_twin(verbs[method], path, headers)
	if call == null:
		if closing:
			return {"status": 0, "body": null}
		call = DroppableRequest.new()
		call.setup(path, verbs[method], headers, payload)
		if method == "GET" and path == PROBE_PATH:
			call.timeout_s = probe_timeout_s
		_calls.append(call)
		call.finished.connect(_on_finished.bind(call))
		add_child(call)
		_pump()
	var done: Array = await call.finished
	if done[0] == 0:
		return {"status": 0, "body": null}
	var size := 0
	for piece in done[1]:
		size += piece.size()
	if size >= PROGRESS_MIN_BYTES:
		progress.emit(path, "reading", size, size)
	var started := Time.get_ticks_usec()
	var read_frame := Engine.get_process_frames()
	var read: Array = await _read(done[1], size)
	var in_frame := read_frame == Engine.get_process_frames()
	Cost.add("parse_http" if in_frame else "parse_http_wait", started, in_frame)
	return {"status": int(done[0]), "body": read[1], "text": read[0]}


## #548: a mesma leitura já espera vaga (ninguém a mandou ainda): quem pede de novo fica com a resposta dela. Um relógio que pede de
## segundo em segundo a um servidor lento tem no máximo uma leitura no ar e uma na fila, em vez de uma por segundo.
func _waiting_twin(verb: HTTPClient.Method, path: String, headers: PackedStringArray):
	if verb == HTTPClient.METHOD_GET:
		for call in _calls:
			if not call.running and call.verb == verb and call.path == path and call.headers == headers:
				return call
	return null


## Manda o que couber: primeiro os comandos e a sonda do relógio, depois as leituras, cada grupo na ordem em que foi pedido. A mesma
## leitura nunca corre duas vezes ao mesmo tempo.
func _pump() -> void:
	for urgent in [true, false]:
		for call in _calls.duplicate():
			if call.running or _is_urgent(call) != urgent:
				continue
			var running := _calls.filter(func(c) -> bool: return c.running)
			if running.size() >= MAX_RUNNING:
				return
			if call.verb == HTTPClient.METHOD_GET and running.any(func(c) -> bool: return c.verb == call.verb and c.path == call.path and c.headers == call.headers):
				continue
			if not urgent and running.filter(func(c) -> bool: return not _is_urgent(c)).size() >= MAX_READS:
				return
			call.start(base_url)


func _is_urgent(call) -> bool:
	return call.verb != HTTPClient.METHOD_GET or call.path == PROBE_PATH


func _on_finished(_status: int, _pieces: Array, call) -> void:
	_calls.erase(call)
	call.queue_free()
	if not closing:
		_pump()


## #575: caminhos (começo) que quem pede pode largar no meio (`drop_loose`). A conexão
## fecha na hora.
var loose_paths: Array = []


func _is_loose(path: String) -> bool:
	return loose_paths.any(func(start: String) -> bool: return path.begins_with(start))


## Larga os pedidos soltos em andamento: quem os esperava recebe status 0 na hora. Daqui em diante nenhum caminho é solto.
func drop_loose() -> void:
	for call in _calls.duplicate():
		if _is_loose(call.path):
			call.give_up()
	loose_paths = []


const THREAD_PARSE_BYTES := 120000 ## #249: corpo maior que isto (snapshot de cidade ou mundo) é lido fora do quadro


## #106: desiste dos pedidos em andamento de `path`: a conexão fecha na hora, o servidor para a conta, e quem esperava recebe status 0.
func cancel(path: String) -> void:
	for call in _calls.duplicate():
		if call.path == path:
			call.give_up()


## [texto, JSON] da resposta. Os grandes (snapshots: ~170 ms o mundo da cidade média no fio principal) são decodificados e lidos numa
## tarefa em segundo plano e o quadro segue (#548: o texto de 4 MB também saiu do quadro); o resultado é o mesmo de `JSON.parse_string`.
func _read(pieces: Array, size: int) -> Array:
	if size < THREAD_PARSE_BYTES or not is_inside_tree():
		return _decode(pieces)
	var box: Array = []
	var task := WorkerThreadPool.add_task(func() -> void: box.append_array(_decode(pieces)))
	_tasks.append(task)
	while _tasks.has(task) and not WorkerThreadPool.is_task_completed(task):
		await get_tree().process_frame
	if not _tasks.has(task):
		return ["", null] # #542: o transporte saiu (o jogo fechou) e já uniu a tarefa
	_tasks.erase(task)
	WorkerThreadPool.wait_for_task_completion(task)
	return box


static func _decode(pieces: Array) -> Array:
	var bytes := PackedByteArray()
	for piece in pieces:
		bytes.append_array(piece)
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


## #542: ao sair da árvore (fechar o jogo ou voltar ao menu), nada de rede fica vivo: cada pedido fecha a conexão na hora (#548), cada leitura em segundo plano termina e é unida, e cada WebSocket fecha avisando quem o guarda (`closed`), que solta a
## referência e o que esperava. Sem isto o Godot acusava objetos vazados e "resources still in use" ao sair.
func _exit_tree() -> void:
	closing = true
	for call in _calls:
		call.hush()
	_calls.clear()
	for task in _tasks:
		WorkerThreadPool.wait_for_task_completion(task)
	_tasks.clear()
	LateFree.join() # #536: e as solturas de retratos grandes em andamento
	CursorStream.join_reads() # e as leituras de retrato em segundo plano
	for channel in _channels.duplicate():
		channel.drop()
	_channels.clear()


func _process(_delta: float) -> void:
	for call in _calls:
		var got: int = call.got_bytes()
		if got >= PROGRESS_MIN_BYTES and got != call.announced:
			call.announced = got
			progress.emit(call.path, "receiving", got, call.total_bytes())
	for channel in _channels.duplicate():
		channel.poll()
		if channel._announced_close:
			_channels.erase(channel)
