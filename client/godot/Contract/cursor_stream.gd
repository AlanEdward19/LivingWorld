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
	return "scope=%s&refId=%s&mode=Spectator" % [scope_kind, ref_id.uri_encode()]


func _set_state(new_state: String, retry_in: float = 0.0) -> void:
	state = new_state
	connection_changed.emit(new_state, retry_in)


## Obtém o snapshot (com espera crescente se o servidor estiver fora) e abre o canal.
func _connect(generation: int) -> void:
	var attempt := 0
	while generation == _generation:
		var response: Dictionary = await transport.request("GET", "/visual/subscribe?" + _scope_query())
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
			var ready: Array = await _read_off_frame(envelope, big)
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
func _read_off_frame(envelope: Dictionary, big: bool) -> Array:
	var has_payload: bool = envelope.get("payload") != null
	var checked: bool = validate_shapes and has_payload and big
	var shape = _snapshot_shape() if checked else null
	var job: Callable = prepare.call(envelope) if prepare.is_valid() and has_payload else Callable()
	if shape == null and not job.is_valid():
		return [true, null, checked]
	var started := Time.get_ticks_usec()
	var box: Array = [[], null]
	var work := func() -> void:
		if shape != null:
			box[0] = ShapeValidator.validate(envelope, shape)
		if job.is_valid():
			box[1] = job.call()
	if _tree == null or (shape == null and Cost.unbounded_slices):
		work.call() # nos testes, a leitura do retrato sem conferência grande entra no mesmo quadro (como antes)
	else:
		var task := WorkerThreadPool.add_task(work)
		_track(_tree, task)
		while _reads.has(task) and not WorkerThreadPool.is_task_completed(task):
			await _tree.process_frame
		if _reads.has(task): # senão já foi unida (o recolhedor ou a saída do transporte)
			_reads.erase(task)
			WorkerThreadPool.wait_for_task_completion(task)
		if transport != null and transport.get("closing") == true:
			return [false, null, checked] # o jogo fechou no meio da leitura: o retrato não entra mais
	if not _shape_verdict(box[0], "snapshot_off_frame_wait", started): # tempo de parede da tarefa (não é custo do quadro)
		return [false, null, checked]
	return [true, box[1], checked]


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


## O contrato do snapshot deste escopo, ou null quando não há o que conferir.
func _snapshot_shape() -> Variant:
	if delta_check_every > 1 and _snapshot_checked.has(scope_kind):
		return null # #249: como nos deltas (AD-189), no jogo só se amostra; os testes seguem conferindo todos
	_snapshot_checked[scope_kind] = true
	return ShapeValidator.load_shape(SHAPE_BY_SCOPE.get(scope_kind, "")) # null: contratos só existem no repositório de desenvolvimento


func _shape_ok(envelope: Dictionary) -> bool:
	var shape = _snapshot_shape()
	if shape == null:
		return true
	var started := Time.get_ticks_usec()
	return _shape_verdict(ShapeValidator.validate(envelope, shape), "shape_snapshot", started)


const THREAD_SHAPE_CHARS := 120000 ## #548: snapshot maior que isto (texto da resposta) é conferido fora do quadro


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
