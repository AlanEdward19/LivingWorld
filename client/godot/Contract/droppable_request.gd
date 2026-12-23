extends Node
## #106: um pedido HTTP de que se pode desistir na hora. O `HTTPRequest` em thread (#548) lê em modo bloqueante: `cancel_request()` prende o quadro
## até o servidor responder, e o que se quer é justamente não esperar por ele. Aqui nada bloqueia: a cada quadro lê tudo o que já chegou
## (não um pedaço só), e desistir fecha a conexão, que é como o servidor sabe que pode parar.

signal finished(status: int, body: PackedByteArray) ## status 0 = sem resposta (caiu, recusou ou desistiram)

const CHUNK_BYTES := 1 << 20
const FRAME_BYTES := 1 << 21 ## por quadro, no máximo: o corpo grande não vira um quadro longo

var path := ""
var _client := HTTPClient.new()
var _verb := HTTPClient.METHOD_GET
var _headers := PackedStringArray()
var _payload := ""
var _body := PackedByteArray()
var _sent := false
var _over := false


func start(base_url: String, p_path: String, verb: HTTPClient.Method, headers: PackedStringArray, payload: String) -> bool:
	path = p_path
	_verb = verb
	_headers = headers
	_payload = payload
	_client.read_chunk_size = CHUNK_BYTES
	var secure := base_url.begins_with("https://")
	var place := base_url.trim_prefix("https://").trim_prefix("http://").trim_suffix("/")
	var colon := place.rfind(":")
	var port := int(place.substr(colon + 1)) if colon > 0 else -1
	return _client.connect_to_host(place.left(colon) if colon > 0 else place, port, TLSOptions.client() if secure else null) == OK


func give_up() -> void:
	_finish(0)


func _process(_delta: float) -> void:
	if _over:
		return
	_client.poll()
	match _client.get_status():
		HTTPClient.STATUS_RESOLVING, HTTPClient.STATUS_CONNECTING, HTTPClient.STATUS_REQUESTING:
			pass
		HTTPClient.STATUS_CONNECTED:
			if _sent: # resposta sem corpo, ou corpo já lido
				_finish(_client.get_response_code())
			elif _client.request(_verb, path, _headers, _payload) != OK:
				_finish(0)
			_sent = true
		HTTPClient.STATUS_BODY:
			var most := _body.size() + FRAME_BYTES
			while _client.get_status() == HTTPClient.STATUS_BODY and _body.size() < most:
				var piece := _client.read_response_body_chunk()
				if piece.is_empty():
					break
				_body.append_array(piece)
				_client.poll()
			if _client.get_status() != HTTPClient.STATUS_BODY:
				_finish(_client.get_response_code() if _client.get_status() in [HTTPClient.STATUS_CONNECTED, HTTPClient.STATUS_DISCONNECTED] else 0)
		_:
			_finish(0)


func _finish(status: int) -> void:
	if _over:
		return
	_over = true
	_client.close()
	finished.emit(status, _body if status != 0 else PackedByteArray())
