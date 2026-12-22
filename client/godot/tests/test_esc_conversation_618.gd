extends "res://tests/test_base.gd"
## #618: no modo jogador, Esc fecha a conversa aberta (a do `talkhome`, a da roda) mesmo com o guia da primeira posse aberto no canto,
## e o tempo volta a correr quando nada mais fica aberto. As teclas entram pelo caminho real do Godot (`push_input`): o guia lia o
## teclado em `_unhandled_key_input`, que vem antes de todo `_unhandled_input`, e comia o Esc da conversa (e o Enter de escrever nela).

const T := preload("res://tests/test_inspector.gd")
const O := preload("res://tests/observable_fixtures.gd")
const PlayerHud := preload("res://Scenes/player_hud.gd")

const START := {"child": false, "homeless": false, "pressing": "hunger", "money": 12,
	"home": {"x": 3, "y": 0, "distance": 3, "alone": false, "members": [{"id": 8, "name": "Ana", "relation": "spouse", "sex": 0}], "pantry": []},
	"job": {"x": 0, "y": -20, "distance": 20, "locationType": 2}, "vacancy": null, "wild": null}


func _key(code: int) -> InputEventKey:
	var key := InputEventKey.new()
	key.keycode = code
	key.physical_keycode = code
	key.pressed = true
	return key


## O app no modo jogador, com o guia aberto no canto (chegou atrasado, sobre o que o jogador já fazia) e a conversa de jogo aberta.
func _player_app_with_guide_and_conversation() -> Node:
	var fake := O.transport()
	fake.on("POST /conversations/end", {"status": 200, "body": {"result": "Ok"}})
	var app = await T.make_app(tree, fake)
	check(await app_ready(app), "o app termina de partir antes da prova")
	app.player_mode = true
	app.player_hud.is_active = true
	app.player_frame.guide.open(START, "Helena", Vector2(0.5, 0.5), Vector2(0, -1))
	app.conversation.game_style = true
	await app.conversation.attach(8, "Ana", 4)
	check(app.player_frame.guide.visible and app.conversation.is_open, "preparo: o guia e a conversa abertos")
	check(app.modal.active, "preparo: com janela aberta o tempo do jogador fica pausado")
	return app


func test_esc_ends_the_conversation_even_with_the_guide_open_and_then_closes_the_guide() -> void:
	var app = await _player_app_with_guide_and_conversation()

	tree.root.push_input(_key(KEY_ESCAPE))
	await tree.process_frame

	eq(app.conversation.is_open, false, "Esc encerra a conversa (o guia do canto não toma o Esc dela)")
	eq(app.player_frame.guide.visible, true, "o guia segue aberto: um Esc fecha uma janela")
	tree.root.push_input(_key(KEY_ESCAPE))
	await tree.process_frame
	eq(app.player_frame.guide.visible, false, "o segundo Esc fecha o guia")
	eq(app.pause_menu.is_open(), false, "e não abre a pausa junto")
	eq(app.modal.active, false, "nada aberto: o tempo volta a correr")
	tree.root.push_input(_key(KEY_ESCAPE))
	await tree.process_frame
	eq(app.pause_menu.is_open(), true, "sem nada aberto, Esc abre a pausa como antes")
	app.pause_menu.close()
	app.queue_free()


func test_enter_goes_to_the_conversation_first_and_to_the_guide_only_when_nothing_else_wants_it() -> void:
	var app = await _player_app_with_guide_and_conversation()

	tree.root.push_input(_key(KEY_ENTER))
	await tree.process_frame

	eq(app.conversation.input.has_focus(), true, "Enter abre o campo de escrever da conversa")
	eq(app.player_frame.guide.index, 0, "o guia não passa de passo por baixo da conversa")
	await app.conversation.end_conversation()
	tree.root.push_input(_key(KEY_ENTER))
	await tree.process_frame
	eq(app.player_frame.guide.index, 1, "sem a conversa, Enter passa o passo do guia")
	app.queue_free()


## #618: na gravação o pulo parava: pular põe o corpo à toa (o motor cancela o "ir até"), o fim da barra "Indo" parecia chegada e a roda
## do prédio abria sozinha ("Chegou: Lavoura", popup que pausa). Pulando o tempo, o fim do "ir até" não abre a roda.
func test_arriving_from_a_go_to_while_the_time_is_skipping_does_not_open_the_wheel() -> void:
	var hud := PlayerHud.new()
	hud.is_active = true
	hud.home_building = 9
	var said: Array = []
	hud.warning.connect(func(text: String): said.append(text))
	hud.time_view = {"skipping": true}
	hud._go_then = {"kind": "building", "id": 4, "label": "Lavoura"}
	await hud._after_go() # sem `api` nem árvore: se tentasse abrir a roda, quebraria
	eq(said, [], "pulando o tempo, chegar não diz 'Chegou' nem abre a roda (que pausaria o pulo)")
	eq(hud._go_then, {}, "e o alvo do 'ir até' é esquecido")
	hud.free()


func test_esc_closes_the_e_wheel_before_the_guide() -> void:
	var app = await _player_app_with_guide_and_conversation()
	await app.conversation.end_conversation()
	app.player_frame.menu_panel.visible = true

	tree.root.push_input(_key(KEY_ESCAPE))
	await tree.process_frame

	eq(app.player_frame.menu_open(), false, "Esc fecha a roda do E")
	eq(app.player_frame.guide.visible, true, "e o guia do canto fica")
	app.queue_free()
