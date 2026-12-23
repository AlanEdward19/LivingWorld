extends RefCounted
## #546, #1093: os scripts grandes, lidos num fio próprio com o título na tela, em partes. O motor não cancela uma leitura em curso: quem fechava
## o jogo no meio dela escrevia dezenas de erros de script. Aqui, fechar descarta as partes que faltam e espera só a que está sendo lida.

## Cada parte lê o que as anteriores ainda não leram: até ~0,3 s, e ~0,5 s a última. A ordem é só para fatiar: quem tirar ou renomear um
## destes tira ou renomeia aqui (há teste).
const STAGE := ["res://Scenes/render/ground_renderer.gd", "res://Scenes/render/building_renderer.gd", "res://Scenes/npc_actor.gd",
	"res://Scenes/menu/menu_stage.gd"]
const GAME := ["res://Scenes/interior_stage.gd", "res://Scenes/player_hud.gd", "res://Scenes/power/power_wire.gd", "res://Scenes/cosmos/cosmos_host.gd",
	"res://Scenes/cosmos/cosmos_gate.gd", "res://Scenes/multiverse/multiverse_gate.gd", "res://Scenes/inspector.gd", "res://Scenes/character_creator.gd",
	"res://Scenes/dev/reel_steps.gd", "res://Scenes/camera_rig.gd", "res://Contract/world_reader.gd", "res://Scenes/buy_mode.gd",
	"res://Scenes/family_builder.gd", "res://Scenes/pause_menu.gd", "res://Contract/http_transport.gd", "res://Scenes/brain_panel.gd",
	"res://Scenes/feedback.gd", "res://Scenes/conversation_window.gd", "res://Scenes/app_ui.gd", "res://Scenes/app.gd", "res://Scenes/world_touchup.gd"]

## O máximo que fechar espera pela parte em curso. Ela leva até ~0,5 s; o resto é para a máquina muito carregada, onde sair antes traria os erros.
const GRACE_MS := 10000

static var read: Callable = func(path: String) -> Resource: return load(path) ## os testes trocam
static var _lock := Mutex.new()
static var _thread: Thread
static var _running := false
static var _queue: Array = []
static var _dropped := {} ## as partes que o fechamento tirou da fila: quem as espera segue esperando, e não as lê na hora de sair
static var _closing := false ## o jogo vai fechar: nada novo entra na fila
static var _now := "" ## a parte em leitura
static var _kept := {} ## caminho → o que foi lido (sem isto o motor o solta antes de alguém usar)


## Põe as partes na fila (as já lidas não voltam) e liga o fio. O fundo do título espera o jogo, que entra antes: na frente, ele aparecia ~2 s
## mais cedo e o jogo ficava pronto ~1 s mais tarde (o 3D disputa a máquina), com a imagem parada já no lugar dele.
static func want(paths: Array) -> void:
	_lock.lock()
	for path in paths:
		if _closing: # o retrato do mundo chegou depois do pedido de sair
			if not _kept.has(path) and path != _now:
				_dropped[path] = true
			continue
		_dropped.erase(path)
		if not _kept.has(path) and path != _now and not path in _queue:
			_queue.append(path)
	var start := not _running and not _queue.is_empty()
	_running = _running or start
	_lock.unlock()
	if start:
		if _thread != null:
			_thread.wait_to_finish() # o anterior já esvaziou a fila dele
		_thread = Thread.new()
		_thread.start(_run)


static func _run() -> void:
	while true:
		_lock.lock()
		_now = "" if _queue.is_empty() else String(_queue.pop_front())
		_running = _now != ""
		var path := _now
		_lock.unlock()
		if path == "":
			return
		var got: Resource = read.call(path)
		_lock.lock()
		_kept[path] = got
		_lock.unlock()


## Ainda falta ler `path`?
static func pending(path: String) -> bool:
	_lock.lock()
	var waits: bool = _now == path or path in _queue or _dropped.has(path)
	_lock.unlock()
	return waits


static func busy() -> bool:
	_lock.lock()
	var on := _running
	_lock.unlock()
	return on


## O jogo vai fechar: nenhuma parte nova começa. A que está em curso acaba sozinha (`busy`).
static func cancel() -> void:
	_lock.lock()
	_closing = true
	for path in _queue:
		_dropped[path] = true
	_queue.clear()
	_lock.unlock()


## A rede de quem sai sem passar por `quit_gracefully` (o `quit` dos roteiros): espera a parte em curso, no máximo `limit_ms`.
## Depois dela a fila aceita de novo (os testes abrem vários jogos no mesmo processo).
static func finish(limit_ms := GRACE_MS) -> void:
	cancel()
	var until := Time.get_ticks_msec() + limit_ms
	while busy() and Time.get_ticks_msec() < until:
		OS.delay_msec(5)
	if _thread != null and not busy():
		_thread.wait_to_finish()
		_thread = null
	_lock.lock()
	_closing = false
	_lock.unlock()
