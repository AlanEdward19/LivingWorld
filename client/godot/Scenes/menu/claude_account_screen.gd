extends Control
## #329: "Conta Claude": mostra se o servidor tem a conta Claude do dono ligada (para conversar com os NPCs pelo Claude), o único
## passo para ligar (`ant auth login` no computador do servidor, que abre o navegador) e "Verificar de novo". Lê só `GET /llm/status`:
## o jogo nunca vê, pede nem guarda token ou chave. Cada servidor usa a conta de quem o liga; quem entra no servidor de outra pessoa
## não precisa de conta. #60: a conta é do jogador: a tela mostra também o que ela gastou nesta sessão (falas, tokens, latência,
## reservas por motivo) e quanto falta para o Claude voltar a ser chamado depois de um limite, falta de crédito ou queda de rede.

signal closed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const ConversationWindow := preload("res://Scenes/conversation_window.gd")
const STEP := "No computador do servidor, abra um terminal e rode:  ant auth login\nEle abre o navegador para você entrar na conta Claude (Console). Depois, aperte \"Verificar de novo\"."
const SHARED := "Cada servidor usa a conta de quem o liga. Para jogar no servidor de outra pessoa você não precisa de conta."

var api
var state := "" ## o último `state` lido: linked, not-linked, expired, off; "offline" se o servidor não respondeu
var headline: Label
var details: Label
var step_label: Label
var check_button: Button
var back_button: Button


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var box := Kit.screen(self, 640)
	Kit.title("Conta Claude", 36, box, Kit.GOLD)
	headline = Kit.title("Verificando…", 22, box)
	details = Kit.text("", box, 16)
	details.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	step_label = Kit.text("", box, 16, Color.WHITE)
	step_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	Kit.text(SHARED, box, 14).horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	Kit.spacer(box, 6)
	check_button = Kit.big_button("Verificar de novo", box, refresh)
	back_button = Kit.big_button("Voltar", box, close)


## Pergunta ao servidor e mostra; chamado ao abrir e por "Verificar de novo".
func refresh() -> void:
	if api == null:
		show_status({}, false)
		return
	check_button.disabled = true
	headline.text = "Verificando…"
	var response: Dictionary = await api.llm_status()
	check_button.disabled = false
	show_status(response.get("body", {}) if response.get("ok", false) else {}, bool(response.get("ok", false)))


func show_status(body: Variant, ok: bool) -> void:
	var status: Dictionary = body if body is Dictionary else {}
	state = String(status.get("state", "")) if ok else "offline"
	var color := Kit.SOFT
	var lines: PackedStringArray = []
	step_label.text = ""
	match state:
		"linked":
			color = Kit.OK
			headline.text = "Conta Claude ligada neste servidor"
			lines.append(_credential_text(status))
			var fallback := String(status.get("lastFallback", "none"))
			if fallback != "none" and ConversationWindow.FALLBACKS.has(fallback):
				lines.append("A última conversa foi pelas regras: " + String(ConversationWindow.FALLBACKS[fallback]))
		"expired":
			color = Kit.ERROR
			headline.text = "A conta Claude deste servidor expirou"
			lines.append("As conversas estão sendo respondidas pelas regras do mundo.")
			step_label.text = STEP
		"not-linked":
			headline.text = "Nenhuma conta Claude ligada neste servidor"
			lines.append("Sem conta, os NPCs conversam pelas regras do mundo.")
			step_label.text = STEP
		"off":
			headline.text = "Este servidor conversa pelas regras do mundo"
			lines.append("Para falar com os NPCs pelo Claude, quem cuida do servidor o liga com LLM_PROVIDER=claude e a conta Claude.")
		_:
			color = Kit.ERROR
			headline.text = "Não deu para falar com o servidor"
			lines.append("Verifique se o mundo está ligado e tente de novo.")
	if state in ["linked", "expired"]:
		lines.append("Modelo %s · orçamento de hoje: %d de %d tokens" % [String(status.get("model", "")),
			int(status.get("budgetLeftToday", 0)), int(status.get("budgetPerDay", 0))])
		var wait := int(status.get("retryInSeconds", 0))
		if wait > 0:
			lines.append("O Claude volta a ser chamado em %s; até lá, as regras respondem." % ConversationWindow._duration(wait))
		lines.append_array(session_lines(status.get("usage")))
	headline.add_theme_color_override("font_color", color)
	details.text = "\n".join(lines)
	step_label.visible = step_label.text != ""


## #60: o gasto da conta nesta sessão do servidor: falas, tokens, latência típica e as reservas por motivo. Nada antes da 1ª chamada.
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


## De onde vem a credencial, por nome (organização e workspace do perfil, nunca o token).
static func _credential_text(status: Dictionary) -> String:
	var kind := String(status.get("credential", ""))
	var text: String = {"profile": "Pela conta (login no navegador)", "token": "Por token de acesso", "key": "Por chave de API (alternativa)",
		"federation": "Por identidade federada"}.get(kind, "Credencial do servidor")
	var parts: PackedStringArray = []
	for pair in [["profile", "perfil"], ["organization", "organização"], ["workspace", "workspace"]]:
		if String(status.get(pair[0], "")) != "":
			parts.append("%s %s" % [pair[1], String(status[pair[0]])])
	return text + (": " + ", ".join(parts) if not parts.is_empty() else "")


func focus_default() -> void:
	check_button.grab_focus()


func close() -> void:
	closed.emit()


func _unhandled_input(event: InputEvent) -> void:
	if visible and event.is_action_pressed("ui_cancel"):
		get_viewport().set_input_as_handled()
		close()
