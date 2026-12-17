extends "res://tests/test_base.gd"
## #329: "Conta Claude" no menu: o estado da conta do servidor (`GET /llm/status`), o passo para ligar e "Verificar de novo". O jogo
## nunca vê nem manda credencial: só lê o estado.

const AccountScreen := preload("res://Scenes/menu/claude_account_screen.gd")
const MainMenu := preload("res://Scenes/main_menu.gd")
const ApiClient := preload("res://Contract/api_client.gd")
const GameSettings := preload("res://Scenes/menu/game_settings.gd")
const FakeTransport := preload("res://tests/fake_transport.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")

const SETTINGS_PATH := "user://test-account-settings.cfg"


## #60: `usage` é o gasto da sessão do servidor (zerado por padrão) e `retry` quanto falta para o Claude voltar a ser chamado.
static func status(state: String, credential := "profile", fallback := "none", usage := {}, retry := 0) -> Dictionary:
	var spent := {"calls": 0, "answered": 0, "inputTokens": 0, "outputTokens": 0, "cachedTokens": 0, "tokens": 0, "latencyP50Ms": 0,
		"latencyP95Ms": 0, "turns": 0, "fallbacks": 0, "rateLimited": 0, "noCredit": 0, "offline": 0, "timeouts": 0, "rejected": 0}
	spent.merge(usage, true)
	return {"status": 200, "body": {"provider": "claude", "state": state, "credential": credential, "profile": "default",
		"organization": "org-teste" if state != "not-linked" else "", "workspace": "wrkspc_teste" if state != "not-linked" else "",
		"model": "claude-haiku-5-5", "budgetLeftToday": 299000, "budgetPerDay": 300000, "lastFallback": fallback,
		"help": "No computador do servidor, rode `ant auth login`.", "retryInSeconds": retry, "usage": spent}}


func _screen(transport: RefCounted) -> Control:
	var screen := AccountScreen.new()
	screen.api = ApiClient.new(transport) # contrato ligado: a forma do servidor é conferida (tests/contracts/shape.llm-status.json)
	tree.root.add_child(screen)
	return screen


func _text(screen: Control) -> String:
	return Kit.all_text(screen)


func test_linked_shows_the_account_by_name_model_and_budget() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("linked"))
	var screen := _screen(transport)
	await screen.refresh()
	eq(screen.state, "linked", "ligada")
	check("Conta Claude ligada" in screen.headline.text, screen.headline.text)
	check("org-teste" in screen.details.text and "wrkspc_teste" in screen.details.text, "organização e workspace: " + screen.details.text)
	check("login no navegador" in screen.details.text, "de onde vem: " + screen.details.text)
	check("299000 de 300000" in screen.details.text, "orçamento do dia: " + screen.details.text)
	eq(screen.step_label.visible, false, "ligada: sem passo a seguir")
	check("outra pessoa" in _text(screen), "cada servidor usa a conta de quem o liga")
	screen.free()


func test_not_linked_shows_the_one_step_and_checking_again_picks_up_a_new_login() -> void:
	var transport := FakeTransport.new()
	var linked := [false]
	transport.on("GET /llm/status", func(_path: String) -> Dictionary: return status("linked" if linked[0] else "not-linked", "profile" if linked[0] else "none"))
	var screen := _screen(transport)
	await screen.refresh()
	eq(screen.state, "not-linked", "sem conta")
	check("Nenhuma conta" in screen.headline.text, screen.headline.text)
	check(screen.step_label.visible and "ant auth login" in screen.step_label.text, "o passo: " + screen.step_label.text)
	check("navegador" in screen.step_label.text, "abre o navegador")
	linked[0] = true # o dono rodou `ant auth login` no computador do servidor
	screen.check_button.pressed.emit()
	await tree.process_frame
	await tree.process_frame
	eq(screen.state, "linked", "Verificar de novo pega o login novo")
	eq(transport.count_calls("GET /llm/status"), 2, "perguntou de novo ao servidor")
	for call in transport.calls:
		check(call.begins_with("GET "), "o jogo só lê o estado, nunca manda credencial: " + call)
	screen.free()


func test_expired_says_so_and_shows_the_step_again() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("expired", "profile", "auth-expired"))
	var screen := _screen(transport)
	await screen.refresh()
	eq(screen.state, "expired", "expirada")
	check("expirou" in screen.headline.text, screen.headline.text)
	check(screen.step_label.visible and "ant auth login" in screen.step_label.text, "o passo de novo")
	screen.free()


func test_rules_server_and_unreachable_server_are_told_apart() -> void:
	var screen := _screen(FakeTransport.new()) # nenhuma rota: o servidor não respondeu
	await screen.refresh()
	eq(screen.state, "offline", "sem resposta")
	check("Não deu para falar" in screen.headline.text, screen.headline.text)
	screen.show_status({"provider": "rules", "state": "off"}, true)
	eq(screen.state, "off", "servidor pelas regras")
	check("regras" in screen.headline.text, screen.headline.text)
	eq(screen.step_label.visible, false, "sem passo de conta num servidor que não usa o Claude")
	screen.free()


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


## #60: a conta é do jogador: a tela mostra o que ela gastou nesta sessão e, depois de um limite (429), quando o Claude volta.
func test_the_session_spend_and_the_wait_after_a_limit_are_shown() -> void:
	var transport := FakeTransport.new()
	transport.on("GET /llm/status", status("linked", "profile", "rate-limited", {"calls": 12, "answered": 10, "inputTokens": 9000,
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
