extends PanelContainer
## #235, #1444: "Minha história" (o poder, o que sabe fazer, a fé e o diário, em `box`) e o alto da aba Vida (metas, aspiração e desejos, em `life`). Cada
## objetivo tem um botão que o fixa na tela; largar qualquer um não custa nada. Só mostra o que o motor diz: as metas nascem do estado do corpo (fome, família,
## trabalho, dívida...), cada uma com motivo, urgência e o próximo passo; as habilidades com nível e o que falta; o diário com o que
## aconteceu enquanto o jogador controla e os marcos da vida. Nada aqui é escrito à mão nem inventado pelo cliente.

const Grid := preload("res://Scenes/grid.gd")
const Kit := preload("res://Scenes/menu/menu_kit.gd")
const PowerCard := preload("res://Scenes/power_card.gd") ## #1444
const Cards := preload("res://Scenes/objective_cards.gd")
const FavorCards := preload("res://Scenes/favor_cards.gd")
const FaithText := preload("res://Scenes/faith_text.gd") ## #305
const URGENT := 70 ## fallback da linha de urgência; o motor manda a dele em `urgencyLine`
const DIARY_SHOWN := 4 ## linhas do diário à vista, as mais novas primeiro; o resto (o motor manda até 60) abre no botão
const PRACTICE_ICON := "▲"

signal favor_answered(id: int, verb: String) ## #1444: a resposta do jogador a um pedido
signal favors_changed
signal favor_arrived(card: Dictionary) ## #1444: alguém acabou de pedir ajuda
signal pin_changed ## #1444: o jogador escolheu ou largou o objetivo da linha da tela

var box: VBoxContainer
var life: VBoxContainer ## #1444: o que a aba Vida mostra no alto (a janela da pessoa a adota)
var favors_box: VBoxContainer ## #1444: a aba Pedidos
var favors: Dictionary = {} ## #1444: os pedidos (`favors` da resposta de metas)
var story: Array = [] ## #1444: os capítulos do passado (`story` do diário)
var _known_favors := {} ## os pedidos abertos que já foram avisados
var power: Dictionary = {} ## #1444: os poderes, cada um com o seu nível (`power` da resposta de metas)
var open_power := "" ## #1444: o poder aberto na tela; vazio = o primeiro que ainda sobe
var pinned := "" ## #1444: o objetivo escolhido (o `kind` da meta ou `PowerCard.PIN` com o id do poder); vazio = o mais urgente
var diary_open := false
var _shown := 0 ## o que está desenhado agora: a resposta igual não redesenha, e o botão em foco fica
var goals: Array = []
var skills: Array = []
var entries: Array = []
var urgent_line := URGENT
var faith: Dictionary = {} ## #305: a fé do corpo e o dom que ele tem (`faith` da resposta de metas)
var mood: Dictionary = {} ## #262: aspiração, pontos, desejos e o que acabou de cumprir (`mood` da resposta de metas)


func _init() -> void:
	add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, 0.9), 10))
	set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT) # #262: com os desejos o painel cresce: preso ao topo e à direita (abaixo dos botões de tempo), longe do cartão e da relação, à esquerda
	offset_left = -420
	offset_right = -24
	offset_top = 64
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	visible = false
	box = VBoxContainer.new()
	box.add_theme_constant_override("separation", 10)
	add_child(box)
	life = VBoxContainer.new()
	life.add_theme_constant_override("separation", 10)
	life.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	favors_box = VBoxContainer.new()
	favors_box.add_theme_constant_override("separation", 10)
	favors_box.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_rebuild()


func _notification(what: int) -> void:
	if what == NOTIFICATION_PREDELETE:
		for page in [life, favors_box]:
			if is_instance_valid(page) and page.get_parent() == null:
				page.free() # ninguém a adotou


static func _style(color: Color, radius: int) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.set_corner_radius_all(radius)
	style.content_margin_left = 12
	style.content_margin_right = 12
	style.content_margin_top = 8
	style.content_margin_bottom = 8
	return style


## "Pegar comida na despensa" / "Seu posto de trabalho · a 9 m" (o passo do motor; sem passo, nada). #541: a distância em metros
## (a célula é termo interno); `with_distance` falso deixa só o rótulo (a linha do HUD já traz "a 18 m, atrás").
static func step_text(step: Variant, with_distance: bool = true) -> String:
	if not step is Dictionary or String(step.get("command", "none")) == "none":
		return ""
	var label := String(step.get("label", ""))
	var distance := int(step.get("distance", 0))
	if not with_distance or bool(step.get("here", false)) or distance <= 0:
		return label
	return "%s · a %d m" % [label, int(round(float(distance) * Grid.cell_meters))]


## A meta em uma linha: o motivo e, entre parênteses, o próximo passo. #635: quando o motivo já nomeia o lugar do passo
## ("Seu posto de trabalho espera por você" → "Seu posto de trabalho · a 5 m"), a linha fica só com o passo: nada se lê duas vezes.
static func goal_line(goal: Dictionary, with_distance: bool = true) -> String:
	var reason := String(goal.get("reason", ""))
	var step := step_text(goal.get("step"), with_distance)
	if step == "":
		return reason
	var place := String(goal.get("step", {}).get("label", "")).strip_edges()
	if place != "" and reason.to_lower().contains(place.to_lower()):
		return step
	return "%s → %s" % [reason, step] if reason != "" else step


## A linha discreta do HUD: a meta mais urgente; sem meta, nada.
static func top_line(body: Variant, with_distance: bool = true) -> String:
	if not body is Dictionary or not body.get("goals") is Array or body.goals.is_empty():
		return ""
	return goal_line(body.goals[0], with_distance)


## #1444: a meta que vai na linha da tela: a fixada enquanto existir, senão a mais urgente. Vazio sem nenhuma.
static func shown_goal(body: Dictionary, pin: String) -> Dictionary:
	var list: Array = body.get("goals", []) if body.get("goals") is Array else []
	for goal in list:
		if pin != "" and String(goal.get("kind", "")) == pin:
			return goal
	return {} if list.is_empty() or pinned_power(body, pin) != "" else list[0]


static func pinned_power(body: Dictionary, pin: String) -> String:
	if not pin.begins_with(PowerCard.PIN) or not body.get("power") is Dictionary:
		return ""
	for one: Dictionary in body.power.get("powers", []):
		if PowerCard.PIN + String(one.get("id", "")) == pin:
			return PowerCard.top_line(one)
	return ""


## A linha da tela com o que o jogador fixou.
static func pinned_line(body: Dictionary, pin: String, with_distance: bool = true) -> String:
	var own := pinned_power(body, pin)
	return own if own != "" else top_line({"goals": [shown_goal(body, pin)]} if not shown_goal(body, pin).is_empty() else {}, with_distance)


static func is_urgent(goal: Dictionary, line: int = URGENT) -> bool:
	return int(goal.get("urgency", 0)) > line


## "Ano 2 · mês 3 · dia 4 · 14h" a partir dos campos do diário do motor.
static func when_text(entry: Dictionary) -> String:
	return "Ano %d · mês %d · dia %d · %dh" % [int(entry.get("year", 1)), int(entry.get("month", 1)), int(entry.get("day", 1)), int(entry.get("hour", 0))]


## #1444: as linhas do diário como `[entrada, vezes]`: o que se repetiu em seguida na mesma hora vira uma linha só.
static func diary_lines(list: Array) -> Array:
	var lines: Array = []
	for entry in list:
		if not lines.is_empty() and when_text(lines[-1][0]) == when_text(entry) and entry_text(lines[-1][0]) == entry_text(entry):
			lines[-1][1] += 1
		else:
			lines.append([entry, 1])
	return lines


## #260: linguagem de jogo, sem "7/10" nem casas decimais: "Ferreiro · nível 2 de 10 · faltam 5 pontos para subir" (ou "no nível máximo"), com ▲ quando sobe agora.
static func skill_text(skill: Dictionary) -> String:
	var name := String(skill.get("name", ""))
	var to_next := float(skill.get("toNext", 0.0))
	var left := ceili(to_next - 0.0001)
	var tail := "no nível máximo" if to_next <= 0.0 else ("falta só %d ponto para subir" % left if left == 1 else "faltam %d pontos para subir" % left)
	return "%s%s · nível %d de %d · %s" % [(PRACTICE_ICON + " ") if bool(skill.get("practicing", false)) else "", name if name != "" else "Ofício",
		int(skill.get("level", 0)), int(skill.get("maxLevel", 0)), tail]


static func entry_text(entry: Dictionary) -> String:
	return "%s%s" % ["★ " if bool(entry.get("milestone", false)) else "", String(entry.get("text", ""))]


## #262: "Aspiração: Conhecimento · 20 pontos · próximo marco: Mente curiosa (30)"; sem aspiração, vazio.
static func aspiration_text(info: Dictionary) -> String:
	if info.is_empty() or info.get("aspirationName") == null:
		return ""
	var text := "Aspiração: %s · %d pontos" % [String(info.aspirationName), int(info.get("points", 0))]
	if info.get("nextMilestone") != null:
		text += " · próximo marco: %s (%d)" % [String(info.nextMilestone), int(info.get("nextMilestonePoints", 0))]
	return text


## "Abraçar Rafael (+10)": um desejo do motor e o que vale cumpri-lo.
static func wish_line(wish: Dictionary) -> String:
	return "%s (+%d)" % [String(wish.get("text", "")), int(wish.get("points", 0))]


## "Cumprido: Abraçar Rafael +10" ou "Marco: Mente curiosa".
static func done_line(done: Dictionary) -> String:
	if bool(done.get("milestone", false)):
		return "Marco: %s" % String(done.get("text", ""))
	return "Cumprido: %s +%d" % [String(done.get("text", "")), int(done.get("points", 0))]


## Os desejos entram nas metas do motor como `wish.*`: aqui ficam na própria seção, não repetidos em "Metas".
static func plain_goals(list: Array) -> Array:
	return list.filter(func(g): return not String(g.get("kind", "")).begins_with("wish."))


## Outro corpo, outra vida: nada fixado, e os números dos pedidos recomeçam noutro mundo.
func start_clean() -> void:
	pinned = ""
	_known_favors = {}


func set_goals(body: Dictionary) -> void:
	power = body.get("power", {}) if body.get("power") is Dictionary else {}
	mood = body.get("mood", {}) if body.get("mood") is Dictionary else {}
	faith = body.get("faith", {}) if body.get("faith") is Dictionary else {}
	favors = body.get("favors", {}) if body.get("favors") is Dictionary else {}
	goals = plain_goals(body.get("goals", []) if body.get("goals") is Array else [])
	skills = body.get("skills", []) if body.get("skills") is Array else []
	urgent_line = int(body.get("urgencyLine", URGENT))
	_rebuild()
	favors_changed.emit()
	var before := _known_favors
	_known_favors = {}
	for card: Dictionary in favors.get("cards", []):
		if String(card.get("state", "")) == "open" and not bool(card.get("mine", false)):
			var key := "%s|%s" % [card.get("id", ""), card.get("name", "")]
			_known_favors[key] = true
			if not before.has(key):
				favor_arrived.emit(card)


func set_diary(body: Dictionary) -> void:
	entries = body.get("entries", []) if body.get("entries") is Array else []
	story = body.get("story", []) if body.get("story") is Array else []
	_rebuild()


func _pin(kind: String) -> void:
	pinned = "" if pinned == kind else kind
	_rebuild()
	pin_changed.emit()


func _pin_button(parent: Control, kind: String, what: String) -> void:
	var on := pinned == kind
	var button := Kit.button("Tirar da tela" if on else "Mostrar na tela", parent, _pin.bind(kind))
	button.name = "pin_" + kind.replace(".", "_").replace(":", "_")
	button.tooltip_text = what
	button.size_flags_horizontal = Control.SIZE_SHRINK_END
	button.size_flags_vertical = Control.SIZE_SHRINK_CENTER
	button.add_theme_font_size_override("font_size", 13)
	button.custom_minimum_size.y = 30


func _focused() -> String:
	var owner_now := get_viewport().gui_get_focus_owner() if is_inside_tree() else null
	return String(owner_now.name) if owner_now != null and String(owner_now.name).begins_with("pin_") and (box.is_ancestor_of(owner_now) or life.is_ancestor_of(owner_now) or favors_box.is_ancestor_of(owner_now)) else ""


func _rebuild() -> void:
	var now := hash([goals, skills, entries, faith, mood, power, pinned, urgent_line, diary_open, open_power, favors, story])
	if now == _shown:
		return
	_shown = now
	var focus := _focused()
	for part: Control in [box, life, favors_box]:
		for child in part.get_children():
			part.remove_child(child)
			child.queue_free()
	_fill_story()
	_fill_life()
	FavorCards.build(favors_box, favors, func(id: int, verb: String) -> void: favor_answered.emit(id, verb),
		func(where: Control, kind: String) -> void: _pin_button(where, kind, "O caminho até a pessoa na linha sob o relógio"))
	if focus != "":
		for part: Control in [box, life, favors_box]:
			var again := part.find_child(focus, true, false)
			if again is Button and again.is_visible_in_tree():
				again.grab_focus()


## Quem sou: o poder, o que aprendi, em que creio e o que vivi.
func _fill_story() -> void:
	if not power.is_empty():
		var id := String(PowerCard.open_power(power, open_power).get("id", ""))
		PowerCard.build_story(box, power, open_power, _open_power, func(where: Control) -> void: _pin_button(where, PowerCard.PIN + id, "O próximo nível deste poder na linha sob o relógio"))
	if not story.is_empty(): # #1444: o que o passado dele já escreveu
		Cards.heading(box, "Sua vida até aqui")
		var chapters := Cards.grid(box)
		for chapter: Dictionary in story:
			var told := Cards.card(chapters)
			Cards.text(told, String(chapter.get("title", "")), 16, Cards.GOLD)
			for line: String in chapter.get("lines", []):
				Cards.text(told, line, 14, Color(1, 1, 1, 0.88))
	if not faith.is_empty(): # #305
		Cards.text(Cards.card(box), FaithText.line(faith), 15, Color("d8c7ff"))
	if not skills.is_empty():
		Cards.heading(box, "O que você sabe fazer")
		var cells := Cards.grid(box)
		for skill in skills:
			var level := int(skill.get("level", 0))
			var side := Cards.ringed(Cards.card(cells), float(skill.get("fraction", 0.0)), str(level), float(skill.get("toNext", 0.0)) <= 0.0)
			var parts := skill_text(skill).split(" · ")
			Cards.text(side, parts[0], 16)
			Cards.text(side, " · ".join(parts.slice(1)), 13, Cards.SOFT)
	var diary := Cards.card(box)
	Cards.heading(diary, "Diário")
	var lines := diary_lines(entries)
	if lines.is_empty():
		Cards.text(diary, "Ainda sem registros.", 14, Cards.SOFT)
	for line in lines if diary_open else lines.slice(0, DIARY_SHOWN):
		var entry: Dictionary = line[0]
		var row := Cards.row(diary)
		var when := Cards.text(row, when_text(entry), 13, Color(1, 1, 1, 0.55))
		when.custom_minimum_size.x = 190
		when.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
		Cards.text(row, entry_text(entry) + (" (%d vezes)" % line[1] if line[1] > 1 else ""), 15,
			Cards.GOLD if bool(entry.get("milestone", false)) else Color(1, 1, 1, 0.95 if bool(entry.get("whileControlled", false)) else 0.7))
	if lines.size() > DIARY_SHOWN:
		var more := Kit.button("Ver menos" if diary_open else "Ver tudo", diary, _toggle_diary)
		more.name = "pin_diary" # o foco volta para ele como para os outros
		more.size_flags_horizontal = Control.SIZE_SHRINK_BEGIN
		more.add_theme_font_size_override("font_size", 13)
		more.custom_minimum_size.y = 30


func _open_power(id: String) -> void:
	open_power = id
	_shown = 0 # clicar no que já está aberto também redesenha: o botão não fica solto
	_rebuild()


func _toggle_diary() -> void:
	diary_open = not diary_open
	_rebuild()


## O que a vida pede agora e o que se quer dela.
func _fill_life() -> void:
	Cards.heading(life, "O que a vida pede agora")
	if goals.is_empty():
		Cards.text(Cards.card(life, Cards.OK), "Nada urgente por enquanto.", 15)
	for goal in goals:
		var urgent := is_urgent(goal, urgent_line)
		var row := Cards.row(Cards.card(life, Cards.BAD if urgent else Color("7cc4ff")))
		var words := Cards.column(row, 0)
		words.size_flags_vertical = Control.SIZE_SHRINK_CENTER
		if urgent:
			Cards.text(words, "Urgente", 13, Cards.BAD)
		Cards.text(words, goal_line(goal), 16)
		_pin_button(row, String(goal.get("kind", "")), String(goal.get("reason", "")))
	var wishes: Array = mood.get("wishes", []) if mood.get("wishes") is Array else []
	if aspiration_text(mood) != "" or not wishes.is_empty():
		var wanted := Cards.card(life, Color("ffd27a"))
		Cards.heading(wanted, "Desejos")
		if aspiration_text(mood) != "":
			Cards.text(wanted, aspiration_text(mood), 14, Cards.SOFT)
		for wish in wishes:
			Cards.text(wanted, "★ " + wish_line(wish), 16)
		for done in (mood.get("recent", []) if mood.get("recent") is Array else []).slice(0, 2):
			Cards.text(wanted, "✓ " + done_line(done), 14, Cards.OK)


func toggle() -> void:
	visible = not visible


func is_open() -> bool:
	return visible
