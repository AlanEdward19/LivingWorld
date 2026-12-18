extends VBoxContainer
## #220 (AD-369): a linha da criança pequena no HUD do jogador. Mostra o que o corpo já faz pelos marcos do desenvolvimento (o motor
## decide: `growth` do tempo do jogador) e oferece crescer com o tempo acelerado até o próximo aniversário ou até a idade em que o jogador
## conduz o dia. Enquanto cresce, a própria criança leva o corpo (come, dorme, chora, é cuidada). Nada aqui é decidido pelo cliente.

const AgeText := preload("res://Scenes/age_text.gd")

signal grow_requested(until: String)

var info: Label
var birthday_button: Button
var playable_button: Button


func _init() -> void:
	add_theme_constant_override("separation", 2)
	info = Label.new()
	info.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	info.custom_minimum_size = Vector2(320, 0)
	add_child(info)
	var row := HFlowContainer.new()
	add_child(row)
	birthday_button = _button(row, "Crescer até o aniversário", "birthday")
	playable_button = _button(row, "Crescer até poder andar pela casa", "playable")
	apply({}, false)


func _button(row: HFlowContainer, text: String, until: String) -> Button:
	var button := Button.new()
	button.text = text
	button.pressed.connect(func(): grow_requested.emit(until))
	row.add_child(button)
	return button


## O tempo do jogador como o motor o vê: sem `growth` (adulto, jovem ou criança já na idade jogável) a linha some.
func apply(view: Dictionary, active: bool) -> void:
	var growth = view.get("growth")
	visible = active and growth is Dictionary
	if not visible:
		return
	info.text = describe(growth, bool(view.get("growing", false)))
	var can := bool(growth.get("canGrow", false))
	birthday_button.visible = can
	playable_button.visible = can
	playable_button.text = "Crescer até os %d anos" % playable_age_of(growth)


## A frase do corpo: idade, o que já faz e o que falta, em palavras de jogador.
static func describe(growth: Dictionary, growing: bool) -> String:
	var age := int(growth.get("ageYears", 0))
	var parts: Array[String] = []
	parts.append("Bebê de colo, mama" if bool(growth.get("nursling", false)) else AgeText.years(age))
	parts.append("já anda" if bool(growth.get("walks", false)) else "ainda não anda (vai no colo)")
	parts.append("já fala" if bool(growth.get("talks", false)) else "chama chorando")
	var text := "Criança pequena: " + ", ".join(parts) + "."
	if growing:
		return text + " Crescendo: o tempo corre e a casa cuida de você."
	if not bool(growth.get("canGrow", false)):
		return text + " Com outro jogador no mundo, o tempo corre no ritmo de todos."
	return text


## A idade a partir da qual o jogador conduz o dia, como o motor a declara.
static func playable_age_of(growth: Dictionary) -> int:
	return int(growth.get("playableAge", 6))
