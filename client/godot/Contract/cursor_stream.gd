extends RefCounted
## Assinatura de UM escopo visual (mundo, cidade ou interior): snapshot, deltas em ordem de
## `sequence`, `replay` em lacuna, reconexão com espera crescente. Cenas e UI só falam com esta
## classe; nenhum deles interpreta HTTP/WS. O cliente nunca palpita estado: lacuna => replay.

const LateFree := preload("res://Contract/late_free.gd")
const ShapeValidator := preload("res://Contract/shape_validator.gd")
const Cost := preload("res://Contract/frame_cost.gd")

signal snapshot_received(envelope: Dictionary)
signal delta_applied(envelope: Dictionary)
signal access_denied()
signal connection_changed(state: String, retry_in: float)
signal contract_error(errors: Array)
## #237: o servidor disse que o escopo não existe (404: cidade/prédio que sumiu ou id inválido). Não é snapshot, não é divergência de contrato.
signal scope_gone(kind: String, ref_id: String)
## #548: o snapshot deste escopo a caminho: "receiving" (bytes que já chegaram; `total` -1 sem Content-Length) e "reading" (lido fora do quadro).
signal progress(phase: String, bytes: int, total: int)

const BACKOFF_SECONDS: Array[float] = [1.0, 2.0, 4.0, 8.0]
const SHAPE_BY_SCOPE := {"World": "world-subscribe", "City": "city-subscribe", "Interior": "interior-subscribe"}
const DELTA_SHAPE_BY_SCOPE := {"World": "visual-delta", "City": "visual-delta", "Interior": "interior-delta"}

var transport
var scope_kind := ""
var ref_id := ""
var cursor: Dictionary = {}
var state := "idle" ## idle | online | offline | denied
## Espera injetável: os testes substituem por um registro sem relógio.
var sleeper: Callable = Callable()
var validate_shapes := true
## AD-189: no jogo, a conferência do delta contra o contrato custava ~0,9 ms por quadro com o mundo rodando; confere os
## primeiros deltas de cada assinatura e depois 1 a cada `delta_check_every` (os testes deixam 1: todo delta).
var delta_check_every := 1
const DELTA_CHECK_FIRST := 20
var _deltas_seen := 0

## #536: leitura do retrato fora do quadro, dada pelo dono do estado: `prepare.call(envelope)` (fio principal) devolve um Callable que roda
## numa tarefa em segundo plano; o resultado vai no envelope em `PREPARED_KEY` (o `WorldStore` o adota em vez de ler na hora).
var prepare: Callable = Callable()
const PREPARED_KEY := "_prepared"

var _channel
var _generation := 0
var _tree: SceneTree


func _init(p_transport, p_tree: SceneTree) -> void:
	transport = p_transport
	_tree = p_tree
	sleeper = _sleep # #542: método (Callable pelo id do objeto), não lambda: a lambda prendia o próprio stream e ele nunca era liberado
	if transport != null and transport.has_signal("progress"):
		transport.progress.connect(_on_transport_progress)


func _sleep(seconds: float) -> void:
	await _tree.create_timer(seconds).timeout


func _on_transport_progress(path: String, phase: String, bytes: int, total: int) -> void:
	if scope_kind != "" and path == "/visual/subscribe?" + _scope_query():
		progress.emit(phase, bytes, total)


## #563: pede já o snapshot de um escopo que vai ser assinado logo (a entrada: o mundo enquanto o catálogo e o relógio chegam; a
## cidade do corpo enquanto o mundo baixa e é desenhado). A próxima assinatura desse escopo usa esta resposta em vez de pedir de novo;
## resposta velha (> PREFETCH_TTL_MS) é descartada; a que falhou conta como a 1ª tentativa (aviso e espera de reconexão, como sempre). O canal abre na assinatura: a lacuna
## entre o snapshot e o canal é coberta pelo replay, como sempre.
func prefetch(kind: String, id: String = "") -> void:
	var query := _query_of(kind, id)
	var slot := {"done": false, "response": {}, "at": 0}
	_prefetched[query] = slot
	var response: Dictionary = await transport.request("GET", "/visual/subscribe?" + query)
	if transport.get("closing") != true and _needs_off_frame_check(response): # o jogo fechando: nada a conferir
		var started := Time.get_ticks_usec()
		response = response.duplicate() # a resposta pode ser compartilhada (o transporte dos testes): a marca fica só nesta
		response["shape_errors"] = await _shape_errors_off_frame(response.body, kind) # conferido já, enquanto o resto da entrada anda
		Cost.add("shape_snapshot_prefetch", started)
	slot.response = response
	slot.at = Time.get_ticks_msec()
	slot.done = true


## #575: o mesmo pedido feito por quem ainda não tem assinatura (o fundo do título lê o mundo do Continuar): devolve já o pedido em
## andamento; entregue a `adopt`, a primeira assinatura do jogo o usa e o retrato não é baixado duas vezes.
static func ask(from, kind: String, id: String = "") -> Dictionary:
	var slot := {"done": false, "response": {}, "at": 0}
	_fill(from, slot, _query_of(kind, id))
	return slot


static func _fill(from, slot: Dictionary, query: String) -> void:
	slot.response = await from.request("GET", "/visual/subscribe?" + query)
	slot.at = Time.get_ticks_msec()
	slot.done = true


func adopt(kind: String, id: String, slot: Dictionary) -> void:
	_prefetched[_query_of(kind, id)] = slot


const PREFETCH_TTL_MS := 15000
var _prefetched: Dictionary = {} ## consulta do escopo -> {done, response, at}


## A resposta pedida antes para o escopo de agora (esperando ela terminar), ou {} se não há (ou já venceu).
func _take_prefetched(generation: int) -> Dictionary:
	var slot = _prefetched.get(_scope_query())
	if slot == null:
		return {}
	_prefetched.erase(_scope_query())
	while not slot.done and generation == _generation:
		await _tree.process_frame
	if generation != _generation or Time.get_ticks_msec() - int(slot.at) > PREFETCH_TTL_MS:
		LateFree.drop(slot.response) # #536: o JSON que ninguém usou também é solto fora do fio principal
		return {}
	return slot.response


func subscribe(kind: String, id: String = "") -> void:
	close()
	scope_kind = kind
	ref_id = id
	cursor = {}
	_generation += 1
	await _connect(_generation)


func close() -> void:
	_generation += 1
	if _channel != null:
		_channel.close()
		_channel = null
	state = "idle"


func _scope_query() -> String:
	return _query_of(scope_kind, ref_id)


static func _query_of(kind: String, id: String) -> String:
	return "scope=%s&refId=%s&mode=Spectator" % [kind, id.uri_encode()]


func _set_state(new_state: String, retry_in: float = 0.0) -> void:
	state = new_state
	connection_changed.emit(new_state, retry_in)


## Obtém o snapshot (com espera crescente se o servidor estiver fora) e abre o canal.
func _connect(generation: int) -> void:
	var attempt := 0
	var early: Dictionary = await _take_prefetched(generation) # #563
	while generation == _generation:
		var response: Dictionary = early if not early.is_empty() else await transport.request("GET", "/visual/subscribe?" + _scope_query())
		early = {}
		if generation != _generation:
			return
		if response.status == 403:
			state = "denied"
			access_denied.emit()
			return
		if response.status == 404:
			state = "gone"
			scope_gone.emit(scope_kind, ref_id)
			return
		if response.status == 200 and response.body is Dictionary:
			var envelope: Dictionary = response.body
			var big := String(response.get("text", "")).length() >= THREAD_SHAPE_CHARS
			var ready: Array = await _read_off_frame(envelope, big, response.get("shape_errors")) # #563: o pedido antes já veio conferido
			if not ready[0] or generation != _generation:
				return
			var accepted := _accept_snapshot(envelope, ready[2], ready[1])
			envelope.erase(PREPARED_KEY) # o rascunho (um Object) fica no fio principal
			LateFree.drop(response) # #536: o JSON do retrato é solto fora do fio principal
			if not accepted:
				return
			_open_channel(generation)
			_set_state("online")
			return
		var delay: float = BACKOFF_SECONDS[min(attempt, BACKOFF_SECONDS.size() - 1)]
		attempt += 1
		_set_state("offline", delay)
		await sleeper.call(delay)


func _open_channel(generation: int) -> void:
	_channel = transport.open_channel("/visual/ws?" + _scope_query())
	_channel.skip_first_snapshot = true # o snapshot que o servidor manda ao abrir o canal repete o da assinatura
	# #542: métodos com `bind`, não lambdas: a lambda guardava o stream no sinal do canal que o próprio stream guarda (ciclo de
	# referência: ao sair, stream, canal e WebSocketPeer ficavam vivos e o Godot acusava "leaked" e "resources still in use")
	_channel.message.connect(_on_channel_message.bind(generation))
	_channel.closed.connect(_on_channel_closed.bind(generation))


func _on_channel_message(data: Variant, generation: int) -> void:
	_on_message(generation, data)


## `checked`: o contrato já foi conferido (fora do quadro, #548). `prepared`: o que o dono do estado já leu fora do quadro (#536).
func _accept_snapshot(envelope: Dictionary, checked := false, prepared: Variant = null) -> bool:
	if envelope.get("payload") == null:
		return false # #237: sem projeção não há snapshot (nunca vira "fora do contrato"): o canal segue com o que já tem
	if validate_shapes and not checked and not _shape_ok(envelope):
		return false
	_deltas_seen = 0 # snapshot novo: os primeiros deltas voltam a ser todos conferidos
	cursor = envelope.cursor
	if prepared != null:
		envelope[PREPARED_KEY] = prepared # depois da conferência: o contrato não vê a chave do cliente
	snapshot_received.emit(envelope)
	return true


## #536/#548: o que o retrato pede antes de entrar, feito numa tarefa em segundo plano (o quadro segue): (1) a conferência do retrato
## grande (`big`) contra o contrato (1,4–1,6 s no mundo da metrópole, 0,7 s na cidade, no fio principal); (2) a leitura do retrato
## (`prepare`, do dono do estado: no fio principal devolve o trabalho, que roda na tarefa). Só lê o envelope, que ninguém mexe até ele
## entrar. Devolve [cumpre o contrato, o que `prepare` leu (ou null), já conferido]; fora do contrato o erro já foi emitido.
## `early`: as divergências já achadas pelo `prefetch` (#563), ou null quando ele não conferiu.
func _read_off_frame(envelope: Dictionary, big: bool, early: Variant = null) -> Array:
	var has_payload: bool = envelope.get("payload") != null
	var pre_checked: bool = early is Array
	var checked: bool = validate_shapes and has_payload and (big or pre_checked)
	var shape = _snapshot_shape() if checked and not pre_checked else null
	var sample := _snapshot_sample()
	var job: Callable = prepare.call(envelope) if prepare.is_valid() and has_payload else Callable()
	if shape == null and not job.is_valid() and not pre_checked:
		return [true, null, checked]
	var started := Time.get_ticks_usec()
	var box: Array = [early if pre_checked else [], null]
	var work := func() -> void:
		if shape != null:
			box[0] = ShapeValidator.validate(envelope, shape, "$", sample)
		if job.is_valid():
			box[1] = job.call()
	if shape == null and not job.is_valid():
		pass # só o veredito do que o `prefetch` já conferiu
	elif _tree == null or (shape == null and Cost.unbounded_slices):
		work.call() # nos testes, a leitura do retrato sem conferência grande entra no mesmo quadro (como antes)
	else:
		await _joined_off_frame(work)
		if transport != null and transport.get("closing") == true:
			return [false, null, checked] # o jogo fechou no meio da leitura: o retrato não entra mais
	if not _shape_verdict(box[0], "snapshot_off_frame_wait", started): # tempo de parede da tarefa (não é custo do quadro)
		return [false, null, checked]
	return [true, box[1], checked]


## Roda `work` numa tarefa em segundo plano e espera, sem prender o quadro; a tarefa entra no recolhedor (abaixo), como toda leitura.
func _joined_off_frame(work: Callable) -> void:
	var task := WorkerThreadPool.add_task(work)
	_track(_tree, task)
	while _reads.has(task) and not WorkerThreadPool.is_task_completed(task):
		await _tree.process_frame
	if _reads.has(task): # senão já foi unida (o recolhedor ou a saída do transporte)
		_reads.erase(task)
		WorkerThreadPool.wait_for_task_completion(task)


## #536/#542: toda leitura em segundo plano é unida, mesmo se quem a esperava sumiu (o stream de um jogo que fechou no meio da leitura):
## um recolhedor estático une as que terminaram a cada quadro, e o transporte une as que restam ao sair da árvore. Tarefa nunca unida
## (com o trabalho preso nela) era solta depois de o Godot desligar a linguagem, e o processo caía ao sair.
static var _reads: Array[int] = []
static var _reaping := false


static func _track(tree: SceneTree, task: int) -> void:
	_reads.append(task)
	if not _reaping:
		_reaping = true
		tree.process_frame.connect(_reap)


static func _reap() -> void:
	for task in _reads.duplicate():
		if WorkerThreadPool.is_task_completed(task):
			_reads.erase(task)
			WorkerThreadPool.wait_for_task_completion(task)
	if _reads.is_empty():
		_reaping = false
		(Engine.get_main_loop() as SceneTree).process_frame.disconnect(_reap)


static func join_reads() -> void:
	for task in _reads:
		WorkerThreadPool.wait_for_task_completion(task)
	_reads.clear()


var _snapshot_checked: Dictionary = {} ## escopo -> já conferido (no jogo, a conferência do snapshot custava 20–60 ms num quadro: só o primeiro de cada escopo)


## O contrato do snapshot do escopo (o de agora, sem `kind`), ou null quando não há o que conferir.
func _snapshot_shape(kind: String = scope_kind) -> Variant:
	if delta_check_every > 1 and _snapshot_checked.has(kind):
		return null # #249: como nos deltas (AD-189), no jogo só se amostra; os testes seguem conferindo todos
	_snapshot_checked[kind] = true
	return ShapeValidator.load_shape(SHAPE_BY_SCOPE.get(kind, "")) # null: contratos só existem no repositório de desenvolvimento


func _needs_off_frame_check(response: Dictionary) -> bool:
	if not validate_shapes or int(response.get("status", 0)) != 200 or not (response.get("body") is Dictionary):
		return false
	return response.body.get("payload") != null and String(response.get("text", "")).length() >= THREAD_SHAPE_CHARS


func _shape_ok(envelope: Dictionary) -> bool:
	var shape = _snapshot_shape()
	if shape == null:
		return true
	var started := Time.get_ticks_usec()
	return _shape_verdict(ShapeValidator.validate(envelope, shape, "$", _snapshot_sample()), "shape_snapshot", started)


const THREAD_SHAPE_CHARS := 120000 ## #548: snapshot maior que isto (texto da resposta) é conferido fora do quadro


## #563: as divergências do snapshot pedido antes (conferido numa tarefa em segundo plano, unida pelo recolhedor como toda leitura),
## ou null quando não há o que conferir.
func _shape_errors_off_frame(envelope: Dictionary, kind: String) -> Variant:
	var shape = _snapshot_shape(kind)
	if shape == null:
		return null
	var errors: Array = []
	var sample := _snapshot_sample()
	var work := func() -> void: errors.append_array(ShapeValidator.validate(envelope, shape, "$", sample))
	if _tree == null:
		work.call()
	else:
		await _joined_off_frame(work)
	return errors


## #563: no jogo (que já amostra os deltas, AD-189) o snapshot é conferido por amostra de cada lista; nos testes, inteiro.
const SNAPSHOT_SAMPLE := 48


func _snapshot_sample() -> int:
	return SNAPSHOT_SAMPLE if delta_check_every > 1 else 0


func _shape_verdict(errors: Array, stage: String, started: int) -> bool:
	Cost.add(stage, started)
	if errors.is_empty():
		return true
	contract_error.emit(errors)
	return false


func _delta_shape_ok(envelope: Dictionary) -> bool:
	var shape = ShapeValidator.load_shape(DELTA_SHAPE_BY_SCOPE.get(scope_kind, ""))
	if shape == null:
		return true
	var started := Time.get_ticks_usec()
	var errors := ShapeValidator.validate(envelope, shape)
	Cost.add("shape", started)
	if errors.is_empty():
		return true
	contract_error.emit(errors)
	return false


func _on_message(generation: int, data: Variant) -> void:
	if generation != _generation or not (data is Dictionary):
		return
	if data.has("toCursor"):
		await _on_delta(generation, data)
	else:
		_accept_snapshot(data) # o servidor reenvia um snapshot ao aceitar o canal: reset autoritativo


func _on_delta(generation: int, envelope: Dictionary) -> void:
	_deltas_seen += 1
	var check := delta_check_every <= 1 or _deltas_seen <= DELTA_CHECK_FIRST or _deltas_seen % delta_check_every == 0
	if validate_shapes and check and not _delta_shape_ok(envelope):
		return # delta fora do contrato: descarta; a lacuna de sequência dispara o replay no próximo
	var from_seq: int = int(envelope.fromCursor.sequence)
	var to_seq: int = int(envelope.toCursor.sequence)
	var last: int = int(cursor.get("sequence", 0))
	if to_seq <= last:
		return # duplicata: já aplicada
	if from_seq != last:
		await _replay(generation) # lacuna: o delta recebido é descartado, o replay o traz de volta
		return
	cursor = envelope.toCursor
	var started := Time.get_ticks_usec()
	delta_applied.emit(envelope)
	Cost.add("apply", started)


func _replay(generation: int) -> void:
	var path := "/visual/replay?%s&sinceMs=%d&sinceSequence=%d" % [
		_scope_query(), int(cursor.get("atMs", 0)), int(cursor.get("sequence", 0))]
	var response: Dictionary = await transport.request("GET", path)
	if generation != _generation:
		return
	if response.status != 200 or not (response.body is Array):
		await _connect(generation) # replay indisponível: recomeça do snapshot
		return
	for envelope in response.body:
		if int(envelope.fromCursor.sequence) != int(cursor.get("sequence", 0)):
			await _connect(generation) # replay também com lacuna: snapshot novo
			return
		cursor = envelope.toCursor
		delta_applied.emit(envelope)


func _on_channel_closed(generation: int) -> void:
	if generation != _generation:
		return
	_channel = null
	if transport != null and transport.get("closing") == true:
		state = "idle" # #542: o transporte saiu (o jogo fechou ou voltou ao menu): sem reconexão
		return
	var attempt := 0
	while generation == _generation:
		var delay: float = BACKOFF_SECONDS[min(attempt, BACKOFF_SECONDS.size() - 1)]
		attempt += 1
		_set_state("offline", delay)
		await sleeper.call(delay)
		if generation != _generation:
			return
		var path := "/visual/replay?%s&sinceMs=%d&sinceSequence=%d" % [
			_scope_query(), int(cursor.get("atMs", 0)), int(cursor.get("sequence", 0))]
		var response: Dictionary = await transport.request("GET", path)
		if generation != _generation:
			return
		if response.status == 200 and response.body is Array:
			for envelope in response.body:
				if int(envelope.fromCursor.sequence) == int(cursor.get("sequence", 0)):
					cursor = envelope.toCursor
					delta_applied.emit(envelope)
			_open_channel(generation)
			_set_state("online")
			return
		if response.status == 403:
			state = "denied"
			access_denied.emit()
			return
