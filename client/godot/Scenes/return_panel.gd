extends PanelContainer
## #63 (AD-366): a volta do personagem próprio. Quem sai do mundo volta onde estava, sem ter envelhecido, mas o mundo andou: este
## painel diz, só com o que o motor devolveu (`returned` na resposta de encarnar), quanto tempo passou, quem o deu por morto e quando,
## quem chorou, quem casou de novo, o emprego, quem já sabe que ele voltou e quem ainda o crê sumido. Nada é inventado: sem o dado,
## a linha não aparece. Abre como popup (o mundo espera enquanto se lê) e fecha com "Seguir".

signal closed()

const MAX_NAMES := 5 ## nomes por linha antes de "e mais N"
const DAYS_PER_MONTH := 30 ## para dizer "3 meses"; o ano vem do calendário do mundo
const TOP := 150 ## #552: px do alto da tela (abaixo do relógio e do aviso "Tempo pausado"); o corpo, no meio da tela, fica à vista

var report: Dictionary = {}
var title_text := ""
var lines: Array = []
var _title: Label
var _body: Label


func _init() -> void:
	var style := StyleBoxFlat.new()
	style.bg_color = Color(0.05, 0.06, 0.09, 0.95)
	style.set_corner_radius_all(10)
	style.set_content_margin_all(18)
	add_theme_stylebox_override("panel", style)
	set_anchors_and_offsets_preset(Control.PRESET_CENTER_TOP) # #552: no alto, abaixo do aviso da pausa: o meio da tela é do corpo que voltou
	custom_minimum_size.x = 520
	offset_top = TOP
	grow_horizontal = Control.GROW_DIRECTION_BOTH
	grow_vertical = Control.GROW_DIRECTION_END
	visible = false
	var box := VBoxContainer.new()
	box.add_theme_constant_override("separation", 10)
	add_child(box)
	_title = Label.new()
	_title.add_theme_font_size_override("font_size", 22)
	_title.add_theme_color_override("font_color", Color("ffe9a6"))
	box.add_child(_title)
	_body = Label.new()
	_body.add_theme_font_size_override("font_size", 16)
	_body.autowrap_mode = TextServer.AUTOWRAP_WORD_SMART
	_body.custom_minimum_size.x = 484
	box.add_child(_body)
	var go := Button.new()
	go.text = "Seguir"
	go.size_flags_horizontal = Control.SIZE_SHRINK_END
	go.pressed.connect(close)
	box.add_child(go)


func open(value: Dictionary, days_per_year: int = 365) -> void:
	report = value
	var text := text_for(value, days_per_year)
	title_text = text.title
	lines = text.lines
	_title.text = title_text
	_body.text = "\n\n".join(lines)
	visible = true


func close() -> void:
	if visible:
		visible = false
		closed.emit()


## O texto da volta, montado do relatório do motor (a ordem é a do que mais pesa para quem volta).
static func text_for(value: Dictionary, days_per_year: int = 365) -> Dictionary:
	var name := String(value.get("name", ""))
	var out: Array = []
	var days := int(value.get("daysAway", 0))
	out.append("Você esteve fora por %s. O mundo seguiu sem você; o seu corpo não: continua com %d anos." % [
		duration_text(days, days_per_year), int(value.get("ageYears", 0))])
	if value.get("declaredDeadDaysAfter") != null:
		var by := String(value.get("declaredDeadBy")) if value.get("declaredDeadBy") != null else "a comunidade"
		out.append("%s declarou sua morte %s depois que você sumiu. O que era seu já foi dividido e não volta." % [ # #534: sem gênero na frase
			by.left(1).to_upper() + by.substr(1), duration_text(int(value.declaredDeadDaysAfter), days_per_year)])
	var mourned: Array = value.get("mourned", [])
	if not mourned.is_empty():
		out.append("Choraram por você: %s." % names_of(mourned, true))
	for person in value.get("remarried", []):
		out.append("%s casou de novo, com %s." % [String(person.name), String(person.tie)])
	if value.has("employed"):
		out.append("Seu trabalho segue seu." if bool(value.employed) else "Você está sem trabalho: a vaga foi ocupada enquanto esteve fora.")
	var know: Array = value.get("know", [])
	if not know.is_empty():
		out.append("Já sabem que você voltou: %s." % names_of(know, true))
	var unaware: Array = value.get("stillUnaware", [])
	if not unaware.is_empty():
		out.append("Ainda acham que você sumiu ou morreu: %s. Só vão saber quando virem você, ou por quem viu." % names_of(unaware, true))
	return {"title": "%s voltou" % name if name != "" else "Você voltou", "lines": out}


## "2 anos e 3 meses", "5 meses", "12 dias", "menos de um dia".
static func duration_text(days: int, days_per_year: int = 365) -> String:
	var per_year := maxi(1, days_per_year)
	if days < 1:
		return "menos de um dia"
	if days < DAYS_PER_MONTH:
		return "1 dia" if days == 1 else "%d dias" % days
	if days < per_year:
		var months := maxi(1, days / DAYS_PER_MONTH)
		return "1 mês" if months == 1 else "%d meses" % months
	var years := days / per_year
	var rest := (days % per_year) / DAYS_PER_MONTH
	var text := "1 ano" if years == 1 else "%d anos" % years
	if rest > 0:
		text += " e %s" % ("1 mês" if rest == 1 else "%d meses" % rest)
	return text


## "Marta (cônjuge), João (amigo) e mais 3".
static func names_of(people: Array, with_tie: bool) -> String:
	var parts: Array = []
	for person in people.slice(0, MAX_NAMES):
		parts.append("%s (%s)" % [String(person.name), String(person.tie)] if with_tie else String(person.name))
	var text := ", ".join(parts)
	if people.size() > MAX_NAMES:
		text += " e mais %d" % (people.size() - MAX_NAMES)
	return text
