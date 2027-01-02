extends Node
## Raiz do cliente (ADR-0047): liga transporte, leitor, store, registro de entidades, cena e módulos. Só leitura do
## mundo: o único que escreve no servidor são os comandos explícitos (relógio do admin, conversa, jogador).
## Módulos: Session (escopos), Selection (clique e dica), Inspector (ficha), WindowRouter (janelas que convivem),
## FollowDirector (seguir), AppUi (montagem da interface), WorldView (um renderizador por tipo).
const VeilSync := preload("res://Scenes/veil_sync.gd")
const PersonFigure := preload("res://Scenes/people/person_figure.gd")
const SceneLooks := preload("res://Scenes/render/scene_looks.gd")
const NpcLook := preload("res://Scenes/npc_look.gd")
const Soundscape := preload("res://Scenes/soundscape.gd")
const WorldTime := preload("res://Contract/world_time.gd")
const BodyBusy := preload("res://Scenes/body_busy.gd")
const UseMotion := preload("res://Scenes/use_motion.gd")
const CavePlaces := preload("res://Scenes/cave_places.gd") ## #308: quem dorme na gruta fica dentro dela
const CareerPanel := preload("res://Scenes/career_panel.gd") ## #298: os avisos da pessoa e os da casa (o lixo de quem jogou comida fora)

signal menu_requested() ## "Voltar ao menu" na pausa: o Boot volta ao menu principal
signal crossed(arrival: Dictionary) ## #695: chegou a outro universo: o Boot monta o App de lá sob a passagem
signal quit_requested() ## "Sair do jogo" na pausa: o Boot fecha com calma

const CursorStream := preload("res://Contract/cursor_stream.gd")
const HttpTransport := preload("res://Contract/http_transport.gd")
const WorldReader := preload("res://Contract/world_reader.gd")
const ScopeObserver := preload("res://Contract/scope_observer.gd")
const Store := preload("res://Store/world_store.gd")
const ActionLabels := preload("res://Store/action_labels.gd")
const Registry := preload("res://Store/entity_registry.gd")
const SpeedFeel := preload("res://Scenes/speed/speed_feel.gd") ## #1164: correr muito acima de uma pessoa, na tela
const CarriedPeople := preload("res://Scenes/carried_people.gd") ## #1361: quem vai nos braços de alguém
const LooseWire := preload("res://Scenes/loose/loose_wire.gd") ## #1192: quem um impacto derruba
const FilmWire := preload("res://Scenes/film/film_wire.gd")
const PowerWire := preload("res://Scenes/power/power_wire.gd") ## #692: o bloco `Presentation` do cenário
const NpcActor := preload("res://Scenes/npc_actor.gd")
const AssetCatalog := preload("res://Scenes/asset_catalog.gd")
const DevSteps := preload("res://Scenes/dev/step_args.gd")
const FamilyBuilder := preload("res://Scenes/family_builder.gd")
const AppUi := preload("res://Scenes/app_ui.gd")
const Shortcuts := preload("res://Scenes/shortcuts.gd")
const AimPick := preload("res://Scenes/aim_pick.gd")
const Session := preload("res://Scenes/session.gd")
const Selection := preload("res://Scenes/selection.gd")
const WindowRouter := preload("res://Scenes/window_router.gd")
const FollowDirector := preload("res://Scenes/follow_director.gd")
const FollowIndoors := preload("res://Scenes/follow_indoors.gd")
const Parse := preload("res://Store/observable_parse.gd")
const Grid := preload("res://Scenes/grid.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const Season := preload("res://Scenes/render/season_palette.gd")
const WeatherLook := preload("res://Scenes/render/weather_look.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const MenuSteps := preload("res://Scenes/menu/menu_steps.gd")
const CityReading := preload("res://Scenes/city_reading.gd")
const RoadSync := preload("res://Scenes/road_sync.gd")
const RoadBook := preload("res://Store/road_book.gd")
const DeltaPrep := preload("res://Store/delta_prep.gd")
const CosmosGate := preload("res://Scenes/cosmos/cosmos_gate.gd")
const SkyWatch := preload("res://Scenes/sky/sky_watch.gd")

var transport
var api ## WorldReader: a camada única de leitura (todo painel recebe este objeto)
var stream
var interior_stream ## #249: a casa em foco (ou a mais perto do corpo) tem assinatura própria: a do mundo/cidade segue viva ao entrar
var store
var labels
var registry
var session
var selection
var router
var director
var indoors ## #1467: FollowIndoors, a vista entra e sai com quem se segue
var world_view
var rig
var stage
var world_ms := 0.0 ## #322: a hora do mundo (ms) do último status do relógio
var day_cycle
var minimap
var play_map ## #1447: o minimapa de quem joga
var map_window ## #1447: o mapa grande de quem joga
var window_return := preload("res://Scenes/window_return.gd").new() ## #1446
var toasts
var sky_life
var incursion_sky ## #912
var ambience
var fire_sound ## #869: o som do incêndio (`fire_sound.gd`)
var _soundscape_clock := 0.0
var catalog = AssetCatalog.load_default()
var clock_panel
var list_panel
var inspector
var npc_panel
var city_panel
var brain_panel
var conversation
var mind ## #207: a janela da mente possuída
var narrative
var player_hud
var ghost ## #783: o fantasma que o corpo do jogador vê
var feedback ## #232: sons, poeira e números do retorno de ação
var creator ## AD-197q: criador de personagem pelo motor
var looks := SceneLooks.new() ## #1320: os efeitos do mundo que dependem da vista
var spectating := false ## #63 (Fase 25 task 6): só assistir: nenhuma superfície de escrita no mundo (nada vai a /players/*)
var observer_menu ## #1190: Scenes/observer_menu.gd, o ☰ da barra
var spectator_banner: Label
var clash_banner: Label ## #695: outro universo vem vindo, e quanto falta
const SPECTATOR_TEXT := "Modo espectador: você vê o mundo como ele é (a verdade, não o que alguém acredita). Nada aqui age no mundo."
var admin_window
var family_builder
var economy
var technology
var society ## história da cidade (#125)
var timeline ## linha do tempo dos acontecimentos (EventTimeline)
var reading ## CityReading (AD-177): pilha sob o cursor (Tab), raio-x (X) e planta (P)
var sky_watch ## #904: SkyWatch, o que cai e o que risca o céu, visto do chão
var cosmos ## #689: CosmosGate, a porta do mapa para o planeta, o sistema, a galáxia e o multiverso
var road_sync ## RoadSync: relê a camada `Roads` sem recarregar a cena
var period_id := "" ## período de origem do mundo em andamento (GET /world/info); vazio se desconhecido
var admin_enabled := OS.get_environment("LW_ADMIN_TOKEN") != "" ## sem token o console nem aparece e o tempo fica travado
var pause_label: Label
var player_id := ""
var observer
var banner: Label
var breadcrumb: Label
var follow_label: Label
var time_label: Label
var top_bar: Control ## #222: a barra do espectador (some no modo jogador)
var player_frame ## #222: PlayerFrame
var world_window ## #1308: Scenes/world_window.gd, as pessoas, as histórias, a cidade e o tempo (Tab, observando)
var keys_notice ## #1308: Scenes/keys_notice.gd, o aviso único das teclas que mudaram
var triggers := preload("res://Scenes/pad_play.gd").new() ## #1308: os gatilhos do controle como botões, observando
var watch_keys := preload("res://Scenes/hold_key.gd").new() ## #1308: toque ou segurar, observando
var player_menu ## #1189: Scenes/player_menu.gd, o ☰ de quem joga e o menu do relógio
var aim_highlight ## #233: AimHighlight, o anel do alvo do E
var reach_ring ## #234: ReachRing, o alcance do golpe em volta do corpo quando mira alguém
var weather_label: Label ## AD-180: indicador do tempo do dia
var last_weather: Dictionary = {} ## #533: o último tempo do motor sob a câmera (o texto da barra junta com a estação)
var loading: Control
var warm: Variant ## #1188: o aquecimento dos desenhos; o mundo só abre com o das pessoas pronto
var tooltip: PanelContainer
var tooltip_label: Label
var hover_text := ""
var selected_npc := -1
var power_layer: Node3D = null ## #692: a camada de efeitos de poder; nula sem `Presentation` no cenário
var settings ## preferências locais (GameSettings) vindas do Boot; nulo nos testes e nas medidas
var pause_menu ## PauseMenu (Esc)
var press_button ## #1566: o botão do jornal (Scenes/press/press_button.gd)
var phone_button ## #1366: o botão do celular (Scenes/phone/phone_button.gd)
var buy_mode ## #264: BuyMode, o modo comprar e construir
var home_freight ## #265: HomeFreightLayer, o transporte do móvel (nas mãos, carro, entregador)
var modal ## #240: Modal, o registro único de popup aberto
var popup_hold ## #240: PopupHold, o pedido de pausa de popup ao motor
var first_steps ## FirstSteps: dicas da primeira vez e ajuda
var menu_button: Button ## #1190: o ☰, que abre o menu de quem observa
var world_button: Button ## "◀ Mapa do mundo", só dentro de uma cidade
var curtain: ColorRect ## cortina que se abre ao chegar o primeiro retrato
var curtain_label: Label ## #552: o que a cortina espera (vazio na abertura do mundo)

var professions: Dictionary:
	get:
		return registry.professions
var skills: Dictionary:
	get:
		return registry.skills
var resource_names: Dictionary:
	get:
		return registry.resources

var _local_event_id := 0 ## evento sem id do servidor (servidor antigo): ids negativos locais
var contract_errors: Array = [] ## última divergência de contrato do stream (faixa do topo)
var _ui: Control
var wide_ui: Control ## #1442: as janelas de tela cheia, por cima do que mora na área central (`app_ui.gd`)
var _hover_clock := 0.0
var _sun: DirectionalLight3D
var _environment: Environment


## #256: veio do botão de início rápido (sandbox): ao abrir, o jogo já está no corpo de uma pessoa da casa, sem passo extra.
var quick_start := false
var quick_npc := -1 ## #1435: em quem o Modo carreira entra; -1 = a primeira pessoa da casa
var quick_entered := false ## a entrada do início rápido terminou (entrou no corpo ou desistiu)
signal quick_entry_done
var resume_body := false ## #273: veio do Continuar: ao abrir, reencarna o corpo da última sessão (guardado nas preferências), sem escolher de novo
var date_known := true ## #1167: falso = quem você conduz caiu em outro tempo e ainda não sabe que dia é
var arrival := {} ## #695: {npcId, text, view}: este App nasceu de uma travessia (o servidor já pôs o jogador no corpo que chegou)
var multiverse ## #695: MultiverseGate
var settled := false ## #695: a entrada terminou (mundo desenhado e, se houver, corpo enquadrado)
var fresh_world := false ## #537: veio do Criar mundo do assistente: a primeira tela é a vila por dentro (`enter_fresh_city`)


## #447/#463: quantas vezes `start` foi chamado. Os testes montam o app e chamam `start(fake)` por cima do `start(real)` do `_ready`;
## o começo que foi superado para na próxima espera (senão assinava o mundo de novo, tarde, e trocava o escopo de volta).
var _starts := 0


func _ready() -> void:
	entry_t0 = Time.get_ticks_msec()
	PersonFigure.body_material() # #1188: as pinturas das pessoas sobem com as do mundo
	add_child(looks)
	var real := HttpTransport.new()
	add_child(real)
	var mine := _starts + 1
	await start(real)
	if _starts != mine:
		return
	if quick_start:
		await enter_first_of_family()
	elif resume_body:
		await enter_last_body()
	settled = true
	multiverse.offer()
	var steps := [] if not arrival.is_empty() else DevSteps.parse(OS.get_cmdline_user_args()) # #695: o roteiro segue com quem atravessou
	if not steps.is_empty() and not MenuSteps.is_menu(steps): # roteiro do menu roda o resto ele mesmo
		await DevSteps.run(self, steps)
	elif steps.is_empty():
		await FilmWire.open(self) # #1369: o filme do cenário, uma vez por mundo, antes de o tempo correr
		await start_clock_on_entry()


## #237: entrar num mundo (Continuar ou Mundos salvos) deixa o tempo andando, como no mundo novo: o servidor abre o mundo salvo
## pausado, então quem tem o relógio solta aqui; quem não tem vê por que está parado e como soltar.
func start_clock_on_entry() -> void:
	if clock_panel == null or not bool(clock_panel.status.get("isPaused", false)) or clock_panel.status.get("pausedBy") != null:
		return # rodando, ou parado de propósito por um operador (a faixa do topo diz quem e por quê)
	if clock_panel.status.get("awaitsEntry") == true: # ADR-0050: no menu o tempo não passava; aqui se entrou
		await api.enter_world()
		await clock_panel.refresh()
		return
	if clock_panel.can_control:
		await clock_panel.command("resume")
		toasts.push("O tempo está correndo.")
	else:
		toasts.push("O mundo está parado. " + AppUi.LauncherText.no_admin())


var early_world: Dictionary = {} ## #575: o pedido do retrato do mundo que o título já fez (`CursorStream.ask`), ou {}


## `p_transport`: HttpTransport em produção, FakeTransport nos testes.
func start(p_transport, validate_shapes: bool = true, sleeper: Callable = Callable()) -> void:
	_starts += 1
	var mine := _starts
	transport = p_transport
	store = Store.new()
	registry = Registry.new(store)
	api = WorldReader.new(transport)
	api.validate_shapes = validate_shapes
	api.registry = registry
	api.viewer = _viewer_id # método, e não função anônima: guardada no leitor, ela derrubava o Godot ao encerrar
	labels = ActionLabels.new()
	session = Session.new(self)
	selection = Selection.new(self)
	router = WindowRouter.new()
	director = FollowDirector.new(self)
	indoors = FollowIndoors.new(self)
	stream = CursorStream.new(transport, get_tree())
	stream.validate_shapes = validate_shapes
	stream.prepare_delta = DeltaPrep.prepare # #1092
	stream.prepare = store.prepare_snapshot # #536: o retrato do mundo/cidade é lido fora do quadro
	stream.delta_check_every = 30 if validate_shapes else 1 # AD-189: no jogo, amostra (os testes conferem tudo)
	if sleeper.is_valid():
		stream.sleeper = sleeper
	stream.snapshot_received.connect(_on_snapshot)
	stream.delta_applied.connect(_on_delta)
	stream.burst.connect(_on_burst)
	store.interior_changed.connect(session.on_interior_changed)
	store.events_arrived.connect(_on_events)
	stream.connection_changed.connect(session.on_connection)
	stream.progress.connect(session.on_progress) # #548
	stream.access_denied.connect(func(): banner.text = "acesso negado a este escopo"; banner.visible = true)
	stream.contract_error.connect(_on_contract_error)
	stream.scope_gone.connect(session.on_scope_gone)
	# #563: o snapshot do mundo (o maior pedido da entrada) começa a baixar já, numa thread, enquanto a cena e a interface são
	# montadas (#536: em vários quadros, atrás da tela de entrada) e o catálogo, o calendário com o relógio e a identidade do mundo chegam
	if early_world.is_empty():
		stream.prefetch("World")
	else: # #575: o título já o pediu (o fundo é a vila do Continuar)
		stream.adopt("World", "", early_world)
		early_world = {}
	set_process(false) # #536: o jogo nasce em vários quadros; o quadro do app só roda com a interface inteira
	set_process_unhandled_input(false)
	AppUi.cover(self)
	await AppUi.build_scene(self)
	await AppUi.build(self) # #536: em vários quadros no jogo (atrás da tela de entrada); nos testes, de uma vez
	if mine != _starts:
		return
	set_process(true)
	set_process_unhandled_input(true)
	world_view.registry = registry
	reading = CityReading.new(self)
	reading.build(_ui)
	if cosmos != null:
		cosmos.shutdown()
	cosmos = CosmosGate.new(self) # #689: nada nasce aqui; a visão só existe quando a câmera passa do mapa
	if sky_watch != null:
		sky_watch.close()
	sky_watch = SkyWatch.new(self) # #904: também sem nó: só quando algo cai ou risca o céu
	size_windows()
	observer = ScopeObserver.new()
	observer.api = api
	add_child(observer)
	interior_stream = CursorStream.new(transport, get_tree())
	interior_stream.validate_shapes = validate_shapes
	interior_stream.delta_check_every = stream.delta_check_every
	if sleeper.is_valid():
		interior_stream.sleeper = sleeper
	interior_stream.snapshot_received.connect(_on_snapshot)
	interior_stream.delta_applied.connect(_on_delta)
	interior_stream.burst.connect(_on_burst)
	interior_stream.contract_error.connect(_on_contract_error)
	interior_stream.scope_gone.connect(session.on_scope_gone)
	road_sync = RoadSync.new()
	road_sync.setup(self)
	add_child(road_sync)
	# #563: catálogo, calendário com relógio e identidade juntos (antes em série); o desenho do mundo só começa depois deles (a escala
	# da grade e o período vêm da identidade)
	_world_named = false
	if resume_body:
		_resume_early() # #563: o corpo lembrado volta enquanto o mundo baixa (sem esperar): começa assim que o nome do mundo chega
	await all_of([_load_actions.bind(mine), _load_calendar.bind(mine), _load_world_info.bind(mine), _load_relief.bind(mine), PowerWire.load_into.bind(self, mine)])
	if mine != _starts:
		return
	LooseWire.attach(self) # #1192
	CarriedPeople.attach(self) # #1361
	SpeedFeel.attach(self) # #1164
	world_view.terrain.use_relief(relief_view) # depois da escala: metros viram unidades da grade
	CavePlaces.use(relief_view)
	world_view.mines.show_caves(relief_view.get("caveMouths", []))
	if not Grid.hilly():
		world_view.mines.show_mines([]) # a mina do mundo de antes não fica no plano
	refresh_mines()
	store.buildings_changed.connect(func(_ids: Array) -> void: refresh_relief())
	mark_entry("info")
	await _hold_world_for_body()
	if mine != _starts:
		return
	loading.set_stage(AppUi.LoadingScreen.RECEIVING) # #536: a barra anda com o trabalho de verdade
	await stream.subscribe("World")
	mark_entry("mundo")
	incursion_sky.start(api)


## #179: quem joga agora, para a ficha de um objeto; "" quando só se observa.
func _viewer_id() -> String:
	return player_hud.player_id if player_hud != null and player_hud.is_active else ""


## #563: roda as tarefas (corrotinas) ao mesmo tempo e espera todas.
func all_of(jobs: Array) -> void:
	var left := [jobs.size()]
	for job in jobs:
		_count_down(job, left)
	while left[0] > 0:
		await get_tree().process_frame


func _count_down(job: Callable, left: Array) -> void:
	await job.call()
	left[0] -= 1


func _load_actions(mine: int) -> void:
	var actions: Dictionary = await api.action_catalog()
	if mine == _starts and actions.ok:
		labels.load_from(actions.body)


func _load_calendar(mine: int) -> void:
	var calendar: Dictionary = await api.world_calendar()
	if mine != _starts:
		return
	if calendar.ok:
		day_cycle.set_calendar(calendar.body)
		player_hud.hours_per_day = int(day_cycle.hours_per_day) # AD-197c: a hora de acordar vai até o fim do dia do mundo
		player_hud.days_per_year = int(day_cycle.days_per_month) * int(day_cycle.months_per_year) # #63: "fora por 2 anos" no ano do mundo
	await clock_panel.refresh() # o relógio depois do calendário (o ciclo do dia usa os dois)


## Identidade do mundo (`GET /world/info`) e catálogo do período: nomes de ofício, habilidade, recurso e tipo de prédio.
func _load_world_info(mine: int) -> void:
	var identity: Dictionary = await api.world_identity(_on_world_named.bind(mine), player_hud.player_id)
	if mine != _starts:
		return # #563: outro `start` (os testes trocam o transporte) já manda: esta resposta é de um app que não existe mais
	Grid.use_scale(identity.get("scale", {})) # ADR-0052: andar, porta e janela nas medidas do motor
	world_view.use_nature(identity.get("nature", {}))
	period_id = identity.period_id
	VeilSync.watch(self, identity.get("veil", false)) # #1371
	NpcLook.set_era(NpcLook.era_for(String(identity.catalog.get("wardrobe", "")) if identity.catalog is Dictionary else "")) # #254: roupa do período (moderno x medieval)
	_on_world_named(identity, mine)


## #308: o relevo do motor antes do primeiro desenho (mundo plano, ou servidor sem a rota: o chão de sempre).
func _load_relief(mine: int) -> void:
	var response: Dictionary = await api.world_relief()
	if mine != _starts:
		return
	relief_view = response.body if response.ok and response.body is Dictionary else {}


var relief_view: Dictionary = {} ## #308: a última resposta de `GET /world/relief`
var _relief_pending := false
var _relief_again := false ## outro prédio chegou com o pedido em curso: a resposta pode não o ter
var underground ## Underground (#308): o corte do chão (U) e a gruta por dentro (G)
var _mines_pending := false


## #308: as minas abertas (`GET /world/mines`), no passo das árvores; só em mundo com relevo.
func refresh_mines() -> void:
	if _mines_pending or not Grid.hilly() or api == null or world_view == null:
		return
	_mines_pending = true
	var response: Dictionary = await api.world_mines()
	_mines_pending = false
	if response.ok and is_inside_tree():
		world_view.mines.show_mines(response.body.mines)


## #308: um prédio novo nivela o lote dele na encosta: as alturas mudam e o chão é refeito em segundo plano. Só em mundo com relevo.
func refresh_relief() -> void:
	if not Grid.hilly():
		return
	if _relief_pending:
		_relief_again = true
		return
	_relief_pending = true
	_relief_again = false
	var mine := _starts
	var response: Dictionary = await api.world_relief()
	while mine == _starts and is_inside_tree() and world_view != null and world_view.terrain.building():
		await get_tree().process_frame # o outro fio ainda lê as alturas de antes
	_relief_pending = false
	if mine != _starts or not is_inside_tree():
		return
	if _relief_again:
		refresh_relief()
	if not response.ok:
		return
	relief_view = response.body
	world_view.npcs.keep_heights()
	if world_view.terrain.use_relief(relief_view):
		CavePlaces.use(relief_view)
		world_view.relief_changed()
		session.relief_changed()
		if sky_watch != null: # #904
			sky_watch.relief_changed()


## #238: a chave do mundo (o nome, ou o período) das preferências locais; #563: o Continuar a espera para achar o corpo lembrado.
func _on_world_named(identity: Dictionary, mine: int) -> void:
	if mine != _starts:
		return
	player_hud.world_key = String(identity.get("name", "")) if String(identity.get("name", "")) != "" else String(identity.period_id)
	player_hud.world_id = String(identity.get("world_id", ""))
	player_hud.note_own(identity.get("own", {})) # #1442
	_world_named = true


var _world_named := false


# --- relógio, eventos, nomes -----------------------------------------------

## #322: a comida da casa aberta, pela ficha de quem mora nela (`householdBuildingId` igual ao prédio do interior): o prato estragado, o lixo e a
## geladeira apagada; #316: o varal com as peças que secam. A ficha de quem mora em outra casa não mexe na que está aberta.
func note_home_food(sheet: Dictionary) -> void:
	if stage == null or not stage.active:
		return
	var home: Variant = Store.id_of(sheet.get("householdBuildingId"))
	if home == null or int(home) != int(store.interior.get("building", -2)):
		return
	stage.interior_view.set_clothesline(sheet.get("clothesline"), world_ms) # #316: o varal da casa (as peças que ainda secam)
	if sheet.get("career") is Dictionary:
		stage.interior_view.set_food(sheet.career.get("food"), CareerPanel.all_notices(sheet.career), world_ms) # #298: o lixo de quem da casa jogou comida fora também


const COMPACT_TOASTS_TOP := -150.0 ## os avisos discretos do jogo, acima do rodapé
var advance_window = null ## #1466: «Avançar até» (Scenes/advance_window.gd)
var speed_feel = null ## #1164: nasce quando o corpo do jogador passa da corrida comum


func _on_clock_status(status: Dictionary) -> void:
	SpeedFeel.heard(self, float(status.worldScale) if status.get("worldScale") != null else 1.0)
	world_ms = float(status.get("atMs", world_ms)) if status.get("atMs") != null else world_ms
	api.set_tick(int(float(status.get("atMs", 0)) / 60000.0)) # #222: o cache da ficha vence por minuto do mundo (em tempo real a hora leva 1 h)
	incursion_sky.heard(status.get("incursion") == true) # #912
	day_cycle.sync(WorldTime.hours_f(status.get("atMs")), hours_per_second(status), clock_paused(status), {},
		status.get("speed") != null and preload("res://Scenes/time_ruler.gd").is_long(int(status.speed)))
	store.lapse.set_on(store, day_cycle.steady) # #1466
	world_view.set_steady(day_cycle.steady)
	world_view.npcs.visible = not day_cycle.steady or player_hud.is_active # #1466: com os dias correndo, ninguém dá um passo que se veja
	if advance_window != null:
		advance_window.heard(status.get("advance"))
	brain_panel.on_world_tick(WorldTime.hours_of(status, "atMs"))
	player_hud.set_paused(bool(status.isPaused), admin_window.pause_banner(status) if status.get("pausedBy") != null else "") # #63: quem pausou, também no modo jogador
	player_hud.set_world_rate(hours_per_second(status)) # #241: a barra da ação em andamento segue o ritmo (acelerado até acabar)
	if player_hud.is_active: # AD-197c: o ritmo e os controles de dormir e acelerar, como o motor os diz
		player_hud.refresh_time()
	if not bool(status.isPaused):
		admin_window.note_running()
	pause_label.text = admin_window.pause_banner(status)
	_show_pause()
	NpcActor.frozen = clock_paused(status)
	# rota (AD-181); #222: pelo ritmo do motor; #596 (AD-404): o instante com a fração (não a hora cheia) e o Δ do tick em vigor
	world_view.npcs.clock.set_status(WorldTime.hours_f(status.get("atMs"), -1.0), hours_per_second(status), clock_paused(status),
		WorldTime.hours_f(status.get("tickDeltaMs"), 0.0))
	sky_life.paused = clock_paused(status)
	if sky_watch != null:
		sky_watch.tick(hours_per_second(status), clock_paused(status)) # #904
	_update_time_label(status)


## #222: quantas horas do mundo passam por segundo real, pelo ritmo que o motor diz (Δ por tick × ticks do laço). Com jogador o mundo
## anda em tempo real: estimar 1 hora por segundo (ticksPerSecond) adiantava o relógio e o motor o puxava para trás.
## #260: o fim do relógio do jogador: "· ⏸ pausado" (admin ou o jogador pausou) ou a velocidade quando passa de 1×.
static func speed_suffix(status: Dictionary) -> String:
	if clock_paused(status):
		return "  ·  ⏸ pausado"
	if status.get("speed") != null and int(status.speed) <= preload("res://Scenes/time_ruler.gd").SKIP:
		return "  ·  pulando" # #535: no pulo o relógio não diz a velocidade de antes ("300×"), diz que pula
	var speed := int(status.get("playerSpeed", 1)) if status.get("playerSpeed") != null else 1
	return "  ·  %d×" % speed if speed > 1 else ""


## #634 (AD-413): o fim do relógio do jogador segue o estado do relógio da moldura: com uma janela aberta (o motor segura o mundo) a
## faixa de pausa já diz o porquê e o relógio não diz mais nada; o "pulando" ou o "3×" de antes não ficam ao lado de "Tempo pausado".
static func player_suffix(status: Dictionary, state: String) -> String:
	return "" if state == preload("res://Scenes/clock_state.gd").HELD else speed_suffix(status)


## #225: ao entrar num corpo o mundo deixa o ritmo do observador (1 h por segundo) e passa ao tempo real do jogador; o aviso diz a
## escala que o motor declara (`timeScale`: segundos de jogo por segundo real).
static func realtime_notice(status: Dictionary) -> String:
	var scale := float(status.get("timeScale", 1.0)) if status.get("timeScale") != null else 1.0
	var pace := "1 segundo de jogo por segundo" if is_equal_approx(scale, 1.0) else "%s segundos de jogo por segundo" % preload("res://Scenes/num_text.gd").decimal(scale)
	return "Agora o tempo corre em tempo real (%s). As teclas F mudam a velocidade." % pace


## #260: o relógio parado: a pausa do admin ou a do jogador (velocidade 0, ele sozinho no mundo).
static func clock_paused(status: Dictionary) -> bool:
	return bool(status.get("isPaused", false)) or (status.get("playerSpeed") != null and int(status.playerSpeed) == 0)


## #260: as luzes dos objetos da casa (abajur) acendem quando o motor diz que escureceu (o sol e o pôr do sol do motor, `day_cycle`) e há gente em casa: o
## corpo do jogador ou alguém que o motor põe lá dentro. Sem objeto de luz no catálogo não há o que acender.
const LAMP_FULL_BELOW := 0.15 ## luz do dia (0–1) abaixo da qual as luzes estão no máximo
const LAMP_OFF_ABOVE := 0.6 ## e acima dela apagam


static func lamp_level(daylight: float, occupied: bool) -> float:
	if not occupied:
		return 0.0
	return clampf((LAMP_OFF_ABOVE - daylight) / (LAMP_OFF_ABOVE - LAMP_FULL_BELOW), 0.0, 1.0)


## #926: o ar da vila pelo tempo do motor e a hora da luz: a névoa baixa, a deriva dela e a fumaça das chaminés com o vento.
func _update_air(delta: float) -> void:
	var mist = world_view.mist
	var now: Dictionary = world_view.weather.weather
	mist.in_city = store.kind == "City"
	mist.apply(now, day_cycle.hour, day_cycle.sunrise, day_cycle.sunset)
	var open_house: AABB = world_view.weather.room
	if mist.visible and open_house == AABB() and rig.mode != rig.ISO: # dentro de casa não há névoa
		open_house = world_view.house_box_at(rig.camera.global_position)
	mist.shelter(open_house)
	mist.step(delta)
	looks.step(self, delta, mist.level, now) # #1320
	world_view.buildings.blow(WeatherLook.wind_push(now))
	world_view.buildings.set_smoke_light(day_cycle.daylight())


func _update_house_lights() -> void:
	if stage == null or stage.interior_view == null or day_cycle == null:
		return
	var view = stage.interior_view
	var occupied: bool = stage.active and (view.immersive or not view.occupant_nodes.is_empty())
	view.set_lamp_level(lamp_level(day_cycle.daylight(), occupied))
	view.set_daylight(day_cycle.daylight()) # #306: o céu na janela de dentro é o da hora do motor
	view.shine_windows(day_cycle.air) # #1320: o sol que entra pela janela
	if day_cycle.steady: # #1466: com dias por segundo a tela ligada e a luz de cada cômodo piscariam
		view.set_in_use(null)
		view.set_lit([])
		return
	view.set_in_use(store.interior.get("inUse")) # #306: o vapor, a fumaça e a tela acesa só enquanto o motor diz que a peça está em uso
	view.set_lit(store.interior.get("lights") if store.interior.get("lights") is Array else null) # #258: as luzes ligadas, como o motor diz


## #260: ao entrar numa casa o olhar vai para onde há espaço (a direção mais livre até a parede), não para a parede de nariz: só gira se o olhar de agora
## bate numa parede a menos de 1,6 célula; quem já entra olhando para dentro do cômodo não é mexido.

static func yaw_toward(direction: Vector2) -> float:
	return atan2(-direction.x, -direction.y)


## #225/#529: quem chega olha da porta para a rua; com a câmera atrás do corpo, à soleira ela fica colada à fachada e sobe a prumo
## (o corpo visto de cima). O olhar gira o mínimo (de 45 em 45°, até 90°) até a 3ª pessoa caber atrás do corpo na altura do ombro.
func arrival_yaw(direction: Vector2) -> float:
	arrival_direction = direction
	return behind_body_yaw(yaw_toward(direction))


## #529/#552: `yaw` girado o mínimo (pelos giros de `turns`) até a 3ª pessoa caber atrás do corpo seguido; sem ele, o próprio `yaw`.
func behind_body_yaw(yaw: float, turns: Array = ARRIVAL_TURNS) -> float:
	var body = world_view.npc_nodes.get(player_hud.npc_id) if world_view != null and player_hud != null else null
	if body == null or not is_instance_valid(body) or rig == null or rig.following != body:
		return yaw # a câmera ainda não segue o corpo (as caixas são as de perto dela): `_arrive` refaz com ele
	var eye: Vector3 = body.position + Vector3(0, rig.eye_height() + rig.shoulder_height(), 0)
	return free_yaw(eye, yaw, rig.pitch, rig.third_distance() * rig.third_scale, camera_blockers(), turns)


var arrival_direction := Vector2.INF ## #529: o rumo de quem chegou (o guia pode dizê-lo antes de o corpo estar desenhado; vale de novo quando ele estiver)


## O rumo mais perto de `yaw` em que a 3ª pessoa tem o braço livre na altura do olho (sem subir). #552: nenhum livre (beco, viela
## entre casas): o de menos subida e mais braço, não o próprio `yaw` (que podia ser o pior, a câmera a prumo sobre a cabeça).
static func free_yaw(eye: Vector3, yaw: float, pitch: float, length: float, boxes: Array, turns: Array = ARRIVAL_TURNS) -> float:
	var best := yaw
	var best_score := -INF
	for turn in turns:
		var plan: Dictionary = CameraRig.plan_third(eye, yaw + deg_to_rad(turn), pitch, length, boxes)
		var lift := float(plan.get("lift", 0.0))
		var arm := float(plan.get("arm", 0.0))
		if lift <= 0.0 and arm >= length * CameraRig.COMFORT and not plan.get("room", false):
			return yaw + deg_to_rad(turn)
		var score := arm - 2.0 * lift - (length if plan.get("room", false) else 0.0)
		if score > best_score + 0.001:
			best_score = score
			best = yaw + deg_to_rad(turn)
	return best


## Quem chega pela porta (#529): nunca de frente para ela (o W leva para a rua ou ao longo dela, não de volta para dentro).
const ARRIVAL_TURNS := [0.0, 45.0, -45.0, 90.0, -90.0]
## #552: quem volta ao corpo parado onde estava (Continuar, "Voltar como") não tem porta atrás: o círculo todo, de 22,5 em 22,5°.
const ANY_TURNS := [0.0, 22.5, -22.5, 45.0, -45.0, 67.5, -67.5, 90.0, -90.0, 112.5, -112.5, 135.0, -135.0, 157.5, -157.5, 180.0]


func face_into_room() -> void:
	if stage == null or not stage.active or rig == null or rig.mode == rig.ISO or player_hud == null:
		return
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node == null or not is_instance_valid(node):
		return
	var from := Vector2(node.global_position.x, node.global_position.z)
	var wanted: Vector2 = stage.interior_view.open_direction(from, rig.heading())
	if wanted != Vector2.ZERO:
		rig.yaw = yaw_toward(wanted)


## #260: V troca o modo das paredes da casa em que o corpo está (o aviso diz qual).
func cycle_walls() -> void:
	if stage == null or stage.interior_view == null or not stage.active:
		toasts.push("Sem paredes para cortar aqui: entre numa casa.")
		return
	var mode: int = stage.interior_view.cycle_wall_mode()
	toasts.push(String(stage.interior_view.WALL_MODE_TEXT[mode]))


## #260: o jogador mudou a velocidade do tempo: o relógio da tela relê o ritmo já (não extrapola o de antes).
func on_speed_changed() -> void:
	await clock_panel.refresh()


## #591: na gravação (`gameplay-reel.sh`) o motor anda k× o tempo real e o quadro do vídeo leva 1/k do tempo real: o relógio do cliente,
## que anda no tempo do jogo, divide o ritmo por k (`ReelSteps.pace`, 1 fora da gravação) e o mundo fica no tempo do vídeo.
static func hours_per_second(status: Dictionary) -> float:
	if status.get("playerSpeed") != null and int(status.playerSpeed) == 0:
		return 0.0 # #260: o jogador pausou: o relógio não corre
	if status.get("tickDeltaMs") != null and status.get("loopTicksPerSecond") != null:
		return float(status.tickDeltaMs) / 3600000.0 * float(status.loopTicksPerSecond) / DevSteps.ReelSteps.pace
	return float(status.get("ticksPerSecond", 1.0)) / DevSteps.ReelSteps.pace


func set_date_known(known: bool) -> void:
	if known != date_known:
		date_known = known
		_update_time_label()


func _update_time_label(status: Dictionary = {}) -> void:
	var s: Dictionary = status if not status.is_empty() else clock_panel.status
	if s.is_empty():
		return
	var date: Dictionary = day_cycle.shown_date(WorldTime.hours_f(s.get("atMs"))) # #535: dia e hora do mesmo relógio (no pulo o dia ficava para trás)
	var weather := Season.hud_text(store.climate) if store != null else ""
	# #557: o ano também sai da data mostrada (a partir de 1, `calendar_text.gd`) e do mesmo relógio do dia e da hora: na virada do ano,
	# no pulo, o `year` do status ficava para trás do "Mês 1 · Dia 1"
	var day: String = ("Ano %d · Mês %d · Dia %d" % [date.year, date.month, date.day]) if date_known else "Que dia é hoje?"
	var at := "" if day_cycle.steady else " · %s · %s" % [day_cycle.clock_text(), day_cycle.phase_name()] # #1466: no tempo corrido, só a data
	time_label.text = "%s%s%s" % [day, at, "  ⏸" if clock_paused(s) else ""] # #533: a estação e a temperatura foram para o clima (o relógio tem largura fixa)
	_show_weather()
	if player_frame != null: # #222: a hora do modo jogador, curta (dia, hora, fase e tempo)
		player_frame.set_clock("%s%s%s%s" % ["Dia %d" % date.day if date_known else "Dia ?", at,
			(" · " + weather) if weather != "" else "", player_suffix(s, player_frame.clock_state())])


## Tempo sob a câmera (AD-180): sol pelo nascer e pôr do motor, céu encoberto e o indicador do topo.
func _on_weather(weather: Dictionary) -> void:
	day_cycle.set_season(Season.season_key(store.climate) if store != null else "") # #452: a luz do sol pela estação do motor
	day_cycle.set_weather(weather)
	sky_life.set_weather(weather)
	ambience.set_weather(weather)
	last_weather = weather
	_show_weather()
	weather_label.tooltip_text = WeatherLook.tooltip(weather)
	weather_label.custom_minimum_size.x = weather_min_width(weather_label, weather) # #436: o estado do céu nunca corta no meio da palavra
	var alert := bool(weather.get("storm", false)) or bool(weather.get("heat_wave", false)) or bool(weather.get("cold_wave", false)) \
		or bool(weather.get("drought", false))
	weather_label.add_theme_color_override("font_color", Color("ffb070") if alert else Color("cfe3f0"))


func season_text() -> String:
	return Season.hud_text(store.climate) if store != null else ""


## #533: o clima da barra: estado do céu, depois "Verão · 24 °C" e o resto (sente, vento, chão); o que não couber vai na dica.
func _show_weather() -> void:
	var text := WeatherLook.hud(last_weather)
	var season := season_text()
	if season != "":
		var state := WeatherLook.state_text(last_weather) if text != "" else ""
		text = (state + " · " + season + text.trim_prefix(state)) if state != "" else season
	if weather_label.text != text:
		weather_label.text = text
	weather_label.visible = text != ""


## #436: a barra do topo encurta o tempo com reticências, mas o estado do céu ("sem chuva", "chuva forte") sempre cabe inteiro.
static func weather_min_width(label: Label, weather: Dictionary) -> float:
	if weather.is_empty():
		return 0.0
	var font: Font = label.get_theme_font("font")
	var size := label.get_theme_font_size("font_size")
	return ceilf(font.get_string_size(label.tr(WeatherLook.state_text(weather) + " · …"), HORIZONTAL_ALIGNMENT_LEFT, -1, size).x) + 2.0


func _exit_tree() -> void:
	_drop_fallen()
	SpeedFeel.detach(self) # #1361: a escala do mundo e o som abafado de quem corria não vão para o próximo mundo
	NpcActor.frozen = false # o estado pausado é do servidor, não deve vazar para o próximo mundo
	if cosmos != null:
		cosmos.shutdown()
	if sky_watch != null:
		sky_watch.close()


## #243: as árvores cortadas vêm do motor (`GET /world/trees`) a cada TREES_EVERY s (e logo que uma unidade de madeira sai); só vem e só
## reaplica nas malhas se a lista mudou (#1597). Nada por quadro além de somar o relógio.
const TREES_EVERY := 5.0
var _trees_clock := 0.0
var _trees_pending := false
var _trees_tag := "" ## #1597: a marca da lista que está desenhada


func refresh_trees() -> void:
	if _trees_pending or api == null or world_view == null or world_view.terrain == null:
		return
	_trees_pending = true
	_trees_clock = 0.0
	var response: Dictionary = await api.world_trees(_trees_tag)
	_trees_pending = false
	if not response.ok or not (response.body is Dictionary):
		return
	var list: Array = response.body.get("trees", [])
	var clear: Array = response.body.get("clear", []) if response.body.get("clear") is Array else []
	_trees_tag = response.etag
	world_view.terrain.apply_clear(clear) # #258: o motor diz onde não há árvore (quintal limpo, rua e calçada)
	world_view.terrain.apply_trees(list)


func _process(delta: float) -> void:
	_step_glide(delta)
	_step_fallen(delta)
	if speed_feel != null:
		speed_feel.step(delta)
	elif SpeedFeel.wanted(self):
		speed_feel = SpeedFeel.new(self)
	_trees_clock += delta
	if _trees_clock >= TREES_EVERY:
		refresh_trees()
		refresh_mines()
	if player_hud != null and player_hud.is_active:
		_player_view_effects()
	elif not _eye_hidden.is_empty() or _marked != -1:
		_player_view_effects()
	else:
		_cover_followed()
	if time_label != null and day_cycle != null:
		_update_time_label()
	_update_house_lights()
	_soundscape_clock += delta
	if _soundscape_clock >= Soundscape.EVERY and ambience != null:
		_soundscape_clock = 0.0
		ambience.place = Soundscape.read(self) # #540: o rio, as pessoas e a casa em volta do ponto de vista
		if sky_watch != null: # #904
			sky_watch.look()
	if world_view != null and rig != null:
		world_view.view_center = rig.target
		world_view.view_radius = rig.zoom_size * 1.5
		world_view.zoom_size = rig.zoom_size
		world_view.far_zoom = rig.zoom_size > 16.0
		world_view.bubble_zoom = store.kind == "World" and rig.zoom_size > rig.bubble_size
		world_view.set_lod(WorldView.lod_for(store.kind if not stage.active else "Interior", rig.zoom_size, rig.mode != rig.ISO))
		var iso_city: bool = store.kind == "City" and rig.mode == rig.ISO and not rig.build_view and not stage.active
		var open_wood: bool = iso_city or store.kind == "World" and rig.mode == rig.ISO and sky_watch != null and sky_watch.near(rig.target, rig.zoom_size * 0.35) # #904
		world_view.terrain.cut_view(rig.target if open_wood else Vector3.INF, rig.zoom_size, rig.yaw, rig.iso_pitch) # #448: copa que tapa o foco
		world_view.weather.shelter(_open_house_box()) # #540: não chove dentro da casa aberta
		world_view.weather.set_daylight(day_cycle.daylight())
		_update_air(delta)
		world_view.followed_npc = int(director.target.id) if director != null and String(director.target.get("kind", "")) == Registry.PERSON else -1
	if world_button != null:
		world_button.visible = store.kind == "City" and not stage.active
	if play_map != null:
		play_map.follow(delta)
	if minimap != null:
		minimap.set_camera_target(rig.target)
		if minimap.visible:
			_update_minimap_focus()
		ambience.set_daylight(day_cycle.daylight())
		world_view.fires.set_daylight(day_cycle.daylight()) # #869: o clarão nas janelas
		if stage != null:
			stage.set_daylight(day_cycle.daylight())
	if director != null:
		director.watch_step(delta)
		director.step(delta)
		indoors.step(delta)
		follow_label.text = director.label()
	selection.keep_name_clear()
	_hover_clock += delta
	if _hover_clock >= 0.07:
		_update_hover(_hover_clock)
		_hover_clock = 0.0


## #540: a caixa do prédio aberto em foco (vazia fora de casa).
func _open_house_box() -> AABB:
	if not stage.active or stage.covered_building < 0:
		if world_view.weather.ratio <= 0.0 or rig.mode == rig.ISO: # de cima a casa tem o telhado dela; sem chuva nem neve, nada a perguntar
			return AABB()
		return world_view.house_box_at(rig.target + Vector3(0, 0.3, 0)) # #1099: quem observa e segue alguém para dentro vê a casa cortada sem ela entrar em foco
	var node = world_view.buildings.nodes.get(stage.covered_building)
	return node.get_meta("box", AABB()) if node != null and is_instance_valid(node) else AABB()


## #225: o anel do minimapa: o corpo que você controla; sem corpo, a pessoa seguida (onde o diretor a achou por último).
func _update_minimap_focus() -> void:
	var body: Node3D = player_actor() if player_hud != null and player_hud.is_active else null
	if body != null:
		minimap.set_focus(body.position, true)
	elif director != null and String(director.target.get("kind", "")) == Registry.PERSON and director.last_point != Vector3.INF:
		minimap.set_focus(director.last_point, false)
	else:
		minimap.set_focus(Vector3.INF)


func _on_delta(envelope: Dictionary) -> void:
	store.apply_delta(envelope)


## #838: a fatia de uma recuperação (vários deltas no mesmo quadro): as telas são avisadas uma vez, no fim dela.
func _on_burst(on: bool) -> void:
	store.burst.hold(store, on)


## Todo evento entra na linha do tempo e vira aviso; com lugar, também marcador clicável no mapa. Crime só de registro
## (`recordOnly`) aparece como registro estruturado (autor, vítima, caso, desfecho), nunca com o texto narrado.
func _on_events(events: Array) -> void:
	var started := Time.get_ticks_usec()
	var ids: Array = []
	for raw in events:
		_local_event_id -= 1
		# obra de rua (AD-181) vem sem lugar: o marcador vai para as células da obra que o motor mandou nas ruas
		var event := RoadBook.place_event(Parse.event(raw, _local_event_id), store.roads, store.finished_works)
		registry.remember_event(event)
		toasts.record(registry.event_title(event)) # #222: acontecimento não vira aviso no meio da tela; a lista conta os novos
		world_view.events.add(event)
		multiverse.note(event)
		ids.append(int(event.id))
	if timeline != null:
		timeline.refresh() # AD-197p: no modo jogador ela mesma se esconde
	director.on_events(ids)
	FrameCost.add("events", started) # AD-189: diagnóstico do bench


## Snapshot ou delta fora do contrato congelado (`tests/contracts/shape.*.json`) é descartado pelo stream: em vez de ficar
## em "Conectando…" sem explicação, a faixa diz o primeiro campo divergente e o console guarda a lista.
func _on_contract_error(errors: Array) -> void:
	contract_errors = errors
	banner.text = "resposta do servidor fora do contrato (%d divergência%s): %s" % [errors.size(), "s" if errors.size() != 1 else "",
		String(errors[0]) if not errors.is_empty() else ""]
	banner.visible = true
	push_warning("contrato: " + ", ".join(errors.slice(0, 5)))


## Nomes vêm do escopo (`observable.name`, AD-170): só reaplica nos corpos da cena (sem paginar `GET /npcs`).
func _load_names() -> void:
	world_view.apply_names()
	if stage.active:
		stage.interior_view.apply_names(store.names)


## Linha do tempo e atalho N: câmera no lugar do evento e ficha aberta.
func goto_event(id: int) -> void:
	director.goto_event(id)
	_leave_space_for(id)


## #1376: com a vista do espaço na frente, a câmera do mapa está coberta: quem desce até o acontecimento é ela.
func _leave_space_for(id: int) -> void:
	if cosmos == null or not cosmos.active():
		return
	var event: Dictionary = registry.events.get(id, {})
	if bool(event.get("has_cell", false)):
		cosmos.visit(Grid.to_world(event.cell))
	elif not director.target.is_empty():
		cosmos.view.go_home() # #1465: sem lugar, mas com gente: a câmera do mapa já segue a pessoa
	elif not event.is_empty():
		cosmos.view.hud.say("Este acontecimento não tem um lugar no mapa.")


## #1465: a notícia do personagem leva ao lugar, se ele sabe onde foi; onde a pessoa está agora ele não sabe, e a tela não entrega.
func goto_news(event: Dictionary) -> void:
	if bool(event.get("has_cell", false)):
		director.release()
		rig.focus(Grid.to_world(event.cell) + Vector3(0.5, 0, 0.5))
	else:
		toasts.push("Você não sabe onde foi.")


func next_event() -> void:
	_leave_space_for(director.next_event())


func toggle_watch() -> void:
	director.set_watching(not director.watching)
	timeline.set_watching(director.watching)
	timeline.visible = true
	if director.watching and cosmos != null and cosmos.active():
		cosmos.view.go_world() # #1376: o que se assiste está no mapa


## Design de uma invenção (`/designs/{id}`), lido uma vez: o recipiente na mão e a peça no chão ganham forma e cor.
func request_design(id: int) -> void:
	if api.cached_design(id) != null:
		return
	var response: Dictionary = await api.design(id)
	if response.ok:
		world_view.items.rebuild()
		for npc_id in store.npcs:
			if int(store.npcs[npc_id].get("obs", {}).get("held", {}).get("design_id", -1)) == id:
				world_view.npcs.apply_observable(int(npc_id))


## Primeiro retrato na tela: a cortina abre devagar e, num jogo de verdade, as dicas da primeira vez começam.
## #552: quem entra num corpo (Continuar, início rápido) não vê o mapa do alto antes: a cortina fica até a chegada ao corpo a abrir.
func on_world_shown() -> void:
	if fresh_world:
		await enter_fresh_city()
		if settings != null and first_steps != null and DevSteps.parse(OS.get_cmdline_user_args()).is_empty():
			first_steps.start()
		return
	if arrival.has("view") and not resume_body:
		await return_to_view(arrival.view)
		return
	var back := "Voltando a %s…" % player_hud.npc_name if player_hud != null and player_hud.is_active else "Voltando ao seu personagem…"
	cover_entry(true, 0.35, back if resume_body else "") # #563: o corpo pode já ter voltado enquanto o mundo baixava
	if not (resume_body or quick_start):
		cover_entry(false, 0.6)
	if settings != null and first_steps != null and DevSteps.parse(OS.get_cmdline_user_args()).is_empty():
		first_steps.start()
		_tell_keys()


## #1308: o aviso das teclas que mudaram espera a cortina abrir e nenhuma janela à frente.
func _tell_keys() -> void:
	while is_inside_tree() and settings.keys_changed and (modal.active or first_steps.active() or curtain != null and curtain.visible):
		await get_tree().create_timer(0.25).timeout
	if is_inside_tree():
		keys_notice.offer()


## #537 (AD-401): o mundo recém-criado (Criar mundo do assistente) abre DENTRO da primeira vila, como o duplo clique, sob a cortina:
## a primeira tela é a vila inteira enquadrada, não o mapa-múndi onde ela era um quadrado claro quase invisível. Sem cidade (ou
## servidor lento além do prazo), a cortina abre onde estiver.
func enter_fresh_city() -> void:
	fresh_world = false
	var city_id: String = session.first_city_id()
	if city_id == "":
		cover_entry(false, 0.6)
		return
	var city_name := String(store.cities[city_id].get("name", ""))
	cover_entry(true, 0.35, "Chegando a %s…" % city_name if city_name != "" else "")
	var deadline := Time.get_ticks_msec() + int(ENTRY_WAIT_S * 1000.0)
	enter_scope("City", city_id) # sem await: a assinatura (com reconexão) não tem limite; a espera abaixo tem
	while (not _city_drawn(city_id) or world_view.staging) and Time.get_ticks_msec() < deadline:
		await get_tree().process_frame
	mark_entry("cidade")
	cover_entry(false, 0.6)


## #695: quem só assiste chega olhando para o mesmo ponto de onde saiu: o lugar é o mesmo, o tempo é outro. A cidade que ainda não
## existia fica de fora (a câmera olha o chão onde ela vai nascer).
func return_to_view(view: Dictionary) -> void:
	rig.yaw = view.yaw
	rig.target = view.target
	rig.set_zoom(view.zoom)
	if store.cities.has(view.city):
		var deadline := Time.get_ticks_msec() + int(ENTRY_WAIT_S * 1000.0)
		enter_scope("City", view.city) # sem await, como em `enter_fresh_city`
		while (not _city_drawn(view.city) or world_view.staging) and Time.get_ticks_msec() < deadline:
			await get_tree().process_frame
	cover_entry(false, 0.0)


# --- escopos (Session) ------------------------------------------------------

func enter_scope(kind: String, ref_id: String) -> void:
	await session.enter_scope(kind, ref_id)


func _on_snapshot(envelope: Dictionary) -> void:
	session.on_snapshot(envelope)


func release_observation() -> void:
	if ambience != null:
		ambience.hush()
		fire_sound.hush()
	if player_hud != null and player_hud.is_active: # #222: fechar o jogo ou voltar ao menu sai do personagem (senão o motor segue com
		await player_hud.logout()                    # o jogador presente e o mundo fica preso no tempo real)
	if conversation != null:
		await conversation.end_conversation()
	if observer != null:
		await observer.clear()


## #695: o mundo à vista já é o de chegada (nenhuma tela de carga nem cortina por cima)?
func on_stage() -> bool:
	return settled and not (loading != null and is_instance_valid(loading) and loading.visible) and not (curtain != null and curtain.visible)


func enter_building(building_id: int) -> void:
	await session.enter_building(building_id)


func exit_building() -> void:
	await session.exit_building()


func city_center() -> Vector3:
	return Session.center_of(session.built_area())


# --- seleção, inspetor e seguir ---------------------------------------------

func select_npc(id: int) -> void:
	selected_npc = id
	await inspector.inspect(Registry.ref(Registry.PERSON, id))
	if brain_panel.is_open:
		open_brain(id)


## Abre a ficha de qualquer entidade (pessoa vira também a selecionada: B, T, I e F agem sobre ela).
func inspect(entity: Dictionary) -> void:
	if entity.is_empty():
		return
	if String(entity.kind) == Registry.PERSON:
		await select_npc(int(entity.id))
	else:
		await inspector.inspect(entity)


func follow(entity: Dictionary) -> void:
	if not entity.is_empty():
		director.follow(entity)
		indoors.begin()
		if cosmos != null and cosmos.active():
			cosmos.view.go_world() # #1376: quem se segue está no mapa
		if player_hud != null:
			player_hud.collapse_notice() # #633: seguir alguém muda a cena: o aviso de "Sem personagem" recolhe


func unfollow() -> void:
	director.release()


func follow_selected() -> void:
	if selected_npc >= 0:
		follow(Registry.ref(Registry.PERSON, selected_npc))


## Onde a entidade está na cena agora (para "Ir até lá"); INF se não está desenhada.
func point_of(entity: Dictionary) -> Vector3:
	var id = entity.get("id")
	match String(entity.get("kind", "")):
		Registry.BUILDING:
			return world_view.building_center(int(id))
		Registry.CROP:
			return world_view.crops.positions.get(int(id), Vector3.INF)
		Registry.ANIMAL:
			return world_view.fauna.positions.get(int(id), Vector3.INF)
		Registry.FAUNA:
			return world_view.fauna.group_positions.get(String(id), Vector3.INF)
		Registry.LEAVING:
			return world_view.items.positions.get("leaving:%d" % int(id), Vector3.INF)
		Registry.ITEM:
			return world_view.items.positions.get("item:%d" % int(id), Vector3.INF)
		Registry.EVENT:
			var event: Dictionary = registry.events.get(int(id), {})
			return Grid.to_world(event.cell) + Vector3(0.5, 0, 0.5) if bool(event.get("has_cell", false)) else Vector3.INF
		Registry.STREET:
			var cell := Registry.street_cell(String(id))
			return Grid.to_world(cell) if store.roads.has(cell) else Vector3.INF
		Registry.WORK: # AD-193: o canteiro da obra, senão a célula do lote
			var work = store.works.get(int(id))
			if work == null:
				return Vector3.INF
			var at: Vector3 = world_view.building_center(int(work.building_id)) if int(work.building_id) >= 0 else Vector3.INF
			return at if at != Vector3.INF else Grid.to_world(work.cell)
		Registry.WELL:
			return world_view.wells.positions.get("well:%d" % int(id), Vector3.INF)
	return Vector3.INF


func focus_point(point: Vector3) -> void:
	if point != Vector3.INF:
		rig.focus(point)
		if cosmos != null:
			cosmos.visit(point) # #1376


func _highlight(id: int) -> void:
	selected_npc = id
	world_view.highlight_npc(id)


## Profissão e idade chegaram com a ficha: o corpo do NPC na cena (e no interior aberto) usa o modelo.
func _apply_model(id: int, profession: int, age_years: float) -> void:
	for actor in [world_view.npc_nodes.get(id), stage.interior_view.occupant_nodes.get(id)]:
		if actor != null:
			actor.apply_model(catalog, profession, age_years)


## NPC em foco mudou de ação: toca o som do catálogo (só o selecionado, para não virar barulho de multidão).
## #956: o motor moveu o corpo do jogador: se foi sem ordem dele (o livre-arbítrio), a posição na tela é relida.
func _on_engine_moved(id: int, _from: Vector2i, to: Vector2i, _action: int) -> void:
	if player_hud != null and player_hud.is_active and id == player_hud.npc_id:
		player_hud.engine_at(to)


## #956: o que o motor diz do poder do corpo do jogador (no ar, disparando): quem se desloca por poder próprio não saiu do lugar sem querer.
func _on_body_observed(id: int) -> void:
	if player_hud != null and player_hud.is_active and id == player_hud.npc_id and store.npcs.has(id):
		player_hud.note_power(store.npcs[id].get("power", {}))


## #956: o corpo já está longe demais para andar até lá na tela: corta a cena (a cortina cobre e abre) e diz o que houve.
func _on_body_carried(text: String) -> void:
	cover_entry(true, 0.35, text)
	cover_entry(false, CARRIED_CUT_S)
	toasts.push(text)


const CARRIED_CUT_S := 0.8


func _on_focus_action(id: int, _from: Vector2i, _to: Vector2i, action: int) -> void:
	if id == selected_npc:
		ambience.play_action(action)


func describe_hit(meta: Dictionary) -> String:
	return selection.describe(meta)


func nearest_npc(screen_position: Vector2, max_distance: float = 32.0) -> int:
	return selection.nearest_npc(screen_position, max_distance)


## #436: abriu uma janela: a dica sai e fica fora até o mouse andar (HOVER_HOLD_PX) do ponto onde estava.
const HOVER_HOLD_PX := 4.0
var _hover_hold := Vector2.INF


func hold_hover() -> void:
	if tooltip != null:
		tooltip.visible = false
	_hover_hold = get_viewport().get_mouse_position() if is_inside_tree() else Vector2.ZERO


## A dica segue presa (true) enquanto o mouse não sair do ponto em que a janela abriu; ao sair, solta de vez.
func hover_held(mouse: Vector2) -> bool:
	if _hover_hold == Vector2.INF:
		return false
	if mouse.distance_to(_hover_hold) <= HOVER_HOLD_PX:
		return true
	_hover_hold = Vector2.INF
	return false


func _update_hover(delta: float) -> void:
	if player_mode or (cosmos != null and cosmos.active()): # AD-197p: a mira diz o que o E alcançaria; a dica grande do espectador não aparece
		tooltip.visible = false
		return
	if underground != null and underground.is_open(): # #308: o painel do corte diz o que está sob o mouse
		tooltip.visible = false
		return
	selection.update_hover(delta)


## Clique simples abre a ficha; duplo clique entra (prédio ou cidade).
func _pick(screen_position: Vector2, double_click: bool) -> void:
	selection.pick(screen_position, double_click)


func _show_city_summary(city_id: String) -> void:
	await inspector.inspect(Registry.ref(Registry.CITY, city_id))


# --- janelas (WindowRouter) -------------------------------------------------

func _info_windows() -> Array:
	return [brain_panel, narrative, economy, technology, society, admin_window]


## #1190: a lista de pessoas (L); aberta pelo menu, o foco vai para ela: quem está no controle ou no teclado já anda pelos nomes.
func toggle_people(focus: bool = false) -> void:
	world_window.toggle("people")
	if not list_panel.visible:
		return
	if list_panel.rows.is_empty():
		await list_panel.load_page()
	if focus and list_panel.visible:
		list_panel.focus_list()


func toggle_minimap() -> void: # #222: o de quem observa, sob demanda (K)
	minimap_wanted = not minimap_wanted
	minimap.visible = minimap_wanted


## Compatibilidade com quem pedia "só uma": agora as janelas convivem; `keep` só vem para a frente.
func _exclusive(keep) -> void:
	if keep != null:
		router.opened(keep)


func size_windows() -> void:
	for window in _info_windows():
		window.custom_minimum_size.y = 0.0 if window.has_method("preferred_height") else WindowRouter.MIN_HEIGHT # #643: a do tamanho do conteúdo não tem piso
	router.layout()


func _show_technologies(culture_id: int) -> void:
	await technology.show_culture(culture_id)
	router.opened(technology)


func open_brain(id: int) -> void:
	await brain_panel.open(id)
	router.opened(brain_panel)


func _toggle_admin() -> void:
	if not admin_enabled:
		return
	if admin_window.is_open:
		admin_window.close()
		router.closed(admin_window)
	else:
		admin_window.open()
		router.opened(admin_window)


## Mostra o botão de tecnologias só se a cultura do NPC selecionado sabe, tem ou já perdeu algo (#175).
func _probe_technologies(culture_id: int) -> void:
	var response: Dictionary = await api.technologies(culture_id)
	if culture_id == npc_panel.culture_id:
		npc_panel.has_technologies = response.ok and not response.body.is_empty() and npc_panel.lod != 2


func open_treasury(city_id: String) -> void:
	if city_id != "":
		var name: String = city_panel.city_name if city_panel.city_id == city_id and city_panel.city_name != "" else registry.title_of(Registry.ref(Registry.CITY, city_id)) # #643: o nome da cidade pedida, mesmo sem a ficha dela aberta
		await economy.show_treasury(city_id, name)
		router.opened(economy)


func open_trades(workplace_id: int) -> void:
	if workplace_id >= 0:
		await economy.show_trades(workplace_id, registry.title_of(Registry.ref(Registry.WORKPLACE, workplace_id)))
		router.opened(economy)


func open_biography(id: int) -> void:
	await narrative.show_biography(id, registry.person_name(id))
	router.opened(narrative)


func open_chronicle(city_id: String) -> void:
	if city_id != "":
		await narrative.show_chronicle(city_id, city_panel.city_name)
		router.opened(narrative)


func open_beliefs(city_id: String) -> void:
	if city_id != "":
		await narrative.show_beliefs(city_id, city_panel.city_name)
		router.opened(narrative)


func open_city_history(city_id: String) -> void:
	if city_id != "":
		await society.show_city(city_id, city_panel.city_name)
		router.opened(society)


func _toggle_reports() -> void:
	if narrative.is_open and narrative.mode == "reports":
		narrative.close()
		router.closed(narrative)
	else:
		narrative.show_reports()
		router.opened(narrative)


func _toggle_brain() -> void:
	if brain_panel.is_open:
		brain_panel.close()
		router.closed(brain_panel)
	elif selected_npc >= 0:
		open_brain(selected_npc)


# --- jogador, conversa, criação ---------------------------------------------

## Encarna o NPC (atalho I): o servidor decide se pode; a câmera passa a segui-lo.
func incarnate(id: int) -> void:
	if spectating:
		toasts.push("Você está só assistindo. Desligue o modo espectador para jogar.")
		return
	await resume_for_play()
	if await player_hud.incarnate(id, registry.person_name(id)):
		mark_entry("incarnate")
		if stage != null and stage.active:
			player_hud.sync_pose() # #1243: com a casa da pessoa anterior em foco, ninguém mais perguntaria onde este corpo está
		if player_actor() != null:
			await clock_panel.refresh() # #256: com jogador o ritmo muda; o relógio da tela relê já, não extrapola o ritmo velho até o próximo ciclo
			await _drive(id)
			return
		# #552: o corpo não está desenhado (Continuar, "Voltar como": o personagem próprio volta ao mundo agora; ou está em outra cidade).
		# O painel da volta (#63) abre e pausa o mundo: o delta que o traria não chega. Mesma chegada do Criar e entrar, no mesmo quadro.
		cover_entry(true, 0.35, "Voltando a %s…" % player_hud.npc_name)
		_seeking_body = true
		clock_panel.refresh() # #256
		var city_id := await _body_city(id)
		mark_entry("cidade_do_corpo")
		await _arrive(id, city_id)
		await _load_powers(id)


## #552: a cidade em que o corpo está agora (o motor o devolveu ao mundo onde estava); "" fora de cidade ou sem resposta.
func _body_city(id: int) -> String:
	api.invalidate_npc(id)
	var detail: Dictionary = await api.npc_detail(id)
	if not detail.ok or not detail.body is Dictionary or not detail.body.get("currentScope") is Dictionary:
		return ""
	var scope: Dictionary = detail.body.currentScope
	if int(scope.get("kind", 0)) != 1 or not scope.get("cityId") is Dictionary:
		return ""
	return String(scope.cityId.get("value", ""))


## #273: Continuar devolve o corpo: a identidade local (sessão do servidor, #271) já volta ao mesmo jogador; aqui se reencarna o NPC da última sessão neste mundo. Se ele não existe mais ou não aceita, segue sem corpo (o jogador escolhe).
## #552: a cortina da abertura do mundo segue fechada até o corpo estar enquadrado (ou abre aqui, se não houver corpo a devolver).
## #563/#536: `resume_body` só cai no fim, como o `quick_start`: a tela de carga sai com o terreno desenhado, às vezes com o corpo ainda
## a caminho, e o mundo que aparece nessa hora (`on_world_shown`) não pode abrir a cortina (abria sem figura, do alto).
func enter_last_body() -> bool:
	var entered := await _enter_last_body()
	if entered:
		await _houses_around()
	resume_body = false
	cover_entry(false)
	return entered


func _enter_last_body() -> bool:
	if _resume_job.is_empty() or (_resume_job.done and int(_resume_job.id) < 0):
		_resume_early() # sem o adiantamento do `start` (ou sem corpo lembrado então): procura agora
	var job: Dictionary = _resume_job
	while not job.done:
		await get_tree().process_frame
	_resume_job = {}
	if job.id < 0:
		return false
	select_npc(job.id) # #563: a ficha da pessoa chega quando chegar; a chegada ao corpo não a espera
	if not job.entered:
		return false
	if player_actor() != null: # o corpo já está desenhado (fora de cidade, no mapa do mundo)
		_seeking_body = false
		await _drive(job.id)
		return true
	cover_entry(true, 0.35, "Voltando a %s…" % player_hud.npc_name)
	await _arrive(job.id, job.city)
	await _load_powers(job.id)
	return player_hud.is_active


var _resume_job := {} ## #563: o Continuar adiantado: {done, id, entered, city, asked}
const RESUME_HOLD_MS := 1500 ## #563: o máximo que o desenho do mundo espera o Continuar pedir a cidade do corpo


## #563: desenhar o mundo prende o quadro (1–1,7 s na metrópole) e, com ele, as respostas que o Continuar espera: se o corpo ainda não
## voltou, a volta, a cidade dele e o pedido do snapshot dela ficavam para depois do desenho (a cortina passava de 4 s). O desenho
## espera o pedido da cidade sair (ou o Continuar acabar sem corpo), no máximo RESUME_HOLD_MS; a cidade então baixa durante o desenho.
func _hold_world_for_body() -> void:
	if _resume_job.is_empty():
		return
	var job: Dictionary = _resume_job
	var until := Time.get_ticks_msec() + RESUME_HOLD_MS
	while not job.done and not job.asked and Time.get_ticks_msec() < until:
		await get_tree().process_frame


## #563: o Continuar sem espera em série. Enquanto o snapshot do mundo baixa e é desenhado (sob a tela de carga, que cobre tudo), o
## corpo lembrado já volta ao mundo (`incarnate`), a cidade em que ele está é lida (`/npcs/{id}`) e o snapshot dela já é pedido; quando
## o mundo termina, a cidade chega quase junto. Antes era tudo depois do mundo, em série, com a lista de 200 pessoas (`npc_page`, só
## pelo nome) e a ficha da pessoa (`select_npc`) no meio: 5–10 s de cortina. O nome vem da ficha dela (uma pessoa, não uma página).
## A cidade só pode ser pedida depois do `incarnate`: o personagem próprio sai do mundo no logout e volta nele (AD-366).
func _resume_early() -> void:
	var job := {"done": false, "id": -1, "entered": false, "city": "", "asked": false}
	_resume_job = job
	var mine := _starts
	var until := Time.get_ticks_msec() + int(ENTRY_WAIT_S * 1000.0)
	while not _world_named and mine == _starts and Time.get_ticks_msec() < until:
		await get_tree().process_frame # a chave do mundo (`/world/info`) diz qual corpo foi lembrado
	if mine != _starts:
		job.done = true
		return
	var id: int = int(arrival.npcId) if not arrival.is_empty() else _body_to_resume()
	if not arrival.is_empty() and settings != null and settings.has_method("mark_guide_seen"):
		settings.mark_guide_seen("guide:" + player_hud.world_key) # #695: quem atravessou já sabe quem é: o guia da primeira posse não abre
	if id >= 0:
		job.id = id
		if spectating:
			toasts.push("Você está só assistindo. Desligue o modo espectador para jogar.")
		else:
			_seeking_body = true # a busca do corpo sumido espera a chegada (`_arrive`)
			# juntos: o nome (a ficha da pessoa), a sessão do jogador e o relógio (o motor só aceita o corpo com o tempo andando)
			await all_of([_name_of.bind(id), player_hud._ensure_session, _clock_for_play])
			job.entered = await player_hud.incarnate(id, registry.person_name(id))
			var own: int = int(player_hud.own_character.get("id", -1))
			if not job.entered and arrival.is_empty() and own >= 0 and own != id: # #1442: a pessoa possuída já não pode ser: o personagem próprio, sim
				id = own
				job.id = own
				await _name_of(own)
				job.entered = await player_hud.incarnate(own, registry.person_name(own))
			if job.entered:
				mark_entry("incarnate")
				if session.first_snapshot:
					cover_entry(true, 0.35, "Voltando a %s…" % player_hud.npc_name)
				clock_panel.refresh() # #256: com jogador o ritmo muda
				job.city = await _body_city(id)
				mark_entry("cidade_do_corpo")
				if job.city != "" and not _city_drawn(job.city):
					stream.prefetch("City", job.city, id if has_node("VeilSync") else -1) # #1371
					job.asked = true
			else:
				_seeking_body = false
	job.done = true


## #1442: quem o Continuar devolve: a pessoa que o jogador possuía de propósito ao fechar; senão o personagem dele neste mundo, como o
## servidor diz; e a lembrança deste computador só quando ele não tem personagem aqui.
func _body_to_resume() -> int:
	var kept: Dictionary = settings.world_body(player_hud.world_id) if settings != null and settings.has_method("world_body") else {}
	if bool(kept.get("chosen", false)):
		return int(kept.npc)
	if not player_hud.own_character.is_empty():
		return int(player_hud.own_character.id)
	if not kept.is_empty():
		return int(kept.npc)
	return settings.body_of(player_hud.world_key) if settings != null and settings.has_method("body_of") else -1


func _name_of(id: int) -> void:
	var detail: Dictionary = await api.npc_detail(id)
	if detail.ok and detail.body is Dictionary and String(detail.body.get("name", "")) != "":
		store.names[id] = String(detail.body.name)
		preload("res://lang/lang.gd").person(store.names[id]) # #1373


func _clock_for_play() -> void:
	if clock_panel.status.is_empty():
		await clock_panel.refresh() # o `start` também o lê (depois do calendário); aqui só para não esperar o calendário
	await resume_for_play()


## #256: início rápido: entra no corpo da primeira pessoa da família autorada (a de menor id: o motor numera pela ordem em que as
## pessoas da casa são criadas), no modo de posse do jogador (plena com o token de admin, comum sem ele). O G troca para a outra.
func enter_first_of_family() -> bool:
	if quick_npc < 0 and not player_hud.own_character.is_empty():
		quick_npc = int(player_hud.own_character.id) # #1442: quem já tem personagem neste mundo entra nele, não em alguém da casa
	var page: Dictionary = await api.npc_page("", 0, 50, "")
	var first := -1
	var first_name := ""
	if page.ok and page.body is Dictionary:
		for item in page.body.get("items", []) if quick_npc < 0 else []:
			var id := int(item.id.value)
			if first < 0 or id < first:
				first = id
				first_name = String(item.name)
	if quick_npc >= 0:
		first = quick_npc
		await _name_of(first)
	elif first >= 0:
		store.names[first] = first_name
		preload("res://lang/lang.gd").person(first_name) # #1373
	if first >= 0:
		await select_npc(first)
		await incarnate(first)
	if player_hud.is_active:
		await _houses_around()
	quick_start = false
	cover_entry(false) # #552: a cortina da abertura esperou o corpo (ou não há ninguém a encarnar)
	quick_entered = true
	quick_entry_done.emit()
	return first >= 0 and player_hud.is_active


## #222: quem vai jogar quer o tempo correndo: com o mundo pausado e o relógio nas mãos (jogo local, admin), o tempo volta a andar
## antes de encarnar ou criar; sem o relógio, o motor recusa e o aviso diz o porquê.
func resume_for_play() -> void:
	if clock_panel == null or not clock_panel.can_control:
		return
	var status: Dictionary = clock_panel.status
	if status.has("isPaused") and bool(status.isPaused) and status.get("awaitsEntry") != true: # à espera de quem entra, é a entrada que solta o tempo
		await clock_panel.command("resume")
		toasts.push("O tempo voltou a correr para você jogar.")


## AD-197q: abre o criador de personagem (a pessoa nova sai do agregado de uma cidade, pelo motor).
func open_creator() -> void:
	if spectating:
		toasts.push("Você está só assistindo. Desligue o modo espectador para entrar como pessoa nova.")
		return
	if player_hud.is_active:
		toasts.push("Você já controla alguém: saia do personagem antes de entrar como pessoa nova.")
		return
	await resume_for_play() # #222: o criador cria pelo motor, que recusa com o mundo pausado
	creator.reveal()
	router.opened(creator) # #222: janela central sobre a tela toda (fora do encaixe); Esc a fecha como as demais
	hold_for_creator()
	await creator.open()


var power_gift ## #1368: a janela de dar e tirar poder; nasce na primeira vez que se abre


func open_powers(id: int, who: String, take: bool = false) -> void:
	if power_gift == null:
		power_gift = load("res://Scenes/creator/power_gift.gd").new()
		power_gift.api = api
		power_gift.before = resume_for_play
		wide_ui.add_child(power_gift)
		router.floating[power_gift] = true
		power_gift.closed.connect(func(): router.closed(power_gift))
		power_gift.changed.connect(_on_powers_given)
		modal.watch(power_gift)
	router.opened(power_gift)
	await power_gift.open(id, who, take)


## O mundo pode ter ganhado a aparência do poder junto com ele: ela é lida de novo, e quem está no corpo já fica com o painel.
func _on_powers_given(id: int) -> void:
	api.invalidate_npc(id)
	await PowerWire.load_into(self, _starts)
	if player_hud != null and player_hud.is_active and player_hud.npc_id == id:
		await _load_powers(id)
	if inspector != null and inspector.is_open():
		await inspector.refresh(true)


## #63 (Fase 25 task 6): liga ou desliga o modo espectador. Ligado, não há como encarnar nem criar pessoa (nada vai a /players/*) e a
## faixa diz que se vê a verdade do mundo. Quem controla alguém sai antes: assistir não pode deixar um corpo preso.
func set_spectating(on: bool) -> bool:
	if on and player_hud.is_active:
		toasts.push("Saia do personagem antes de só assistir.")
		return false
	spectating = on
	if spectator_banner != null:
		spectator_banner.visible = on
	if inspector != null:
		inspector.update_actions() # #1190: quem só assiste tem "Seguir" como ação principal
	return true


## #225: enquanto a pessoa é montada o mundo espera (no reteste o criador aberto deixou correr do Dia 5 16:23 ao Dia 8 06:00). A pausa de
## admin não serve (o motor recusa criar com o mundo pausado); a pausa de popup do jogador (#240) para o laço e aceita os comandos do
## criador. Ela precisa do canal do jogador: a sessão é aberta aqui, como o criador faria no primeiro pedido.
func hold_for_creator() -> void:
	if popup_hold == null:
		return
	if not creator.closed.is_connected(_on_creator_closed):
		creator.closed.connect(_on_creator_closed)
	popup_hold.set_reason("creator", true)
	if player_hud != null:
		await player_hud._ensure_session()


func _on_creator_closed() -> void:
	if popup_hold != null:
		popup_hold.set_reason("creator", false)


## AD-197q: entrou como pessoa nova: a cidade dela, o corpo que o motor materializou e a 3ª pessoa, como ao encarnar.
## #529: a cortina cobre a cidade do fechar do criador até o corpo novo estar desenhado e a 3ª pessoa enquadrada nele (o 1º quadro já é o
## do Continuar). Enquanto isso a busca do corpo sumido (`_seek_body`, `_follow_body_scope`) espera: ela pedia outro escopo no meio da
## assinatura da cidade (que então nunca chegava: corpo invisível nas cidades de mapa grande). A espera tem teto (servidor lento).
func _on_created(id: int, name: String, city_id: String) -> void:
	cover_entry(true, 0.35, "Entrando como %s…" % name) # no mesmo quadro em que o criador fecha: nenhum quadro da câmera sem corpo
	_seeking_body = true
	arrival_direction = Vector2.INF # o rumo é o desta chegada (o guia o diz já)
	_on_creator_closed() # #225: entrou: o mundo volta a andar (agora em tempo real)
	store.names[id] = name
	preload("res://lang/lang.gd").person(name) # #1373
	clock_panel.refresh() # #256
	await _arrive(id, city_id)
	await _load_powers(id)
	if player_hud.power_play != null: # #1368: criada com poder: a aparência dele (o rastro, as formas) entrou no mundo com ela
		await PowerWire.load_into(self, _starts)


## #529/#552: a chegada ao corpo sob a cortina (Criar e entrar, Continuar, "Voltar como"): a cidade dele desenhada, o corpo no desenho e a
## 3ª pessoa atrás dele, e só então a cortina abre. Quem chama já cobriu a tela e segurou a busca do corpo sumido (`_seeking_body`).
func _arrive(id: int, city_id: String) -> void:
	var deadline := Time.get_ticks_msec() + int(ENTRY_WAIT_S * 1000.0)
	if city_id != "" and not _city_drawn(city_id):
		if session.world_ref != ["City", city_id]:
			enter_scope("City", city_id) # sem await: a assinatura (com reconexão) não tem limite; a espera abaixo tem
		while not _city_drawn(city_id) and Time.get_ticks_msec() < deadline:
			await get_tree().process_frame
		mark_entry("cidade")
	await materialize_body(id, city_id, deadline)
	mark_entry("corpo")
	_seeking_body = false
	_body_missing_since = -1
	_take_body(id)
	var own := player_actor()
	if own != null:
		# o guia chegou antes do corpo (Criar e entrar): o rumo dele; senão o olhar de agora. Com o corpo desenhado (e as caixas em volta
		# dele), o olhar acha o braço livre atrás do corpo, ainda sob a cortina: a vista nasce já nesse rumo
		rig.yaw = arrival_yaw(arrival_direction) if arrival_direction != Vector2.INF else behind_body_yaw(rig.yaw, ANY_TURNS)
		rig.follow(own)
	cover_entry(false)
	mark_entry("aberta")
	report_entry()


## #563: medida da entrada (só diagnóstico, impressa com `--steps`): segundos desde o `_ready` até cada etapa, e o custo dos quadros
## que aplicam os snapshots (FrameCost). A cortina abre em `aberta`; o 1º quadro descoberto é o seguinte.
var entry_t0 := -1
var entry_marks := PackedStringArray()


func mark_entry(step: String) -> void:
	if entry_t0 >= 0:
		entry_marks.append("%s=%.2f" % [step, (Time.get_ticks_msec() - entry_t0) / 1000.0])


func report_entry() -> void:
	if entry_t0 < 0:
		return
	entry_t0 = -1
	if DevSteps.parse(OS.get_cmdline_user_args()).is_empty():
		return
	var applied := PackedStringArray()
	for stage in ["snapshot.World", "snapshot.City", "snapshot.after"]:
		if FrameCost.usec.has(stage):
			applied.append("%s=%.0fms/%d" % [stage, FrameCost.usec[stage] / 1000.0, FrameCost.count[stage]])
	print("entrada: %s | %s" % [" ".join(entry_marks), " ".join(applied)])


const ENTRY_WAIT_S := 15.0 ## #529: o máximo que a cortina espera a cidade e o corpo (servidor lento ou fora); depois abre e o `follow_director` prende o corpo quando chegar


func _city_drawn(city_id: String) -> bool:
	return store.kind == "City" and String(store.city.get("id", "")) == city_id


## #529: a pessoa recém-criada só viria no próximo delta da cidade, mas o guia da primeira posse abre logo e pausa o mundo (#240): sem
## tick não há delta e o corpo não chegava (câmera no alto, `sem_figura` em 100% dos quadros). O snapshot é projetado do estado de agora
## (já com a pessoa): reassinar a cidade desenhada a traz já, e a espera acaba no snapshot ou no prazo. O boneco nasce na hora, fora da
## fila de nascer por fatias.
func materialize_body(id: int, city_id: String, deadline: int) -> void:
	if world_view.npc_nodes.get(id) != null:
		return
	if not store.npcs.has(id) and city_id != "" and _city_drawn(city_id) and Time.get_ticks_msec() < deadline:
		var arrived := [false]
		stream.snapshot_received.connect(func(_envelope): arrived[0] = true, CONNECT_ONE_SHOT)
		stream.subscribe("City", city_id) # sem await: a espera abaixo tem limite, a assinatura (com reconexão) não
		while not arrived[0] and not store.npcs.has(id) and Time.get_ticks_msec() < deadline:
			await get_tree().process_frame
	if world_view.npc_nodes.get(id) == null and store.npcs.has(id):
		world_view.npcs.spawn(store.npcs[id])


## #529: a cortina da entrada (a mesma que abre o mundo) cobre já e abre suave. #552: abrir a que já está aberta (ou abrindo) não faz
## nada; cobrir interrompe a abertura em curso (a do mundo, ao chegar o 1º retrato), senão ela abria por cima da chegada ao corpo.
func cover_entry(on: bool, seconds: float = 0.35, text: String = "") -> void:
	if curtain == null:
		return
	if on and curtain_label != null:
		curtain_label.text = text
	var opening := _curtain_tween != null and _curtain_tween.is_valid()
	if not on and (opening or not curtain.visible):
		return
	if opening:
		_curtain_tween.kill()
	if on:
		curtain.visible = true
		curtain.modulate.a = 1.0
		return
	_curtain_tween = curtain.create_tween()
	_curtain_tween.tween_property(curtain, "modulate:a", 0.0, seconds)
	_curtain_tween.tween_callback(func(): curtain.visible = false)


var _curtain_tween: Tween


## O corpo encarnado: a câmera o segue em 3ª pessoa e o HUD mostra os poderes que ele porta.
func _drive(id: int) -> void:
	_take_body(id)
	if multiverse != null:
		multiverse.watch_date()
	await _load_powers(id)


func _take_body(id: int) -> void:
	selected_npc = id
	if toasts != null and clock_panel != null and player_hud.first_realtime_notice(): # #535: só na 1ª entrada em cada mundo
		player_hud.say_when_time_runs(realtime_notice(clock_panel.status)) # #225: a troca para o tempo real; #634: só com o tempo correndo
	# AD-197d: encarnado, 3ª pessoa (C troca para a 1ª); espectador e admin seguem na isométrica. #529: o modo vem ANTES de seguir o corpo:
	# na isométrica o `follow` do rig não enquadra, e a troca de modo depois partia a vista do ponto do observador (a câmera deslizava da
	# cidade até o corpo nos primeiros quadros). Com o modo já posto, o `follow` vai direto ao braço da 3ª pessoa atrás do corpo.
	rig.set_mode(rig.THIRD)
	follow(Registry.ref(Registry.PERSON, id))
	# AD-197s: sem corpo desenhado (só se `materialize_body` esgotou a espera) a câmera do jogador fica no alto e `follow_director` a
	# prende ao corpo, já no enquadramento certo, no quadro em que ele chegar
	var body = world_view.npc_nodes.get(id)
	if body != null:
		body.driven = true
		body.set_self(true) # AD-197p: sem nome, ação nem anel sobre o próprio corpo
		rig.follow(body) # já com o corpo na mão: o enquadramento nasce nele
		_one_figure(id, body)


## #1442: na travessia a casa pode abrir antes de o corpo ser desenhado, e então o desenha como morador; quando a figura da rua chega, a casa a
## adota e desmancha a dela. Sem isto ficavam duas: a segunda seguia o jogador pela casa.
func _one_figure(id: int, body: Node3D) -> void:
	if stage != null and stage.active and stage.interior_view.occupant_nodes.has(id) and player_hud.is_active and player_hud.npc_id == id:
		stage.interior_view.adopt_switched(id, body, player_hud.floor_level)


func _load_powers(id: int) -> void:
	var detail: Dictionary = await api.npc_detail(id) # AD-196: os poderes que o NPC porta viram botões do HUD
	if detail.ok and detail.body is Dictionary and (not player_hud.is_active or player_hud.npc_id == id): # trocou de corpo enquanto a ficha vinha
		player_hud.set_powers(detail.body.get("powerIds", []))


## #252 (sandbox do casal): trocou de corpo. O motor soltou a pessoa de antes SEM fazê-la sumir (ela volta à vontade dela e a figura segue
## no mundo, só deixa de ser a conduzida) e agora conduzimos a outra. A câmera desliza da primeira figura até a segunda (um ponto de apoio
## que anda entre as duas) e só então segue o corpo novo: sem corte seco, sem segundo jogador.
const SWITCH_GLIDE_S := 0.8
const SWITCH_FRAME_HOLD_S := 1.6 ## #261: quanto o enquadramento de cena segura depois do deslize da troca (a câmera a prumo mostra o corpo novo por cima das paredes)
var _switch_frame_left := -1.0
var _glide_t := -1.0 ## segundos desde o início do deslize (< 0: sem deslize)
var _glide_from := Vector3.ZERO
var _glide_anchor: Node3D = null


## #263: o corpo conduzido saiu para o turno (fora do mapa) ou voltou: a figura some e volta (o motor a tira das telas; o corpo do jogador o app guarda de propósito, #249).
## #267: todos da casa no trabalho: a cena clara (o aviso com a volta e o pulo) e a câmera sobre a casa; quando alguém volta, a câmera volta ao corpo.
func _on_both_away(on: bool, text: String) -> void:
	player_frame.set_both_away(on, text)
	if rig == null:
		return
	if on:
		var home := _home_center()
		if home != Vector3.INF:
			rig.set_build_view(true, home, 14.0, 0.0)
	else:
		rig.set_build_view(false)


## O centro da casa do corpo conduzido (a caixa do prédio no mundo), ou INF sem casa à vista.
func _home_center() -> Vector3:
	var home_id: int = player_hud.home_building if player_hud != null else -1
	var node = world_view.buildings.nodes.get(home_id) if home_id >= 0 else null
	if node == null or not is_instance_valid(node):
		return Vector3.INF
	var box: AABB = node.get_meta("box", AABB())
	return box.position + box.size / 2.0


func _on_player_away(away: bool, id: int) -> void:
	for actor in [world_view.npc_nodes.get(id), stage.interior_view.occupant_nodes.get(id) if stage != null else null]:
		if actor != null and is_instance_valid(actor):
			actor.show_if(not away) # #782: fora do desenho pelo pulo, o véu não o traz de volta no meio do turno


func _on_player_switched(old_id: int, new_id: int) -> void:
	clock_panel.refresh() # #256: o ritmo do relógio é relido na hora da troca
	_switch_frame_left = SWITCH_GLIDE_S + SWITCH_FRAME_HOLD_S # #261: a troca enquadra o interior de cima (parede cortada) até o corpo novo assentar: nunca atrás de parede
	rig.set_scene_framing(true)
	var old_node = world_view.npc_nodes.get(old_id)
	if old_node == null and stage != null and stage.active:
		old_node = stage.interior_view.occupant_nodes.get(old_id)
	if stage != null:
		stage.interior_view.release_guided() # a figura adotada pela casa volta a ser só do mundo
		var new_node = world_view.npc_nodes.get(new_id)
		if stage.active and new_node != null and is_instance_valid(new_node):
			stage.interior_view.adopt_switched(new_id, new_node, player_hud.floor_level) # #261: a casa adota o corpo novo (as paredes passam a cortar para ele)
	_glide_from = rig.target
	unfollow() # o diretor de seguir ainda tem a pessoa de antes: sem solta-la, ele puxaria a câmera de volta ao quadro seguinte
	if old_node != null and is_instance_valid(old_node):
		old_node.driven = false
		old_node.set_use_motion("") # #315: a animação do uso era do corpo conduzido; quem fica volta à pose do motor
		old_node.rest_yaw = world_view.npcs.home_yaw(old_node)
		old_node.set_self(false)
		old_node.set_first_person(false)
		if not old_node.visible: # #263: o corpo de antes estava no turno de trabalho (fora do mapa): a figura some de vez; o motor a traz de volta à soleira no fim do turno
			world_view.npcs.on_removed(old_id)
	selected_npc = new_id
	if rig.mode == rig.ISO or _glide_from == Vector3.ZERO:
		await _drive(new_id)
		return
	_glide_anchor = Node3D.new()
	_glide_anchor.name = "SwitchGlide"
	_glide_anchor.position = _glide_from
	var old_scale: Vector3 = old_node.scale if old_node != null and is_instance_valid(old_node) else Vector3.ONE
	_glide_anchor.scale = old_scale
	add_child(_glide_anchor)
	rig.stand_up() # #1443: a vista do chão era do corpo que ficou
	rig.follow(_glide_anchor)
	_glide_t = 0.0
	var detail: Dictionary = await api.npc_detail(new_id) # os poderes da pessoa nova viram botões do HUD
	if detail.ok and detail.body is Dictionary:
		player_hud.set_powers(detail.body.get("powerIds", []))


## O deslize a cada quadro: o ponto de apoio sai de onde a câmera estava e chega ao corpo novo (onde ele estiver, mesmo andando).
func _step_glide(delta: float) -> void:
	if _switch_frame_left >= 0.0:
		_switch_frame_left -= delta
		if _switch_frame_left < 0.0:
			rig.set_scene_framing(false)
	if _glide_t < 0.0:
		return
	_glide_t += delta
	var actor: Node3D = player_actor() if player_hud != null and player_hud.is_active else null
	var dest: Vector3 = actor.position if actor != null else (Vector3(player_hud.fine.x * Grid.CELL, _glide_from.y, player_hud.fine.y * Grid.CELL)
		if player_hud != null and player_hud.fine != Vector2.INF else _glide_from)
	var k := smoothstep(0.0, 1.0, clampf(_glide_t / SWITCH_GLIDE_S, 0.0, 1.0))
	if _glide_anchor != null and is_instance_valid(_glide_anchor):
		_glide_anchor.position = _glide_from.lerp(dest, k)
		if actor != null:
			_glide_anchor.scale = _glide_anchor.scale.lerp(actor.scale, k)
	if _glide_t >= SWITCH_GLIDE_S and (actor != null or player_hud.fine == Vector2.INF):
		_end_glide()


func _end_glide() -> void:
	_glide_t = -1.0
	if _glide_anchor != null and is_instance_valid(_glide_anchor):
		_glide_anchor.queue_free()
	_glide_anchor = null
	if player_hud != null and player_hud.is_active:
		follow(Registry.ref(Registry.PERSON, player_hud.npc_id)) # o diretor de seguir só entra depois do deslize (ele puxaria a câmera já)
		var actor: Node3D = player_actor()
		if actor != null:
			actor.driven = true
			actor.set_self(true)
			actor.set_first_person(rig.mode == rig.FIRST)
			rig.follow(actor)


## Saiu do personagem: a câmera volta à isométrica do espectador e para de segui-lo.
func player_released() -> void:
	set_date_known(true) # #1167: quem não sabia era ele
	if _glide_t >= 0.0: # #252: saiu no meio do deslize da troca de corpo
		_glide_t = -1.0
		if _glide_anchor != null and is_instance_valid(_glide_anchor):
			_glide_anchor.queue_free()
		_glide_anchor = null
	inspector.left_body = player_hud.npc_id
	inspector.refresh(true)
	if stage != null:
		stage.interior_view.release_guided() # #227: o corpo guiado da casa não fica como fantasma
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node != null:
		node.driven = false
		node.set_use_motion("")
		node.rest_yaw = world_view.npcs.home_yaw(node)
		node.set_self(false)
		node.set_first_person(false)
		if node.has_meta("orphan"):
			world_view.npcs.on_removed(player_hud.npc_id) # #249: o corpo que sobrou de outro escopo some ao soltar a posse
	set_player_mode(false)
	if player_hud.fell and rig.mode != rig.ISO: # #1361: morreu na batida: a câmera fica com o corpo um pouco, em vez de saltar para o mapa no mesmo quadro
		rig.set_cursor_captured(false)
		if _fallen == null: # o boneco sai da cena logo depois (quem morreu passa a ser desenhado como corpo): a câmera se prende ao lugar
			_fallen = Node3D.new()
			_fallen.name = "FallenAnchor"
			add_child(_fallen)
		_fallen.position = node.position if node != null else rig.target # morrer de novo nesses segundos recomeça o lugar e o tempo
		_fallen.scale = node.scale if node != null else Vector3.ONE
		_fallen_left = FELL_S
		unfollow()
		rig.follow(_fallen)
		return
	_leave_body()


const FELL_S := 4.0 ## #1361: quanto a câmera fica com quem o jogador acaba de perder


var _fallen: Node3D = null ## onde caiu quem o jogador perdeu; nulo fora desses segundos
var _fallen_left := 0.0


## Os segundos com quem caiu. Quem passa a seguir outra pessoa, ou entra noutro corpo, já saiu dali: nada mais mexe na câmera dele.
func _step_fallen(delta: float) -> void:
	if _fallen == null:
		return
	if rig.following != _fallen:
		_drop_fallen()
		if not player_hud.is_active and _glide_t < 0.0:
			rig.set_mode(rig.ISO) # o mapa, sem soltar quem ele escolheu seguir
		return
	_fallen_left -= delta
	if _fallen_left <= 0.0:
		_leave_body()


func _drop_fallen() -> void:
	if _fallen != null:
		_fallen.queue_free()
		_fallen = null


func _leave_body() -> void:
	_drop_fallen()
	if player_hud.is_active: # já entrou noutro corpo
		return
	unfollow()
	rig.set_mode(rig.ISO)


## #229: o que o corpo do jogador pode tocar ao redor de `center` (células): paredes de prédios num raio curto e quem está nas
## células vizinhas. Nada de colisor de cidade inteira nem de NPC longe: custo ~ vizinhança, lido a cada 0,25 s ou ao mudar de célula.
const NEAR_REACH := 4.0 ## células ao redor do corpo
const LampPosts := preload("res://Scenes/render/lamp_posts.gd")
const PlayerBody := preload("res://Scenes/player_body.gd")
func player_neighborhood(center: Vector2) -> Array:
	var obstacles: Array = []
	var people: Array = []
	if stage != null and stage.active: # #226/#227: dentro da casa, os painéis finos da planta do motor e quem está no andar; #538: e os móveis
		var own = player_actor()
		var top: float = own.body_top() if own != null and own.has_method("body_top") else Grid.units(1.8)
		return [stage.interior_view.obstacles_near(center, NEAR_REACH), stage.interior_view.people_near(center, 2.0, player_hud.npc_id),
			stage.interior_view.furniture_near(center, NEAR_REACH, top)]
	if world_view == null or world_view.buildings == null:
		return [obstacles, people]
	for id in world_view.buildings.nodes:
		var node: Node = world_view.buildings.nodes[id]
		var box: AABB = node.get_meta("box", AABB())
		if box.size == Vector3.ZERO or center.x < box.position.x - NEAR_REACH or center.x > box.end.x + NEAR_REACH \
				or center.y < box.position.z - NEAR_REACH or center.y > box.end.z + NEAR_REACH:
			continue
		for wall: AABB in node.get_meta("solid", []):
			if absf(wall.position.x + wall.size.x / 2.0 - center.x) <= NEAR_REACH and absf(wall.position.z + wall.size.z / 2.0 - center.y) <= NEAR_REACH:
				obstacles.append([Rect2(wall.position.x, wall.position.z, wall.size.x, wall.size.z), wall.size.y])
	var base := Vector2i(floori(center.x), floori(center.y))
	for dx in range(-1, 2):
		for dy in range(-1, 2):
			for id in world_view.npcs.cell_members.get(base + Vector2i(dx, dy), []):
				var other = world_view.npc_nodes.get(id)
				if other != null and id != player_hud.npc_id:
					people.append(Vector2(other.position.x, other.position.z) / Grid.CELL)
	obstacles.append_array(world_view.buildings.walls_to_come(center, NEAR_REACH)) # #1616: a casa que ainda não está de pé já barra
	# #636: o poste de lampião é planta para o rumo (como o móvel da #538): o corpo contorna, o motor recebe o mesmo rumo
	var plan := LampPosts.obstacles(world_view.buildings.posts.around(center, NEAR_REACH), PlayerBody.FURNITURE_RADIUS)
	plan.append_array(world_view.ground.fence_rects(base, player_hud.ground)) # #684: e a cerca do quintal, com o portão; #1441: menos a que o motor deixa passar agora, no pulo
	return [obstacles, people, plan]


## AD-197k: a posição fina do corpo (prevista ou a do motor) move o boneco do jogador.
func _on_player_fine(at: Vector2) -> void:
	var node = player_actor()
	if node != null:
		if not node.driven:
			node.set_self(true) # AD-197q: a pessoa nova chega ao desenho depois de entrar (corpo materializado agora)
			node.set_first_person(rig.mode == rig.FIRST) # AD-197s: e a própria cabeça some se já está na 1ª pessoa
			if node == world_view.npc_nodes.get(player_hud.npc_id):
				_one_figure(player_hud.npc_id, node)
		node.driven = true
		if node.seated:
			player_hud.stance.drop() # #1446: no banco do carro (ou no colo) ninguém fica de punhos erguidos
			node.cell = Vector2i(floori(at.x), floori(at.y)) # o carro parado sabe por ela que ele já desceu
			node.set_meta("at_wheel", at) # e o carro que ele mesmo dirige vai para onde o motor o tem
			return # #1426: ao volante, quem o põe no lugar é o carro: a posição de quem anda o tirava do banco, para cima do capô
		if preload("res://Scenes/render/rail_layer.gd").carries(world_view, player_hud.npc_id):
			node.cell = Vector2i(floori(at.x), floori(at.y))
			return # #1505: no trem, quem o põe no lugar é o vagão: a posição do motor, mais espaçada, parecia um pulo e o escondia a cada meio segundo
		node.near_pieces = player_hud.body.furniture # #592: o pé da frente para antes do móvel
		node.set_fine(at, player_hud.facing)
		if not node.use_boxes.is_empty() and node.global_position.distance_to(node.get_meta("anchor_at", node.global_position)) > 0.02:
			_anchor_player(node, true) # #589: o corpo chegou ao lugar do uso depois do começo: mede de novo de lá


var _mouse_loose := false ## há janela com o mouse solto
var _mouse_back := false ## e, fechada a última, ele volta a olhar


## #1449: a regra única do mouse: com qualquer janela aberta ele fica solto; quando a última fecha, volta a como estava. Janela nova só
## precisa entrar no `modal`: nenhuma mexe no cursor por conta própria.
func sync_cursor() -> void:
	if rig == null or modal == null:
		return
	var open: bool = modal.active or (player_hud != null and (player_hud.orders_open() or player_hud.menu != null and player_hud.menu.visible)) or (mind != null and mind.is_open)
	if open:
		if rig.cursor_captured or not _mouse_loose: # a câmera entrou no corpo com a janela já aberta: o mouse é dela quando fechar
			_mouse_back = rig.cursor_captured
		_mouse_loose = true
		rig.set_cursor_captured(false)
	elif _mouse_loose:
		_mouse_loose = false
		if _mouse_back:
			rig.set_cursor_captured(true)


## AD-197k: com a roda ou outra janela da pessoa aberta, a etiqueta dos nomes sai de cena.
func _on_player_menu(open: bool) -> void:
	sync_cursor()
	NpcActor.labels_muted = open # #260: a roda aberta esconde o nome sobre a pessoa
	for node in world_view.npc_nodes.values():
		if is_instance_valid(node):
			node._refresh_label()


## #1361: com a roda dos poderes aberta, a mira, os nomes e os números do mundo saem de baixo dela.
func on_power_wheel(open: bool) -> void:
	if player_frame != null:
		player_frame.sync_prompt()
	var popup: bool = modal != null and modal.active
	if crosshair != null:
		crosshair.visible = rig.mode != rig.ISO and not popup and not open
	if feedback != null:
		feedback.suppressed = popup or open
	if not is_instance_valid(world_view):
		return
	NpcActor.labels_muted = open or player_hud.popup_open()
	for node in world_view.npc_nodes.values():
		if is_instance_valid(node):
			node._refresh_label()
			node._refresh_thought()
	if reading.labels_on:
		world_view.building_labels.set_names(not open)


var _predicted_from := Vector2i.ZERO ## a célula de antes do passo previsto (a recusa volta para ela)


## AD-197d: o passo anda já na tela (previsão) e o motor confirma ou corrige.
func _on_player_predicted(delta: Vector2i) -> void:
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node == null:
		return
	_predicted_from = node.cell
	node.move_to(node.cell + delta, player_hud.step_seconds, true)


func _on_player_confirmed(x: int, y: int) -> void:
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	_predicted_from = Vector2i(x, y)
	if node != null and node.cell != Vector2i(x, y):
		node.move_to(Vector2i(x, y), 0.08, true) # o motor diz onde o corpo está: a previsão errada é corrigida


func _on_player_rejected() -> void:
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node != null and node.cell != _predicted_from:
		node.move_to(_predicted_from, 0.08, true)


## #233: o alvo do E sob a mira ganha o anel (um só por vez); sem alvo ou fora do modo jogador, some.
func _on_player_target(kind: String, id: int, cell: Vector2) -> void:
	if aim_highlight == null:
		return
	if modal != null and modal.active: # #240: popup aberto: sem anel nem alcance, sem alvo
		aim_highlight.clear()
		if reach_ring != null:
			reach_ring.clear()
		return
	var own = world_view.npc_nodes.get(player_hud.npc_id) if player_hud != null else null
	if reach_ring != null: # #234: o anel de alcance do golpe só enquanto a mira está numa pessoa
		if kind == "person" and own != null and cell != Vector2.INF:
			reach_ring.show_around(own, player_hud.combat.reach_m)
		else:
			reach_ring.clear()
	if kind == "" or cell == Vector2.INF or own == null:
		aim_highlight.clear()
		return
	var person = world_view.npc_nodes.get(id) if kind == "person" else null
	if person != null and person.seated and own.carries: # #1361: quem vai no colo não tem anel no chão
		aim_highlight.clear()
		return
	aim_highlight.show_at(kind, id, aim_highlight.spot(cell, person.position if person != null else null, own.position.y, own.position), person)


## AD-197j: a mira do modo jogador é o centro da tela.
func aim_point() -> Vector2:
	return get_viewport().get_visible_rect().size / 2.0


## #1504: o que o motor ofereceu, como está na tela em relação à mira: a pessoa (o boneco), o móvel (a caixa da peça), o resto (a célula).
func target_on_screen(offer: Dictionary) -> Dictionary:
	var inside: bool = stage != null and stage.active
	var camera: Camera3D = stage.camera() if inside else rig.camera
	var id := int(offer.get("id", -1))
	if String(offer.get("kind", "")) == "person":
		var actor: Node3D = stage.interior_view.occupant_nodes.get(id) if inside else world_view.npc_nodes.get(id)
		return AimPick.body_on_screen(actor, camera, aim_point())
	if inside and String(offer.get("kind", "")) == "object":
		var piece: AABB = stage.interior_view.piece_box(id % 1000)
		if piece.has_volume():
			return AimPick.box_on_screen(piece, camera, aim_point())
	var own := player_actor()
	var floor_y: float = own.global_position.y if own != null and own.is_inside_tree() else 0.0
	var low := Vector3(float(offer.get("x", 0)) * Grid.CELL, floor_y, float(offer.get("y", 0)) * Grid.CELL)
	return AimPick.box_on_screen(AABB(low, Vector3(Grid.CELL, Grid.units(AimPick.tall_of(String(offer.get("kind", "")))), Grid.CELL)), camera, aim_point())


## #1504: o nome de quem (ou do que) está sob a mira sem estar ao alcance; "" se não há ou é o próprio corpo. Ninguém anda até lá por isso.
func aimed_far_name() -> String:
	if not player_hud.is_active:
		return ""
	var hit: Dictionary = selection.hit_at(aim_point())
	if String(hit.get("kind", "")) != Registry.PERSON or int(hit.id) == player_hud.npc_id:
		return ""
	return registry.person_name(int(hit.id))


## AD-197j: o golpe saiu: o braço do personagem desce (a mesma pose para quem olha de fora).
## #224: verbo aceito pelo motor -> gesto no corpo (o mesmo em 1ª e 3ª pessoa).
const GESTURE_BY_VERB := {"home": "reach", "make": "reach", "take": "reach", "collect": "reach", "carry": "reach", "gather": "reach", "gather_fuel": "reach", "fill": "reach", "steal": "reach", "deposit": "give", "return": "give",
	"buy": "give", "sell": "give", "abandon": "give", "handover": "give", "drink": "drink", "eat": "eat", "enter": "push", "exit": "push", "up": "climb",
	"down": "climb", "talk": "talk", "socialize": "talk", "work": "work", "sleep": "rest", "idle": "rest",
	"confess": "talk", "lift": "lift", "putdown": "putdown", "throw": "push", "letlift": "talk", "getdown": "talk", "douse": "reach", "pour": "give", "bucket": "reach", "rescue": "lift", "tear": "push", "mend": "reach"} # #695: rasgar a fronteira, fechar a fenda


const DEFENSE_BY_OUTCOME := {"Hit": "hurt", "Dodged": "dodge", "Blocked": "block", "Missed": "dodge"} ## #234: resultado do motor -> reação no corpo


func _on_player_acted(verb: String) -> void:
	if verb.begins_with("drive:") and home_freight != null:
		home_freight.read_soon() # #1426: o motor já o pôs ao volante: o carro sai com ele, não na próxima leitura
	var node = player_actor()
	if node != null and GESTURE_BY_VERB.has(verb):
		node.play_gesture(GESTURE_BY_VERB[verb])


## O que a câmera enquadra: só o par de uma conversa aberta (#631/#665). #1504: usar um móvel ou interagir não gira, não inclina e não
## desliza a câmera de quem joga.
func _frame_scene(_action: String) -> void:
	if _talk_framed and conversation != null and conversation.is_open:
		rig.set_scene_framing(true, talk_actor(conversation.npc_id))
		return
	rig.set_scene_framing(false)


## #241: a ação que ocupa o corpo (cortar madeira...): o gesto da ação em laço enquanto o motor diz que dura; "" (acabou ou parou) o solta.
func _on_player_busy(action: String, seconds: float) -> void:
	var node = player_actor()
	if node == null:
		return
	_frame_scene(action)
	var motion := UseMotion.for_kind(action, player_hud.busy.use_pose) # #315: cada uso da casa tem a animação própria do corpo (sentar, mexer a panela, digitar...)
	node.set_use_motion(motion)
	node.rest_yaw = deg_to_rad(player_hud.busy.facing) if motion != "" else NAN
	if action in UseMotion.BODY_TASKS and motion != "": # #320: caído fica virado como estava; quem acode olha para quem caiu
		var other := _actor_by_id(player_hud.busy.partner) if action == "aid" else null
		var away: Vector3 = other.position - node.position if other != null else Vector3.ZERO
		node.rest_yaw = atan2(away.x, away.z) if Vector2(away.x, away.z).length() > 0.01 else node.rotation.y
	if action == "" or motion != "":
		node.stop_gesture()
	else:
		node.play_loop(BodyBusy.gesture_for(action), seconds)
	if action.begins_with("use:") and action != "use:walk": # #255: no lugar de uso o corpo olha para onde o catálogo manda (sem tocar no rig)
		node.rotation.y = deg_to_rad(player_hud.busy.facing)
	_anchor_player(node, motion != "" and action.begins_with("use:") and action != "use:walk")
	if action.begins_with("social:") and action != "social:walk": # #259: os dois se viram um para o outro e cada um faz o gesto do papel dele
		_face_each_other(node, player_hud.busy.partner, player_hud.busy.partner_pose, seconds)


## #589: o corpo do jogador no uso da casa se ancora nas peças medidas como o de qualquer morador (UseMotion: o assento, o tampo, a cama
## pela malha desenhada): as peças perto do lugar dele, no referencial do uso (a posição do corpo e o rumo do catálogo). Fora de uso, nada.
func _anchor_player(node, using: bool) -> void:
	if not using or stage == null or not stage.active:
		node.use_boxes = []
		return
	var at: Vector3 = stage.interior_view.to_local(node.global_position)
	node.use_boxes = stage.interior_view.anchor_boxes(at, deg_to_rad(player_hud.busy.facing))
	node.set_meta("anchor_at", node.global_position)


## #259: a figura do outro corpo da interação (na rua ou dentro da casa em foco).
func _actor_by_id(id: int) -> Node3D:
	for actor in [world_view.npc_nodes.get(id), stage.interior_view.occupant_nodes.get(id) if stage != null else null]:
		if actor != null and is_instance_valid(actor):
			return actor
	return null


## #259: `node` olha para a figura `other_id` (e ela para `node`), e a outra faz o gesto dela em laço; o motor diz quem, o gesto e por quanto tempo.
func _face_each_other(node: Node3D, other_id: int, other_pose: String, seconds: float) -> void:
	var other := _actor_by_id(other_id)
	if other == null or other == node:
		return
	var away: Vector3 = other.position - node.position
	if Vector2(away.x, away.z).length() > 0.01:
		node.rotation.y = atan2(away.x, away.z)
		other.rotation.y = atan2(-away.x, -away.z)
	var gesture := BodyBusy.gesture_for("social:" + other_pose) if other_pose != "" else ""
	if gesture != "":
		other.play_loop(gesture, seconds)


func _on_player_jumped(air_s: float) -> void:
	var node = player_actor()
	if node != null:
		node.jump_over = player_hud.fence_near(world_view.ground)
		node.play_jump(air_s, player_hud.vault_hold(world_view.ground), player_hud.clock_pace())


func _on_jump_told(air_s: float) -> void:
	var node = player_actor()
	if node != null:
		node.retime_jump(air_s, player_hud.clock_pace())


func _on_player_struck(_target: int) -> void:
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node != null:
		node.play_strike()


## #1460: o boneco da pessoa onde ela estiver desenhada: na rua ou na casa aberta (dentro dela o golpe não tinha tranco nem som no lugar).
func person_node(id: int) -> Node3D:
	var node = stage.interior_view.occupant_nodes.get(id) if stage != null and stage.interior_view != null else null
	return node if node != null else world_view.npc_nodes.get(id) # na casa aberta quem se vê é o de dentro; o da rua, da mesma pessoa, espera escondido


## #234: o que o motor respondeu ao golpe vira reação no alvo (ferida, esquiva ou bloqueio distintos) e, num acerto, o alvo olha para quem bateu.
func _on_player_struck_result(target: int, body: Dictionary) -> void:
	var node = person_node(target)
	if node != null:
		node.play_defense(DEFENSE_BY_OUTCOME.get(String(body.get("outcome", "Hit")), "hurt"))


## #234: a defesa aceita: a esquiva desvia o corpo; o bloqueio levanta a guarda (fica enquanto o motor diz `guard`).
func _on_player_defended(kind: String) -> void:
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node == null:
		return
	if kind == "Dodge":
		node.play_defense("dodge")
	else:
		node.set_guard(true)


func _on_player_guard_changed(kind: String) -> void:
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node != null:
		node.set_guard(kind in ["Block", "Stance"])


## #234: golpe recebido pelo corpo (`lastIncoming`): quem bateu golpeia (revide animado), o corpo sente (ferida, esquiva ou bloqueio).
func _on_player_incoming(outcome: String, _damage: int, by: int) -> void:
	var attacker = world_view.npc_nodes.get(by)
	if attacker != null and not attacker.striking():
		attacker.play_strike()
	var node = world_view.npc_nodes.get(player_hud.npc_id)
	if node != null and outcome != "Missed":
		node.play_defense(DEFENSE_BY_OUTCOME.get(outcome, "hurt"))


## #240: abriu ou fechou o último popup: a mira, o anel, a dica do E e os números flutuantes saem do centro e voltam ao fechar.
## #1308: teclado ou controle: a ajuda do rodapé fala do último usado, e quem observa pelo controle vê o ponto que o A escolhe.
func on_device() -> void:
	if help_label != null:
		help_label.text = AppUi.help_text(player_mode)
	_show_crosshair()


func _show_crosshair() -> void:
	if crosshair != null:
		crosshair.visible = (rig.mode != rig.ISO or preload("res://Scenes/play_prefs.gd").on_pad) and not (modal != null and modal.active)
	preload("res://Scenes/pad_menus.gd").set_on(not player_mode or modal == null or modal.active) # A e B são do menu, menos com o corpo na mão


func _on_modal(active: bool) -> void:
	sync_cursor()
	_show_crosshair()
	if active: # #1308: a tecla que estava segurada antes da janela já não abre outra por cima
		watch_keys.drop()
		rig.keys.drop()
		if player_hud != null:
			player_hud.e_dropped()
	if player_frame != null:
		player_frame.blocked = active
		if clock_panel != null:
			_update_time_label() # #634: o relógio do topo diz a pausa da janela na hora (não na próxima leitura do status)
	if player_hud != null:
		player_hud.reach_hint.visible = player_hud.reach_hint.visible and not active
		if active:
			if aim_highlight != null:
				aim_highlight.clear()
			if reach_ring != null:
				reach_ring.clear()
		else:
			player_hud.reach_clock = player_hud.REACH_HINT_EVERY # o alvo volta já na próxima leitura
			player_hud._reach_at = Vector2.INF
	if feedback != null:
		feedback.suppressed = active


## #264: abre ou fecha o modo comprar e construir (só em casa, com o corpo dentro; o motor diz se há loja e casa própria).
func toggle_buy_mode() -> void:
	if buy_mode == null:
		return
	if buy_mode.is_open:
		buy_mode.close()
		return
	if player_hud == null or not player_hud.is_active or not stage.active:
		toasts.push("Entre em casa para arrumar: comprar e construir só dentro da sua casa.") # #267: fora de casa o atalho diz por que não abre
		return
	buy_mode.player_id = player_hud.player_id
	await buy_mode.open()


## #264: o motor aceitou uma compra, venda ou obra: a casa em foco é relida e redesenhada, e o aviso diz o que foi.
func on_home_changed(note: String) -> void:
	if note != "":
		toasts.push(note)
	await session.refresh_interior()
	buy_mode.after_redraw()


## AD-197j: a mira (uma cruz no centro) só no modo jogador.
func _on_camera_mode(mode: String) -> void:
	_show_crosshair()
	set_player_mode(mode != rig.ISO and player_hud != null and player_hud.is_active)
	if world_view != null and world_view.building_labels != null:
		world_view.building_labels.set_street_view(mode != rig.ISO) # #998
	if player_hud != null and player_hud.is_active: # AD-197r: o olho fica na altura da cabeça; na 1ª pessoa a própria cabeça não se desenha
		var own = world_view.npc_nodes.get(player_hud.npc_id)
		if own != null:
			own.set_first_person(mode == rig.FIRST)


## AD-197p: no modo jogador some o que é do espectador (inspetor e lista à direita, acontecimentos, minimapa, avisos de
## acontecimento, dica grande sob o cursor, atalhos do espectador); ficam o topo compacto do HUD, a mira com o nome curto do que o E
## alcançaria (da oferta do motor) e as dicas do jogador. Ao sair, tudo volta como estava.
var player_mode := false
var minimap_wanted := false ## #222: o minimapa só aparece quando pedido (K)
var _timeline_was_visible := false


const KEY_HINTS_FADE_AFTER_S := 20.0 ## #246: as duas linhas de teclas ficam cheias no começo e depois recuam (a ajuda e o guia seguem explicando)


## #246: a faixa de teclas do rodapé (13 atalhos) poluía a tela para sempre; depois de alguns segundos de jogo ela esmaece e deixa de competir com a cena.
## #573: ela recua até `PlayerFrame.HINTS_DIM_ALPHA` (legível de noite) e volta a 100% numa tecla ou na mudança de contexto.
func fade_key_hints(after: float = KEY_HINTS_FADE_AFTER_S, duration: float = 1.5) -> void:
	if player_frame != null and player_frame.hints != null:
		player_frame.rest_hints(after, duration)


## #246: o nome do bairro como aviso discreto ao entrar na área (como o Sims), no lugar da placa 3D.
func announce_area() -> void:
	if store != null and String(store.kind) == "City" and String(store.city.get("name", "")) != "":
		toasts.push(String(store.city.name))


## #222: a barra do topo (velocidades, passo, ano) e a linha de ajuda são do espectador: somem no modo jogador. #646 (AD-414): e com o
## criador aberto, que é a tela inteira: a barra aparecia cortada atrás da margem de cima e a ajuda por cima da borda de baixo do modal.
func sync_chrome() -> void:
	var creating: bool = creator != null and is_instance_valid(creator) and creator.visible
	if help_label != null:
		help_label.visible = not player_mode and not creating
	if top_bar != null:
		top_bar.visible = not player_mode and not creating
		_show_pause()


## #1225: o aviso de pausa fica sob a barra, inteiro, e aparece junto com ela (quem joga tem a própria faixa).
func _show_pause() -> void:
	pause_label.visible = pause_label.text != "" and top_bar.visible


func set_player_mode(on: bool) -> void:
	if on == player_mode:
		player_hud.set_rpg(on)
		return
	player_mode = on
	player_hud.set_rpg(on)
	if on and reading != null and not reading.labels_on:
		reading.set_labels(true) # #1190: os nomes desligados são de quem observa; quem joga vê as placas
	if side_panel != null:
		side_panel.visible = not on
	if world_window != null and on:
		world_window.close()
	if minimap != null:
		minimap.visible = not on and minimap_wanted
	if map_window != null and not on:
		map_window.close()
	if timeline != null:
		if on:
			_timeline_was_visible = timeline.visible
			timeline.visible = false
		else:
			timeline.visible = _timeline_was_visible
	if tooltip != null and on:
		tooltip.visible = false
	if world_view != null and world_view.events != null:
		world_view.events.visible = not on # AD-197p: os marcadores de acontecimento (alfinetes) são do espectador
	if help_label != null:
		help_label.text = AppUi.help_text(on)
	_show_crosshair()
	sync_chrome() # #222: a moldura mostra as teclas e a hora do jogador
	if world_view != null and world_view.cities != null:
		world_view.cities.set_labels_visible(not on and reading.labels_on) # #246: a placa 3D da cidade ("1 na cidade · 0 na rua · parado 1") cobria a tela em 3ª pessoa
	if on:
		announce_area()
		fade_key_hints()
	if on and world_view != null:
		world_view.hover_npc(-1) # #222: o nome grande de quem estava sob o cursor não fica preso na tela
	if on:
		_update_time_label()
	if on:
		toasts.clear_events()
	# AD-197p: o HUD do jogador vai para o canto, sem a coluna da lista à esquerda nem o inspetor à direita; os avisos, discretos,
	# centralizados acima do rodapé (não cobrem a mira nem se sobrepõem a painel)
	if on: # #222: as ações (Tab) abrem no meio da tela, por cima da cena
		player_hud.set_anchors_preset(Control.PRESET_CENTER_TOP)
		player_hud.offset_left = -300
		player_hud.offset_right = 300
		player_hud.offset_top = 70
		player_hud.offset_bottom = 70
	else:
		player_hud.set_anchors_preset(Control.PRESET_TOP_WIDE)
		player_hud.offset_left = 310
		player_hud.offset_right = -316
		player_hud.offset_top = 60
	toasts.compact = on
	if on: # #1361: o medidor da corrida (`speed_gauge.gd`) fica logo acima deles
		toasts.set_anchors_preset(Control.PRESET_CENTER_BOTTOM)
		toasts.offset_left = -260
		toasts.offset_right = 260
		toasts.offset_top = COMPACT_TOASTS_TOP
		toasts.offset_bottom = -62 # #246: acima das duas linhas de teclas (antes -40: o aviso sentava em cima delas)
	else:
		toasts.set_anchors_preset(Control.PRESET_CENTER_TOP)
		toasts.offset_left = -300
		toasts.offset_right = 300
		toasts.offset_top = 64
		toasts.offset_bottom = 240


var crosshair: Label
var _eye_hidden: Dictionary = {} ## AD-197s2: id -> true, quem está colado no olho da 1ª pessoa e não se desenha agora
var _marked := -1 ## e o corpo que leva o anel na vista de cima dentro de casa


## AD-197s2: efeitos só de desenho do modo jogador. 1ª pessoa: some quem está a menos de `near_person()` do olho (só os moradores das células
## vizinhas, pelo índice do renderer). 3ª pessoa sobre o telhado de uma casa: anel discreto no próprio corpo.
## #222: o próprio corpo saiu do escopo desenhado (andou para fora da cidade, entrou noutra): a posse e o modo de câmera ficam; o app
## pergunta ao motor onde o corpo está (`currentScope` da ficha), troca de escopo e volta a segui-lo assim que ele chegar no novo fluxo.
var _body_missing_since := -1
var _seeking_body := false
const BODY_LOST_MS := 600


var _inside_by_body := -1 ## #227: a casa em que o app entrou porque o motor disse que o corpo está nela (-1: nenhuma)
var _inside_busy := false
var _pose_asked_ms := -10000


## #227: o motor diz onde o corpo está (prédio e andar). Dentro de um prédio o app entra na casa em foco com a câmera do jogador;
## o motor diz que saiu e o app volta ao mundo, sem corte seco. A posse e o modo de câmera não mudam em nenhum dos dois.
func _on_player_placed(building: int, floor_level: int) -> void:
	_pose_building = building # #237: a pose mais nova nunca se perde: se chegou no meio de uma troca, a conciliação a aplica ao terminar
	_pose_floor = floor_level
	await _reconcile_placement()


var _pose_building := -1
var _pose_floor := 0


## #237: põe o desenho de acordo com a última pose do motor (entrar, sair, trocar de andar).
func _reconcile_placement() -> void:
	if player_hud == null or not player_hud.is_active or stage == null or _inside_busy:
		return
	var building := _pose_building
	var floor_level := _pose_floor
	if building >= 0 and not stage.active and _inside_by_body != building and store.kind in ["City", "World"]:
		_inside_busy = true
		_inside_by_body = building
		await enter_building(building)
		face_into_room()
		_inside_busy = false
	elif building >= 0 and stage.active and _inside_by_body >= 0 and _inside_by_body != building: # #1243: de uma casa direto para outra (passou a quem está nela)
		_inside_busy = true
		await exit_building()
		_inside_busy = false
		await _reconcile_placement()
		return
	elif building < 0 and _inside_by_body >= 0:
		_inside_busy = true
		_inside_by_body = -1
		await exit_building()
		_inside_busy = false
	elif building >= 0 and stage.active and _inside_by_body == building and stage.interior_view.current_floor != floor_level \
			and floor_level < stage.interior_view.floor_count:
		stage.set_floor(floor_level) # o corpo subiu a escada: o andar visível o acompanha
		stage.interior_view.place_guided(floor_level)
	if _pose_building != building: # chegou outra pose durante a troca
		await _reconcile_placement()


const BodyScope := preload("res://Scenes/body_scope.gd")
const PowerClimb := preload("res://Scenes/power/power_climb.gd")
const ClimbSkin := preload("res://Scenes/power/climb_skin.gd")
var body_scope := BodyScope.new() ## #237: ponto de apoio da câmera e o escopo que a posição do corpo pede
var _last_body_height := 0.0
var _last_body_scale := Vector3.ONE


func _keep_the_body() -> void:
	if _glide_t >= 0.0:
		return # #252: a câmera desliza até o corpo novo; só ao fim ela o segue
	if player_hud == null or not player_hud.is_active:
		_body_missing_since = -1
		body_scope.release()
		return
	var own = player_actor()
	if own != null:
		_body_missing_since = -1
		_last_body_height = own.position.y
		_last_body_scale = own.scale
		if body_scope.anchor != null:
			# o boneco voltou ao desenho, mas nasce no centro da célula e só depois chega à posição fina: a câmera fica no ponto de apoio
			# até os dois coincidirem e então passa para o corpo no mesmo ponto (sem salto)
			if player_hud.fine != Vector2.INF and not own.has_meta("aboard") and Vector2(own.position.x, own.position.z).distance_to(player_hud.fine) > BodyScope.HANDOVER_CELLS:
				var held_on: Node3D = body_scope.hold_at(self, player_hud.fine, _last_body_height, _last_body_scale)
				if rig.following != held_on:
					rig.follow(held_on)
				return
			body_scope.release()
		if rig.following != own:
			if own == world_view.npc_nodes.get(player_hud.npc_id):
				_one_figure(player_hud.npc_id, own)
			own.driven = true
			own.set_self(true)
			own.set_first_person(rig.mode == rig.FIRST)
			rig.follow(own)
		return
	# #237: o boneco do corpo não está no escopo desenhado (andou para fora da cidade, ou voltou): a câmera segue a posição fina do
	# corpo, que o cliente conhece, e não sobe "aguardando corpo" nem congela até a assinatura nova chegar
	if rig.mode != rig.ISO and player_hud.fine != Vector2.INF and not (stage != null and stage.active):
		var held: Node3D = body_scope.hold_at(self, player_hud.fine, _last_body_height, _last_body_scale)
		if rig.following != held:
			rig.follow(held)
	var now := Time.get_ticks_msec()
	if _body_missing_since < 0:
		_body_missing_since = now
	elif now - _body_missing_since > BODY_LOST_MS and not _seeking_body and not _inside_busy and not (stage != null and stage.active):
		_seek_body()


## #227/#249: o corpo do jogador onde ele está desenhado: o boneco do mundo, na rua e dentro da casa em foco (a mesma instância; a
## posse e a câmera o seguem sem trocar de alvo). Só sem boneco no mundo vale o ocupante do interior.
func player_actor() -> Node3D:
	var own = world_view.npc_nodes.get(player_hud.npc_id)
	if own != null and is_instance_valid(own):
		return own # #249: a mesma figura na rua e dentro da casa (a casa em foco a adota; não há segundo boneco)
	if stage != null and stage.active:
		return stage.interior_view.occupant_nodes.get(player_hud.npc_id)
	return null


const HOUSES_WAIT_S := 3.0
const HOUSES_CELLS := 80.0


## #1616: a cortina da entrada abre com as casas em volta do corpo já de pé (ou ao fim do prazo), e não com a rua vazia se enchendo.
func _houses_around() -> void:
	if FrameCost.unbounded_slices or world_view == null or world_view.buildings == null:
		return
	var until := Time.get_ticks_msec() + int(HOUSES_WAIT_S * 1000.0)
	world_view.buildings.rushed = true
	while is_inside_tree() and Time.get_ticks_msec() < until and (world_view.staging or world_view.buildings.missing_around(HOUSES_CELLS)):
		await get_tree().process_frame
	if is_inside_tree():
		world_view.buildings.rushed = false


## #1616: para onde o corpo vai na tela e a que velocidade: a cidade à frente é pedida e montada antes de ele chegar, e a de trás sai por último.
func _watch_the_way(delta: float) -> void:
	if world_view == null or world_view.buildings == null:
		return
	var body: bool = player_hud != null and player_hud.is_active
	var own = player_actor() if body else null
	var at: Vector2 = Vector2(own.global_position.x, own.global_position.z) / Grid.CELL if own != null and not (stage != null and stage.active) else player_hud.fine if body else Vector2.INF
	body_scope.moved(at, delta)
	var on_the_ground: bool = body and rig.mode != rig.ISO
	store.keeps_behind = on_the_ground
	store.body_at = at
	world_view.buildings.near_on = rig.mode != rig.ISO
	world_view.buildings.look_from(at if on_the_ground and at != Vector2.INF else Vector2(rig.target.x, rig.target.z) / Grid.CELL, body_scope.way if on_the_ground else Vector2.ZERO, delta)
	if on_the_ground and store.kind in ["City", "World"] and not _seeking_body:
		var next := body_scope.peek(at, String(store.city.get("id", "")) if store.kind == "City" else "", store.cities, store.near_cities, Time.get_ticks_msec())
		if next != "":
			_take_ahead(next)


func _take_ahead(city_id: String) -> void:
	var draft = await stream.peek("City", city_id)
	if draft == null or not is_inside_tree() or not store.keeps_behind or store.kind == "City" and String(store.city.get("id", "")) == city_id:
		return
	if store.take_ahead(draft) > 0:
		world_view.took_ahead()


## #237: o corpo cruzou a borda da cidade (ou entrou nela): pede já o escopo certo, sem esperar o boneco sumir. Não mexe dentro de casa.
func _follow_body_scope() -> void:
	if _inside_by_body < 0:
		await ask_scope(player_hud.fine)


## O escopo que esta posição pede: a do corpo do jogador ou, #1467, a de quem se segue.
func ask_scope(fine: Vector2) -> void:
	if _seeking_body or _inside_busy or (stage != null and stage.active) or not store.kind in ["City", "World"]:
		return
	var want: Array = BodyScope.wanted_going(store.kind, fine, body_scope.way, store.city, store.cities, store.body_reach)
	if want.is_empty() or not body_scope.may_ask(Time.get_ticks_msec()):
		return
	_seeking_body = true
	await enter_scope(String(want[0]), String(want[1]))
	_seeking_body = false


func _seek_body() -> void:
	await seek_scope_of(player_hud.npc_id, player_hud.fine)
	_body_missing_since = Time.get_ticks_msec() # dá tempo ao novo fluxo de trazer o corpo antes de perguntar de novo


## Quem não está desenhado (o corpo do jogador ou, #1467, quem se segue): a ficha diz em que cidade está, e a vista vai para lá.
func seek_scope_of(id: int, fine: Vector2) -> void:
	_seeking_body = true
	var driving: bool = player_hud.is_active
	api.invalidate_npc(id)
	var detail: Dictionary = await api.npc_detail(id)
	if detail.ok and detail.body is Dictionary and detail.body.get("currentScope") is Dictionary and player_hud.is_active == driving:
		var scope: Dictionary = detail.body.currentScope
		var city_id := String(scope.get("cityId", {}).get("value", "")) if scope.get("cityId") is Dictionary else ""
		if int(scope.get("kind", 0)) == 1 and city_id != "" and (store.kind != "City" or String(store.city.get("id", "")) != city_id):
			await enter_scope("City", city_id)
		elif int(scope.get("kind", 0)) == 0 and store.kind != "World" and (fine == Vector2.INF \
				or not BodyScope.wanted(store.kind, fine, store.city, store.cities, store.body_reach).is_empty()): # #956: perto da borda a cidade serve
			await enter_scope("World", "")
	_seeking_body = false


## #641: o observador que segue alguém em 3ª pessoa: só as peças entre a câmera e o corpo seguido são recortadas (com a janela e a porta
## presas nelas), como para quem joga; antes o prédio inteiro esmaecia e as janelas acesas ficavam no ar.
func _cover_followed() -> void:
	if world_view == null or world_view.buildings == null or rig == null:
		return
	var body: Node3D = rig.following if rig.mode == rig.THIRD and rig.following != null and is_instance_valid(rig.following) else null
	_cover_body(body)


## O recorte entre a câmera e `body` (null = nenhum), igual para quem observa e para quem joga. Com o tempo do quadro: sem ele o tempo mínimo
## do recorte não vale, e a fachada pisca quando a câmera passa por uma quina.
func _cover_body(body: Node3D) -> void:
	if body != null and rig.camera.is_inside_tree():
		var at := body.global_position if body.is_inside_tree() else body.position # #308: o morador da casa aberta é filho dela, que fica no patamar do lote
		if body.get("power") != null:
			at += body.power.drawn_at() - body.position
		world_view.buildings.set_cover_segment(rig.camera.global_position, at + Vector3(0, rig.eye_height() * 0.55, 0), maxf(get_process_delta_time(), 0.001))
	else:
		world_view.buildings.clear_cover_segment()


## #1361: quem está no colo do jogador, ou o leva, fica à vista por mais que a câmera se aproxime (na freada ela alcança o corpo e a pessoa sumia dos
## braços); quem vai no colo de outro some e volta com ele, senão ficaria no ar sozinho.
func _keep_who_is_carried(want: Dictionary) -> void:
	var me: int = player_hud.npc_id
	if rig.mode == rig.THIRD: # na 1ª pessoa o olho fica dentro do peito de quem o leva: esse segue escondido
		want.erase(_bearer_of(me))
	for id in want.keys():
		var by := _bearer_of(id)
		if by >= 0 and not want.has(by):
			want.erase(id)
	var arms = world_view.get_node_or_null("CarriedPeople")
	if arms != null:
		for id: int in arms.held:
			if want.has(arms.held[id].by) and id != me and world_view.npc_nodes.has(id):
				want[id] = true


## Quem leva esta pessoa agora, nos braços ou às costas; -1 se ninguém.
func _bearer_of(id: int) -> int:
	var arms = world_view.get_node_or_null("CarriedPeople")
	if arms != null and arms.held.has(id):
		return arms.held[id].by
	var body = world_view.npc_nodes.get(id)
	return body.carrier.npc_id if body != null and is_instance_valid(body.carrier) else -1


func _player_view_effects() -> void:
	_keep_the_body()
	_watch_the_way(get_process_delta_time())
	_follow_body_scope()
	session.warm_interior_near_body(get_process_delta_time())
	if player_hud != null and player_hud.is_active and rig.mode != rig.ISO and _inside_by_body < 0 and not stage.active \
			and not rig.opened_ids().is_empty() and Time.get_ticks_msec() - _pose_asked_ms > 1500:
		_pose_asked_ms = Time.get_ticks_msec() # #227: o desenho sugere o corpo num prédio: o motor diz se está (a pose traz o prédio)
		player_hud.sync_pose()
	var own: Node3D = player_actor() if player_hud != null and player_hud.is_active else null
	var inside: bool = stage != null and stage.active # #227: dentro da casa o mundo não é desenhado; ninguém ao redor para esconder
	var talking: bool = conversation != null and conversation.is_open and not conversation.walking # #631: a câmera enquadra o par: quem conversa nunca some, e o realce e o anel do corpo saem (vazavam pelo painel)
	var partner: int = conversation.npc_id if talking else -1
	if talking and own != null:
		_keep_talk_framed(partner)
	var want: Dictionary = {}
	if own != null and not inside and rig.mode == rig.FIRST:
		var radius: float = rig.near_person()
		var base := Grid.to_cell(own.position)
		for dx in range(-1, 2):
			for dz in range(-1, 2):
				for id in world_view.npcs.cell_members.get(base + Vector2i(dx, dz), []):
					var other = world_view.npc_nodes.get(id)
					if other != null and id != player_hud.npc_id and Vector2(other.position.x - own.position.x, other.position.z - own.position.z).length() < radius:
						want[id] = true
	if own != null and not inside and rig.mode == rig.THIRD: # #224: em 3ª pessoa, quem está colado no corpo do lado da câmera some (o corpo fica à vista)
		var cam: Vector3 = rig.camera.global_position if rig.camera.is_inside_tree() else own.position
		var toward := Vector2(cam.x - own.position.x, cam.z - own.position.z)
		var reach: float = Grid.units(2.0)
		var base3 := Grid.to_cell(own.position)
		for dx in range(-2, 3):
			for dz in range(-2, 3):
				for id in world_view.npcs.cell_members.get(base3 + Vector2i(dx, dz), []):
					var other = world_view.npc_nodes.get(id)
					if other == null or id == player_hud.npc_id or id == partner:
						continue
					var rel := Vector2(other.position.x - own.position.x, other.position.z - own.position.z)
					if rel.length() < reach and toward.length() > 0.01 and rel.dot(toward.normalized()) > 0.0 \
							and absf(rel.cross(toward.normalized())) < Grid.units(0.9):
						want[id] = true
	if own != null and not want.is_empty():
		_keep_who_is_carried(want)
	for id in _eye_hidden.keys():
		if not want.has(id):
			var back = world_view.npc_nodes.get(id)
			if back != null:
				back.set_eye_hidden(false)
			_eye_hidden.erase(id)
	for id in want:
		if not _eye_hidden.has(id):
			world_view.npc_nodes[id].set_eye_hidden(true)
			_eye_hidden[id] = true
	if own != null: # #224: em 1ª pessoa o corpo olha para onde a câmera olha (as mãos entram no quadro); correr vem do motor
		if rig.mode == rig.FIRST:
			own.aim(rig.yaw + PI)
		else:
			own.aimed = false
		own.running = player_hud.running and own.is_moving()
	_cover_body(own if not inside and rig.mode == rig.THIRD else null) # #227: a translucidez só no que fica entre a câmera e o corpo
	if own != null: # #268: visto de cima (câmera alta ou dentro de casa) o corpo conduzido leva o realce, com tamanho aparente mínimo
		var meters: float = rig.camera.global_position.distance_to(own.global_position) / maxf(Grid.units(1.0), 0.0001) if rig.camera.is_inside_tree() else 0.0
		own.set_legible(rig.mode == rig.THIRD and not talking and (inside or rig.view_pitch < deg_to_rad(-32.0) or rig.lift > Grid.units(0.5)), meters)
	var mark: int = player_hud.npc_id if own != null and rig.mode == rig.THIRD and not inside and not talking and not rig.opened_ids().is_empty() else -1
	if mark != _marked:
		var old = world_view.npc_nodes.get(_marked)
		if old != null:
			old.set_marked(false)
		if mark != -1:
			own.set_marked(true)
		_marked = mark
## AD-197p: as caixas desenhadas dos prédios perto do corpo ([id, AABB]), para o braço de mola da 3ª pessoa.
func camera_blockers() -> Array:
	var out: Array = []
	if stage != null and stage.active and player_hud != null and player_hud.is_active:
		# #227: na casa em foco contam os painéis finos dela; #249: e as cascas dos vizinhos (o mundo segue desenhado em volta)
		out.append([-1, stage.interior_view.floor_box(), stage.interior_view.floor_box(), stage.interior_view.wall_boxes(), true, stage.interior_view.room_boxes()])
	if world_view == null or world_view.buildings == null:
		return out
	out.append_array(_near_buildings())
	return out


## #641: a câmera pede os prédios a cada quadro (o braço, a rede de segurança e a translucidez): a lista dos de perto é guardada e só
## refeita quando um prédio muda (`revision`), a casa em foco muda ou o alvo anda mais que a folga. Antes varria a cidade toda por quadro.
const NEAR_SLACK_M := 6.0
var _near_list: Array = []
var _near_key: Array = []


func _near_buildings() -> Array:
	var near: Vector3 = rig.target
	var covered: int = stage.covered_building if stage != null and stage.active else -2
	var slack: float = Grid.units(NEAR_SLACK_M)
	var climbed: int = PowerClimb.building_of(rig.following) if rig.fx_lifts else -1 # #953
	if _near_key.size() == 4 and int(_near_key[0]) == world_view.buildings.revision and int(_near_key[1]) == covered and int(_near_key[3]) == climbed \
			and near.distance_to(_near_key[2]) < slack:
		return _near_list
	_near_key = [world_view.buildings.revision, covered, near, climbed]
	_near_list = []
	for id in world_view.buildings.nodes:
		if id == covered:
			continue # a casa em foco substitui este prédio
		var node: Node = world_view.buildings.nodes[id]
		var box: AABB = node.get_meta("box", AABB())
		if box.size == Vector3.ZERO:
			continue
		var center := box.get_center()
		var reach: float = (rig.third_distance() + Grid.units(rig.OPEN_M)) * rig.THIRD_SCALE_MAX + box.size.length() * 0.5 + 1.0 + slack
		if absf(center.x - near.x) > reach or absf(center.z - near.z) > reach:
			continue
		if id == climbed: # quem está agarrado nele ou no telhado está fora dele: contam a parede e as águas, não a caixa até a cumeeira
			for slab in ClimbSkin.slabs(ClimbSkin.of(node)):
				_near_list.append([id, slab, slab, []])
			continue
		_near_list.append([id, box, node.get_meta("shell", box.grow(Grid.units(0.3))), node.get_meta("walls", [])]) # AD-197s: [id, caixa (onde o corpo está), casca (o que a câmera não toca), paredes (AD-197s2)]
	return _near_list


var side_panel: Control ## AD-197p: inspetor e ficha (lado direito do espectador)
var help_label: Label ## AD-197p: rodapé de atalhos (espectador ou jogador)


## AD-197d: golpe no NPC sob a mira (a tecla de golpe das Opções); o motor valida o alcance.
func strike_at(screen_position: Vector2) -> void:
	var hit: Dictionary = selection.hit_at(screen_position)
	if not hit.is_empty() and String(hit.kind) == Registry.PERSON:
		await player_hud.strike(int(hit.id))


## Pede a conversa com o NPC (atalho T); o servidor aceita ou recusa e a janela explica o motivo. #631: com um corpo, a conversa é a do
## E (o motor valida o alcance: só quem está ao lado, no mesmo andar); a do observador não tem corpo nem distância.
func talk_to(id: int) -> void:
	if player_hud != null and player_hud.is_active:
		await player_hud.interact({"text": "Conversar", "kind": "person", "id": id, "verb": "talk", "resource": -1})
		return
	await conversation.start(id, registry.person_name(id))


var _talk_framed := false


## #631: a figura desenhada de quem conversa: dentro da casa em foco, a da casa (a do mundo fica escondida lá).
func talk_actor(id: int) -> Node3D:
	if stage != null and stage.active:
		var inner = stage.interior_view.occupant_nodes.get(id)
		if inner != null and is_instance_valid(inner) and inner.is_visible_in_tree():
			return inner
	return _actor_by_id(id)


## #631: a conversa do corpo abre com os dois no quadro: a câmera mira o meio do par e gira para vê-los de lado (na 1ª pessoa, olha para quem fala).
func frame_conversation(id: int) -> void:
	var own := player_actor()
	var other := talk_actor(id)
	if own == null or other == null or own == other or rig == null or rig.mode == rig.ISO:
		return
	var own_at := Vector2(own.position.x, own.position.z)
	var other_at := Vector2(other.position.x, other.position.z)
	rig.frame_talk(other, _talk_covers, _talk_framed and not _talk_pair.is_empty() and rig.mode != _talk_pair[3])
	if stage != null:
		stage.interior_view.also_seen = other
	_talk_framed = true
	_talk_pair = [other, own_at, other_at, rig.mode]


## O que cobre a tela durante a conversa: a coluna dela e o cartão do corpo.
func _talk_covers() -> Array:
	var out: Array = []
	for panel in [conversation, player_frame.card if player_frame != null else null]:
		if panel is Control and panel.is_visible_in_tree():
			out.append(panel.get_global_rect())
	return out


## #665: a figura desenhada de quem conversa pode mudar com a conversa aberta (o motor a põe na casa: a da rua some e a de dentro está noutro
## ponto), o par pode andar dentro de casa, e a conversa reaberta em cima da outra perde o quadro quando a de antes fecha. Refaz o
## enquadramento só nesses casos; o giro do mouse do jogador fica.
const TALK_MOVED := 0.5 ## unidades
var _talk_pair: Array = []


func _keep_talk_framed(id: int) -> void:
	var own := player_actor()
	var other := talk_actor(id)
	if own == null or other == null or own == other:
		return
	var moved: bool = stage != null and stage.active and not _talk_pair.is_empty() \
			and (Vector2(own.position.x, own.position.z).distance_to(_talk_pair[1]) >= TALK_MOVED
			or Vector2(other.position.x, other.position.z).distance_to(_talk_pair[2]) >= TALK_MOVED)
	if _talk_framed and not _talk_pair.is_empty() and other == _talk_pair[0] and not moved and rig.mode == _talk_pair[3]: # C troca de pessoa: outra conta
		return
	frame_conversation(id)


func _unframe_conversation() -> void:
	if not _talk_framed:
		return
	_talk_framed = false
	_talk_pair = []
	if stage != null:
		stage.interior_view.also_seen = null
	if rig != null:
		rig.set_scene_framing(false) # solta o par


## Criar família com o mundo rodando (ADR-0033): o mesmo criador de pessoas, enviado ao servidor família a família.
func open_family_builder() -> void:
	if family_builder != null:
		return
	family_builder = FamilyBuilder.new()
	family_builder.setup([], professions, [], skills)
	_ui.add_child(family_builder)
	family_builder.cancelled.connect(_close_family_builder)
	family_builder.done.connect(func(families: Array):
		_close_family_builder()
		await admin_window.create_households(families))


func _close_family_builder() -> void:
	family_builder.queue_free()
	family_builder = null


## Data do mundo de um tick (calendário do servidor): "Ano 3 · Mês 2 · Dia 9 · 14:00".
func _date_text(tick: int) -> String:
	var date: Dictionary = day_cycle.date_parts(float(tick))
	var hour := int(fmod(float(tick), day_cycle.hours_per_day) / day_cycle.hours_per_day * 24.0)
	return "Ano %d · Mês %d · Dia %d · %02d:00" % [date.year, date.month, date.day, hour]


# --- teclado e mouse ---------------------------------------------------------


# --- teclado e mouse (Shortcuts) ---------------------------------------------

func _notification(what: int) -> void:
	window_return.note(what)


func _unhandled_input(event: InputEvent) -> void:
	Shortcuts.handle(self, event)
