extends RefCounted
## #1189: as teclas que esta pessoa já sabe. Cada dica da faixa sai depois de a tecla ser usada LEARNED vezes, e a faixa inteira volta por um
## tempo quando se aperta uma tecla que não faz nada no jogo (sinal de quem procura a certa). O que se aprendeu fica guardado nas Opções.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const LEARNED := 3 ## usos até a dica sair
const RECALL_S := 10.0 ## segundos com a faixa inteira depois de uma tecla errada
## O que cada trecho da faixa ensina, pela última palavra dele: a ação (ou as ações) cujo uso conta.
const TAUGHT := {"andar": "move", "correr": "run", "pular": "jump", "interagir (segure: roda)": "interact", "ir até/interagir": "click",
	"mochila": "backpack", "metas": "goals", "carreira": "career", "câmera": "camera", "ombro": "shoulder", "zoom": "zoom", "ajuda": "help",
	"menu": "person_menu", "comprar": "buy", "paredes": "walls", "tempo": "time", "golpe": "strike", "bloquear": "block", "esquivar": "dodge"}
const FIXED := {KEY_F1: "help", KEY_ESCAPE: "other", KEY_TAB: "backpack", KEY_CTRL: "dodge", KEY_ALT: "dodge",
	KEY_EQUAL: "zoom", KEY_PLUS: "zoom", KEY_MINUS: "zoom", KEY_KP_ADD: "zoom", KEY_KP_SUBTRACT: "zoom"}

var settings ## game_settings.gd: guarda `lessons`
var recalled_until := 0 ## ms de relógio: até quando a faixa mostra tudo


func _init(p_settings) -> void:
	settings = p_settings


func knows(id: String) -> bool:
	return int(settings.lessons.get(id, 0)) >= LEARNED


## A tecla apertada: conta a lição dela. Devolve true se a faixa mudou (aprendeu agora, ou errou e a faixa volta).
func pressed(event: InputEventKey) -> bool:
	var id := lesson_of(event.keycode)
	if id == "":
		recalled_until = Time.get_ticks_msec() + int(RECALL_S * 1000.0)
		return true
	return used(id)


func used(id: String) -> bool:
	if id == "other" or knows(id):
		return false
	settings.lessons[id] = int(settings.lessons.get(id, 0)) + 1
	if not knows(id):
		return false
	settings.save() # só ao aprender: no máximo uma gravação por dica na vida
	return true


func recalling() -> bool:
	return Time.get_ticks_msec() < recalled_until


## A lição da tecla: "" = a tecla não faz nada; "other" = faz algo que a faixa não ensina.
static func lesson_of(keycode: int) -> String:
	if keycode == KEY_NONE: # #1361: ação sem tecla
		return "other"
	if PlayPrefs.step_keys().has(keycode):
		return "move"
	if FIXED.has(keycode):
		return FIXED[keycode]
	if keycode >= KEY_0 and keycode <= KEY_9:
		return "time"
	for action in PlayPrefs.ACTIONS:
		if PlayPrefs.code(action[0]) == keycode:
			return action[0] if TAUGHT.values().has(action[0]) or action[0] == "show_all" else "other" # `show_all`: a dica dela mora no cartão
	return "other" if PlayPrefs.RESERVED.has(keycode) or keycode >= KEY_F1 and keycode <= KEY_F35 else ""


## A faixa só com o que falta aprender (a inteira, enquanto se procura uma tecla).
func trim(text: String) -> String:
	if recalling():
		return text
	var lines: PackedStringArray = []
	for line in text.split("\n"):
		var kept: PackedStringArray = []
		for part in line.split("   ", false):
			if not _known_part(part):
				kept.append(part)
		if not kept.is_empty():
			lines.append("   ".join(kept))
	return "\n".join(lines)


func _known_part(part: String) -> bool:
	for word in TAUGHT:
		if part.ends_with(" " + word):
			return knows(TAUGHT[word])
	return false
