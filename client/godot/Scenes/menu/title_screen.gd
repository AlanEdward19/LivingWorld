extends Control
## Tela de título: nome do jogo sobre o mundo girando ao fundo e poucos botões grandes. "Continuar" só aparece
## quando há um mundo para voltar, já com nome, ano, quantas pessoas vivem nele e o lugar de onde veio (dados de
## `GET /worlds`, AD-175).
## #539 (AD-390): o layout não se mexe depois do 1º quadro: a vaga do Continuar existe desde o começo, e os botões têm a mesma altura.
## #1435: duas entradas para um mundo novo: Mundo livre (um lugar qualquer) e Modo carreira (a vida de alguém que já tem história).

signal continue_pressed()
signal new_world_pressed()
signal career_pressed()
signal my_worlds_pressed()
signal options_pressed()
signal account_pressed() ## #329: "Conta Claude" (a conta do servidor para conversar pelo Claude)
signal quit_pressed()

const Kit := preload("res://Scenes/menu/menu_kit.gd")
const CalendarText := preload("res://Scenes/calendar_text.gd") ## #557: "Continuar · ano 1" no primeiro ano, como o relógio
const BUTTON_HEIGHT := 56 ## #539: uma altura só para os botões do título ("Conta Claude" tinha 44)
const CONTINUE_HEIGHT := 72 ## o Continuar tem duas linhas (nome; ano, pessoas e lugar)

var continue_slot: Control ## #539: a vaga do Continuar, sempre no layout (o botão aparece e some dentro dela)
var continue_button: Button
var new_world_button: Button ## Mundo livre
var career_button: Button
var my_worlds_button: Button
var options_button: Button
var account_button: Button
var quit_button: Button
var status_label: Label
var world_info: Dictionary = {} ## {name, year, population, period}; vazio = sem mundo para continuar


func _ready() -> void:
	set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	var box := Kit.screen(self, 560, false)
	var logo := Kit.title("LIVING WORLD", 64, box, Color("fff4d6"))
	logo.autowrap_mode = TextServer.AUTOWRAP_OFF
	logo.add_theme_constant_override("outline_size", 10)
	logo.add_theme_color_override("font_outline_color", Color(0, 0, 0, 0.55))
	preload("res://Scenes/menu/brand.gd").over(logo) # #1374
	Kit.title("Um mundo que continua vivo, mesmo quando você só observa", 18, box, Kit.SOFT)
	Kit.spacer(box, 28)
	continue_slot = Control.new()
	continue_slot.name = "continue_slot"
	continue_slot.custom_minimum_size.y = CONTINUE_HEIGHT
	box.add_child(continue_slot)
	continue_button = Kit.big_button("Continuar", continue_slot, func(): continue_pressed.emit(), CONTINUE_HEIGHT)
	continue_button.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	continue_button.visible = false
	new_world_button = Kit.big_button("Mundo livre", box, func(): new_world_pressed.emit(), BUTTON_HEIGHT)
	new_world_button.tooltip_text = "Escolha o lugar e a época e veja a história acontecer."
	career_button = Kit.big_button("Modo carreira", box, func(): career_pressed.emit(), BUTTON_HEIGHT)
	career_button.tooltip_text = "Viva a vida de alguém com poderes."
	my_worlds_button = Kit.big_button("Meus mundos", box, func(): my_worlds_pressed.emit(), BUTTON_HEIGHT)
	options_button = Kit.big_button("Opções", box, func(): options_pressed.emit(), BUTTON_HEIGHT)
	account_button = Kit.big_button("Conta Claude", box, func(): account_pressed.emit(), BUTTON_HEIGHT)
	quit_button = Kit.big_button("Sair", box, func(): quit_pressed.emit(), BUTTON_HEIGHT)
	Kit.spacer(box, 12)
	status_label = Kit.text("Procurando o mundo…", box, 15)
	status_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER


## `info` vazio esconde o Continuar; com mundo, o botão diz qual é.
func set_continue(info: Dictionary) -> void:
	world_info = info
	continue_button.visible = not info.is_empty()
	if not info.is_empty():
		var details: PackedStringArray = []
		if info.has("year"):
			details.append(CalendarText.year_text(int(info.year), false))
		if info.has("population"):
			details.append("%d %s" % [int(info.population), "pessoa" if int(info.population) == 1 else "pessoas"])
		if String(info.get("period", "")) != "":
			details.append(String(info.period))
		var world_name := String(info.get("name", ""))
		continue_button.text = continue_text(world_name, " · ".join(details))
	focus_default()


## #260: "Continuar: Nome\nano 3 · 2 pessoas"; um mundo sem nome de verdade ("Mundo sem nome") não é anunciado como se fosse do jogador.
static func continue_text(world_name: String, details: String) -> String:
	if world_name.strip_edges() == "" or world_name.strip_edges().to_lower() in ["mundo sem nome", "mundo inicial"]:
		return "Continuar\n%s" % details if details != "" else "Continuar"
	return "Continuar: %s\n%s" % [world_name, details]


func set_status(text: String, ok: bool) -> void:
	status_label.text = text
	status_label.add_theme_color_override("font_color", Kit.OK if ok else Kit.SOFT)


func focus_default() -> void:
	if not is_inside_tree():
		return
	Kit.chain_focus([continue_button, new_world_button, career_button, my_worlds_button, options_button, account_button, quit_button])
	(continue_button if continue_button.visible else new_world_button).grab_focus()
