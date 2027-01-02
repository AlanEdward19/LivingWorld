extends RefCounted
## Assinatura de UM escopo visual (mundo, cidade ou interior): snapshot, deltas em ordem de
## `sequence`, `replay` em lacuna, reconexão com espera crescente. Cenas e UI só falam com esta
## classe; nenhum deles interpreta HTTP/WS. O cliente nunca palpita estado: lacuna => replay.
## Um canal e uma recuperação por vez (#679): ver `_recover`.

const LateFree := preload("res://Contract/late_free.gd")
const ShapeValidator := preload("res://Contract/shape_validator.gd")
const Cost := preload("res://Contract/frame_cost.gd")

signal snapshot_received(envelope: Dictionary)
signal delta_applied(envelope: Dictionary)
## #838: começa (true) e acaba (false) uma fatia de deltas aplicados juntos; os dois saem no mesmo quadro, sem espera no meio.
signal burst(on: bool)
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
## #1092: o mesmo para a atualização grande: `prepare_delta.call(payload)`, função estática que roda na tarefa em que o canal a lê.
var prepare_delta: Callable = Callable()
const CHECKED_KEY := "_shape_errors" ## as divergências da atualização já conferida fora do quadro

var _channel
var _generation := 0
var _recovering := false ## #679: há uma recuperação (replay ou snapshot) em curso; os deltas esperam em `_held`
var _fell := false ## #679: o canal caiu durante a recuperação: o que ela trouxe foi lido antes, então falta um snapshot
var _held: Array = [] ## deltas que chegaram durante a recuperação, na ordem; o mais velho sai quando passa de HELD_MAX
const HELD_MAX := 256 ## ~50 s de deltas (o servidor publica no máximo ~5 por segundo)
const CALM_MS := 10000 ## recuperação que começa antes disto do fim da anterior espera mais que ela (BACKOFF_SECONDS)
var _recovered_at := -CALM_MS
var _streak := 0 ## recuperações seguidas, sem CALM_MS de calma entre elas
var now_ms: Callable = Time.get_ticks_msec ## relógio injetável, como o `sleeper`
## #838: a recuperação aplica o que juntou em fatias, uma por quadro (252 deltas de uma vez prendiam o quadro por mais de 130 ms).
const SLICE_MS := 4.0
const DRAIN_MS := 2000 ## depois disto, se falta mais do que já entrou, um snapshot novo sai mais barato que alcançar delta a delta
var slice_full: Callable = _slice_full ## (deltas nesta fatia, começo em µs, ms da fatia) -> bool; injetável: os testes contam deltas, não tempo
var next_frame: Callable = _next_frame ## a espera entre fatias, injetável como o `sleeper`
var _drain_from := -1 ## ms em que esta recuperação passou da primeira fatia; -1 = ainda não precisou da segunda
var _drained := 0 ## deltas que esta recuperação já aplicou
var _sliced := 0 ## deltas na fatia deste quadro: o fim do replay e o começo da espera dividem a mesma
var _slice_from := 0
var _slice_ms := SLICE_MS
var _tree: SceneTree


func _init(p_transport, p_tree: SceneTree) -> void:
	transport = p_transport
	_tree = p_tree
	sleeper = _sleep # #542: método (Callable pelo id do objeto), não lambda: a lambda prendia o próprio stream e ele nunca era liberado
	if transport != null and transport.has_signal("progress"):
		transport.progress.connect(_on_transport_progress)


func _sleep(seconds: float) -> void:
	await _tree.create_timer(seconds).timeout


func _next_frame() -> void:
	await _tree.process_frame


func _slice_full(_applied: int, started_usec: int, slice_ms: float) -> bool:
	return not Cost.unbounded_slices and Time.get_ticks_usec() - started_usec >= slice_ms * 1000.0


func _on_transport_progress(path: String, phase: String, bytes: int, total: int) -> void:
	if scope_kind != "" and path == "/visual/subscribe?" + _scope_query():
		progress.emit(phase, bytes, total)


## #563: pede já o snapshot de um escopo que vai ser assinado logo (a entrada: o mundo enquanto o catálogo e o relógio chegam; a
## cidade do corpo enquanto o mundo baixa e é desenhado). A próxima assinatura desse escopo usa esta resposta em vez de pedir de novo;
## resposta velha (> PREFETCH_TTL_MS) é descartada; a que falhou conta como a 1ª tentativa (aviso e espera de reconexão, como sempre). O canal abre na assinatura: a lacuna
## entre o snapshot e o canal é coberta pelo replay, como sempre.
## #1371: `with` é o corpo com que se vai olhar (na entrada ele ainda não é o `viewer`): sem ele, viria o que ele não acha, e a resposta não serviria.
func prefetch(kind: String, id: String = "", with: int = -1) -> void:
	await _prefetch(_seen_by(_query_of(kind, id), with), kind)


## O viajante mantém no máximo uma resposta especulativa e um pedido em andamento.
## O mesmo escopo e o mesmo observador usam a resposta enquanto ainda está fresca.
func prefetch_travel(kind: String, id: String) -> void:
	var query := _seen_by(_query_of(kind, id), viewer)
	if _travel_busy or query == _scope_query():
		return
	var existing = _prefetched.get(query)
	if existing != null:
		var keep_ms := PREFETCH_TTL_MS if existing.response.get("status") == 200 else 1500
		if not existing.done or Time.get_ticks_msec() - int(existing.at) <= keep_ms:
			return
	var previous = _prefetched.get(_travel_query)
	if previous != null:
		_prefetched.erase(_travel_query)
		LateFree.drop(previous.response)
	_travel_query = query
	_travel_busy = true
	await _prefetch(query, kind, true)
	_travel_busy = false
	if _tree != null and _prefetched.has(query):
		_tree.create_timer(PREFETCH_TTL_MS / 1000.0).timeout.connect(_prune_travel.bind(query), Object.CONNECT_ONE_SHOT)


func _prune_travel(query: String) -> void:
	var slot = _prefetched.get(query)
	if slot != null and slot.get("travel", false) and slot.done and Time.get_ticks_msec() - int(slot.at) >= PREFETCH_TTL_MS:
		_prefetched.erase(query)
		LateFree.drop(slot.response)


var _travel_busy := false
var _travel_query := ""


func _prefetch(query: String, kind: String, travel := false) -> void:
	var slot := {"done": false, "response": {}, "at": 0, "travel": travel}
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
const RECENT_CITY_CHARS := 512_000
const RECENT_CITY_COUNT := 2
var _recent_cities: Dictionary = {} ## consulta com observador -> resposta e idade original


func _remember_city(response: Dictionary, at: int) -> void:
	if scope_kind != "City":
		return
	var query := _scope_query()
	var previous = _recent_cities.get(query)
	if previous != null and is_same(response, previous.response):
		return
	var chars := String(response.get("text", "")).length()
	if chars <= 0 or chars > RECENT_CITY_CHARS:
		return
	if previous != null:
		LateFree.drop(previous)
	elif _recent_cities.size() >= RECENT_CITY_COUNT:
		var oldest := query
		for key in _recent_cities:
			if oldest == query or int(_recent_cities[key].at) < int(_recent_cities[oldest].at):
				oldest = key
		LateFree.drop(_recent_cities[oldest])
		_recent_cities.erase(oldest)
	_recent_cities[query] = {"response": response, "at": at}
	if _tree != null:
		var keep := maxi(0, PREFETCH_TTL_MS - (Time.get_ticks_msec() - at))
		_tree.create_timer(keep / 1000.0).timeout.connect(_expire_recent_city.bind(query, at), Object.CONNECT_ONE_SHOT)


func _expire_recent_city(query: String, at: int) -> void:
	var entry = _recent_cities.get(query)
	if entry != null and int(entry.at) == at:
		LateFree.drop(entry)
		_recent_cities.erase(query)


func _recent_for(query: String) -> Dictionary:
	var entry = _recent_cities.get(query)
	if entry != null and Time.get_ticks_msec() - int(entry.at) <= PREFETCH_TTL_MS:
		return entry.response
	return {}


## A resposta pedida antes para o escopo de agora (esperando ela terminar), ou {} se não há (ou já venceu).
func _take_prefetched(generation: int) -> Dictionary:
	var slot = _prefetched.get(_scope_query())
	if slot == null:
		return _recent_for(_scope_query())
	_prefetched.erase(_scope_query())
	while not slot.done and generation == _generation:
		await _tree.process_frame
	if generation != _generation or Time.get_ticks_msec() - int(slot.at) > PREFETCH_TTL_MS or (slot.get("travel", false) and slot.response.get("status") != 200):
		LateFree.drop(slot.response) # #536: o JSON que ninguém usou também é solto fora do fio principal
		return {}
	var response: Dictionary = slot.response.duplicate()
	response["prefetched_at"] = slot.at
	return response


func subscribe(kind: String, id: String = "") -> void:
	close()
	if kind != scope_kind or id != ref_id:
		_streak = 0
		_recovered_at = now_ms.call() - CALM_MS
	scope_kind = kind
	ref_id = id
	cursor = {}
	_generation += 1
	await _connect(_generation, true)


func close() -> void:
	_generation += 1
	_close_channel()
	_recovering = false # a recuperação em curso vê a geração nova e desiste
	_fell = false
	_held.clear()
	state = "idle"


func _close_channel() -> void:
	if _channel != null:
		_channel.close()
		_channel = null


var viewer := -1 ## #1371: o corpo com que se olha, num mundo em que há lugar que nem todos acham (-1 = sem corpo, ou mundo sem isso)


func _scope_query() -> String:
	return _seen_by(_query_of(scope_kind, ref_id), viewer)


static func _seen_by(query: String, body: int) -> String:
	return query + ("&playerNpcId=%d" % body if body >= 0 else "")


static func _query_of(kind: String, id: String) -> String:
	return "scope=%s&refId=%s&mode=Spectator%s" % [kind, id.uri_encode(), "&map=rows" if kind == "World" else ""] # #1369: o chão em linhas, não célula a célula


func _set_state(new_state: String, retry_in: float = 0.0) -> void:
	state = new_state
	connection_changed.emit(new_state, retry_in)


## Obtém o snapshot (com espera crescente se o servidor estiver fora) e abre o canal, se não há um aberto (#679: na recuperação de uma
## lacuna o canal segue o mesmo; abrir outro deixava o velho vivo, com 32 MB de buffer e repetindo cada delta).
func _connect(generation: int, allow_prefetch: bool = false) -> void:
	var attempt := 0
	var early: Dictionary = {}
	if allow_prefetch:
		early = await _take_prefetched(generation) # #563
	while generation == _generation:
		var response: Dictionary = early if not early.is_empty() else await transport.request("GET", "/visual/subscribe?" + _scope_query())
		var received_at := int(response.get("prefetched_at", Time.get_ticks_msec()))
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
			_remember_city(response, received_at)
			if _channel == null:
				_open_channel(generation)
			_set_state("online")
			return
		var delay := _backoff(attempt)
		attempt += 1
		_set_state("offline", delay)
		await sleeper.call(delay)


static func _backoff(attempt: int) -> float:
	return BACKOFF_SECONDS[mini(attempt, BACKOFF_SECONDS.size() - 1)]


func _open_channel(generation: int) -> void:
	_channel = transport.open_channel("/visual/ws?" + _scope_query())
	_channel.skip_first_snapshot = true # o snapshot que o servidor manda ao abrir o canal repete o da assinatura
	# #542: métodos com `bind`, não lambdas: a lambda guardava o stream no sinal do canal que o próprio stream guarda (ciclo de
	# referência: ao sair, stream, canal e WebSocketPeer ficavam vivos e o Godot acusava "leaked" e "resources still in use")
	_channel.read_ahead = _read_delta.bind(DELTA_SHAPE_BY_SCOPE.get(scope_kind, "") if validate_shapes else "", prepare_delta)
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
## #798: espera ao menos um quadro. Com a máquina ocupada, a tarefa às vezes acabava antes da primeira pergunta, e o retrato entrava (e era
## desenhado) no próprio quadro da resposta: quem chama conta com ele num quadro depois.
func _joined_off_frame(work: Callable) -> void:
	var task := WorkerThreadPool.add_task(work)
	track(_tree, task)
	await _tree.process_frame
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
## #846: quantas tarefas já entraram no recolhedor. `_reads` só diz as que ainda correm: a que acaba depressa sai dela antes de alguém contar.
static var _tracked := 0


static func track(tree: SceneTree, task: int) -> void:
	_reads.append(task)
	_tracked += 1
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


## A leitura `task` acabou? Unida aqui se ninguém a uniu ainda; a que já foi unida conta como pronta.
static func finished(task: int) -> bool:
	if not _reads.has(task):
		return true
	if not WorkerThreadPool.is_task_completed(task):
		return false
	_reads.erase(task)
	WorkerThreadPool.wait_for_task_completion(task)
	return true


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


## #1092: numa tarefa em segundo plano: confere a atualização grande contra o contrato e deixa pronta a parte cara de aplicá-la. Estática e
## sem tocar no stream: ele pode ser solto no meio.
static func _read_delta(data: Variant, shape_name: String, prepare_payload: Callable) -> void:
	if not data is Dictionary or not data.has("toCursor"):
		return
	var shape = ShapeValidator.load_shape(shape_name) if shape_name != "" else null
	var errors: Array = ShapeValidator.validate(data, shape) if shape != null else []
	data[CHECKED_KEY] = errors
	if errors.is_empty() and prepare_payload.is_valid():
		prepare_payload.call(data.get("payload"))


func _delta_shape_ok(envelope: Dictionary) -> bool:
	if envelope.has(CHECKED_KEY):
		return _shape_verdict(envelope[CHECKED_KEY], "shape_delta_off_frame", Time.get_ticks_usec())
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
	if _recovering:
		_held.append(envelope)
		if _held.size() > HELD_MAX:
			_held.pop_front()
		return
	if _follows(envelope):
		_apply(envelope)
	elif int(envelope.toCursor.sequence) > _last_sequence(): # senão é duplicata: já aplicada
		_held.append(envelope)
		await _recover(generation, false)


func _last_sequence() -> int:
	return int(cursor.get("sequence", 0))


func _follows(envelope: Dictionary) -> bool:
	return int(envelope.fromCursor.sequence) == _last_sequence()


func _apply(envelope: Dictionary) -> void:
	cursor = envelope.toCursor
	var started := Time.get_ticks_usec()
	delta_applied.emit(envelope)
	Cost.add("apply", started)
	if envelope.has(CHECKED_KEY):
		LateFree.drop(envelope) # #1092: a atualização grande é solta fora do fio principal, como o retrato


## #679: o único caminho de volta depois de uma lacuna ou da queda do canal (`dropped`), um por vez. Antes cada delta com lacuna pedia o
## seu replay; os que respondiam depois do primeiro pareciam ter lacuna também, e cada um assinava de novo e abria outro canal, que por
## sua vez trazia mais lacunas: numa máquina lenta isso crescia até acabar a memória. Agora os deltas que chegam no meio esperam em
## `_held`; o replay traz o que faltou e, se ele não emenda com o que o cliente tem, entra um snapshot. Recuperação logo depois de outra
## espera 1, 2, 4 e 8 s, para um servidor lento ter folga; a primeira lacuna é resolvida na hora.
func _recover(generation: int, dropped: bool) -> void:
	_recovering = true
	_fell = false
	_drain_from = -1
	_drained = 0
	_streak = _streak + 1 if now_ms.call() - _recovered_at < CALM_MS else 0
	if dropped or _streak > 0:
		var delay := _backoff(_streak if dropped else _streak - 1)
		if dropped:
			_set_state("offline", delay)
		await sleeper.call(delay)
		if generation != _generation:
			return
	var fell_before := dropped or _fell # caiu durante a espera: o replay ainda não saiu, vale a regra da queda
	_fell = false
	_sliced = 0
	var whole: bool = await _replay(generation, fell_before)
	if generation != _generation:
		return
	whole = whole and await _drain(_held, generation, true)
	if generation != _generation:
		return
	while not whole or _fell: # no máximo duas voltas: caído, o canal só reabre quando o snapshot entra
		_fell = false # de agora em diante: o snapshot pedido abaixo é lido depois da queda
		await _connect(generation)
		if generation != _generation:
			return
		_sliced = 0
		if state == "denied" or state == "gone":
			_close_channel()
			_recovering = false
			_held.clear()
			return
		await _drain(_held, generation, false) # o que ainda não emenda sai: o próximo delta mostra a lacuna, já com espera
		if generation != _generation:
			return
		whole = true
	_held.clear()
	_recovering = false
	_recovered_at = now_ms.call()
	if _channel == null:
		_open_channel(generation)
	if state != "online":
		_set_state("online")


## Aplica em ordem os que continuam o cursor (os já aplicados não contam), tirando-os da frente da fila, uma fatia por quadro (#838); os
## que chegam no meio entram no fim de `_held`. Falso se um não emenda (ele fica na fila), se o escopo mudou, se o canal caiu entre duas
## fatias ou, com `may_give_up`, se a fila é grande demais para alcançar: nesses casos vale um snapshot.
func _drain(queue: Array, generation: int, may_give_up: bool) -> bool:
	while true:
		var whole := _apply_slice(queue, generation)
		if generation != _generation or not whole:
			return false
		if queue.is_empty():
			return true
		if _drain_from < 0:
			_drain_from = now_ms.call()
		elif may_give_up and now_ms.call() - _drain_from > DRAIN_MS and queue.size() > _drained:
			return false
		await next_frame.call()
		if generation != _generation or (may_give_up and _fell):
			return false
		_sliced = 0
	return true


## Uma fatia: ao menos um delta, até `slice_full` (4 ms, ou o que as outras etapas deixaram do quadro). Falso se um não emenda.
func _apply_slice(queue: Array, generation: int) -> bool:
	if _sliced == 0:
		_slice_from = Time.get_ticks_usec()
		_slice_ms = Cost.slice_ms(SLICE_MS)
	var whole := true
	burst.emit(true)
	while not queue.is_empty() and generation == _generation and not (_sliced > 0 and slice_full.call(_sliced, _slice_from, _slice_ms)):
		var envelope: Dictionary = queue[0]
		if int(envelope.toCursor.sequence) > _last_sequence():
			if not _follows(envelope):
				whole = false
				break
			queue.pop_front()
			_sliced += 1
			_drained += 1
			_apply(envelope)
		else:
			queue.pop_front()
	burst.emit(false)
	return whole


## Pede o que falta desde o cursor; verdadeiro se veio emendado. Depois de uma queda, um replay vazio não prova nada: sem assinante o
## servidor não publica (e, reiniciado, conta do zero), e quem saiu da cidade nesse meio-tempo ficaria parado na tela.
func _replay(generation: int, dropped: bool) -> bool:
	var path := "/visual/replay?%s&sinceMs=%d&sinceSequence=%d" % [_scope_query(), int(cursor.get("atMs", 0)), _last_sequence()]
	var response: Dictionary = await transport.request("GET", path)
	if generation != _generation or response.status != 200 or not (response.body is Array) or (dropped and response.body.is_empty()):
		return false
	if _channel == null: # depois de uma queda: o que for publicado enquanto as fatias entram já espera em `_held`
		_open_channel(generation)
	return await _drain(response.body.duplicate(), generation, true)


func _on_channel_closed(generation: int) -> void:
	if generation != _generation:
		return
	_channel = null
	if transport != null and transport.get("closing") == true:
		state = "idle" # #542: o transporte saiu (o jogo fechou ou voltou ao menu): sem reconexão
		return
	if _recovering:
		_fell = true # a recuperação em curso pede um snapshot e abre o canal: sem assinante o servidor não publicou, e nada mostraria a falta
	else:
		await _recover(generation, true)
