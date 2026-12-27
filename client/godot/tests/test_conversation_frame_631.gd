extends "res://tests/test_base.gd"
## #631/#658 (auditoria AAA): a conversa do corpo. Ao abrir, quem conversa com o corpo está inteiro no quadro e a 40 px ou mais das bordas
## do painel; o painel não cobre o corpo de quem joga; o realce e o anel do corpo não aparecem (vazavam pelo painel); com um corpo, o T
## conversa pelo E (o motor valida o alcance); dentro de casa o rótulo do andar sai enquanto a conversa está aberta e volta quando fecha.
## Na main a conversa era uma faixa de 900 px na base: cobria o corpo, a câmera não girava para o outro e o rótulo do andar ficava em cima dela.

const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")
const AppUi := preload("res://Scenes/app_ui.gd")
const TalkProbe := preload("res://Scenes/dev/talk_probe.gd")
const App := preload("res://Scenes/app.gd")
const Grid := preload("res://Scenes/grid.gd")
const CameraRig := preload("res://Scenes/camera_rig.gd")

const MARGIN := 40.0 ## px do interlocutor até as bordas do painel (o Aceite da #631)


## O app no modo jogador, com Ana (7) conduzida e Beto (8) ao lado dela, do lado da câmera: o pior caso (fala-se com quem está às costas).
func _player_app(fake = null) -> Node:
	var transport = fake if fake != null else O.transport()
	transport.on("POST /conversations/end", {"status": 200, "body": {"result": "Ok"}})
	var app = await T.make_app(tree, transport)
	check(await app_ready(app), "o app termina de partir antes da prova")
	await app.enter_scope("City", "city-a")
	var ana: Node3D = app.world_view.npc_nodes[7]
	var beto: Node3D = app.world_view.npc_nodes[8]
	ana.position = Vector3(5.5, 0, 5.5) * Grid.CELL
	app.player_mode = true
	app.player_hud.npc_id = 7
	app.player_hud.is_active = true
	app.rig.follow(ana)
	app.rig.set_mode(app.rig.THIRD)
	app.rig.yaw = 0.0 # olha para -z: a câmera fica em +z, atrás da Ana
	app.rig.pitch = deg_to_rad(-15.0)
	beto.position = ana.position + Vector3(0, 0, Grid.CELL) # a uma célula, entre a Ana e a câmera
	AppUi.place_conversation(app)
	app.conversation.game_style = true
	return app


func _settle(app: Node) -> void:
	for i in 45:
		await tree.process_frame
	for i in 600: # o giro da conversa tem teto de velocidade (#665): espera ele acabar
		if app.rig._talk_step < 0 and is_nan(app.rig._turn_goal):
			break
		await tree.process_frame
	for i in 20:
		await tree.process_frame
	app._player_view_effects()


func test_the_partner_is_framed_clear_of_the_panel_and_the_panel_never_covers_the_body() -> void:
	var app = await _player_app()
	app.player_hud.conversation_opened.emit(8, "Beto", 4)
	await _settle(app)
	var m: Dictionary = TalkProbe.measure(app)
	check(m.open, "a conversa abriu")
	check(m.partner_in_view, "o Beto inteiro no quadro: %s" % TalkProbe.line(m))
	check(m.head_in_view, "o rosto do Beto no quadro: %s" % TalkProbe.line(m))
	check(m.partner_gap >= MARGIN, "o Beto a %.0f px do painel (pede >= %.0f): %s" % [m.partner_gap, MARGIN, TalkProbe.line(m)])
	check(not m.body_hits_panel, "o painel não cobre o corpo da Ana: %s" % TalkProbe.line(m))
	check(not m.halo and not m.ring, "o realce e o anel do corpo saem com a conversa aberta: %s" % TalkProbe.line(m))
	check(app.rig.scene_framing and app.rig.framing_with == app.world_view.npc_nodes[8], "a câmera mira o meio do par")
	await app.conversation.end_conversation()
	await tree.process_frame
	check(not app.rig.scene_framing, "fechada a conversa, a câmera volta a seguir só o corpo")
	app.queue_free()


func test_first_person_turns_the_eye_to_whoever_talks() -> void:
	var app = await _player_app()
	app.rig.set_mode(app.rig.FIRST)
	app.player_hud.conversation_opened.emit(8, "Beto", 4)
	await _settle(app)
	var m: Dictionary = TalkProbe.measure(app)
	check(m.head_in_view and m.head_gap >= MARGIN, "na 1ª pessoa o olhar vai ao rosto de quem fala, longe do painel: %s" % TalkProbe.line(m))
	await app.conversation.end_conversation()
	app.queue_free()


func test_the_side_view_turns_the_least_and_never_puts_one_body_behind_the_other() -> void:
	var own := Vector2(0, 0)
	var other := Vector2(0, 1) # o outro em +z: olhar reto para ele é o rumo PI
	eq(CameraRig.talk_yaw(own, other, 0.0, true), App.yaw_toward(other - own), "1ª pessoa: o olhar em quem fala")
	for current in [0.0, 1.0, -2.0, 3.0]:
		var yaw: float = CameraRig.talk_yaw(own, other, current, false)
		var forward := Vector2(-sin(yaw), -cos(yaw))
		var off := rad_to_deg(acos(clampf(forward.dot((other - own).normalized()), -1.0, 1.0)))
		check(absf(off - 50.0) < 0.5, "o par visto a 50° do eixo entre os dois (de %.1f: %.1f°)" % [current, off])
		var flipped: float = CameraRig.talk_yaw(own, other, yaw + PI, false)
		check(absf(wrapf(yaw - current, -PI, PI)) <= absf(wrapf(flipped - current, -PI, PI)) + 0.001, "gira para o lado mais perto do olhar de agora")


func test_t_with_a_body_talks_through_the_engine_reach_not_the_observer_route() -> void:
	var fake = O.transport()
	fake.on("POST /players/p1/interact", {"status": 409, "body": {"error": "conflict interact: person 8 talk fora do alcance ou indisponível agora"}})
	fake.on("POST /conversations/start", {"status": 200, "body": {"decision": "Accepted", "sessionId": 9}})
	var app = await _player_app(fake)
	app.player_hud.player_id = "p1"
	await app.talk_to(8)
	eq(fake.count_calls("POST /conversations/start"), 0, "com um corpo, nada de conversa à distância pela rota do observador")
	eq(fake.count_calls("POST /players/p1/interact"), 1, "o T vira o E: o motor diz se a pessoa está ao lado")
	eq(fake.bodies["POST /players/p1/interact"][0].get("verb"), "talk")
	check(not app.conversation.is_open, "longe demais: a conversa não abre")
	app.queue_free()


func test_t_the_engine_accepts_opens_with_whoever_answers_by_name() -> void:
	var fake = O.transport()
	fake.on("POST /players/p1/interact", {"status": 200, "body": {"sessionId": 11}})
	var app = await _player_app(fake)
	app.player_hud.player_id = "p1"
	app.store.names[8] = "Beto Prado"
	await app.talk_to(8)
	check(app.conversation.is_open, "o motor aceitou: a conversa abre")
	eq(app.conversation.npc_name, "Beto Prado", "o T não passa pela lista de ofertas: o nome de quem responde vem de quem ele é")
	check(app.conversation._title.text.ends_with("Beto Prado"), "o título diz com quem: '%s'" % app.conversation._title.text)
	await app.conversation.end_conversation()
	app.queue_free()


## #665: com a conversa aberta o motor pôs o outro dentro da casa: a figura da rua some e a de dentro está noutro ponto. A câmera mirava o vazio.
func test_the_camera_follows_the_figure_of_the_partner_that_is_drawn() -> void:
	var app = await _player_app()
	app.stage.active = true
	app.frame_conversation(8)
	app.conversation.is_open = true
	app.conversation.npc_id = 8
	var inner := Node3D.new()
	app.stage.interior_view.add_child(inner)
	inner.position = app.world_view.npc_nodes[7].position + Vector3(Grid.CELL * 2.0, 0, 0) # antes estava em +z; agora em +x
	app.stage.interior_view.occupant_nodes[8] = inner
	app._keep_talk_framed(8)
	eq(app.rig.framing_with, inner, "a câmera mira a figura desenhada")
	app.rig._talk_limit = 2.0
	app._keep_talk_framed(8)
	eq(app.rig._talk_limit, 2.0, "parado, a conta não se refaz (o giro que o jogador deu com o mouse fica)")
	inner.position.x += Grid.CELL
	app._keep_talk_framed(8)
	check(is_inf(app.rig._talk_limit), "o outro andou: a conta se refaz")
	app._unframe_conversation() # a conversa de antes fechou depois de a nova abrir
	app._keep_talk_framed(8)
	eq(app.rig.framing_with, inner, "a conversa aberta nunca fica sem o par no quadro")
	app.stage.interior_view.occupant_nodes.erase(8)
	app.conversation.is_open = false
	app._unframe_conversation()
	app.stage.active = false
	app.queue_free()


## #665: o corpo seguido ou o interlocutor pode ser apagado (troca de cidade) antes de a câmera soltá-lo: vale a escala do adulto mediano.
func test_the_scale_of_a_body_already_gone_is_the_median_adult() -> void:
	var rig := CameraRig.new()
	var gone := Node3D.new()
	gone.scale = Vector3.ONE * 1.1
	rig.following = gone
	check(absf(rig.body_scale() - 1.1) < 0.001, "a escala de quem está lá")
	gone.free()
	check(absf(rig.body_scale() - 1.0) < 0.001, "o corpo apagado não derruba a câmera")
	rig.free()


## #665: o livre-arbítrio pode começar um uso com a conversa aberta ("Pegar um lanche"): a cena do uso tirava o outro do meio do quadro.
func test_an_action_that_starts_during_the_talk_keeps_the_pair_in_the_frame() -> void:
	var app = await _player_app()
	app.player_hud.conversation_opened.emit(8, "Beto", 4)
	await tree.process_frame
	app._on_player_busy("use:fridge", 30.0)
	check(app.rig.scene_framing and app.rig.framing_with == app.world_view.npc_nodes[8], "o uso não troca o par da conversa")
	app._on_player_busy("", 0.0)
	check(app.rig.framing_with == app.world_view.npc_nodes[8], "nem o fim dele")
	await app.conversation.end_conversation()
	await tree.process_frame
	check(app.rig.framing_with == null, "fechada a conversa, o par sai do quadro")
	app.queue_free()


## #665: C no meio da conversa: a conta era a do modo de antes (na 1ª pessoa o olhar ficava de lado, sem ninguém no quadro).
func test_switching_person_during_the_talk_frames_the_pair_again() -> void:
	var app = await _player_app()
	app.player_hud.conversation_opened.emit(8, "Beto", 4)
	await _settle(app)
	app.rig.toggle_person()
	await _settle(app)
	var m: Dictionary = TalkProbe.measure(app)
	check(m.head_in_view and m.head_gap >= MARGIN, "C para a 1ª pessoa: o olhar vai a quem fala: %s" % TalkProbe.line(m))
	app.rig.look(Vector2(300, 0)) # o jogador olha para outro lado e volta à 3ª pessoa
	app.rig.toggle_person()
	await _settle(app)
	m = TalkProbe.measure(app)
	check(m.partner_in_view and not m.body_hits_panel, "C de volta à 3ª: os dois no quadro: %s" % TalkProbe.line(m))
	await app.conversation.end_conversation()
	app.queue_free()


func test_the_floor_label_leaves_while_the_conversation_is_open_inside_a_house() -> void:
	var app = await _player_app()
	var stage = app.stage
	stage.active = true
	stage.interior_view.floor_count = 2
	stage._update_floor_label()
	await tree.process_frame
	check(stage.floor_label.visible, "preparo: casa de dois andares mostra o rótulo")
	app.player_hud.conversation_opened.emit(8, "Beto", 4)
	for i in 3:
		await tree.process_frame
	var m: Dictionary = TalkProbe.measure(app)
	check(not m.floor_hits_panel, "o rótulo do andar não cruza a caixa da conversa: %s" % TalkProbe.line(m))
	check(not stage.floor_label.visible, "com a conversa aberta o rótulo do andar sai, como a faixa de teclas")
	await app.conversation.end_conversation()
	for i in 3:
		await tree.process_frame
	check(stage.floor_label.visible, "fechada a conversa, o rótulo volta")
	stage.active = false
	app.queue_free()


func test_the_player_conversation_is_a_right_column_that_keeps_the_middle_and_the_card_free() -> void:
	var app = await _player_app()
	app.conversation.visible = true
	await tree.process_frame
	var view: Rect2 = app.conversation.get_viewport().get_visible_rect()
	var panel: Rect2 = app.conversation.get_global_rect()
	var middle := Rect2(view.size * 0.3, view.size * 0.4)
	check(view.encloses(panel), "cabe na tela: %s em %s" % [panel, view])
	check(not panel.intersects(middle), "fora do miolo (40%% x 40%%): %s" % panel)
	check(not panel.intersects(app.player_frame.card.get_global_rect()), "não cobre o cartão do corpo")
	check(panel.size.x <= view.size.x * 0.3, "coluna de leitura, não a faixa da tela inteira: %.0f px" % panel.size.x)
	app.conversation.visible = false
	app.queue_free()
