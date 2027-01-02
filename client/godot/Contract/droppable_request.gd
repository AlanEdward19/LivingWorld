extends Node
## Um pedido HTTP que espera de graça e de que se pode desistir na hora (#106, #548). O `HTTPRequest` com `use_threads` gira sem dormir
## enquanto o servidor não responde: cada pedido à espera ocupava um núcleo inteiro, o servidor ficava sem vez e demorava mais, e o
## `cancel_request()` prendia o quadro até a resposta. Aqui nada bloqueia nem gira: a cada quadro lê tudo o que já chegou (não um pedaço
## só, #548), e desistir fecha a conexão, que é como o servidor sabe que pode parar.

signal finished(status: int, pieces: Array) ## status 0 = sem resposta (caiu, recusou, passou do prazo ou desistiram). O corpo vem nos
## pedaços que chegaram: juntar megabytes custa milissegundos, e quem recebe junta fora do quadro

const CHUNK_BYTES := 1 << 16
const FRAME_USEC := 1500 ## tempo de leitura por quadro, no máximo: o corpo grande não vira um quadro longo

var path := ""
var verb := HTTPClient.METHOD_GET
var headers := PackedStringArray()
var timeout_s := 0.0 ## 0 = sem prazo; conta desde o envio, não desde a fila
var running := false ## saiu da fila do transporte
var etag := "" ## #1597: a marca do conteúdo, se o servidor a mandou
var announced := 0 ## bytes que o transporte já anunciou (`progress`)
var _client := HTTPClient.new()
var _payload := ""
var _pieces: Array[PackedByteArray] = []
var _got := 0
var _sent := false
var _over := false
var _code := 0
var _length := -1
var _began := 0


func setup(p_path: String, p_verb: HTTPClient.Method, p_headers: PackedStringArray, payload: String) -> void:
	path = p_path
	verb = p_verb
	headers = p_headers
	_payload = payload
	process_mode = Node.PROCESS_MODE_ALWAYS


func _ready() -> void:
	set_process(running) # na fila não anda: entrar na árvore religaria o quadro


func start(base_url: String) -> void:
	running = true
	_began = Time.get_ticks_msec()
	_client.read_chunk_size = CHUNK_BYTES
	var secure := base_url.begins_with("https://")
	var place := base_url.trim_prefix("https://").trim_prefix("http://").trim_suffix("/")
	var colon := place.rfind(":")
	var port := int(place.substr(colon + 1)) if colon > 0 else -1
	_client.connect_to_host(place.left(colon) if colon > 0 else place, port, TLSOptions.client() if secure else null) # a falha aparece no estado
	set_process(true)


func give_up() -> void:
	_finish(0)


## Fecha sem avisar ninguém: o transporte está saindo da árvore.
func hush() -> void:
	_over = true
	_client.close()


func got_bytes() -> int:
	return _got


func total_bytes() -> int:
	return _length


func _process(_delta: float) -> void:
	if timeout_s > 0.0 and not _over and Time.get_ticks_msec() - _began > timeout_s * 1000.0:
		_finish(0)
	var before := -1
	while not _over and _client.get_status() != before: # anda o que der neste quadro: ligar e mandar não custam um quadro cada
		before = _client.get_status()
		_client.poll()
		_step()


func _step() -> void:
	match _client.get_status():
		HTTPClient.STATUS_RESOLVING, HTTPClient.STATUS_CONNECTING, HTTPClient.STATUS_REQUESTING:
			pass
		HTTPClient.STATUS_CONNECTED:
			if _sent: # resposta sem corpo
				_finish(_client.get_response_code())
			elif _client.request(verb, path, headers, _payload) != OK:
				_finish(0)
			_sent = true
		HTTPClient.STATUS_BODY:
			_read_body()
		_:
			_finish(0)


func _read_body() -> void:
	if _client.has_response(): # ler os cabeçalhos os gasta: só na primeira vez
		etag = _header("etag")
	_code = _client.get_response_code()
	_length = -1 if _client.is_response_chunked() else _client.get_response_body_length()
	var chunked := _client.is_response_chunked()
	var until := Time.get_ticks_usec() + FRAME_USEC
	while _client.get_status() == HTTPClient.STATUS_BODY and Time.get_ticks_usec() < until:
		var piece := _client.read_response_body_chunk()
		if piece.is_empty():
			break
		_pieces.append(piece)
		_got += piece.size() # sem `poll` aqui: com o corpo inteiro lido e a conexão já fechada, ele diria que caiu
	match _client.get_status():
		HTTPClient.STATUS_BODY:
			pass
		HTTPClient.STATUS_CONNECTED:
			_finish(_code)
		HTTPClient.STATUS_DISCONNECTED: # fechou: inteiro só se o tamanho bate (em pedaços, o fim viria antes de fechar)
			_finish(_code if not chunked and _got >= _length else 0)
		_:
			_finish(0)


func _header(name: String) -> String:
	for line in _client.get_response_headers():
		if line.to_lower().begins_with(name + ":"):
			return line.substr(name.length() + 1).strip_edges()
	return ""


func _finish(status: int) -> void:
	if _over:
		return
	_over = true
	set_process(false)
	_client.close()
	finished.emit(status, _pieces if status != 0 else [])
