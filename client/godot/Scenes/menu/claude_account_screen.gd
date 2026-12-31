extends Control
## #1458: "Conta Claude": o jogador liga, testa, troca o modelo e o teto, desliga e esquece a conta dele aqui, sem terminal nem reinício. A
## chave é dele, criada no Console da Anthropic (o botão abre a página no navegador), e só passa por esta tela a caminho do cofre do sistema:
## o campo é escondido, some ao enviar e nada a mostra de volta. Só fala com o servidor deste computador (`api.is_local`). A IA entra só
## quando este jogador conversa com um morador e, se ele ligar isso aqui (vem desligado), para reescrever as crônicas da cidade; quem está no servidor de outra pessoa conversa pelas regras. #60: o gasto aparece aqui.
## Abre pelo título, pelas Opções e pela janela de conversa: `new()`, `api`, `refresh()`, sinal `closed`.

signal closed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ConversationWindow := preload("res://Scenes/conversation_window.gd")
const KEYS_PAGE := "https://platform.claude.com/keys/api-keys"
const CAPS: Array[int] = [5, 10, 25, 50, 100, 500] ## centavos de dólar por dia
const DEFAULT_CAP := 25
const DEFAULT_MODELS := [{"id": "claude-haiku-5-5", "name": "Haiku 5.5", "perConversationMicros": 1380}] ## até o servidor dizer os dele
const STEP := "1. Abra a página de chaves, entre na sua conta do Console e crie uma chave pessoal, de um workspace, com validade.\n2. Cole a chave aqui e aperte Ligar."
const WHO_PAYS := "Quem paga é você, direto à Anthropic, com o crédito de API da sua conta do Console. O login da assinatura do claude.ai não pode ser usado por outros programas; se o seu plano dá crédito de API, resgate-o no claude.ai."
const SENT := "O que é enviado à Anthropic, só quando você fala com um morador: o que você escreveu, a conversa até ali e o que o morador sabe e sente (nome, saúde, humor, o que faz, a relação com você, lembranças). Nada dos seus arquivos, e nada enquanto a conta estiver desligada."
const CHRONICLES := "Crônicas da cidade escritas por IA"
const CHRONICLES_COST := "Desligado, o próprio jogo escreve as crônicas. Ligado, ao abrir uma crônica os fatos dela (nomes, datas e o que houve) são enviados à Anthropic para serem contados de outro jeito: usa a sua conta e gasta do mesmo teto do dia. Nada muda no mundo."
const CHRONICLES_NEED := {
	"remote": "Quem decide é quem administra este mundo.", "offline": "Precisa do mundo ligado.", "off": "Ligue a sua conta Claude para poder usar.",
	"expired": "A sua chave foi recusada: ligue uma chave nova para poder usar.",
}
const ACCEPT := "Entendi o que é enviado e que o gasto é meu"
const ERRORS := {
	"not-accepted": "Marque que você entendeu o que é enviado para poder ligar.",
	"no-key": "Cole a chave antes de ligar.",
	"not-a-key": "Isso não parece uma chave da Anthropic (ela começa com sk-ant-).",
	"wrong-key-kind": "Essa não é uma chave comum de API. Crie uma chave pessoal na página de chaves.",
	"key-refused": "A Anthropic recusou essa chave: veja se ela foi copiada inteira e se não venceu.",
	"no-workspace": "Essa chave não é de um workspace. Crie outra e escolha um workspace para ela.",
	"forbidden": "Essa chave não tem permissão para conversar. Crie uma chave pessoal.",
	"unknown-model": "Este servidor não conhece esse modelo.", "bad-cap": "Esse teto de gasto não vale.",
	"vault": "O cofre do sistema não deixou mexer na chave. Tente de novo.",
	"off": "Ligue a conta antes de testar.",
	"not-local": "A chave só pode ser colada no computador onde o mundo está ligado.",
}
const TESTS := {
	"ok": "Conexão testada: a chave e o modelo funcionam. O crédito só aparece na primeira conversa.",
	"auth-expired": "A Anthropic recusou a chave: ela venceu ou foi apagada.", "no-model": "Sua conta não tem acesso a este modelo.",
	"no-workspace": "A chave não é de um workspace.", "forbidden": "A chave não tem permissão para conversar.",
	"offline": "Sem conexão com a Anthropic agora. A chave ficou guardada.", "timeout": "A Anthropic demorou demais para responder ao teste.",
	"rate-limited": "A conta bateu o limite de pedidos.", "no-credit": "A conta está sem crédito.", "overloaded": "A Anthropic está sobrecarregada agora.",
	"error": "O teste não deu certo. Tente de novo.",
}

var api
var open_page: Callable = func(url: String) -> void: OS.shell_open(url) ## os testes e as capturas trocam: nada abre o navegador deles
var state := "" ## o último `state` lido: linked, off, expired, not-linked, remote; "offline" se o servidor não respondeu
var headline: Label
var details: Label
var step_label: Label
var notice: Label ## o que impediu a última ação, ou o que deu certo
var keys_button: Button
var key_input: LineEdit
var accept_box: CheckBox
var model_pick: OptionButton
var cap_pick: OptionButton
var chronicles_box: CheckBox ## #1458: a IA também reescreve as crônicas da cidade; desligado de fábrica
var chronicles_note: Label
var link_button: Button
var off_button: Button
var forget_button: Button
var check_button: Button
var back_button: Button
var _status: Dictionary = {}
var _models: Array = DEFAULT_MODELS
var _consent: VBoxContainer
var _picks: HBoxContainer
var _busy := false
var _sure := false ## "Esquecer" pede dois apertos


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var box := Kit.screen(self, 780)
	box.add_theme_constant_override("separation", 9)
	Kit.title("Conta Claude", 30, box, Kit.GOLD)
	headline = Kit.title("Verificando…", 20, box)
	details = Kit.text("", box, 15)
	details.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	_consent = VBoxContainer.new()
	_consent.add_theme_constant_override("separation", 9)
	box.add_child(_consent)
	Kit.text(WHO_PAYS, _consent, 14)
	Kit.text(SENT, _consent, 14)
	accept_box = CheckBox.new()
	accept_box.text = ACCEPT
	accept_box.toggled.connect(func(_on: bool): _enable())
	_consent.add_child(accept_box)
	step_label = Kit.text(STEP, box, 15, Color.WHITE)
	keys_button = Kit.button("Abrir a página de chaves no navegador", box, func(): open_page.call(KEYS_PAGE))
	key_input = LineEdit.new()
	key_input.secret = true
	key_input.placeholder_text = "cole aqui a sua chave (sk-ant-…)"
	key_input.custom_minimum_size.y = 40
	key_input.text_changed.connect(func(_text: String): _enable())
	key_input.text_submitted.connect(func(_text: String): link())
	box.add_child(key_input)
	_picks = Kit.row(box)
	model_pick = _pick("Modelo", func(_i: int): _changed())
	cap_pick = _pick("Teto de gasto", func(_i: int): _changed())
	chronicles_box = CheckBox.new()
	chronicles_box.text = CHRONICLES
	chronicles_box.toggled.connect(func(on: bool): _change({"chronicles": on}, "As crônicas da cidade agora são reescritas pela IA." if on else "As crônicas da cidade voltam a ser escritas pelo jogo."))
	box.add_child(chronicles_box)
	chronicles_note = Kit.text("", box, 14)
	notice = Kit.text("", box, 15, Kit.GOLD)
	notice.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	link_button = Kit.big_button("Ligar", box, link, 46)
	var row := Kit.row(box)
	check_button = Kit.button("Verificar de novo", row, check)
	off_button = Kit.button("Desligar", row, func(): _change({"enabled": false}, "Conta desligada: os moradores conversam pelas regras do mundo."))
	forget_button = Kit.button("Esquecer a chave", row, forget)
	back_button = Kit.button("Voltar", row, close)
	for button: Button in [check_button, off_button, forget_button, back_button]:
		button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	show_status({}, false)
	headline.text = "Verificando…"


func _pick(label: String, action: Callable) -> OptionButton:
	Kit.text(label, _picks, 15).autowrap_mode = TextServer.AUTOWRAP_OFF
	var pick := OptionButton.new()
	pick.custom_minimum_size.y = 36
	pick.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	pick.item_selected.connect(action)
	_picks.add_child(pick)
	return pick


## Pergunta ao servidor e mostra; chamado ao abrir e por "Verificar de novo".
func refresh() -> void:
	notice.text = ""
	if api == null:
		show_status({}, false)
		return
	headline.text = "Verificando…"
	await _run(api.llm_status, "")


## Ligada: testa a chave na Anthropic, sem gastar. Nos outros estados, só lê o estado de novo.
func check() -> void:
	if state in ["linked", "expired"]:
		notice.text = "Testando…"
		await _run(api.llm_account_test, "")
		notice.text = String(TESTS.get(String(_account().get("lastTest", "")), notice.text))
	else:
		await refresh()


## Com a chave colada, liga e guarda; com uma já guardada, só liga. A chave sai do campo antes de qualquer resposta.
func link() -> void:
	if link_button.disabled or _busy:
		return
	var key := key_input.text.strip_edges()
	key_input.text = ""
	var chosen := {"accepted": _accepted(), "model": _model(), "dailyCapCents": _cap()}
	if key == "" and _saved():
		chosen["enabled"] = true
		await _change(chosen, "Conta ligada.")
		return
	notice.text = "Ligando…"
	await _run(api.llm_account_link.bind(key, chosen), "")
	if state == "linked" and notice.text == "Ligando…":
		notice.text = "Conta ligada. " + String(TESTS.get(String(_account().get("lastTest", "")), ""))


func forget() -> void:
	if not _sure:
		_sure = true
		forget_button.text = "Apagar mesmo?"
		return
	await _run(api.llm_account_forget, "Chave apagada deste computador. Para ela parar de valer em todo lugar, apague-a também no Console.")


func _changed() -> void:
	if state in ["linked", "expired"]: # desligada, o que foi escolhido vai junto com o Ligar
		await _change({"model": _model(), "dailyCapCents": _cap()}, "Guardado.")
	else:
		_details()


func _change(body: Dictionary, done: String) -> void:
	await _run(api.llm_account_settings.bind(body), done)


## Um pedido por vez; a resposta de todos é o estado novo, e a recusa diz o motivo sem mudar a tela.
func _run(ask: Callable, done: String) -> void:
	if _busy:
		return
	_busy = true
	_enable()
	var response: Dictionary = await ask.call()
	_busy = false
	if not is_instance_valid(headline):
		return
	var body: Variant = response.get("body", {})
	var error := String(body.get("error", "")) if body is Dictionary and body.get("error") is String else ""
	if response.get("ok", false):
		notice.text = done if done != "" else notice.text
		show_status(body, true)
	elif error != "":
		notice.text = String(ERRORS.get(error, "Não deu certo. Tente de novo."))
		show_status(_status, not _status.is_empty())
	else:
		notice.text = ""
		show_status({}, false)


func show_status(body: Variant, ok: bool) -> void:
	_status = body if body is Dictionary else {}
	state = String(_status.get("state", "")) if ok else "offline"
	_sure = false
	forget_button.text = "Esquecer a chave"
	var account := _account()
	if account.get("models") is Array and not account.models.is_empty():
		_models = account.models
	_fill(String(_status.get("model", "")), int(account.get("dailyCapCents", DEFAULT_CAP)))
	var on := state in ["linked", "expired"]
	var mine := on or state in ["off", "not-linked"]
	_consent.visible = mine and not bool(account.get("accepted", false))
	step_label.visible = state in ["not-linked", "expired"]
	keys_button.visible = step_label.visible
	key_input.visible = step_label.visible
	_picks.visible = mine
	chronicles_box.set_pressed_no_signal(state == "linked" and bool(account.get("chronicles", false)))
	chronicles_note.text = CHRONICLES_COST if state == "linked" else String(CHRONICLES_NEED.get(state, "Precisa de uma conta Claude ligada."))
	link_button.visible = state in ["not-linked", "off", "expired"]
	off_button.visible = on
	forget_button.visible = mine and _saved()
	check_button.text = "Testar a conexão" if on else "Verificar de novo"
	var heads := {
		"linked": ["Conta Claude ligada", Kit.OK], "off": ["Conta Claude desligada", Color.WHITE], "expired": ["A Anthropic recusou a sua chave", Kit.ERROR],
		"not-linked": ["Nenhuma conta Claude ligada", Color.WHITE], "remote": ["A conta Claude não vale neste mundo", Color.WHITE],
	}
	var head: Array = heads.get(state, ["Não deu para falar com o servidor", Kit.ERROR])
	headline.text = head[0]
	headline.add_theme_color_override("font_color", head[1])
	_details()
	_enable()


func _details() -> void:
	var lines: PackedStringArray = []
	match state:
		"linked", "expired":
			lines.append("Gasto de hoje: %s de %s" % [money(int(_account().get("spentTodayMicros", 0))), money(int(_account().get("dailyCapCents", 0)) * 10000)])
			var fallback := String(_status.get("lastFallback", "none"))
			if fallback != "none" and ConversationWindow.FALLBACKS.has(fallback):
				lines.append("A última conversa foi pelas regras: " + String(ConversationWindow.FALLBACKS[fallback]))
			var wait := int(_status.get("retryInSeconds", 0))
			if wait > 0:
				lines.append("O Claude volta a ser chamado em %s; até lá, as regras respondem." % ConversationWindow._duration(wait))
			lines.append_array(session_lines(_status.get("usage")))
		"off", "not-linked":
			lines.append("Sem a conta, os moradores conversam pelas regras do mundo. Com ela, eles respondem ao que você escreve pelo Claude.")
		"remote":
			lines.append("Ela só vale no mundo que este jogo liga no seu computador. Aqui os moradores conversam pelas regras, e ninguém gasta a conta de ninguém.")
		_:
			lines.append("Verifique se o mundo está ligado e tente de novo.")
	if state in ["linked", "expired", "off", "not-linked"]:
		lines.append("Uma conversa de 6 falas custa por volta de %s (estimativa pelos preços da Anthropic). Chegando ao teto do dia, as regras respondem." % money(int(_chosen().get("perConversationMicros", 0))))
		if String(_account().get("vault", "")) == "memory":
			lines.append("Neste computador a chave vale até fechar o jogo: ela não é gravada em lugar nenhum.")
		elif _account().get("vault") != null:
			lines.append("A chave fica no cofre do Windows, nunca no jogo, no save nem no registro.")
	details.text = "\n".join(lines)


func _enable() -> void:
	link_button.disabled = _busy or not _accepted() or (key_input.text.strip_edges() == "" and not (_saved() and state == "off"))
	for button: Button in [check_button, off_button, forget_button]:
		button.disabled = _busy
	model_pick.disabled = _busy
	cap_pick.disabled = _busy
	chronicles_box.disabled = _busy or state != "linked"


func _fill(model: String, cap: int) -> void:
	model_pick.clear()
	for one: Dictionary in _models:
		model_pick.add_item(String(one.name))
		if String(one.id) == model:
			model_pick.select(model_pick.item_count - 1)
	cap_pick.clear()
	var caps := CAPS.duplicate()
	if not caps.has(cap):
		caps.append(cap)
		caps.sort()
	for cents in caps:
		cap_pick.add_item("%s por dia" % money(cents * 10000), cents)
	cap_pick.select(caps.find(cap))


func _account() -> Dictionary:
	return _status.account if _status.get("account") is Dictionary else {}


func _saved() -> bool:
	return bool(_account().get("keySaved", false))


func _accepted() -> bool:
	return bool(_account().get("accepted", false)) or accept_box.button_pressed


func _chosen() -> Dictionary:
	return _models[maxi(model_pick.selected, 0)]


func _model() -> String:
	return String(_chosen().get("id", ""))


func _cap() -> int:
	return cap_pick.get_selected_id()


## Microdólares como se lê: "US$ 0,25"; abaixo de um centavo, quatro casas ("US$ 0,0014"). Sempre arredonda para cima: nunca diz menos que o gasto.
static func money(micros: int) -> String:
	if micros <= 0:
		return "US$ 0,00"
	if micros < 10000:
		return "US$ 0,%04d" % ceili(micros / 100.0)
	var cents := ceili(micros / 10000.0)
	return "US$ %d,%02d" % [cents / 100, cents % 100]


## #60: o gasto da conta desde que o mundo foi ligado: falas, tokens, latência típica e as reservas por motivo. Nada antes da 1ª chamada.
static func session_lines(usage: Variant) -> PackedStringArray:
	var out: PackedStringArray = []
	if not (usage is Dictionary) or int(usage.get("calls", 0)) == 0:
		return out
	out.append("Nesta sessão: %d falas · %s tokens (entrada %s, saída %s, cache %s)" % [int(usage.get("turns", 0)), ConversationWindow.tokens(int(usage.get("tokens", 0))),
		ConversationWindow.tokens(int(usage.get("inputTokens", 0))), ConversationWindow.tokens(int(usage.get("outputTokens", 0))), ConversationWindow.tokens(int(usage.get("cachedTokens", 0)))])
	out.append("Resposta do Claude em %s (95%% em até %s)" % [ConversationWindow._seconds(int(usage.get("latencyP50Ms", 0))),
		ConversationWindow._seconds(int(usage.get("latencyP95Ms", 0)))])
	var why: PackedStringArray = []
	for pair in [["rateLimited", "limite"], ["noCredit", "sem crédito"], ["offline", "sem conexão"], ["timeouts", "demora"], ["rejected", "rejeitadas"]]:
		if int(usage.get(pair[0], 0)) > 0:
			why.append("%s %d" % [pair[1], int(usage[pair[0]])])
	if int(usage.get("fallbacks", 0)) > 0:
		out.append("Pelas regras: %d%s" % [int(usage.fallbacks), " (%s)" % ", ".join(why) if not why.is_empty() else ""])
	return out


func focus_default() -> void:
	back_button.grab_focus()


func close() -> void:
	key_input.text = ""
	closed.emit()


func _unhandled_input(event: InputEvent) -> void:
	if is_visible_in_tree() and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
