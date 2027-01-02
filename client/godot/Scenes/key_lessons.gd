extends RefCounted
## #1189: as teclas que esta pessoa já sabe. Cada dica da faixa sai depois de a tecla ser usada LEARNED vezes, e a faixa inteira volta por um
## tempo quando se aperta uma tecla que não faz nada no jogo (sinal de quem procura a certa). O que se aprendeu fica guardado nas Opções.

const PlayPrefs := preload("res://Scenes/play_prefs.gd")
const LEARNED := 3 ## usos até a dica sair
const RECALL_S := 10.0 ## segundos com a faixa inteira depois de uma tecla errada
## As dicas da faixa (`player_frame.HINTS_*`) que se aprendem, pela ação. "Subir", "parar" e o resto do que só vale num momento não saem.
const TAUGHT := ["move", "run", "jump", "interact", "person_menu", "camera", "zoom", "help", "time", "slots", "use", "strike", "block", "dodge", "stance", "interact_hold"]
const MOMENT := ["subir", "descer", "parar"] ## as palavras das que ficam
const SAME := {"zoom_in": "zoom", "zoom_out": "zoom", "time_up": "time", "time_down": "time", "slot_next": "slots", "slot_prev": "slots", "zoom_hold": "zoom"}

var settings ## game_settings.gd: guarda `lessons`
var recalled_until := 0 ## ms de relógio: até quando a faixa mostra tudo


func _init(p_settings) -> void:
	settings = p_settings


func knows(id: String) -> bool:
	return int(settings.lessons.get(id, 0)) >= LEARNED


## A tecla apertada: conta a lição dela. Devolve true se a faixa mudou (aprendeu agora, ou errou e a faixa volta).
func pressed(event: InputEvent) -> bool:
	var id := lesson_of(PlayPrefs.code_of(event))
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
static func lesson_of(code: int) -> String:
	if code == KEY_NONE: # #1361: ação sem tecla
		return "other"
	if PlayPrefs.step_keys().has(code):
		return "move"
	for action in PlayPrefs.PAD if code >= PlayPrefs.PAD_CODE else PlayPrefs.ACTIONS:
		if PlayPrefs.situation(action[0]) == PlayPrefs.WATCH or code != (PlayPrefs.pad_code(action[0]) if code >= PlayPrefs.PAD_CODE else PlayPrefs.code(action[0])):
			continue
		var id: String = SAME.get(action[0], action[0])
		if id.begins_with("slot_"):
			id = "slots" # #1452
		elif id.begins_with("speed_"):
			id = "time"
		return id if id in TAUGHT or id == "show_all" else "other" # `show_all`: a dica dela mora no cartão
	return "other" if PlayPrefs.RESERVED.has(code) or code >= KEY_F1 and code <= KEY_F35 or code >= PlayPrefs.PAD_CODE else ""


## Das dicas de agora, as que falta aprender (todas, enquanto se procura uma tecla).
func missing(list: Array) -> Array:
	if recalling():
		return list
	return list.filter(func(hint: Array) -> bool: return hint[1] in MOMENT or not hint[0] in TAUGHT or not knows(hint[0]))
