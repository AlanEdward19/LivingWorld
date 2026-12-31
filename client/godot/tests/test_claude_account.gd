extends "res://tests/test_base.gd"
## #1458: "Conta Claude": ligar com a chave do jogador, o aceite, o teto, o modelo, testar, desligar e esquecer, contra um servidor de mentira. A
## chave sai do campo ao enviar, nunca aparece na tela e não vai a um servidor de fora deste computador.

const AccountScreen := preload("res://Scenes/menu/claude_account_screen.gd")
const MainMenu := preload("res://Scenes/main_menu.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")

const SETTINGS_PATH := "user://test-account-settings.cfg"
const KEY := "sk-ant-falsa-NAO-VAZAR"


class RemoteTransport extends "res://tests/fake_transport.gd":
	var base_url := "http://192.168.0.9:5214"


## O corpo de `GET /llm/status`; `account` troca campos da conta (nula = quem pergunta não é o dono dela).
static func status(state: String, account: Variant = {}, fallback := "none", usage := {}, retry := 0) -> Dictionary:
	var spent := {"calls": 0, "answered": 0, "inputTokens": 0, "outputTokens": 0, "cachedTokens": 0, "tokens": 0, "latencyP50Ms": 0,
		"latencyP95Ms": 0, "turns": 0, "fallbacks": 0, "rateLimited": 0, "noCredit": 0, "offline": 0, "timeouts": 0, "rejected": 0}
	spent.merge(usage, true)
	var saved := state in ["linked", "off", "expired"]
	var body := {"provider": "rules", "state": state, "credential": "key" if saved else "none", "profile": "", "organization": "", "workspace": "",
		"model": "claude-haiku-5-5", "budgetLeftToday": 0, "budgetPerDay": 0, "lastFallback": fallback, "help": "", "retryInSeconds": retry, "usage": spent}
	if account != null:
		body["account"] = {"accepted": saved, "keySaved": saved, "vault": "windows", "dailyCapCents": 25, "spentTodayMicros": 0, "lastTest": "", "chronicles": false,
			"models": [{"id": "claude-haiku-5-5", "name": "Haiku 5.5", "perConversationMicros": 1380}, {"id": "claude-sonnet-5-6", "name": "Sonnet 5.6", "perConversationMicros": 45600}]}
		body.account.merge(account, true)
	return {"status": 200, "body": body}


func _screen(transport: RefCounted) -> Control:
	var screen := AccountScreen.new()
	screen.api = ApiClient.new(transport) # contrato ligado: a forma do servidor é conferida (tests/contracts/shape.llm-status.json)
	screen.open_page = func(_url: String) -> void: pass # nunca o navegador de quem roda os testes
	tree.root.add_child(screen)
	return screen


func test_linking_asks_for_the_consent_and_the_key_and_never_shows_the_key() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("not-linked"))
	transport.on("POST /llm/account/link", status("linked", {"lastTest": "ok"}))
	var screen := _screen(transport)
	var pages: Array = []
	screen.open_page = func(url: String) -> void: pages.append(url)
	await screen.refresh()
	check("Nenhuma conta" in screen.headline.text, screen.headline.text)
	var said := Kit.all_text(screen)
	check("Quem paga é você" in said and "O que é enviado" in said and "US$ 0,0014" in said and "cofre do Windows" in said, "quem paga, o que vai, quanto custa e onde a chave fica: " + said)
	check(not ("ant auth" in said or "terminal" in said), "nada de terminal")
	screen.keys_button.pressed.emit()
	eq(pages, ["https://platform.claude.com/keys/api-keys"], "a página oficial das chaves")

	screen.key_input.text = KEY
	screen.key_input.text_changed.emit(KEY)
	eq([screen.key_input.secret, screen.link_button.disabled], [true, true], "campo escondido; sem o aceite não liga")
	await screen.link()
	eq(transport.count_calls("POST /llm/account/link"), 0, "nem apertando Enter")
	screen.accept_box.button_pressed = true
	eq(screen.link_button.disabled, false, "com a chave e o aceite, liga")
	screen.cap_pick.select(1) # US$ 0,10
	await screen.link()
	eq(transport.bodies["POST /llm/account/link"], [{"accepted": true, "model": "claude-haiku-5-5", "dailyCapCents": 10, "key": KEY}], "o que foi ao servidor deste computador")
	eq([screen.state, screen.key_input.text], ["linked", ""], "ligada, e a chave saiu do campo")
	check("Conexão testada" in screen.notice.text, screen.notice.text)
	check(not ("NAO-VAZAR" in Kit.all_text(screen)), "a chave não aparece em lugar nenhum")
	eq([screen.link_button.visible, screen.key_input.visible, screen._consent.visible], [false, false, false], "ligada: sem o formulário")
	screen.free()


func test_a_refused_key_says_why_and_the_form_stays() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("not-linked"))
	var screen := _screen(transport)
	await screen.refresh()
	screen.accept_box.button_pressed = true
	for case in [["key-refused", "recusou essa chave"], ["wrong-key-kind", "não é uma chave comum"], ["no-workspace", "workspace"], ["vault", "cofre"]]:
		transport.on("POST /llm/account/link", {"status": 400, "body": {"error": case[0]}})
		screen.key_input.text = KEY
		screen.key_input.text_changed.emit(KEY)
		await screen.link()
		check(case[1] in screen.notice.text, "%s: %s" % [case[0], screen.notice.text])
		eq([screen.state, screen.key_input.visible, screen.key_input.text], ["not-linked", true, ""], "%s: dá para tentar de novo" % case[0])
	screen.free()


func test_the_key_never_goes_to_a_server_on_another_computer() -> void:
	var transport := RemoteTransport.new()
	transport.on("GET /llm/status", status("not-linked"))
	transport.on("POST /llm/account/link", status("linked"))
	var screen := _screen(transport)
	await screen.refresh()
	screen.accept_box.button_pressed = true
	screen.key_input.text = KEY
	screen.key_input.text_changed.emit(KEY)
	await screen.link()
	eq(transport.count_calls("POST /llm/account/link"), 0, "nada foi enviado")
	check("no computador onde o mundo está ligado" in screen.notice.text, screen.notice.text)
	for case in [["http://localhost:5214", true], ["http://127.0.0.1:80", true], ["http://[::1]:5214/x", true], ["https://exemplo.test", false],
		["http://localhost.exemplo.test:80", false], ["http://localhost:1@exemplo.test", false]]:
		eq(ApiClient.is_local(case[0]), case[1], case[0])
	transport.on("GET /llm/status", status("remote", null))
	await screen.refresh()
	check("não vale neste mundo" in screen.headline.text and not screen.key_input.visible and not screen.link_button.visible, "no mundo de outro: sem formulário")
	screen.free()


func test_linked_tests_changes_switches_off_on_and_forgets_after_a_second_press() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("linked", {"spentTodayMicros": 31200}))
	transport.on("POST /llm/account/test", status("linked", {"lastTest": "auth-expired"}))
	var screen := _screen(transport)
	await screen.refresh()
	check("US$ 0,04 de US$ 0,25" in screen.details.text, "gasto e teto, para cima: " + screen.details.text)
	await screen.check()
	check("recusou a chave" in screen.notice.text, screen.notice.text)

	transport.on("POST /llm/account/settings", status("linked", {"dailyCapCents": 100}))
	screen.model_pick.select(1)
	screen.cap_pick.select(4)
	await screen._changed()
	transport.on("POST /llm/account/settings", status("off"))
	screen.off_button.pressed.emit()
	await tree.process_frame
	eq(screen.state, "off", "desligou")
	transport.on("POST /llm/account/settings", status("linked"))
	eq(screen.link_button.disabled, false, "ligar de novo não pede a chave nem o aceite outra vez")
	await screen.link()
	eq(transport.bodies["POST /llm/account/settings"], [{"model": "claude-sonnet-5-6", "dailyCapCents": 100}, {"enabled": false},
		{"accepted": true, "model": "claude-haiku-5-5", "dailyCapCents": 25, "enabled": true}], "modelo e teto; desligar; ligar")

	transport.on("DELETE /llm/account", status("not-linked"))
	await screen.forget()
	eq(transport.count_calls("DELETE /llm/account"), 0, "o primeiro aperto só pergunta")
	await screen.forget()
	eq([transport.count_calls("DELETE /llm/account"), screen.state], [1, "not-linked"], "esqueceu")
	screen.free()


func test_the_chronicles_by_ai_come_off_and_need_a_linked_account() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("not-linked"))
	var screen := _screen(transport)
	await screen.refresh()
	eq([screen.chronicles_box.button_pressed, screen.chronicles_box.disabled], [false, true], "sem conta: apagada")
	check("conta Claude ligada" in screen.chronicles_note.text, "e diz por quê: " + screen.chronicles_note.text)
	transport.on("GET /llm/status", status("remote", null))
	await screen.refresh()
	check(screen.chronicles_box.disabled and "administra" in screen.chronicles_note.text, "no mundo de outro, quem decide é ele: " + screen.chronicles_note.text)

	transport.on("GET /llm/status", status("linked"))
	await screen.refresh()
	eq([screen.chronicles_box.button_pressed, screen.chronicles_box.disabled], [false, false], "com conta: vem desligada")
	check("usa a sua conta" in screen.chronicles_note.text and "gasta" in screen.chronicles_note.text, screen.chronicles_note.text)
	transport.on("POST /llm/account/settings", status("linked", {"chronicles": true}))
	screen.chronicles_box.button_pressed = true
	await tree.process_frame
	eq(transport.bodies["POST /llm/account/settings"], [{"chronicles": true}], "só isso muda")
	eq(screen.chronicles_box.button_pressed, true, "ligada")
	transport.on("POST /llm/account/settings", {"status": 400, "body": {"error": "off"}})
	screen.chronicles_box.button_pressed = false
	await tree.process_frame
	eq(screen.chronicles_box.button_pressed, true, "recusado: volta a mostrar o que vale")
	screen.free()


func test_without_a_server_it_says_so_and_a_memory_vault_says_the_key_does_not_stay() -> void:
	var screen := _screen(FakeTransport.new()) # nenhuma rota: o servidor não respondeu
	await screen.refresh()
	eq(screen.state, "offline", "sem resposta")
	check("Não deu para falar" in screen.headline.text, screen.headline.text)
	screen.show_status(status("not-linked", {"vault": "memory"}).body, true)
	check("vale até fechar o jogo" in screen.details.text, screen.details.text)
	screen.free()


func test_money_never_says_less_than_what_was_spent() -> void:
	for case in [[0, "US$ 0,00"], [1, "US$ 0,0001"], [1380, "US$ 0,0014"], [10000, "US$ 0,01"], [45600, "US$ 0,05"], [250000, "US$ 0,25"], [5000001, "US$ 5,01"]]:
		eq(AccountScreen.money(case[0]), case[1], str(case[0]))


func test_the_title_opens_the_account_screen_and_back_returns() -> void:
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("linked"))
	var menu := MainMenu.new()
	menu.api = ApiClient.new(transport)
	menu.settings = GameSettings.load_from(SETTINGS_PATH)
	tree.root.add_child(menu)
	check(Kit.find_button(menu.title, "Conta Claude") != null, "botão no título")
	menu.title.account_button.pressed.emit()
	await tree.process_frame
	await tree.process_frame
	eq(menu.current, menu.account, "abre a conta")
	eq(menu.account.state, "linked", "já perguntou o estado ao abrir")
	menu.account.back_button.pressed.emit()
	eq(menu.current, menu.title, "Voltar volta ao título")
	menu.free()
	DirAccess.remove_absolute(ProjectSettings.globalize_path(SETTINGS_PATH))


func test_the_pause_opens_the_account_and_back_returns_to_it() -> void:
	var pause: Control = preload("res://Scenes/pause_menu.gd").new()
	tree.root.add_child(pause)
	pause.visible = true
	Kit.find_button(pause, "Conta Claude").pressed.emit()
	await tree.process_frame
	check(pause.account != null and not pause.continue_button.is_visible_in_tree(), "a conta no lugar da coluna")
	pause.account.back_button.pressed.emit()
	eq(pause.account, null)
	check(pause.visible and pause.continue_button.is_visible_in_tree(), "de volta à pausa")
	pause.show_account()
	pause.close()
	eq([pause.account, pause.continue_button.get_parent().visible], [null, true], "fechar a pausa com a conta aberta não a deixa vazia na volta")
	pause.free()


## #60: a tela mostra o que a conta gastou nesta sessão e, depois de um limite (429), quando o Claude volta.
func test_the_session_spend_and_the_wait_after_a_limit_are_shown() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("linked", {}, "rate-limited", {"calls": 12, "answered": 10, "inputTokens": 9000,
		"outputTokens": 800, "cachedTokens": 11500, "tokens": 21300, "latencyP50Ms": 820, "latencyP95Ms": 1450, "turns": 14, "fallbacks": 3,
		"rateLimited": 2, "rejected": 1}, 20))
	var screen := _screen(transport)
	await screen.refresh()
	eq(screen.state, "linked", "ligada (o contrato da forma nova passou)")
	check("14 falas" in screen.details.text and "21.300 tokens" in screen.details.text, "o gasto da sessão: " + screen.details.text)
	check("entrada 9.000, saída 800, cache 11.500" in screen.details.text, "entrada, saída e cache: " + screen.details.text)
	check("0,8 s" in screen.details.text and "1,5 s" in screen.details.text, "latência típica e p95: " + screen.details.text)
	check("Pelas regras: 3 (limite 2, rejeitadas 1)" in screen.details.text, "reservas por motivo: " + screen.details.text)
	check("volta a ser chamado em 20 s" in screen.details.text, "a espera do limite: " + screen.details.text)
	check("limite de pedidos" in screen.details.text, "a última conversa foi pelas regras pelo limite: " + screen.details.text)
	screen.free()


func test_nothing_spent_shows_no_session_line() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("linked"))
	var screen := _screen(transport)
	await screen.refresh()
	check(not ("Nesta sessão" in screen.details.text), "sem chamada, sem linha de gasto: " + screen.details.text)
	check(not ("volta a ser chamado" in screen.details.text), "sem espera: " + screen.details.text)
	screen.free()
