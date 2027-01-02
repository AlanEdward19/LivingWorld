extends PanelContainer
## #263: "Carreira" (aba Carreira da janela da pessoa): cargo, salário, horário, próximo turno, desempenho do último turno, o que falta para subir, as contas abertas da casa e as vagas
## que a última busca de emprego achou. Só mostra o que o motor diz (`career` da ficha do corpo): nada aqui é escrito à mão, calculado nem inventado pelo cliente.

const Cards := preload("res://Scenes/objective_cards.gd") ## #1444

var box: VBoxContainer
var home: VBoxContainer ## #1444: contas, casa e saúde: a aba Vida a adota; o painel fica só com o trabalho
var career: Dictionary = {}


func _init() -> void:
	add_theme_stylebox_override("panel", _style(Color(0.05, 0.06, 0.09, 0.92), 10))
	set_anchors_and_offsets_preset(Control.PRESET_CENTER_RIGHT)
	offset_left = -430
	offset_right = -24
	grow_horizontal = Control.GROW_DIRECTION_BEGIN
	grow_vertical = Control.GROW_DIRECTION_BOTH
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	visible = false
	box = VBoxContainer.new()
	box.add_theme_constant_override("separation", 10)
	add_child(box)
	home = VBoxContainer.new()
	home.add_theme_constant_override("separation", 10)
	home.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	_rebuild()


func _notification(what: int) -> void:
	if what == NOTIFICATION_PREDELETE and is_instance_valid(home) and home.get_parent() == null:
		home.free() # ninguém a adotou


static func _style(color: Color, radius: int) -> StyleBoxFlat:
	var style := StyleBoxFlat.new()
	style.bg_color = color
	style.set_corner_radius_all(radius)
	style.content_margin_left = 12
	style.content_margin_right = 12
	style.content_margin_top = 8
	style.content_margin_bottom = 8
	return style


## Os dias da semana do emprego em texto ("Seg–Sex", "Seg, Qua"): sequência vira faixa. Os nomes dos dias são do cenário (`dayNames`); sem eles, "dia 1".
static func days_text(days: Variant, names: Variant = null) -> String:
	if not days is Array or days.is_empty():
		return ""
	var sorted: Array = days.duplicate()
	sorted.sort()
	var parts: Array[String] = []
	var i := 0
	while i < sorted.size():
		var j := i
		while j + 1 < sorted.size() and int(sorted[j + 1]) == int(sorted[j]) + 1:
			j += 1
		var first := _day(sorted[i], names)
		var last := _day(sorted[j], names)
		parts.append(first if i == j else ("%s–%s" % [first, last] if j > i + 1 else "%s, %s" % [first, last]))
		i = j + 1
	return ", ".join(parts)


static func _day(day: Variant, names: Variant) -> String:
	return String(names[int(day)]) if names is Array and int(day) < names.size() else "dia %d" % (int(day) + 1)


## "09:00 às 17:00" a partir da hora de começo e das horas do turno.
static func hours_text(job: Dictionary) -> String:
	var start := int(job.get("startHour", 0))
	return "%02d:00 às %02d:00" % [start, (start + int(job.get("hours", 0))) % 24]


## As linhas do cartão do corpo (uma ou duas): o cargo e o próximo turno (ou "No trabalho até ..."), e a conta mais urgente. Vazio sem emprego nem conta.
static func card_lines(view: Variant) -> Array[String]:
	var lines: Array[String] = []
	if not view is Dictionary:
		return lines
	var job = view.get("job")
	if job is Dictionary:
		if bool(job.get("away", false)):
			lines.append("%s · no trabalho até %s" % [String(job.title), String(job.get("returnText", ""))])
		elif job.get("nextShiftText") != null:
			lines.append("%s · próximo turno %s" % [String(job.title), String(job.nextShiftText)])
		else:
			lines.append("%s · sem turno marcado" % String(job.title))
	var errand = view.get("errand") # #298: fora do mapa numa ida (o mercado, o posto, a loja): onde e quando volta
	if errand is Dictionary:
		lines.append("%s · volta às %s" % [errand_place(errand), String(errand.get("backText", ""))])
	var bills = view.get("bills")
	if bills is Array and not bills.is_empty():
		var bill: Dictionary = bills[0]
		lines.append("%s%s %d · vence %s" % ["⚠ " if bool(bill.get("late", false)) or bool(bill.get("cut", false)) else "", String(bill.name), int(bill.open) + int(bill.get("fee", 0)), String(bill.get("dueText", ""))])
	return lines


## O texto do desempenho: "Desempenho do último turno: 78%" ou, antes do primeiro, que ainda não houve.
static func score_text(job: Dictionary) -> String:
	var score := int(job.get("score", -1))
	return "Desempenho do último turno: %d%%" % score if score >= 0 else "Ainda sem turno cumprido."


## Quanto falta para subir: "Subindo: 2 de 3 bons turnos para Analista (14/h)"; no topo, que não há mais nível.
static func promotion_text(job: Dictionary) -> String:
	if job.get("nextTitle") == null:
		return "No topo da carreira."
	return "Para %s (%d/h): %d de %d turnos com desempenho de %d%% ou mais." % [String(job.nextTitle), int(job.get("nextWagePerHour", 0)), int(job.get("good", 0)), int(job.get("promoteAfter", 1)), int(round(float(job.get("promoteAt", 0))))]


## #321/#322/#320: os avisos do corpo e da comida da casa (doença, remédio, médico, falta por doença, comida estragada, vômito em casa, no trabalho, na rua e
## de visita, desmaio, quem acudiu e o socorro chamado), do mais novo ao mais velho, no texto do motor: o livro da casa que o aviso de passagem não deixa reler.
## As doenças vêm pelo prefixo `ill-` (onset, bought, doctor, checkup, noMedicine, noDoctor, recovered); a lista é a do motor (`Notify` de CareerWork, FoodSpoilage,
## Vomiting, Fainting e CallingHelp). As necessidades críticas (`need-critical`, `need-auto`: fome, sede, sono) não entram: são o alerta da hora, que se repete, não o histórico de saúde.
const HEALTH_KINDS := ["sick-call", "food-threw", "food-ateAnyway", "food-sick", "vomited", "vomited-work", "vomited-street", "vomited-visit",
	"fainted", "aided", "fainted-again", "help-checked", "help-called", "help-closed"]
const HEALTH_SHOWN := 5


static func health_lines(view: Variant) -> Array[String]:
	var lines: Array[String] = []
	if not view is Dictionary or not view.get("notices") is Array:
		return lines
	var list: Array = view.notices
	for i in range(list.size() - 1, -1, -1):
		var notice: Variant = list[i]
		if not notice is Dictionary:
			continue
		var kind := String(notice.get("kind", ""))
		if kind.begins_with("ill-") or kind in HEALTH_KINDS:
			lines.append(String(notice.get("text", "")))
			if lines.size() >= HEALTH_SHOWN:
				break
	return lines


## #298: onde o corpo está numa ida fora do mapa (o `kind` de `career.errand`; o posto com o nome do dado).
const ERRAND_AT := {"town": "No centro, de ônibus", "market": "No mercado", "fair": "Na feira", "stall": "Vendendo na feira", "store": "Nas compras", "meal": "Comendo fora", "doctor": "No posto de saúde", "remedy": "Comprando remédio", "clothes": "Na loja de roupa", "walk": "Caminhando pelo bairro", "shop": "Olhando a loja", "parts": "Buscando a peça do conserto", "call": "Num chamado fora do bairro"}


## #349: a comida de fora na conta da casa: as refeições e os almoços comprados (com o que custaram), as marmitas levadas e as idas à feira. Vazia se nada disso houve.
static func outside_line(account: Dictionary) -> String:
	var num := preload("res://Scenes/num_text.gd")
	var parts: Array[String] = []
	var meals := int(account.get("mealsOut", 0)) + int(account.get("lunchesBought", 0))
	if meals > 0:
		parts.append("%s por %d moedas" % [num.count(meals, "refeição", "refeições"), int(account.get("mealsOutCoins", 0))])
	if int(account.get("lunchboxes", 0)) > 0:
		parts.append(num.count(int(account.lunchboxes), "marmita", "marmitas"))
	if int(account.get("fairRuns", 0)) > 0:
		parts.append(num.count(int(account.fairRuns), "ida à feira", "idas à feira"))
	return "" if parts.is_empty() else "Fora de casa: " + " · ".join(parts)


static func errand_place(errand: Dictionary) -> String:
	if String(errand.get("kind", "")) == "doctor" and errand.get("place") != null and String(errand.place) != "":
		return "No " + String(errand.place).to_lower()
	var at := String(ERRAND_AT.get(String(errand.get("kind", "")), "Fora de casa"))
	if String(errand.get("kind", "")) in ["store", "meal"] and errand.get("place") != null and String(errand.place) != "": # #349
		at += " (%s)" % String(errand.place).to_lower()
	return at


## #298: os avisos da casa no texto do motor, do mais novo ao mais velho: as compras (`plan`: a ida da semana, a rápida, o que guardou, a entrega pedida e a que chegou,
## a ida sem compra, e as metas da casa), a geladeira ou o freezer que quebrou e o conserto (`food-broke`, `food-fixed`), a aposentadoria (`pension`) e as contas (`bill-*`:
## a de luz, que agora toda casa tem). A reposição do mercado é do fornecedor (a loja), não da casa: não tem aviso.
const HOME_KINDS := ["plan", "pension", "food-broke", "food-fixed"]
const HOME_SHOWN := 6
const COLD_NAMES := {"fridge": "a geladeira", "freezer": "o freezer"}


## #298: os avisos da pessoa (`notices`) e os da casa que caíram para outro morador (`house`), na ordem do motor (o número do aviso).
static func all_notices(view: Variant) -> Array:
	if not view is Dictionary:
		return []
	var list: Array = (view.notices as Array).duplicate() if view.get("notices") is Array else []
	if view.get("house") is Array and not (view.house as Array).is_empty():
		list.append_array(view.house)
		list.sort_custom(func(a, b): return int(a.get("id", 0)) < int(b.get("id", 0)))
	return list


static func home_lines(view: Variant) -> Array[String]:
	var lines: Array[String] = []
	var list: Array = all_notices(view)
	for i in range(list.size() - 1, -1, -1):
		var notice: Variant = list[i]
		if not notice is Dictionary:
			continue
		var kind := String(notice.get("kind", ""))
		if kind in HOME_KINDS or kind.begins_with("bill-"):
			lines.append(String(notice.get("text", "")))
			if lines.size() >= HOME_SHOWN:
				break
	return lines


## #298: a despensa e as compras como o motor diz (`career.food`): o que há (e quanto disso está no freezer), as idas ao mercado e o que custaram, a peça de frio quebrada
## e quem da casa está no mercado agora. Vazio sem `food`.
static func pantry_lines(view: Variant) -> Array[String]:
	var lines: Array[String] = []
	var food: Variant = view.get("food") if view is Dictionary else null
	if not food is Dictionary:
		return lines
	# #534: "comida fresca 22, refeição 2" (o nome e quanto há: "20 comida fresca", "0 refeição" quebravam o número); o que acabou não entra
	var parts: Array[String] = []
	var listed := false
	for item in food.get("items", []) if food.get("items") is Array else []:
		if item is Dictionary:
			listed = true
			var units := int(item.get("units", 0))
			if units <= 0:
				continue
			var frozen := int(item.get("frozen", 0))
			parts.append("%s %d" % [String(item.get("name", "")), units] + (" (%d no freezer)" % frozen if frozen > 0 else ""))
	if not parts.is_empty():
		lines.append("Despensa: " + ", ".join(parts))
	elif listed:
		lines.append("Despensa vazia")
	var account: Dictionary = food.get("account") if food.get("account") is Dictionary else {}
	var runs := int(account.get("bigRuns", 0))
	var tops := int(account.get("topUps", 0))
	if runs + tops > 0 or int(account.get("bought", 0)) > 0:
		lines.append("Compras: %d da semana, %s · %d un. por %d moedas" % [runs, preload("res://Scenes/num_text.gd").count(tops, "rápida", "rápidas"), int(account.get("bought", 0)), int(account.get("boughtCoins", 0))])
	var outside := outside_line(account)
	if outside != "":
		lines.append(outside)
	var diet: Variant = food.get("diet") # #505: a dieta de quem joga (o motor diz a qualidade e se está pobre: menos energia, a saúde desce devagar)
	if diet is Dictionary:
		var quality := int(diet.get("quality", 0))
		if bool(diet.get("poor", false)):
			lines.append("⚠ Dieta pobre (%d%%): menos energia, a saúde cai devagar" % quality)
		else:
			lines.append("Dieta: %s (%d%%)" % ["variada" if quality >= 70 else "razoável", quality])
	var wear: Array = account.get("wear") if account.get("wear") is Array else [] # #424: o móvel gasto ou quebrado pelo uso, com o nome da parte
	for piece in account.get("broken", []) if account.get("broken") is Array else []:
		var name := String(COLD_NAMES.get(String(piece), String(piece)))
		var burnt := false
		for item in wear:
			if item is Dictionary and String(item.get("object", "")) == String(piece) and bool(item.get("broken", false)):
				name = String(item.get("name", name))
				burnt = String(item.get("run", "")) == "lit" # #428: a lâmpada queima pelas horas acesa e a casa troca, sem técnico
		var shown := name.substr(0, 1).to_upper() + name.substr(1)
		lines.append(("⚠ %s queimou: o cômodo fica escuro até trocar a lâmpada" if burnt else "⚠ %s quebrou: o técnico vem consertar") % shown)
	for item in wear:
		if item is Dictionary and bool(item.get("worn", false)) and not bool(item.get("broken", false)):
			var part := String(item.get("name", item.get("object", "")))
			lines.append("%s: gasto, %d%% da vida já usada" % [part.substr(0, 1).to_upper() + part.substr(1), int(round(float(item.get("wear", 0.0)) * 100.0))])
	if account.get("shopperOut") != null and not view.get("errand") is Dictionary:
		var who := "Alguém da casa"
		for mate in view.get("mates", []) if view.get("mates") is Array else []:
			if int(mate.get("id", -1)) == int(account.shopperOut):
				who = String(mate.get("name", who))
		lines.append("%s está no mercado" % who)
	return lines


func set_career(view: Variant) -> void:
	career = view if view is Dictionary else {}
	_rebuild()


func toggle() -> void:
	visible = not visible


func is_open() -> bool:
	return visible


func _rebuild() -> void:
	for part: Control in [box, home]:
		for child in part.get_children():
			part.remove_child(child)
			child.queue_free()
	var job = career.get("job")
	if job is Dictionary:
		_fill_job(job)
	else:
		var none := Cards.card(box, Color("7cc4ff"))
		Cards.text(none, "Sem emprego", 22, Cards.GOLD)
		Cards.text(none, "Procure vagas no jornal da sala e candidate-se (%s)." % preload("res://Scenes/play_prefs.gd").label("interact"), 15)
	var listings = career.get("listings")
	if listings is Array and not listings.is_empty():
		Cards.heading(box, "Vagas abertas")
		for vacancy in listings:
			var chance := float(vacancy.chance)
			var side := Cards.ringed(Cards.card(box), chance, "%d%%" % int(round(chance * 100.0)), false, 50.0, Color("7cc4ff"))
			Cards.text(side, "%s · %s" % [String(vacancy.title), String(vacancy.careerName)], 16)
			Cards.text(side, "%d/h · %02d:00, %dh · chance %d%%" % [int(vacancy.wagePerHour), int(vacancy.startHour), int(vacancy.hours), int(round(chance * 100.0))], 14, Cards.SOFT)
	var bills = career.get("bills")
	if bills is Array and not bills.is_empty():
		var owed := Cards.card(home)
		Cards.heading(owed, "Contas da casa (E em casa: Contas)")
		for bill in bills:
			var tail := " · cortada" if bool(bill.get("cut", false)) else (" · atrasada" if bool(bill.get("late", false)) else "")
			Cards.text(owed, "%s: %d%s · vence %s" % [String(bill.name), int(bill.open) + int(bill.get("fee", 0)), tail, String(bill.get("dueText", ""))], 15, Cards.BAD if tail != "" else Color.WHITE)
			if int(bill.get("savingsTax", 0)) > 0:
				Cards.text(owed, "Inclui %d de imposto sobre a poupança da casa: o cofre da cidade está abaixo da reserva." % int(bill.savingsTax), 13, Cards.SOFT)
	Cards.notes(home, "Casa e compras", pantry_lines(career) + home_lines(career))
	Cards.notes(home, "Saúde e comida da casa", health_lines(career))


## O emprego: o cargo e o próximo turno no alto; depois o caminho até o cargo seguinte; e o resto, miúdo.
func _fill_job(job: Dictionary) -> void:
	var top := Cards.card(box, Color("ffd27a"))
	Cards.text(top, String(job.careerName), 14, Cards.SOFT)
	Cards.text(top, String(job.title), 24, Cards.GOLD)
	if bool(job.get("away", false)):
		Cards.text(top, "No trabalho até %s" % String(job.get("returnText", "")), 17, Color("9ad0ff"))
	elif job.get("nextShiftText") != null:
		Cards.text(top, "Próximo turno: %s" % String(job.nextShiftText), 17, Color("9ad0ff"))
	if bool(job.get("canGo", false)):
		Cards.text(top, "%s: Ir ao trabalho" % preload("res://Scenes/play_prefs.gd").label("interact"), 15, Color("ffd27a"))
	Cards.text(top, "Salário: %d por hora · Nível %d de %d" % [int(job.wagePerHour), int(job.levelIndex) + 1, int(job.levels)], 15)
	Cards.text(top, "Horário: %s · %s" % [hours_text(job), days_text(job.get("days"), career.get("dayNames"))], 15)
	if int(job.get("absences", 0)) > 0:
		Cards.text(top, "⚠ Faltas seguidas: %d de %d (a última demite)" % [int(job.absences), int(job.get("absencesToFire", 3))], 15, Cards.BAD)
	Cards.heading(box, "Para subir")
	var cells := Cards.grid(box)
	var last := job.get("nextTitle") == null
	var good := int(job.get("good", 0))
	var after := maxi(1, int(job.get("promoteAfter", 1)))
	Cards.text(Cards.ringed(Cards.card(cells), float(good) / after, "%d/%d" % [good, after], last, 54.0), promotion_text(job), 14)
	var score := int(job.get("score", -1))
	var enough := score >= int(round(float(job.get("promoteAt", 100))))
	var turn := Cards.ringed(Cards.card(cells), score / 100.0, "%d%%" % score if score >= 0 else "–", false, 54.0, Cards.OK if enough else Color("ffd27a"))
	Cards.text(turn, score_text(job), 14)
	if job.get("skillName") != null:
		Cards.text(turn, "%s: %d" % [String(job.skillName), int(round(float(job.get("skill", 0))))], 13, Cards.SOFT)
	Cards.text(box, "Turnos: %d · Ganhos: %d" % [int(job.get("shifts", 0)), int(job.get("earned", 0))], 13, Cards.SOFT)
