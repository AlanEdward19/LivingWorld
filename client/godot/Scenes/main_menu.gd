extends Control
## Menu principal estilo videogame: título sobre um mundo girando, Continuar (só com mundo para voltar), Novo mundo
## em passos, Meus mundos, Opções e Sair. Sem servidor, explica o que fazer ou liga o mundo sozinho (LocalServer).
## Cada tela mora no seu arquivo (Scenes/menu/); aqui só a troca entre elas. Só fala com a API pelo ApiClient.

signal world_ready() ## há um mundo no servidor para jogar (continuado, aberto ou recém-criado)
signal quit_requested()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const UiTheme := preload("res://Scenes/ui_theme.gd")
const LateFree := preload("res://Contract/late_free.gd")
const CursorStream := preload("res://Contract/cursor_stream.gd")
const Backdrop := preload("res://Scenes/menu/menu_backdrop.gd")
const TitleScreen := preload("res://Scenes/menu/title_screen.gd")
const OfflineScreen := preload("res://Scenes/menu/offline_screen.gd")
const Wizard := preload("res://Scenes/menu/new_world_wizard.gd")
const CareerScreen := preload("res://Scenes/menu/career_screen.gd")
const LoadingScreen := preload("res://Scenes/menu/loading_screen.gd")
const OptionsScreen := preload("res://Scenes/menu/options_screen.gd")
const AccountScreen := preload("res://Scenes/menu/claude_account_screen.gd")
const SavedWorldsMenu := preload("res://Scenes/saved_worlds_menu.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const LocalServer := preload("res://Contract/local_server.gd")
const WORLD_TOUCHUP := "res://Scenes/world_touchup.gd" ## #546: o editor de retoques e o de famílias (~0,2 s) são lidos depois do título
const FAMILY_BUILDER := "res://Scenes/family_builder.gd" ## na tela (`menu/warm_reader.gd`) ou ao abrir
const WorldEditor := preload("res://Scenes/world_editor.gd")

const START_TIMEOUT := 90 ## segundos esperando o mundo ligado pelo próprio cliente

var api
var local_server ## LocalServer do Boot (vive além do menu); nulo = o cliente nunca liga a API
var settings
var server_online := false
## O token de admin da sessão (LW_ADMIN_TOKEN, posto pelo lançador) deixa pedir o mundo já rodando ao criar ou abrir.
## #237: lido na hora de usar (o token entra no ambiente DEPOIS do menu existir quando o próprio cliente liga a API ou lê o api.state);
## ler uma vez só, ao criar o menu, deixava todo mundo aberto pausado.
var can_run_clock: bool:
	get:
		return bool(_run_override) if _run_override != null else OS.get_environment("LW_ADMIN_TOKEN") != ""
	set(value):
		_run_override = value
var _run_override: Variant = null ## atribuído (testes, quem decide): vale o valor; senão, o ambiente na hora
var backdrop: Node3D
var title: Control
var offline: Control
var wizard: Control
var career: Control ## #1435: Modo carreira
var loading: Control
var options: Control
var account: Control ## #329: "Conta Claude"
var saved_worlds_screen: Control
var touchup
var family_builder
var current: Control


func _ready() -> void:
	theme = UiTheme.build()
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	if settings == null:
		settings = GameSettings.load_from()
	backdrop = Backdrop.new()
	backdrop.settings = settings
	add_child(backdrop)
	var shade := TextureRect.new() # escurece as bordas para o texto ler bem sobre o mundo girando
	var gradient := Gradient.new()
	gradient.set_color(0, Color(0.03, 0.05, 0.1, 0.1))
	gradient.set_color(1, Color(0.03, 0.05, 0.1, 0.42))
	var texture := GradientTexture2D.new()
	texture.gradient = gradient
	texture.fill = GradientTexture2D.FILL_RADIAL
	texture.fill_from = Vector2(0.5, 0.45)
	texture.fill_to = Vector2(1.1, 1.1)
	shade.texture = texture
	shade.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	shade.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	shade.mouse_filter = Control.MOUSE_FILTER_IGNORE
	add_child(shade)
	title = TitleScreen.new()
	add_child(title)
	title.continue_pressed.connect(_on_continue)
	title.new_world_pressed.connect(show_new_world)
	title.my_worlds_pressed.connect(show_saved_worlds)
	title.options_pressed.connect(show_options)
	title.account_pressed.connect(show_account)
	title.career_pressed.connect(show_career)
	title.quit_pressed.connect(func(): quit_requested.emit())
	offline = OfflineScreen.new()
	add_child(offline)
	offline.retry_pressed.connect(refresh_server)
	offline.auto_retry.connect(refresh_server.bind(true))
	offline.start_pressed.connect(start_local_server)
	offline.quit_pressed.connect(func(): quit_requested.emit())
	wizard = Wizard.new()
	add_child(wizard)
	wizard.cancelled.connect(show_title)
	wizard.creating.connect(func(): _show_loading("Criando " + wizard.world_name.strip_edges(), 1))
	wizard.creation_progress.connect(func(index: int, count: int, text: String): loading.set_progress(index, count, text))
	wizard.create_failed.connect(_on_create_failed)
	wizard.created.connect(_on_created)
	wizard.map_previewed.connect(func(body: Dictionary): backdrop.show_map(body, wizard.wardrobe))
	wizard.family_requested.connect(show_family_builder)
	wizard.plan_requested.connect(show_plan_editor)
	wizard.powers_requested.connect(show_power_editor)
	career = CareerScreen.new()
	career.saved_of = saved_world_of
	add_child(career)
	career.cancelled.connect(show_title)
	career.play_pressed.connect(quick_start)
	loading = LoadingScreen.new()
	add_child(loading)
	options = OptionsScreen.new()
	options.settings = settings
	add_child(options)
	options.closed.connect(show_title)
	account = AccountScreen.new()
	add_child(account)
	account.closed.connect(show_title)
	for screen in [title, offline, wizard, career, loading, options, account]:
		screen.visible = false
	_switch(title)


var _quick_start := false ## a criação em andamento veio do Modo carreira (#252), não do assistente
var _resuming := false ## o início rápido abre um mundo salvo, não um recém-criado
var _quick_busy := false ## #539: um início rápido está a caminho do servidor (outro clique não cria outro mundo)


## #256: o mundo que se abre agora veio de um início rápido (o jogo entra no corpo de uma pessoa da casa).
func is_quick_start() -> bool:
	return _quick_start


## #1435: em quem o Modo carreira entra; -1: a primeira pessoa da casa (mundo retomado, servidor que não diz).
func quick_npc() -> int:
	return wizard.start_npc if _quick_start and wizard != null and wizard.busy == false and not _resuming else -1


## #252: um período jogado direto (Modo carreira): cria o mundo com o cenário do servidor e já entra nele, no corpo da pessoa.
## #539 (AD-390): RETOMA o mundo salvo desse período (o do jogador jogado por último) em vez de criar outro a cada clique; `fresh`
## ("Começar do zero") cria outro, com nome numerado. Enquanto o pedido está no servidor outra chamada não faz nada.
func quick_start(period_id: String, fresh := false, life := "") -> void:
	if _quick_busy:
		return
	_quick_busy = true
	career.set_busy(true)
	career.say("")
	_wizard_api()
	var saved: Array = []
	var list: Dictionary = await api.saved_worlds()
	if list.ok and list.body is Array:
		saved = list.body
	var display := ""
	var response: Dictionary = await api.periods()
	for item in response.body if response.ok and response.body is Array else []:
		if String(item.periodId) == period_id:
			display = String(item.get("card", {}).get("name", ""))
	if display == "":
		display = period_id
	var resumable := {} if fresh else saved_world_of(saved, period_id)
	if not resumable.is_empty():
		_resuming = true
		await _resume_quick(resumable)
		_resuming = false
	else:
		_quick_start = true
		await wizard.quick_create(period_id, fresh_name(saved, display) if fresh else display, life)
		_quick_start = false
	_quick_busy = false
	if is_instance_valid(career):
		career.set_busy(false)


## #539: o mundo salvo do jogador para um período de início rápido: o mais recente que ele criou desse período (a lista vem do
## servidor da mais nova gravação para a mais velha). Vazio se não há.
static func saved_world_of(saved: Array, period_id: String) -> Dictionary:
	for world in saved:
		if world is Dictionary and String(world.get("periodId", "")) == period_id and String(world.get("origin", "")) == "player" \
				and SavedWorldsMenu.unopenable_cause(world) in ["", "busy"]: # #1437: o que não abre não se retoma; cria outro
			return world
	return {}


## #539: nome do mundo novo de um período que já tem mundos salvos com o nome do cartão: "Sandbox: casal 2", "… 3".
static func fresh_name(saved: Array, display: String) -> String:
	var taken := {}
	for world in saved:
		if world is Dictionary:
			taken[String(world.get("name", "")).strip_edges().to_lower()] = true
	if not taken.has(display.to_lower()):
		return display
	var n := 2
	while taken.has(("%s %d" % [display, n]).to_lower()):
		n += 1
	return "%s %d" % [display, n]


## #539: abre o mundo salvo (se não é o aberto) e entra: com o corpo da última sessão nele, volta a ele (como o Continuar);
## sem corpo lembrado, entra na primeira pessoa da casa (como o início rápido).
func _resume_quick(world: Dictionary) -> void:
	var id := String(world.get("worldId", ""))
	if not bool(world.get("isCurrent", false)):
		_show_loading("Abrindo " + SavedWorldsMenu.display_name(world), 2)
		var response: Dictionary = await api.load_saved_world(id, can_run_clock)
		if not response.ok:
			_back_to_career("Não deu para abrir %s. Tente em Meus mundos." % SavedWorldsMenu.display_name(world))
			return
	_open_world_id = id
	var has_body: bool = settings != null and settings.has_method("body_of") and (settings.body_of(String(world.get("name", ""))) >= 0
		or settings.has_method("world_body") and not settings.world_body(id).is_empty())
	_continued = has_body
	_quick_start = not has_body
	_enter_world()
	_quick_start = false
	_continued = false


func _on_create_failed() -> void:
	if not _quick_start:
		_switch(wizard)
		return
	_back_to_career(wizard.message_label.text)


func _back_to_career(why: String) -> void:
	_switch(career)
	career.say(why)


func _switch(screen: Control) -> void:
	for other in [title, offline, wizard, career, loading, options, account, saved_worlds_screen]:
		if other != null:
			other.visible = other == screen
	current = screen
	Kit.fade_in(screen)
	if screen.has_method("focus_default") and is_inside_tree():
		screen.focus_default()


func _wizard_api() -> void:
	wizard.api = api
	wizard.start_running = can_run_clock


## Chamado depois de `api` ser definido: consulta o servidor; sem ele, procura o do lançador ou liga um.
## #530: com a máquina ocupada a API demora (ou o fio principal fica preso e o relógio da sonda expira antes de conectar).
## Só declara o mundo desligado depois de esperar o 1º quadro e de tentar de novo com espera crescente (`probe_delays`);
## `quiet` é a tentativa automática da tela offline: uma só sonda, sem piscar a tela.
## Pior caso: 3 s + 0,5 + 2,5 + 1 + 2,5 = 9,5 s até declarar desligado; se a API responder em qualquer sonda, entra na hora.
var probe_delays: Array = [0.5, 1.0]
const RETRY_PROBE_TIMEOUT_S := 2.5
var _probing := false


func refresh_server(quiet := false) -> void:
	if _probing:
		return
	_probing = true
	var probe_started := Time.get_ticks_msec()
	if not quiet and is_inside_tree():
		await get_tree().process_frame
	var status: Dictionary = await api.clock_status()
	if not status.ok and not quiet:
		title.set_status("Procurando o mundo…", false)
		if current == offline:
			offline.show_searching()
		if "probe_timeout_s" in api.transport:
			api.transport.probe_timeout_s = RETRY_PROBE_TIMEOUT_S
		for delay in probe_delays:
			await get_tree().create_timer(float(delay)).timeout
			status = await api.clock_status()
			if status.ok:
				break
		if "probe_timeout_s" in api.transport:
			api.transport.probe_timeout_s = api.transport.PROBE_TIMEOUT_S
	_probing = false
	server_online = status.ok
	if server_online:
		print("[menu] Mundo ligado aos %d ms do motor, sonda levou %d ms" % [Time.get_ticks_msec(), Time.get_ticks_msec() - probe_started])
		title.set_status("Mundo ligado", true)
		title.set_continue(await continue_info(status.body))
		if current == offline:
			_switch(title)
		_show_continue_place()
		return
	if await _try_launcher_api():
		return
	title.set_continue({})
	title.set_status("O mundo está desligado", false)
	var can_start: bool = local_server != null and LocalServer.can_start()
	offline.set_can_start(can_start)
	if current != offline:
		_switch(offline)
	if can_start and not local_server.running():
		await start_local_server()


## O lançador (`Jogar.command`) deixa porta e token em `api.state`: um cliente aberto à parte usa a mesma API.
func _try_launcher_api() -> bool:
	if local_server == null or OS.get_environment("LW_API_URL") != "":
		return false
	var state: Dictionary = LocalServer.launcher_state()
	if state.is_empty():
		return false
	LocalServer.use(int(state.port), String(state.token))
	_point_transport()
	var status: Dictionary = await api.clock_status()
	if not status.ok:
		return false
	server_online = true
	title.set_status("Mundo ligado", true)
	title.set_continue(await continue_info(status.body))
	_switch(title)
	_show_continue_place()
	return true


var _place_world := "" ## #575: o mundo cuja vila o fundo já mostra (ou está lendo)
var _world_picture: Dictionary = {} ## #575: o pedido do retrato do mundo (`CursorStream.ask`): o Continuar o entrega ao jogo


## #575: com mundo para continuar, o fundo do título vira a vila dele (a maior), pelos retratos que o jogo lê ao entrar. Pedido depois
## de o título estar pronto; sem resposta, ou se o jogador já escolheu um mundo, fica o fundo que está.
func _show_continue_place() -> void:
	var id := _open_world_id
	if title.world_info.is_empty() or id == "" or id == _place_world or current == loading:
		return
	_place_world = id
	if "loose_paths" in api.transport:
		api.transport.loose_paths = PLACE_PATHS
	var info: Dictionary = await api.world_info()
	if not info.ok or _place_world != id:
		_forget_place(id)
		return
	var catalog_path := "/periods/%s/catalog" % String(info.body.get("periodId", "")).uri_encode()
	if "loose_paths" in api.transport:
		api.transport.loose_paths = PLACE_PATHS + [catalog_path]
	var picture := CursorStream.ask(api.transport, "World")
	_world_picture = picture
	while not picture.done and _place_world == id:
		await get_tree().process_frame
	if picture.done:
		get_tree().create_timer(picture_ttl).timeout.connect(_forget_picture.bind(picture))
	var city_id := largest_city(picture.response.get("body")) if _place_world == id else ""
	if city_id == "":
		_forget_place(id)
		return
	var world: Dictionary = picture.response.body.duplicate() # cópia rasa já: o prazo do retrato pode vencer durante as esperas abaixo
	var city: Dictionary = await api.scope_picture("City", city_id)
	var trees: Dictionary = await api.world_trees() if city.ok and _place_world == id else {"ok": false}
	if not city.ok or _place_world != id:
		_forget_place(id)
		return
	var catalog: Dictionary = await api.period_catalog(String(info.body.get("periodId", ""))) # a época do mundo: roupa e forma das casas
	if _place_world != id:
		_forget_place(id)
		return
	var wardrobe := String(catalog.body.get("wardrobe", "")) if catalog.ok and catalog.body is Dictionary else ""
	var scale = info.body.get("scale")
	await backdrop.show_world(world, city.body, trees.body if trees.ok else {}, scale if scale is Dictionary else {}, api.validate_shapes, wardrobe)


var picture_ttl := CursorStream.PREFETCH_TTL_MS / 1000.0 ## segundos em que o retrato ainda serve ao jogo; os testes encurtam


## O retrato do mundo só serve ao Continuar enquanto é novo (o jogo descarta o que passou do prazo): dezenas de MB na metrópole que o
## título não segura além disso. Solto fora do fio principal.
func _forget_picture(picture: Dictionary) -> void:
	if is_same(_world_picture, picture):
		_world_picture = {}
		LateFree.drop(picture.response)
		picture.response = {}


func _forget_place(id: String) -> void:
	if _place_world == id:
		_place_world = ""


const PLACE_PATHS := ["/world/info", "/world/trees", "/visual/subscribe?scope=City"] ## o que o fundo pede além do retrato do mundo


## #575: o jogador escolheu um mundo: o fundo para de ler e de pedir, sem esperar nada. O retrato do mundo segue, para o jogo.
func _stop_place() -> void:
	var id := _place_world
	_place_world = ""
	_picture_world = id
	backdrop.cancel_all()
	if "loose_paths" in api.transport:
		api.transport.drop_loose()


var _picture_world := "" ## de que mundo é o `_world_picture`


## #575: o pedido do retrato do mundo que se abre pelo Continuar, para o jogo não o baixar de novo; {} se não há, falhou ou é de outro.
func take_world_picture() -> Dictionary:
	var picture := _world_picture
	_world_picture = {}
	if picture.is_empty() or not _continued or _picture_world != _open_world_id:
		return {}
	return {} if picture.done and int(picture.response.get("status", 0)) != 200 else picture


## #575: id da cidade com mais gente do retrato do mundo; "" sem cidade.
static func largest_city(world: Variant) -> String:
	var payload = world.get("payload") if world is Dictionary else null
	var best := ""
	var people := -1
	for city in payload.get("cities", []) if payload is Dictionary else []:
		if int(city.get("population", 0)) > people:
			people = int(city.get("population", 0))
			best = String(city.id.value)
	return best


func _point_transport() -> void:
	if "base_url" in api.transport:
		api.transport.base_url = OS.get_environment("LW_API_URL")


## Liga a API compilada do projeto e espera ela responder, mostrando quanto falta.
func start_local_server() -> void:
	if local_server == null or not local_server.start():
		offline.show_failed()
		return
	_point_transport()
	for second in START_TIMEOUT:
		offline.show_starting(second)
		await get_tree().create_timer(1.0).timeout
		if not local_server.running():
			break
		var status: Dictionary = await api.clock_status()
		if status.ok:
			await refresh_server()
			return
	offline.show_failed()


var _open_world_id := "" ## #225: o mundo aberto no servidor (visto na lista ou aberto em Meus mundos); entrar nele o marca como jogado


## {name, year, population, period} do mundo aberto no servidor (o da lista com `isCurrent`, AD-175); vazio se não há
## mundo para continuar. #225: só um mundo do jogador vira Continuar: um que ele criou (`origin` "player", com nome) ou um em que já
## entrou (`played_worlds`). O mundo inicial que a API cria sozinha não aparece no primeiro lançamento nem depois de jogar outro.
func continue_info(_status_body: Dictionary = {}) -> Dictionary:
	var list: Dictionary = await api.saved_worlds()
	if not list.ok or not (list.body is Array) or list.body.is_empty():
		return {}
	var open: Dictionary = {}
	for world in list.body:
		if bool(world.get("isCurrent", false)):
			open = world
		if title != null and SavedWorldsMenu.unopenable_cause(world) == "busy": # #1437: o servidor ligou com outro mundo; dizer por quê
			title.set_status("O arquivo de “%s” está ocupado agora. Tente de novo em Meus mundos." % SavedWorldsMenu.display_name(world), false)
	if open.is_empty():
		return {}
	_open_world_id = String(open.get("worldId", ""))
	if not is_players_world(open, settings):
		return {}
	return {"name": SavedWorldsMenu.display_name(open), "year": int(open.get("year", 0)),
		"population": int(open.get("population", 0)), "period": String(open.get("periodName", ""))}


## #225 (e #433): o mundo é do jogador se ele o criou (origem "player" e com nome) ou se já entrou NELE. Ter jogado outro mundo
## não basta: o mundo inicial que a API cria sozinha não vira Continuar (o dono via "Continuar" num mundo que nunca fez).
static func is_players_world(world: Dictionary, prefs) -> bool:
	var unnamed := String(world.get("name", "")).strip_edges() == ""
	if String(world.get("origin", "")) == "player" and not unnamed:
		return true
	return String(world.get("worldId", "")) in prefs.played_worlds


func show_title() -> void:
	if saved_worlds_screen != null:
		saved_worlds_screen.queue_free()
		saved_worlds_screen = null
	backdrop.show_home()
	_switch(title)


func show_new_world() -> void:
	_wizard_api()
	_switch(wizard)
	await wizard.open()


## #1435: as vidas prontas.
func show_career() -> void:
	career.api = api
	_switch(career)
	await career.open()


func show_options() -> void:
	options.api = api
	_switch(options)


## #329: a conta Claude do servidor; pergunta o estado ao abrir.
func show_account() -> void:
	account.api = api
	_switch(account)
	await account.refresh()


func show_saved_worlds() -> void:
	saved_worlds_screen = SavedWorldsMenu.new()
	saved_worlds_screen.api = api
	saved_worlds_screen.start_running = can_run_clock
	saved_worlds_screen.settings = settings # #539: o mundo inicial que a API cria sozinha só aparece depois que o jogador entra nele
	saved_worlds_screen.back.connect(show_title)
	saved_worlds_screen.loaded.connect(func():
		_open_world_id = saved_worlds_screen.loaded_id
		_enter_world())
	add_child(saved_worlds_screen)
	_switch(saved_worlds_screen)
	await saved_worlds_screen.refresh_worlds()


func _show_loading(heading: String, stage: int) -> void:
	_stop_place()
	loading.set_heading(heading)
	loading.set_stage(stage)
	_switch(loading)


var _continued := false ## #273: a entrada veio do botão Continuar (o jogo devolve o corpo da última sessão)
var _fresh := false ## #537: a entrada veio do assistente (Criar mundo): a primeira tela é a vila, não o mapa-múndi


## #537: o mundo que se abre agora acabou de ser criado pelo assistente (não é início rápido, Continuar nem Meus mundos).
func is_fresh_world() -> bool:
	return _fresh


func is_continue() -> bool:
	return _continued


func _on_continue() -> void:
	_continued = true
	_enter_world()


## Entrar no mundo: lembra que o jogador já jogou (Continuar faz sentido daqui em diante) e passa ao jogo.
func _enter_world() -> void:
	_show_loading("Entrando no mundo", 2)
	settings.has_played = true
	if _open_world_id != "" and not (_open_world_id in settings.played_worlds):
		settings.played_worlds.append(_open_world_id)
	settings.save()
	world_ready.emit()


func _on_created(with_touchup: bool) -> void:
	loading.set_stage(2)
	if not _quick_start:
		_fresh = true
		if can_run_clock:
			# #537 (AD-401): o mundo novo nasce de manhã (AD-333) e anda no ritmo rápido ocioso enquanto ninguém olha: entre criar e a
			# primeira tela (~20 s) ele pulava um dia inteiro e abria de madrugada. Em 1× (tempo real) a primeira tela é a manhã dele.
			await api.observer_speed(1)
	if with_touchup:
		await show_touchup()
	else:
		_enter_world()


## Retoques depois de criado (opcional): personalidade e dons de pessoas do mundo recém-criado.
func show_touchup() -> void:
	for screen in [title, offline, wizard, career, loading, options, account]:
		screen.visible = false
	touchup = load(WORLD_TOUCHUP).new()
	touchup.api = api
	touchup.finished.connect(func(): touchup.queue_free(); touchup = null; _enter_world())
	add_child(touchup)
	await touchup.load_npcs()


func show_family_builder() -> void:
	wizard.visible = false
	family_builder = load(FAMILY_BUILDER).new()
	var settlement_names: Array[String] = []
	for settlement in WorldEditor.read(wizard.draft).settlements:
		settlement_names.append(settlement.name)
	family_builder.api = api
	family_builder.scenario = wizard.draft
	add_child(family_builder)
	family_builder.setup(WorldEditor.read_households(wizard.draft), wizard.professions, settlement_names, wizard.skills)
	family_builder.done.connect(func(families: Array):
		wizard.draft = WorldEditor.with_households(wizard.draft, families)
		_close_family_builder())
	family_builder.cancelled.connect(_close_family_builder)


const PLAN_EDITOR := "res://Scenes/creator/plan_editor.gd" ## #46: lidos só quando a pessoa abre (a abertura do jogo não paga)
const POWER_EDITOR := "res://Scenes/creator/power_editor.gd"
var creator_screen: Control ## o editor aberto por cima do assistente (planta ou poderes)


## #46: desenhar o prédio do local de trabalho `index` do rascunho.
func show_plan_editor(index: int) -> void:
	var workplaces: Array = WorldEditor.read_workplaces(wizard.draft)
	if index >= workplaces.size():
		return
	var plan = workplaces[index].get("Plan")
	_open_creator(PLAN_EDITOR)
	creator_screen.setup(api, wizard.draft, plan if plan is Dictionary else {}, "A planta de %s" % wizard.workplace_name(int(workplaces[index].get("LocationTypeId", 0))).to_lower())
	creator_screen.done.connect(func(drawn: Dictionary):
		var posts: int = creator_screen.posts
		_close_creator(func(): wizard.custom.set_plan(index, drawn, posts)))
	creator_screen.cleared.connect(func(): _close_creator(func(): wizard.custom.set_plan(index, {})))


func show_power_editor() -> void:
	_open_creator(POWER_EDITOR)
	creator_screen.done.connect(func(powers: Array): _close_creator(func(): wizard.edit(WorldEditor.with_powers(wizard.draft, powers))))
	creator_screen.others = WorldEditor.powers_from(wizard.draft, wizard.pack_picker.names_with("Extraordinary"))
	creator_screen.taken = WorldEditor.factory_powers(wizard.draft).map(func(p): return String(p.Id))
	creator_screen.setup(api, WorldEditor.read_powers(wizard.draft))


func _open_creator(path: String) -> void:
	wizard.visible = false
	creator_screen = load(path).new()
	add_child(creator_screen)
	creator_screen.cancelled.connect(_close_creator)


func _close_creator(apply: Callable = Callable()) -> void:
	creator_screen.queue_free()
	creator_screen = null
	_switch(wizard)
	if apply.is_valid():
		apply.call()
	wizard.custom.sync()


func _close_family_builder() -> void:
	family_builder.queue_free()
	family_builder = null
	_switch(wizard)
	wizard.custom.sync()
	wizard.refresh_preview()
