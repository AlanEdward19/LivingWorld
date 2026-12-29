extends RefCounted
## #574 (AD-395): as preferências de controle que valem na hora no jogo inteiro: sensibilidade e inversão do olhar (a câmera
## multiplica o próprio `LOOK_SPEED`), tamanho das legendas (as falas da conversa) e as teclas do jogador, remapeáveis.
## Quem escreve é só `GameSettings.apply` (Opções); sem ela (testes, medidas `--steps`) tudo fica no padrão de sempre.

## As ações do jogador que dá para trocar de tecla: [id, nome nas Opções, tecla padrão]. As setas seguem andando, o Tab
## segue abrindo a mochila e os números, o Esc, o F1 e o F10 não mudam (reservados abaixo).
const ACTIONS: Array[Array] = [
	["forward", "Andar para a frente", KEY_W], ["back", "Andar para trás", KEY_S],
	["left", "Andar para a esquerda", KEY_A], ["right", "Andar para a direita", KEY_D],
	["run", "Correr (segurar)", KEY_SHIFT], ["jump", "Pular / parar a ação", KEY_SPACE],
	["interact", "Interagir (segure: roda)", KEY_E], ["backpack", "Mochila", KEY_I],
	["goals", "Metas e diário", KEY_J], ["career", "Carreira", KEY_O],
	["buy", "Comprar (em casa)", KEY_B], ["walls", "Paredes (em casa)", KEY_V],
	["strike", "Golpe", KEY_R], ["block", "Bloquear (segurar)", KEY_F],
	["camera", "Câmera 1ª/3ª pessoa", KEY_C], ["shoulder", "Trocar o ombro", KEY_Q],
	["cursor", "Prender/soltar o cursor", KEY_Z], ["switch_body", "Conduzir outra pessoa da casa", KEY_G],
	["free_will", "Livre-arbítrio", KEY_U], ["chat", "Conversar depois do papo", KEY_T],
	["power", "Usar poder (segure + número)", KEY_X], ["charge", "Carregar energia (segurar)", KEY_H], # #692: só valem com poder no corpo
	["forms", "Roda de formas (segurar)", KEY_N], ["descend", "Descer no voo (segurar)", KEY_Y],
	["mind", "Entrar na mente de quem possui", KEY_M], # #207
	["show_all", "Mostrar ou recolher a ficha", KEY_F2], # #929, #1189
	["person_menu", "Menu do personagem", KEY_P], # #1189
]
const LATER: Array[String] = ["power", "charge", "forms", "descend", "show_all", "person_menu"] ## ações que chegaram depois de haver teclas guardadas: cedem a delas
## Teclas que não viram outra ação: o que elas já fazem e não muda.
const RESERVED := {
	KEY_ESCAPE: "o menu", KEY_F1: "a ajuda", KEY_F6: "a viagem no tempo", KEY_F10: "o menu", KEY_TAB: "a mochila", KEY_ENTER: "a confirmação",
	KEY_KP_ENTER: "a confirmação", KEY_BACKSPACE: "o voltar da ficha", KEY_UP: "o andar pelas setas", KEY_DOWN: "o andar pelas setas",
	KEY_LEFT: "o andar pelas setas", KEY_RIGHT: "o andar pelas setas", KEY_EQUAL: "o zoom", KEY_PLUS: "o zoom", KEY_MINUS: "o zoom",
	KEY_KP_ADD: "o zoom", KEY_KP_SUBTRACT: "o zoom", KEY_CTRL: "a esquiva", KEY_ALT: "a esquiva", KEY_META: "o sistema",
	KEY_SLASH: "a ajuda", KEY_QUESTION: "a ajuda", KEY_CAPSLOCK: "o sistema",
}
const ARROWS := {KEY_UP: Vector2i(0, -1), KEY_DOWN: Vector2i(0, 1), KEY_LEFT: Vector2i(-1, 0), KEY_RIGHT: Vector2i(1, 0)}
const MOVES := {"forward": Vector2i(0, -1), "back": Vector2i(0, 1), "left": Vector2i(-1, 0), "right": Vector2i(1, 0)}
const NAMES := {KEY_SPACE: "Espaço", KEY_SHIFT: "Shift", KEY_CTRL: "Ctrl", KEY_ALT: "Alt"}

static var look_scale := 1.0 ## multiplica o LOOK_SPEED da câmera (1 = o de sempre)
static var zoom_scale := 1.0 ## #1376: multiplica o passo do zoom da vista de cima, da 3ª pessoa e do espaço
static var invert_y := false ## mouse para cima olha para baixo
static var subtitle_scale := 1.0 ## multiplica o tamanho das falas da conversa
static var _bound := {} ## id -> tecla, só as trocadas
static var _steps := {} ## tecla -> direção de grade (as quatro de andar e as setas), refeito a cada troca
static var _defaults := {}


## id -> tecla padrão (cópia: quem recebe pode mudar).
static func defaults() -> Dictionary:
	return _default_map().duplicate()


static func _default_map() -> Dictionary:
	if _defaults.is_empty():
		for action in ACTIONS:
			_defaults[action[0]] = int(action[2])
	return _defaults


## A tecla da ação agora (lida a cada quadro: sem alocar).
static func code(id: String) -> int:
	return int(_bound.get(id, _default_map().get(id, KEY_NONE)))


## O evento é a tecla da ação (`pressed` e `echo` o chamador confere, como antes com a tecla fixa).
static func is_key(event: InputEvent, id: String) -> bool:
	return event is InputEventKey and (event as InputEventKey).keycode == code(id)


static func held(id: String) -> bool:
	return Input.is_key_pressed(code(id))


## As teclas de andar (as quatro escolhidas e as setas) e a direção de cada uma; cacheado (o `_process` lê todo quadro).
static func step_keys() -> Dictionary:
	if _steps.is_empty():
		_steps = ARROWS.duplicate()
		for id in MOVES:
			_steps[code(id)] = MOVES[id]
	return _steps


static func key_name(keycode: int) -> String:
	return String(NAMES.get(keycode, OS.get_keycode_string(keycode)))


static func label(id: String) -> String:
	return key_name(code(id))


## "WASD" com as teclas padrão; trocadas, as quatro como estão ("ZQSD"), separadas se alguma tem nome comprido.
static func move_label() -> String:
	var parts: PackedStringArray = []
	for id in ["forward", "left", "back", "right"]:
		parts.append(label(id))
	for part in parts:
		if part.length() > 1:
			return "/".join(parts)
	return "".join(parts)


static func action_name(id: String) -> String:
	for action in ACTIONS:
		if action[0] == id:
			return String(action[1])
	return id


## Liga as preferências (só `GameSettings.apply` chama). `bindings` já validado por `sanitize`.
static func use(p_look_scale: float, p_invert_y: bool, p_subtitle_scale: float, bindings: Dictionary, p_zoom_scale := 1.0) -> void:
	zoom_scale = p_zoom_scale
	look_scale = p_look_scale
	invert_y = p_invert_y
	subtitle_scale = p_subtitle_scale
	_bound = sanitize(bindings)
	_steps = {}


static func reset() -> void:
	use(1.0, false, 1.0, {})


## Só ações conhecidas, teclas não reservadas e sem duas ações na mesma tecla (arquivo editado à mão ou de outra versão:
## o que não serve volta ao padrão). Guarda só o que difere do padrão.
static func sanitize(bindings: Dictionary) -> Dictionary:
	var base := _default_map()
	var full := base.duplicate()
	for id in bindings:
		var keycode := int(bindings[id])
		if base.has(id) and keycode != KEY_NONE and not RESERVED.has(keycode):
			full[id] = keycode
	_give_way(full)
	for _round in ACTIONS.size(): # tecla repetida: as trocadas que caem nela voltam ao padrão, até não sobrar repetida
		var owners := {}
		for id in full:
			owners[full[id]] = owners.get(full[id], []) + [id]
		var clean := true
		for keycode in owners:
			if owners[keycode].size() > 1:
				clean = false
				for id in owners[keycode]:
					full[id] = base[id]
		if clean:
			break
	var out := {}
	for id in full:
		if full[id] != base[id]:
			out[id] = full[id]
	return out


## #692: quem já usava a tecla de uma ação nova fica com ela; a nova vai para uma tecla livre (quase sempre a que a outra ação deixou), e a
## troca aparece nas Opções. K, L, M e P são do minimapa, da lista, da mente (ou do som) e da planta.
static func _give_way(full: Dictionary) -> void:
	for id in LATER:
		if full[id] != _default_map()[id] or full.values().count(full[id]) < 2:
			continue
		for keycode in range(KEY_A, KEY_Z + 1) + [KEY_COMMA, KEY_PERIOD, KEY_SEMICOLON, KEY_APOSTROPHE]:
			if not full.values().has(keycode) and not keycode in [KEY_K, KEY_L, KEY_M, KEY_P]:
				full[id] = keycode
				break


## Troca a tecla de `id` em `bindings` (as trocas guardadas). Devolve {ok, bindings, message, swapped}: tecla reservada é
## recusada (e diz o que ela faz); tecla de outra ação troca as duas (nenhuma fica sem tecla) e diz isso.
static func assign(bindings: Dictionary, id: String, keycode: int) -> Dictionary:
	var full := defaults()
	var kept := sanitize(bindings)
	for k in kept:
		full[k] = int(kept[k])
	if not full.has(id) or keycode == KEY_NONE:
		return {"ok": false, "bindings": bindings, "message": "", "swapped": ""}
	if RESERVED.has(keycode):
		return {"ok": false, "bindings": bindings, "swapped": "",
			"message": "%s fica com %s: escolha outra tecla." % [key_name(keycode), String(RESERVED[keycode])]}
	var swapped := ""
	var message := "%s agora é «%s»." % [key_name(keycode), action_name(id)]
	for other in full:
		if other != id and full[other] == keycode:
			full[other] = full[id]
			swapped = other
			message = "%s agora é «%s»; «%s» ficou com %s." % [key_name(keycode), action_name(id), action_name(other), key_name(full[other])]
	full[id] = keycode
	var base := defaults()
	var out := {}
	for k in full:
		if full[k] != base[k]:
			out[k] = full[k]
	return {"ok": true, "bindings": out, "message": message, "swapped": swapped}
