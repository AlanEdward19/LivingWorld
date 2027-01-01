extends Node
## Raiz do jogo: abre o menu principal; ao ter um mundo, entra na simulação (App); o menu de pausa (Esc) ou F10 volta.
## `--steps` (capturas e demos de desenvolvimento) pula o menu e vai direto ao mundo; `--steps "menu;…"` fotografa o menu.
## Se o próprio cliente ligou a API (LocalServer), desliga ao sair; nunca mexe em processo que não criou.
## #546: a partida até o menu só lê o menu. Os scripts do jogo (`app.gd`, ~1 s de compilação) são lidos em segundo plano depois de o
## título estar na tela, e os roteiros de desenvolvimento só quando há `--steps`: nenhum `preload` daqui pode puxá-los (há teste).
## #587: com `--steps` as preferências e o progresso ficam numa pasta isolada (`Contract/user_dir.gd`), nunca no `user://` do jogador.

const MainMenu := preload("res://Scenes/main_menu.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const HttpTransport := preload("res://Contract/http_transport.gd")
const LocalServer := preload("res://Contract/local_server.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const UiSounds := preload("res://Scenes/menu/ui_sounds.gd")
const UserDir := preload("res://Contract/user_dir.gd")
const StepArgs := preload("res://Scenes/dev/step_args.gd")
const WarmReader := preload("res://Scenes/menu/warm_reader.gd")
const Intro := preload("res://Scenes/intro/intro.gd")

const Lang := preload("res://lang/lang.gd")

const APP := "res://Scenes/app.gd"
const TITLE_FRAMES := 2 ## quadros até o título estar desenhado
const MENU_STEPS := "res://Scenes/menu/menu_steps.gd"

signal _quit_ready()

const CROSS_WAIT_MS := 30000 ## #695: a passagem abre depois disto mesmo que o mundo de lá não termine de ser desenhado
const LAND_AT := 0.5 ## #1167: quanto do mundo ainda falta aparecer quando quem chegou cai
const HIDE_MS := 700 ## #1093: se a parte dos scripts em leitura passar disto ao fechar, a janela é minimizada enquanto ela acaba
const QUIT_GRACE := 2.0 ## no máximo isto à espera do servidor ao fechar a janela

var menu
var app
var quit_fn: Callable
var intro_wanted: Callable = Intro.wanted ## os testes trocam
var quit_grace := QUIT_GRACE
var app_reading: Callable = func() -> bool: return WarmReader.pending(APP) ## os testes trocam
var _entering := false
var _app_gd: GDScript ## #546: os scripts do jogo, lidos depois do título
var local_server = LocalServer.new()
var settings
var _transport
var _released := false
var _quitting := false
var prefs_applied := false ## #574: as preferências locais valem nesta sessão (fora das medidas e capturas `--steps`)


func _ready() -> void:
	get_tree().auto_accept_quit = false # fechar a janela passa por quit_gracefully
	if not quit_fn.is_valid():
		quit_fn = get_tree().quit
	_transport = HttpTransport.new()
	add_child(_transport)
	add_child(UiSounds.new()) # sons de interface do menu e da pausa (gerados por código; volume das Opções)
	settings = GameSettings.load_from()
	var steps := StepArgs.parse(OS.get_cmdline_user_args())
	Lang.start(settings, not steps.is_empty()) # #1373
	if not steps.is_empty():
		print("user-dir: ", UserDir.dir()) # #587: onde esta execução guarda as preferências (nunca a pasta do jogador)
	if not steps.is_empty() and String(steps[0]) == "menu":
		_show_menu()
		load(MENU_STEPS).run(self, steps)
		return
	if not steps.is_empty():
		_play() # medidas e capturas do jogo: sem preferências locais (vsync, escala) para não mudar o número
		return
	settings.apply(get_tree())
	prefs_applied = true
	_show_menu()
	preload("res://lang/pick.gd").first(self, settings) # #1373: na primeira abertura, por cima do título
	if intro_wanted.call(): # #1374: por cima do menu, que continua se montando
		add_child(Intro.new())


func _show_menu() -> void:
	preload("res://Scenes/pad_menus.gd").set_on(true) # #1308: A confirma e B volta
	if app != null:
		await app.release_observation()
		app.queue_free()
		app = null
	menu = MainMenu.new()
	menu.api = ApiClient.new(_transport)
	menu.local_server = local_server
	menu.settings = settings
	menu.world_ready.connect(_play)
	menu.quit_requested.connect(quit_gracefully)
	add_child(menu)
	if prefs_applied:
		settings.apply_shadows(get_viewport()) # #574: o sol do fundo do título no nível de sombras escolhido
	menu.refresh_server()
	_warm_app()


## #546: com o título na tela, lê os scripts do jogo em segundo plano: entrar no mundo não espera por eles.
func _warm_app() -> void:
	if _app_gd != null:
		return
	var opened = menu
	for _i in TITLE_FRAMES:
		await get_tree().process_frame
	if is_instance_valid(opened) and not _quitting:
		WarmReader.want(WarmReader.GAME)


## Os scripts do jogo, guardados até o fim da sessão (voltar ao mundo não os lê de novo). Se o jogador entra antes de a leitura em
## segundo plano acabar, espera só o que falta.
func _app_script() -> GDScript:
	if _app_gd == null:
		_app_gd = load(APP)
	return _app_gd


## Quem escolhe o mundo antes de a leitura em segundo plano acabar (~2 s) espera com "Entrando no mundo" na tela, viva: buscar o script
## na hora prendia o quadro, e a tela ficava no título até a leitura acabar.
func _wait_app() -> void:
	while _app_gd == null and not _quitting and is_instance_valid(menu) and app_reading.call():
		await get_tree().process_frame


## #695: quem atravessou chega a outro universo: o App de cá sai e o de lá é montado, tudo sob a passagem (que não é filha de nenhum dos
## dois). O corpo não é solto: o servidor já pôs o jogador no que chegou.
func _cross(arrival: Dictionary) -> void:
	var old = app
	app = null
	if old.observer != null:
		await old.observer.clear()
	arrival.passage.stage = "desmontar"
	await load("res://Scenes/multiverse/dismantle.gd").run(old)
	arrival.passage.stage = "montar"
	_open_app({"arrival": arrival, "resume_body": int(arrival.npcId) >= 0, "date_known": bool(arrival.get("dateKnown", true))})
	var until := Time.get_ticks_msec() + CROSS_WAIT_MS
	while app != null and not app.on_stage() and Time.get_ticks_msec() < until:
		await get_tree().process_frame
	if bool(arrival.get("landed", false)): # #1167: o corpo cai quando o lugar começa a aparecer
		arrival.passage.remake()
		while arrival.passage.undone > LAND_AT:
			await get_tree().process_frame
		if app != null:
			app.multiverse.land(int(arrival.get("speed", 0)))
		while arrival.passage.undone > 0.0:
			await get_tree().process_frame
	else:
		await arrival.passage.remake()
	if app != null:
		app.toasts.push(String(arrival.text))


func _play() -> void:
	if _entering:
		return
	# antes da espera: o menu apaga estas marcas assim que o pedido de entrar volta
	var continued: bool = menu != null and menu.is_continue() # #273: Continuar devolve o corpo da última sessão
	var quick: bool = menu != null and menu.is_quick_start() # #256: o início rápido já entra no corpo de uma pessoa da casa
	var quick_npc: int = menu.quick_npc() if menu != null else -1 # #1435
	var fresh: bool = menu != null and menu.is_fresh_world() and not quick and not continued # #537: Criar mundo abre na vila
	if menu != null and app_reading.call():
		_entering = true
		await _wait_app()
		_entering = false
		if _quitting or menu == null:
			return
	var early_world: Dictionary = menu.take_world_picture() if menu != null else {} # #575: o retrato que o título já pediu
	if menu != null:
		menu.queue_free()
		menu = null
	_open_app({"quick_start": quick, "quick_npc": quick_npc, "resume_body": continued, "fresh_world": fresh, "early_world": early_world})


func _open_app(entry: Dictionary) -> void:
	Lang.fetch_packs(ApiClient.new(_transport)) # #1373: os textos que os pacotes trazem
	app = _app_script().new()
	app.settings = settings
	for key in entry:
		app.set(key, entry[key])
	app.crossed.connect(_cross)
	app.menu_requested.connect(_show_menu)
	app.quit_requested.connect(quit_gracefully)
	if prefs_applied: # #574: o sol do mundo nasce durante a montagem da cena; recebe o nível de sombras escolhido ao entrar
		app.child_entered_tree.connect(func(node: Node): if node is DirectionalLight3D: settings.apply_light(node))
	add_child(app)


## #587: a pasta descartável de uma execução `--steps` não sobra no temporário.
func _exit_tree() -> void:
	WarmReader.finish()
	Lang.dump_misses()
	UserDir.discard()


func _notification(what: int) -> void:
	if what == NOTIFICATION_WM_CLOSE_REQUEST:
		quit_gracefully()


## Fechar a janela do jogo retira a fonte de observação e encerra a conversa aberta, como voltar ao menu; depois
## desliga a API se foi este cliente que a ligou.
func quit_gracefully() -> void:
	if _quitting:
		return
	_quitting = true
	WarmReader.cancel()
	if app != null:
		_released = false
		_release_app()
		if not _released:
			get_tree().create_timer(quit_grace).timeout.connect(func(): _quit_ready.emit())
			await _quit_ready
	var asked := Time.get_ticks_msec()
	var hidden := false
	while WarmReader.busy() and Time.get_ticks_msec() - asked < WarmReader.GRACE_MS: # #1093: sair no meio de um script escreve erros
		if not hidden and Time.get_ticks_msec() - asked > HIDE_MS:
			hidden = true
			DisplayServer.window_set_mode(DisplayServer.WINDOW_MODE_MINIMIZED)
		await get_tree().process_frame
	local_server.stop()
	quit_fn.call()


func _release_app() -> void:
	await app.release_observation()
	_released = true
	_quit_ready.emit()
