extends RefCounted
## #574 (AD-395): as preferências de controle que valem na hora no jogo inteiro: sensibilidade e inversão do olhar (a câmera
## multiplica o próprio `LOOK_SPEED`), tamanho das legendas (as falas da conversa) e as teclas do jogador, remapeáveis.
## Quem escreve é só `GameSettings.apply` (Opções); sem ela (testes, medidas `--steps`) tudo fica no padrão de sempre.

## As ações que dá para trocar de tecla: [id, nome nas Opções, tecla de fábrica, situação]. A situação diz com quem ela disputa a tecla (`clash`):
## jogando, observando, ou nas duas. Ação sem tecla de fábrica é atalho direto: existe para quem quiser pôr uma. Um id nunca é apagado, porque
## `sanitize` descarta o que não conhece e a tecla que o jogador escolheu sumiria.
const PLAY := "play"
const WATCH := "watch"
const BOTH := "both"
const MOUSE_CODE := 1 << 28 ## #1308: botão do mouse como tecla: MOUSE_CODE + índice
const PAD_CODE := 1 << 29 ## botão do controle: PAD_CODE + índice
const PAD_AXIS := 100 ## os gatilhos entre os botões: PAD_AXIS + eixo
const ACTIONS: Array[Array] = [
	["forward", "Andar para a frente", KEY_W, BOTH], ["back", "Andar para trás", KEY_S, BOTH],
	["left", "Andar para a esquerda", KEY_A, BOTH], ["right", "Andar para a direita", KEY_D, BOTH],
	["run", "Correr (segure; dois toques: supervelocidade)", KEY_SHIFT, PLAY], ["jump", "Pular, parar a ação (dois toques: voar, quem voa)", KEY_SPACE, PLAY],
	["interact", "Interagir (segure: tudo o que dá para fazer)", KEY_E, PLAY], ["person_menu", "Você: mochila, metas, carreira, vida e ficha", KEY_TAB, PLAY], # #1189
	["camera", "Câmera 1ª/3ª pessoa (segure: outro ombro)", KEY_C, PLAY], ["cursor", "Prender/soltar o cursor", MOUSE_CODE + MOUSE_BUTTON_MIDDLE, PLAY],
	["strike", "Golpe", KEY_NONE, PLAY], ["block", "Bloquear (segurar)", KEY_NONE, PLAY], # #1361: do mouse; a tecla é de quem quiser pôr uma
	["dodge", "Esquivar", KEY_CTRL, PLAY],
	["stance", "Posição de combate", KEY_Q, PLAY], # #1446
	["power", "Roda de poderes", KEY_R, PLAY], ["charge", "Concentrar energia (segurar)", KEY_F, PLAY], # #692: só valem com poder no corpo
	["slow_time", "Câmera lenta (sem tecla: um toque na de concentrar)", KEY_NONE, PLAY], # #1369
	["descend", "Descer no voo (segurar)", KEY_CTRL, PLAY],
	["backpack", "Mochila", KEY_NONE, PLAY], ["goals", "Minha história", KEY_NONE, PLAY], ["career", "Carreira", KEY_NONE, PLAY], ["press", "Jornal", KEY_NONE, PLAY], # #1566
	["life", "Sua vida e propostas", KEY_NONE, PLAY], ["show_all", "Fixar a ficha na tela", KEY_NONE, PLAY], # #929, #1189
	["buy", "Construir e mobiliar (em casa)", KEY_B, PLAY], ["walls", "Paredes (em casa)", KEY_NONE, PLAY],
	["shoulder", "Trocar o ombro", KEY_NONE, PLAY], ["switch_body", "Conduzir outra pessoa da casa", KEY_NONE, PLAY],
	["free_will", "Livre-arbítrio", KEY_NONE, PLAY], ["chat", "Conversar depois do papo", KEY_NONE, PLAY],
	["mind", "Entrar na mente de quem possui", KEY_NONE, PLAY], # #207
	["forms", "Roda de poderes direto", KEY_NONE, PLAY],
	["watch_act", "Ação principal da ficha (segure: todas)", KEY_E, WATCH], ["watch_rotate", "Girar a vista", KEY_Q, WATCH],
	["watch_follow", "Seguir (no espaço: voltar)", KEY_F, WATCH], ["watch_next", "Próximo acontecimento (segure: só assistir)", KEY_SPACE, WATCH],
	["watch_layers", "Camadas do mapa", KEY_C, WATCH], ["watch_window", "Mundo: pessoas, histórias, cidade e linhas do tempo", KEY_TAB, WATCH],
	["watch_floor", "Andar do prédio (segure e gire a roda)", KEY_SHIFT, WATCH], ["admin", "Console do mundo", KEY_APOSTROPHE, WATCH],
	["watch_people", "Lista de pessoas", KEY_NONE, WATCH], ["watch_reports", "Histórias que circulam", KEY_NONE, WATCH],
	["watch_live", "Só assistir", KEY_NONE, WATCH], ["watch_sound", "Som", KEY_NONE, WATCH],
	["watch_xray", "Ver por dentro (raio-x)", KEY_NONE, WATCH], ["watch_plan", "Planta da cidade", KEY_NONE, WATCH],
	["watch_heat", "Por onde mais se anda", KEY_NONE, WATCH], ["watch_minimap", "Minimapa", KEY_NONE, WATCH],
	["watch_section", "Corte do chão", KEY_NONE, WATCH], ["watch_cave", "Gruta por dentro", KEY_NONE, WATCH],
	["watch_play", "Jogar com a pessoa", KEY_NONE, WATCH], ["watch_talk", "Conversar com a pessoa", KEY_NONE, WATCH],
	["watch_brain", "O que a pessoa pensa", KEY_NONE, WATCH], ["watch_more", "Mais da ficha", KEY_NONE, WATCH],
	["watch_back", "Voltar na ficha", KEY_NONE, WATCH], ["floor_up", "Andar de cima", KEY_NONE, WATCH], ["floor_down", "Andar de baixo", KEY_NONE, WATCH],
	["zoom_in", "Aproximar", MOUSE_CODE + MOUSE_BUTTON_WHEEL_UP, BOTH], ["zoom_out", "Afastar", MOUSE_CODE + MOUSE_BUTTON_WHEEL_DOWN, BOTH],
	["person_menu_too", "Você (outra tecla)", KEY_NONE, PLAY], ["dodge_too", "Esquivar (outra tecla)", KEY_NONE, PLAY],
	["zoom_in_too", "Aproximar (outra tecla)", KEY_NONE, BOTH], ["zoom_out_too", "Afastar (outra tecla)", KEY_NONE, BOTH],
	["watch_rotate_back", "Girar a vista para o outro lado", KEY_NONE, WATCH], ["watch_behind", "Prédio de trás, sob o cursor", KEY_NONE, WATCH],
	["leave", "Voltar ao menu principal", KEY_NONE, BOTH],
	["help", "Ajuda", KEY_SLASH, BOTH], ["timeline", "Linhas do tempo", KEY_NONE, BOTH],
	# #1452: os números são da barra de atalhos e o tempo mora nas teclas F, na ordem da régua do motor
	["slot_1", "Espaço 1", KEY_1, PLAY], ["slot_2", "Espaço 2", KEY_2, PLAY], ["slot_3", "Espaço 3", KEY_3, PLAY],
	["slot_4", "Espaço 4", KEY_4, PLAY], ["slot_5", "Espaço 5", KEY_5, PLAY], ["slot_6", "Espaço 6", KEY_6, PLAY],
	["slot_7", "Espaço 7", KEY_7, PLAY], ["slot_8", "Espaço 8", KEY_8, PLAY], ["slot_9", "Espaço 9", KEY_9, PLAY],
	["speed_0", "Pausar o tempo", KEY_F1, BOTH], ["speed_1", "Tempo: 1ª velocidade", KEY_F2, BOTH], ["speed_2", "Tempo: 2ª velocidade", KEY_F3, BOTH],
	["speed_3", "Tempo: 3ª velocidade", KEY_F4, BOTH], ["speed_4", "Tempo: 4ª velocidade", KEY_F5, BOTH], ["speed_5", "Tempo: 5ª velocidade", KEY_F6, BOTH],
	["speed_6", "Tempo: 6ª velocidade (ou o pulo)", KEY_F7, BOTH], ["speed_7", "Tempo: 7º degrau", KEY_F8, BOTH], ["speed_8", "Tempo: 8º degrau", KEY_F9, BOTH],
	["speed_9", "Tempo: 9º degrau", KEY_F10, BOTH], ["speed_10", "Tempo: 10º degrau", KEY_F11, BOTH], ["speed_11", "Tempo: 11º degrau", KEY_F12, BOTH],
	["zoom_hold", "Zoom ao jogar (segure e gire a roda)", KEY_ALT, PLAY], ["map", "Mapa", KEY_M, PLAY], # N e H não são de fábrica: o dono as acha ruins de alcançar
	["phone", "Celular", KEY_T, PLAY],
]
const SLOTS := 9 ## os espaços da barra de atalhos
const RUNGS := 12 ## os degraus do tempo que têm tecla
## A segunda tecla de uma ação, para quem quer duas (as teclas de antes tinham).
const TOO := {"person_menu": "person_menu_too", "dodge": "dodge_too", "zoom_in": "zoom_in_too", "zoom_out": "zoom_out_too"}
## A mesma tecla noutro canto do teclado, enquanto ninguém a usa para outra coisa.
const TWIN := {KEY_KP_ENTER: KEY_ENTER, KEY_PLUS: KEY_EQUAL, KEY_KP_ADD: KEY_EQUAL, KEY_KP_SUBTRACT: KEY_MINUS, KEY_QUESTION: KEY_SLASH}
## Uma tecla, dois momentos que nunca se juntam: no chão ela esquiva, no voo ela desce; em supervelocidade o direcional é do ritmo, fora dela do tempo.
const SHARE: Array[Array] = [["dodge", "descend"], ["pace_up", "time_up"], ["pace_down", "time_down"]]
## Teclas que não viram outra ação: o que elas já fazem e não muda.
const RESERVED := {
	KEY_ESCAPE: "o menu", KEY_ENTER: "a confirmação", KEY_KP_ENTER: "a confirmação", KEY_UP: "o andar pelas setas", KEY_DOWN: "o andar pelas setas",
	KEY_LEFT: "o andar pelas setas", KEY_RIGHT: "o andar pelas setas", KEY_META: "o sistema", KEY_CAPSLOCK: "o sistema",
	MOUSE_CODE + MOUSE_BUTTON_LEFT: "o clique", MOUSE_CODE + MOUSE_BUTTON_RIGHT: "a guarda",
	PAD_CODE + JOY_BUTTON_START: "o menu",
}
## #1308: o controle: [id, nome só para quem não está em ACTIONS, botão, situação]. Os analógicos andam e olham; observando, os gatilhos são o zoom.
const PAD: Array[Array] = [
	["jump", "", PAD_CODE + JOY_BUTTON_A, PLAY], ["interact", "", PAD_CODE + JOY_BUTTON_X, PLAY],
	["run", "", PAD_CODE + JOY_BUTTON_LEFT_STICK, PLAY], ["person_menu", "", PAD_CODE + JOY_BUTTON_BACK, PLAY], ["camera", "", PAD_CODE + JOY_BUTTON_RIGHT_STICK, PLAY],
	["block", "", PAD_CODE + PAD_AXIS + JOY_AXIS_TRIGGER_LEFT, PLAY], ["strike", "", PAD_CODE + PAD_AXIS + JOY_AXIS_TRIGGER_RIGHT, PLAY],
	["dodge", "", PAD_CODE + JOY_BUTTON_B, PLAY], ["descend", "", PAD_CODE + JOY_BUTTON_B, PLAY],
	["power", "", PAD_CODE + JOY_BUTTON_RIGHT_SHOULDER, PLAY], ["charge", "", PAD_CODE + JOY_BUTTON_LEFT_SHOULDER, PLAY],
	["pace_up", "Supervelocidade: mais ritmo", PAD_CODE + JOY_BUTTON_DPAD_UP, PLAY], ["pace_down", "Supervelocidade: menos ritmo", PAD_CODE + JOY_BUTTON_DPAD_DOWN, PLAY],
	["time_up", "Tempo mais depressa", PAD_CODE + JOY_BUTTON_DPAD_UP, PLAY], ["time_down", "Tempo mais devagar", PAD_CODE + JOY_BUTTON_DPAD_DOWN, PLAY],
	["slot_next", "Barra: próximo espaço", PAD_CODE + JOY_BUTTON_DPAD_RIGHT, PLAY], ["slot_prev", "Barra: espaço anterior", PAD_CODE + JOY_BUTTON_DPAD_LEFT, PLAY],
	["map", "", PAD_CODE + JOY_BUTTON_Y, PLAY],
	["watch_see", "Ver (de novo: entrar)", PAD_CODE + JOY_BUTTON_A, WATCH], ["watch_act", "", PAD_CODE + JOY_BUTTON_X, WATCH],
	["watch_follow", "", PAD_CODE + JOY_BUTTON_Y, WATCH], ["watch_next", "", PAD_CODE + JOY_BUTTON_RIGHT_SHOULDER, WATCH],
	["watch_layers", "", PAD_CODE + JOY_BUTTON_LEFT_SHOULDER, WATCH], ["watch_window", "", PAD_CODE + JOY_BUTTON_BACK, WATCH],
	["floor_up", "", PAD_CODE + JOY_BUTTON_DPAD_UP, WATCH], ["floor_down", "", PAD_CODE + JOY_BUTTON_DPAD_DOWN, WATCH],
]
## #1308: como as Opções juntam as ações. As que ficam de fora (sem tecla de fábrica) são os atalhos diretos, à parte.
const GROUPS: Array[Array] = [
	["Corpo", ["forward", "back", "left", "right", "run", "jump", "interact", "person_menu", "camera", "cursor"]],
	["Abrir", ["map", "phone", "buy"]],
	["Barra de atalhos", ["slot_1", "slot_2", "slot_3", "slot_4", "slot_5", "slot_6", "slot_7", "slot_8", "slot_9", "slot_next", "slot_prev"]],
	["Tempo", ["speed_0", "speed_1", "speed_2", "speed_3", "speed_4", "speed_5", "speed_6", "speed_7", "speed_8", "speed_9", "speed_10", "speed_11", "time_up", "time_down"]],
	["Briga", ["stance", "block", "strike", "dodge"]],
	["Poderes (para quem os tem)", ["power", "charge", "slow_time", "descend", "pace_up", "pace_down"]],
	["Observando o mundo", ["watch_see", "watch_act", "watch_follow", "watch_next", "watch_layers", "watch_window", "watch_rotate", "watch_floor", "floor_up", "floor_down"]],
	["Sempre", ["zoom_in", "zoom_out", "zoom_hold", "help"]],
]
const TAP_MS := 300
const TAP_MIN := 150
const TAP_MAX := 600
const ARROWS := {KEY_UP: Vector2i(0, -1), KEY_DOWN: Vector2i(0, 1), KEY_LEFT: Vector2i(-1, 0), KEY_RIGHT: Vector2i(1, 0)}
const MOVES := {"forward": Vector2i(0, -1), "back": Vector2i(0, 1), "left": Vector2i(-1, 0), "right": Vector2i(1, 0)}
## #1361: o que faz a ação que não tem tecla de fábrica: o mouse.
const MOUSE := {"strike": "Guarda + clique", "block": "Botão direito"}
const NAMES := {KEY_NONE: "Sem tecla", KEY_SPACE: "Espaço", KEY_SHIFT: "Shift", KEY_CTRL: "Ctrl", KEY_ALT: "Alt", KEY_SLASH: "?", KEY_APOSTROPHE: "Aspas",
	MOUSE_CODE + MOUSE_BUTTON_LEFT: "Clique", MOUSE_CODE + MOUSE_BUTTON_RIGHT: "Botão direito", MOUSE_CODE + MOUSE_BUTTON_MIDDLE: "Apertar a roda",
	MOUSE_CODE + MOUSE_BUTTON_WHEEL_UP: "Roda para cima", MOUSE_CODE + MOUSE_BUTTON_WHEEL_DOWN: "Roda para baixo",
	MOUSE_CODE + MOUSE_BUTTON_XBUTTON1: "Botão lateral 1", MOUSE_CODE + MOUSE_BUTTON_XBUTTON2: "Botão lateral 2",
	PAD_CODE + JOY_BUTTON_A: "A", PAD_CODE + JOY_BUTTON_B: "B", PAD_CODE + JOY_BUTTON_X: "X", PAD_CODE + JOY_BUTTON_Y: "Y",
	PAD_CODE + JOY_BUTTON_BACK: "Select", PAD_CODE + JOY_BUTTON_START: "Start", PAD_CODE + JOY_BUTTON_LEFT_STICK: "L3", PAD_CODE + JOY_BUTTON_RIGHT_STICK: "R3",
	PAD_CODE + JOY_BUTTON_LEFT_SHOULDER: "LB", PAD_CODE + JOY_BUTTON_RIGHT_SHOULDER: "RB",
	PAD_CODE + PAD_AXIS + JOY_AXIS_TRIGGER_LEFT: "LT", PAD_CODE + PAD_AXIS + JOY_AXIS_TRIGGER_RIGHT: "RT",
	PAD_CODE + JOY_BUTTON_DPAD_UP: "Direcional ↑", PAD_CODE + JOY_BUTTON_DPAD_DOWN: "Direcional ↓",
	PAD_CODE + JOY_BUTTON_DPAD_LEFT: "Direcional ←", PAD_CODE + JOY_BUTTON_DPAD_RIGHT: "Direcional →"}

static var look_scale := 1.0 ## multiplica o LOOK_SPEED da câmera (1 = o de sempre)
static var zoom_scale := 1.0 ## #1376: multiplica o passo do zoom da vista de cima, da 3ª pessoa e do espaço
static var invert_y := false ## mouse para cima olha para baixo
static var subtitle_scale := 1.0 ## multiplica o tamanho das falas da conversa
static var tap_ms := TAP_MS ## #1361: quanto tempo os dois toques da corrida têm
static var run_toggles := false ## um toque liga a corrida e outro desliga, em vez de segurar
static var tap_dodge := false ## #1308: dois toques numa direção também esquivam (opção; desligada, ninguém esquiva sem querer)
static var on_pad := false ## o último comando veio do controle: as dicas falam dele
static var _bound := {} ## id -> tecla, só as trocadas
static var _pad_bound := {} ## id -> botão do controle, só os trocados
static var _steps := {} ## tecla -> direção de grade (as quatro de andar e as setas), refeito a cada troca
static var _defaults := {}
static var _pad_defaults := {}
static var _situations := {}


## id -> tecla padrão (cópia: quem recebe pode mudar).
static func defaults() -> Dictionary:
	return _default_map().duplicate()


static func pad_defaults() -> Dictionary:
	return _pad_map().duplicate()


static func _default_map() -> Dictionary:
	if _defaults.is_empty():
		for action in ACTIONS:
			_defaults[action[0]] = int(action[2])
	return _defaults


static func _pad_map() -> Dictionary:
	if _pad_defaults.is_empty():
		for action in PAD:
			_pad_defaults[action[0]] = int(action[2])
	return _pad_defaults


## Jogando, observando ou nas duas.
static func situation(id: String) -> String:
	if _situations.is_empty():
		for action in PAD + ACTIONS:
			_situations[action[0]] = action[3]
	return String(_situations.get(id, PLAY))


## As duas ações disputariam a mesma tecla no mesmo momento do jogo?
static func clash(a: String, b: String) -> bool:
	if a == b or [a, b] in SHARE or [b, a] in SHARE:
		return false
	var where := [situation(a), situation(b)]
	return where[0] == where[1] or BOTH in where


## A tecla da ação agora (lida a cada quadro: sem alocar).
static func code(id: String) -> int:
	return int(_bound.get(id, _default_map().get(id, KEY_NONE)))


static func pad_code(id: String) -> int:
	return int(_pad_bound.get(id, _pad_map().get(id, KEY_NONE)))


## #1369: a tecla da câmera lenta: a dela, se a pessoa pôs uma, ou a de concentrar.
static func slow_key() -> String:
	return "charge" if code("slow_time") == KEY_NONE else "slow_time"


## O que foi apertado, no número que as ações usam (tecla, botão do mouse ou do controle); KEY_NONE = nada disso.
static func code_of(event: InputEvent) -> int:
	if event is InputEventKey:
		var key := event as InputEventKey
		if key.unicode in [47, 63] and key.keycode != KEY_KP_DIVIDE:
			return KEY_SLASH # #1452: o «?» muda de lugar com o teclado, e em alguns (ABNT) a tecla dele chega sem código
		return key.keycode
	if event is InputEventMouseButton:
		return MOUSE_CODE + int((event as InputEventMouseButton).button_index)
	if event is InputEventJoypadButton:
		return PAD_CODE + int((event as InputEventJoypadButton).button_index)
	return KEY_NONE


## O evento é da ação, no teclado, no mouse ou no controle (`pressed` e `echo` o chamador confere, ou usa `down`).
static func is_key(event: InputEvent, id: String) -> bool:
	var got := code_of(event)
	if got == KEY_NONE:
		return false
	if event is InputEventJoypadButton:
		return got == pad_code(id)
	return _is_code(got, code(id)) or TOO.has(id) and _is_code(got, code(TOO[id]))


static func _is_code(got: int, want: int) -> bool:
	return got == want or want != KEY_NONE and TWIN.get(got, KEY_NONE) == want and not _bound.values().has(got)


## Alguma ação de quem observa está neste botão do controle?
static func pad_watches(button: int) -> bool:
	return _pad_map().keys().any(func(id: String) -> bool: return pad_code(id) == button and situation(id) != PLAY)


## A ação acabou de ser apertada (a repetição da tecla segurada não conta).
static func down(event: InputEvent, id: String) -> bool:
	return is_key(event, id) and event.is_pressed() and not event.is_echo()


static func up(event: InputEvent, id: String) -> bool:
	return is_key(event, id) and not event.is_pressed()


static func held(id: String) -> bool:
	return is_down(code(id)) or on_pad and is_down(pad_code(id))


## A tecla ou o botão desse número está apertado agora.
static func is_down(what: int) -> bool:
	if what == KEY_NONE:
		return false
	if what >= PAD_CODE:
		var button := what - PAD_CODE
		return Input.get_connected_joypads().any(func(pad: int) -> bool:
			return Input.get_joy_axis(pad, button - PAD_AXIS) > 0.5 if button >= PAD_AXIS else Input.is_joy_button_pressed(pad, button))
	return Input.is_mouse_button_pressed(what - MOUSE_CODE) if what >= MOUSE_CODE else Input.is_key_pressed(what)


## #1308: de onde veio o último comando. Verdadeiro = mudou, e as dicas se reescrevem. O analógico solto treme: só conta o que passou do meio.
static func note_device(event: InputEvent) -> bool:
	var now := on_pad
	if event is InputEventJoypadButton or event is InputEventJoypadMotion and absf(event.axis_value) > 0.5:
		now = true
	elif event is InputEventKey or event is InputEventMouseButton or event is InputEventMouseMotion and event.relative.length() > 4.0:
		now = false
	var changed := now != on_pad
	on_pad = now
	return changed


## As teclas de andar (as quatro escolhidas e as setas) e a direção de cada uma; cacheado (o `_process` lê todo quadro).
static func step_keys() -> Dictionary:
	if _steps.is_empty():
		_steps = ARROWS.duplicate()
		for id in MOVES:
			_steps[code(id)] = MOVES[id]
	return _steps


static func key_name(keycode: int) -> String:
	return String(NAMES.get(keycode, OS.get_keycode_string(keycode)))


## A tecla da ação como se lê na tela: a do controle, se foi ele o último usado.
static func label(id: String) -> String:
	if on_pad and pad_code(id) != KEY_NONE:
		return key_name(pad_code(id))
	return String(MOUSE.get(id, key_name(KEY_NONE))) if code(id) == KEY_NONE else key_name(code(id))


## #1452: jogando, a roda é da barra de atalhos: o zoom é a roda com a tecla dele segurada, ou a tecla que o jogador pôs no próprio zoom.
static func zoom_label() -> String:
	return "%s + roda do mouse" % key_name(code("zoom_hold")) if code("zoom_in") >= MOUSE_CODE else "%s / %s" % [key_name(code("zoom_in")), key_name(code("zoom_out"))]


## "WASD" com as teclas padrão; trocadas, as quatro como estão ("ZQSD"), separadas se alguma tem nome comprido.
static func move_label() -> String:
	if on_pad:
		return "Analógico"
	var parts: PackedStringArray = []
	for id in ["forward", "left", "back", "right"]:
		parts.append(label(id))
	for part in parts:
		if part.length() > 1:
			return "/".join(parts)
	return "".join(parts)


## Um texto com as teclas de agora: "{interact}" vira a tecla de interagir, "{move}" as de andar.
static func fill(text: String) -> String:
	if not text.contains("{"):
		return text
	text = text.replace("{move}", move_label()).replace("{look}", "analógico direito" if on_pad else "mexer o mouse").replace("{click}", label("strike") if on_pad else "clique") \
			.replace("{zoom}", zoom_label().to_lower() if zoom_label().begins_with("Roda") else zoom_label()) \
			.replace("{slots}", "%s · %s" % [label("slot_prev"), label("slot_next")] if on_pad else "%s a %s, ou a roda do mouse" % [label("slot_1"), label("slot_9")])
	for action in ACTIONS:
		if text.contains("{%s}" % action[0]):
			text = text.replace("{%s}" % action[0], label(action[0]))
	return text


static func action_name(id: String) -> String:
	for action in ACTIONS + PAD:
		if action[0] == id and action[1] != "":
			return String(action[1])
	return id


## Liga as preferências (só `GameSettings.apply` chama). `bindings` já validado por `sanitize`.
static func use(p_look_scale: float, p_invert_y: bool, p_subtitle_scale: float, bindings: Dictionary, p_zoom_scale := 1.0, p_tap_ms := TAP_MS, p_run_toggles := false, pad := {}, p_tap_dodge := false) -> void:
	tap_ms = p_tap_ms
	run_toggles = p_run_toggles
	zoom_scale = p_zoom_scale
	look_scale = p_look_scale
	invert_y = p_invert_y
	subtitle_scale = p_subtitle_scale
	tap_dodge = p_tap_dodge
	_bound = sanitize(bindings)
	_pad_bound = sanitize(pad, true)
	_steps = {}


static func reset() -> void:
	on_pad = false
	use(1.0, false, 1.0, {})


## Só ações conhecidas, teclas não reservadas e sem duas ações na mesma tecla no mesmo momento do jogo. A tecla que o jogador escolheu vence a de
## fábrica: a outra ação vai para uma livre. Duas escolhidas na mesma tecla (arquivo editado à mão) voltam as duas ao padrão. Guarda só o que
## difere do padrão. `pad` = a tabela do controle.
static func sanitize(bindings: Dictionary, pad := false) -> Dictionary:
	var base := _pad_map() if pad else _default_map()
	var full := base.duplicate()
	var chosen := {}
	for id in bindings:
		var keycode := int(bindings[id])
		if keycode >= KEY_0 and keycode <= KEY_9 and situation(id) != PLAY:
			continue # observando, os números já são do tempo
		if base.has(id) and keycode != KEY_NONE and (not RESERVED.has(keycode) or OLD_KEYS.get(id) == keycode) and (keycode >= PAD_CODE) == pad:
			full[id] = keycode
			chosen[id] = keycode != base[id]
	for _round in full.size():
		var pair := _first_clash(full)
		if pair.is_empty():
			break
		if chosen.get(pair[0], false) and chosen.get(pair[1], false):
			for id in pair:
				full[id] = base[id]
				chosen.erase(id)
		else:
			var gives: String = pair[1] if chosen.get(pair[0], false) else pair[0]
			full[gives] = _free_key(full, pad, gives)
	return _changed_only(full, base)


static func _first_clash(full: Dictionary) -> Array:
	var owners := {}
	for id in full:
		if full[id] == KEY_NONE:
			continue
		for other in owners.get(full[id], []):
			if clash(id, other):
				return [other, id]
		owners[full[id]] = owners.get(full[id], []) + [id]
	return []


static func _changed_only(full: Dictionary, base: Dictionary) -> Dictionary:
	var out := {}
	for id in full:
		if full[id] != base[id]:
			out[id] = full[id]
	return out


const FAR: Array = [KEY_H, KEY_N] ## longe da mão esquerda: só quando não sobra outra


## Quem é do tempo procura antes outra tecla F: uma letra apertada sem querer aceleraria o mundo.
static func _free_key(full: Dictionary, pad := false, id := "") -> int:
	if pad:
		for action in PAD:
			if not full.values().has(action[2]):
				return int(action[2])
		return KEY_NONE
	for keycode in (range(KEY_F1, KEY_F12 + 1) if id.begins_with("speed_") else []) + range(KEY_A, KEY_Z + 1).filter(func(letter: int) -> bool: return not letter in FAR) + [KEY_COMMA, KEY_PERIOD, KEY_SEMICOLON, KEY_APOSTROPHE] + FAR:
		if not full.values().has(keycode):
			return keycode
	return KEY_NONE


## Troca a tecla de `id` em `bindings` (as trocas guardadas). Devolve {ok, bindings, message, swapped}: tecla reservada é
## recusada (e diz o que ela faz); tecla de outra ação do mesmo momento troca as duas (nenhuma fica sem tecla) e diz isso.
static func assign(bindings: Dictionary, id: String, keycode: int, pad := false) -> Dictionary:
	var base := _pad_map() if pad else _default_map()
	var full := base.duplicate()
	full.merge(sanitize(bindings, pad), true)
	if not full.has(id) or keycode == KEY_NONE or (keycode >= PAD_CODE) != pad:
		return {"ok": false, "bindings": bindings, "message": "", "swapped": ""}
	var taken := String(RESERVED.get(keycode, "o tempo, observando" if keycode >= KEY_0 and keycode <= KEY_9 and situation(id) != PLAY else ""))
	if taken != "":
		return {"ok": false, "bindings": bindings, "swapped": "", "message": "%s fica com %s: escolha outra tecla." % [key_name(keycode), taken]}
	var swapped := ""
	var message := "%s agora é «%s»." % [key_name(keycode), action_name(id)]
	for other in full:
		if full[other] == keycode and clash(id, other):
			var left: int = full[id]
			if left == KEY_NONE and base[other] != KEY_NONE or left != KEY_NONE and full.keys().any(func(third: String) -> bool: return third != id and full[third] == left and clash(other, third)):
				left = _free_key(full, pad, other)
			full[other] = left
			swapped = other
			message = "%s agora é «%s»; «%s» ficou com %s." % [key_name(keycode), action_name(id), action_name(other), key_name(left)]
	full[id] = keycode
	return {"ok": true, "bindings": _changed_only(full, base), "message": message, "swapped": swapped}


## Tira a tecla de um atalho direto (os que não têm tecla de fábrica); as outras ações nunca ficam sem nenhuma.
static func clear(bindings: Dictionary, id: String) -> Dictionary:
	var out := sanitize(bindings)
	if int(_default_map().get(id, 1)) == KEY_NONE:
		out.erase(id)
	return out


## #1308: as teclas de antes, para quem as quer de volta: preenche os atalhos diretos e respeita o que o jogador já trocou.
const OLD_KEYS := {
	"backpack": KEY_I, "goals": KEY_J, "career": KEY_O, "show_all": KEY_F2, "buy": KEY_B, "walls": KEY_V, "shoulder": KEY_Q, "cursor": KEY_Z,
	"switch_body": KEY_G, "free_will": KEY_U, "chat": KEY_T, "mind": KEY_M, "descend": KEY_Y, "timeline": KEY_F6,
	"person_menu_too": KEY_P, "dodge_too": KEY_ALT, "zoom_in_too": KEY_EQUAL, "zoom_out_too": KEY_MINUS, "leave": KEY_F10,
	"watch_act": KEY_ENTER, "watch_rotate_back": KEY_E, "watch_behind": KEY_TAB, "watch_window": KEY_C, "watch_layers": KEY_J, # C era o menu ☰; as camadas são novas
	"watch_next": KEY_N, "watch_live": KEY_V, "watch_people": KEY_L, "watch_reports": KEY_R, "watch_sound": KEY_M, "watch_xray": KEY_X,
	"watch_plan": KEY_P, "watch_heat": KEY_H, "watch_minimap": KEY_K, "watch_section": KEY_U, "watch_cave": KEY_G, "watch_play": KEY_I,
	"watch_talk": KEY_T, "watch_brain": KEY_B, "watch_more": KEY_O, "watch_back": KEY_BACKSPACE, "floor_up": KEY_PAGEUP, "floor_down": KEY_PAGEDOWN}


const TIME_KEYS := [KEY_F1, KEY_F2, KEY_F3, KEY_F4, KEY_F5, KEY_F6, KEY_F7, KEY_F8, KEY_F9, KEY_F10, KEY_F11, KEY_F12] ## #1452: as de antes que caíam aqui não voltam: são do tempo


## #1452: o que o jogo guardou com «as teclas de antes» quando elas ainda não eram do tempo: a tecla volta a ser dele. Quem a escolheu depois
## (e então o degrau do tempo foi para outra, também guardada) fica com ela.
static func off_time(bindings: Dictionary) -> Dictionary:
	var base := _default_map()
	var out := bindings.duplicate()
	for id in OLD_KEYS:
		if OLD_KEYS[id] in TIME_KEYS and int(bindings.get(id, KEY_NONE)) == OLD_KEYS[id] \
				and not bindings.keys().any(func(other: String) -> bool: return other.begins_with("speed_") and base.get(other) == OLD_KEYS[id]):
			out.erase(id)
	return out


static func with_old_keys(bindings: Dictionary) -> Dictionary:
	var out := sanitize(bindings)
	for id in OLD_KEYS:
		if out.has(id) or OLD_KEYS[id] in TIME_KEYS or out.keys().any(func(other: String) -> bool: return out[other] == OLD_KEYS[id] and clash(id, other)):
			continue
		out[id] = OLD_KEYS[id]
	return sanitize(out)


## #1308: a tecla que já não faz nada: o que ela fazia e onde isso está agora ("Mochila agora é Tab"). "" = nunca fez, ou alguém a usa.
static func retired(keycode: int, watching: bool) -> String:
	if keycode in TIME_KEYS:
		return "" # #1452: agora mudam o tempo
	for id in OLD_KEYS:
		if OLD_KEYS[id] != keycode or situation(id) != (WATCH if watching else PLAY) and situation(id) != BOTH or code(id) == keycode:
			continue
		var way: Array = MOVED.get(id, [])
		if id == "timeline" and watching:
			way = [way[0], way[1], "watch_window"]
		if not way.is_empty():
			return "%s agora é %s." % [way[0], String(way[1]) % label(way[2]) if way.size() > 2 else String(way[1])]
	return retired(TWIN[keycode], watching) if TWIN.has(keycode) else ""


const MOVED := {
	"person_menu_too": ["O menu do personagem", "%s", "person_menu"], "dodge_too": ["Esquivar", "%s", "dodge"],
	"zoom_in_too": ["O zoom", "a roda do mouse"], "zoom_out_too": ["O zoom", "a roda do mouse"], "leave": ["Sair do mundo", "Esc e «Voltar ao menu»"],
	"watch_act": ["A ação da ficha", "%s", "watch_act"],
	"backpack": ["A mochila", "%s", "person_menu"], "goals": ["Minha história", "%s", "person_menu"], "career": ["Carreira", "%s", "person_menu"],
	"show_all": ["A ficha", "%s", "person_menu"], "switch_body": ["Trocar de pessoa", "%s", "person_menu"], "free_will": ["Cuidar de si sem ordem", "%s", "person_menu"],
	"mind": ["Entrar na mente", "%s", "person_menu"], "timeline": ["Linhas do tempo", "%s", "person_menu"],
	"buy": ["Comprar", "segurar %s, em casa", "interact"], "walls": ["Paredes", "segurar %s, em casa", "interact"], "chat": ["Conversar", "%s", "interact"],
	"shoulder": ["Trocar o ombro", "segurar %s", "camera"], "cursor": ["Soltar o cursor", "%s", "cursor"], "descend": ["Descer no voo", "%s", "descend"],
	"watch_next": ["Próximo acontecimento", "%s", "watch_next"], "watch_live": ["Só assistir", "segurar %s", "watch_next"],
	"watch_people": ["Pessoas", "%s", "watch_window"], "watch_reports": ["Histórias", "%s", "watch_window"], "watch_sound": ["Som", "Esc › Opções"],
	"watch_xray": ["Raio-x", "%s", "watch_layers"], "watch_plan": ["Planta", "%s", "watch_layers"], "watch_heat": ["Por onde se anda", "%s", "watch_layers"],
	"watch_minimap": ["Minimapa", "%s", "watch_layers"], "watch_section": ["Corte do chão", "%s", "watch_layers"], "watch_cave": ["Gruta", "%s", "watch_layers"],
	"watch_play": ["Jogar com a pessoa", "%s na ficha dela", "watch_act"], "watch_talk": ["Conversar", "segurar %s", "watch_act"],
	"watch_brain": ["O que ela pensa", "segurar %s", "watch_act"], "watch_more": ["Mais da ficha", "segurar %s", "watch_act"],
	"watch_back": ["Voltar na ficha", "segurar %s", "watch_act"], "floor_up": ["Andar do prédio", "%s + roda do mouse", "watch_floor"],
	"floor_down": ["Andar do prédio", "%s + roda do mouse", "watch_floor"]}
