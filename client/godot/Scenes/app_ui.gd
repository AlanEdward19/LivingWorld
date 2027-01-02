extends RefCounted
## Monta a interface do App (barra do topo, inspetor, lista, janelas, minimapa, avisos, ajuda, dica e carregamento)
## e liga os sinais de cada painel às ações do App. Só construção: comportamento mora no App e nos módulos.
const WorldTime := preload("res://Contract/world_time.gd")
const Grid := preload("res://Scenes/grid.gd")
const GUEST_BALLOON_M := 10.0 ## playtest 9: até onde a pessoa perto do corpo recebe balão (o visitante)

const Hotbar := preload("res://Scenes/hotbar.gd") ## #1452
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const Panels := preload("res://Scenes/panels.gd")
const UiTheme := preload("res://Scenes/ui_theme.gd")
const ObserverMenu := preload("res://Scenes/observer_menu.gd") ## #1190: o ☰ da barra
const Registry := preload("res://Store/entity_registry.gd")
const Minimap := preload("res://Scenes/minimap.gd")
const PlayMinimap := preload("res://Scenes/minimap_play.gd")
const MapWindow := preload("res://Scenes/map_window.gd")
const Shortcuts := preload("res://Scenes/shortcuts.gd")
const Toasts := preload("res://Scenes/toasts.gd")
const SecretView := preload("res://Scenes/secret_view.gd")
const EmergencyView := preload("res://Scenes/emergency_view.gd")
const Feedback := preload("res://Scenes/feedback.gd")
const StreetStyle := preload("res://Scenes/render/street_style.gd")
const SeasonPalette := preload("res://Scenes/render/season_palette.gd")
const Modal := preload("res://Scenes/modal.gd")
const PopupHold := preload("res://Scenes/popup_hold.gd")
const InteriorStage := preload("res://Scenes/interior_stage.gd")
const Inspector := preload("res://Scenes/inspector.gd")
const BrainPanel := preload("res://Scenes/brain_panel.gd")
const ConversationWindow := preload("res://Scenes/conversation_window.gd")
const MindWindow := preload("res://Scenes/mind_window.gd") ## #207
const GhostView := preload("res://Scenes/ghost_view.gd") ## #783
const NarrativeWindow := preload("res://Scenes/narrative_window.gd")
const AdminWindow := preload("res://Scenes/admin_window.gd")
const EconomyWindow := preload("res://Scenes/economy_window.gd")
const TechnologyWindow := preload("res://Scenes/technology_window.gd")
const SocietyWindow := preload("res://Scenes/society_window.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")
const PlayerFrame := preload("res://Scenes/player_frame.gd")
const PlayerMenu := preload("res://Scenes/player_menu.gd") ## #1189
const KeyLessons := preload("res://Scenes/key_lessons.gd")
const BuyMode := preload("res://Scenes/buy_mode.gd")
const AimHighlight := preload("res://Scenes/aim_highlight.gd")
const GroundSacks := preload("res://Scenes/ground_sacks.gd")
const ReachRing := preload("res://Scenes/reach_ring.gd")
const HomeFreightLayer := preload("res://Scenes/home_freight_layer.gd")
const CharacterCreator := preload("res://Scenes/character_creator.gd")
const PlayerProfile := preload("res://Contract/player_profile.gd")
const WorldView := preload("res://Scenes/world_view.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")
const Underground := preload("res://Scenes/underground.gd")
const SkyLife := preload("res://Scenes/sky_life.gd")
const Ambience := preload("res://Scenes/ambience.gd")
const FireSound := preload("res://Scenes/fire_sound.gd")
const DayCycle := preload("res://Scenes/day_cycle.gd")
const IncursionSky := preload("res://Scenes/incursion_sky.gd")
const EventTimeline := preload("res://Scenes/event_timeline.gd")
const PauseMenu := preload("res://Scenes/pause_menu.gd")
const MultiverseGate := preload("res://Scenes/multiverse/multiverse_gate.gd")
const FirstSteps := preload("res://Scenes/first_steps.gd")
const LoadingScreen := preload("res://Scenes/menu/loading_screen.gd")
const FrameCost := preload("res://Contract/frame_cost.gd")
const Prewarm := preload("res://Scenes/render/prewarm.gd")

## A linha do rodapé, com as teclas de agora. AD-197p: no modo jogador, as dele no lugar das do espectador.
static func help_text(playing := false) -> String:
	return PlayPrefs.fill("{move}: andar · {interact}: interagir · {person_menu}: você · Esc: pausa" if playing
		else ("A: ver, de novo: entrar · {watch_window}: mundo · {watch_layers}: camadas · Start: menu" if PlayPrefs.on_pad
		else "Clique: ver, duplo: entrar · {watch_window}: mundo · {watch_layers}: camadas · {help}: ajuda"))


const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const WorldWindow := preload("res://Scenes/world_window.gd")
const LauncherText := preload("res://Scenes/menu/launcher_text.gd")


static func build(app) -> void:
	var started := Time.get_ticks_usec()
	var ui := Control.new()
	ui.set_anchors_preset(Control.PRESET_FULL_RECT)
	ui.mouse_filter = Control.MOUSE_FILTER_IGNORE
	ui.theme = UiTheme.build()
	app._ui = ui
	var layer := CanvasLayer.new()
	layer.layer = 5
	app.add_child(layer)
	layer.add_child(ui)
	app.modal = Modal.new() # #240: o registro único de popup aberto (popup novo: `app.modal.watch(controle)`)
	app.stage = InteriorStage.new()
	app.stage.interior_view.furniture_outdated.connect(func(): app.session.refresh_interior()) # #516: a enxerga posta na hora de deitar aparece para quem já olhava a casa
	ui.add_child(app.stage)
	app.stage.world = app.world_view # #227: o mundo que a casa em foco esconde
	var center := _layer_of(ui, "Center") # #1442: barra, HUD e janelas numa área central: na tela ultrawide não vão parar nos cantos
	app.wide_ui = _layer_of(ui, "Wide")
	var fit := func() -> void:
		var room: float = Kit.side_room(ui.size)
		center.offset_left = room
		center.offset_right = -room
	ui.resized.connect(fit)
	fit.call()
	FrameCost.add("app.build_ui", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	_top_bar(app, center)
	await _side(app, center, started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	await _windows(app, center, started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	_bottom(app, center)
	_overlays(app, ui)
	app.underground.bind(app, ui)
	app.minimap.visibility_changed.connect(func(): place_list(app)) # #436: a lista desce quando o minimapa aparece
	place_list(app)
	hold_hover_on_open(app)
	FrameCost.add("app.build_ui", started) # #536: cada quadro do nascimento do jogo (diagnóstico do `meter`)


static func _layer_of(ui: Control, called: String) -> Control:
	var layer := Control.new()
	layer.name = called
	layer.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	layer.mouse_filter = Control.MOUSE_FILTER_IGNORE
	ui.add_child(layer)
	return layer


## #536: o jogo nasce em vários quadros (antes, um só de 300–700 ms com a tela parada), atrás da tela de entrada, que nasce primeiro.
## Nos testes (fatias sem limite) e fora da árvore, tudo no mesmo quadro, como antes.
static func _breathe(app) -> void:
	if not FrameCost.unbounded_slices and app.is_inside_tree():
		await app.get_tree().process_frame


## #536: a tela de entrada nasce antes de tudo (cena e interface), numa camada acima da interface: o jogo monta por baixo, em vários
## quadros, e ela é o que se vê.
static func cover(app) -> void:
	_loading(app, UiTheme.build())


static func _loading(app, theme: Theme) -> void:
	preload("res://Scenes/render/avenue_layer.gd").rushed = true # #1505: atrás da tela de entrada a rua vem em fatias maiores
	if app.loading != null and is_instance_valid(app.loading): # #1446: abrir o mundo de novo troca a tela de entrada; a de antes ficava por cima e levava o clique
		app.loading.get_parent().get_parent().queue_free()
	var layer := CanvasLayer.new()
	layer.name = "LoadingLayer"
	layer.layer = 6
	app.add_child(layer)
	var holder := Control.new()
	holder.set_anchors_preset(Control.PRESET_FULL_RECT)
	holder.mouse_filter = Control.MOUSE_FILTER_IGNORE
	holder.theme = theme
	layer.add_child(holder)
	var loading := LoadingScreen.new()
	holder.add_child(loading)
	loading.set_heading("Entrando no mundo")
	loading.set_stage(2) # #536: o jogo nasce e lê o catálogo; o retrato e o mapa são as etapas seguintes
	app.loading = loading


const TIME_SAMPLE := "Ano 100 · Mês 12 · Dia 30 · 00:00 · Entardecer  ⏸" ## #533: o pior relógio que a barra mostra (#557: o 100º ano é o "Ano 100")
const SPEED_SAMPLE := "300×" ## #535: o seletor mostra os rótulos da régua do jogador (o tempo de jogo por segundo vai na dica)
const CRUMB_CAP := 340.0 ## #1225: até onde o nome do lugar e o de quem se segue podem ir na barra
const FOLLOW_CAP := 230.0
const SIDE_W := 322.0 ## a coluna da ficha (e a margem dela)
const COMPACT_BELOW := 1500.0 ## #533: abaixo disso (janela 1280) o "◀ Mundo" vira só a seta, com a dica completa


static func text_width(control: Control, sample: String, size: int) -> float:
	return ceilf(control.get_theme_font("font").get_string_size(control.tr(sample), HORIZONTAL_ALIGNMENT_LEFT, -1, size).x) + 4.0


## #533: a barra do topo cabe em qualquer largura: #1190: são no máximo cinco controles (voltar ao mundo, o lugar, pausa, velocidade e o menu).
static func fit_top_bar(app, width: float) -> void:
	app.world_button.text = "◀" if width < COMPACT_BELOW else "◀ Mundo"


## #1225: o rótulo da barra com a largura do próprio texto, até o teto (na barra estreita, metade). Roda quando o rótulo se redesenha, isto é,
## quando o texto muda.
static func fit_name(label: Label, cap: float, width: float) -> void:
	var margins := label.get_theme_stylebox("normal").get_minimum_size().x
	var wanted := 0.0 if label.text == "" else minf(text_width(label, label.text, label.get_theme_font_size("font_size")) + margins, cap * (0.5 if width < COMPACT_BELOW else 1.0))
	if not is_equal_approx(label.custom_minimum_size.x, wanted):
		label.custom_minimum_size.x = wanted


static func _top_bar(app, ui: Control) -> void:
	var top := PanelContainer.new()
	app.top_bar = top # #222: some no modo jogador (a moldura mostra a hora)
	top.set_anchors_preset(Control.PRESET_TOP_WIDE)
	top.offset_left = 8
	top.offset_right = -8
	top.offset_top = 8
	ui.add_child(top)
	var bar := HBoxContainer.new()
	top.add_child(bar)
	app.breadcrumb = Label.new()
	app.breadcrumb.text = "Mundo"
	app.breadcrumb.add_theme_font_size_override("font_size", 19)
	app.breadcrumb.clip_text = true # #222: nome longo corta em vez de empurrar os botões para fora da tela
	app.breadcrumb.draw.connect(func(): fit_name(app.breadcrumb, CRUMB_CAP, ui.size.x)) # #1225: a largura do nome, não uma fatia da sobra
	app.breadcrumb.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	app.breadcrumb.mouse_filter = Control.MOUSE_FILTER_STOP # #222: clicar no nome da cidade abre a ficha dela
	app.breadcrumb.mouse_default_cursor_shape = Control.CURSOR_POINTING_HAND
	app.breadcrumb.tooltip_text = "Clique para ver a ficha da cidade"
	app.breadcrumb.gui_input.connect(func(event: InputEvent):
		if event is InputEventMouseButton and event.pressed and event.button_index == MOUSE_BUTTON_LEFT and app.store.kind == "City":
			app._show_city_summary(String(app.store.city.id)))
	bar.add_child(app.breadcrumb)
	app.world_button = Button.new()
	app.world_button.text = "◀ Mundo" # #222: curto (a barra estourava com nome de cidade longo)
	app.world_button.tooltip_text = "Sai da cidade e mostra o mundo todo"
	app.world_button.visible = false
	app.world_button.pressed.connect(func(): app.enter_scope("World", ""))
	bar.add_child(app.world_button)
	app.follow_label = Label.new()
	app.follow_label.add_theme_color_override("font_color", Color("9fe0a8"))
	app.follow_label.clip_text = true
	app.follow_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	app.follow_label.draw.connect(func(): fit_name(app.follow_label, FOLLOW_CAP, ui.size.x)) # #1225: sem isto a largura era zero e o texto não aparecia
	bar.add_child(app.follow_label)
	bar.pre_sort_children.connect(func(): # #1442: a janela mudou de largura: o nome se mede antes de a barra se arrumar, não um quadro depois
		fit_name(app.breadcrumb, CRUMB_CAP, ui.size.x)
		fit_name(app.follow_label, FOLLOW_CAP, ui.size.x))
	var left_spacer := Control.new()
	left_spacer.custom_minimum_size.x = 12
	bar.add_child(left_spacer)
	app.time_label = Label.new()
	app.time_label.add_theme_font_size_override("font_size", 18)
	app.time_label.add_theme_color_override("font_color", Color("ffe9a6"))
	app.time_label.custom_minimum_size.x = text_width(app.time_label, TIME_SAMPLE, 18) # #533: largura fixa; o texto muda, os botões não pulam
	app.time_label.clip_text = true
	app.time_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	bar.add_child(app.time_label)
	app.weather_label = Label.new() # AD-180: tempo do dia (estado, sensação, vento, chão, seca/ondas); detalhes na dica
	app.weather_label.add_theme_font_size_override("font_size", 15)
	app.weather_label.add_theme_color_override("font_color", Color("cfe3f0"))
	app.weather_label.mouse_filter = Control.MOUSE_FILTER_STOP
	app.weather_label.clip_text = true # #222: o detalhe do tempo vai na dica; na barra, o que couber
	app.weather_label.text_overrun_behavior = TextServer.OVERRUN_TRIM_WORD_ELLIPSIS
	app.weather_label.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	app.weather_label.size_flags_stretch_ratio = 100.0 # #1225: leva toda a sobra; o vão depois dele só vale sem clima
	app.weather_label.visible = false
	bar.add_child(app.weather_label)
	var right_spacer := Control.new()
	right_spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	bar.add_child(right_spacer)
	app.clock_panel = Panels.ClockPanel.new()
	app.clock_panel.api = app.api
	app.clock_panel.status_changed.connect(app._on_clock_status)
	app.clock_panel.released.connect(func(): # #1033
		app.pause_menu.time_ran_again()
		app.toasts.push("O tempo voltou a andar sem você pedir: a pausa venceu ou outra pessoa a soltou."))
	app.clock_panel.show_status_text = false # o relógio do topo já diz ano e pausa; a linha técnica vira dica (cabe em 1280)
	bar.add_child(app.clock_panel)
	app.clock_panel.speed_picker.custom_minimum_size.x = text_width(app.clock_panel.speed_picker, SPEED_SAMPLE, 16) + 44 # #533: todo degrau ocupa o mesmo lugar
	if not app.admin_enabled:
		app.clock_panel.set_control_enabled(false, LauncherText.no_admin())
	app.menu_button = Button.new()
	app.menu_button.text = "☰ Menu"
	app.menu_button.tooltip_text = "Camadas do mapa, pessoas, ajuda, opções e sair"
	bar.add_child(app.menu_button)
	app.observer_menu = ObserverMenu.new(app, app.menu_button)
	ui.resized.connect(func(): fit_top_bar(app, ui.size.x))
	fit_top_bar(app, ui.size.x)
	var notices := VBoxContainer.new() # #1225: os avisos sob a barra, um embaixo do outro e entre as colunas dos lados: cabem inteiros e não se cobrem
	notices.set_anchors_and_offsets_preset(Control.PRESET_TOP_WIDE)
	notices.offset_left = SIDE_W
	notices.offset_right = -SIDE_W
	notices.offset_top = 60
	notices.mouse_filter = Control.MOUSE_FILTER_IGNORE
	ui.add_child(notices)
	app.pause_label = Label.new() # quem pausou, desde quando e o motivo
	app.pause_label.visible = false
	app.pause_label.add_theme_color_override("font_color", Color("ffcf4a"))
	app.banner = Label.new()
	app.banner.visible = false
	app.banner.add_theme_color_override("font_color", Color("ffcf4a"))
	app.banner.add_theme_font_size_override("font_size", 22)
	app.spectator_banner = Label.new() # #63: a faixa do modo espectador (abaixo da barra do topo)
	app.spectator_banner.visible = false
	app.spectator_banner.text = app.SPECTATOR_TEXT
	app.spectator_banner.add_theme_color_override("font_color", Color("9fd4ff"))
	app.spectator_banner.add_theme_font_size_override("font_size", 15)
	var backing := StyleBoxFlat.new() # legível sobre a neve e sobre a noite
	backing.bg_color = Color(0.05, 0.06, 0.09, 0.78)
	backing.set_corner_radius_all(6)
	backing.content_margin_left = 10
	backing.content_margin_right = 10
	backing.content_margin_top = 2
	backing.content_margin_bottom = 3
	notices.resized.connect(func(): for notice: Label in notices.get_children(): notice.queue_redraw())
	app.clash_banner = Label.new() # #695
	app.clash_banner.visible = false
	app.clash_banner.add_theme_color_override("font_color", Color("ff9d7a"))
	for notice: Label in [app.pause_label, app.spectator_banner, app.clash_banner, app.banner]:
		notice.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
		notice.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		notice.size_flags_horizontal = Control.SIZE_SHRINK_CENTER
		notice.add_theme_stylebox_override("normal", backing)
		notice.draw.connect(func(): fit_name(notice, notices.size.x, COMPACT_BELOW))
		notice.mouse_filter = Control.MOUSE_FILTER_IGNORE
		notices.add_child(notice)


static func _side(app, ui: Control, started: int = 0) -> void:
	var scroll := ScrollContainer.new() # #222: a ficha longa rola dentro da tela em vez de sair por baixo
	scroll.set_anchors_preset(Control.PRESET_RIGHT_WIDE)
	scroll.offset_left = -314
	scroll.offset_right = -8
	scroll.offset_top = 64
	scroll.offset_bottom = -40
	scroll.horizontal_scroll_mode = ScrollContainer.SCROLL_MODE_DISABLED
	scroll.mouse_filter = Control.MOUSE_FILTER_PASS
	ui.add_child(scroll)
	var side := VBoxContainer.new()
	side.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	scroll.add_child(side)
	app.side_panel = scroll
	var inspector := Inspector.new()
	inspector.reader = app.api
	inspector.registry = app.registry
	inspector.store = app.store
	inspector.labels = app.labels
	inspector.date_of = app._date_text
	inspector.hours_per_day = func() -> float: return app.day_cycle.hours_per_day
	inspector.event_point = func(id: int) -> Vector3: return app.world_view.events.positions.get(id, Vector3.INF)
	inspector.point_of = func(entity: Dictionary) -> Vector3: return app.point_of(entity)
	inspector.follow_requested.connect(func(entity: Dictionary): app.follow(entity))
	inspector.unfollow_requested.connect(func(): app.unfollow())
	inspector.city_enter_requested.connect(func(id: String): app.enter_scope("City", id))
	inspector.watching_only = func() -> bool: return app.spectating
	inspector.is_followed = func(entity: Dictionary) -> bool: return app.director.active() and app.registry.key(app.director.target) == app.registry.key(entity)
	inspector.city_is_open = func(id: String) -> bool: return app.store.kind == "City" and String(app.store.city.get("id", "")) == id
	inspector.enter_requested.connect(func(id: int): app.enter_building(id))
	inspector.trades_requested.connect(func(id: int): app.open_trades(id))
	inspector.focus_requested.connect(app.focus_point)
	inspector.powers_requested.connect(func(id: int, who: String, take: bool): app.open_powers(id, who, take))
	side.add_child(inspector)
	app.inspector = inspector
	var npc_panel = inspector.npc_panel
	app.npc_panel = npc_panel
	app.city_panel = inspector.city_panel
	npc_panel.api = app.api
	npc_panel.labels = app.labels
	npc_panel.name_of = func(id: int) -> String: return app.registry.person_name(id)
	npc_panel.profession_name_of = func(id: int) -> String: return app.registry.profession_name(id)
	npc_panel.skill_name_of = func(id: int) -> String: return String(app.registry.skills.get(id, "habilidade %d" % id))
	npc_panel.highlight.connect(func(id: int): app._highlight(id))
	npc_panel.model_known.connect(app._apply_model)
	npc_panel.incarnate_requested.connect(func(id: int): app.incarnate(id))
	npc_panel.brain_requested.connect(func(id: int): app.open_brain(id))
	npc_panel.conversation_requested.connect(func(id: int): app.talk_to(id))
	npc_panel.culture_shown.connect(func(id: int): app._probe_technologies(id))
	npc_panel.technologies_requested.connect(func(id: int): app._show_technologies(id))
	npc_panel.trades_requested.connect(func(workplace_id: int): app.open_trades(workplace_id))
	npc_panel.warning.connect(func(text: String): app.toasts.push(text))
	npc_panel.biography_requested.connect(func(id: int): app.open_biography(id))
	npc_panel.presented.connect(func(_id: int, detail: Dictionary): app.note_home_food(detail)) # #322: a ficha de quem mora na casa aberta
	app.city_panel.treasury_requested.connect(func(city_id: String): app.open_treasury(city_id))
	app.city_panel.anonymous_requested.connect(func(id: int): app.select_npc(id))
	app.city_panel.chronicle_requested.connect(func(city_id: String): app.open_chronicle(city_id))
	app.city_panel.beliefs_requested.connect(func(city_id: String): app.open_beliefs(city_id))
	app.city_panel.history_requested.connect(func(city_id: String): app.open_city_history(city_id))
	app.store.npc_changed.connect(app._on_focus_action)
	app.store.npc_changed.connect(app._on_engine_moved) # #956
	app.store.npc_observed.connect(app._on_body_observed) # #956
	FrameCost.add("app.build_ui", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.player_hud = PlayerHud.new()
	app.player_hud.api = app.api
	app.player_hud.labels = app.labels
	app.player_hud.player_id = app.player_id if app.player_id != "" else PlayerProfile.load_or_create()
	app.player_hud.session_enabled = true
	app.player_hud.turned.connect(func(by: Vector2): app.rig.look(by)) # #1361: o analógico direito
	app.player_hud.strike_wanted.connect(func(): app.Shortcuts.click(app, app.aim_point(), true))
	app.player_hud.settings = app.settings # #238: o guia da primeira posse lembra, nas preferências locais, em que mundo já foi visto
	Registry.admin_names = app.admin_enabled # #1462: o administrador vê, marcado, o nome que o corpo não sabe
	app.player_hud.full_possession = app.admin_enabled # #222: jogo local (admin): posse plena, sem recusa de vontade # AD-197a: sessão por token e canal persistente; o id local fica só como reserva
	app.player_hud.wheel.window_open = func() -> bool: return app.player_hud.body_keys_off() or app.player_frame.menu_open() # #1452: a roda tem um dono só (`wheel_turn.gd`)
	app.player_hud.wheel.super_on = func() -> bool: return app.player_hud.run_ceiling > 0.0 and app.player_hud.run.full
	app.player_hud.wheel.super_turn = func(clicks: int) -> void: app.player_hud.hold_pace(clicks)
	app.player_hud.wheel.bar_turn = func(clicks: int) -> void: app.player_hud.hotbar.step(clicks)
	app.player_hud.unclaimed.connect(func(button: InputEventJoypadButton): app.Shortcuts.unclaimed(app, button))
	app.player_hud.warning.connect(func(text: String): app.toasts.push(text))
	app.player_hud.can_resume = func() -> bool: return app.clock_panel != null and app.clock_panel.can_control # #942
	app.player_hud.resume_world = func() -> void: await app.clock_panel.command("resume")
	app.player_hud.pause_noticed.connect(func(): app.clock_panel.refresh())
	app.player_hud.actor_of = func(id: int) -> Node3D: # #271: o balão vai ao desenho da pessoa, na rua ou dentro da casa em foco
		var node = app.world_view.npc_nodes.get(id)
		if node != null and is_instance_valid(node):
			return node
		return app.stage.interior_view.occupant_nodes.get(id) if app.stage != null and app.stage.active else null
	app.player_hud.guests_of = func() -> Array: # playtest 9: o balão também vai a quem está perto do corpo (o visitante, desenhado na rua ou dentro da casa em foco)
		var me: Node3D = app.player_actor()
		var near: Array = []
		if me == null:
			return near
		for id in app.world_view.npc_nodes:
			var node = app.world_view.npc_nodes[id]
			if node != null and is_instance_valid(node) and node != me and node.visible:
				var gap: float = node.global_position.distance_to(me.global_position)
				if gap <= Grid.units(GUEST_BALLOON_M):
					near.append([gap, int(id)])
		for id in app.stage.interior_view.occupant_nodes if app.stage != null and app.stage.active else []:
			var node2 = app.stage.interior_view.occupant_nodes[id]
			if node2 != null and is_instance_valid(node2) and node2 != me and not near.any(func(p): return p[1] == int(id)):
				near.append([0.0, int(id)])
		near.sort_custom(func(a, b): return a[0] < b[0])
		return near.map(func(p): return p[1])
	app.player_hud.held_warning.connect(func(text: String): app.toasts.push(text, false, 10.0)) # #270
	app.player_hud.warning_gone.connect(func(prefix: String): app.toasts.dismiss(prefix))
	app.player_hud.released.connect(func(): app.player_released())
	app.player_hud.return_requested.connect(func(id: int): app.incarnate(id)) # #63: "Voltar como Ana" (o personagem próprio volta onde estava)
	app.player_hud.switched.connect(app._on_player_switched)
	app.player_hud.passage_wanted.connect(func(means: Dictionary): app.multiverse.open_means(means)) # #1167
	app.player_hud.body_away.connect(app._on_player_away) # #263: o corpo no turno de trabalho some do mapa
	app.player_hud.set_anchors_preset(Control.PRESET_TOP_WIDE)
	app.player_hud.offset_left = 310
	app.player_hud.offset_right = -316
	app.player_hud.offset_top = 60
	ui.add_child(app.player_hud)
	var sacks := GroundSacks.new() # #1451
	app.world_view.add_child(sacks)
	app.player_hud.offered.connect(func(offers: Array):
		var own: Node3D = app.player_actor()
		sacks.sync(offers, own.position.y if own != null else 0.0))
	# AD-197d/197j: WASD relativo ao olhar da câmera; o passo previsto e corrigido pelo motor; golpe, nomes e mira
	app.player_hud.heading = app.rig.heading
	# #633: o aviso de "Sem personagem" (aberto sem o jogador pedir) recolhe quando a cena muda ou uma janela de informação toma a área
	app.router.docked.connect(func(_window: Control): app.player_hud.collapse_notice())
	app.rig.mode_changed.connect(func(_mode: String): app.player_hud.collapse_notice())
	app.player_hud.aim_look = app.rig.heading # #243: o alvo do E é o que está sob o olhar
	app.player_hud.arrival_facing.connect(func(direction: Vector2): app.rig.yaw = app.arrival_yaw(direction)) # #225: quem chega olha da porta para a rua (#529: com a 3ª pessoa livre atrás)
	app.player_hud.predicted.connect(app._on_player_predicted)
	app.player_hud.confirmed.connect(app._on_player_confirmed)
	app.player_hud.rejected.connect(app._on_player_rejected)
	app.player_hud.conversation_opened.connect(func(id: int, name: String, session: int):
		app._on_player_menu(true)
		app.conversation.game_style = app.player_mode # #233: caixa de diálogo de jogo com escolhas (e números)
		app.conversation.player_id = app.player_hud.player_id # #455: as falas são do corpo de quem joga, do motor
		app.frame_conversation(id) # #631: a câmera põe os dois no quadro (o painel fica na coluna da direita)
		app.conversation.attach(id, name if name != "" else app.registry.person_name(id), session)) # #631: o T não passa pela lista de ofertas: o nome vem de quem é
	app.player_hud.input_blocked = func() -> bool: return app.modal.active or (app.multiverse != null and app.multiverse.holds_body()) # #240: qualquer popup aberto, não só a conversa; #695: sob a passagem o corpo não anda
	app.player_hud.crossing = func() -> bool: return app.multiverse != null and app.multiverse.holds_body()
	app.player_hud.target_changed.connect(app._on_player_target)
	app.player_hud.placed.connect(app._on_player_placed)
	app.player_hud.carried.connect(app._on_body_carried) # #956
	app.player_hud.struck.connect(app._on_player_struck)
	app.player_hud.struck_result.connect(app._on_player_struck_result) # #234: combate: reação no alvo e no corpo pelo resultado do motor
	app.player_hud.defended.connect(app._on_player_defended)
	app.player_hud.guard_changed.connect(app._on_player_guard_changed)
	app.player_hud.incoming.connect(app._on_player_incoming)
	app.player_hud.glided.connect(app._on_player_fine)
	app.player_hud.neighborhood = app.player_neighborhood # #229: paredes e gente ao redor do corpo
	app.player_hud.settled.connect(app._on_player_fine)
	app.player_hud.stairs_of = func() -> Array: return app.stage.interior_view.stairs if app.stage != null and app.stage.active else [] # #182
	app.player_hud.camera_swings = func() -> bool: return app.rig.mode == app.rig.THIRD
	app.player_hud.climbed.connect(func(height: float): app.stage.interior_view.climb_to(height))
	app.player_hud.stair_turned.connect(func(by: float): app.rig.yaw = wrapf(app.rig.yaw - by, -PI, PI))
	app.player_hud.menu_toggled.connect(app._on_player_menu)
	app.player_hud.resource_name_of = func(id: int) -> String: return String(app.registry.resources.get(id, "recurso %d" % id))
	app.player_hud.place_name_of = func(id: int) -> String: return preload("res://Scenes/render/building_labels.gd").place_name(id, app.store, app.registry) # #602
	app.player_hud.sex_of = func(id: int) -> Variant: return app.store.npcs[id].obs.get("sex") if app.store != null and app.store.npcs.has(id) and app.store.npcs[id].get("obs") is Dictionary else null # #593
	FrameCost.add("app.build_ui", started) # #561: cada janela pesada num quadro (eram 100–160 ms sem rótulo, a tela de entrada parava)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.player_frame = PlayerFrame.new() # #222: a moldura de jogo do modo jogador (barras, dica do E, teclas, menu do E)
	app.player_frame.floor_label = app.stage.floor_label # #595: o rótulo do andar entra na pilha da base do HUD (e no teste de sobreposição)
	app.stage.popup_open = func() -> bool: return app.modal != null and app.modal.active # #658: com a conversa (ou outro popup) aberta o rótulo do andar sai
	app.stage.slot_sources.append(app.player_frame)
	ui.add_child(app.player_frame)
	app.player_hud.frame = app.player_frame
	Hotbar.attach(app) # #1452
	app.player_frame.focus.wanted = func() -> bool: return app.settings == null or app.settings.fight_focus # #929
	if app.settings != null:
		quiet_player(app, app.settings)
	app.player_menu = PlayerMenu.new(app)
	app.player_frame.device_changed.connect(app.on_device)
	app.player_frame.chosen.connect(func(entry: Dictionary): app.player_hud.interact(entry))
	app.player_frame.speed_chosen.connect(func(speed: int): app.player_hud.set_speed(speed)) # #260: pausa/1×/2×/3× no HUD
	app.player_frame.go_now_requested.connect(func(): app.player_hud.go_now()) # #267: o turno sem armadilha
	app.player_frame.skip_requested.connect(func(): app.player_hud.skip_to_return())
	app.player_hud.both_away_changed.connect(app._on_both_away)
	app.player_hud.speed_changed.connect(func(_speed: int): app.on_speed_changed())
	app.player_hud.walls_cycled.connect(func(): app.cycle_walls())
	app.home_freight.api = app.player_hud.api
	app.home_freight.id_of = func() -> String: return app.player_hud.player_id
	app.home_freight.active = func() -> bool: return app.player_hud != null and app.player_hud.is_active
	app.home_freight.actor_of = func() -> Node3D: return app.player_actor() if app.player_hud != null and app.player_hud.is_active else null
	app.home_freight.catalog_of = func() -> Array: return app.store.interior.get("objects", {}).get("catalog", []) if app.store.interior.get("objects") is Dictionary else []
	app.home_freight.set_driver_of(func(id: int) -> Node3D: return app.player_actor() if app.player_hud != null and app.player_hud.is_active and (id <= 0 or id == app.player_hud.npc_id) else app._actor_by_id(id))
	app.home_freight.in_street = func(home: int) -> bool: return app.store.cars.has(home)
	app.player_hud.rides_open = app.home_freight.rides_open
	app.home_freight.notice.connect(func(text: String): app.toasts.push(text))
	app.player_hud.sheet_read.connect(func(body: Dictionary): app.home_freight.note_sheet(body))
	app.player_hud.sheet_read.connect(func(body: Dictionary): app.note_home_food(body)) # #322: a comida estragada e o lixo da casa do corpo
	FrameCost.add("app.build_ui", started) # #561: cada janela pesada num quadro (eram 100–160 ms sem rótulo, a tela de entrada parava)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.buy_mode = BuyMode.new() # #264: modo comprar e construir (B): câmera de cima, catálogo, fantasma, obra
	ui.add_child(app.buy_mode)
	app.buy_mode.visibility_changed.connect(func(): # #543: no modo comprar a câmera olha a casa de cima: o nome dos outros prédios ("Escola") saía cortado sob a barra
		if app.world_view != null and app.world_view.building_labels != null:
			app.world_view.building_labels.visible = not app.buy_mode.visible)
	FrameCost.add("app.build_ui", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.buy_mode.api = app.player_hud.api
	app.buy_mode.rig = app.rig
	app.buy_mode.stage = app.stage
	app.stage.slot_sources.append(app.buy_mode) # #595: o rótulo do andar sobe acima do rodapé do modo comprar
	app.buy_mode.modal = app.modal
	app.buy_mode.catalog_of = func() -> Array: return app.store.interior.get("objects", {}).get("catalog", []) if app.store.interior.get("objects") is Dictionary else []
	app.buy_mode.info_of = func() -> Dictionary: return app.store.interior
	app.buy_mode.building_of = func() -> int: return app.session.interior_building
	app.modal.watch(app.buy_mode) # a pausa de popup vale também aqui: o tempo para enquanto se compra e se constrói
	app.player_hud.buy_requested.connect(func(): app.toggle_buy_mode())
	preload("res://Scenes/home_build/home_button.gd").attach(app, ui) # #1365: "Construir e mobiliar" na tela, dentro de casa
	app.player_frame.f6_pressed.connect(func(): Shortcuts.tell_timelines(app))
	app.phone_button = preload("res://Scenes/phone/phone_button.gd").attach(app, ui) # #1366: o celular: contatos, banco, vagas e imóveis
	app.press_button = preload("res://Scenes/press/press_button.gd").attach(app, ui) # #1566: o jornal do mundo
	app.buy_mode.opened.connect(func():
		app._on_player_menu(true)
		app.player_frame.visible = false) # a moldura de jogo (barras, relógio) fica atrás do painel: some enquanto se compra
	app.buy_mode.closed.connect(func():
		app._on_player_menu(false)
		app.player_frame.visible = app.player_hud.rpg)
	app.buy_mode.warning.connect(func(text: String): app.toasts.push(text))
	app.buy_mode.acted.connect(func(note: String): app.on_home_changed(note))
	app.player_hud.jumped.connect(app._on_player_jumped)
	app.player_hud.jump_told.connect(app._on_jump_told)
	app.player_hud.acted.connect(app._on_player_acted)
	app.player_hud.busy_changed.connect(app._on_player_busy)
	FrameCost.add("app.build_ui", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	_wire_feedback(app)
	FrameCost.add("app.build_ui", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.crosshair = Label.new() # AD-197j: a mira do modo jogador
	app.crosshair.text = "+"
	app.crosshair.add_theme_font_size_override("font_size", 28)
	app.crosshair.set_anchors_preset(Control.PRESET_CENTER)
	app.crosshair.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	app.crosshair.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	app.crosshair.mouse_filter = Control.MOUSE_FILTER_IGNORE
	app.crosshair.visible = false
	ui.add_child(app.crosshair)
	var hint: Label = app.player_hud.reach_hint # AD-197p: o nome curto do que o E alcançaria, logo abaixo da mira
	hint.set_anchors_preset(Control.PRESET_CENTER)
	hint.offset_left = -200
	hint.offset_right = 200
	hint.offset_top = 22
	hint.offset_bottom = 44
	hint.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	ui.add_child(hint)
	app.rig.mode_changed.connect(app._on_camera_mode)
	app.rig.mode_changed.connect(app.sync_cursor.unbind(1))
	app.rig.blockers = app.camera_blockers # AD-197p: braço de mola contra os prédios desenhados
	var rig = app.rig
	app.stage.eye_in_body = func() -> bool: return rig.mode == rig.FIRST and not rig.blending() # #598: na 1ª pessoa assentada a casa não esmaece nada
	app.rig.see_through.connect(func(ids: Dictionary): app.world_view.buildings.set_faded(ids))
	app.rig.opened.connect(func(ids: Dictionary): app.world_view.buildings.set_opened(ids)) # AD-197s

	FrameCost.add("app.build_ui", started) # #561: cada janela pesada num quadro (eram 100–160 ms sem rótulo, a tela de entrada parava)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.list_panel = Panels.NpcListPanel.new()
	app.list_panel.api = app.api
	app.list_panel.labels = app.labels
	app.list_panel.professions_of = func() -> Dictionary: return app.registry.professions # #225: o filtro por ofício
	app.list_panel.visible = false
	app.list_panel.npc_selected.connect(func(id: int): app.select_npc(id))
	app.world_window = WorldWindow.new(app, app.list_panel)
	ui.add_child(app.world_window)
	FrameCost.add("app.build_ui", started)


## #436: a lista de pessoas e o minimapa moram no mesmo canto: com o minimapa aberto, a lista começa abaixo dele.
const LEFT_TOP := 64
const LEFT_GAP := 8


static func place_list(app) -> void:
	if app.list_panel == null:
		return
	var top: float = LEFT_TOP
	if app.minimap != null and app.minimap.visible:
		top = app.minimap.offset_bottom + LEFT_GAP
	app.list_panel.offset_top = top


## #436: a dica do mouse sai quando uma janela abre (lista, ficha, janelas de informação, popups do jogador) e só volta quando o
## mouse se mexer: abrir uma janela não deixa a dica do prédio parada por cima dela.
static func hold_hover_on_open(app) -> void:
	var windows: Array = [app.list_panel, app.inspector]
	windows.append_array(app._info_windows())
	for window in windows:
		if window != null:
			window.visibility_changed.connect(func():
				if is_instance_valid(window) and window.visible:
					app.hold_hover())
	if app.inspector != null: # trocar de ficha com ela já aberta também conta como abrir
		app.inspector.inspected.connect(func(_entity: Dictionary): app.hold_hover())
	app.modal.changed.connect(func(active: bool):
		if active:
			app.hold_hover())


## #1189: em repouso a tela de quem joga tem só o que importa agora, e as dicas das teclas que faltam aprender. A escolha e o que se
## aprendeu moram nas preferências.
static func quiet_player(app, settings) -> void:
	app.player_frame.focus.rest_wanted = func() -> bool: return not settings.full_card
	app.player_frame.focus.keep_open = func(open: bool): settings.full_card = open; settings.save()
	app.player_frame.lessons = KeyLessons.new(settings)
	app.player_frame.refresh_keys()


static func _calendar(app) -> Dictionary:
	return {"hoursPerDay": app.day_cycle.hours_per_day, "daysPerMonth": app.day_cycle.days_per_month, "monthsPerYear": app.day_cycle.months_per_year}


static func _windows(app, ui: Control, started: int = 0) -> void:
	app.brain_panel = BrainPanel.new()
	app.brain_panel.api = app.api
	app.brain_panel.labels = app.labels
	app.brain_panel.date_of = app._date_text
	app.brain_panel.name_of = func(id: int) -> String: return String(app.store.names.get(id, "pessoa nº %d" % id))
	app.narrative = NarrativeWindow.new()
	app.narrative.api = app.api
	app.narrative.calendar_of = func() -> Dictionary: return _calendar(app)
	app.narrative.tick_now = func() -> int: return WorldTime.hours_of(app.clock_panel.status, "atMs")
	app.narrative.date_of = app._date_text
	app.admin_window = AdminWindow.new()
	app.admin_window.api = app.api
	app.admin_window.calendar_of = func() -> Dictionary: return {"hoursPerDay": app.day_cycle.hours_per_day}
	app.admin_window.date_of = app._date_text
	app.admin_window.resuming.connect(func(): app.clock_panel.asked = true) # #1033
	app.admin_window.npc_selected.connect(func(id: int): app.select_npc(id))
	app.admin_window.family_requested.connect(app.open_family_builder)
	app.economy = EconomyWindow.new()
	app.economy.api = app.api
	app.economy.calendar_of = func() -> Dictionary: return _calendar(app)
	app.economy.date_of = app._date_text
	app.economy.resource_name_of = func(id: int) -> String: return String(app.registry.resources.get(id, "recurso %d" % id))
	FrameCost.add("app.build_ui", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.technology = TechnologyWindow.new()
	app.technology.api = app.api
	app.technology.date_of = app._date_text
	app.society = SocietyWindow.new()
	app.society.api = app.api
	app.society.date_of = app._date_text
	app.society.watching = func() -> bool: return app.spectating
	app.society.actor_of = func() -> String: return app.admin_window.actor
	app.society.city_name_of = func(id: String) -> String: return app.registry.title_of(app.registry.ref(app.registry.CITY, id))
	FrameCost.add("app.build_ui", started) # #561: cada janela pesada num quadro (eram 100–160 ms sem rótulo, a tela de entrada parava)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.creator = CharacterCreator.new()
	app.creator.api = app.api
	app.creator.hud = app.player_hud
	app.creator.entered.connect(app._on_created)
	app.router.host = ui
	for window in [app.brain_panel, app.narrative, app.admin_window, app.economy, app.technology, app.society, app.creator]:
		FrameCost.add("app.build_ui", started) # #561: uma janela por quadro (ao entrar na árvore cada uma monta e mede os seus textos)
		await _breathe(app)
		started = Time.get_ticks_usec()
		window.warning.connect(func(text: String): app.toasts.push(text))
		(app.wide_ui if window == app.creator else ui).add_child(window)
		if window == app.creator: # #222: o criador é a janela central da tela toda: não se encaixa nem se arrasta, só vem para a frente
			app.router.floating[window] = true
			window.closed.connect(func(): app.router.closed(window))
			window.visibility_changed.connect(app.sync_chrome) # #646: aberto, a barra do topo e a ajuda do rodapé saem de trás dele
		else:
			app.router.register(window)
	FrameCost.add("app.build_ui", started) # #561: cada janela pesada num quadro (eram 100–160 ms sem rótulo, a tela de entrada parava)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.advance_window = preload("res://Scenes/advance_window.gd").new(app) # #1466
	ui.add_child(app.advance_window)
	app.conversation = ConversationWindow.new()
	app.conversation.api = app.api
	app.conversation.closed.connect(func():
		app._on_player_menu(false) # AD-197k: fechada a conversa, o cursor volta a ser o olhar
		app._unframe_conversation()) # #631: e a câmera volta a seguir só o corpo
	app.conversation.walked.connect(func(): # #1450: andar larga o mundo, o olhar e o corpo; a janela fica até o motor encerrar
		app.modal.close(app.conversation)
		app._on_player_menu(false)
		app._unframe_conversation())
	app.conversation.stayed.connect(func():
		app.modal.open(app.conversation)
		app._on_player_menu(true))
	if app.player_frame != null:
		app.modal.cover(app.player_frame.hints) # #237/#240: a dica de teclas fica atrás de qualquer popup: some enquanto ele está aberto
	place_conversation(app)
	app.conversation.visibility_changed.connect(func(): place_conversation(app)) # #543: no modo jogador, à direita do cartão do corpo
	app.conversation.warning.connect(func(text: String): app.toasts.push(text))
	ui.add_child(app.conversation)
	app.mind = MindWindow.new() # #207: a mente da pessoa possuída, na mesma coluna da conversa
	app.mind.api = app.api
	app.api.mind_said.connect(app.mind.receive)
	app.mind.warning.connect(func(text: String): app.toasts.push(text))
	app.mind.thought.connect(func(name: String, text: String): app.toasts.push("%s pensa: “%s”" % [name if name != "" else app.player_hud.npc_name, preload("res://lang/lang.gd").speech(text)], false, 2.0, MindWindow.THOUGHT))
	app.mind.anchor_left = 1.0
	app.mind.anchor_right = 1.0
	app.mind.anchor_bottom = 1.0
	app.mind.offset_left = -PlayerFrame.EDGE - CONVERSATION_W
	app.mind.offset_right = -PlayerFrame.EDGE
	app.mind.offset_top = CONVERSATION_TOP
	app.mind.offset_bottom = -PlayerFrame.EDGE
	app.player_hud.mind_requested.connect(func(): if not app.modal.active and app.player_hud.can_enter_mind(): app.mind.toggle()) # nunca por cima de um popup
	app.modal.changed.connect(func(open: bool): if open: app.mind.close()) # a coluna é a mesma da mochila e da conversa: uma de cada vez
	app.player_hud.released.connect(app.mind.forget)
	app.player_hud.switched.connect(func(_a = null, _b = null): app.mind.forget())
	if app.player_frame != null: # a faixa de teclas quebra a linha antes da coluna em vez de passar por baixo dela
		app.mind.visibility_changed.connect(func(): app.player_frame.hints.offset_right = -PlayerFrame.EDGE * (2 if app.mind.visible else 1) - (CONVERSATION_W if app.mind.visible else 0.0))
	ui.add_child(app.mind)
	app.mind.visibility_changed.connect(app.sync_cursor)
	FrameCost.add("app.build_ui", started)


## #633/#643: os retângulos do que o observador mostra no alto e no meio da tela (só os visíveis), pelo nome: a barra do topo, o aviso de
## "Sem personagem" e cada janela de informação aberta. A regra (o teste de leiaute lê): nenhum cobre outro nem a barra, todos cabem na tela.
static func observer_layout(app) -> Dictionary:
	var out := {}
	if app.top_bar != null and app.top_bar.is_visible_in_tree():
		out["top"] = app.top_bar.get_global_rect()
	var hud: Control = app.player_hud
	if hud != null and hud.is_visible_in_tree() and not hud.is_active:
		out["notice"] = hud.get_global_rect()
	for window in app.router.open_windows():
		if window.is_visible_in_tree():
			out[String(window.get_script().resource_path.get_file().get_basename())] = window.get_global_rect()
	return out


const CONVERSATION_W := 440.0 ## #631: px da coluna da conversa no modo jogador (largura de leitura, ~55 letras por linha)
const CONVERSATION_TOP := 64.0 ## #631: px do alto até a coluna: abaixo do relógio, da meta e dos botões de tempo


## A conversa: faixa fixa na base da tela, entre a lista e o inspetor do observador. #631: no modo jogador é uma coluna à direita, da base
## para cima até caber o que foi dito (#1462): o miolo da tela fica para os dois corpos, que a câmera enquadra juntos (antes, a
## faixa de 900 px na base cobria o corpo de quem joga e deixava o realce dele vazar pelo painel). Nunca cobre o cartão do corpo.
static func place_conversation(app) -> void:
	var talk: Control = app.conversation
	talk.set_anchors_preset(Control.PRESET_FULL_RECT)
	talk.anchor_top = 1.0
	talk.offset_top = -262
	if app.player_mode:
		talk.anchor_left = 1.0
		talk.offset_left = -PlayerFrame.EDGE - CONVERSATION_W
		talk.offset_right = -PlayerFrame.EDGE
		talk.offset_bottom = -PlayerFrame.EDGE
		talk.offset_top = talk.offset_bottom # #1462: a altura é a do que foi dito, crescendo para cima até CONVERSATION_TOP: sem vão vazio
		talk.top_room = CONVERSATION_TOP
		talk.fit()
	else:
		talk.top_room = -1.0
		talk.fit()
		talk.offset_left = 310
		talk.offset_right = -430
		talk.offset_bottom = -34


static func _bottom(app, ui: Control) -> void:
	app.minimap = Minimap.new()
	app.minimap.bind(app.store)
	app.minimap.set_anchors_preset(Control.PRESET_TOP_LEFT) # #222: sob a barra, à esquerda; embaixo ficam os acontecimentos
	app.minimap.offset_left = 8
	app.minimap.offset_top = 64
	app.minimap.offset_right = 218
	app.minimap.offset_bottom = 64 + Minimap.SIZE.y + Minimap.LEGEND_H # #225: com a faixa da legenda
	app.minimap.pan_requested.connect(func(point: Vector3): app.rig.focus(point))
	app.minimap.visible = false # #222: escondido até pedir (K): menos coisa sobre a cena
	ui.add_child(app.minimap)
	app.play_map = PlayMinimap.new() # #1447
	ui.add_child(app.play_map)
	app.play_map.setup(app)
	app.timeline = EventTimeline.new()
	app.timeline.app = app # #1465: quem conduz um corpo lê as notícias dele
	app.timeline.registry = app.registry
	app.timeline.date_of = app._date_text
	app.timeline.set_anchors_preset(Control.PRESET_BOTTOM_LEFT)
	app.timeline.offset_left = 8 # #222: no canto, sem o vão que sobrava do minimapa
	app.timeline.offset_right = 420
	app.timeline.offset_top = -80
	app.timeline.offset_bottom = -40
	app.timeline.grow_vertical = Control.GROW_DIRECTION_BEGIN
	app.timeline.visible = false
	app.timeline.event_chosen.connect(func(id: int): app.goto_event(id))
	app.timeline.next_requested.connect(func(): app.next_event())
	app.timeline.watch_toggled.connect(func(_on: bool): app.toggle_watch())
	ui.add_child(app.timeline)
	app.toasts = Toasts.new()
	app.toasts.set_anchors_preset(Control.PRESET_CENTER_TOP) # #222: avisos no alto, no meio: nem sobre a ficha nem sobre a linha do tempo
	app.toasts.offset_left = -300
	app.toasts.offset_right = 300
	app.toasts.offset_top = 64
	app.toasts.offset_bottom = 240
	ui.add_child(app.toasts)
	SecretView.attach(app, ui) # #1369: a vida dupla de quem joga
	EmergencyView.attach(app, ui) # #1369: os pedidos de socorro
	if app.player_frame != null:
		app.player_frame.toasts = app.toasts # #543: no modo jogador o HUD põe os avisos à direita do cartão, acima da faixa de teclas
	var help := Label.new()
	help.text = help_text()
	help.set_anchors_preset(Control.PRESET_BOTTOM_WIDE)
	help.offset_top = -30
	help.offset_left = 10
	help.add_theme_color_override("font_color", Color(1, 1, 1, 0.8))
	help.add_theme_font_size_override("font_size", 13)
	help.add_theme_constant_override("outline_size", 5) # #222: legível sobre chão claro
	help.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.75))
	ui.add_child(help)
	app.help_label = help
	app.tooltip = PanelContainer.new()
	app.tooltip.visible = false
	app.tooltip.mouse_filter = Control.MOUSE_FILTER_IGNORE
	app.tooltip_label = Label.new()
	app.tooltip.add_child(app.tooltip_label)
	app.wide_ui.add_child(app.tooltip) # segue o mouse, em qualquer canto da tela
	app.tooltip.visibility_changed.connect(app.selection.sync_card) # #642: cartão à vista, a etiqueta da mesma pessoa some


## #240: as janelas centrais do jogador entram no registro de popup (uma linha cada); quem cria popup novo faz o mesmo.
static func _popups(app) -> void:
	app.map_window = MapWindow.new(app.play_map) # #1447
	app.play_map.get_parent().add_child(app.map_window)
	for popup in [app.map_window, app.conversation, app.keys_notice, app.first_steps.help, app.pause_menu, app.creator]:
		if popup != null:
			app.modal.watch(popup)
	if app.player_frame != null:
		var person: Control = app.player_frame.person
		var back: Control = app.player_frame.return_panel
		var waiting := [false] # #1452: a janela da pessoa não abre por cima do aviso da volta: ele espera e reaparece quando ela fecha
		person.visibility_changed.connect(func():
			if waiting[0] and not person.visible: # antes do registro: sem um instante de "nada aberto" entre os dois
				waiting[0] = false
				back.visible = true)
		for popup in [person, app.player_frame.menu_panel, app.player_frame.guide, back]:
			app.modal.watch(popup)
		person.visibility_changed.connect(func():
			if person.visible and back.visible:
				waiting[0] = true
				back.visible = false)
		app.player_hud.released.connect(func(): waiting[0] = false)
	app.modal.changed.connect(app._on_modal)
	app.popup_hold = PopupHold.new()
	app.popup_hold.api = app.api
	app.popup_hold.bind(app.modal)
	app.add_child(app.popup_hold)
	if bool(app.arrival.get("landed", false)):
		app.popup_hold.set_reason("arrival", true) # #1167: a tontura de quem chegou espera o lugar aparecer


## Por cima de tudo: dicas dos primeiros passos, ajuda, menu de pausa e a cortina que abre suave ao entrar no mundo.
static func _overlays(app, ui: Control) -> void:
	app.keys_notice = preload("res://Scenes/keys_notice.gd").new(app)
	ui.add_child(app.keys_notice)
	app.first_steps = FirstSteps.new()
	app.first_steps.app = app
	app.first_steps.settings = app.settings
	ui.add_child(app.first_steps)
	app.pause_menu = PauseMenu.new()
	app.pause_menu.app = app
	app.pause_menu.menu_pressed.connect(func(): app.menu_requested.emit())
	app.pause_menu.quit_pressed.connect(func(): app.quit_requested.emit())
	app.pause_menu.help_pressed.connect(func(): app.first_steps.open_help())
	ui.add_child(app.pause_menu)
	app.multiverse = MultiverseGate.new(app) # #695
	app.incursion_sky.told.connect(app.multiverse.hear_sky) # o céu vem antes (`build_scene`)
	_popups(app)
	app.curtain = ColorRect.new()
	app.curtain.color = Color("0d1420")
	app.curtain.set_anchors_preset(Control.PRESET_FULL_RECT)
	app.curtain.mouse_filter = Control.MOUSE_FILTER_IGNORE
	app.curtain.visible = false
	ui.add_child(app.curtain)
	app.curtain_label = Label.new() # #552: o que a cortina espera ("Voltando a Ana…"): na cidade grande a espera passa de 5 s
	app.curtain_label.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	app.curtain_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	app.curtain_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	app.curtain_label.add_theme_font_size_override("font_size", 22)
	app.curtain_label.add_theme_color_override("font_color", Color(1, 0.91, 0.65, 0.85))
	app.curtain.add_child(app.curtain_label)


## Cena 3D: mundo, câmera, sol, ambiente, céu, som e ciclo do dia.
static func build_scene(app) -> void:
	await _breathe(app) # #561: a tela de entrada aparece no seu quadro (antes, junto com o mundo novo: 75–110 ms)
	var started := Time.get_ticks_usec()
	app.world_view = WorldView.new(not FrameCost.unbounded_slices)
	while app.world_view.build_next(): # #561: uma camada por quadro (cada uma compila o seu material)
		FrameCost.add("app.build_scene", started)
		await _breathe(app)
		started = Time.get_ticks_usec()
	app.world_view.npcs.clock.start_real_time() # #653: até o primeiro status
	app.world_view.bind(app.store, app.labels)
	app.world_view.npcs.catalog = app.catalog
	app.world_view.npcs.model_of = app.registry.model_of
	for renderer in [app.world_view.npcs, app.world_view.items]:
		renderer.design_of = func(id: int) -> Variant: return app.api.cached_design(id)
		renderer.request_design = func(id: int) -> void: app.request_design(id)
	app.add_child(app.world_view)
	FrameCost.add("app.build_scene", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.aim_highlight = AimHighlight.new() # #233: o anel do alvo do E
	app.world_view.add_child(app.aim_highlight)
	app.reach_ring = ReachRing.new() # #234: o alcance do golpe em volta do corpo quando mira alguém
	app.world_view.add_child(app.reach_ring)
	app.home_freight = HomeFreightLayer.new() # #265: o móvel nas mãos, o carro da casa e o entregador, só do que o motor diz
	app.world_view.add_child(app.home_freight)
	app.rig = CameraRig.new()
	app.rig.city_at = func(point: Vector3) -> String: return app.world_view.city_at(point)
	app.rig.covered = func() -> bool: return app.modal != null and app.modal.active # #1376
	app.rig.walking = func() -> bool: return app.player_hud != null and app.player_hud.is_active # AD-197e: WASD/setas andam com o personagem
	app.rig.window_open = func() -> bool: return app.modal.active
	app.rig.floor_wheel = func(step: int) -> bool:
		if not app.stage.active:
			return false
		app.stage.set_floor(app.stage.interior_view.current_floor + step)
		return true
	app.rig.scope_requested.connect(func(kind: String, ref_id: String): app.enter_scope(kind, ref_id))
	app.add_child(app.rig)
	app.rig.camera.current = true
	if not FrameCost.unbounded_slices:
		app.warm = Prewarm.run(app.rig.camera, app.labels, app.world_view.buildings, app.loading.set_notice if app.loading != null else Callable()) # #536/#561: compila atrás da tela de entrada, não na cidade
	app.underground = Underground.new() # #308: o corte do chão e a gruta por dentro
	app.add_child(app.underground)
	app._sun = DirectionalLight3D.new()
	app._sun.shadow_enabled = true
	app._sun.directional_shadow_max_distance = 120.0
	app.add_child(app._sun)
	var world_environment := WorldEnvironment.new()
	app._environment = Environment.new()
	app._environment.background_mode = Environment.BG_COLOR
	app._environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	app._environment.tonemap_mode = Environment.TONE_MAPPER_ACES
	app._environment.tonemap_exposure = 0.9
	app._environment.ssao_enabled = true # os números são do nível das Opções (`render/sky_light.gd`)
	app._environment.glow_enabled = true # #306: só o que emite acima de 1 (cúpula acesa, janela à noite, poste) ganha halo; o resto fica igual
	app._environment.glow_intensity = 0.6
	app._environment.glow_bloom = 0.0
	app._environment.glow_hdr_threshold = 1.0
	app._environment.glow_blend_mode = Environment.GLOW_BLEND_MODE_SCREEN
	world_environment.environment = app._environment
	app.add_child(world_environment)
	FrameCost.add("app.build_scene", started)
	await _breathe(app)
	started = Time.get_ticks_usec()
	app.sky_life = SkyLife.new()
	app.add_child(app.sky_life)
	app.sky_life.build(Vector2(30, 30))
	app.ambience = Ambience.new()
	app.ambience.catalog = app.catalog
	app.add_child(app.ambience)
	app.fire_sound = FireSound.new() # #869
	app.fire_sound.store = app.store
	app.fire_sound.muted = func() -> bool: return app.ambience.muted
	app.fire_sound.ear = func() -> Dictionary: return app.Soundscape.ear(app)
	app.add_child(app.fire_sound)
	if app.store != null:
		app.store.fires_changed.connect(app.fire_sound.rebuild)
	app.day_cycle = DayCycle.new()
	app.add_child(app.day_cycle)
	app.day_cycle.lamp_glow = app.world_view.buildings.glow
	app.day_cycle.backdrop = app.sky_life.backdrop # #540: céu e horizonte pela mesma hora, estação e tempo da luz
	app.world_view.terrain.land_drawn.connect(app.sky_life.backdrop.set_land)
	app.day_cycle.shade = app.sky_life.shade # #1091: a sombra das nuvens pela mesma luz
	app.world_view.terrain.land_drawn.connect(app.day_cycle.set_land)
	app.world_view.terrain.season_drawn.connect(app.sky_life.backdrop.set_season)
	app.sky_life.lightning.connect(app.day_cycle.set_flash)
	app.sky_life.struck.connect(app.ambience.thunder)
	app.day_cycle.bind(app._sun, app._environment, app.world_view.window_material, app.world_view.lamp_material)
	app.incursion_sky = IncursionSky.new() # #912: outro universo no céu, quando houver
	app.incursion_sky.setup(app)
	app.add_child(app.incursion_sky)
	app.world_view.weather_changed.connect(app._on_weather) # AD-180: sol do motor e indicador do tempo
	FrameCost.add("app.build_scene", started)


## #232: retorno a cada ação (sons, poeira, números, tremor), só do que o motor confirmou.
## #783: o fantasma que o corpo vê (figura translúcida) ou só ouve (aviso e passos sem ninguém), só pelo que o motor manda a quem o percebe.
static func _wire_ghost(app, own: Callable) -> void:
	var ghost := GhostView.new()
	ghost.name = "Ghost"
	ghost.labels = app.labels
	ghost.context = func() -> Dictionary: return app.world_view.npcs.figure_context()
	ghost.viewer = func() -> Vector3:
		var body = own.call()
		return body.position if body != null and is_instance_valid(body) else app.rig.target
	ghost.level = func() -> int: return app.stage.interior_view.current_floor if app.stage.active else ghost.floor_level
	ghost.skipping = func() -> bool: return app.player_hud.skipping_time()
	ghost.noticed.connect(func(text: String, heard: bool):
		app.toasts.push(text, false, 2.0, MindWindow.THOUGHT)
		if heard:
			for i in 3: # passos que se aproximam, sem ninguém
				app.get_tree().create_timer(0.55 * i).timeout.connect(func():
					if not ghost.quiet():
						app.feedback.play("step_wood", ghost.viewer.call(), -9.0 + 3.0 * i)))
	app.api.ghost_seen.connect(ghost.receive)
	app.player_hud.released.connect(ghost.clear)
	app.player_hud.switched.connect(func(_old: int, next: int): ghost.keep_for(next))
	app.add_child(ghost)
	app.ghost = ghost


static func _wire_feedback(app) -> void:
	var fb = Feedback.new()
	fb.name = "Feedback"
	fb.settings = app.settings
	fb.resource_name_of = func(id: int) -> String: return String(app.registry.resources.get(id, "recurso %d" % id))
	var own := func() -> Node:
		var id: int = app.player_hud.npc_id
		var node = app.world_view.npc_nodes.get(id)
		return node if node != null else app.stage.interior_view.occupant_nodes.get(id)
	fb.body_node = own
	fb.node_of = app.person_node
	fb.listener_pos = func() -> Vector3: return app.rig.target
	fb.surface_at = func(pos: Vector3) -> String:
		if app.stage.active:
			return "wood"
		var road = app.world_view.ground.drawn_roads.get(Vector2i(floori(pos.x), floori(pos.z)))
		return Feedback.surface_name(int(road.get("surface", -1))) if road is Dictionary else "grass"
	fb.ground_color = func(pos: Vector3) -> Color:
		var road = app.world_view.ground.drawn_roads.get(Vector2i(floori(pos.x), floori(pos.z)))
		var base: Color = StreetStyle.style_of(road).color if road is Dictionary else StreetStyle.GRASS
		return SeasonPalette.ground(base, app.store.climate, road is Dictionary)
	fb.shake_cb = func(amount: float) -> void:
		app.rig.shake_enabled = app.settings == null or app.settings.shake
		app.rig.add_shake(amount)
	app.add_child(fb)
	app.feedback = fb
	_wire_ghost(app, own)
	app.player_hud.acted.connect(fb.on_acted)
	app.player_hud.struck_result.connect(fb.on_struck_result)
	app.player_hud.defended.connect(fb.on_defended)
	app.player_hud.incoming.connect(fb.on_incoming)
	app.player_hud.refused.connect(fb.on_refused)
	app.player_hud.doorbell_rang.connect(fb.on_doorbell)
	app.player_hud.jumped.connect(fb.on_jumped)
	app.player_hud.jump_told.connect(fb.on_jump_told)
	app.player_hud.sheet_read.connect(fb.note_sheet)
	app.player_hud.released.connect(fb.reset)
